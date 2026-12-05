"""The 2-3 December 2026 night's report: one HTML page, the exam lines of each boxer's best run tonight against its
shipped brain (the 4.1.0 baseline exams), and three training charts drawn as inline SVG from the runs' CSVs, each told
three ways (glance, read, study), as tools/night_report.py does.

    python tools/report_1202.py --out ../docs/reports/2026-12-03-n41.html
"""

import argparse
import html
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from night_report import series, svg  # noqa: E402  (same folder: the chart drawing is shared, not copied)

EXAMS = "logs/exams"
BOXERS = ["matt", "sokol", "kim", "grandpa", "grandma", "nick", "zombie", "trump"]
# Each boxer's runs tonight, in the order they ran.
RUNS = {
    "matt": ["n41_matt", "n41b_matt", "n41c_matt"],
    "sokol": ["n41_sokol", "n41b_sokol"],
    "kim": ["n41_kim", "n41b_kim"],
    "grandpa": ["n41_grandpa", "n41b_grandpa"],
    "grandma": ["n41_grandma", "n41b_grandma"],
    "nick": ["n41_nick"],
    "zombie": ["n41_zombie"],
    "trump": ["n41_trump", "n41f_trump"],
}
LINES = ["footing", "attack", "under pressure", "guard", "chin", "getting up", "carrying on"]


def exam(path, name):
    if not os.path.exists(path):
        return None
    with open(path, encoding="utf-8") as f:
        return json.load(f)["boxers"].get(name)


def passed(e):
    return sum(1 for v in e["lines"].values() if v["ok"]) if e else -1


def best(name):
    """(run, exam) of the run passing most lines tonight; a tie goes to the earlier run (as good, less trained)."""
    found = [(r, exam(f"{EXAMS}/n1202/{r}.json", name)) for r in RUNS[name]]
    found = [(r, e) for r, e in found if e]
    if not found:
        return None, None
    return max(found, key=lambda x: (passed(x[1]), -RUNS[name].index(x[0])))


def cell(v, was=None):
    if v is None:
        return "<td>not run</td>"
    mark = "p" if v["ok"] else "f"
    moved = ""
    if was is not None and was["ok"] != v["ok"]:
        moved = " ▲" if v["ok"] else " ▼"
    return f'<td><span class="{mark}">{"PASS" if v["ok"] else "FAIL"}{moved}</span><br><small>{html.escape(v["text"])}</small></td>'


