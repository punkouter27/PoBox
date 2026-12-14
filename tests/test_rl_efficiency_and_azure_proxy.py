"""Tests for RL pipeline efficiency upgrades (geom_xmat cache, actor-only/FP16 ONNX export)."""

from __future__ import annotations

import os
import sys

import pytest

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRAINING = os.path.join(ROOT, "Training")
if TRAINING not in sys.path:
    sys.path.insert(0, TRAINING)


@pytest.mark.train
def test_geom_xmat_cache_and_actor_only_fp16_onnx_export(tmp_path):
    import numpy as np
    import onnxruntime as ort
    import torch

    from envs.boxing import BoxingEnv
    from ppo import PPO, PPOConfig, export_onnx

    # 1) Verify geom_xmat caches per physics step and recomputes after invalidation.
    class _DummyEnv:
        geom_xmat = BoxingEnv.geom_xmat
        invalidate_geom_xmat = BoxingEnv.invalidate_geom_xmat

        def __init__(self):
            self.geom_xquat = torch.tensor([[[1.0, 0.0, 0.0, 0.0]]])

    dummy = _DummyEnv()
    m1 = dummy.geom_xmat
    m2 = dummy.geom_xmat
    assert m1 is m2, "repeated geom_xmat reads in one step must return cached tensor"
    assert torch.allclose(m1[0, 0], torch.eye(3))
    dummy.geom_xquat = torch.tensor([[[0.0, 1.0, 0.0, 0.0]]])
    dummy.invalidate_geom_xmat()
    m3 = dummy.geom_xmat
    assert m3 is not m1
    assert not torch.allclose(m3[0, 0], torch.eye(3))

    # 2) Verify actor_only + fp16 ONNX export shrinks file size while matching full export actions.
    cfg = PPOConfig(shared_encoder=False)
    ppo = PPO(obs_dim=103, act_dim=21, num_envs=4, device="cpu", cfg=cfg)
    full_path = str(tmp_path / "full.onnx")
    actor_path = str(tmp_path / "actor_only.onnx")
    fp16_path = str(tmp_path / "actor_fp16.onnx")

    export_onnx(ppo, full_path, obs_dim=103, fixed_batch=True, actor_only=False)
    export_onnx(ppo, actor_path, obs_dim=103, fixed_batch=True, actor_only=True, fp16=False)
    export_onnx(ppo, fp16_path, obs_dim=103, fixed_batch=True, actor_only=True, fp16=True)

    full_sz = os.path.getsize(full_path)
    actor_sz = os.path.getsize(actor_path)
    fp16_sz = os.path.getsize(fp16_path)
    assert actor_sz < full_sz * 0.65, f"actor_only ({actor_sz}) should be much smaller than full ({full_sz})"
    assert fp16_sz < actor_sz * 0.65, f"fp16 ({fp16_sz}) should be much smaller than fp32 actor ({actor_sz})"

    obs = np.random.default_rng(7).standard_normal((1, 103)).astype(np.float32)
    act_full = ort.InferenceSession(full_path, providers=["CPUExecutionProvider"]).run(None, {"obs": obs})[0]
    act_only = ort.InferenceSession(actor_path, providers=["CPUExecutionProvider"]).run(None, {"obs": obs})[0]
    act_fp16 = ort.InferenceSession(fp16_path, providers=["CPUExecutionProvider"]).run(None, {"obs": obs})[0]

    assert np.max(np.abs(act_full - act_only)) < 1e-5
    assert np.max(np.abs(act_full - act_fp16)) < 2e-3
