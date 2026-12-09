"""Build a multi-fighter solid-ring MuJoCo arena for Free-for-All crowd training (Phase F1).

    uv run --no-sync python Training/tools/build_crowd.py --fighters matt nick zombie sokol

Places K fighters (3 <= K <= 8) spaced evenly around the 6.1 m boxing ring ropes facing the center,
using `f0_`, `f1_`, ..., `f{K-1}_` prefixes matching `Training/tools/ffa_exam.py` and `Melee.unity`.
All bodies stay solid (bitmask 1) so fighters physically collide and crowd each other.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
import rig_to_mjcf as R  # noqa: E402


def build_crowd_arena(
    fighters_list: list[str],
    out_xml: str,
    models_dir: str | None = None,
    rigs_dir: str | None = None,
) -> tuple[str, str]:
    """Generate a K-fighter solid-ring XML and its companion *_policy_config.json."""
    if len(fighters_list) < 3 or len(fighters_list) > 8:
        raise ValueError(f"Crowd arena expects 3..8 fighters, got {len(fighters_list)}")
    models_dir = models_dir or os.path.join(HERE, "models", "v3")
    rigs_dir = rigs_dir or os.path.join(HERE, "rigs", "v3")

    fighters, cfgs, bodies, qkeys, prefixes = [], [], [], [], []
    r = R.RING_HALF - 0.5
    n = len(fighters_list)
    for idx, raw_name in enumerate(fighters_list):
        name = raw_name.strip().lower()
        cfg_path = os.path.join(models_dir, f"{name}_policy_config.json")
        rig_path = os.path.join(rigs_dir, f"{name}.json")
        with open(cfg_path, encoding="utf-8") as fh:
            cfg = json.load(fh)
        with open(rig_path, encoding="utf-8") as fh:
            rig = json.load(fh)
        prefix = f"f{idx}_"
        f = R.Fighter(rig, prefix, float(cfg.get("stance_lean_deg", 0.0)))
        ang = idx * 2.0 * math.pi / n
        c, s = math.cos(ang), math.sin(ang)
        m = max(abs(c), abs(s), 1e-6)
        x, y = (c / m) * r, (s / m) * r
        yaw = math.atan2(-y, -x)
        bodies.append(f.build((x, y), yaw))
        qkeys.append(R.key_for(f, x, y, yaw, float(cfg["stand_height"])))
        fighters.append(f)
        cfgs.append(cfg)
        prefixes.append(prefix)

    stem = os.path.splitext(os.path.basename(out_xml))[0]
    xml = R.assemble(stem, fighters, bodies, R.ring_xml(), " ".join(qkeys))

    os.makedirs(os.path.dirname(os.path.abspath(out_xml)), exist_ok=True)
    with open(out_xml, "w", encoding="utf-8") as fh:
        fh.write(xml)

    out_cfg = os.path.splitext(out_xml)[0] + "_policy_config.json"
    base = cfgs[0]
    crowd_cfg = {
        "name": stem,
        "names": [n.strip().lower() for n in fighters_list],
        "prefixes": prefixes,
        "fighters": cfgs,
        "joint_order": base["joint_order"],
        "physics_hz": base.get("physics_hz", 200),
        "control_decimation": base.get("control_decimation", 4),
        "action_scale": base.get("action_scale", 0.5),
        "action_clip": base.get("action_clip", 1.0),
        "ring_half": R.RING_HALF,
        "stand_height": base["stand_height"],
    }
    with open(out_cfg, "w", encoding="utf-8") as fh:
        json.dump(crowd_cfg, fh, indent=2)

    return out_xml, out_cfg


def main() -> None:
    ap = argparse.ArgumentParser(description="Build a K-fighter solid-ring crowd XML for Phase F1 training.")
    ap.add_argument("--fighters", nargs="+", default=["matt", "nick", "zombie", "sokol"])
    ap.add_argument("--models-dir", default=os.path.join(HERE, "models", "v3"))
    ap.add_argument("--rigs-dir", default=os.path.join(HERE, "rigs", "v3"))
    ap.add_argument("--out", default="")
    args = ap.parse_args()
    out = args.out or os.path.join(
        HERE, "models", "crowd", f"crowd_{len(args.fighters)}_{args.fighters[0].lower()}.xml"
    )
    xml_path, cfg_path = build_crowd_arena(args.fighters, out, args.models_dir, args.rigs_dir)
    print(f"Wrote {xml_path} and {cfg_path} ({len(args.fighters)} fighters: {', '.join(args.fighters)})")


if __name__ == "__main__":
    main()
