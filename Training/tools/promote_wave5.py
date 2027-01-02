"""Wave 5 (12-hour pure-RL campaign) strict C MuJoCo 4.1.0 evaluation & promotion gate.

Evaluates every finished Wave 5 candidate apples-to-apples against the shipped roster baseline
(`Training/logs/exams/w5_base.json`) using `tools/exam_v2.py` (`--getup-no-drain --hit-min-v 2.5
--rounds 2 --trials 20 --skip-heldout`), promotes ONLY strict-gain winners with zero footing
regression, packs promoted ONNX brains with `scripts/slim_onnx_brains.py --fp16`, verifies ORT
parity, syncs `Assets/_Project/RL_Models/brains_manifest.json`, cleans intermediate `model_*.pt`
checkpoints, and writes `Training/logs/exams/wave5_promotion_summary.json`.
"""

from __future__ import annotations

import glob
import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

import numpy as np
import onnx
import onnxruntime as ort
import torch

HERE = Path(__file__).resolve().parents[1]  # Training/
ROOT = HERE.parent
RL_DIR = ROOT / "Assets" / "_Project" / "RL_Models"
LOGS = HERE / "logs"
EXAMS = LOGS / "exams"
BASE_BOOK_PATH = HERE / "config" / "book_w5_base.json"
BASE_EXAM_PATH = EXAMS / "w5_base.json"
SUMMARY_PATH = EXAMS / "wave5_promotion_summary.json"

sys.path.insert(0, str(HERE))
sys.path.insert(0, str(ROOT / "scripts"))
from ppo import PPO, PPOConfig, export_onnx, obs_dim_of  # noqa: E402
from slim_onnx_brains import prune_to_actions, quantize_dense_weights_fp16  # noqa: E402

MATCH_CANDIDATES = [
    ("grandpa", "w5_match_grandpa", "checkpoints/w5_match_grandpa/latest_grandpa.pt"),
    ("grandma", "w5_match_grandma", "checkpoints/w5_match_grandma/latest_grandma.pt"),
    ("matt", "w5_match_matt", "checkpoints/w5_match_matt/latest_matt.pt"),
    ("alan", "w5_match_alan", "checkpoints/w5_match_alan/latest_alan.pt"),
    ("maya", "w5_match_maya", "checkpoints/w5_match_maya/latest_maya.pt"),
    ("kim", "w5_match_kim", "checkpoints/w5_match_kim/latest_kim.pt"),
    ("nick", "w5_match_nick", "checkpoints/w5_match_nick/latest_nick.pt"),
    ("rachel", "w5_match_rachel", "checkpoints/w5_match_rachel/latest_rachel.pt"),
]

GETUP_CANDIDATES = [
    ("matt", "w5_up_matt", "checkpoints/w5_up_matt/latest_matt.pt"),
]

ALL_W5_RUNS = [
    "w5_bag_grandpa",
    "w5_match_grandpa",
    "w5_bag_grandma",
    "w5_match_grandma",
    "w5_up_matt",
    "w5_match_matt",
    "w5_match_alan",
    "w5_match_maya",
    "w5_match_kim",
    "w5_match_nick",
    "w5_match_rachel",
]


def run_exam(name: str, book: dict, out_json: Path, skip_box_chin: bool = False) -> dict | None:
    EXAMS.mkdir(parents=True, exist_ok=True)
    tmp_book = EXAMS / f"_book_{out_json.stem}.json"
    tmp_book.write_text(json.dumps(book, indent=2), encoding="utf-8")
    cmd = [
        sys.executable,
        str(HERE / "tools" / "exam_v2.py"),
        "--models",
        "models/v3",
        "--book",
        str(tmp_book),
        "--only",
        name,
        "--rounds",
        "2",
        "--trials",
        "20",
        "--getup-no-drain",
        "--hit-min-v",
        "2.5",
        "--skip-heldout",
        "--json",
        str(out_json),
    ]
    if skip_box_chin:
        cmd += ["--skip", "box", "chin"]
    print(f"[w5_promote] exam {out_json.stem}: {' '.join(cmd)}", flush=True)
    proc = subprocess.run(cmd, cwd=str(HERE))
    if proc.returncode != 0 or not out_json.exists():
        print(f"[w5_promote] exam failed for {out_json.stem} (rc={proc.returncode})", flush=True)
        return None
    return json.loads(out_json.read_text(encoding="utf-8"))


