"""NDMGym / Terrain-Grained Imagination (TGI) ring-grounded dynamics surrogate for PoBox exploration.

Designed for fast multi-boxer Melee / crowd rollout exploration on a 6 GB GPU without replacing MuJoCo 4.1.0 as
the certified physics engine:
  - RingGeometry (TGI principle): exact analytic queries for the 6.1 m ring ropes, canvas floor z=0, and nearest
    crowd/opponent clearance are injected at every imagined step rather than forced to be memorized by an MLP.
  - RingWorldModel (NDMGym principle): compact residual MLP predicting `(delta_state, reward, fall_logit)` from
    `(state, action, analytic_ring_features)`, trained with NablaMimic-style per-sample median-relative weighting
    so sharp impact/contact transitions do not blow up training.
  - imagine_rollout: steps B imagined worlds in parallel for H steps with exact ring/canvas projection.

    python world_model.py --xml models/v3/matt_solo.xml --episodes 6 --epochs 25
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from dataclasses import dataclass
from typing import Callable, Dict, List, Sequence, Tuple

import numpy as np
import torch
import torch.nn as nn

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
if os.path.join(HERE, "tools") not in sys.path:
    sys.path.insert(0, os.path.join(HERE, "tools"))

from ppo import RunningMeanStd, clip_grad_median_relative_, median_clip_sample_weights, mlp  # noqa: E402

GEOM_FEATURE_DIM = (
    8  # [rope_dx_pos, rope_dx_neg, rope_dy_pos, rope_dy_neg, floor_clear, rope_pen, crowd_dist, crowd_pen]
)


@dataclass(frozen=True)
class RingGeometry:
    """Exact analytic PoBox ring & crowd geometry (6.1 m ring, canvas z=0, body collision radius)."""

    ring_half: float = 3.05
    floor_z: float = 0.0
    min_pelvis_z: float = 0.14
    body_radius: float = 0.34
    rope_restitution: float = 0.35

    def query(
        self,
        root_xy: torch.Tensor,
        pelvis_z: torch.Tensor,
        crowd_xy: torch.Tensor | None = None,
    ) -> torch.Tensor:
        """Analytic TGI-style geometry lookup for a batch: root_xy (B, 2), pelvis_z (B, 1), crowd_xy (B, M, 2)|None."""
        B = root_xy.shape[0]
        dev, dtype = root_xy.device, root_xy.dtype
        half = float(self.ring_half)

        dx_pos = (half - root_xy[:, 0:1]) / half
        dx_neg = (half + root_xy[:, 0:1]) / half
        dy_pos = (half - root_xy[:, 1:2]) / half
        dy_neg = (half + root_xy[:, 1:2]) / half
        floor_clear = torch.clamp(pelvis_z - self.floor_z, min=0.0)
        rope_pen = torch.clamp(root_xy.abs().amax(dim=-1, keepdim=True) - (half - self.body_radius), min=0.0)

        if crowd_xy is not None and crowd_xy.numel() > 0:
            diff = crowd_xy - root_xy[:, None, :]  # (B, M, 2)
            dist = torch.linalg.norm(diff, dim=-1).amin(dim=-1, keepdim=True)
            crowd_dist = torch.clamp(dist / (2.0 * half), max=1.0)
            crowd_pen = torch.clamp((2.0 * self.body_radius) - dist, min=0.0)
        else:
            crowd_dist = torch.ones((B, 1), device=dev, dtype=dtype)
            crowd_pen = torch.zeros((B, 1), device=dev, dtype=dtype)

        return torch.cat([dx_pos, dx_neg, dy_pos, dy_neg, floor_clear, rope_pen, crowd_dist, crowd_pen], dim=-1)

    def project(
        self,
        root_xy: torch.Tensor,
        pelvis_z: torch.Tensor,
        lin_vel_xy: torch.Tensor | None = None,
    ) -> Tuple[torch.Tensor, torch.Tensor, torch.Tensor | None]:
        """Project imagined state onto exact ring ropes and canvas floor so rollouts never tunnel outside the ring."""
        limit = float(self.ring_half) - 0.15
        clamped_xy = torch.clamp(root_xy, -limit, limit)
        clamped_z = torch.clamp(pelvis_z, min=self.floor_z + self.min_pelvis_z)
        if lin_vel_xy is not None:
            hit_rope = root_xy.abs() > limit
            lin_vel_xy = torch.where(hit_rope, -self.rope_restitution * lin_vel_xy, lin_vel_xy)
        return clamped_xy, clamped_z, lin_vel_xy


class RingWorldModel(nn.Module):
    """Residual neural dynamics model conditioned on exact analytic RingGeometry features."""

    def __init__(self, state_dim: int, act_dim: int, hidden: Tuple[int, ...] = (256, 256)):
        super().__init__()
        self.state_dim = state_dim
        self.act_dim = act_dim
        self.in_dim = state_dim + act_dim + GEOM_FEATURE_DIM
        self.trunk = mlp(self.in_dim, hidden[:-1], hidden[-1])
        self.act_fn = nn.ELU()
        self.delta_head = nn.Linear(hidden[-1], state_dim)
        self.reward_head = nn.Linear(hidden[-1], 1)
        self.fall_head = nn.Linear(hidden[-1], 1)
        self.in_rms = RunningMeanStd(self.in_dim, "cpu")
        self.delta_rms = RunningMeanStd(state_dim, "cpu")

    def to(self, *args, **kwargs):
        out = super().to(*args, **kwargs)
        dev = next(self.parameters()).device
        self.in_rms.mean = self.in_rms.mean.to(dev)
        self.in_rms.var = self.in_rms.var.to(dev)
        self.delta_rms.mean = self.delta_rms.mean.to(dev)
        self.delta_rms.var = self.delta_rms.var.to(dev)
        return out

    def forward(
        self, state: torch.Tensor, action: torch.Tensor, geom_feats: torch.Tensor
    ) -> Tuple[torch.Tensor, torch.Tensor, torch.Tensor]:
        raw_in = torch.cat([state, action, geom_feats], dim=-1)
        x = self.in_rms.normalize(raw_in, clip=10.0)
        h = self.act_fn(self.trunk(x))
        delta_n = self.delta_head(h)
        delta = delta_n * torch.sqrt(self.delta_rms.var + 1e-6) + self.delta_rms.mean
        rew = self.reward_head(h).squeeze(-1)
        fall_logit = self.fall_head(h).squeeze(-1)
        return state + delta, rew, fall_logit


def fit_world_model(
    model: RingWorldModel,
    states: np.ndarray,
    actions: np.ndarray,
    next_states: np.ndarray,
    rewards: np.ndarray,
    falls: np.ndarray,
    geom_feats: np.ndarray,
    epochs: int = 30,
    batch_size: int = 256,
    lr: float = 1e-3,
    median_grad_clip: float = 5.0,
    device: str = "cpu",
    seed: int = 0,
) -> Dict[str, float]:
    """Fit RingWorldModel on real MuJoCo transitions with median-relative outlier clipping."""
    torch.manual_seed(seed)
    model.to(device)
    s_t = torch.from_numpy(states.astype(np.float32)).to(device)
    a_t = torch.from_numpy(actions.astype(np.float32)).to(device)
    ns_t = torch.from_numpy(next_states.astype(np.float32)).to(device)
    r_t = torch.from_numpy(rewards.astype(np.float32)).to(device)
    f_t = torch.from_numpy(falls.astype(np.float32)).to(device)
    g_t = torch.from_numpy(geom_feats.astype(np.float32)).to(device)

    model.in_rms.update(torch.cat([s_t, a_t, g_t], dim=-1))
    model.delta_rms.update(ns_t - s_t)

    opt = torch.optim.Adam(model.parameters(), lr=lr)
    grad_hist: List[float] = []
    N = len(s_t)
    start_loss, end_loss = 0.0, 0.0

    for ep in range(max(1, epochs)):
        perm = torch.randperm(N, device=device)
        ep_loss, batches = 0.0, 0
        for i in range(0, N, batch_size):
            idx = perm[i : i + batch_size]
            pred_ns, pred_r, fall_logit = model(s_t[idx], a_t[idx], g_t[idx])
            s_err = (pred_ns - ns_t[idx]).pow(2).mean(dim=-1)
            r_err = (pred_r - r_t[idx]).pow(2)
            f_err = nn.functional.binary_cross_entropy_with_logits(fall_logit, f_t[idx], reduction="none")
            per_sample = s_err + 0.25 * r_err + 0.1 * f_err
            if median_grad_clip > 0.0:
                per_sample = per_sample * median_clip_sample_weights(per_sample, median_grad_clip)
            loss = per_sample.mean()
            opt.zero_grad(set_to_none=True)
            loss.backward()
            clip_grad_median_relative_(list(model.parameters()), median_grad_clip, grad_hist, max_norm=1.0)
            opt.step()
            ep_loss += float(loss.detach())
            batches += 1
        mean_l = ep_loss / max(1, batches)
        if ep == 0:
            start_loss = mean_l
        end_loss = mean_l

    with torch.no_grad():
        pred_ns, _, _ = model(s_t, a_t, g_t)
        one_step_mse = float((pred_ns - ns_t).pow(2).mean().item())
    return {
        "loss_start": start_loss,
        "loss_end": end_loss,
        "one_step_mse": one_step_mse,
        "transitions": float(N),
    }


def _project_state_out_of_place(
    nxt_s: torch.Tensor,
    pelvis_z_idx: int,
    pz_proj: torch.Tensor,
    v_proj: torch.Tensor | None,
) -> torch.Tensor:
    """Out-of-place state projection so PyTorch autograd can differentiate through H-step rollouts."""
    D = nxt_s.shape[1]
    parts: List[torch.Tensor] = []
    cursor = 0
    if v_proj is not None and D >= 2:
        parts.append(v_proj)
        cursor = 2
    if pelvis_z_idx >= cursor and pelvis_z_idx < D:
        if pelvis_z_idx > cursor:
            parts.append(nxt_s[:, cursor:pelvis_z_idx])
        parts.append(pz_proj)
        cursor = pelvis_z_idx + 1
    if cursor < D:
        parts.append(nxt_s[:, cursor:])
    return torch.cat(parts, dim=-1) if parts else nxt_s


def imagine_rollout_diff(
    model: RingWorldModel,
    policy_fn: Callable[[torch.Tensor, int], torch.Tensor],
    init_states: torch.Tensor,
    init_root_xy: torch.Tensor,
    ring_geom: RingGeometry,
    horizon: int = 8,
    pelvis_z_idx: int = 74,
    crowd_xy: torch.Tensor | None = None,
    dt: float = 0.02,
    rew_clip: float = 5.0,
) -> Dict[str, torch.Tensor]:
    """Differentiable H-step imagined rollout through RingWorldModel with SuperMimic soft survival weights.

    Unlike `imagine_rollout`, autograd tracks gradients from imagined rewards, soft survival weights
    `c_{t+1} = c_t * (1 - sigmoid(fall_logit_t))`, and terminal state `final_state` back through `policy_fn`.
    """
    B = init_states.shape[0]
    dev, dtype = init_states.device, init_states.dtype
    s = init_states
    xy = init_root_xy
    surv = torch.ones((B,), device=dev, dtype=dtype)

    states_list: List[torch.Tensor] = []
    rewards_list: List[torch.Tensor] = []
    falls_list: List[torch.Tensor] = []
    surv_list: List[torch.Tensor] = []

    for t in range(max(1, int(horizon))):
        pz = (
            s[:, pelvis_z_idx : pelvis_z_idx + 1]
            if pelvis_z_idx < s.shape[1]
            else torch.ones((B, 1), device=dev, dtype=dtype)
        )
        g = ring_geom.query(xy, pz, crowd_xy=crowd_xy)
        act = policy_fn(s, t)
        nxt_s, rew, fall_logit = model(s, act, g)
        xy_next = xy + nxt_s[:, 0:2] * dt
        nxt_pz = nxt_s[:, pelvis_z_idx : pelvis_z_idx + 1] if pelvis_z_idx < nxt_s.shape[1] else pz
        xy_proj, pz_proj, v_proj = ring_geom.project(xy_next, nxt_pz, nxt_s[:, 0:2])
        nxt_s_proj = _project_state_out_of_place(nxt_s, pelvis_z_idx, pz_proj, v_proj)
        fall_p = torch.sigmoid(fall_logit)

        surv_list.append(surv)
        states_list.append(nxt_s_proj)
        rewards_list.append(rew.clamp(-rew_clip, rew_clip))
        falls_list.append(fall_p)

        surv = surv * (1.0 - fall_p).clamp(0.0, 1.0)
        s, xy = nxt_s_proj, xy_proj

    return {
        "states": torch.stack(states_list, dim=0),
        "rewards": torch.stack(rewards_list, dim=0),
        "fall_prob": torch.stack(falls_list, dim=0),
        "survival": torch.stack(surv_list, dim=0),
        "final_survival": surv,
        "final_state": s,
        "final_xy": xy,
    }


def shac_imagined_return(
    rewards: torch.Tensor,
    survival: torch.Tensor,
    final_survival: torch.Tensor,
    final_value: torch.Tensor,
    gamma: float = 0.99,
) -> torch.Tensor:
    """SuperMimic SHAC objective: sum_{t=0}^{H-1} gamma^t c_t r_t + gamma^H c_H V(s_H)."""
    H = rewards.shape[0]
    gammas = torch.pow(
        torch.tensor(gamma, device=rewards.device, dtype=rewards.dtype),
        torch.arange(H, device=rewards.device, dtype=rewards.dtype),
    ).view(H, 1)
    discounted = (gammas * survival * rewards).sum(dim=0)
    bootstrap = (gamma**H) * final_survival * final_value
    return discounted + bootstrap


@torch.no_grad()
def imagine_rollout(
    model: RingWorldModel,
    policy_fn: Callable[[torch.Tensor], torch.Tensor],
    init_states: torch.Tensor,
    init_root_xy: torch.Tensor,
    ring_geom: RingGeometry,
    horizon: int = 16,
    pelvis_z_idx: int = 74,
    crowd_xy: torch.Tensor | None = None,
    dt: float = 0.02,
) -> Dict[str, torch.Tensor]:
    """Roll out B imagined trajectories for H steps with exact RingGeometry queries & boundary projection."""
    B, D = init_states.shape
    dev = init_states.device
    s = init_states.clone()
    xy = init_root_xy.clone()
    states_out = torch.zeros((horizon, B, D), device=dev, dtype=s.dtype)
    rewards_out = torch.zeros((horizon, B), device=dev, dtype=s.dtype)
    falls_out = torch.zeros((horizon, B), device=dev, dtype=s.dtype)

    for t in range(horizon):
        pz = s[:, pelvis_z_idx : pelvis_z_idx + 1]
        g = ring_geom.query(xy, pz, crowd_xy=crowd_xy)
        act = policy_fn(s)
        nxt_s, rew, fall_logit = model(s, act, g)
        # Integrate approximate planar root displacement from predicted body linear velocity (obs[0:2]).
        xy_next = xy + nxt_s[:, 0:2] * dt
        xy_proj, pz_proj, v_proj = ring_geom.project(xy_next, nxt_s[:, pelvis_z_idx : pelvis_z_idx + 1], nxt_s[:, 0:2])
        nxt_s = nxt_s.clone()
        nxt_s[:, pelvis_z_idx : pelvis_z_idx + 1] = pz_proj
        if v_proj is not None:
            nxt_s[:, 0:2] = v_proj
        states_out[t] = nxt_s
        rewards_out[t] = rew
        falls_out[t] = torch.sigmoid(fall_logit)
        s, xy = nxt_s, xy_proj

    return {"states": states_out, "rewards": rewards_out, "fall_prob": falls_out, "final_xy": xy}


class OnlineRingDyna:
    """Dyna-style online RingWorldModel trainer + imagined rollout booster for `train_box.py`.

    Records real MuJoCo transitions in a bounded GPU/CPU ring buffer, fits `RingWorldModel` online with
    NablaMimic-style median-relative clipping, and periodically branches H-step TGI-grounded imagined rollouts
    from real states to supply auxiliary value + policy updates to PPO without altering `obs_rms` or ONNX layout.
    """

    def __init__(
        self,
        state_dim: int,
        act_dim: int,
        ring_half: float = 3.05,
        device: str = "cpu",
        capacity: int = 65_536,
        horizon: int = 8,
        branches: int = 256,
        lr: float = 1e-3,
        coef: float = 0.25,
        median_grad_clip: float = 5.0,
        pelvis_z_idx: int = 74,
        dt: float = 0.02,
        shac: bool = False,
    ):
        self.geom = RingGeometry(ring_half=ring_half)
        self.model = RingWorldModel(state_dim, act_dim).to(device)
        self.opt = torch.optim.Adam(self.model.parameters(), lr=lr)
        self.device = device
        self.capacity = max(256, int(capacity))
        self.horizon = max(1, int(horizon))
        self.branches = max(8, int(branches))
        self.coef = float(coef)
        self.median_grad_clip = float(median_grad_clip)
        self.pelvis_z_idx = int(pelvis_z_idx)
        self.dt = float(dt)
        self.shac = bool(shac)
        self._grad_hist: List[float] = []
        self._shac_grad_hist: List[float] = []

        self.buf_s = torch.zeros((self.capacity, state_dim), device=device)
        self.buf_a = torch.zeros((self.capacity, act_dim), device=device)
        self.buf_ns = torch.zeros((self.capacity, state_dim), device=device)
        self.buf_r = torch.zeros(self.capacity, device=device)
        self.buf_f = torch.zeros(self.capacity, device=device)
        self.buf_xy = torch.zeros((self.capacity, 2), device=device)
        self.buf_g = torch.zeros((self.capacity, GEOM_FEATURE_DIM), device=device)
        self.buf_pos = 0
        self.buf_n = 0

    @torch.no_grad()
    def observe(
        self,
        obs: torch.Tensor,
        act: torch.Tensor,
        next_obs: torch.Tensor,
        rew: torch.Tensor,
        done: torch.Tensor,
        root_xy: torch.Tensor | None = None,
        crowd_xy: torch.Tensor | None = None,
        max_take: int = 1024,
    ) -> None:
        """Store up to `max_take` real transitions from the latest control step."""
        n = obs.shape[0]
        if n == 0:
            return
        take = min(n, max_take)
        idx = torch.randperm(n, device=obs.device)[:take] if n > take else torch.arange(n, device=obs.device)
        s = obs[idx].to(self.device)
        a = act[idx].to(self.device)
        ns = next_obs[idx].to(self.device)
        r = rew[idx].to(self.device)
        f = done[idx].float().to(self.device)
        xy = root_xy[idx].to(self.device) if root_xy is not None else torch.zeros((take, 2), device=self.device)
        cxy = crowd_xy[idx].to(self.device) if crowd_xy is not None else None
        pz = (
            s[:, self.pelvis_z_idx : self.pelvis_z_idx + 1]
            if self.pelvis_z_idx < s.shape[1]
            else torch.ones((take, 1), device=self.device)
        )
        g = self.geom.query(xy, pz, crowd_xy=cxy)

        self.model.in_rms.update(torch.cat([s, a, g], dim=-1))
        self.model.delta_rms.update(ns - s)

        end = self.buf_pos + take
        if end <= self.capacity:
            sl = slice(self.buf_pos, end)
            self.buf_s[sl], self.buf_a[sl], self.buf_ns[sl] = s, a, ns
            self.buf_r[sl], self.buf_f[sl], self.buf_xy[sl], self.buf_g[sl] = r, f, xy, g
        else:
            first = self.capacity - self.buf_pos
            rem = take - first
            self.buf_s[self.buf_pos :], self.buf_a[self.buf_pos :], self.buf_ns[self.buf_pos :] = (
                s[:first],
                a[:first],
                ns[:first],
            )
            self.buf_r[self.buf_pos :], self.buf_f[self.buf_pos :] = r[:first], f[:first]
            self.buf_xy[self.buf_pos :], self.buf_g[self.buf_pos :] = xy[:first], g[:first]
            self.buf_s[:rem], self.buf_a[:rem], self.buf_ns[:rem] = s[first:], a[first:], ns[first:]
            self.buf_r[:rem], self.buf_f[:rem] = r[first:], f[first:]
            self.buf_xy[:rem], self.buf_g[:rem] = xy[first:], g[first:]
        self.buf_pos = end % self.capacity
        self.buf_n = min(self.capacity, self.buf_n + take)

    def fit_steps(self, steps: int = 4, batch_size: int = 512) -> float:
        """Run a few online SGD steps on `RingWorldModel` from real transitions in the buffer."""
        if self.buf_n < 32:
            return 0.0
        bs = min(batch_size, self.buf_n)
        loss_sum = 0.0
        for _ in range(max(1, steps)):
            idx = torch.randint(0, self.buf_n, (bs,), device=self.device)
            pred_ns, pred_r, fall_logit = self.model(self.buf_s[idx], self.buf_a[idx], self.buf_g[idx])
            s_err = (pred_ns - self.buf_ns[idx]).pow(2).mean(dim=-1)
            r_err = (pred_r - self.buf_r[idx]).pow(2)
            f_err = nn.functional.binary_cross_entropy_with_logits(fall_logit, self.buf_f[idx], reduction="none")
            per_sample = s_err + 0.25 * r_err + 0.1 * f_err
            if self.median_grad_clip > 0.0:
                per_sample = per_sample * median_clip_sample_weights(per_sample, self.median_grad_clip)
            loss = per_sample.mean()
            self.opt.zero_grad(set_to_none=True)
            loss.backward()
            clip_grad_median_relative_(
                list(self.model.parameters()), self.median_grad_clip, self._grad_hist, max_norm=1.0
            )
            self.opt.step()
            loss_sum += float(loss.detach())
        return loss_sum / max(1, steps)

    def shac_update(self, ppo, crowd_xy: torch.Tensor | None = None) -> Dict[str, float]:
        """SuperMimic-style SHAC analytic BPTT update through RingWorldModel with soft survival weights."""
        if self.buf_n < 32:
            return {"wm_loss": 0.0, "wm_imag_return": 0.0, "wm_imag_fall": 0.0}
        wm_loss = self.fit_steps()
        B = min(self.branches, self.buf_n)
        idx = torch.randint(0, self.buf_n, (B,), device=self.device)
        init_s = self.buf_s[idx].detach()
        init_xy = self.buf_xy[idx].detach()
        clip = ppo.cfg.obs_clip

        # Freeze world model and critic parameters during actor BPTT so only actor receives analytic gradients.
        wm_req = [p.requires_grad for p in self.model.parameters()]
        crit_req = [p.requires_grad for p in ppo.model.critic.parameters()]
        for p in self.model.parameters():
            p.requires_grad_(False)
        for p in ppo.model.critic.parameters():
            p.requires_grad_(False)
        try:

            def _policy_fn(s: torch.Tensor, _t: int) -> torch.Tensor:
                x = ppo.obs_rms.normalize(s, clip)
                return ppo.model.actor(x)

            roll = imagine_rollout_diff(
                self.model,
                _policy_fn,
                init_s,
                init_xy,
                self.geom,
                horizon=self.horizon,
                pelvis_z_idx=self.pelvis_z_idx,
                crowd_xy=crowd_xy,
                dt=self.dt,
            )
            final_v = (
                ppo.model.critic(ppo.obs_rms.normalize(roll["final_state"], clip)).squeeze(-1).clamp(-150.0, 150.0)
            )
            shac_ret = shac_imagined_return(
                roll["rewards"],
                roll["survival"],
                roll["final_survival"],
                final_v,
                gamma=float(ppo.cfg.gamma),
            )
            shac_loss = -self.coef * shac_ret.mean()
            if torch.isfinite(shac_loss):
                actor_params = list(ppo.model.actor.parameters())
                ppo.opt.zero_grad(set_to_none=True)
                shac_loss.backward()
                if self.median_grad_clip > 0.0:
                    clip_grad_median_relative_(
                        actor_params,
                        self.median_grad_clip,
                        self._shac_grad_hist,
                        max_norm=float(ppo.cfg.max_grad_norm),
                    )
                else:
                    nn.utils.clip_grad_norm_(actor_params, float(ppo.cfg.max_grad_norm))
                ppo.opt.step()
            return {
                "wm_loss": wm_loss,
                "wm_imag_return": float(shac_ret.detach().mean().item()),
                "wm_imag_fall": float(roll["fall_prob"].detach().mean().item()),
            }
        finally:
            for p, req in zip(self.model.parameters(), wm_req):
                p.requires_grad_(req)
            for p, req in zip(ppo.model.critic.parameters(), crit_req):
                p.requires_grad_(req)

    def dyna_update(self, ppo, crowd_xy: torch.Tensor | None = None) -> Dict[str, float]:
        """Branch imagined TGI rollouts from real states and apply one conservative auxiliary PPO or SHAC step."""
        if self.shac:
            return self.shac_update(ppo, crowd_xy=crowd_xy)
        if self.buf_n < 32:
            return {"wm_loss": 0.0, "wm_imag_return": 0.0, "wm_imag_fall": 0.0}
        wm_loss = self.fit_steps()
        B = min(self.branches, self.buf_n)
        idx = torch.randint(0, self.buf_n, (B,), device=self.device)
        init_s = self.buf_s[idx]
        init_xy = self.buf_xy[idx]
        clip = ppo.cfg.obs_clip

        def _policy_act(s: torch.Tensor) -> torch.Tensor:
            x = ppo.obs_rms.normalize(s, clip)
            return ppo.model.dist(x).sample()

        # Collect imagined H-step rollout under current policy (no obs_rms mutation).
        H = self.horizon
        s = init_s.clone()
        xy = init_xy.clone()
        s_seq = torch.zeros((H, B, init_s.shape[1]), device=self.device)
        a_seq = torch.zeros((H, B, self.model.act_dim), device=self.device)
        r_seq = torch.zeros((H, B), device=self.device)
        f_seq = torch.zeros((H, B), device=self.device)
        with torch.no_grad():
            for t in range(H):
                s_seq[t] = s
                a = _policy_act(s)
                a_seq[t] = a
                pz = (
                    s[:, self.pelvis_z_idx : self.pelvis_z_idx + 1]
                    if self.pelvis_z_idx < s.shape[1]
                    else torch.ones((B, 1), device=self.device)
                )
                g = self.geom.query(xy, pz, crowd_xy=crowd_xy)
                nxt_s, rew, fall_logit = self.model(s, a, g)
                xy_next = xy + nxt_s[:, 0:2] * self.dt
                xy_proj, pz_proj, v_proj = self.geom.project(
                    xy_next,
                    nxt_s[:, self.pelvis_z_idx : self.pelvis_z_idx + 1] if self.pelvis_z_idx < nxt_s.shape[1] else pz,
                    nxt_s[:, 0:2],
                )
                nxt_s = nxt_s.clone()
                if self.pelvis_z_idx < nxt_s.shape[1]:
                    nxt_s[:, self.pelvis_z_idx : self.pelvis_z_idx + 1] = pz_proj
                if v_proj is not None:
                    nxt_s[:, 0:2] = v_proj
                r_seq[t] = rew.clamp(-5.0, 5.0)
                f_seq[t] = torch.sigmoid(fall_logit)
                s, xy = nxt_s, xy_proj

            # Bootstrap conservatively from clamped critic predictions so imagined rollouts never feed critic divergence.
            last_v = ppo.model.critic(ppo.obs_rms.normalize(s, clip)).squeeze(-1).clamp(-150.0, 150.0)
            ret = torch.zeros((H, B), device=self.device)
            g_acc = last_v
            for t in reversed(range(H)):
                nonterm = (1.0 - f_seq[t]).clamp(0.0, 1.0)
                g_acc = (r_seq[t] + ppo.cfg.gamma * nonterm * g_acc).clamp(-150.0, 150.0)
                ret[t] = g_acc
            x_flat = ppo.obs_rms.normalize(s_seq.reshape(H * B, -1), clip)
            a_flat = a_seq.reshape(H * B, -1)
            old_logp, _, old_v, _, _ = ppo.model.evaluate(x_flat, a_flat)
            adv = ret.reshape(-1) - old_v.clamp(-150.0, 150.0)
            adv = (adv - adv.mean()) / (adv.std() + 1e-8)

        # Actor-only auxiliary Dyna step: keep the critic trained strictly on real MuJoCo returns to prevent value drift.
        logp, ent, _, _, _ = ppo.model.evaluate(x_flat, a_flat)
        ratio = torch.exp((logp - old_logp).clamp(-2.0, 2.0))
        surr = -torch.min(ratio * adv, ratio.clamp(1.0 - ppo.cfg.clip, 1.0 + ppo.cfg.clip) * adv).mean()
        dyna_loss = self.coef * (surr - ppo.cfg.entropy_coef * ent.mean())
        if torch.isfinite(dyna_loss):
            actor_params = list(ppo.model.actor.parameters()) + [ppo.model.log_std]
            ppo.opt.zero_grad(set_to_none=True)
            dyna_loss.backward()
            nn.utils.clip_grad_norm_(actor_params, ppo.cfg.max_grad_norm)
            ppo.opt.step()
        return {
            "wm_loss": wm_loss,
            "wm_imag_return": float(ret[0].mean().item()),
            "wm_imag_fall": float(f_seq.mean().item()),
        }

    def state_dict(self) -> Dict[str, object]:
        """Serialize RingWorldModel weights, normalizers, and optimizer state for checkpoint persistence."""
        return {
            "model": self.model.state_dict(),
            "in_rms": self.model.in_rms.state_dict(),
            "delta_rms": self.model.delta_rms.state_dict(),
            "opt": self.opt.state_dict(),
            "grad_hist": list(self._grad_hist),
        }

    def load_state_dict(self, sd: Dict[str, object]) -> None:
        """Restore persisted RingWorldModel weights, normalizers, and optimizer state on resume."""
        self.model.load_state_dict(sd["model"])  # type: ignore[arg-type]
        if "in_rms" in sd:
            self.model.in_rms.load_state_dict(sd["in_rms"])  # type: ignore[arg-type]
        if "delta_rms" in sd:
            self.model.delta_rms.load_state_dict(sd["delta_rms"])  # type: ignore[arg-type]
        if "opt" in sd:
            try:
                self.opt.load_state_dict(sd["opt"])  # type: ignore[arg-type]
            except Exception:
                pass
        if "grad_hist" in sd:
            self._grad_hist = [float(x) for x in sd["grad_hist"]]  # type: ignore[union-attr]


def collect_mujoco_transitions(
    xml: str, cfg: dict, ring_geom: RingGeometry, episodes: int = 6, steps_per_ep: int = 50, seed: int = 0
) -> Tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """Collect real C MuJoCo transitions from Solo for training/validating RingWorldModel."""
    from tools.footwork_c import WALK, Solo

    solo = Solo(xml, cfg, seed=seed)
    rng = np.random.default_rng(seed)
    S, A, NS, R, F, G = [], [], [], [], [], []
    for _ in range(episodes):
        solo.reset(WALK, noise=True, cmd=(float(rng.uniform(-0.4, 0.8)), float(rng.uniform(-0.4, 0.4)), 0.0))
        for _ in range(steps_per_ep):
            obs = solo.observe().astype(np.float32)
            xy = torch.tensor(solo.d.xpos[solo.pelvis][:2][None, :], dtype=torch.float32)
            pz = torch.tensor([[float(solo.d.xpos[solo.pelvis][2])]], dtype=torch.float32)
            gf = ring_geom.query(xy, pz)[0].numpy()
            act = rng.uniform(-0.4, 0.4, size=solo.A).astype(np.float32)
            solo.step(act)
            nxt = solo.observe().astype(np.float32)
            fell = 1.0 if float(solo.d.xpos[solo.pelvis][2]) < 0.55 * solo.stand else 0.0
            rew = float(solo.d.xpos[solo.pelvis][2] / max(solo.stand, 1e-3)) - 2.0 * fell
            S.append(obs)
            A.append(act)
            NS.append(nxt)
            R.append(rew)
            F.append(fell)
            G.append(gf)
            if fell > 0.5:
                break
    return (
        np.asarray(S, dtype=np.float32),
        np.asarray(A, dtype=np.float32),
        np.asarray(NS, dtype=np.float32),
        np.asarray(R, dtype=np.float32),
        np.asarray(F, dtype=np.float32),
        np.asarray(G, dtype=np.float32),
    )


@torch.no_grad()
def screen_reward_candidates(
    model: RingWorldModel,
    seed_states: torch.Tensor,
    policy_fn: Callable[[torch.Tensor], torch.Tensor],
    candidates: Sequence[Dict[str, float]],
    ring_geom: RingGeometry | None = None,
    horizon: int = 24,
) -> List[Dict[str, float]]:
    """Fast Dyna-style pre-screener: evaluates candidate reward recipes over imagined rollouts
    on CPU or a 6 GB GPU in seconds to prune unstable hyperparameter sets before spending GPU hours."""
    geom = ring_geom or RingGeometry()
    dev = next(model.parameters()).device
    s0 = seed_states.to(dev)
    B = s0.shape[0]
    results: List[Dict[str, float]] = []

    for idx, cand in enumerate(candidates):
        s = s0.clone()
        act_scale = float(cand.get("action_scale", 1.0))
        rate_w = float(cand.get("action_rate_w", 0.02))
        fall_pen = float(cand.get("fall_penalty", 2.0))
        prev_a = torch.zeros((B, model.act_dim), device=dev)
        total_ret = torch.zeros(B, device=dev)
        falls = torch.zeros(B, device=dev)
        for _ in range(max(1, horizon)):
            a = torch.clamp(policy_fn(s) * act_scale, -3.0, 3.0)
            xy = s[:, :2] if s.shape[-1] >= 2 else torch.zeros((B, 2), device=dev)
            pz = s[:, 2:3] if s.shape[-1] >= 3 else torch.ones((B, 1), device=dev) * 0.9
            gf = geom.query(xy, pz)
            nxt, rew, fall_logit = model(s, a, gf)
            fall_prob = torch.sigmoid(fall_logit)
            rate_pen = (a - prev_a).pow(2).mean(dim=-1) * rate_w
            total_ret += rew - rate_pen - fall_pen * fall_prob
            falls += fall_prob
            prev_a = a
            s = nxt
        results.append(
            {
                "candidate": float(idx),
                "imagined_return": float(total_ret.mean().item()),
                "expected_falls": float(falls.mean().item()),
                "action_scale": act_scale,
                "action_rate_w": rate_w,
                "fall_penalty": fall_pen,
            }
        )
    results.sort(key=lambda r: r["imagined_return"], reverse=True)
    return results


def main(argv: Sequence[str] | None = None) -> Dict[str, float]:
    ap = argparse.ArgumentParser(description="Fit a ring-grounded TGI/NDMGym dynamics surrogate on PoBox transitions.")
    ap.add_argument("--xml", default=os.path.join(HERE, "models", "v3", "matt_solo.xml"))
    ap.add_argument("--episodes", type=int, default=6)
    ap.add_argument("--steps", type=int, default=50)
    ap.add_argument("--epochs", type=int, default=25)
    ap.add_argument("--device", default="cuda" if torch.cuda.is_available() else "cpu")
    ap.add_argument("--seed", type=int, default=0)
    args = ap.parse_args(argv)

    xml = args.xml if (os.path.isabs(args.xml) or os.path.exists(args.xml)) else os.path.join(HERE, args.xml)
    name = os.path.basename(xml).replace("_solo.xml", "").replace(".xml", "")
    cfg = json.load(open(os.path.join(os.path.dirname(xml), f"{name}_policy_config.json"), encoding="utf-8"))
    geom = RingGeometry(ring_half=float(cfg.get("ring_half", 3.05)))
    S, A, NS, R, F, G = collect_mujoco_transitions(xml, cfg, geom, args.episodes, args.steps, args.seed)
    model = RingWorldModel(S.shape[-1], A.shape[-1])
    t0 = time.time()
    stats = fit_world_model(model, S, A, NS, R, F, G, epochs=args.epochs, device=args.device, seed=args.seed)
    stats["elapsed_s"] = round(time.time() - t0, 2)
    print(
        f"[world_model] {name}: {int(stats['transitions'])} transitions | "
        f"loss {stats['loss_start']:.4f}->{stats['loss_end']:.4f} | "
        f"1-step MSE {stats['one_step_mse']:.5f} in {stats['elapsed_s']:.1f}s"
    )
    return stats


if __name__ == "__main__":
    main()
