"""The boxing exam (R3 to R7 in tasks.md) on the retrofit's bodies: tools/exam.py's rounds, punches, daze and
get-up test, unchanged, run on models/v3 (--models models/v2 for the v2 bodies) with the 103-input policies (the
match's 100 numbers and the command's 3, which a bout leaves at zero). The venv's MuJoCo is the game's:

    python tools/exam_v2.py                     every boxer with a match policy
    python tools/exam_v2.py --only matt zombie --json logs/exam_v2.json

Which policies: a boxer's match policy is the newest of checkpoints/m<round>_<name>/latest_<name>.pt (m1, m2, ...; or rc1, rc2, ...), then
checkpoints/wide/match_<name>.pt (the old one widened to 103, before any training on the new body); its get-up
policy the newest checkpoints/u1_*/latest_<name>.pt, then checkpoints/wide/getup_<name>.pt. --book FILE
({"matt": {"match": path, "getup": path}}) overrides either.
"""

from __future__ import annotations

import glob
import json
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(HERE, "tools"))
import exam as E  # noqa: E402
from ppo import PPO, PPOConfig, obs_dim_of  # noqa: E402

MODELS = os.path.join(HERE, "models", "v3")  # --models models/v2 for the v2 bodies
# Lil Matt was taken out of the game on 2026-10-03 (his models and checkpoints stay in Training/). Trump came back the same day on a new mesh.
NAMES = (
    "grandma",
    "grandpa",
    "kim",
    "matt",
    "nick",
    "maya",
    "rachel",
    "alan",
)  # Timmy, Soldat off the roster 2026-12-02; Rachel took Zombie's slot 2026-12-15, Alan Trump's 2026-12-16, Maya Sokol's 2026-12-23
OBS = 103


def load_policy(path: str, A: int) -> PPO:
    ppo = PPO(obs_dim_of(path), A, 1, "cpu", PPOConfig())
    extra = ppo.load(path)
    ppo.obs_state = bool((extra or {}).get("env", {}).get("obs_state", False))
    return ppo


_act = E.act


def act(ppo: PPO, obs: np.ndarray) -> np.ndarray:
    # The ring observes the match's 100 numbers; the command (vx, vy, wz) is zero in a bout.
    # A policy trained with obs_state reads its reserve, its daze and the opponent's there instead (exam.py sets ppo.state).
    # A Melee brain (106) reads the nearest downed body after them: zeros in a 1v1 ring, tools/melee_exam.py sets ppo.bodies.
    n = ppo.obs_rms.mean.shape[0]
    tail = ppo.state() if getattr(ppo, "state", None) else np.zeros(OBS - len(obs), obs.dtype)
    if n > OBS:
        tail = np.concatenate([tail, ppo.bodies() if getattr(ppo, "bodies", None) else np.zeros(n - OBS, obs.dtype)])
    return _act(ppo, np.concatenate([obs, tail]))


def policies() -> dict:
    ck = os.path.join(HERE, "checkpoints")
    book = {}
    override = {}
    if BOOK:
        with open(BOOK, "r", encoding="utf-8") as f:
            override = json.load(f)
    for n in NAMES:
        # A run that was tried and not kept has REJECTED.txt in its folder, as the game's importer expects.
        # rc<round>_<name>: the ringcraft rounds (train_gauntlet.py --rope-w/--cutoff-w), taken as match rounds.
        trained = [
            p
            for p in glob.glob(os.path.join(ck, f"m[0-9]_{n}", f"latest_{n}.pt"))
            + glob.glob(os.path.join(ck, f"rc[0-9]_{n}", f"latest_{n}.pt"))
            if not os.path.exists(os.path.join(os.path.dirname(p), "REJECTED.txt"))
        ]
        # Then the brain the game ships (tools/onnx_to_pt.py), then the old one widened.
        shipped = [
            p
            for p in (os.path.join(ck, "onnx", f"match_{n}.pt"), os.path.join(ck, "wide", f"match_{n}.pt"))
            if os.path.exists(p)
        ]
        match = max(trained, key=os.path.getmtime) if trained else (shipped[0] if shipped else "")
        ups = glob.glob(os.path.join(ck, "u1_*", f"latest_{n}.pt"))
        shipped = [
            p
            for p in (os.path.join(ck, "onnx", f"getup_{n}.pt"), os.path.join(ck, "wide", f"getup_{n}.pt"))
            if os.path.exists(p)
        ]
        getup = max(ups, key=os.path.getmtime) if ups else (shipped[0] if shipped else "")
        e = {}
        if match and os.path.exists(match):
            e["match"] = match
        if getup and os.path.exists(getup):
            e["getup"] = getup
        e.update(override.get(n, {}))
        if e:
            book[n] = e
    return book


pair_model = E.pair_model


BOOK = ""


