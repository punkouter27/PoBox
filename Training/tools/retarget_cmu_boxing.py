"""Fetch and retarget real human optical motion-capture boxing clips from CMU Mocap onto PoBox's 21 joints.

    uv run --no-sync python Training/tools/retarget_cmu_boxing.py

Produces `Training/clips/cmu_boxing.npz` in PoBox's AMP clip format (`--amp --amp-clips clips/cmu_boxing.npz`),
keeping runtime 100% pure RL (no canned animations ever played back — the clips train an AMP style discriminator
during Python PPO training only). Also prints a joint-by-joint comparison of Bob's RL policy against the
retargeted real-boxer optical mocap data.
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import urllib.request

import mujoco
import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "tools"))

from retarget_clips import FPS, URL, check, place, retarget  # noqa: E402

CMU_BOXING_CLIPS = {
    "13_17": "real human boxing (CMU subject 13 trial 17)",
    "13_18": "real human boxing (CMU subject 13 trial 18)",
    "14_01": "real human boxing — jabs & crosses (CMU subject 14 trial 01)",
    "14_02": "real human boxing (CMU subject 14 trial 02)",
    "14_03": "real human boxing (CMU subject 14 trial 03)",
    "15_13": "real human boxing (CMU subject 15 trial 13)",
}


def build_cmu_boxing_npz(
    models_dir: str | None = None,
    body: str = "bob",
    out_path: str | None = None,
) -> tuple[str, dict[str, np.ndarray], list[str]]:
    models_dir = models_dir or os.path.join(HERE, "models", "player")
    out_path = out_path or os.path.join(HERE, "clips", "cmu_boxing.npz")
    cfg = json.load(open(os.path.join(models_dir, f"{body}_policy_config.json"), encoding="utf-8"))
    order, lower, upper = cfg["joint_order"], np.array(cfg["lower"]), np.array(cfg["upper"])
    m = mujoco.MjModel.from_xml_path(os.path.join(models_dir, f"{body}_solo.xml"))

    cache = os.path.join(HERE, "clips", "cmu")
    os.makedirs(cache, exist_ok=True)

    out: dict[str, np.ndarray] = {}
    descs: dict[str, str] = {}
    archetypes: dict[str, str] = {}
    print(f"{'clip':6s} {'s':>5s} {'clipped':>8s}   deg off: thigh  shin  upper_arm   description")
    for name, what in CMU_BOXING_CLIPS.items():
        path = os.path.join(cache, name + ".bvh")
        if not os.path.exists(path):
            url = URL.format(subject=int(name.split("_")[0]), name=name)
            try:
                urllib.request.urlretrieve(url, path)
            except Exception as exc:
                print(f"  SKIP {name}: download failed ({exc})")
                continue
        clip, dirs, clipped = retarget(path, order, lower, upper)
        qpos = place(m, clip, order)
        e = check(m, qpos, dirs, order)
        em = {part: 0.5 * (e[part + "_l"] + e[part + "_r"]) for part in ("thigh", "shin", "upper_arm")}
        ok = em["thigh"] < 3.0 and em["upper_arm"] < 3.0 and em["shin"] < 10.0
        tag = "KEEP" if ok else "DROP (>3 deg)"
        print(
            f"{name:6s} {len(clip) / FPS:5.1f} {clipped:8.1%}   "
            f"{em['thigh']:14.1f} {em['shin']:5.1f} {em['upper_arm']:10.1f}   [{tag}] {what}"
        )
        if not ok:
            continue
        out[name] = clip.astype(np.float32)
        descs[name] = what
        archetypes[name] = "outboxer"

    if not out:
        raise RuntimeError("No CMU boxing BVH clips could be fetched/retargeted.")

    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    np.savez_compressed(
        out_path,
        joint_order=np.array(order),
        fps=FPS,
        descriptions=json.dumps(descs),
        archetypes=json.dumps(archetypes),
        ground="feet",
        **out,
    )
    total_s = sum(len(c) for c in out.values()) / FPS
    print(
        f"\nWrote {out_path}: {len(out)} real CMU boxing clips, {total_s:.1f} s ({os.path.getsize(out_path) / 1e3:.1f} KB)"
    )
    return out_path, out, order


def compare_bob_to_mocap(clips: dict[str, np.ndarray], order: list[str], policy_pt: str) -> None:
    if not os.path.exists(policy_pt):
        print(f"Skipping Bob comparison: {policy_pt} not found")
        return
    from player_c import PlayerWorld, load_policy

    all_ref = np.concatenate([c[:, 7:] for c in clips.values()], axis=0)
    ref_deg = np.rad2deg(all_ref)

    cfg = json.load(open(os.path.join(HERE, "models", "player", "bob_policy_config.json"), encoding="utf-8"))
    cfg["action_filter"] = 0.35
    w = PlayerWorld(os.path.join(HERE, "models", "player", "bob_bag.xml"), cfg, seed=7)
    fn = load_policy(policy_pt)

    def rollout(cmd, steps=60, start=20):
        obs = w.reset()
        qs = []
        for s in range(steps):
            out = w.step(fn(obs), cmd if s >= start else [0, 0, 0, 0, 0])
            obs = out["obs"]
            if s >= start:
                qs.append(np.rad2deg(w.d.qpos[w.jq].copy()))
        return np.array(qs)

    bob_idle = rollout([0, 0, 0, 0, 0], 100, 40)
    bob_jab = rollout([0, 0, 1, 0, 0], 60, 20)
    bob_cross = rollout([0, 0, 0, 1, 0], 60, 20)

    print(
        f"\n=== Real CMU Human Boxing Mocap (5th..95th pct) vs Bob RL ({os.path.basename(os.path.dirname(policy_pt))}) ==="
    )
    print(f"{'Joint':14s} | {'CMU Real p5..p95':18s} | {'Bob idle':8s} | {'Bob jab':16s} | {'Bob cross':16s}")
    print("-" * 86)
    for jn in (
        "abdomen_z",
        "abdomen_y",
        "abdomen_x",
        "shoulder_x_l",
        "shoulder_z_l",
        "elbow_l",
        "shoulder_x_r",
        "shoulder_z_r",
        "elbow_r",
        "knee_l",
        "knee_r",
    ):
        i = order.index(jn)
        p5, p95 = np.percentile(ref_deg[:, i], [5, 95])
        print(
            f"{jn:14s} | {p5:7.1f}..{p95:7.1f}  | "
            f"{bob_idle[:, i].mean():7.1f}  | "
            f"{bob_jab[:, i].min():6.1f}..{bob_jab[:, i].max():6.1f}  | "
            f"{bob_cross[:, i].min():6.1f}..{bob_cross[:, i].max():6.1f}"
        )


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--policy", default=os.path.join(HERE, "checkpoints", "bob_9h_b_mirror_spar", "latest.pt"))
    args = ap.parse_args()
    _, clips, order = build_cmu_boxing_npz()
    compare_bob_to_mocap(clips, order, args.policy)


if __name__ == "__main__":
    main()
