"""Tests for the 8-boxer WASD command-conditioned PlayerEnv and C MuJoCo PlayerWorld."""

from __future__ import annotations

import json
import os
import sys

import pytest

np = pytest.importorskip("numpy")
mujoco = pytest.importorskip("mujoco")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRAINING = os.path.join(ROOT, "Training")
V3_MODELS = os.path.join(TRAINING, "models", "v3")
ROSTER = ("alan", "grandma", "grandpa", "kim", "matt", "maya", "nick", "rachel")


@pytest.mark.physics
def test_all_eight_v3_boxers_support_player_bag_training():
    for name in ROSTER:
        solo = os.path.join(V3_MODELS, f"{name}_solo.xml")
        bag = os.path.join(V3_MODELS, f"{name}_bag.xml")
        cfg_path = os.path.join(V3_MODELS, f"{name}_policy_config.json")
        assert os.path.exists(solo), solo
        assert os.path.exists(bag), bag
        assert os.path.exists(cfg_path), cfg_path

        cfg = json.load(open(cfg_path, encoding="utf-8"))
        assert cfg.get("speed_limit", True) is True
        assert cfg.get("fatigue_ceiling", True) is True
        assert len(cfg["joint_order"]) == 21

        m = mujoco.MjModel.from_xml_path(bag)
        assert mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_SITE, "bag_head") >= 0, f"{name}_bag.xml missing bag_head"
        assert mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_SITE, "bag_body") >= 0, f"{name}_bag.xml missing bag_body"
        assert mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_GEOM, "bag_geom") >= 0, f"{name}_bag.xml missing bag_geom"


@pytest.mark.physics
def test_player_c_harness_112_and_legacy_108_obs_contract_across_roster():
    sys.path.insert(0, os.path.join(TRAINING, "tools"))
    from player_c import LEGACY_PLAYER_CMD, LEGACY_PLAYER_OBS_DIM, PLAYER_OBS_DIM, PlayerWorld

    cmd9 = np.array([0.75, -0.35, 1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0])  # move + left hook
    for name in ("matt", "alan", "maya"):
        bag = os.path.join(V3_MODELS, f"{name}_bag.xml")
        cfg = json.load(open(os.path.join(V3_MODELS, f"{name}_policy_config.json"), encoding="utf-8"))
        w = PlayerWorld(bag, cfg, seed=1)
        obs = w.reset()
        assert obs.shape == (PLAYER_OBS_DIM,)
        assert np.all(np.isfinite(obs))
        out = w.step(np.zeros(21, dtype=np.float32), cmd9)
        assert out["obs"].shape == (112,)
        assert np.all(np.isfinite(out["obs"]))
        np.testing.assert_allclose(out["obs"][103:112], cmd9, atol=1e-6)

        w_legacy = PlayerWorld(bag, cfg, seed=1, cmd_dim=LEGACY_PLAYER_CMD)
        obs_leg = w_legacy.reset()
        assert obs_leg.shape == (LEGACY_PLAYER_OBS_DIM,)
        out_leg = w_legacy.step(np.zeros(21, dtype=np.float32), cmd9)
        assert out_leg["obs"].shape == (108,)
        np.testing.assert_allclose(out_leg["obs"][103:108], cmd9[:5], atol=1e-6)

    # Verify run_exam reports jab/hook/uppercut trajectory separation for 112-obs policies
    from player_c import run_exam

    bag = os.path.join(V3_MODELS, "matt_bag.xml")
    cfg = json.load(open(os.path.join(V3_MODELS, "matt_policy_config.json"), encoding="utf-8"))
    res = run_exam(bag, cfg, lambda obs: np.zeros(21, dtype=np.float32))
    assert "separation" in res and "left" in res["separation"] and "right" in res["separation"]
    for side in ("left", "right"):
        s = res["separation"][side]
        assert all(
            k in s for k in ("jab_vs_hook_cm", "jab_vs_upper_cm", "hook_vs_upper_cm", "min_pair_cm", "distinct_arcs")
        )


@pytest.mark.train
def test_player_env_cpu_rollout_and_commands():
    torch = pytest.importorskip("torch")
    pytest.importorskip("mujoco_warp")
    sys.path.insert(0, TRAINING)
    from envs.player import PLAYER_OBS_DIM, PlayerEnv

    bag = os.path.join(V3_MODELS, "matt_bag.xml")
    env = PlayerEnv(bag, num_envs=2, device="cpu", cuda_graph=False, randomise=0.0, obs_noise=0.0, disturb=0.0)
    obs = env.reset()
    assert obs.shape == (2, PLAYER_OBS_DIM)
    assert torch.isfinite(obs).all()

    wanted = torch.tensor(
        [
            [[0.5, -0.25, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0]],  # move + left uppercut
            [[0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 1.0, 0.0, 0.0]],  # right hook
        ],
        dtype=torch.float32,
    )
    env.player_cmd.copy_(wanted)
    env.cmd_timer.fill_(5.0)
    env.punch_timer.zero_()
    env.punch_timer[0, 0, 0] = 0.45
    env.punch_timer[1, 0, 1] = 0.45
    obs2, rew, done, timeout = env.step(torch.zeros(2, 21))
    assert obs2.shape == (2, PLAYER_OBS_DIM)
    assert rew.shape == (2,)
    assert done.shape == (2,)
    assert timeout.shape == (2,)
    assert torch.isfinite(obs2).all()
    assert torch.isfinite(rew).all()
    torch.testing.assert_close(obs2[:, 103:112], wanted.reshape(2, 9))
    st = env.stats()
    assert "v_err" in st and "cmd_hits_s" in st and "r_punch_cmd" in st and "r_guard_cmd" in st