def extract_metrics(boxer_res: dict) -> dict:
    lines = boxer_res.get("lines", {})
    n_pass = sum(1 for v in lines.values() if v.get("ok"))
    n_total = len(lines)
    vs = boxer_res.get("vs") or {}
    bouts = list(vs.values()) if isinstance(vs, dict) else (boxer_res.get("bouts") or [])
    falls_pm = max(
        (float(b.get("falls_own_per_min", b.get("own_falls_per_min", b.get("falls_per_min", 0.0)))) for b in bouts),
        default=0.0,
    )
    hits_s = float(np.mean([float(b.get("hits_per_s", 0.0)) for b in bouts])) if bouts else 0.0
    min_hits_s = min((float(b.get("hits_per_s", 0.0)) for b in bouts), default=0.0)
    hitting = [b for b in bouts if float(b.get("hits_per_s", 0.0)) > 0]
    speed = float(np.mean([float(b.get("speed", b.get("hit_speed", 0.0))) for b in hitting])) if hitting else 0.0
    head_share = float(np.mean([float(b.get("head_share", 0.0)) for b in hitting])) if hitting else 0.0
    gu = boxer_res.get("getup") or {}
    gu_up = int(gu.get("up", gu.get("got_up", 0)))
    gu_n = int(gu.get("trials", 0))
    carry_ok = int(gu.get("carried", gu.get("carried_on", 0)))
    carry_rate = (carry_ok / gu_up) if gu_up > 0 else 0.0
    return {
        "pass": n_pass,
        "total": n_total,
        "footing_ok": bool(lines.get("footing", {}).get("ok", False)),
        "attack_ok": bool(lines.get("attack", {}).get("ok", False)),
        "guard_ok": bool(lines.get("guard", {}).get("ok", False)),
        "chin_ok": bool(lines.get("chin", {}).get("ok", False)),
        "getup_ok": bool(lines.get("getting up", {}).get("ok", False)),
        "carry_ok": bool(lines.get("carrying on", {}).get("ok", False)),
        "pressure_ok": bool(lines.get("under pressure", {}).get("ok", False)),
        "worst_falls_pm": round(falls_pm, 3),
        "hits_per_s": round(hits_s, 3),
        "min_hits_per_s": round(min_hits_s, 3),
        "hit_speed": round(speed, 2),
        "head_share": round(head_share, 3),
        "got_up": gu_up,
        "trials": gu_n,
        "carried_on": carry_ok,
        "carry_rate": round(carry_rate, 3),
        "line_texts": {k: v.get("text", "") for k, v in lines.items()},
    }


def should_promote_match(name: str, base: dict, cand: dict) -> tuple[bool, str]:
    # Hard guard & chin anti-regression
    if base["guard_ok"] and not cand["guard_ok"]:
        return False, "guard regressed to FAIL"
    if base["chin_ok"] and not cand["chin_ok"]:
        return False, "chin regressed to FAIL"

    # Special rule for Grandpa & Grandma breaking out of 0.00/s defensive shell
    if name in ("grandpa", "grandma"):
        if base["footing_ok"] and not cand["footing_ok"]:
            return False, f"footing regressed ({cand['worst_falls_pm']}/m)"
        if not base["footing_ok"] and cand["worst_falls_pm"] > base["worst_falls_pm"] + 0.05:
            return False, f"footing worse ({cand['worst_falls_pm']} vs {base['worst_falls_pm']}/m)"
        if cand["hits_per_s"] >= max(0.15, base["hits_per_s"] + 0.12) and cand["guard_ok"]:
            return True, f"broke passive shell: hits/s {base['hits_per_s']} -> {cand['hits_per_s']} @ {cand['hit_speed']} m/s, falls {cand['worst_falls_pm']}/m"
        if cand["pass"] > base["pass"] and cand["worst_falls_pm"] <= base["worst_falls_pm"]:
            return True, f"lines {base['pass']} -> {cand['pass']}"
        return False, f"no shell breakout (hits/s {base['hits_per_s']} -> {cand['hits_per_s']}, falls {cand['worst_falls_pm']}/m)"

    # Standard boxers: strict zero footing regression
    if base["footing_ok"] and not cand["footing_ok"]:
        return False, f"footing regressed ({cand['worst_falls_pm']}/m)"
    if cand["worst_falls_pm"] > base["worst_falls_pm"] + 0.05:
        return False, f"worst falls worse ({cand['worst_falls_pm']} vs {base['worst_falls_pm']}/m)"
    if cand["pass"] < base["pass"]:
        return False, f"exam lines regressed ({base['pass']} -> {cand['pass']})"
    if cand["pass"] > base["pass"]:
        return True, f"exam lines improved ({base['pass']}/{base['total']} -> {cand['pass']}/{cand['total']})"

    # Same number of passing lines: require meaningful improvement without hurting attack
    if base["attack_ok"] and not cand["attack_ok"]:
        return False, "attack regressed to FAIL"
    score_base = base["hits_per_s"] * 1.0 + base["carry_rate"] * 0.8 + base["min_hits_per_s"] * 1.5 + base["hit_speed"] * 0.15
    score_cand = cand["hits_per_s"] * 1.0 + cand["carry_rate"] * 0.8 + cand["min_hits_per_s"] * 1.5 + cand["hit_speed"] * 0.15
    if score_cand > score_base + 0.08:
        return True, f"tied {cand['pass']}/{cand['total']} with strict composite gain ({score_base:.2f} -> {score_cand:.2f}: hits {base['hits_per_s']}->{cand['hits_per_s']}, spd {base['hit_speed']}->{cand['hit_speed']}, carry {base['carry_rate']}->{cand['carry_rate']})"
    return False, f"no strict gain (score {score_base:.2f} -> {score_cand:.2f})"


