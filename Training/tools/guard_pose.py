"""The guard, from real boxers: the pose CMU's boxers hold between punches, for envs/boxing.py's --guard-pose-w.

    uv run --no-sync python tools/guard_pose.py            # reads clips/cmu_boxing.npz, writes clips/guard_pose.json

A clip row is 7 root numbers then the 21 shared joints (clip "joint_order"). A frame is "between punches" when both
arms are near their slowest (the slowest GUARD_SHARE of frames by arm joint speed) and both elbows are bent past
BENT rad: the guard, hands up, rather than an arm out or dropped. The median of those frames, per joint, is the
guard; its spread is written too, so a reward can use it as a tolerance. Only the arms and the trunk's lean are
kept: the legs belong to footwork.
"""

import argparse
import json

import numpy as np

GUARD_SHARE = 0.30
BENT = 1.0
KEEP = ["abdomen_y", "shoulder_x_l", "shoulder_z_l", "elbow_l", "shoulder_x_r", "shoulder_z_r", "elbow_r"]


def guard_pose(clips: str):
    z = np.load(clips, allow_pickle=True)
    order = [str(j) for j in z["joint_order"]]
    fps = float(z["fps"])
    meta = {"joint_order", "fps", "descriptions", "archetypes", "ground"}
    arms = [order.index(j) for j in KEEP[1:]]
    elbows = [order.index("elbow_l"), order.index("elbow_r")]
    picked, total = [], 0
    for name in z.files:
        if name in meta:
            continue
        q = z[name][:, 7:].astype(np.float64)
        total += len(q)
        speed = np.abs(np.gradient(q[:, arms], 1.0 / fps, axis=0)).sum(-1)
        still = speed <= np.quantile(speed, GUARD_SHARE)
        bent = (np.abs(q[:, elbows]) > BENT).all(-1)
        picked.append(q[still & bent])
    frames = np.concatenate(picked)
    keep = [order.index(j) for j in KEEP]
    pose = np.median(frames[:, keep], axis=0)
    spread = np.median(np.abs(frames[:, keep] - pose), axis=0) * 1.4826  # robust standard deviation
    return {
        "source": clips,
        "frames": int(len(frames)),
        "of_frames": int(total),
        "joints": KEEP,
        "pose": [round(float(v), 4) for v in pose],
        "spread": [round(float(v), 4) for v in spread],
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--clips", default="clips/cmu_boxing.npz")
    ap.add_argument("--out", default="clips/guard_pose.json")
    a = ap.parse_args()
    g = guard_pose(a.clips)
    json.dump(g, open(a.out, "w"), indent=1)
    print(f"{g['frames']} of {g['of_frames']} frames are the guard; written to {a.out}")
    for j, p, s in zip(g["joints"], g["pose"], g["spread"]):
        print(f"  {j:13s} {p:+.2f} rad  (spread {s:.2f})")


if __name__ == "__main__":
    main()
