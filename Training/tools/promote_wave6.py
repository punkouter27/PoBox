"""Wave 6 (8-hour extension) strict C MuJoCo 4.1.0 evaluation & promotion gate.

Loads the post-Wave-5 baseline (automatically layering any promoted Wave 5 winners from
`Training/logs/exams/wave5_promotion_summary.json` over `config/book_w5_base.json`), grades
every Wave 6 candidate apples-to-apples via `tools/exam_v2.py` (`--getup-no-drain --hit-min-v 2.5
--rounds 2 --trials 20 --skip-heldout`), promotes ONLY strict-gain winners with FP16 slimming +
ORT parity verification, syncs `brains_manifest.json`, cleans intermediate `model_*.pt` files,
and writes `Training/logs/exams/wave6_promotion_summary.json`.
"""

from __future__ import annotations

import glob
import json
import os
import subprocess
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]  # Training/
ROOT = HERE.parent
RL_DIR = ROOT / "Assets" / "_Project" / "RL_Models"
EXAMS = HERE / "logs" / "exams"
W5_SUMMARY_PATH = EXAMS / "wave5_promotion_summary.json"
W6_BASE_EXAM_PATH = EXAMS / "w6_base.json"
W6_SUMMARY_PATH = EXAMS / "wave6_promotion_summary.json"

sys.path.insert(0, str(HERE / "tools"))
import promote_wave5 as P5  # noqa: E402

GETUP_CANDIDATES = [
    ("matt", "w6_up_matt", "checkpoints/w6_up_matt/latest_matt.pt"),
    ("grandma", "w6_up_grandparents", "checkpoints/w6_up_grandparents/latest_grandma.pt"),
    ("grandpa", "w6_up_grandparents", "checkpoints/w6_up_grandparents/latest_grandpa.pt"),
]

MATCH_CANDIDATES = [
    ("grandpa", "w6_match_grandpa", "checkpoints/w6_match_grandpa/latest_grandpa.pt"),
    ("grandma", "w6_match_grandma", "checkpoints/w6_match_grandma/latest_grandma.pt"),
    ("alan", "w6_match_alan", "checkpoints/w6_match_alan/latest_alan.pt"),
    ("matt", "w6_match_matt", "checkpoints/w6_match_matt/latest_matt.pt"),
]

ALL_W6_RUNS = [
    "w6_match_grandpa",
    "w6_match_grandma",
    "w6_up_matt",
    "w6_up_grandparents",
    "w6_match_alan",
    "w6_match_matt",
]


def build_post_w5_book() -> dict:
    book = json.loads(P5.BASE_BOOK_PATH.read_text(encoding="utf-8"))
    if W5_SUMMARY_PATH.exists():
        w5 = json.loads(W5_SUMMARY_PATH.read_text(encoding="utf-8"))
        for item in w5.get("promoted", []):
            name = item["name"]
            role = item["role"]
            run = item["run"]
            ckpt = f"checkpoints/{run}/latest_{name}.pt"
            if (HERE / ckpt).exists():
                book.setdefault(name, {})[role] = ckpt
    return book


def cleanup_w6_intermediates() -> int:
    removed = 0
    for run in ALL_W6_RUNS:
        d = HERE / "checkpoints" / run
        if not d.exists():
            continue
        for f in glob.glob(str(d / "model_*.pt")):
            try:
                os.remove(f)
                removed += 1
            except OSError:
                pass
    return removed


