"""GPU-vectorised Free-for-All crowd boxing environment (Phase F1 / F2 / F3).

    python train_box.py --stage crowd --xml models/crowd/crowd_4_matt.xml \
        --resume checkpoints/ship/matt.pt checkpoints/ship/nick.pt checkpoints/ship/zombie.pt checkpoints/ship/sokol.pt \
        --freeze nick zombie sokol --seek-w 0.35 --ropes-start 0.7 --daze

Supports K >= 3 solid fighters in the 6.1 m ring (`f0_`, `f1_`, ..., `f{K-1}_` prefixes):
  - Same 103-float observation contract as `BoxingEnv` / `MjBoxer.cs` / `FreeForAll.cs`, so shipped
    match policies drop in unchanged as frozen crowd opponents and trained learners drop straight
    into `Melee.unity`.
  - Every control step, each fighter re-picks its target opponent as the nearest standing opponent
    with PoBox's exact `0.4 m` switch margin (F1).
  - Reward includes `--seek-w` for closing on the current target outside punching range (F2),
    standard hit/block/taken/upright/posture terms, and charges third-body contact purely through
    the falls it causes (`fall_penalty`).
  - Episodes start from the ropes (`--ropes-start` share, randomized slots facing the center) or
    mid-melee scattered positions inside the ring (F3).
"""

from __future__ import annotations

import json
import math
import os
from typing import Dict

import mujoco
import mujoco_warp as mjw
import torch
import warp as wp

from .math3d import quat_rotate_inverse, quat_yaw, to_heading
from .reward_config import penalties


def _config_for(xml_path: str) -> dict:
    stem = os.path.splitext(xml_path)[0]
    p = stem + "_policy_config.json"
    if not os.path.exists(p):
        raise FileNotFoundError(f"Missing crowd policy config {p}")
    with open(p, encoding="utf-8") as fh:
        return json.load(fh)