def chart(title, runs, col, ylabel, mark, words):
    lines = []
    for label, rs in runs:
        pts, starts = series(rs, col)
        if pts:
            lines.append((label, pts, starts))
    out = [f"<h3>{html.escape(title)}</h3>"]
    for level, text in zip(("Glance", "Read", "Study"), words):
        out.append(f'<p class="lvl">{level}</p><p>{text}</p>')
    out.append(svg(lines, ylabel, mark))
    return "".join(out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()

    rows, verdicts = [], []
    for name in BOXERS:
        shipped = exam(f"{EXAMS}/b41/{name}.json", name)
        run, e = best(name)
        if e is None:
            continue
        p, q = passed(e), passed(shipped)
        better = p > q
        verdicts.append((name, run, p, q, better))
        rows.append(
            f"<tr><td><b>{name.title()}</b><br><code>{run}</code><br>"
            f'<span class="{"p" if better else "f" if p < q else ""}">{p}/7</span> ({q}/7)</td>'
            + "".join(cell(e["lines"].get(k), shipped["lines"].get(k) if shipped else None) for k in LINES)
            + "</tr>"
        )

    kept = [v for v in verdicts if v[4]]
    one_line = (
        f"{len(kept)} of {len(verdicts)} boxers pass more exam lines than their shipped brains: "
        + ", ".join(f"<b>{n.title()}</b> {p}/7 v {q}/7 (<code>{r}</code>)" for n, r, p, q, _ in kept)
        + ". The rest keep their shipped brains. None is in the game yet: promotion needs the editor "
        "(PromoteBoxing, then MjParityTests and MjGateTests)."
    )

    charts = [
        chart(
            "Falling over",
            [
                ("Matt", ["n41_matt", "n41b_matt"]),
                ("Sokol", ["n41_sokol"]),
                ("Kim", ["n41_kim", "n41b_kim"]),
                ("Grandma", ["n41_grandma", "n41b_grandma"]),
                ("Trump", ["n41_trump"]),
            ],
            "fall_rate",
            "share of practice rounds ending on the floor",
            None,
            (
                "Lower is better. Matt's, Sokol's and Grandma's drop early and stay down; Kim's and Trump's barely move.",
                "Each line is one boxer practising against the other seven. It shows how many practice rounds end with "
                "him or her on the floor. Matt, Sokol and Kim all passed the exam's footing line after this; Grandma "
                "went from 7.8 falls a minute to 1.5; Trump got worse.",
                "fall_rate in the gauntlet env (any fall, punched or not, so above the exam's footing count), "
                "smoothed over 15 iterations; dashed verticals are a new run continuing the last (round 2). The exam "
                "counts unforced falls a minute in C MuJoCo against each opponent; Trump's 1.33 in both tries, "
                "against 0.33 shipped, points at this recipe and his 109 kg body.",
            ),
        ),
        chart(
            "Punches that land",
            [
                ("Matt", ["n41_matt", "n41b_matt"]),
                ("Sokol", ["n41_sokol"]),
                ("Nick", ["n41_nick"]),
                ("Zombie", ["n41_zombie"]),
                ("Grandpa", ["n41_grandpa", "n41b_grandpa"]),
            ],
            "hits_per_s",
            "punches landed a second",
            None,
            (
                "Higher is better. Nick lands the most by far; Grandpa almost none.",
                "How many punches land each second in practice. Nick started highest and still rose, from about 1.0 to 1.4 "
                "a second; Zombie and Sokol held where they started (about 0.4 and 0.5). Matt about doubled, 0.12 to "
                "0.27 over his two rounds. Grandpa barely punches at all, even when hitting was rewarded more "
                "in his second round.",
                "hits_per_s over all opponents. Round 2 for Grandpa ran with hit_w 2.0 (1.5) and a fresh critic and "
                "did not move it; his style (pace_s 0.8, hand_l 1.4) trains a slow jabber, so the exam's 3.0 m/s "
                "attack mark may be the wrong mark for him.",
            ),
        ),
        chart(
            "Staying up after getting up",
            [
                ("Matt", ["n41_matt", "n41b_matt"]),
                ("Grandpa", ["n41_grandpa"]),
                ("Nick", ["n41_nick"]),
                ("Grandma", ["n41_grandma", "n41b_grandma"]),
            ],
            "carry_on",
            "share still up 3 s after the hand-over",
            0.9,
            (
                "Higher is better. The red dashes are where the exam wants it.",
                "After a boxer is knocked down, a separate brain gets it up; then the fighting brain takes over and "
                "has to keep it standing. This is how often it still stands three seconds later, in practice. Matt "
                "and Grandpa now pass this in the exam; Nick got worse at it.",
                "carry_on: share of hand-over-bank starts still up at recover_s = 3 s (handover_share 0.5, "
                "recover_w 1.0). Training draws harder hand-over states than the exam's real knockdowns, so the "
                "two do not match one to one (Nick: about 0.9 here, 18/30 in the exam).",
            ),
        ),
    ]

    page = f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Nine hours on the 4.1.0 match brains, 2026-12-03</title>
<style>
  :root {{ --bg:#fff; --fg:#1b1b1b; --muted:#666; --line:#ddd; --pass:#1a7f37; --fail:#b42318; --card:#f6f6f4; }}
  @media (prefers-color-scheme: dark) {{ :root {{ --bg:#161616; --fg:#eaeaea; --muted:#9a9a9a; --line:#333; --pass:#4ac26b; --fail:#ff7b72; --card:#1f1f1f; }} }}
  body {{ background:var(--bg); color:var(--fg); font:15px/1.5 system-ui, sans-serif; margin:0; padding:24px 16px; }}
  main {{ max-width:1100px; margin:0 auto; }}
  h1 {{ font-size:1.5em; margin:0 0 4px; }} h2 {{ font-size:1.15em; margin:32px 0 8px; }} h3 {{ font-size:1.02em; margin:24px 0 4px; }}
  .sub {{ color:var(--muted); margin:0 0 24px; }}
  table {{ border-collapse:collapse; width:100%; font-size:13px; }}
  th, td {{ border-bottom:1px solid var(--line); padding:6px 8px; text-align:left; vertical-align:top; }}
  small {{ color:var(--muted); }}
  .wrap {{ overflow-x:auto; }}
  .p {{ color:var(--pass); font-weight:600; }} .f {{ color:var(--fail); font-weight:600; }}
  .card {{ background:var(--card); border-radius:8px; padding:12px 16px; margin:12px 0; }}
  svg {{ background:#fff; border-radius:6px; }}
  .lvl {{ color:var(--muted); font-size:13px; text-transform:uppercase; letter-spacing:.04em; margin:12px 0 2px; }}
</style>
</head>
<body><main>
<h1>Nine hours on the 4.1.0 match brains</h1>
<p class="sub">2026-12-02 21:50 to 2026-12-03 06:50 · {sum(len(v) for v in RUNS.values())} runs, the eight-boxer roster ·
RTX 5070 Ti Laptop, 3072 rings · exams in C MuJoCo against the seven others (<code>tools/exam_v2.py</code>)</p>

<div class="card"><b>In one line:</b> {one_line}</div>

<h2>Each boxer's best run tonight against its shipped brain</h2>
<div class="wrap"><table>
<tr><th>Boxer</th>{"".join(f"<th>{k}</th>" for k in LINES)}</tr>
{"".join(rows)}
</table></div>
<p class="sub">Shipped in brackets (the 4.1.0 baseline exams, which also had Timmy and Soldat as opponents: compare
per opponent in <code>Training/logs/exams</code>). ▲ newly passing, ▼ newly failing.</p>

<h2>What went wrong in the night</h2>
<ul>
<li><code>n41b_matt</code> stopped itself at iteration 159: its critic diverged (value loss 64,013 against 544). Every
round-2 run after it got a fresh critic with the value Huber, none diverged again, and <code>n41c_matt</code> ran round 2
again. The save at 150 was still Matt's best so far.</li>
<li>Trump: two tries (round 1, then from shipped with the fall penalty at 20) both fall 1.33 times a minute against
0.33 shipped. Not a reward weight: look at his falls in the viewer first.</li>
<li>The MuJoCo viewer: two NVIDIA driver faults early on; later closes were clean. A keeper reopens it on the run
training (<code>Training/logs/viewer_keeper_1202.py</code>).</li>
</ul>

<h2>Charts</h2>
{"".join(charts)}

<h2>Next</h2>
<ul>
<li>Open the editor, promote the candidates above, run MjParityTests and MjGateTests.</li>
<li>Kim and Nick are trades (Kim's round 1: footing for punch; Nick: punch for staying up): the owner's call. Kim's round 2 gave the footing back and punched less again: not a candidate.</li>
<li>Trump's footing and Grandpa's punching need a different lesson, not more of this recipe.</li>
</ul>
<p class="sub">Run by run: <code>docs/rl_optimization_log.md</code>, 2026-12-02 section. Queue:
<code>Training/logs/make_queue_1202.py</code>. Report: <code>Training/tools/report_1202.py</code>.</p>
</main></body>
</html>
"""
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    with open(a.out, "w", encoding="utf-8") as f:
        f.write(page)
    print(a.out)
    for n, r, p, q, b in verdicts:
        print(f"{n:8s} {r:14s} {p}/7 v {q}/7 {'better' if b else ''}")


if __name__ == "__main__":
    main()
