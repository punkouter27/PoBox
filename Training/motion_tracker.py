"""Archetype motion-tracking teacher and fast distillation into PoBox's 103->21 ONNX policy.

Combines three ideas adapted directly to PoBox's 21-joint boxers (zero changes to Unity or the 103-obs interface):
  - SuperMimic / PartyMimic: fast single-GPU whole-body motion tracking conditioned on archetype boxing clips
    (slugger, infighter, outboxer, swarmer, getup) from tools/retarget_rgb_mocap.py.
  - NablaMimic: multistep action-target regression over K-step trajectory windows + per-sample median-relative
    gradient clipping so short rollout/clip windows train stably in seconds-to-minutes.
  - PoBox distillation: distills the phase-conditioned tracker straight into a standard 103-in / 21-out `PPO`
    checkpoint (`latest.pt` for `train_box.py --resume`) and `latest.onnx` (`MjBoxer`-ready).

    python motion_tracker.py --xml models/v2/trump_solo.xml --clips clips/boxing.npz --archetype infighter \
        --run-name track_trump_infighter --teacher-epochs 40 --student-epochs 40
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from typing import Dict, List, Sequence, Tuple

import mujoco
import numpy as np
import torch
import torch.nn as nn

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
if os.path.join(HERE, "tools") not in sys.path:
    sys.path.insert(0, os.path.join(HERE, "tools"))

from amp import BOXING_CLIPS, load_clips, place_lowest  # noqa: E402
from ppo import (  # noqa: E402
    PPO,
    PPOConfig,
    RunningMeanStd,
    clip_grad_median_relative_,
    export_onnx,
    mlp,
)
from retarget_clips import place  # noqa: E402
from tools.footwork_c import STAND, Solo  # noqa: E402
from train_distill import multistep_action_target_loss  # noqa: E402

OBS_DIM = 103
PHASE_DIM = 4  # sin(2pi*phase), cos(2pi*phase), clip_progress, velocity_hint


def build_tracking_windows(
    xml_path: str,
    cfg: dict,
    clips_path: str,
    archetype: str = "",
    horizon: int = 8,
    pd_vel_gain: float = 0.08,
) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Convert retargeted RGB MoCap / boxing clips into (obs_seq, phase_seq, act_target_seq) windows.

    Every observation is produced by `tools/footwork_c.py:Solo.observe()` so all 103 numbers match Unity's
    `MjBoxer.Observe` exactly. Target actions invert PoBox's PD mapping `q* = default + act * action_scale_j`
    with velocity lead compensation and clipping to `[-action_clip, action_clip]`.
    """
    solo = Solo(xml_path, cfg, seed=0)
    m, d = solo.m, solo.d
    order = list(cfg["joint_order"])
    clips, fps, ground = load_clips(clips_path, archetype=archetype)
    if not clips:
        raise ValueError(f"no clips found in {clips_path} (archetype={archetype!r})")

    action_clip = float(cfg.get("action_clip", 3.0))
    scale = np.maximum(solo.act_scale, 1e-4)
    dt = 1.0 / max(1.0, float(fps))
    obs_wins: List[np.ndarray] = []
    phase_wins: List[np.ndarray] = []
    act_wins: List[np.ndarray] = []

    for clip in clips.values():
        rows = (place_lowest if ground == "any" else place)(m, clip, order, prefix="a_")
        T = len(rows)
        if T < 3:
            continue
        obs_seq = np.zeros((T - 1, OBS_DIM), dtype=np.float32)
        phase_seq = np.zeros((T - 1, PHASE_DIM), dtype=np.float32)
        act_seq = np.zeros((T - 1, solo.A), dtype=np.float32)

        q0, q1 = m.qpos0.copy(), m.qpos0.copy()
        vel = np.zeros(m.nv, dtype=np.float64)
        solo.reset(STAND, noise=False)
        last_act = np.zeros(solo.A, dtype=np.float64)

        for i in range(T - 1):
            a_row, b_row = rows[i], rows[i + 1]
            q0[:7], q0[solo.jq] = a_row[:7], a_row[7:]
            q1[:7], q1[solo.jq] = b_row[:7], b_row[7:]
            mujoco.mj_differentiatePos(m, vel, dt, q0, q1)
            d.qpos[:] = q0
            d.qvel[:] = vel
            mujoco.mj_forward(m, d)
            solo.last = last_act.copy()
            obs_seq[i] = solo.observe().astype(np.float32)

            # Target next joint pose with mild velocity lead (PD feedforward) mapped into PoBox action space.
            q_target = np.clip(b_row[7:] + pd_vel_gain * vel[solo.jv], solo.lo, solo.hi)
            act = np.clip((q_target - solo.default) / scale, -action_clip, action_clip)
            act_seq[i] = act.astype(np.float32)
            last_act = act

            p = i / max(1, T - 2)
            speed_hint = float(np.linalg.norm(vel[0:2]))
            phase_seq[i] = np.array(
                [np.sin(2.0 * np.pi * p), np.cos(2.0 * np.pi * p), p, min(speed_hint, 3.0)], dtype=np.float32
            )

        K = max(1, min(int(horizon), len(obs_seq)))
        for start in range(0, len(obs_seq) - K + 1):
            obs_wins.append(obs_seq[start : start + K])
            phase_wins.append(phase_seq[start : start + K])
            act_wins.append(act_seq[start : start + K])

    if not obs_wins:
        raise ValueError(f"clips in {clips_path} were too short for horizon={horizon}")
    return (
        np.stack(obs_wins, axis=0),
        np.stack(phase_wins, axis=0),
        np.stack(act_wins, axis=0),
    )