class CrowdEnv:
    """Multi-boxer (K >= 3) solid-ring Free-for-All training environment on MuJoCo Warp."""

    TERMS = [
        "alive",
        "upright",
        "height",
        "face",
        "range",
        "seek",
        "hit",
        "taken",
        "block",
        "lin_z",
        "ang",
        "act",
        "rate",
        "energy",
        "qvel",
        "limit",
        "slip",
        "stance",
        "legs",
        "lean",
        "fall",
    ]
    MODE = "crowd"

    def __init__(
        self,
        xml_path: str,
        num_envs: int,
        device: str = "cuda:0",
        seed: int = 1,
        action_scale: float = 0.5,
        action_clip: float = 3.0,
        control_decimation: int = 4,
        episode_len_s: float = 15.0,
        obs_noise: float = 0.0,
        hit_w: float = 1.5,
        taken_w: float = 1.0,
        fall_penalty: float = 12.0,
        block_w: float = 0.25,
        seek_w: float = 0.35,
        ropes_start: float = 0.7,
        switch_margin: float = 0.4,
        daze: bool = True,
        daze_tau: float = 3.5,
        daze_lo: float = 9.0,
        daze_hi: float = 26.0,
        daze_weak: float = 0.7,
        daze_body: float = 0.45,
        legs_out_s: float = 1.2,
        speed_limit: bool = True,
        fatigue_j: float = 0.0,
        fatigue_ceiling: bool = False,
        action_filter: float = 0.0,
        obs_state: bool = False,
        nconmax: int = 256,
        njmax: int = 768,
        verbose: bool = False,
        **_ignored,
    ):
        wp.init()
        wp.config.verbose_warnings = verbose
        wp.set_device("cpu" if device == "cpu" else device)

        self.device = device
        self.xml_path = os.path.abspath(xml_path)
        self.cfg = _config_for(self.xml_path)
        self.N = int(num_envs)
        self.decimation = int(control_decimation)
        self.action_scale = float(action_scale)
        self.action_clip = float(action_clip)
        self.obs_noise = float(obs_noise)
        self.hit_w = float(hit_w)
        self.taken_w = float(taken_w)
        self.fall_penalty = float(fall_penalty)
        self.block_w = float(block_w)
        self.seek_w = float(seek_w)
        self.ropes_start = float(ropes_start)
        self.switch_margin = float(switch_margin)
        self.daze_on = bool(daze)
        self.daze_tau, self.daze_lo, self.daze_hi = float(daze_tau), float(daze_lo), float(daze_hi)
        self.daze_weak, self.daze_body, self.legs_out_s = float(daze_weak), float(daze_body), float(legs_out_s)
        self.speed_limit = bool(speed_limit)
        self.fatigue_j = float(fatigue_j)
        self.fatigue_on = bool(fatigue_j > 0.0)
        self.fatigue_ceiling = bool(fatigue_ceiling)
        self.action_filter = float(action_filter)
        self.obs_state = bool(obs_state)
        self.brain = "match"
        self.effort_scale = 1.0
        self.hit_cap = 9.0
        self.rearm_m = 0.30

        self.names = list(self.cfg["names"])
        self.cfgs = list(self.cfg["fighters"])
        self.prefixes = list(self.cfg.get("prefixes") or [f"f{k}_" for k in range(len(self.names))])
        self.K = len(self.names)
        if self.K < 3:
            raise ValueError(f"CrowdEnv requires K >= 3 fighters, got {self.K}")
        self.limited = [self.speed_limit] * self.K
        self.fatigue_j_k = [self.fatigue_j] * self.K
        self.tires = [self.fatigue_on] * self.K
        self.act_filter_k = [self.action_filter] * self.K
        self.delay_lo_k = [0] * self.K
        self.delay_hi_k = [0] * self.K
        self.spar = True
        self.hetero = True
        self.mode = self.MODE

        m = mujoco.MjModel.from_xml_path(self.xml_path)
        self.m = m
        self.dt = float(m.opt.timestep) * self.decimation
        self.max_steps = max(1, int(round(episode_len_s / self.dt)))
        self.ring_half = float(self.cfg.get("ring_half", 3.05))
        self.order = list(self.cfg["joint_order"])
        self.A = len(self.order)
        self.base_obs_dim = 100
        self.obs_dim = 103  # 100 base + 3 state slots (matching BoxingEnv / MjBoxer.cs)

        # Optional per-joint speed-limit passive damping (matching footwork_c / BoxingEnv)
        if speed_limit:
            J_OBJ = mujoco.mjtObj.mjOBJ_JOINT
            for p, c in zip(self.prefixes, self.cfgs):
                vl = c.get("velocity_limit")
                if not isinstance(vl, list):
                    continue
                fl = c.get("force_hi") or c.get("force_limit")
                for a_idx, (jn, v_max) in enumerate(zip(self.order, vl)):
                    jid = mujoco.mj_name2id(m, J_OBJ, p + jn)
                    if jid >= 0 and float(v_max) > 0:
                        dof = int(m.jnt_dofadr[jid])
                        fmax = float(fl[a_idx]) if fl else 60.0
                        m.dof_damping[dof] = max(float(m.dof_damping[dof]), fmax / float(v_max))

        d0 = mujoco.MjData(m)
        mujoco.mj_resetDataKeyframe(m, d0, 0)
        mujoco.mj_forward(m, d0)

        self.mw = mjw.put_model(m)
        self.dw = mjw.put_data(m, d0, nworld=self.N, nconmax=nconmax, njmax=njmax)

        self.qpos = wp.to_torch(self.dw.qpos)
        self.qvel = wp.to_torch(self.dw.qvel)
        self.ctrl = wp.to_torch(self.dw.ctrl)
        self.xpos = wp.to_torch(self.dw.xpos)
        self.xquat = wp.to_torch(self.dw.xquat)
        self.geom_xpos = wp.to_torch(self.dw.geom_xpos)
        self.geom_xquat = wp.to_torch(self.dw.geom_xquat)
        self.act_force = wp.to_torch(self.dw.actuator_force)
        self.ctrl_kp = wp.to_torch(self.mw.actuator_gainprm)[:, :, 0]
        self.ctrl_kv = wp.to_torch(self.mw.actuator_biasprm)[:, :, 2]

        self.gen = torch.Generator(device=device).manual_seed(int(seed))
        L = lambda x: torch.tensor(x, device=device, dtype=torch.long)
        F = lambda x: torch.tensor(x, device=device, dtype=torch.float32)

        B, G, J = mujoco.mjtObj.mjOBJ_BODY, mujoco.mjtObj.mjOBJ_GEOM, mujoco.mjtObj.mjOBJ_JOINT
        self.pelvis = L([mujoco.mj_name2id(m, B, p + "pelvis") for p in self.prefixes])
        self.g_head = L([mujoco.mj_name2id(m, G, p + "head_geom") for p in self.prefixes])
        self.g_torso = L([mujoco.mj_name2id(m, G, p + "torso_geom") for p in self.prefixes])
        self.g_glove = L([[mujoco.mj_name2id(m, G, p + f"glove_{s}") for s in "lr"] for p in self.prefixes])
        self.g_foot = L([[mujoco.mj_name2id(m, G, p + f"foot_{s}_geom") for s in "lr"] for p in self.prefixes])
        self.g_forearm = L([[mujoco.mj_name2id(m, G, p + f"forearm_{s}_geom") for s in "lr"] for p in self.prefixes])

        rq, rv, jq, jv = [], [], [], []
        for p in self.prefixes:
            r = mujoco.mj_name2id(m, J, p + "root")
            rq.append(int(m.jnt_qposadr[r]))
            rv.append(int(m.jnt_dofadr[r]))
            js = [mujoco.mj_name2id(m, J, p + n) for n in self.order]
            jq.append([int(m.jnt_qposadr[j]) for j in js])
            jv.append([int(m.jnt_dofadr[j]) for j in js])
        self.root_q = L(rq)
        self.root_v = L(rv)
        self.jq = L(jq)  # (K, A)
        self.jv = L(jv)  # (K, A)

        self.key_qpos = F(m.key_qpos[0].copy())
        self.default_joint = self.key_qpos[self.jq]  # (K, A)
        self.stand = F([float(c["stand_height"]) for c in self.cfgs])  # (K,)
        self.lo = F([c["lower"] for c in self.cfgs])  # (K, A)
        self.hi = F([c["upper"] for c in self.cfgs])  # (K, A)
        self.scale_j = F([c.get("action_scale_j", [self.action_scale] * self.A) for c in self.cfgs])  # (K, A)
        self.s_range = F([float((c.get("style") or {}).get("range", 0.90)) for c in self.cfgs])  # (K,)

        self.r_glove = F([float(m.geom_size[int(self.g_glove[k, 0]), 0]) for k in range(self.K)])  # (K,)
        self.r_head = F([float(m.geom_size[int(self.g_head[k]), 0]) for k in range(self.K)])  # (K,)
        self.r_torso = F([float(m.geom_size[int(self.g_torso[k]), 0]) for k in range(self.K)])  # (K,)
        self.half_torso = F([float(m.geom_size[int(self.g_torso[k]), 1]) for k in range(self.K)])  # (K,)
        self.foot_size = F(
            [[[float(v) for v in m.geom_size[int(self.g_foot[k, f])]] for f in range(2)] for k in range(self.K)]
        )
        self.leg_idx = L([i for i, n in enumerate(self.order) if n.split("_")[0] in ("hip", "knee", "ankle")])

        self.base_kp = F(m.actuator_gainprm[: self.K * self.A, 0].copy()).reshape(self.K, self.A)
        self.base_kv = F(m.actuator_biasprm[: self.K * self.A, 2].copy()).reshape(self.K, self.A)
        self.pen = penalties("boxing")

        N, K, A = self.N, self.K, self.A
        z = lambda *s: torch.zeros(*s, device=device)
        self.step_count = z(N)
        self.episode_return = z(N, K)
        self.episode_len = z(N, K)
        self.last_action = z(N, K, A)
        self.prev_action = z(N, K, A)
        self.filt_action = z(N, K, A)
        self.target = torch.zeros(N, K, dtype=torch.long, device=device)
        self.down = torch.zeros(N, K, dtype=torch.bool, device=device)
        self.daze = z(N, K)
        self.legs_out = z(N, K)
        self.reserve = torch.ones(N, K, device=device)
        self.armed = torch.ones(N, K, 2, dtype=torch.bool, device=device)
        self.cool = z(N, K, 2)
        self.prev_closing = z(N, K, 2, 2)
        self.prev_glove = z(N, K, 2, 3)
        self.prev_head = z(N, K, 3)
        self.prev_body = z(N, K, 3)
        self.prev_foot_xy = z(N, K, 2, 2)
        self.head_vel = z(N, K, 3)

        self._f = {
            k: torch.zeros((), device=device)
            for k in ("steps", "done_n", "ret_sum", "len_sum", "fell_sum", "up_sum", "hits", "switches", "power_sum")
        }
        self._ft = {t: torch.zeros((), device=device) for t in self.TERMS}

    def _u(self, *shape, lo: float = 0.0, hi: float = 1.0) -> torch.Tensor:
        return torch.empty(*shape, device=self.device).uniform_(lo, hi, generator=self.gen)

    def _physics_forward(self) -> None:
        mjw.forward(self.mw, self.dw)
        wp.synchronize()

    def _physics_step(self) -> None:
        for _ in range(self.decimation):
            mjw.step(self.mw, self.dw)
        wp.synchronize()

    def _geom_xmat(self) -> torch.Tensor:
        w, x, y, z = self.geom_xquat.unbind(-1)
        return torch.stack(
            (
                1 - 2 * (y * y + z * z),
                2 * (x * y - w * z),
                2 * (x * z + w * y),
                2 * (x * y + w * z),
                1 - 2 * (x * x + z * z),
                2 * (y * z - w * x),
                2 * (x * z - w * y),
                2 * (y * z + w * x),
                1 - 2 * (x * x + y * y),
            ),
            -1,
        ).reshape(*w.shape, 3, 3)

    def _select_targets(self, pos_xy: torch.Tensor, reset_mask: torch.Tensor | None = None) -> torch.Tensor:
        """Pick nearest standing opponent per fighter with PoBox's `switch_margin` (0.4 m) hysteresis."""
        N, K = self.N, self.K
        # Pairwise XY distances (N, K, K)
        diff = pos_xy[:, :, None, :] - pos_xy[:, None, :, :]
        dist = diff.norm(dim=-1)
        eye = torch.eye(K, dtype=torch.bool, device=self.device)[None]
        invalid = eye | self.down[:, None, :].expand(N, K, K)

        masked = dist.masked_fill(invalid, 1e6)
        best = masked.argmin(dim=-1)  # (N, K)
        best_d = masked.gather(-1, best[..., None]).squeeze(-1)

        # If every other fighter is down, fall back to closest non-self body so obs stays finite.
        all_down = best_d > 1e5
        if all_down.any():
            fallback = dist.masked_fill(eye, 1e6).argmin(dim=-1)
            best = torch.where(all_down, fallback, best)
            best_d = dist.gather(-1, best[..., None]).squeeze(-1)

        cur = self.target
        cur_down = self.down.gather(-1, cur) | (cur == torch.arange(K, device=self.device)[None])
        cur_d = dist.gather(-1, cur[..., None]).squeeze(-1)
        keep = (~cur_down) & ((cur_d - best_d) < self.switch_margin)
        if reset_mask is not None:
            keep = keep & (~reset_mask[:, None])

        new_target = torch.where(keep, cur, best)
        switched = (new_target != cur) & (True if reset_mask is None else ~reset_mask[:, None])
        self.target = new_target
        return switched

    def _apply_reset(self, mask: torch.Tensor) -> None:
        K = self.K
        if not mask.any():
            return
        idx = torch.nonzero(mask, as_tuple=False).squeeze(-1)
        M = int(idx.numel())
        q = self.key_qpos[None].expand(M, -1).clone()
        r_rope = self.ring_half - 0.55

        # Decide per-world ropes start (F3) vs mid-melee scattered start
        use_ropes = self._u(M) < self.ropes_start
        # Random ring slot permutation per world
        perms = torch.argsort(self._u(M, K), dim=-1)
        ang_base = perms.float() * (2.0 * math.pi / K) + self._u(M, K, lo=-0.10, hi=0.10)
        c, s = torch.cos(ang_base), torch.sin(ang_base)
        mx = torch.maximum(c.abs(), s.abs()).clamp_min(1e-6)
        rx, ry = (c / mx) * r_rope, (s / mx) * r_rope

        # Mid-melee ring positions: circle of radius 1.1..1.7 m around center with jitter (never colliding at t=0)
        rad = self._u(M, K, lo=1.15, hi=1.75)
        mx_pos, my_pos = torch.cos(ang_base) * rad, torch.sin(ang_base) * rad

        px = torch.where(use_ropes[:, None], rx, mx_pos)
        py = torch.where(use_ropes[:, None], ry, my_pos)
        yaw = torch.atan2(-py, -px) + self._u(M, K, lo=-0.15, hi=0.15)

        for k in range(K):
            rq = int(self.root_q[k].item())
            q[:, rq] = px[:, k]
            q[:, rq + 1] = py[:, k]
            q[:, rq + 2] = float(self.stand[k].item()) + 0.002
            q[:, rq + 3] = torch.cos(yaw[:, k] * 0.5)
            q[:, rq + 4] = 0.0
            q[:, rq + 5] = 0.0
            q[:, rq + 6] = torch.sin(yaw[:, k] * 0.5)
            jq = self.jq[k]
            jitter = self._u(M, self.A, lo=-0.04, hi=0.04)
            q[:, jq] = torch.clamp(self.default_joint[k][None] + jitter, self.lo[k][None], self.hi[k][None])

        self.qpos[idx] = q
        self.qvel[idx] = 0.0
        self.ctrl[idx] = q[:, self.jq.reshape(-1)]

        self.step_count[idx] = 0.0
        self.episode_return[idx] = 0.0
        self.episode_len[idx] = 0.0
        self.last_action[idx] = 0.0
        self.prev_action[idx] = 0.0
        self.filt_action[idx] = 0.0
        self.down[idx] = False
        self.daze[idx] = 0.0
        self.legs_out[idx] = 0.0
        self.reserve[idx] = 1.0
        self.armed[idx] = True
        self.cool[idx] = 0.0
        self.prev_closing[idx] = 0.0

    def _reseed_trackers(self, mask: torch.Tensor) -> None:
        if not mask.any():
            return
        idx = torch.nonzero(mask, as_tuple=False).squeeze(-1)
        self.prev_glove[idx] = self.geom_xpos[idx][:, self.g_glove]
        self.prev_head[idx] = self.geom_xpos[idx][:, self.g_head]
        self.prev_body[idx] = self.geom_xpos[idx][:, self.g_torso]
        self.prev_foot_xy[idx] = self.geom_xpos[idx][:, self.g_foot, :2]
        self.head_vel[idx] = 0.0

    def _observe(self) -> torch.Tensor:
        N, K = self.N, self.K
        pos = self.xpos[:, self.pelvis]  # (N, K, 3)
        quat = self.xquat[:, self.pelvis]  # (N, K, 4)
        yaw = quat_yaw(quat)  # (N, K)

        rv = self.root_v
        lin_w = torch.stack([self.qvel[:, rv + i] for i in range(3)], -1)
        ang_w = torch.stack([self.qvel[:, rv + 3 + i] for i in range(3)], -1)
        lin_b = quat_rotate_inverse(quat, lin_w)
        ang_b = quat_rotate_inverse(quat, ang_w)
        grav_w = torch.tensor([0.0, 0.0, -1.0], device=self.device).expand(N, K, 3)
        grav_b = quat_rotate_inverse(quat, grav_w)

        jp = self.qpos[:, self.jq] - self.default_joint[None]
        jv = self.qvel[:, self.jv]

        # Foot contact from sole bottom height < 5 mm
        gxm = self._geom_xmat()
        f_pos = self.geom_xpos[:, self.g_foot]  # (N, K, 2, 3)
        f_rz = gxm[:, self.g_foot, 2, :].abs()  # (N, K, 2, 3)
        sole = f_pos[..., 2] - (f_rz * self.foot_size[None]).sum(-1)
        foot_c = (sole < 0.005).float()

        base_h = pos[..., 2:3]

        # Gather each fighter's current nearest standing target
        t = self.target  # (N, K)
        t3 = t[..., None].expand(N, K, 3)
        all_head = self.geom_xpos[:, self.g_head]  # (N, K, 3)
        all_body = self.geom_xpos[:, self.g_torso]  # (N, K, 3)
        all_glove = self.geom_xpos[:, self.g_glove]  # (N, K, 2, 3)

        t_head = all_head.gather(1, t3)
        t_body = all_body.gather(1, t3)
        t_hvel = self.head_vel.gather(1, t3)
        t_glove = all_glove.gather(1, t[..., None, None].expand(N, K, 2, 3))
        t_yaw = yaw.gather(1, t)

        rel = lambda p: to_heading(p - pos, yaw)
        rel2 = lambda p: to_heading(p - pos[:, :, None, :], yaw[:, :, None]).reshape(N, K, 6)

        own_gloves = rel2(all_glove)
        opp_gloves = rel2(t_glove)
        dy = t_yaw - yaw
        opp_face = torch.stack([torch.cos(dy), torch.sin(dy)], -1)
        # Match BoxingEnv / MjBoxer.Observation.cs: vector from fighter pelvis to ring centre in heading frame
        ring_xy = (to_heading(-pos, yaw)[..., :2] / self.ring_half).clamp(-100.0, 100.0)

        obs100 = torch.cat(
            [
                lin_b,
                ang_b,
                grav_b,
                jp,
                jv,
                self.last_action,
                foot_c,
                base_h,
                rel(t_head),
                rel(t_body),
                to_heading(t_hvel - lin_w, yaw),
                own_gloves,
                opp_gloves,
                opp_face,
                ring_xy,
            ],
            dim=-1,
        )
        if self.obs_state:
            own_dz = (self.daze / max(1e-3, self.daze_hi)).clamp(0.0, 1.0)
            opp_dz = own_dz.gather(1, t)
            state = torch.stack([self.reserve, own_dz, opp_dz], -1)
        else:
            state = torch.zeros(N, K, 3, device=self.device)

        obs = torch.cat([obs100, state], dim=-1).reshape(N * K, self.obs_dim)
        if self.obs_noise > 0.0:
            obs = obs + torch.randn(obs.shape, device=self.device, generator=self.gen) * self.obs_noise
        return obs

    def reset(self) -> torch.Tensor:
        all_mask = torch.ones(self.N, dtype=torch.bool, device=self.device)
        self._apply_reset(all_mask)
        self._physics_forward()
        self._reseed_trackers(all_mask)
        self._select_targets(self.xpos[:, self.pelvis, :2], reset_mask=all_mask)
        return self._observe()

    def step(self, action: torch.Tensor):
        N, K, A = self.N, self.K, self.A
        act = action.reshape(N, K, A).clamp(-self.action_clip, self.action_clip)
        if self.action_filter > 0.0:
            self.filt_action = (1.0 - self.action_filter) * act + self.action_filter * self.filt_action
            act_drive = self.filt_action
        else:
            act_drive = act

        # Daze drive weakening
        if self.daze_on:
            decay = math.exp(-self.dt / max(1e-3, self.daze_tau))
            self.daze = self.daze * decay
            self.legs_out = (self.legs_out - self.dt).clamp_min(0.0)
            share = ((self.daze - self.daze_lo) / max(1e-3, self.daze_hi - self.daze_lo)).clamp(0.0, 1.0)
            weak = torch.where(self.legs_out > 0.0, torch.zeros_like(share), 1.0 - self.daze_weak * share)
            targets = self.default_joint[None] + act_drive * self.scale_j[None] * weak[..., None]
        else:
            targets = self.default_joint[None] + act_drive * self.scale_j[None]

        targets = torch.clamp(targets, self.lo[None], self.hi[None])
        self.ctrl[:, : K * A] = targets.reshape(N, K * A)
        self._physics_step()
        self.step_count = self.step_count + 1.0

        pos = self.xpos[:, self.pelvis]
        quat = self.xquat[:, self.pelvis]
        yaw = quat_yaw(quat)
        rv = self.root_v
        lin_w = torch.stack([self.qvel[:, rv + i] for i in range(3)], -1)
        ang_w = torch.stack([self.qvel[:, rv + 3 + i] for i in range(3)], -1)
        ang_b = quat_rotate_inverse(quat, ang_w)
        grav_w = torch.tensor([0.0, 0.0, -1.0], device=self.device).expand(N, K, 3)
        grav_b = quat_rotate_inverse(quat, grav_w)
        upright = -grav_b[..., 2]

        # Down detection
        fell_now = (pos[..., 2] < self.stand[None] * 0.55) | (upright < 0.35)
        self.down = self.down | fell_now

        # Re-pick nearest standing opponent with 0.4 m switch margin
        switched = self._select_targets(pos[..., :2])
        t = self.target
        t3 = t[..., None].expand(N, K, 3)

        # Punch detection against current target
        all_glove = self.geom_xpos[:, self.g_glove]  # (N, K, 2, 3)
        all_head = self.geom_xpos[:, self.g_head]
        all_body = self.geom_xpos[:, self.g_torso]
        v_glove = (all_glove - self.prev_glove) / self.dt
        self.head_vel = (all_head - self.prev_head) / self.dt
        v_body_all = (all_body - self.prev_body) / self.dt

        t_head = all_head.gather(1, t3)
        t_body = all_body.gather(1, t3)
        t_vhead = self.head_vel.gather(1, t3)[:, :, None]
        t_vbody = v_body_all.gather(1, t3)[:, :, None]
        t_rhead = self.r_head[None].expand(N, K).gather(1, t)
        t_rbody = self.r_torso[None].expand(N, K).gather(1, t)

        def to_point(centre):
            to = centre[:, :, None] - all_glove
            d = to.norm(dim=-1)
            return d, to / d.clamp_min(1e-4)[..., None]

        d_head, n_head = to_point(t_head)
        d_body, n_body = to_point(t_body)
        rg = self.r_glove[None, :, None]
        gap = torch.stack([d_head - rg - t_rhead[..., None], d_body - rg - t_rbody[..., None]], -1)
        rel = torch.stack([((v_glove - t_vhead) * n_head).sum(-1), ((v_glove - t_vbody) * n_body).sum(-1)], -1)
        own = torch.stack([(v_glove * n_head).sum(-1), (v_glove * n_body).sum(-1)], -1)
        closing = torch.minimum(rel, own)
        speed = torch.maximum(closing, self.prev_closing).clamp(0.0, self.hit_cap)
        self.prev_closing = closing

        zone = gap.argmin(-1)
        nearest = gap.min(-1).values
        arriving = speed.gather(-1, zone[..., None]).squeeze(-1)
        self.cool = (self.cool - self.dt).clamp_min(0.0)
        landed = (nearest < 0.015) & self.armed & (arriving > 1.0) & (self.cool <= 0.0) & (~self.down[..., None])
        self.armed = (self.armed & ~landed) | (nearest > self.rearm_m)
        self.cool = torch.where(landed, torch.full_like(self.cool, 0.25), self.cool)

        hit_val = (landed.float() * arriving * torch.where(zone == 0, 1.5, 1.0)).sum(-1)  # (N, K)

        # Scatter incoming damage to whichever opponent was targeted
        taken_val = torch.zeros(N, K, device=self.device)
        daze_in = torch.zeros(N, K, device=self.device)
        raw_daze = (landed.float() * arriving * torch.where(zone == 0, 1.0, self.daze_body)).sum(-1)
        taken_val.scatter_add_(1, t, hit_val)
        daze_in.scatter_add_(1, t, raw_daze)
        if self.daze_on:
            self.daze = self.daze + daze_in
            go = (self.daze >= self.daze_hi) & (self.legs_out <= 0.0)
            self.legs_out = torch.where(go, torch.full_like(self.legs_out, self.legs_out_s), self.legs_out)

        # Geometry for seeking, facing, range, posture
        to_t = t_body[..., :2] - pos[..., :2]
        dist = to_t.norm(dim=-1)
        dir_t = to_t / dist.clamp_min(1e-4)[..., None]
        toward = (lin_w[..., :2] * dir_t).sum(-1)
        off = torch.atan2(to_t[..., 1], to_t[..., 0]) - yaw
        off = torch.atan2(torch.sin(off), torch.cos(off)).abs()

        jp = self.qpos[:, self.jq]
        jv = self.qvel[:, self.jv]
        tau = self.act_force[:, : K * A].reshape(N, K, A)
        away = jp - self.default_joint[None]
        f_xy = self.geom_xpos[:, self.g_foot, :2]
        foot_v = (f_xy - self.prev_foot_xy) / self.dt
        gxm = self._geom_xmat()
        f_rz = gxm[:, self.g_foot, 2, :].abs()
        foot_c = ((self.geom_xpos[:, self.g_foot, 2] - (f_rz * self.foot_size[None]).sum(-1)) < 0.005).float()
        foot_sep = (f_xy[:, :, 0] - f_xy[:, :, 1]).norm(dim=-1)

        r: Dict[str, torch.Tensor] = {}
        r["alive"] = torch.full((N, K), 0.25, device=self.device)
        r["upright"] = 0.8 * upright.clamp(0.0, 1.0)
        r["height"] = 0.6 * torch.exp(-(((pos[..., 2] - self.stand[None]) / 0.20) ** 2))
        r["face"] = 0.4 * torch.cos(off)
        r["range"] = 0.4 * torch.exp(-(((dist - self.s_range[None]) / 0.45) ** 2))
        r["seek"] = self.seek_w * toward.clamp(-1.0, 1.0) * (dist > self.s_range[None]).float()
        r["hit"] = self.hit_w * hit_val
        r["taken"] = -self.taken_w * taken_val
        r["block"] = torch.zeros(N, K, device=self.device)
        r["lin_z"] = -self.pen.get("lin_z", 0.05) * (lin_w[..., 2] ** 2) * self.effort_scale
        r["ang"] = -self.pen.get("ang", 0.02) * (ang_b[..., :2] ** 2).sum(-1) * self.effort_scale
        r["act"] = -self.pen.get("act", 0.004) * (act**2).sum(-1) * self.effort_scale
        r["rate"] = -self.pen.get("rate", 0.01) * ((act - self.prev_action) ** 2).sum(-1) * self.effort_scale
        r["energy"] = -self.pen.get("energy", 3e-5) * (tau * jv).abs().sum(-1) * self.effort_scale
        r["qvel"] = -self.pen.get("qvel", 1e-4) * (jv**2).sum(-1) * self.effort_scale
        margin = torch.minimum(jp - self.lo[None], self.hi[None] - jp)
        r["limit"] = -self.pen.get("limit", 0.05) * (0.05 - margin).clamp_min(0.0).sum(-1)
        r["slip"] = -self.pen.get("slip", 0.05) * ((foot_v**2).sum(-1) * foot_c).sum(-1)
        r["stance"] = -self.pen.get("stance", 0.2) * (0.18 - foot_sep).clamp_min(0.0)
        r["legs"] = -self.pen.get("legs", 0.02) * (away[:, :, self.leg_idx] ** 2).sum(-1)
        r["lean"] = -self.pen.get("lean", 0.2) * (grav_b[..., :2] ** 2).sum(-1)
        r["fall"] = -self.fall_penalty * fell_now.float()

        reward = sum(r.values())

        # Episode ends when learner (fighter 0) falls, fewer than 2 fighters remain standing, or timeout.
        timeout = self.step_count >= self.max_steps
        standing_n = (~self.down).sum(-1)
        learner_fell = self.down[:, 0]
        env_done = learner_fell | (standing_n <= 1) | timeout
        boot = timeout & ~learner_fell & (standing_n > 1)

        self.last_action = act
        self.prev_action = act
        self.prev_glove = all_glove.clone()
        self.prev_head = all_head.clone()
        self.prev_body = all_body.clone()
        self.prev_foot_xy = f_xy.clone()

        self.episode_return = self.episode_return + reward
        self.episode_len = self.episode_len + 1.0
        self._f["steps"] += float(N * K)
        self._f["up_sum"] += upright.sum()
        self._f["hits"] += landed.float().sum()
        self._f["switches"] += switched.float().sum()
        self._f["power_sum"] += (tau * jv).abs().sum()
        for tn, val in r.items():
            if tn in self._ft:
                self._ft[tn] += val.sum()

        if env_done.any():
            dmask = env_done[:, None].expand(N, K)
            self._f["done_n"] += dmask.float().sum()
            self._f["ret_sum"] += self.episode_return[dmask].sum()
            self._f["len_sum"] += self.episode_len[env_done].sum() * K
            self._f["fell_sum"] += self.down[dmask].float().sum()
            self._apply_reset(env_done)
            self._physics_forward()
            self._reseed_trackers(env_done)
            self._select_targets(self.xpos[:, self.pelvis, :2], reset_mask=env_done)

        obs = self._observe()
        expand = lambda x: x[:, None].expand(N, K).reshape(N * K)
        return obs, reward.reshape(N * K), expand(env_done), expand(boot)

    def get_stats(self) -> Dict[str, float]:
        s = max(float(self._f["steps"].item()), 1.0)
        dn = max(float(self._f["done_n"].item()), 1.0)
        out = {
            "ep_return": float(self._f["ret_sum"].item()) / dn,
            "ep_len_s": float(self._f["len_sum"].item()) / dn * self.dt,
            "fall_rate": float(self._f["fell_sum"].item()) / dn,
            "upright": float(self._f["up_sum"].item()) / s,
            "hits_per_s": float(self._f["hits"].item()) / (s * self.dt),
            "switches_per_min": float(self._f["switches"].item()) / (s * self.dt) * 60.0,
            "power_w": float(self._f["power_sum"].item()) / s,
        }
        for tn, val in self._ft.items():
            out[f"r_{tn}"] = float(val.item()) / s
        for buf in (self._f, self._ft):
            for v in buf.values():
                v.zero_()
        return out

    stats = get_stats
