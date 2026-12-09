"""Build a 108-input PlayerEnv warm-start checkpoint from a shipped 103-input footwork ONNX brain.

    uv run --no-sync python Training/tools/warm_player.py

Maps the donor footwork policy cleanly onto Bob's 108-float PlayerEnv layout:
  - slots [0..99]   -> [0..99]   base boxing/locomotion observations (exact copy)
  - slots [100..101] (vx, vy) -> [103..104] (move_fwd, move_lat) so Bob walks on command at iter 0
  - slots [100..102] (reserve/daze) and [105..107] (punch_l, punch_r, guard) -> zero weights, mean=0, var=1
  - critic weights are freshly initialized so PPO adapts immediately to PlayerEnv's reward scale.
"""

from __future__ import annotations

import argparse
import os
import sys

import onnx
import onnx.numpy_helper
import torch

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from ppo import ActorCritic  # noqa: E402

SRC_OBS = 103
DST_OBS = 108


def build_warm_start(
    src_onnx: str,
    dst_pt: str,
    std: float = 0.40,
    count: float = 1e6,
    mode: str = "footwork",
) -> None:
    w = {
        i.name: torch.from_numpy(onnx.numpy_helper.to_array(i).copy()).float()
        for i in onnx.load(src_onnx).graph.initializer
    }
    in_dim = int(w["actor.0.weight"].shape[1])
    act_dim = int(w["actor.6.weight"].shape[0])
    if in_dim != SRC_OBS:
        raise ValueError(f"Expected 103-input ONNX, got {in_dim}")
    if mode not in ("footwork", "match"):
        raise ValueError(f"Unknown mode {mode!r}; expected 'footwork' or 'match'")

    model = ActorCritic(DST_OBS, act_dim, init_std=std)
    sd = model.state_dict()

    # Copy actor layers; widen actor.0.weight from 103 -> 108:
    # - footwork mode: 0..99 -> 0..99 and 100..101 (vx, vy) -> 103..104 (move_fwd, move_lat)
    # - match mode: 0..102 -> 0..102 exact identity embedding (slots 103..107 zeroed for frozen AI opponent)
    for k in sd:
        if k.startswith("actor.") and k in w:
            if k == "actor.0.weight":
                new_w = torch.zeros_like(sd[k])
                if mode == "match":
                    new_w[:, :SRC_OBS] = w[k][:, :SRC_OBS]
                else:
                    new_w[:, :100] = w[k][:, :100]
                    new_w[:, 103:105] = w[k][:, 100:102]
                sd[k] = new_w
            else:
                sd[k] = w[k].clone()
    model.load_state_dict(sd)

    # Map observation normaliser mean & variance the exact same way
    src_mean = w["mean"]
    src_var = (w["std"] ** 2 - 1e-8).clamp(min=1e-6)
    mean = torch.zeros(DST_OBS)
    var = torch.ones(DST_OBS)
    if mode == "match":
        mean[:SRC_OBS] = src_mean[:SRC_OBS]
        var[:SRC_OBS] = src_var[:SRC_OBS]
    else:
        mean[:100] = src_mean[:100]
        var[:100] = src_var[:100]
        mean[103:105] = src_mean[100:102]
        var[103:105] = src_var[100:102]

    os.makedirs(os.path.dirname(os.path.abspath(dst_pt)), exist_ok=True)
    torch.save(
        {
            "model": model.state_dict(),
            "obs_rms": {"mean": mean, "var": var, "count": torch.tensor(float(count))},
            "opt": {},
            "extra": {
                "iter": 0,
                "from_onnx": os.path.relpath(os.path.abspath(src_onnx), REPO).replace("\\", "/"),
                "widened": f"{SRC_OBS}->{DST_OBS} (mode={mode}, fresh critic)",
            },
        },
        dst_pt,
    )
    print(f"Wrote widened player checkpoint {dst_pt} (103 -> 108, mode={mode}, std={std})")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--onnx", default=os.path.join(REPO, "Assets", "_Project", "RL_Models", "Matt", "policy.onnx"))
    ap.add_argument("--out", default=os.path.join(HERE, "checkpoints", "onnx", "warm_player_bob.pt"))
    ap.add_argument("--mode", choices=["footwork", "match"], default="footwork")
    ap.add_argument("--std", type=float, default=0.40)
    ap.add_argument("--count", type=float, default=1e6)
    args = ap.parse_args()
    build_warm_start(args.onnx, args.out, std=args.std, count=args.count, mode=args.mode)


if __name__ == "__main__":
    main()
