"""9-hour multi-phase overnight training pipeline for human-player humanoid Bob.

    uv run --no-sync python Training/tools/bob_9h_pipeline.py
    uv run --no-sync python Training/tools/bob_9h_pipeline.py --dry-run

Phases (9.00 hours total, one GPU job at a time):
  A (2.5 h): Bag form & 4-way footwork (bob_bag.xml, 2048 worlds)
  B (2.0 h): Mirror sparring (bob_spar.xml, 1024 rings = 2048 Bobs, daze + block)
  C (2.0 h): Sparring vs frozen #1-ranked Nick (bob_vs_nick_spar.xml, 1024 rings)
  D1 (1.0 h): Sparring vs frozen Matt (bob_vs_matt_spar.xml, 1024 rings)
  D2 (1.0 h): Sparring vs frozen Sokol (bob_vs_sokol_spar.xml, 1024 rings)
  E (0.5 h): Low-noise precision polish (bob_bag.xml, 2048 worlds, max-std 0.34)

After every phase:
  - Runs the 8-line C MuJoCo 4.1.0 exam (`player_c.py`) on Bob's latest checkpoint.
  - Scores orthodox stance, both-hand chin-height guard, 4-direction movement accuracy,
    and chin-height jab/cross kinetic chain.
  - Guards against regressions (next phase resumes from the best passing checkpoint).
  - Writes `Training/logs/bob_9h_summary.json`, `Training/logs/bob_9h_best.json`, and
    the 3-chart HTML report `Training/logs/bob_9h_report.html`.

Stop cleanly between phases by touching `Training/logs/bob_9h.stop`.
"""

from __future__ import annotations

import argparse
import csv
import json
import subprocess
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent.parent  # Training/
REPO = HERE.parent
LOGS = HERE / "logs"
CKPTS = HERE / "checkpoints"
STOP_FILE = LOGS / "bob_9h.stop"
SUMMARY_PATH = LOGS / "bob_9h_summary.json"
BEST_PATH = LOGS / "bob_9h_best.json"
REPORT_PATH = LOGS / "bob_9h_report.html"

sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE / "tools"))


def find_bob_ckpt(run_name: str) -> tuple[Path, Path]:
    d = CKPTS / run_name
    pt = d / "latest_bob.pt" if (d / "latest_bob.pt").exists() else d / "latest.pt"
    onnx_p = d / "latest_bob.onnx" if (d / "latest_bob.onnx").exists() else d / "latest.onnx"
    return pt, onnx_p


def make_fresh_critic(src_pt: Path, dst_pt: Path, std: float) -> Path:
    import torch
    from ppo import ActorCritic

    ck = torch.load(str(src_pt), map_location="cpu", weights_only=False)
    m = ActorCritic(108, 21, init_std=std)
    sd = m.state_dict()
    for k, v in ck["model"].items():
        if not k.startswith("critic."):
            sd[k] = v.clone()
    m.load_state_dict(sd)
    dst_pt.parent.mkdir(parents=True, exist_ok=True)
    torch.save(
        {"model": m.state_dict(), "obs_rms": ck["obs_rms"], "opt": {}, "extra": {"iter": 0, "from": str(src_pt)}},
        str(dst_pt),
    )
    return dst_pt


def ensure_frozen_opponent(name: str) -> Path:
    out = CKPTS / "onnx" / f"frozen_{name.lower()}_108.pt"
    if out.exists():
        return out
    src = REPO / "Assets" / "_Project" / "RL_Models" / name.capitalize() / "match.onnx"
    from warm_player import build_warm_start

    build_warm_start(str(src), str(out), std=0.01, mode="match")
    return out


def exam_checkpoint(pt: Path) -> dict:
    from player_c import load_policy, run_exam

    xml = str(HERE / "models" / "player" / "bob_bag.xml")
    solo = str(HERE / "models" / "player" / "bob_solo.xml")
    cfg = json.load(open(HERE / "models" / "player" / "bob_policy_config.json", encoding="utf-8"))
    cfg["action_filter"] = 0.35
    fn = load_policy(str(pt))
    return run_exam(xml, cfg, fn, solo_xml=solo)


