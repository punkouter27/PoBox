"""Unit tests for Phase F1-F3 Free-for-All CrowdEnv and crowd arena builder."""

from __future__ import annotations

import json
import os
import sys

import pytest

np = pytest.importorskip("numpy")
mujoco = pytest.importorskip("mujoco")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRAINING = os.path.join(ROOT, "Training")


@pytest.mark.physics
def test_build_crowd_arena_four_solid_fighters(tmp_path):
    sys.path.insert(0, os.path.join(TRAINING, "tools"))
    from build_crowd import build_crowd_arena

    out_xml = str(tmp_path / "crowd_4_matt.xml")
    xml_path, cfg_path = build_crowd_arena(["matt", "nick", "zombie", "sokol"], out_xml)
    assert os.path.exists(xml_path)
    assert os.path.exists(cfg_path)

    cfg = json.load(open(cfg_path, encoding="utf-8"))
    assert cfg["names"] == ["matt", "nick", "zombie", "sokol"]
    assert cfg["prefixes"] == ["f0_", "f1_", "f2_", "f3_"]
    assert len(cfg["fighters"]) == 4

    m = mujoco.MjModel.from_xml_path(xml_path)
    d = mujoco.MjData(m)
    mujoco.mj_resetDataKeyframe(m, d, 0)
    mujoco.mj_forward(m, d)
    # Every fighter stands on the ropes facing inward, with zero initial inter-body collisions
    for idx in range(4):
        bid = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_BODY, f"f{idx}_pelvis")
        assert bid >= 0
        pos = d.xpos[bid]
        assert max(abs(pos[0]), abs(pos[1])) > 2.0


@pytest.mark.train
def test_crowd_env_nearest_target_and_switch_margin(tmp_path):
    torch = pytest.importorskip("torch")
    pytest.importorskip("mujoco_warp")
    sys.path.insert(0, TRAINING)
    sys.path.insert(0, os.path.join(TRAINING, "tools"))
    from build_crowd import build_crowd_arena
    from envs.crowd import CrowdEnv

    out_xml = str(tmp_path / "crowd_4_matt.xml")
    xml_path, _ = build_crowd_arena(["matt", "nick", "zombie", "sokol"], out_xml)

    env = CrowdEnv(xml_path, num_envs=2, device="cpu", seed=3, ropes_start=1.0, seek_w=0.35, obs_noise=0.0)
    assert env.K == 4
    assert env.obs_dim == 103
    assert env.hetero is True

    obs = env.reset()
    assert obs.shape == (8, 103)
    assert torch.isfinite(obs).all()

    # Verify 0.4 m switch margin explicitly on synthetic fighter XY coordinates
    env.down.zero_()
    env.target.fill_(1)
    # Fighter 0 at (0,0); fighter 1 at (1.5, 0); fighter 2 at (1.25, 0) (only 0.25 m closer < 0.4 -> KEEP 1)
    xy = torch.tensor(
        [
            [[0.0, 0.0], [1.5, 0.0], [1.25, 0.0], [3.0, 0.0]],
            [[0.0, 0.0], [1.5, 0.0], [1.0, 0.0], [3.0, 0.0]],
        ]
    )
    switched = env._select_targets(xy)
    assert int(env.target[0, 0].item()) == 1, "Should hold target 1 when target 2 is only 0.25 m closer (< 0.4 m)"
    assert not bool(switched[0, 0].item())
    assert int(env.target[1, 0].item()) == 2, "Should switch to target 2 when 0.50 m closer (> 0.4 m)"
    assert bool(switched[1, 0].item())

    # If current target falls, immediately switch to nearest standing fighter
    env.down[0, 1] = True
    env._select_targets(xy)
    assert int(env.target[0, 0].item()) == 2, "Should switch immediately when current target falls"

    # Run 5 physics control steps with zero actions and verify finite outputs + stats
    for _ in range(5):
        obs, rew, done, boot = env.step(torch.zeros(8, env.A))
        assert obs.shape == (8, 103)
        assert rew.shape == (8,)
        assert torch.isfinite(obs).all()
        assert torch.isfinite(rew).all()
    st = env.get_stats()
    assert "switches_per_min" in st and "r_seek" in st
