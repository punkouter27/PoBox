"""The states a boxer's match policy leaves its body in mid-fight, for its footwork policy to practise taking over from.

    python tools/make_fight_bank.py --name kim
    -> logs/fight_kim.npz          (envs/footwork.py handover, train_box.py --stage footwork --handover)

Why (2026-12-16). Over a count the boxer left standing walks to a neutral corner on its footwork policy (MjBrain
ToNeutralCorner), handed the body in the middle of an exchange: knees bent, guard up, moving. The footwork policy had
only ever begun an episode at the keyframe's stance, joints within 0.06 rad of it, and in the game it sank and fell
within a second and a half in two trials of two (Tests/RingRulesTests). So it is trained on the real thing: a share
of its episodes begin in a state from this file, as the match policy learnt to take over from the get-up policy
(tools/make_handover_bank.py, the same format).

Each state is the boxer's body at a random moment of a bout between the shipped match policies (the game's own brains,
Assets/_Project/RL_Models/NAME/match.onnx, unless --match), on its feet, in plain C MuJoCo on the pair's model with the
real ropes: joint angles and speeds, pelvis height, the pelvis's tilt with its heading taken out, and its velocities in
its own heading. Pure RL: the states are the boxers' own, from their own policies; nothing is recorded from people.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "tools"))
import exam as E  # noqa: E402
import exam_v2 as E2  # noqa: E402
from make_handover_bank import quat_mul  # noqa: E402
from onnx_to_pt import convert  # noqa: E402

RL_MODELS = os.path.join(HERE, "..", "Assets", "_Project", "RL_Models")


def brain(name: str, path: str, work: str) -> str:
    """A .pt for the boxer's match policy: the given one, or the game's shipped match.onnx converted."""
    path = path or os.path.join(RL_MODELS, name.capitalize(), "match.onnx")
    if path.endswith(".onnx"):
        out = os.path.join(work, f"match_{name}.pt")
        convert(path, out, 0.3, 1e9)
        return out
    return path


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", required=True, help="the boxer whose states are kept")
    ap.add_argument("--opp", default="", help="the other boxer (default matt, rachel for matt)")
    ap.add_argument("--models", default="models/v3")
    ap.add_argument("--match", default="", help="the boxer's match policy (.pt or .onnx); default the shipped one")
    ap.add_argument("--opp-match", default="", help="the other's; default the shipped one")
    ap.add_argument("--n", type=int, default=1500)
    ap.add_argument("--every", type=float, default=0.4, help="seconds between kept states")
    ap.add_argument("--seed", type=int, default=3)
    ap.add_argument("--out", default="")
    args = ap.parse_args()
    opp = args.opp or ("rachel" if args.name == "matt" else "matt")
    E.MODELS = args.models if os.path.isabs(args.models) else os.path.join(HERE, args.models)
    stem, x, y = E.pair_model(args.name, opp)
    if not stem:
        raise SystemExit(f"no model for {args.name} and {opp} in {E.MODELS}")
    k = 0 if x == args.name else 1
    ring = E.ExamRing(
        stem + "_spar.xml", json.load(open(stem + "_policy_config.json", encoding="utf-8")), seed=args.seed
    )
    rng = np.random.default_rng(args.seed)
    with tempfile.TemporaryDirectory() as work:
        mine = E2.load_policy(brain(args.name, args.match, work), ring.A)
        theirs = E2.load_policy(brain(opp, args.opp_match, work), ring.A)
    pols = [mine, theirs] if k == 0 else [theirs, mine]
    d, dt = ring.d, ring.dt
    rq, rv, jq, jv = ring.rq[k], ring.rv[k], ring.jq[k], ring.jv[k]
    keep = {key: [] for key in ("joint", "jvel", "z", "tilt", "lin", "ang")}
    falls, steps, got, low = 0, 0, 0, np.zeros(2)
    ring.at_marks()
    punches = E.Punches(ring)
    wait = rng.uniform(0.5, 1.5) * args.every + 1.0  # the first second is the walk from the marks, not the fight
    while got < args.n and steps < args.n * 400:
        ring.drive([E2.act(pols[j], ring.observe(j)) for j in range(2)])
        punches.step()
        steps += 1
        wait -= dt
        down = False
        for j in range(2):
            h, up = ring.posture(j)
            low[j] = low[j] + dt if (h < 0.6 or up < 0.4) else 0.0
            down |= low[j] > 0.4
        if down:
            falls += 1
            ring.at_marks()
            punches = E.Punches(ring)
            low[:] = 0.0
            wait = 1.0 + rng.uniform(0.0, args.every)
            continue
        h, up = ring.posture(k)
        if wait > 0.0 or h < 0.75 or up < 0.8 or not np.all(np.isfinite(d.qpos)):
            continue
        wait = rng.uniform(0.5, 1.5) * args.every
        quat = d.qpos[rq + 3 : rq + 7].copy()
        yaw = math.atan2(2 * (quat[0] * quat[3] + quat[1] * quat[2]), 1 - 2 * (quat[2] ** 2 + quat[3] ** 2))
        unyaw = np.array([math.cos(-yaw / 2), 0.0, 0.0, math.sin(-yaw / 2)])
        c, s = math.cos(yaw), math.sin(yaw)
        lin = d.qvel[rv : rv + 3]
        keep["joint"].append(d.qpos[jq].copy())
        keep["jvel"].append(d.qvel[jv].copy())
        keep["z"].append(np.float64(d.qpos[rq + 2]))
        keep["tilt"].append(quat_mul(unyaw, quat))
        keep["lin"].append(np.array([c * lin[0] + s * lin[1], -s * lin[0] + c * lin[1], lin[2]]))
        keep["ang"].append(d.qvel[rv + 3 : rv + 6].copy())
        got += 1
    bank = {key: np.stack(v).astype(np.float32) for key, v in keep.items()}
    out = args.out or os.path.join(HERE, "logs", f"fight_{args.name}.npz")
    stand = float(ring.stand[k])
    np.savez(out, **bank, default=np.asarray(ring.default[k], np.float32), stand=np.float32(stand))
    err = np.abs(bank["joint"] - ring.default[k]).mean(-1)
    print(
        f"{args.name}: {len(bank['z'])} fight states from {steps * dt:.0f} s of boxing {opp} ({falls} falls) -> "
        f"{os.path.relpath(out, HERE)}; off the stance by {err.mean():.2f} rad a joint (worst {err.max():.2f}), "
        f"pelvis at {bank['z'].mean() / stand:.0%} of standing height, moving "
        f"{np.linalg.norm(bank['lin'][:, :2], axis=-1).mean():.2f} m/s"
    )


if __name__ == "__main__":
    main()