def export_and_verify(ckpt_path: Path, dest_onnx: Path, is_getup: bool) -> float:
    obs_dim = obs_dim_of(str(ckpt_path))
    ppo = PPO(obs_dim, 21, 1, "cpu", PPOConfig())
    ppo.load(str(ckpt_path))
    tmp_raw = dest_onnx.with_suffix(".tmp_raw.onnx")
    export_onnx(ppo, str(tmp_raw), obs_dim, actor_only=is_getup, fp16=False)

    # Check raw FP32 ORT parity against PyTorch
    rng = np.random.default_rng(42)
    x = rng.standard_normal((16, obs_dim)).astype(np.float32)
    with torch.no_grad():
        xn = torch.clamp((torch.from_numpy(x) - ppo.obs_rms.mean.cpu()) / torch.sqrt(ppo.obs_rms.var.cpu() + 1e-8), -ppo.cfg.obs_clip, ppo.cfg.obs_clip)
        pt_act = ppo.model.actor(xn).numpy()

    sess_raw = ort.InferenceSession(str(tmp_raw), providers=["CPUExecutionProvider"])
    ort_raw = sess_raw.run(["actions"], {"obs": x})[0]
    raw_diff = float(np.max(np.abs(pt_act - ort_raw)))
    if raw_diff > 1e-4:
        tmp_raw.unlink(missing_ok=True)
        raise RuntimeError(f"Raw ORT parity failed: {raw_diff:.2e} > 1e-4")

    # Pack hidden Dense weights to FP16 (and prune critic on getup)
    model = onnx.load(str(tmp_raw))
    if is_getup:
        model = prune_to_actions(model)
    model = quantize_dense_weights_fp16(model)
    tmp_slim = dest_onnx.with_suffix(".tmp_slim.onnx")
    onnx.save(model, str(tmp_slim))
    tmp_raw.unlink(missing_ok=True)

    sess_slim = ort.InferenceSession(str(tmp_slim), providers=["CPUExecutionProvider"])
    ort_slim = sess_slim.run(["actions"], {"obs": x})[0]
    slim_diff = float(np.max(np.abs(pt_act - ort_slim)))
    if slim_diff > 5e-3:
        tmp_slim.unlink(missing_ok=True)
        raise RuntimeError(f"FP16 ORT parity failed: {slim_diff:.2e} > 5e-3")

    shutil.move(str(tmp_slim), str(dest_onnx))
    return slim_diff


