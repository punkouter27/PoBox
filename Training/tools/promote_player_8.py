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


def score_player_exam(res: dict[str, Any]) -> tuple[int, int, float, bool]:
    """Return (skills_passed, total_skills, mean_move_v_err, all_passed).

    Scores all 12 skills for 112-dim 6-punch brains (balance, 4 moves, guard, L/R jab, L/R hook, L/R uppercut)
    or 8 skills for legacy 108-dim 2-punch brains.
    """
    checks = [
        bool(res["balance"]["up"]),
        *(bool(res[k]["up"]) for k in MOVE_KEYS),
        bool(res["jab_l"]["up"]) and float(res["jab_l"]["peak_hand_mps"]) >= 2.0,
        bool(res["jab_r"]["up"]) and float(res["jab_r"]["peak_hand_mps"]) >= 2.0,
        bool(res["guard"]["up"]),
    ]
    if "hook_l" in res:
        checks += [
            bool(res["hook_l"]["up"])
            and float(res["hook_l"]["peak_hand_mps"]) >= 2.0
            and float(res["hook_l"].get("peak_inward_mps", 0.0)) >= 0.8,
            bool(res["hook_r"]["up"])
            and float(res["hook_r"]["peak_hand_mps"]) >= 2.0
            and float(res["hook_r"].get("peak_inward_mps", 0.0)) >= 0.8,
            bool(res["upper_l"]["up"])
            and float(res["upper_l"]["peak_hand_mps"]) >= 2.0
            and float(res["upper_l"].get("peak_upward_mps", 0.0)) >= 0.8,
            bool(res["upper_r"]["up"])
            and float(res["upper_r"]["peak_hand_mps"]) >= 2.0
            and float(res["upper_r"].get("peak_upward_mps", 0.0)) >= 0.8,
        ]
    passed = sum(1 for c in checks if c)
    total = len(checks)
    v_err = float(np.mean([float(res[k]["mean_v_err"]) for k in MOVE_KEYS]))
    all_ok = passed == total and v_err <= 0.35
    return passed, total, v_err, all_ok


def load_onnx_fn(onnx_path: str):
    import onnxruntime as ort

    sess = ort.InferenceSession(onnx_path, providers=["CPUExecutionProvider"])
    inp = sess.get_inputs()[0]
    inp_name = inp.name
    obs_dim = int(inp.shape[-1])

    def _fn(obs: np.ndarray) -> np.ndarray:
        return sess.run(None, {inp_name: obs[None].astype(np.float32)})[0][0]

    _fn.obs_dim = obs_dim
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


def run(dry_run: bool = False, prefix: str = "player6_") -> dict[str, Any]:
    import brain_manifest
    import player_c

    summary: dict[str, Any] = {
        "when": time.strftime("%Y-%m-%d %H:%M:%S"),
        "dry_run": dry_run,
        "prefix": prefix,
        "boxers": {},
    }
    for name, title in ROSTER:
        ckpt = os.path.join(HERE, "checkpoints", f"{prefix}{name}", "latest.pt")
        dst_onnx = os.path.join(ROOT, "Assets", "_Project", "RL_Models", title, "player.onnx")
        if not os.path.exists(ckpt):
            summary["boxers"][name] = {"promote": False, "reason": f"no checkpoint ({prefix}{name})"}
            continue
        cfg = json.loads(Path(os.path.join(HERE, "models", "v3", f"{name}_policy_config.json")).read_text("utf-8"))
        cfg["action_filter"] = 0.35
        xml = os.path.join(HERE, "models", "v3", f"{name}_bag.xml")
        solo = os.path.join(HERE, "models", "v3", f"{name}_solo.xml")

        cand_fn = player_c.load_policy(ckpt)
        cand_res = player_c.run_exam(xml, cfg, cand_fn, solo_xml=solo)
        c_pass, c_tot, c_err, c_all = score_player_exam(cand_res)
        c_base_pass = sum(
            1
            for ok in (
                bool(cand_res["balance"]["up"]),
                *(bool(cand_res[k]["up"]) for k in MOVE_KEYS),
                bool(cand_res["jab_l"]["up"]) and float(cand_res["jab_l"]["peak_hand_mps"]) >= 2.0,
                bool(cand_res["jab_r"]["up"]) and float(cand_res["jab_r"]["peak_hand_mps"]) >= 2.0,
                bool(cand_res["guard"]["up"]),
            )
            if ok
        )

        b_pass, b_tot, b_err, b_sep = -1, 8, 99.0, 0.0
        if os.path.exists(dst_onnx):
            base_res = player_c.run_exam(xml, cfg, load_onnx_fn(dst_onnx), solo_xml=solo)
            b_pass, b_tot, b_err, _ = score_player_exam(base_res)
            if "separation" in base_res:
                b_sep = 0.5 * (
                    float(base_res["separation"]["left"]["min_pair_cm"])
                    + float(base_res["separation"]["right"]["min_pair_cm"])
                )

        c_sep = 0.0
        if "separation" in cand_res:
            c_sep = 0.5 * (
                float(cand_res["separation"]["left"]["min_pair_cm"])
                + float(cand_res["separation"]["right"]["min_pair_cm"])
            )

        upgraded_contract = c_tot > b_tot and c_base_pass >= min(b_pass, 8) and c_pass > b_pass
        better_arcs = c_pass == b_pass == c_tot and c_err <= 0.28 and c_err <= b_err + 0.01 and c_sep >= b_sep + 1.0
        promote = upgraded_contract or better_arcs or (c_pass > b_pass) or (c_pass == b_pass and c_err < b_err - 0.01)
        gate = "passed" if c_all else "experimental"
        reason = (
            f"promoted ({gate}): {b_pass}/{b_tot} (v_err {b_err:.3f}, sep {b_sep:.1f}cm) -> {c_pass}/{c_tot} (v_err {c_err:.3f}, sep {c_sep:.1f}cm)"
            if promote
            else f"kept shipped: {b_pass}/{b_tot} (v_err {b_err:.3f}, sep {b_sep:.1f}cm) vs cand {c_pass}/{c_tot} (v_err {c_err:.3f}, sep {c_sep:.1f}cm)"
        )
        entry: dict[str, Any] = {
            "promote": promote,
            "gate": gate,
            "reason": reason,
            "base": {"passed": b_pass, "total": b_tot, "v_err": round(b_err, 3)},
            "cand": {"passed": c_pass, "total": c_tot, "v_err": round(c_err, 3), "all_ok": c_all, "exam": cand_res},
        }
        if promote and not dry_run:
            tmp = dst_onnx + ".tmp.onnx"
            diff = export_and_verify(ckpt, tmp, len(cfg["joint_order"]))
            shutil.move(tmp, dst_onnx)
            brain_manifest.record_brain(
                f"{title}/player.onnx",
                f"{prefix}{name}",
                gate,
                notes=f"6-punch WASD player policy: {c_pass}/{c_tot} skills, mean v_err {c_err:.3f} m/s (max_diff={diff:.2e})",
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
    ap.add_argument("--prefix", default="player6_")
    args = ap.parse_args()
    run(dry_run=args.dry_run, prefix=args.prefix)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