class ArchetypeMotionTracker(nn.Module):
    """Phase-conditioned whole-body tracking teacher: (obs_103 + phase_4) -> 21 PD action targets."""

    def __init__(self, obs_dim: int = OBS_DIM, phase_dim: int = PHASE_DIM, act_dim: int = 21, hidden=(256, 256, 128)):
        super().__init__()
        self.obs_dim = obs_dim
        self.phase_dim = phase_dim
        self.act_dim = act_dim
        self.net = mlp(obs_dim + phase_dim, hidden, act_dim)

    def forward(self, obs_and_phase: torch.Tensor) -> torch.Tensor:
        return self.net(obs_and_phase)


def train_archetype_tracker(
    obs_wins: np.ndarray,
    phase_wins: np.ndarray,
    act_wins: np.ndarray,
    device: str = "cpu",
    epochs: int = 40,
    batch_size: int = 256,
    lr: float = 1e-3,
    vel_weight: float = 0.25,
    median_grad_clip: float = 5.0,
    seed: int = 0,
) -> Tuple[ArchetypeMotionTracker, RunningMeanStd, Dict[str, float]]:
    """Train the phase-conditioned motion tracker with multistep action-target regression."""
    torch.manual_seed(seed)
    N, K, D = obs_wins.shape
    P = phase_wins.shape[-1]
    A = act_wins.shape[-1]

    obs_t = torch.from_numpy(obs_wins).to(device)
    phase_t = torch.from_numpy(phase_wins).to(device)
    act_t = torch.from_numpy(act_wins).to(device)

    in_cat = torch.cat([obs_t, phase_t], dim=-1)
    rms = RunningMeanStd(D + P, device)
    rms.update(in_cat.reshape(-1, D + P))
    norm_in = rms.normalize(in_cat.reshape(-1, D + P), 10.0).reshape(N, K, D + P)

    tracker = ArchetypeMotionTracker(D, P, A).to(device)
    opt = torch.optim.Adam(tracker.parameters(), lr=lr)
    grad_hist: List[float] = []
    first_loss, last_loss = 0.0, 0.0

    for ep in range(max(1, epochs)):
        perm = torch.randperm(N, device=device)
        ep_loss, batches = 0.0, 0
        for i in range(0, N, batch_size):
            idx = perm[i : i + batch_size]
            loss = multistep_action_target_loss(
                tracker, norm_in[idx], act_t[idx], vel_weight=vel_weight, median_mult=median_grad_clip
            )
            opt.zero_grad(set_to_none=True)
            loss.backward()
            clip_grad_median_relative_(list(tracker.parameters()), median_grad_clip, grad_hist, max_norm=1.0)
            opt.step()
            ep_loss += float(loss.detach())
            batches += 1
        mean_l = ep_loss / max(1, batches)
        if ep == 0:
            first_loss = mean_l
        last_loss = mean_l

    return tracker, rms, {"teacher_loss_start": first_loss, "teacher_loss_end": last_loss, "windows": float(N)}


def distill_tracker_to_ppo(
    tracker: ArchetypeMotionTracker,
    tracker_rms: RunningMeanStd,
    obs_wins: np.ndarray,
    phase_wins: np.ndarray,
    device: str = "cpu",
    epochs: int = 40,
    batch_size: int = 256,
    lr: float = 5e-4,
    vel_weight: float = 0.25,
    median_grad_clip: float = 5.0,
    resume_pt: str = "",
    seed: int = 1,
) -> Tuple[PPO, Dict[str, float]]:
    """Distill the phase-conditioned teacher into a plain 103->21 PoBox PPO student ready for train_box & Unity."""
    torch.manual_seed(seed)
    N, K, D = obs_wins.shape
    P = phase_wins.shape[-1]
    A = tracker.act_dim

    obs_t = torch.from_numpy(obs_wins).to(device)
    phase_t = torch.from_numpy(phase_wins).to(device)
    with torch.no_grad():
        in_cat = torch.cat([obs_t, phase_t], dim=-1)
        x_t = tracker_rms.normalize(in_cat.reshape(-1, D + P), 10.0)
        y_teacher = tracker(x_t).reshape(N, K, A)

    student = PPO(D, A, 1, device, PPOConfig(init_std=0.35, median_grad_clip=median_grad_clip))
    if resume_pt:
        student.load(resume_pt)
    student.obs_rms.update(obs_t.reshape(-1, D))
    norm_obs = student.obs_rms.normalize(obs_t.reshape(-1, D), student.cfg.obs_clip).reshape(N, K, D)

    opt = torch.optim.Adam(student.model.actor.parameters(), lr=lr)
    grad_hist: List[float] = []
    first_loss, last_loss = 0.0, 0.0

    for ep in range(max(1, epochs)):
        perm = torch.randperm(N, device=device)
        ep_loss, batches = 0.0, 0
        for i in range(0, N, batch_size):
            idx = perm[i : i + batch_size]
            loss = multistep_action_target_loss(
                student.model.actor,
                norm_obs[idx],
                y_teacher[idx],
                vel_weight=vel_weight,
                median_mult=median_grad_clip,
            )
            opt.zero_grad(set_to_none=True)
            loss.backward()
            clip_grad_median_relative_(
                list(student.model.actor.parameters()), median_grad_clip, grad_hist, max_norm=1.0
            )
            opt.step()
            ep_loss += float(loss.detach())
            batches += 1
        mean_l = ep_loss / max(1, batches)
        if ep == 0:
            first_loss = mean_l
        last_loss = mean_l

    return student, {"student_loss_start": first_loss, "student_loss_end": last_loss}


