"""Strict C MuJoCo 4.1.0 auto-promotion gate for Wave 4 overnight pure-RL candidates.

Reuses promote_wave2's verified decision logic, ONNX Runtime parity checks, and
brains_manifest syncing for:
  - Referee get-up (refw4_up, >= 80% over 64 KDs in C MuJoCo 4.1.0)
  - Maya v3 obs_state=true realism match brain (mayaw4_realism)
  - Alan footing-safe realism match brain (alanw4_realism)
  - Grandma & Grandpa offensive wake-up match brains (grandmaw4_offense, grandpaw4_offense)

Usage:
    uv run --no-sync python Training/tools/promote_wave4.py
    uv run --no-sync python Training/tools/promote_wave4.py --dry-run
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import shutil
import sys
import time
from pathlib import Path
from typing import Any

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(HERE)
if HERE not in sys.path:
    sys.path.insert(0, HERE)
TOOLS_DIR = os.path.join(HERE, "tools")
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

import brain_manifest  # noqa: E402
import promote_wave2 as pw  # noqa: E402


def run_promotions(dry_run: bool = False) -> dict[str, Any]:
    exams = os.path.join(HERE, "logs", "exams")
    summary: dict[str, Any] = {"when": time.strftime("%Y-%m-%d %H:%M:%S"), "dry_run": dry_run, "decisions": {}}

    # 1. Referee get-up sweep (refw4_up latest + last 3 periodic saves)
    ref_dir = os.path.join(HERE, "checkpoints", "refw4_up")
    ref_ckpts = sorted(glob.glob(os.path.join(ref_dir, "model_*_referee.pt")))[-3:]
    latest_ref = os.path.join(ref_dir, "latest_referee.pt")
    if os.path.exists(latest_ref):
        ref_ckpts.append(latest_ref)
    if ref_ckpts:
        best_ref = None
        for ck in ref_ckpts:
            up, tr, avg_s = pw.eval_referee_getup(ck, trials=64)
            rec = {"ckpt": os.path.relpath(ck, HERE), "up": up, "trials": tr, "avg_s": round(avg_s, 2)}
            if best_ref is None or up > best_ref["up"]:
                best_ref = rec
        assert best_ref is not None
        ok, reason = pw.decide_referee_promotion(best_ref["up"], best_ref["trials"], bar=0.80)
        entry = {"role": "getup", "promote": ok, "reason": reason, **best_ref}
        if ok and not dry_run:
            dst = os.path.join(ROOT, "Assets", "_Project", "RL_Models", "Referee", "getup.onnx")
            diff = pw.export_actor_onnx(os.path.join(HERE, best_ref["ckpt"]), dst, "crew", "referee")
            brain_manifest.record_brain(
                "Referee/getup.onnx",
                "refw4_up",
                "passed",
                notes=f"Wave 4 auto-promoted: C MuJoCo {best_ref['up']}/{best_ref['trials']} in {best_ref['avg_s']}s (max_diff={diff:.2e}). Wire getUpPolicy on Referee in Arena.",
                body_gen="crew",
            )
            entry["max_diff"] = diff
        summary["decisions"]["referee_getup"] = entry
        print(f"[referee_getup] {reason}")

    # 2. Match brains: Maya v3 realism, Alan realism polish, Grandma & Grandpa offensive wake-up
    match_specs = [
        ("maya", "mayaw4_realism", "mayaw4_base_exam.json", "mayaw4_final_exam.json"),
        ("alan", "alanw4_realism", "alanw4_base_exam.json", "alanw4_final_exam.json"),
        ("grandma", "grandmaw4_offense", "grandmaw4_base_exam.json", "grandmaw4_final_exam.json"),
        ("grandpa", "grandpaw4_offense", "grandpaw4_base_exam.json", "grandpaw4_final_exam.json"),
    ]
    for boxer, run_id, base_f, cand_f in match_specs:
        base_exam = pw._load_json(os.path.join(exams, base_f))
        cand_exam = pw._load_json(os.path.join(exams, cand_f))
        ckpt = os.path.join(HERE, "checkpoints", run_id, f"latest_{boxer}.pt")
        if not (base_exam and cand_exam and os.path.exists(ckpt)):
            summary["decisions"][f"{boxer}_match"] = {"promote": False, "reason": "skipped: missing exam or checkpoint"}
            continue
        ok, reason, diff_info = pw.decide_match_promotion(boxer, base_exam, cand_exam)
        c_m = diff_info["cand"]
        gate = "passed" if c_m["passed_lines"] == c_m["total_lines"] and c_m["total_lines"] > 0 else "experimental"
        entry = {"role": "match", "run_id": run_id, "promote": ok, "gate": gate, "reason": reason, "metrics": diff_info}
        if ok and not dry_run:
            folder = pw.BOXER_FOLDER[boxer]
            dst = os.path.join(ROOT, "Assets", "_Project", "RL_Models", folder, "match.onnx")
            tmp = dst + ".tmp.onnx"
            max_diff = pw.export_actor_onnx(ckpt, tmp, "v3", boxer)
            shutil.move(tmp, dst)
            pw.sync_obs_state_true(boxer)
            brain_manifest.record_brain(
                f"{folder}/match.onnx",
                run_id,
                gate,
                notes=f"Wave 4 auto-promoted: {reason}; {c_m['passed_lines']}/{c_m['total_lines']} lines, {c_m['worst_own_falls']:.2f} falls/m, {c_m['mean_hits_per_s']:.2f}/s @ {c_m['mean_speed']:.1f} m/s, carry {c_m['carried']}/{c_m['up']}, obs_state=true (max_diff={max_diff:.2e})",
                body_gen="v3",
            )
            entry["max_diff"] = max_diff
        summary["decisions"][f"{boxer}_match"] = entry
        print(f"[{boxer}_match] {reason}")

    if not dry_run:
        errs = brain_manifest.verify_manifest()
        summary["manifest_errors"] = errs
        if errs:
            raise RuntimeError(f"brains_manifest verification failed: {errs}")
        print("brains_manifest.py --check: OK")

    out_path = os.path.join(exams, "wave4_promotion_summary.json")
    os.makedirs(exams, exist_ok=True)
    Path(out_path).write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(f"Summary written -> {os.path.relpath(out_path, HERE)}")
    return summary


def main() -> int:
    ap = argparse.ArgumentParser(description="Strict C MuJoCo 4.1.0 auto-promotion gate for Wave 4 candidates.")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()
    run_promotions(dry_run=args.dry_run)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
