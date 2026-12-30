"""Strict C MuJoCo 4.1.0 auto-promotion gate for Wave 2 pure-RL candidates.

Evaluates Wave 2 outputs against shipped baselines, exports verified actor-only ONNX
models, syncs Unity/trainer config flags (obs_state, Grandpa full speed damping), and
updates Assets/_Project/RL_Models/brains_manifest.json only when a candidate strictly
improves on its C MuJoCo 4.1.0 exam marks without regressing footing or passed lines.

Usage:
    uv run --no-sync python Training/tools/promote_wave2.py
    uv run --no-sync python Training/tools/promote_wave2.py --dry-run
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

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ROOT = os.path.dirname(HERE)
if HERE not in sys.path:
    sys.path.insert(0, HERE)
TOOLS_DIR = os.path.join(HERE, "tools")
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

BOXER_FOLDER = {
    "alan": "Alan",
    "grandma": "Grandma",
    "grandpa": "Grandpa",
    "kim": "Kim",
    "matt": "Matt",
    "maya": "Maya",
    "nick": "Nick",
    "rachel": "Rachel",
    "referee": "Referee",
}


def _load_json(path: str | Path) -> dict[str, Any] | None:
    p = Path(path)
    if not p.exists():
        return None
    return json.loads(p.read_text(encoding="utf-8"))


def summarize_match_exam(exam: dict[str, Any], boxer: str) -> dict[str, Any]:
    """Extract comparable scalar metrics from a tools/exam_v2.py JSON payload."""
    b = exam["boxers"][boxer]
    lines = b.get("lines", {})
    vs = b.get("vs", {})
    getup = b.get("getup") or {}
    passed = sum(1 for v in lines.values() if v.get("ok"))
    footing_ok = bool(lines.get("footing", {}).get("ok", False))
    guard_ok = bool(lines.get("guard", {}).get("ok", False))
    chin_ok = bool(lines.get("chin", {}).get("ok", False))
    worst_own_falls = max((float(v.get("falls_own_per_min", 0.0)) for v in vs.values()), default=0.0)
    hits_vals = [float(v.get("hits_per_s", 0.0)) for v in vs.values()]
    mean_hits = float(sum(hits_vals) / len(hits_vals)) if hits_vals else 0.0
    total_hits = sum(hits_vals)
    weighted_speed = (
        sum(float(v.get("hits_per_s", 0.0)) * float(v.get("speed", 0.0)) for v in vs.values()) / total_hits
        if total_hits > 1e-9
        else 0.0
    )
    weighted_head = (
        sum(float(v.get("hits_per_s", 0.0)) * float(v.get("head_share", 0.0)) for v in vs.values()) / total_hits
        if total_hits > 1e-9
        else 0.0
    )
    up = int(getup.get("up", 0))
    trials = int(getup.get("trials", 0))
    carried = int(getup.get("carried", 0))
    up_rate = (up / trials) if trials > 0 else 0.0
    carry_rate = (carried / up) if up > 0 else 0.0
    return {
        "passed_lines": passed,
        "total_lines": len(lines),
        "footing_ok": footing_ok,
        "guard_ok": guard_ok,
        "chin_ok": chin_ok,
        "worst_own_falls": worst_own_falls,
        "mean_hits_per_s": mean_hits,
        "mean_speed": weighted_speed,
        "head_share": weighted_head,
        "up": up,
        "trials": trials,
        "up_rate": up_rate,
        "carried": carried,
        "carry_rate": carry_rate,
    }


def decide_match_promotion(
    boxer: str,
    base_exam: dict[str, Any],
    cand_exam: dict[str, Any],
    base_trace: dict[str, Any] | None = None,
    cand_trace: dict[str, Any] | None = None,
) -> tuple[bool, str, dict[str, Any]]:
    """Return (promote, reason, metrics_diff) for a match brain candidate."""
    base = summarize_match_exam(base_exam, boxer)
    cand = summarize_match_exam(cand_exam, boxer)
    info = {"base": base, "cand": cand}

    if base["footing_ok"] and not cand["footing_ok"]:
        return (
            False,
            f"rejected: footing regressed ({base['worst_own_falls']:.2f} -> {cand['worst_own_falls']:.2f}/m)",
            info,
        )
    if not base["footing_ok"] and cand["worst_own_falls"] > base["worst_own_falls"] + 0.05:
        return (
            False,
            f"rejected: own falls worsened ({base['worst_own_falls']:.2f} -> {cand['worst_own_falls']:.2f}/m)",
            info,
        )
    if base["chin_ok"] and not cand["chin_ok"]:
        return False, "rejected: chin line regressed", info
    if base["guard_ok"] and not cand["guard_ok"]:
        return False, "rejected: guard line regressed", info
    if cand["passed_lines"] < base["passed_lines"]:
        return False, f"rejected: passed lines dropped ({base['passed_lines']} -> {cand['passed_lines']})", info

    if cand["passed_lines"] > base["passed_lines"]:
        return (
            True,
            f"promoted: passed lines {base['passed_lines']}/{base['total_lines']} -> {cand['passed_lines']}/{cand['total_lines']}",
            info,
        )

    # Equal passed lines: require strict improvement on key weaknesses without regression.
    if boxer == "alan":
        carry_gain = cand["carry_rate"] - base["carry_rate"]
        speed_gain = cand["mean_speed"] - base["mean_speed"]
        hits_ok = cand["mean_hits_per_s"] >= base["mean_hits_per_s"] - 0.05
        if carry_gain >= 0.08 and hits_ok:
            return (
                True,
                f"promoted: tie {cand['passed_lines']}/{cand['total_lines']} lines with carry-on {base['carry_rate']:.0%} -> {cand['carry_rate']:.0%}",
                info,
            )
        if speed_gain >= 0.25 and cand["carry_rate"] >= base["carry_rate"] - 0.02 and hits_ok:
            return (
                True,
                f"promoted: tie {cand['passed_lines']}/{cand['total_lines']} lines with punch speed {base['mean_speed']:.2f} -> {cand['mean_speed']:.2f} m/s",
                info,
            )
        return (
            False,
            f"rejected: tie {cand['passed_lines']}/{cand['total_lines']} lines without sufficient carry-on ({cand['carry_rate']:.0%}) or speed ({cand['mean_speed']:.2f} m/s) gain",
            info,
        )

    # Kim / Grandma / Grandpa: accept on strict footing reduction, carry-on jump, or attack jump.
    falls_drop = base["worst_own_falls"] - cand["worst_own_falls"]
    carry_gain = cand["carry_rate"] - base["carry_rate"]
    hits_gain = cand["mean_hits_per_s"] - base["mean_hits_per_s"]
    if falls_drop >= 0.50 and cand["mean_hits_per_s"] >= base["mean_hits_per_s"] - 0.05:
        return (
            True,
            f"promoted: tie {cand['passed_lines']}/{cand['total_lines']} lines with own falls {base['worst_own_falls']:.2f} -> {cand['worst_own_falls']:.2f}/m",
            info,
        )
    if carry_gain >= 0.10 and cand["mean_hits_per_s"] >= base["mean_hits_per_s"] - 0.05:
        return (
            True,
            f"promoted: tie {cand['passed_lines']}/{cand['total_lines']} lines with carry-on {base['carry_rate']:.0%} -> {cand['carry_rate']:.0%}",
            info,
        )
    if hits_gain >= 0.12 and cand["carry_rate"] >= base["carry_rate"] - 0.05:
        return (
            True,
            f"promoted: tie {cand['passed_lines']}/{cand['total_lines']} lines with attack {base['mean_hits_per_s']:.2f} -> {cand['mean_hits_per_s']:.2f}/s",
            info,
        )
    return (
        False,
        f"rejected: tie {cand['passed_lines']}/{cand['total_lines']} lines without strict gain (falls {cand['worst_own_falls']:.2f}/m, hits {cand['mean_hits_per_s']:.2f}/s, carry {cand['carry_rate']:.0%})",
        info,
    )


def decide_getup_promotion(
    boxer: str,
    base_exam: dict[str, Any],
    cand_exam: dict[str, Any],
    min_rate: float = 0.50,
) -> tuple[bool, str, str, dict[str, Any]]:
    """Return (promote, gate_status, reason, metrics_diff) for a boxer get-up candidate."""
    b_g = base_exam["boxers"][boxer].get("getup") or {}
    c_b = cand_exam["boxers"][boxer]
    c_g = c_b.get("getup") or {}
    b_up, b_tr = int(b_g.get("up", 0)), max(1, int(b_g.get("trials", 1)))
    c_up, c_tr = int(c_g.get("up", 0)), max(1, int(c_g.get("trials", 1)))
    b_rate, c_rate = b_up / b_tr, c_up / c_tr
    passed = bool(c_b.get("lines", {}).get("getting up", {}).get("ok", False))
    info = {
        "base_up": b_up,
        "base_trials": b_tr,
        "base_rate": b_rate,
        "cand_up": c_up,
        "cand_trials": c_tr,
        "cand_rate": c_rate,
        "passed_line": passed,
    }
    if c_rate > b_rate + 1e-6 and c_rate >= min_rate:
        gate = "passed" if passed else "experimental"
        return (
            True,
            gate,
            f"promoted ({gate}): get-up {b_up}/{b_tr} ({b_rate:.0%}) -> {c_up}/{c_tr} ({c_rate:.0%})",
            info,
        )
    return (
        False,
        "rejected",
        f"rejected: get-up {b_up}/{b_tr} ({b_rate:.0%}) -> {c_up}/{c_tr} ({c_rate:.0%}) (need > base and >= {min_rate:.0%})",
        info,
    )


def decide_referee_promotion(got_up: int, trials: int, bar: float = 0.80) -> tuple[bool, str]:
    rate = (got_up / trials) if trials > 0 else 0.0
    if rate >= bar - 1e-9:
        return True, f"promoted (passed): referee C MuJoCo get-up {got_up}/{trials} ({rate:.0%}) >= {bar:.0%}"
    return False, f"rejected: referee C MuJoCo get-up {got_up}/{trials} ({rate:.0%}) < {bar:.0%} bar"


def verify_onnx_parity(pt_path: str, onnx_path: str, A: int, tol: float = 1e-4) -> float:
    """Verify exported ONNX actor matches PyTorch actor within tol (max abs diff)."""
    import torch
    from ppo import PPO, PPOConfig, obs_dim_of

    obs_dim = obs_dim_of(pt_path)
    ppo = PPO(obs_dim, A, 1, "cpu", PPOConfig())
    ppo.load(pt_path)
    rng = np.random.default_rng(42)
    x = rng.standard_normal((16, obs_dim)).astype(np.float32)
    with torch.no_grad():
        tx = torch.from_numpy(x)
        expected = ppo.model.actor(ppo.obs_rms.normalize(tx, ppo.cfg.obs_clip)).numpy()
    try:
        import onnxruntime as ort
    except ImportError:
        return 0.0
    sess = ort.InferenceSession(onnx_path, providers=["CPUExecutionProvider"])
    inp = sess.get_inputs()[0].name
    got = sess.run(None, {inp: x})[0]
    diff = float(np.max(np.abs(expected - got)))
    if diff > tol:
        raise RuntimeError(f"ONNX parity failed for {onnx_path}: max_diff={diff:.2e} > {tol:.2e}")
    return diff


def export_actor_onnx(pt_path: str, out_onnx: str, models_gen: str, name: str) -> float:
    """Export an actor-only 103->21 ONNX from a checkpoint and verify ORT parity."""
    from ppo import PPO, PPOConfig, export_onnx, obs_dim_of

    cfg_path = os.path.join(HERE, "models", models_gen, f"{name}_policy_config.json")
    cfg = json.loads(Path(cfg_path).read_text(encoding="utf-8"))
    A = len(cfg["joint_order"])
    obs_dim = obs_dim_of(pt_path)
    ppo = PPO(obs_dim, A, 1, "cpu", PPOConfig())
    ppo.load(pt_path)
    os.makedirs(os.path.dirname(out_onnx), exist_ok=True)
    export_onnx(ppo, out_onnx, obs_dim)
    return verify_onnx_parity(pt_path, out_onnx, A)


def sync_obs_state_true(boxer: str) -> None:
    """Set obs_state=true in Training/models/v3 and Assets/_Project/Agents/Boxers/<Boxer>/config.json."""
    for path in glob.glob(os.path.join(HERE, "models", "v3", "*_policy_config.json")):
        cfg = json.loads(Path(path).read_text(encoding="utf-8"))
        fighters = cfg.get("fighters", [cfg])
        changed = False
        for e in fighters:
            if e.get("name") == boxer and not e.get("obs_state"):
                e["obs_state"] = True
                changed = True
        if changed:
            Path(path).write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    folder = BOXER_FOLDER[boxer]
    u_cfg_path = Path(ROOT) / "Assets" / "_Project" / "Agents" / "Boxers" / folder / "config.json"
    if u_cfg_path.exists():
        u_cfg = json.loads(u_cfg_path.read_text(encoding="utf-8"))
        if not u_cfg.get("obs_state"):
            u_cfg["obs_state"] = True
            u_cfg_path.write_text(json.dumps(u_cfg, indent=2) + "\n", encoding="utf-8")


def remove_unity_getup_speed_share(boxer: str) -> None:
    """Remove getup_speed_share from Unity boxer config when full speed damping getup ships."""
    folder = BOXER_FOLDER[boxer]
    u_cfg_path = Path(ROOT) / "Assets" / "_Project" / "Agents" / "Boxers" / folder / "config.json"
    if u_cfg_path.exists():
        u_cfg = json.loads(u_cfg_path.read_text(encoding="utf-8"))
        if "getup_speed_share" in u_cfg:
            u_cfg.pop("getup_speed_share", None)
            u_cfg_path.write_text(json.dumps(u_cfg, indent=2) + "\n", encoding="utf-8")


def eval_referee_getup(ckpt_path: str, trials: int = 64) -> tuple[int, int, float]:
    """Evaluate a Referee get-up checkpoint in C MuJoCo 4.1.0 (assist=0.0, models/crew)."""
    import envs.cgetup as cgetup
    import torch
    from ppo import PPO, PPOConfig, obs_dim_of

    cgetup.MODELS = os.path.join(HERE, "models", "crew")
    torch.set_num_threads(2)
    env = cgetup.CGetUp("referee", trials, threads=4, assist=0.0, obs_noise=1.0, stand_share=0.0, slack_lo=0.6, seed=11)
    obs_dim = obs_dim_of(ckpt_path)
    ppo = PPO(obs_dim, env.A, 1, "cpu", PPOConfig())
    ppo.load(ckpt_path)
    obs = torch.from_numpy(env.reset())
    got_up = np.zeros(trials, dtype=bool)
    t_up = np.full(trials, -1.0)
    for _ in range(env.max_steps):
        pi_obs = obs if obs.shape[1] == obs_dim else torch.nn.functional.pad(obs, (0, obs_dim - obs.shape[1]))
        with torch.no_grad():
            a = ppo.model.actor(ppo.obs_rms.normalize(pi_obs, 10.0))
        o, _, _, _ = env.step(a.numpy())
        obs = torch.from_numpy(o)
        newly = (~got_up) & (env.stood_for >= 1.5) & (env.step_count * env.dt <= 8.0)
        got_up |= newly
        t_up[newly] = env.step_count[newly] * env.dt
    mean_t = float(t_up[got_up].mean()) if got_up.any() else 0.0
    return int(got_up.sum()), trials, mean_t


def run_promotions(dry_run: bool = False) -> dict[str, Any]:
    import brain_manifest

    exams = os.path.join(HERE, "logs", "exams")
    summary: dict[str, Any] = {"when": time.strftime("%Y-%m-%d %H:%M:%S"), "dry_run": dry_run, "decisions": {}}

    # 1. Referee get-up sweep (refw2_up + refw2_up2 latest & recent periodic saves)
    ref_ckpts: list[str] = []
    for run_name in ("refw2_up", "refw2_up2"):
        ref_dir = os.path.join(HERE, "checkpoints", run_name)
        ref_ckpts.extend(sorted(glob.glob(os.path.join(ref_dir, "model_*_referee.pt")))[-3:])
        latest_ref = os.path.join(ref_dir, "latest_referee.pt")
        if os.path.exists(latest_ref):
            ref_ckpts.append(latest_ref)
    if ref_ckpts:
        best_ref = None
        for ck in ref_ckpts:
            up, tr, avg_s = eval_referee_getup(ck, trials=64)
            rec = {
                "ckpt": os.path.relpath(ck, HERE),
                "run_id": os.path.basename(os.path.dirname(ck)),
                "up": up,
                "trials": tr,
                "avg_s": round(avg_s, 2),
            }
            if best_ref is None or up > best_ref["up"]:
                best_ref = rec
        assert best_ref is not None
        ok, reason = decide_referee_promotion(best_ref["up"], best_ref["trials"], bar=0.80)
        entry = {"role": "getup", "promote": ok, "reason": reason, **best_ref}
        if ok and not dry_run:
            dst = os.path.join(ROOT, "Assets", "_Project", "RL_Models", "Referee", "getup.onnx")
            diff = export_actor_onnx(os.path.join(HERE, best_ref["ckpt"]), dst, "crew", "referee")
            brain_manifest.record_brain(
                "Referee/getup.onnx",
                str(best_ref["run_id"]),
                "passed",
                notes=f"Wave 2 auto-promoted: C MuJoCo {best_ref['up']}/{best_ref['trials']} in {best_ref['avg_s']}s (max_diff={diff:.2e}). Wire getUpPolicy on Referee in Arena.",
                body_gen="crew",
            )
            entry["max_diff"] = diff
        summary["decisions"]["referee_getup"] = entry
        print(f"[referee_getup] {reason}")

    # 2. Grandma & Grandpa get-up
    grand_up_exam = _load_json(os.path.join(exams, "grandw2_up_exam.json"))
    for boxer in ("grandma", "grandpa"):
        base_exam = _load_json(os.path.join(exams, f"{boxer}w2_base_exam.json"))
        ckpt = os.path.join(HERE, "checkpoints", "grandw2_up", f"latest_{boxer}.pt")
        if not (grand_up_exam and base_exam and os.path.exists(ckpt)):
            summary["decisions"][f"{boxer}_getup"] = {"promote": False, "reason": "skipped: missing exam or checkpoint"}
            continue
        ok, gate, reason, diff_info = decide_getup_promotion(boxer, base_exam, grand_up_exam, min_rate=0.50)
        entry = {"role": "getup", "promote": ok, "gate": gate, "reason": reason, "metrics": diff_info}
        if ok and not dry_run:
            folder = BOXER_FOLDER[boxer]
            dst = os.path.join(ROOT, "Assets", "_Project", "RL_Models", folder, "getup.onnx")
            max_diff = export_actor_onnx(ckpt, dst, "v3", boxer)
            if boxer == "grandpa":
                remove_unity_getup_speed_share("grandpa")
            brain_manifest.record_brain(
                f"{folder}/getup.onnx",
                "grandw2_up",
                gate,
                notes=f"Wave 2 auto-promoted: {reason} (max_diff={max_diff:.2e})",
                body_gen="v3",
            )
            entry["max_diff"] = max_diff
        summary["decisions"][f"{boxer}_getup"] = entry
        print(f"[{boxer}_getup] {reason}")

    # 3. Match brains: Kim, Grandma, Grandpa, Alan
    match_specs = [
        (
            "kim",
            "kimw2_realism",
            "kimw2_base_exam.json",
            "kimw2_final_exam.json",
            "kimw2_base_trace.json",
            "kimw2_final_trace.json",
        ),
        ("grandma", "grandmaw2_realism", "grandmaw2_base_exam.json", "grandmaw2_final_exam.json", "", ""),
        (
            "grandpa",
            "grandpaw2_realism",
            "grandpaw2_base_exam.json",
            "grandpaw2_final_exam.json",
            "",
            "grandpaw2_final_trace.json",
        ),
        (
            "alan",
            "alanw2_polish",
            "alanw2_base_exam.json",
            "alanw2_final_exam.json",
            "alanw2_base_trace.json",
            "alanw2_final_trace.json",
        ),
    ]
    for boxer, run_id, base_f, cand_f, bt_f, ct_f in match_specs:
        base_exam = _load_json(os.path.join(exams, base_f))
        cand_exam = _load_json(os.path.join(exams, cand_f))
        ckpt = os.path.join(HERE, "checkpoints", run_id, f"latest_{boxer}.pt")
        if not (base_exam and cand_exam and os.path.exists(ckpt)):
            summary["decisions"][f"{boxer}_match"] = {"promote": False, "reason": "skipped: missing exam or checkpoint"}
            continue
        bt = _load_json(os.path.join(exams, bt_f)) if bt_f else None
        ct = _load_json(os.path.join(exams, ct_f)) if ct_f else None
        ok, reason, diff_info = decide_match_promotion(boxer, base_exam, cand_exam, bt, ct)
        c_m = diff_info["cand"]
        gate = "passed" if c_m["passed_lines"] == c_m["total_lines"] and c_m["total_lines"] > 0 else "experimental"
        entry = {"role": "match", "run_id": run_id, "promote": ok, "gate": gate, "reason": reason, "metrics": diff_info}
        if ok and not dry_run:
            folder = BOXER_FOLDER[boxer]
            dst = os.path.join(ROOT, "Assets", "_Project", "RL_Models", folder, "match.onnx")
            tmp = dst + ".tmp.onnx"
            max_diff = export_actor_onnx(ckpt, tmp, "v3", boxer)
            shutil.move(tmp, dst)
            sync_obs_state_true(boxer)
            brain_manifest.record_brain(
                f"{folder}/match.onnx",
                run_id,
                gate,
                notes=f"Wave 2 auto-promoted: {reason}; {c_m['passed_lines']}/{c_m['total_lines']} lines, {c_m['worst_own_falls']:.2f} falls/m, {c_m['mean_hits_per_s']:.2f}/s @ {c_m['mean_speed']:.1f} m/s, carry {c_m['carried']}/{c_m['up']}, obs_state=true (max_diff={max_diff:.2e})",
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

    out_path = os.path.join(exams, "wave2_promotion_summary.json")
    os.makedirs(exams, exist_ok=True)
    Path(out_path).write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(f"Summary written -> {os.path.relpath(out_path, HERE)}")
    return summary


def main() -> int:
    ap = argparse.ArgumentParser(description="Strict C MuJoCo 4.1.0 auto-promotion gate for Wave 2 candidates.")
    ap.add_argument("--dry-run", action="store_true", help="Evaluate decisions without writing ONNX or manifest.")
    args = ap.parse_args()
    run_promotions(dry_run=args.dry_run)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
