"""Build the generic human-player humanoid ('bob') from Assets/Art/Exports/GLB/SK_Bob.glb.

    uv run --no-sync python Training/tools/build_player.py

Writes:
    Training/rigs/player/bob.json
    Training/models/player/bob_solo.xml          (with 8 cubes for balance/disturbance/Testbed)
    Training/models/player/bob_bag.xml           (hanging heavy bag + 8 cubes for punch/move training)
    Training/models/player/bob_spar.xml          (two copies in ring + 8 cubes for sparring/getup)
    Training/models/player/bob_policy_config.json
    Training/models/player/bob_fingerprint.json
    Training/models/player/bob_reference_hold.json

Uses PoBox's v3 body standard (human_force, per_joint_action, de Leva male segment masses,
60 fwd / 30 back trunk bend, standing loaded PD damping, speed limit + fatigue ceiling,
95% head half-width sphere, verified self-collision free across T-pose, guard, walk, and punches).
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))  # Training/
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "tools"))

import glb_to_rig  # noqa: E402
import rig_to_mjcf  # noqa: E402
from build_v3 import DE_LEVA, HEAD_FILL, TRUNK_RANGE, save, with_rules  # noqa: E402
from check_self_collision import check  # noqa: E402
from export_fingerprint import fingerprint  # noqa: E402

PLAYER_GLB = os.path.join(REPO, "Assets", "_Project", "Environments", "Models", "SK_Bob.glb")
RULES_FROM = "matt"
REFERENCE_HEIGHT = 1.81


def mass_frac() -> dict:
    t = DE_LEVA["M"]
    whole = (
        t["pelvis"]
        + t["torso"]
        + t["head"]
        + 2 * sum(t[k] for k in ("upper_arm", "forearm", "hand", "thigh", "shin", "foot"))
    )
    return {k: round(v / whole, 5) for k, v in t.items()}


def build_player(
    name: str = "bob",
    glb_path: str = PLAYER_GLB,
    height_m: float = 1.80,
    mass_kg: float = 78.0,
    cubes: int = 8,
    rigs_dir: str = os.path.join(HERE, "rigs", "player"),
    models_dir: str = os.path.join(HERE, "models", "player"),
) -> tuple:
    os.makedirs(rigs_dir, exist_ok=True)
    os.makedirs(models_dir, exist_ok=True)

    rules_path = os.path.join(HERE, "models", "v3", f"{RULES_FROM}_policy_config.json")
    rules = json.load(open(rules_path, encoding="utf-8"))

    rig_path = os.path.join(rigs_dir, f"{name}.json")
    rig = glb_to_rig.rig_from_glb(
        os.path.abspath(glb_path),
        mass=mass_kg,
        height=height_m,
        plot="",
        name_map=glb_to_rig.load_name_map("mixamo"),
    )
    rig["source"] = os.path.relpath(os.path.abspath(glb_path), REPO).replace("\\", "/")
    rig["display"] = name.upper()
    rig["persona"] = "human-player"
    rig["says"] = "generic athletic humanoid controlled by the human player on command"
    rig["strength"] = round((rig["height_m"] / REFERENCE_HEIGHT) ** 2, 3)
    rig["speed"] = 1.0
    rig["human_force"] = True
    rig["per_joint_action"] = True
    rig["ranges_deg"] = TRUNK_RANGE
    rig["segment_mass_frac"] = mass_frac()
    rig["radii"]["head"] = round(HEAD_FILL * min(float(rig["radii"].get("head", 0.088)), 0.090), 4)
    rig.pop("joint_kv", None)
    rig.setdefault("notes", []).append(
        f"v3 player body (tools/build_player.py): {height_m:.2f} m, {mass_kg:.1f} kg, human force each way, "
        f"per-joint action scale, head {rig['radii']['head']:.3f} m, de Leva segment masses, trunk 60 fwd / 30 back"
    )

    # First pass: slim trunk if any self-contact exists in T-pose / guard / walk / punch
    for attempt in range(10):
        save(rig_path, rig)
        z, cfg = rig_to_mjcf.build_one(rig, rig_path, name, models_dir, cubes)
        cfg = with_rules(cfg, rules)
        cfg["obs_state"] = True
        cfg["player_commands"] = 5
        save(os.path.join(models_dir, f"{name}_policy_config.json"), cfg)
        if check(name, models_dir) == 0:
            break
        for part in ("torso", "pelvis"):
            rig["radii"][part] = round(rig["radii"][part] * 0.94, 4)
        rig.setdefault("notes", []).append(
            f"trunk slimmed to torso {rig['radii']['torso']:.3f}, pelvis {rig['radii']['pelvis']:.3f}"
        )
        print(f"  {name}: slimming trunk and rebuilding (try {attempt + 2})", flush=True)
    else:
        raise SystemExit(f"{name}: self-collision still present after 10 slimming attempts")

    # Loaded PD sweep for standing damping ratio zeta = 0.85
    os.makedirs(os.path.join(HERE, "logs"), exist_ok=True)
    subprocess.run(
        [
            sys.executable,
            os.path.join(HERE, "tools", "pd_sweep.py"),
            "--name",
            name,
            "--loaded",
            "--models",
            os.path.relpath(models_dir, HERE),
            "--rig",
            rig_path,
            "--write",
            os.path.join("logs", f"pd_player_{name}.json"),
        ],
        cwd=HERE,
        check=True,
        stdout=subprocess.DEVNULL,
    )

    # Rebuild with fitted joint_kv and re-verify self-collision
    rig = json.load(open(rig_path, encoding="utf-8"))
    z, cfg = rig_to_mjcf.build_one(rig, rig_path, name, models_dir, cubes)
    cfg = with_rules(cfg, rules)
    cfg["obs_state"] = True
    cfg["player_commands"] = 5
    save(os.path.join(models_dir, f"{name}_policy_config.json"), cfg)
    if check(name, models_dir) != 0:
        raise SystemExit(f"{name}: self-collision check failed after PD sweep")

    # Export physics fingerprint for Unity parity checks
    solo_xml = os.path.join(models_dir, f"{name}_solo.xml")
    fp = fingerprint(solo_xml)
    save(os.path.join(models_dir, f"{name}_fingerprint.json"), fp)

    # Record C MuJoCo hold reference (zero action) for Unity parity checks
    ref_out = os.path.join(models_dir, f"{name}_reference_hold.json")
    subprocess.run(
        [
            sys.executable,
            os.path.join(HERE, "tools", "footwork_c.py"),
            "--name",
            name,
            "--models",
            os.path.relpath(models_dir, HERE),
            "--reference",
            os.path.relpath(ref_out, HERE),
            "--seconds",
            "2.0",
        ],
        cwd=HERE,
        check=True,
    )

    # Build Stage 2 sparring pairs against representative v3 AI boxers (for Stage 2 sparring & getup)
    v3_rigs = os.path.join(HERE, "rigs", "v3")
    v3_models = os.path.join(HERE, "models", "v3")
    for opp in ("matt", "nick", "sokol"):
        opp_rig_path = os.path.join(v3_rigs, f"{opp}.json")
        opp_cfg_path = os.path.join(v3_models, f"{opp}_policy_config.json")
        if os.path.exists(opp_rig_path) and os.path.exists(opp_cfg_path):
            opp_rig = json.load(open(opp_rig_path, encoding="utf-8"))
            opp_cfg = json.load(open(opp_cfg_path, encoding="utf-8"))
            rig_to_mjcf.build_versus(
                rig, name, z, cfg, opp_rig, opp, float(opp_cfg["stand_height"]), opp_cfg, models_dir, cubes
            )

    print(
        f"\nBUILT player '{name}': height {rig['height_m']:.3f} m, mass {cfg['total_mass_kg']:.1f} kg, "
        f"pelvis {z:.3f} m, strength {rig['strength']:.3f}, radii {rig['radii']}"
    )
    return rig, z, cfg


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", default="bob")
    ap.add_argument("--glb", default=PLAYER_GLB)
    ap.add_argument("--height", type=float, default=1.80)
    ap.add_argument("--mass", type=float, default=78.0)
    ap.add_argument("--cubes", type=int, default=8)
    args = ap.parse_args()
    build_player(name=args.name, glb_path=args.glb, height_m=args.height, mass_kg=args.mass, cubes=args.cubes)


if __name__ == "__main__":
    main()