def main() -> None:
    EXAMS.mkdir(parents=True, exist_ok=True)
    base_book = build_post_w5_book()
    w6_base_book_path = EXAMS / "_book_w6_base.json"
    w6_base_book_path.write_text(json.dumps(base_book, indent=2), encoding="utf-8")

    # Baseline exam of the 4 Wave 6 target boxers on the post-Wave-5 roster
    subjects = ["grandpa", "grandma", "alan", "matt"]
    cmd = [
        sys.executable,
        str(HERE / "tools" / "exam_v2.py"),
        "--models",
        "models/v3",
        "--book",
        str(w6_base_book_path),
        "--only",
        *subjects,
        "--rounds",
        "2",
        "--trials",
        "20",
        "--getup-no-drain",
        "--hit-min-v",
        "2.5",
        "--skip-heldout",
        "--json",
        str(W6_BASE_EXAM_PATH),
    ]
    print(f"[w6_promote] baseline exam: {' '.join(cmd)}", flush=True)
    subprocess.run(cmd, cwd=str(HERE), check=True)
    base_exam = json.loads(W6_BASE_EXAM_PATH.read_text(encoding="utf-8"))

    summary = {
        "generated": time.strftime("%Y-%m-%d %H:%M:%S"),
        "promoted": [],
        "held": [],
        "details": {},
    }

    # 1. Get-up candidates first (Matt, Grandma, Grandpa)
    for name, run_id, rel_ckpt in GETUP_CANDIDATES:
        ckpt = HERE / rel_ckpt
        if not ckpt.exists():
            summary["held"].append({"name": name, "role": "getup", "run": run_id, "reason": "checkpoint missing"})
            continue
        cand_book = json.loads(json.dumps(base_book))
        cand_book[name]["getup"] = rel_ckpt
        out_json = EXAMS / f"w6_cand_getup_{name}.json"
        res = P5.run_exam(name, cand_book, out_json, skip_box_chin=True)
        if not res or name not in res.get("boxers", {}):
            summary["held"].append({"name": name, "role": "getup", "run": run_id, "reason": "exam failed"})
            continue
        b_m = P5.extract_metrics(base_exam["boxers"][name])
        c_m = P5.extract_metrics(res["boxers"][name])
        floor = 13 if name == "matt" else 12
        ok = c_m["got_up"] > b_m["got_up"] and c_m["got_up"] >= floor
        reason = f"got_up {b_m['got_up']}/{b_m['trials']} -> {c_m['got_up']}/{c_m['trials']}"
        summary["details"][f"{name}_getup"] = {"base": b_m, "cand": c_m, "promoted": ok, "reason": reason}
        if ok:
            dest = RL_DIR / name.capitalize() / "getup.onnx"
            diff = P5.export_and_verify(ckpt, dest, is_getup=True)
            gate = "passed" if c_m["getup_ok"] else "experimental"
            subprocess.run(
                [
                    sys.executable,
                    str(HERE / "tools" / "brain_manifest.py"),
                    "--record",
                    f"{name.capitalize()}/getup.onnx",
                    "--run",
                    run_id,
                    "--gate",
                    gate,
                    "--notes",
                    f"Wave 6 pure RL: {reason}, ort_fp16_diff={diff:.2e}",
                ],
                cwd=str(ROOT),
                check=True,
            )
            base_book[name]["getup"] = rel_ckpt
            summary["promoted"].append({"name": name, "role": "getup", "run": run_id, "reason": reason, "ort_diff": diff})
        else:
            summary["held"].append({"name": name, "role": "getup", "run": run_id, "reason": reason})

    # 2. Match candidates (Grandpa, Grandma, Alan, Matt)
    for name, run_id, rel_ckpt in MATCH_CANDIDATES:
        ckpt = HERE / rel_ckpt
        if not ckpt.exists():
            summary["held"].append({"name": name, "role": "match", "run": run_id, "reason": "checkpoint missing"})
            continue
        cand_book = json.loads(json.dumps(base_book))
        cand_book[name]["match"] = rel_ckpt
        out_json = EXAMS / f"w6_cand_match_{name}.json"
        res = P5.run_exam(name, cand_book, out_json, skip_box_chin=False)
        if not res or name not in res.get("boxers", {}):
            summary["held"].append({"name": name, "role": "match", "run": run_id, "reason": "exam failed"})
            continue
        b_m = P5.extract_metrics(base_exam["boxers"][name])
        c_m = P5.extract_metrics(res["boxers"][name])
        ok, reason = P5.should_promote_match(name, b_m, c_m)
        summary["details"][f"{name}_match"] = {"base": b_m, "cand": c_m, "promoted": ok, "reason": reason}
        if ok:
            dest = RL_DIR / name.capitalize() / "match.onnx"
            diff = P5.export_and_verify(ckpt, dest, is_getup=False)
            gate = "passed" if c_m["pass"] == c_m["total"] else "experimental"
            subprocess.run(
                [
                    sys.executable,
                    str(HERE / "tools" / "brain_manifest.py"),
                    "--record",
                    f"{name.capitalize()}/match.onnx",
                    "--run",
                    run_id,
                    "--gate",
                    gate,
                    "--notes",
                    f"Wave 6 pure RL: {c_m['pass']}/{c_m['total']}, {reason}, ort_fp16_diff={diff:.2e}",
                ],
                cwd=str(ROOT),
                check=True,
            )
            summary["promoted"].append({"name": name, "role": "match", "run": run_id, "reason": reason, "ort_diff": diff})
        else:
            summary["held"].append({"name": name, "role": "match", "run": run_id, "reason": reason})

    subprocess.run([sys.executable, str(HERE / "tools" / "brain_manifest.py"), "--check"], cwd=str(ROOT), check=True)
    summary["removed_intermediate_ckpts"] = cleanup_w6_intermediates()
    W6_SUMMARY_PATH.write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(f"[w6_promote] DONE: promoted={len(summary['promoted'])}, held={len(summary['held'])}, cleaned={summary['removed_intermediate_ckpts']}", flush=True)
    for p in summary["promoted"]:
        print(f"  PROMOTED {p['name']}/{p['role']} ({p['run']}): {p['reason']}", flush=True)
    for h in summary["held"]:
        print(f"  HELD     {h['name']}/{h['role']} ({h['run']}): {h['reason']}", flush=True)


if __name__ == "__main__":
    main()