def score_exam(res: dict) -> tuple[int, float]:
    """Return (lines_passed_of_8, composite_boxing_form_score)."""
    lines = ["balance", "move_fwd", "move_back", "move_strafe", "move_strafe_r", "punch_l", "punch_r", "guard"]
    passed = 0
    for k in lines:
        entry = res.get(k, {})
        ok = bool(entry.get("up", False))
        if k.startswith("move_"):
            ok = ok and float(entry.get("mean_v_err", 9.0)) <= 0.30
        elif k.startswith("punch_"):
            ok = ok and float(entry.get("peak_hand_mps", 0.0)) >= 3.5
        if ok:
            passed += 1

    bal = res.get("balance", {})
    pl = res.get("punch_l", {})
    pr = res.get("punch_r", {})
    # Higher is better: reward 8/8 pass, accurate 4-way movement, high hands near jaw,
    # orthodox blade (-20 deg), forward lean (+8 deg), fast chin-height jab & cross, opposite hand up
    v_mean = (
        sum(res.get(k, {}).get("mean_v_err", 0.6) for k in ("move_fwd", "move_back", "move_strafe", "move_strafe_r"))
        / 4.0
    )
    hands_z_pen = abs(bal.get("stance_hand_l_z", -0.5) - (-0.06)) + abs(bal.get("stance_hand_r_z", -0.5) - (-0.06))
    blade_pen = abs(bal.get("stance_blade_deg", 0.0) - (-20.0)) / 30.0
    hinge_pen = abs(bal.get("stance_hinge_deg", 0.0) - 8.0) / 20.0
    punch_z_pen = abs(pl.get("punch_rel_z", -0.5) - (-0.08)) + abs(pr.get("punch_rel_z", -0.5) - (-0.08))
    off_z_pen = abs(pl.get("offhand_rel_z", -0.5) - (-0.06)) + abs(pr.get("offhand_rel_z", -0.5) - (-0.06))
    punch_spd = min(8.0, pl.get("peak_hand_mps", 0.0)) + min(8.0, pr.get("peak_hand_mps", 0.0))
    twist_bonus = min(30.0, max(0.0, pr.get("torso_twist_deg", 0.0))) / 30.0

    score = (
        passed * 10.0
        + punch_spd * 0.6
        + twist_bonus * 2.0
        - v_mean * 8.0
        - hands_z_pen * 6.0
        - punch_z_pen * 6.0
        - off_z_pen * 4.0
        - blade_pen * 1.5
        - hinge_pen * 1.5
    )
    return passed, round(score, 3)


def svg_polyline(values: list[float], color: str, w: int = 760, h: int = 200) -> str:
    if not values:
        return ""
    lo, hi = min(values), max(values)
    span = max(1e-6, hi - lo)
    pts = []
    n = max(1, len(values) - 1)
    for i, v in enumerate(values):
        x = 30 + (w - 60) * (i / n)
        y = (h - 24) - (h - 48) * ((v - lo) / span)
        pts.append(f"{x:.1f},{y:.1f}")
    return f'<polyline fill="none" stroke="{color}" stroke-width="2.2" points="{" ".join(pts)}" />'


