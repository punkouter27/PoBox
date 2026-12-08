"""Tests for the generic human-player humanoid ('bob') and command-conditioned PlayerEnv."""

from __future__ import annotations

import json
import os
import sys

import pytest

np = pytest.importorskip("numpy")
mujoco = pytest.importorskip("mujoco")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRAINING = os.path.join(ROOT, "Training")
PLAYER_MODELS = os.path.join(TRAINING, "models", "player")
PLAYER_RIG = os.path.join(TRAINING, "rigs", "player", "bob.json")


@pytest.mark.physics
def test_bob_v3_body_passes_physics_rules():
    solo = os.path.join(PLAYER_MODELS, "bob_solo.xml")
    bag = os.path.join(PLAYER_MODELS, "bob_bag.xml")
    cfg_path = os.path.join(PLAYER_MODELS, "bob_policy_config.json")
    assert os.path.exists(solo), solo
    assert os.path.exists(bag), bag
    assert os.path.exists(cfg_path), cfg_path
    assert os.path.exists(PLAYER_RIG), PLAYER_RIG

    cfg = json.load(open(cfg_path, encoding="utf-8"))
    assert cfg["player_commands"] == 5
    assert cfg["obs_state"] is True
    assert cfg["speed_limit"] is True
    assert cfg["fatigue_ceiling"] is True
    assert len(cfg["joint_order"]) == 21
    assert 75.0 <= cfg["total_mass_kg"] <= 82.0

    m = mujoco.MjModel.from_xml_path(solo)
    d = mujoco.MjData(m)
    np.testing.assert_allclose(m.opt.gravity, [0.0, 0.0, -9.81], atol=1e-9)

    for joint, q in zip(cfg["joint_order"], cfg["default_joint_pos"]):
        d.qpos[m.jnt_qposadr[mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_JOINT, "a_" + joint)]] = q
    mujoco.mj_forward(m, d)
    own = []
    for c in d.contact[: d.ncon]:
        n1 = mujoco.mj_id2name(m, mujoco.mjtObj.mjOBJ_BODY, m.geom_bodyid[c.geom1]) or ""
        n2 = mujoco.mj_id2name(m, mujoco.mjtObj.mjOBJ_BODY, m.geom_bodyid[c.geom2]) or ""
        if n1.startswith("a_") and n2.startswith("a_"):
            own.append((n1, n2, float(c.dist)))
    assert not own, f"Bob self-collides in default guard: {own}"


@pytest.mark.physics
def test_player_c_harness_108_obs_contract():
    sys.path.insert(0, os.path.join(TRAINING, "tools"))
    from player_c import PLAYER_OBS_DIM, PlayerWorld

    bag = os.path.join(PLAYER_MODELS, "bob_bag.xml")
    cfg = json.load(open(os.path.join(PLAYER_MODELS, "bob_policy_config.json"), encoding="utf-8"))
    w = PlayerWorld(bag, cfg, seed=1)
    obs = w.reset()
    assert obs.shape == (PLAYER_OBS_DIM,)
    assert np.all(np.isfinite(obs))

    cmd = np.array([0.75, -0.35, 1.0, 0.0, 0.0])
    out = w.step(np.zeros(21, dtype=np.float32), cmd)
    assert out["obs"].shape == (108,)
    assert np.all(np.isfinite(out["obs"]))
    np.testing.assert_allclose(out["obs"][103:108], cmd, atol=1e-6)


@pytest.mark.train
def test_player_env_cpu_rollout_and_commands():
    torch = pytest.importorskip("torch")
    pytest.importorskip("mujoco_warp")
    sys.path.insert(0, TRAINING)
    from envs.player import PLAYER_OBS_DIM, PlayerEnv

    bag = os.path.join(PLAYER_MODELS, "bob_bag.xml")
    env = PlayerEnv(bag, num_envs=2, device="cpu", cuda_graph=False, randomise=0.0, obs_noise=0.0, disturb=0.0)
    obs = env.reset()
    assert obs.shape == (2, PLAYER_OBS_DIM)
    assert torch.isfinite(obs).all()

    # Force explicit move + left punch command and verify observation tail matches exactly
    wanted = torch.tensor([[[0.5, -0.25, 1.0, 0.0, 0.0]], [[0.0, 0.0, 0.0, 0.0, 1.0]]], dtype=torch.float32)
    env.player_cmd.copy_(wanted)
    env.cmd_timer.fill_(5.0)
    env.punch_timer.zero_()
    env.punch_timer[0, 0, 0] = 0.45
    obs2, rew, done, timeout = env.step(torch.zeros(2, 21))
    assert obs2.shape == (2, PLAYER_OBS_DIM)
    assert rew.shape == (2,)
    assert done.shape == (2,)
    assert timeout.shape == (2,)
    assert torch.isfinite(obs2).all()
    assert torch.isfinite(rew).all()
    torch.testing.assert_close(obs2[:, 103:108], wanted.reshape(2, 5))
    st = env.stats()
    assert "v_err" in st and "cmd_hits_s" in st and "r_punch_cmd" in st and "r_guard_cmd" in st
