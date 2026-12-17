"""How a boxer's match policy uses the ring: its distance to the other over a bout, and how much of it is a blitz.

    python tools/style_trace.py --json logs/style.json                    (all eight, the game's brains)
    python tools/style_trace.py --only alan --match alan=checkpoints/alan_match/latest_alan.pt --json logs/style_alan.json

Why (2026-12-17). The owner asked for Alan to box unlike the other seven: "stays away for a couple seconds and then
runs in with a burst of punching until tired, then stays away again, and repeats". The trainer's blitz_share
(envs/boxing.py) is the share of time his own reserve rule says "blitz", a reward switch, not what he does. This counts
what he does, the same way for everyone, against the same opponent (Matt; Rachel for Matt), in plain C MuJoCo on the
pair's model with the real ropes where it has been exported, on the game's own brains (RL_Models/NAME/match.onnx)
unless --match names another:

    distance      pelvis to pelvis, every control step (a trace every 0.1 s is kept for the report's chart)
    in range      the share of the time within 1.0 m
    blitz share   the share of the time in a flurry: 3 or more punches thrown in the last 1.5 s (the game's count)
    entries/min   runs in: from outside 1.6 m to inside 1.0 m
    first blitz   when the first flurry starts, in seconds from the bell

A fall puts both back on their marks, as tools/make_fight_bank.py does. Nothing is trained or recorded from people.
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import tempfile
from collections import deque

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "tools"))
import exam as E  # noqa: E402
import exam_v2 as E2  # noqa: E402
from make_fight_bank import brain  # noqa: E402

IN_RANGE, OUTSIDE = 1.0, 1.6
FLURRY_N, FLURRY_S = 3, 1.5


def bout(name: str, opp: str, match: str, seconds: float, seed: int) -> dict:
    stem, x, y = E.pair_model(name, opp)
    if not stem:
        raise SystemExit(f"no model for {name} and {opp} in {E.MODELS}")
    k = 0 if x == name else 1
    xml = stem + ("_ring.xml" if os.path.exists(stem + "_ring.xml") else "_spar.xml")
    ring = E.ExamRing(xml, json.load(open(stem + "_policy_config.json", encoding="utf-8")), seed=seed)
    with tempfile.TemporaryDirectory() as work:
        mine = E2.load_policy(brain(name, match, work), ring.A)
        theirs = E2.load_policy(brain(opp, "", work), ring.A)
    pols = [mine, theirs] if k == 0 else [theirs, mine]
    for i, p in enumerate(pols):
        if getattr(p, "obs_state", False):  # a policy trained with obs_state reads its reserve and the dazes
            p.state = lambda i=i: ring.state(i)
    d, dt = ring.d, ring.dt
    rq = [ring.rq[0], ring.rq[1]]
    ring.at_marks()
    punches = E.Punches(ring)
    low = np.zeros(2)
    throws: deque = deque()
    t, falls, thrown, entries = 0.0, 0, 0, 0
    flurry_t, inrange_t, dist_sum, n = 0.0, 0.0, 0.0, 0
    outside, first, every = True, None, max(1, round(0.1 / dt))
    trace, flurry_trace = [], []
    step = 0
    while t < seconds:
        ring.drive([E2.act(pols[j], ring.observe(j)) for j in range(2)])
        punches.step()
        t += dt
        step += 1
        down = False
        for j in range(2):
            h, up = ring.posture(j)
            low[j] = low[j] + dt if (h < 0.6 or up < 0.4) else 0.0
            down |= low[j] > 0.4
        if down or not np.all(np.isfinite(d.qpos)):
            falls += 1
            ring.at_marks()
            punches = E.Punches(ring)
            low[:] = 0.0
            throws.clear()
            outside = True
            continue
        for _ in range(punches.thrown_now[k]):
            throws.append(t)
        thrown += punches.thrown_now[k]
        while throws and throws[0] < t - FLURRY_S:
            throws.popleft()
        flurry = len(throws) >= FLURRY_N
        if flurry and first is None:
            first = t
        gap = float(np.linalg.norm(d.qpos[rq[0] : rq[0] + 2] - d.qpos[rq[1] : rq[1] + 2]))
        dist_sum += gap
        n += 1
        flurry_t += dt * flurry
        inrange_t += dt * (gap < IN_RANGE)
        if outside and gap < IN_RANGE:
            entries += 1
            outside = False
        elif gap > OUTSIDE:
            outside = True
        if step % every == 0:
            trace.append(round(gap, 3))
            flurry_trace.append(int(flurry))
    return dict(
        opponent=opp,
        brain=match or f"RL_Models/{name.capitalize()}/match.onnx",
        seconds=round(t, 1),
        mean_distance=round(dist_sum / max(1, n), 3),
        in_range=round(inrange_t / t, 3),
        blitz_share=round(flurry_t / t, 3),
        entries_per_min=round(entries / (t / 60.0), 2),
        thrown_per_min=round(thrown / (t / 60.0), 1),
        falls=falls,
        first_blitz_s=None if first is None else round(first, 2),
        trace_dt=round(every * dt, 3),
        distance=trace,
        flurry=flurry_trace,
    )


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--models", default="models/v3")
    ap.add_argument("--only", nargs="*", default=list(E2.NAMES))
    ap.add_argument("--match", nargs="*", default=[], help="NAME=path for a brain other than the game's")
    ap.add_argument("--seconds", type=float, default=180.0, help="time boxed, falls and resets included")
    ap.add_argument("--seed", type=int, default=5)
    ap.add_argument("--json", default="")
    args = ap.parse_args()
    E.MODELS = args.models if os.path.isabs(args.models) else os.path.join(HERE, args.models)
    other = dict(m.split("=", 1) for m in args.match)
    out = {}
    for name in args.only:
        opp = "rachel" if name == "matt" else "matt"
        r = bout(name, opp, other.get(name, ""), args.seconds, args.seed)
        out[name] = r
        print(
            f"{name:8} vs {opp:7} distance {r['mean_distance']:.2f} m, in range {r['in_range']:.0%}, "
            f"blitz {r['blitz_share']:.0%}, {r['entries_per_min']:.1f} runs in/min, {r['thrown_per_min']:.0f} thrown/min, "
            f"{r['falls']} falls, first blitz {r['first_blitz_s']} s",
            flush=True,
        )
    if args.json:
        with open(args.json, "w", encoding="utf-8") as f:
            json.dump(out, f)


if __name__ == "__main__":
    main()