def cleanup_intermediates() -> int:
    removed = 0
    for run in ALL_W5_RUNS:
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
    base_book = json.loads(BASE_BOOK_PATH.read_text(encoding="utf-8"))
    if not BASE_EXAM_PATH.exists():
        print("[w5_promote] baseline exam missing; running full baseline first...", flush=True)
        cmd = [
            sys.executable,
            str(HERE / "tools" / "exam_v2.py"),
            "--models",
            "models/v3",
            "--book",
            str(BASE_BOOK_PATH),
            "--rounds",
            "2",
            "--trials",
            "20",
            "--getup-no-drain",
            "--hit-min-v",
            "2.5",
            "--skip-heldout",
            "--json",
            str(BASE_EXAM_PATH),
        ]
        subprocess.run(cmd, cwd=str(HERE), check=True)
    base_exam = json.loads(BASE_EXAM_PATH.read_text(encoding="utf-8"))

    summary = {
        "generated": time.strftime("%Y-%m-%d %H:%M:%S"),
        "promoted": [],
        "held": [],
        "details": {},
    }

    # 1. Get-up candidates first (so promoted Matt get-up is used for Matt match exam if it passes!)
    for name, run_id, rel_ckpt in GETUP_CANDIDATES:
        ckpt = HERE / rel_ckpt
        if not ckpt.exists():
            summary["held"].append({"name": name, "role": "getup", "run": run_id, "reason": "checkpoint missing"})
            continue
        cand_book = json.loads(json.dumps(base_book))
        cand_book[name]["getup"] = rel_ckpt
        out_json = EXAMS / f"w5_cand_getup_{name}.json"
        res = run_exam(name, cand_book, out_json, skip_box_chin=True)
        if not res or name not in res.get("boxers", {}):
            summary["held"].append({"name": name, "role": "getup", "run": run_id, "reason": "exam failed"})
            continue
        b_m = extract_metrics(base_exam["boxers"][name])
        c_m = extract_metrics(res["boxers"][name])
        ok = c_m["got_up"] > b_m["got_up"] and c_m["got_up"] >= 13
        reason = f"got_up {b_m['got_up']}/{b_m['trials']} -> {c_m['got_up']}/{c_m['trials']}"
        summary["details"][f"{name}_getup"] = {"base": b_m, "cand": c_m, "promoted": ok, "reason": reason}
        if ok:
            dest = RL_DIR / name.capitalize() / "getup.onnx"
            diff = export_and_verify(ckpt, dest, is_getup=True)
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
                    f"Wave 5 pure RL: {reason}, ort_fp16_diff={diff:.2e}",
                ],
                cwd=str(ROOT),
                check=True,
            )
            base_book[name]["getup"] = rel_ckpt
            summary["promoted"].append({"name": name, "role": "getup", "run": run_id, "reason": reason, "ort_diff": diff})
        else:
            summary["held"].append({"name": name, "role": "getup", "run": run_id, "reason": reason})

    # 2. Match candidates (each graded apples-to-apples against the same shipped opponents)
    for name, run_id, rel_ckpt in MATCH_CANDIDATES:
        ckpt = HERE / rel_ckpt
        if not ckpt.exists():
            summary["held"].append({"name": name, "role": "match", "run": run_id, "reason": "checkpoint missing"})
            continue
        cand_book = json.loads(json.dumps(base_book))
        cand_book[name]["match"] = rel_ckpt
        out_json = EXAMS / f"w5_cand_match_{name}.json"
        res = run_exam(name, cand_book, out_json, skip_box_chin=False)
        if not res or name not in res.get("boxers", {}):
            summary["held"].append({"name": name, "role": "match", "run": run_id, "reason": "exam failed"})
            continue
        b_m = extract_metrics(base_exam["boxers"][name])
        c_m = extract_metrics(res["boxers"][name])
        ok, reason = should_promote_match(name, b_m, c_m)
        summary["details"][f"{name}_match"] = {"base": b_m, "cand": c_m, "promoted": ok, "reason": reason}
        if ok:
            dest = RL_DIR / name.capitalize() / "match.onnx"
            diff = export_and_verify(ckpt, dest, is_getup=False)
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
                    f"Wave 5 pure RL: {c_m['pass']}/{c_m['total']}, {reason}, ort_fp16_diff={diff:.2e}",
                ],
                cwd=str(ROOT),
                check=True,
            )
            summary["promoted"].append({"name": name, "role": "match", "run": run_id, "reason": reason, "ort_diff": diff})
        else:
            summary["held"].append({"name": name, "role": "match", "run": run_id, "reason": reason})

    # 3. Verify manifest & clean intermediate checkpoints
    subprocess.run([sys.executable, str(HERE / "tools" / "brain_manifest.py"), "--check"], cwd=str(ROOT), check=True)
    summary["removed_intermediate_ckpts"] = cleanup_intermediates()
    SUMMARY_PATH.write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(f"[w5_promote] DONE: promoted={len(summary['promoted'])}, held={len(summary['held'])}, cleaned={summary['removed_intermediate_ckpts']}", flush=True)
    for p in summary["promoted"]:
        print(f"  PROMOTED {p['name']}/{p['role']} ({p['run']}): {p['reason']}", flush=True)
    for h in summary["held"]:
        print(f"  HELD     {h['name']}/{h['role']} ({h['run']}): {h['reason']}", flush=True)


if __name__ == "__main__":
    main()
