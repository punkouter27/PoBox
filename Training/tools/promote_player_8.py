"""Evaluate and auto-promote 108-input WASD player.onnx brains for all 8 roster boxers.

Grades each trained checkpoints/player_<name>/latest.pt against the shipped
Assets/_Project/RL_Models/<Boxer>/player.onnx in pure C MuJoCo 4.1.0 (tools/player_c.py),
verifies ONNX Runtime parity (< 1e-4), promotes strict improvements, and syncs
Assets/_Project/RL_Models/brains_manifest.json.

Usage:
    uv run --no-sync python Training/tools/promote_player_8.py
    uv run --no-sync python Training/tools/promote_player_8.py --dry-run
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import sys
import time
from pathlib import Path
from typing import Any

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(HERE)
if HERE not in sys.path:
    sys.path.insert(0, HERE)
TOOLS = os.path.join(HERE, "tools")
if TOOLS not in sys.path:
    sys.path.insert(0, TOOLS)

ROSTER = (
    ("alan", "Alan"),
    ("grandma", "Grandma"),
    ("grandpa", "Grandpa"),
    ("kim", "Kim"),
    ("matt", "Matt"),
    ("maya", "Maya"),
    ("nick", "Nick"),
    ("rachel", "Rachel"),
)
MOVE_KEYS = ("move_fwd", "move_back", "move_strafe", "move_strafe_r")


def score_player_exam(res: dict[str, Any]) -> tuple[int, float, bool]:
    """Return (skills_passed_of_8, mean_move_v_err, all_passed)."""
    checks = [
        bool(res["balance"]["up"]),
        *(bool(res[k]["up"]) for k in MOVE_KEYS),
        bool(res["punch_l"]["up"]) and float(res["punch_l"]["peak_hand_mps"]) >= 2.0,
        bool(res["punch_r"]["up"]) and float(res["punch_r"]["peak_hand_mps"]) >= 2.0,
        bool(res["guard"]["up"]),
    ]
    passed = sum(1 for c in checks if c)
    v_err = float(np.mean([float(res[k]["mean_v_err"]) for k in MOVE_KEYS]))
    all_ok = passed == len(checks) and v_err <= 0.35
    return passed, v_err, all_ok


def load_onnx_fn(onnx_path: str):
    import onnxruntime as ort

    sess = ort.InferenceSession(onnx_path, providers=["CPUExecutionProvider"])
    inp = sess.get_inputs()[0].name

    def _fn(obs: np.ndarray) -> np.ndarray:
        return sess.run(None, {inp: obs[None].astype(np.float32)})[0][0]

    return _fn


def export_and_verify(pt_path: str, out_onnx: str, A: int) -> float:
    import onnxruntime as ort
    import torch
    from ppo import PPO, PPOConfig, export_onnx, obs_dim_of

    obs_dim = obs_dim_of(pt_path)
    ppo = PPO(obs_dim, A, 1, "cpu", PPOConfig())
    ppo.load(pt_path)
    os.makedirs(os.path.dirname(out_onnx), exist_ok=True)
    export_onnx(ppo, out_onnx, obs_dim, fixed_batch=True)
    rng = np.random.default_rng(7)
    x = rng.standard_normal((1, obs_dim)).astype(np.float32)
    with torch.no_grad():
        want = ppo.model.actor(ppo.obs_rms.normalize(torch.from_numpy(x), ppo.cfg.obs_clip)).numpy()
    sess = ort.InferenceSession(out_onnx, providers=["CPUExecutionProvider"])
    got = sess.run(None, {sess.get_inputs()[0].name: x})[0]
    diff = float(np.max(np.abs(want - got)))
    if diff > 1e-4:
        raise RuntimeError(f"ONNX parity failed for {out_onnx}: max_diff={diff:.2e}")
    return diff


def run(dry_run: bool = False) -> dict[str, Any]:
    import brain_manifest
    import player_c

    summary: dict[str, Any] = {"when": time.strftime("%Y-%m-%d %H:%M:%S"), "dry_run": dry_run, "boxers": {}}
    for name, title in ROSTER:
        ckpt = os.path.join(HERE, "checkpoints", f"player_{name}", "latest.pt")
        dst_onnx = os.path.join(ROOT, "Assets", "_Project", "RL_Models", title, "player.onnx")
        if not os.path.exists(ckpt):
            summary["boxers"][name] = {"promote": False, "reason": "no checkpoint"}
            continue
        cfg = json.loads(Path(os.path.join(HERE, "models", "v3", f"{name}_policy_config.json")).read_text("utf-8"))
        cfg["action_filter"] = 0.35
        xml = os.path.join(HERE, "models", "v3", f"{name}_bag.xml")
        solo = os.path.join(HERE, "models", "v3", f"{name}_solo.xml")

        cand_res = player_c.run_exam(xml, cfg, player_c.load_policy(ckpt), solo_xml=solo)
        c_pass, c_err, c_all = score_player_exam(cand_res)

        b_pass, b_err = -1, 99.0
        if os.path.exists(dst_onnx):
            base_res = player_c.run_exam(xml, cfg, load_onnx_fn(dst_onnx), solo_xml=solo)
            b_pass, b_err, _ = score_player_exam(base_res)

        promote = (c_pass > b_pass) or (c_pass == b_pass and c_err < b_err - 0.01)
        gate = "passed" if c_all else "experimental"
        reason = (
            f"promoted ({gate}): {b_pass}/8 (v_err {b_err:.3f}) -> {c_pass}/8 (v_err {c_err:.3f})"
            if promote
            else f"kept shipped: {b_pass}/8 (v_err {b_err:.3f}) vs cand {c_pass}/8 (v_err {c_err:.3f})"
        )
        entry: dict[str, Any] = {
            "promote": promote,
            "gate": gate,
            "reason": reason,
            "base": {"passed": b_pass, "v_err": round(b_err, 3)},
            "cand": {"passed": c_pass, "v_err": round(c_err, 3), "all_ok": c_all, "exam": cand_res},
        }
        if promote and not dry_run:
            tmp = dst_onnx + ".tmp.onnx"
            diff = export_and_verify(ckpt, tmp, len(cfg["joint_order"]))
            shutil.move(tmp, dst_onnx)
            brain_manifest.record_brain(
                f"{title}/player.onnx",
                f"player_{name}",
                gate,
                notes=f"WASD player policy: {c_pass}/8 skills, mean v_err {c_err:.3f} m/s (max_diff={diff:.2e})",
                body_gen="v3",
            )
            entry["max_diff"] = diff
        summary["boxers"][name] = entry
        print(f"[{name:8s}] {reason}")

    if not dry_run:
        errs = brain_manifest.verify_manifest()
        if errs:
            raise RuntimeError(f"brains_manifest check failed: {errs}")
        print("brains_manifest.py --check: OK")

    out = os.path.join(HERE, "logs", "exams", "player_8boxers_summary.json")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    Path(out).write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(f"Summary -> {os.path.relpath(out, HERE)}")
    return summary


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()
    run(dry_run=args.dry_run)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
