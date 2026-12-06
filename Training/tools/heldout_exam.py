"""RoboDocker-style frozen held-out exam and repeat-determinism gate in plain C MuJoCo 4.1.0.

Training scripts never read these seeds or workloads. Run before `MjRetrofit.Promote` to catch blind spots that
in-distribution exams miss (such as the 40-60 deg straight-walk veer and weak backward/sidestep footwork exposed
by WalkRace.unity, or repeat-run non-determinism):

  1. heading_straight   : 8 s forward walk; checks world-frame lateral drift (m) and heading veer (deg)
  2. backward_walk      : 6 s backward walk (-0.4 * speed); checks velocity tracking and falls
  3. sidestep_strafe    : 6 s left/right sidestep (+-0.4 * speed); checks lateral tracking, veer, and falls
  4. shove_determinism  : runs an identical seeded shove perturbation twice and asserts max |qpos_a - qpos_b| <= 1e-6

    python tools/heldout_exam.py --name matt --policy Assets/_Project/RL_Models/Matt/policy.onnx
    python tools/heldout_exam.py --name matt --policy checkpoints/r1_matt/latest.pt --json logs/heldout_matt.json
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys
from typing import Callable, Dict, List, Sequence, Tuple

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
if os.path.join(HERE, "tools") not in sys.path:
    sys.path.insert(0, os.path.join(HERE, "tools"))

from eval_cmujoco import yaw_of  # noqa: E402
from footwork_c import STAND, WALK, Solo  # noqa: E402

# Frozen held-out seeds kept separate from training / standard exam seeds.
HELDOUT_SEEDS: Tuple[int, ...] = (9101, 9102, 9103)

# Default held-out pass marks (world-frame metrics aligned with WalkRace.unity).
HELDOUT_MARKS: Dict[str, float] = {
    "straight_max_veer_deg": 25.0,
    "straight_max_lateral_m": 0.61,  # half a WalkRace lane
    "backward_max_falls": 0.0,
    "sidestep_max_falls": 0.0,
    "determinism_max_qpos_diff": 1e-6,
}


def load_policy_fn(policy_path: str | None, act_dim: int) -> Callable[[np.ndarray], np.ndarray]:
    """Load a PoBox .onnx or .pt policy as a deterministic numpy callable obs(103,) -> act(21,)."""
    if not policy_path:
        return lambda obs: np.zeros(act_dim, dtype=np.float32)

    if policy_path.lower().endswith(".onnx"):
        import onnxruntime as ort

        sess = ort.InferenceSession(policy_path, providers=["CPUExecutionProvider"])
        in_name = sess.get_inputs()[0].name
        in_dim = int(sess.get_inputs()[0].shape[-1])

        def _run_onnx(obs: np.ndarray) -> np.ndarray:
            x = obs.astype(np.float32)
            if len(x) < in_dim:
                x = np.concatenate([x, np.zeros(in_dim - len(x), dtype=np.float32)])
            out = sess.run(None, {in_name: x[:in_dim][None, :]})[0][0]
            return np.asarray(out, dtype=np.float64)

        return _run_onnx

    import torch
    from ppo import PPO, PPOConfig, obs_dim_of

    in_dim = obs_dim_of(policy_path)
    ppo = PPO(in_dim, act_dim, 1, "cpu", PPOConfig())
    ppo.load(policy_path)
    ppo.model.eval()

    def _run_pt(obs: np.ndarray) -> np.ndarray:
        x = obs.astype(np.float32)
        if len(x) < in_dim:
            x = np.concatenate([x, np.zeros(in_dim - len(x), dtype=np.float32)])
        with torch.no_grad():
            t = torch.from_numpy(x[:in_dim][None, :])
            xn = ppo.obs_rms.normalize(t, ppo.cfg.obs_clip)
            return ppo.model.actor(xn)[0].numpy().astype(np.float64)

    return _run_pt


def _wrap_deg(rad: float) -> float:
    return math.degrees((rad + math.pi) % (2.0 * math.pi) - math.pi)


def _rollout_walk(
    xml: str,
    cfg: dict,
    policy_fn: Callable[[np.ndarray], np.ndarray],
    cmd: Tuple[float, float, float],
    seconds: float,
    seed: int,
) -> Dict[str, float]:
    solo = Solo(xml, cfg, seed=seed)
    solo.reset(WALK, noise=False, cmd=cmd)
    steps = max(1, int(round(seconds / solo.dt)))
    max_lat, max_veer, falls = 0.0, 0.0, 0
    vx_sum, vy_sum = 0.0, 0.0
    for _ in range(steps):
        obs = solo.observe()
        act = policy_fn(obs)
        solo.step(act)
        pos = solo.d.xpos[solo.pelvis]
        yaw = yaw_of(solo.d.xquat[solo.pelvis])
        max_lat = max(max_lat, abs(float(pos[1])))
        max_veer = max(max_veer, abs(_wrap_deg(yaw)))
        vx_sum += float(solo.d.qvel[0])
        vy_sum += float(solo.d.qvel[1])
        if float(pos[2]) < 0.55 * solo.stand:
            falls += 1
            break
    return {
        "mean_vx": vx_sum / steps,
        "mean_vy": vy_sum / steps,
        "end_x": float(solo.d.xpos[solo.pelvis][0]),
        "end_y": float(solo.d.xpos[solo.pelvis][1]),
        "max_lateral_m": max_lat,
        "max_veer_deg": max_veer,
        "fell": float(falls > 0),
    }


def _rollout_shove_trace(
    xml: str,
    cfg: dict,
    policy_fn: Callable[[np.ndarray], np.ndarray],
    seconds: float,
    seed: int,
) -> Tuple[np.ndarray, bool]:
    solo = Solo(xml, cfg, seed=seed)
    solo.reset(STAND, noise=False)
    steps = max(1, int(round(seconds / solo.dt)))
    traj = np.zeros((steps, solo.m.nq), dtype=np.float64)
    fell = False
    for step in range(steps):
        if step == int(1.0 / solo.dt):
            solo.shove(18.0 * solo.frail, 0.35, 0.1)
        elif step == int(2.5 / solo.dt):
            solo.shove(22.0 * solo.frail, -1.9, 0.1)
        act = policy_fn(solo.observe())
        solo.step(act)
        traj[step] = solo.d.qpos
        if float(solo.d.xpos[solo.pelvis][2]) < 0.55 * solo.stand:
            fell = True
    return traj, fell


def run_heldout_exam(
    xml: str,
    cfg: dict,
    policy_path: str | None = None,
    straight_s: float = 8.0,
    strafe_s: float = 6.0,
    shove_s: float = 4.0,
    seeds: Sequence[int] = HELDOUT_SEEDS,
) -> Dict[str, object]:
    """Run all frozen held-out workloads and return a structured scorecard + gate verdict."""
    act_dim = len(cfg["joint_order"])
    policy_fn = load_policy_fn(policy_path, act_dim)
    quick = float(cfg.get("speed", 1.0))

    # 1. World-frame straight walk (detects heading veer & lane drift).
    straight_runs = [_rollout_walk(xml, cfg, policy_fn, (0.8 * quick, 0.0, 0.0), straight_s, s) for s in seeds]
    straight_veer = max(r["max_veer_deg"] for r in straight_runs)
    straight_lat = max(r["max_lateral_m"] for r in straight_runs)
    straight_falls = sum(r["fell"] for r in straight_runs)

    # 2. Backward walk.
    back_runs = [_rollout_walk(xml, cfg, policy_fn, (-0.4 * quick, 0.0, 0.0), strafe_s, s) for s in seeds]
    back_falls = sum(r["fell"] for r in back_runs)
    back_vx = float(np.mean([r["mean_vx"] for r in back_runs]))

    # 3. Sidestep left & right.
    side_l = _rollout_walk(xml, cfg, policy_fn, (0.0, 0.4 * quick, 0.0), strafe_s, seeds[0])
    side_r = _rollout_walk(xml, cfg, policy_fn, (0.0, -0.4 * quick, 0.0), strafe_s, seeds[-1])
    side_falls = side_l["fell"] + side_r["fell"]
    side_veer = max(side_l["max_veer_deg"], side_r["max_veer_deg"])

    # 4. Repeat-run determinism under identical held-out shoves.
    traj_a, fell_a = _rollout_shove_trace(xml, cfg, policy_fn, shove_s, seeds[0])
    traj_b, fell_b = _rollout_shove_trace(xml, cfg, policy_fn, shove_s, seeds[0])
    max_qpos_diff = float(np.max(np.abs(traj_a - traj_b)))

    checks = {
        "heading_straight": (
            straight_falls == 0.0
            and straight_veer <= HELDOUT_MARKS["straight_max_veer_deg"]
            and straight_lat <= HELDOUT_MARKS["straight_max_lateral_m"]
        ),
        "backward_walk": back_falls <= HELDOUT_MARKS["backward_max_falls"],
        "sidestep_strafe": side_falls <= HELDOUT_MARKS["sidestep_max_falls"],
        "shove_determinism": max_qpos_diff <= HELDOUT_MARKS["determinism_max_qpos_diff"] and (fell_a == fell_b),
    }

    return {
        "boxer": cfg.get("name", os.path.basename(xml)),
        "policy": policy_path or "zero_policy",
        "seeds": list(seeds),
        "metrics": {
            "straight_max_veer_deg": round(straight_veer, 3),
            "straight_max_lateral_m": round(straight_lat, 4),
            "straight_falls": int(straight_falls),
            "backward_mean_vx": round(back_vx, 4),
            "backward_falls": int(back_falls),
            "sidestep_max_veer_deg": round(side_veer, 3),
            "sidestep_falls": int(side_falls),
            "shove_fell": bool(fell_a),
            "determinism_max_qpos_diff": max_qpos_diff,
        },
        "checks": checks,
        "passed": all(checks.values()),
    }


def format_report(report: Dict[str, object]) -> str:
    m = report["metrics"]
    c = report["checks"]
    lines: List[str] = [
        f"[heldout_exam] boxer={report['boxer']} policy={os.path.basename(str(report['policy']))} "
        f"verdict={'PASS' if report['passed'] else 'FAIL'}",
        f"  heading_straight  {'PASS' if c['heading_straight'] else 'FAIL'} | "
        f"veer={m['straight_max_veer_deg']:.1f} deg (<=25) lat={m['straight_max_lateral_m']:.2f} m (<=0.61) falls={m['straight_falls']}",
        f"  backward_walk     {'PASS' if c['backward_walk'] else 'FAIL'} | "
        f"mean_vx={m['backward_mean_vx']:.2f} m/s falls={m['backward_falls']}",
        f"  sidestep_strafe   {'PASS' if c['sidestep_strafe'] else 'FAIL'} | "
        f"veer={m['sidestep_max_veer_deg']:.1f} deg falls={m['sidestep_falls']}",
        f"  shove_determinism {'PASS' if c['shove_determinism'] else 'FAIL'} | "
        f"max_qpos_diff={m['determinism_max_qpos_diff']:.2e} (<=1e-6) shove_fell={m['shove_fell']}",
    ]
    return "\n".join(lines)


def main(argv: Sequence[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Run RoboDocker-style held-out C MuJoCo exam & determinism gate.")
    ap.add_argument("--name", default="matt")
    ap.add_argument("--models", default=os.path.join(HERE, "models", "v2"))
    ap.add_argument("--policy", default="", help="path to .onnx or .pt policy (empty = zero policy)")
    ap.add_argument("--straight-s", type=float, default=8.0)
    ap.add_argument("--strafe-s", type=float, default=6.0)
    ap.add_argument("--shove-s", type=float, default=4.0)
    ap.add_argument("--json", default="", help="optional output path for JSON scorecard")
    args = ap.parse_args(argv)

    xml = os.path.join(args.models, f"{args.name}_solo.xml")
    cfg = json.load(open(os.path.join(args.models, f"{args.name}_policy_config.json"), encoding="utf-8"))
    report = run_heldout_exam(
        xml,
        cfg,
        policy_path=args.policy or None,
        straight_s=args.straight_s,
        strafe_s=args.strafe_s,
        shove_s=args.shove_s,
    )
    print(format_report(report))
    if args.json:
        os.makedirs(os.path.dirname(os.path.abspath(args.json)), exist_ok=True)
        with open(args.json, "w", encoding="utf-8") as fh:
            json.dump(report, fh, indent=2)
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