def _resolve_footwork_policy(name: str, entry: dict) -> str:
    """Prefer explicit footwork policy, then shipped policy.onnx, then the boxer's match policy."""
    if entry.get("footwork") and os.path.exists(entry["footwork"]):
        return entry["footwork"]
    shipped = os.path.join(HERE, "..", "Assets", "_Project", "RL_Models", name.capitalize(), "policy.onnx")
    if os.path.exists(shipped):
        return shipped
    return entry.get("match", "")


def run_heldout_gate(
    subjects: list[str],
    book: dict,
    models_dir: str | None = None,
    straight_s: float = 8.0,
    strafe_s: float = 6.0,
    shove_s: float = 4.0,
) -> dict[str, dict]:
    """Run the RoboDocker-style held-out C MuJoCo gate for each examined boxer."""
    import heldout_exam

    mdir = models_dir or MODELS
    results: dict[str, dict] = {}
    for n in subjects:
        xml = os.path.join(mdir, f"{n}_solo.xml")
        cfg_path = os.path.join(mdir, f"{n}_policy_config.json")
        if not (os.path.exists(xml) and os.path.exists(cfg_path)):
            continue
        with open(cfg_path, encoding="utf-8") as fh:
            cfg = json.load(fh)
        pol = _resolve_footwork_policy(n, book.get(n, {}))
        rep = heldout_exam.run_heldout_exam(
            xml,
            cfg,
            policy_path=pol or None,
            straight_s=straight_s,
            strafe_s=strafe_s,
            shove_s=shove_s,
        )
        results[n] = rep
        print(heldout_exam.format_report(rep))
    return results


def merge_heldout_into_json(json_path: str, heldout: dict[str, dict]) -> None:
    """Fold held-out gate verdicts into exam_v2's JSON report so promotion checks see one combined pass flag."""
    if not json_path or not os.path.exists(json_path):
        return
    with open(json_path, encoding="utf-8") as fh:
        payload = json.load(fh)
    boxers = payload.get("boxers", {})
    for n, rep in heldout.items():
        if n in boxers:
            boxers[n]["heldout"] = rep
            boxers[n]["heldout_passed"] = bool(rep["passed"])
            boxers[n]["passed"] = bool(boxers[n].get("passed", False)) and bool(rep["passed"])
    payload["heldout_gate_passed"] = all(bool(r["passed"]) for r in heldout.values())
    with open(json_path, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=1)


def _pop_flag_value(argv: list[str], flag: str) -> str:
    if flag not in argv:
        return ""
    i = argv.index(flag)
    val = argv[i + 1] if i + 1 < len(argv) else ""
    del argv[i : i + 2]
    return val


def _peek_list(argv: list[str], flag: str) -> list[str]:
    if flag not in argv:
        return []
    out = []
    for tok in argv[argv.index(flag) + 1 :]:
        if tok.startswith("-"):
            break
        out.append(tok)
    return out


def _peek_value(argv: list[str], flag: str) -> str:
    if flag not in argv:
        return ""
    i = argv.index(flag)
    return argv[i + 1] if i + 1 < len(argv) else ""


if __name__ == "__main__":
    models_arg = _pop_flag_value(sys.argv, "--models")
    if models_arg:
        # models/v3 (or another folder of the same bodies' files): the pairs and configs are read from there.
        MODELS = models_arg if os.path.isabs(models_arg) else os.path.join(HERE, models_arg)
    book_arg = _pop_flag_value(sys.argv, "--book")
    if book_arg:
        # Kept before it leaves argv (exam.py's parser does not know it); policies() reads it later.
        BOOK = book_arg
    skip_heldout = "--skip-heldout" in sys.argv
    if skip_heldout:
        sys.argv.remove("--skip-heldout")

    only_subjects = _peek_list(sys.argv, "--only")
    json_out = _peek_value(sys.argv, "--json")

    # The old exam with the new bodies, configs and policies put in: its rounds and get-up test call these by name.
    E.HERE = HERE
    E.load_policy, E.act, E.policies, E.MODELS = load_policy, act, policies, MODELS
    E.VETERANS = NAMES  # every boxer on the new line is trained with a guard
    _join = os.path.join

    def join(*parts):
        # main() reads each boxer's config from HERE/models; on this line they are in MODELS (models/v3 or --models).
        if len(parts) == 3 and parts[0] == HERE and parts[1] == "models":
            return _join(MODELS, parts[2])
        return _join(*parts)

    E.os.path.join = join
    E.main()

    if not skip_heldout:
        book = policies()
        names = sorted(n for n in book if "match" in book[n])
        subjects = [n for n in names if not only_subjects or n in only_subjects]
        print("\n--- Held-out promotion gate (RoboDocker workloads) ---")
        heldout = run_heldout_gate(subjects, book, models_dir=MODELS)
        merge_heldout_into_json(json_out, heldout)
        n_ok = sum(1 for r in heldout.values() if r["passed"])
        print(f"[heldout_gate] {n_ok} of {len(heldout)} boxers passed held-out gate.")
        if heldout and n_ok < len(heldout):
            raise SystemExit(2)