def write_html_report(summary: list[dict], best: dict | None) -> None:
    # Gather CSV series across all completed phases for the 3-chart report
    ret_series, verr_series, fall_series = [], [], []
    for item in summary:
        csv_p = LOGS / f"{item['run_name']}.csv"
        if not csv_p.exists():
            continue
        with open(csv_p, encoding="utf-8") as fh:
            for row in csv.DictReader(fh):
                try:
                    ret_series.append(float(row.get("ep_return", 0.0)))
                    verr_series.append(float(row.get("v_err", 0.0)))
                    fall_series.append(float(row.get("fall_rate", 0.0)))
                except ValueError:
                    pass

    def downsample(xs: list[float], cap: int = 400) -> list[float]:
        if len(xs) <= cap:
            return xs
        step = max(1, len(xs) // cap)
        return xs[::step]

    ret_s = downsample(ret_series)
    verr_s = downsample(verr_series)
    fall_s = downsample(fall_series)

    rows_html = []
    for item in summary:
        ex = item.get("exam", {})
        bal = ex.get("balance", {})
        pl = ex.get("punch_l", {})
        pr = ex.get("punch_r", {})
        rows_html.append(
            f"<tr><td>{item['run_name']}</td><td>{item['hours']:.2f}h</td><td>{item['passed']}/8</td>"
            f"<td>{item['score']:.2f}</td>"
            f"<td>{bal.get('stance_blade_deg', '-')}&deg; / {bal.get('stance_hinge_deg', '-')}&deg;</td>"
            f"<td>L {bal.get('stance_hand_l_z', '-')} / R {bal.get('stance_hand_r_z', '-')}</td>"
            f"<td>{ex.get('move_fwd', {}).get('mean_v_err', '-')} / {ex.get('move_back', {}).get('mean_v_err', '-')} / "
            f"{ex.get('move_strafe', {}).get('mean_v_err', '-')} / {ex.get('move_strafe_r', {}).get('mean_v_err', '-')}</td>"
            f"<td>{pl.get('peak_hand_mps', '-')} m/s (z={pl.get('punch_rel_z', '-')})</td>"
            f"<td>{pr.get('peak_hand_mps', '-')} m/s (z={pr.get('punch_rel_z', '-')}, twist={pr.get('torso_twist_deg', '-')}&deg;)</td></tr>"
        )

    best_txt = f"{best['run_name']} ({best['passed']}/8, score {best['score']:.2f})" if best else "in progress"
    html = f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8" />
<title>PoBox — Bob 9-Hour Boxing Movement &amp; Form Report</title>
<style>
  body {{ font-family: system-ui, sans-serif; background: #0d1117; color: #e6edf3; margin: 0; padding: 24px; }}
  h1, h2 {{ margin: 0 0 10px; }}
  p.lead {{ color: #9ea7b3; max-width: 900px; }}
  .charts {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(360px, 1fr)); gap: 16px; margin: 20px 0; }}
  .card {{ background: #161b22; border: 1px solid #30363d; border-radius: 10px; padding: 14px; }}
  table {{ width: 100%; border-collapse: collapse; margin-top: 16px; font-size: 13px; }}
  th, td {{ border: 1px solid #30363d; padding: 8px; text-align: left; }}
  th {{ background: #161b22; }}
</style>
</head>
<body>
  <h1>Bob 9-Hour Boxing Movement &amp; Form Report</h1>
  <p class="lead"><strong>Executive summary:</strong> Best checkpoint so far: <code>{best_txt}</code>.
  Trained across 6 sequential phases (bag form, mirror sparring, Nick, Matt, Sokol, precision polish) on MuJoCo 4.1.0.</p>
  <p class="lead"><strong>Practitioner notes:</strong> Tracks orthodox stance blade (-20&deg;), athletic forward hinge (+8&deg;),
  both-hand jaw guard (z &asymp; -0.06 m), 4-direction velocity error, and chin-height jab/cross extension + torso whip.</p>
  <div class="charts">
    <div class="card">
      <h3>1. Episode Return (across phases)</h3>
      <svg viewBox="0 0 760 200" width="100%">{svg_polyline(ret_s, "#3fb950")}</svg>
    </div>
    <div class="card">
      <h3>2. 4-Way Movement Velocity Error (m/s)</h3>
      <svg viewBox="0 0 760 200" width="100%">{svg_polyline(verr_s, "#58a6ff")}</svg>
    </div>
    <div class="card">
      <h3>3. Fall Rate per Episode</h3>
      <svg viewBox="0 0 760 200" width="100%">{svg_polyline(fall_s, "#f85149")}</svg>
    </div>
  </div>
  <h2>Phase-by-Phase C MuJoCo 4.1.0 8-Line Exam</h2>
  <table>
    <thead>
      <tr>
        <th>Phase</th><th>Duration</th><th>Exam</th><th>Score</th>
        <th>Blade / Hinge</th><th>Guard Hands Z (m)</th>
        <th>Move Err F/B/L/R (m/s)</th><th>Left Jab</th><th>Right Cross</th>
      </tr>
    </thead>
    <tbody>{"".join(rows_html)}</tbody>
  </table>
</body>
</html>"""
    REPORT_PATH.write_text(html, encoding="utf-8")


PHASES = [
    {
        "run_name": "bob_9h_a_bag_form",
        "xml": "models/player/bob_bag.xml",
        "num_envs": 2048,
        "hours": 2.5,
        "opponent": None,
        "reset_std": 0.45,
        "max_std": 0.50,
        "entropy": 0.002,
        "lr": 1e-3,
        "extra": ["--disturb", "1.0", "--shove-max", "28.0"],
    },
    {
        "run_name": "bob_9h_b_mirror_spar",
        "xml": "models/player/bob_spar.xml",
        "num_envs": 1024,
        "hours": 2.0,
        "opponent": None,
        "reset_std": 0.38,
        "max_std": 0.45,
        "entropy": 0.002,
        "lr": 8e-4,
        "extra": ["--daze", "--block-w", "0.30"],
    },
    {
        "run_name": "bob_9h_c_vs_nick",
        "xml": "models/player/bob_vs_nick_spar.xml",
        "num_envs": 1024,
        "hours": 2.0,
        "opponent": "nick",
        "reset_std": 0.35,
        "max_std": 0.42,
        "entropy": 0.002,
        "lr": 6e-4,
        "extra": ["--daze", "--block-w", "0.35"],
    },
    {
        "run_name": "bob_9h_d1_vs_matt",
        "xml": "models/player/bob_vs_matt_spar.xml",
        "num_envs": 1024,
        "hours": 1.0,
        "opponent": "matt",
        "reset_std": 0.32,
        "max_std": 0.40,
        "entropy": 0.002,
        "lr": 5e-4,
        "extra": ["--daze", "--block-w", "0.35"],
    },
    {
        "run_name": "bob_9h_d2_vs_sokol",
        "xml": "models/player/bob_vs_sokol_spar.xml",
        "num_envs": 1024,
        "hours": 1.0,
        "opponent": "sokol",
        "reset_std": 0.32,
        "max_std": 0.40,
        "entropy": 0.002,
        "lr": 5e-4,
        "extra": ["--daze", "--block-w", "0.35"],
    },
    {
        "run_name": "bob_9h_e_polish",
        "xml": "models/player/bob_bag.xml",
        "num_envs": 2048,
        "hours": 0.5,
        "opponent": None,
        "reset_std": 0.28,
        "max_std": 0.34,
        "entropy": 0.001,
        "lr": 3e-4,
        "extra": ["--disturb", "1.0", "--shove-max", "28.0"],
    },
]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--start-ckpt", default="")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    LOGS.mkdir(parents=True, exist_ok=True)
    if STOP_FILE.exists():
        STOP_FILE.unlink()

    # Pick strongest existing starting point for Phase A
    if args.start_ckpt:
        cur_pt = Path(args.start_ckpt)
    elif (CKPTS / "player_bob_boxer2" / "latest.pt").exists():
        cur_pt = CKPTS / "player_bob_boxer2" / "latest.pt"
    elif (CKPTS / "player_bob_boxer1" / "latest.pt").exists():
        cur_pt = CKPTS / "player_bob_boxer1" / "latest.pt"
    else:
        cur_pt = CKPTS / "player_bob_s2" / "latest.pt"

    print(f"[bob_9h] Starting 9.0h pipeline from {cur_pt}", flush=True)
    for opp in ("nick", "matt", "sokol"):
        p = ensure_frozen_opponent(opp)
        print(f"[bob_9h] Frozen opponent ready: {p}", flush=True)

    summary: list[dict] = []
    best: dict | None = None

    for idx, ph in enumerate(PHASES):
        if STOP_FILE.exists():
            print(f"[bob_9h] Stop file {STOP_FILE} detected before {ph['run_name']}; exiting cleanly.", flush=True)
            break

        warm_pt = CKPTS / "onnx" / f"warm_{ph['run_name']}.pt"
        if not args.dry_run:
            make_fresh_critic(cur_pt, warm_pt, ph["reset_std"])

        resume_args = [str(warm_pt)]
        freeze_args: list[str] = []
        if ph["opponent"]:
            opp_pt = ensure_frozen_opponent(ph["opponent"])
            resume_args.append(str(opp_pt))
            freeze_args = ["--freeze", ph["opponent"]]

        cmd = [
            sys.executable,
            "train_box.py",
            "--stage",
            "player",
            "--xml",
            ph["xml"],
            "--num-envs",
            str(ph["num_envs"]),
            "--resume",
            *resume_args,
            *freeze_args,
            "--lr",
            str(ph["lr"]),
            "--reset-std",
            str(ph["reset_std"]),
            "--max-std",
            str(ph["max_std"]),
            "--entropy-coef",
            str(ph["entropy"]),
            "--speed-limit",
            "--fatigue-ceiling",
            "--action-filter",
            "0.35",
            "--max-hours",
            str(ph["hours"]),
            "--run-name",
            ph["run_name"],
            "--keep-old-runs",
            *ph["extra"],
        ]
        if idx > 0:
            cmd.append("--no-tensorboard")

        print(f"\n[bob_9h] === Phase {idx + 1}/{len(PHASES)}: {ph['run_name']} ({ph['hours']}h) ===", flush=True)
        print("[bob_9h] CMD:", " ".join(cmd), flush=True)
        if args.dry_run:
            continue

        t0 = time.time()
        rc = subprocess.call(cmd, cwd=str(HERE))
        elapsed_h = (time.time() - t0) / 3600.0
        pt, onnx_p = find_bob_ckpt(ph["run_name"])
        if not pt.exists():
            print(
                f"[bob_9h] WARNING: {ph['run_name']} produced no checkpoint (rc={rc}); keeping previous {cur_pt}",
                flush=True,
            )
            continue

        res = exam_checkpoint(pt)
        passed, sc = score_exam(res)
        entry = {
            "run_name": ph["run_name"],
            "hours": round(elapsed_h, 3),
            "rc": rc,
            "pt": str(pt),
            "onnx": str(onnx_p),
            "passed": passed,
            "score": sc,
            "exam": res,
        }
        summary.append(entry)
        SUMMARY_PATH.write_text(json.dumps(summary, indent=2), encoding="utf-8")

        if best is None or (passed, sc) > (best["passed"], best["score"]):
            best = entry
            BEST_PATH.write_text(json.dumps(best, indent=2), encoding="utf-8")

        write_html_report(summary, best)
        print(
            f"[bob_9h] DONE {ph['run_name']} ({elapsed_h:.2f}h) -> {passed}/8 score={sc:.2f} | "
            f"best={best['run_name']} ({best['passed']}/8, {best['score']:.2f})",
            flush=True,
        )
        print(json.dumps(res, indent=2), flush=True)

        # Anti-regression handoff: only carry forward if balance & movement still stand up
        if res.get("balance", {}).get("up") and res.get("move_fwd", {}).get("up"):
            cur_pt = pt
        elif best is not None:
            print(f"[bob_9h] Phase {ph['run_name']} lost balance; rolling next phase back to {best['pt']}", flush=True)
            cur_pt = Path(best["pt"])

    if best is not None:
        print(
            f"\n[bob_9h] PIPELINE COMPLETE. BEST={best['run_name']} ({best['passed']}/8, score={best['score']:.2f})",
            flush=True,
        )
        print(f"[bob_9h] BEST_PT={best['pt']}", flush=True)
        print(f"[bob_9h] BEST_ONNX={best['onnx']}", flush=True)
        print(f"[bob_9h] REPORT={REPORT_PATH}", flush=True)


if __name__ == "__main__":
    main()