def main(argv: Sequence[str] | None = None) -> Dict[str, object]:
    ap = argparse.ArgumentParser(description="Train archetype boxing motion tracker and distill to 103->21 PoBox ONNX.")
    ap.add_argument("--xml", required=True, help="solo boxer XML, e.g. models/v2/trump_solo.xml")
    ap.add_argument("--clips", default=BOXING_CLIPS, help="retargeted clip pack (.npz)")
    ap.add_argument("--archetype", default="", help="slugger | infighter | outboxer | swarmer | getup | '' (all)")
    ap.add_argument("--horizon", type=int, default=8, help="multistep action-target regression window K")
    ap.add_argument("--teacher-epochs", type=int, default=40)
    ap.add_argument("--student-epochs", type=int, default=40)
    ap.add_argument("--batch-size", type=int, default=256)
    ap.add_argument("--median-grad-clip", type=float, default=5.0)
    ap.add_argument("--student-resume", default="", help="optional 103-in PPO checkpoint to warm-start from")
    ap.add_argument("--device", default="cuda" if torch.cuda.is_available() else "cpu")
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--run-name", default="")
    ap.add_argument("--out-dir", default="")
    args = ap.parse_args(argv)

    xml = args.xml if (os.path.isabs(args.xml) or os.path.exists(args.xml)) else os.path.join(HERE, args.xml)
    name = os.path.basename(xml).replace("_solo.xml", "").replace(".xml", "")
    cfg_path = os.path.join(os.path.dirname(xml), f"{name}_policy_config.json")
    cfg = json.load(open(cfg_path, encoding="utf-8"))

    t0 = time.time()
    obs_w, phase_w, act_w = build_tracking_windows(xml, cfg, args.clips, archetype=args.archetype, horizon=args.horizon)
    tracker, rms, t_stats = train_archetype_tracker(
        obs_w,
        phase_w,
        act_w,
        device=args.device,
        epochs=args.teacher_epochs,
        batch_size=args.batch_size,
        median_grad_clip=args.median_grad_clip,
        seed=args.seed,
    )
    student, s_stats = distill_tracker_to_ppo(
        tracker,
        rms,
        obs_w,
        phase_w,
        device=args.device,
        epochs=args.student_epochs,
        batch_size=args.batch_size,
        median_grad_clip=args.median_grad_clip,
        resume_pt=args.student_resume,
        seed=args.seed + 1,
    )

    run_name = args.run_name or f"track_{name}_{args.archetype or 'all'}_{time.strftime('%Y%m%d_%H%M%S')}"
    out = args.out_dir or os.path.join(HERE, "checkpoints", run_name)
    os.makedirs(out, exist_ok=True)
    pt_path = os.path.join(out, f"latest_{name}.pt")
    onnx_path = os.path.join(out, "latest.onnx")
    student.save(
        pt_path,
        {
            "fighter": name,
            "mode": "motion_track_distill",
            "archetype": args.archetype or "all",
            "obs_dim": OBS_DIM,
            "act_dim": len(cfg["joint_order"]),
            "action_scale": float(cfg.get("action_scale", 0.5)),
            "clips": os.path.basename(args.clips),
        },
    )
    export_onnx(student, onnx_path, OBS_DIM, fixed_batch=False)
    summary = {
        "out": out,
        "checkpoint": pt_path,
        "onnx": onnx_path,
        "elapsed_s": round(time.time() - t0, 2),
        **t_stats,
        **s_stats,
    }
    print(
        f"[motion_tracker] {name} ({args.archetype or 'all'}): {int(t_stats['windows'])} windows, "
        f"teacher {t_stats['teacher_loss_start']:.4f}->{t_stats['teacher_loss_end']:.4f}, "
        f"student {s_stats['student_loss_start']:.4f}->{s_stats['student_loss_end']:.4f} in {summary['elapsed_s']:.1f}s"
    )
    return summary


if __name__ == "__main__":
    main()
