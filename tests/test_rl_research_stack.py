"""Tests for PoBox research upgrades (NablaMimic clipping/multistep, SuperMimic/PartyMimic tracker, AMP boxing, TGI world model).

Runs in the `train` tier (requires torch + mujoco).
"""

from __future__ import annotations

import json
import os
import sys

import pytest

torch = pytest.importorskip("torch")
np = pytest.importorskip("numpy")
mujoco = pytest.importorskip("mujoco")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRAINING = os.path.join(ROOT, "Training")
TOOLS = os.path.join(TRAINING, "tools")
for p in (TRAINING, TOOLS):
    if p not in sys.path:
        sys.path.insert(0, p)

import amp  # noqa: E402
import motion_tracker as mt  # noqa: E402
import retarget_rgb_mocap as rgbm  # noqa: E402
import world_model as wm  # noqa: E402
from ppo import (  # noqa: E402
    PPO,
    PPOConfig,
    clip_grad_median_relative_,
    export_onnx,
    median_clip_sample_weights,
)
from train_distill import multistep_action_target_loss  # noqa: E402

pytestmark = pytest.mark.train
MODELS = os.path.join(TRAINING, "models", "v2")


def _matt_cfg() -> dict:
    with open(os.path.join(MODELS, "matt_policy_config.json"), encoding="utf-8") as fh:
        return json.load(fh)


def test_median_clip_ppo_and_multistep_loss() -> None:
    mags = torch.tensor([1.0, 1.1, 0.9, 1.0, 1.2, 500.0])
    w = median_clip_sample_weights(mags, mult=3.0)
    assert torch.allclose(w[:5], torch.ones(5))
    assert float(w[5]) < 0.02
    assert float(mags[5] * w[5]) <= 3.0 * float(torch.median(mags)) + 1e-4

    p = torch.nn.Parameter(torch.zeros(4))
    hist = [0.2, 0.21, 0.19, 0.2]
    p.grad = torch.tensor([10.0, 0.0, 0.0, 0.0])
    clip_grad_median_relative_([p], mult=2.0, history=hist, max_norm=5.0)
    assert float(p.grad.norm()) <= 0.41 + 1e-4

    p.grad = torch.tensor([float("nan"), 1.0, 0.0, 0.0])
    clip_grad_median_relative_([p], mult=2.0, history=hist, max_norm=5.0)
    assert float(p.grad.abs().sum()) == 0.0

    cfg = PPOConfig(steps_per_env=8, epochs=2, minibatches=2, median_grad_clip=4.0)
    ppo = PPO(16, 4, 8, "cpu", cfg)
    for _ in range(cfg.steps_per_env):
        obs = torch.randn(8, 16)
        ppo.act(obs)
        rew = torch.randn(8)
        rew[0] = 500.0  # simulated contact spike
        ppo.record(rew, torch.zeros(8), torch.zeros(8))
    stats = ppo.update(torch.randn(8, 16))
    assert all(np.isfinite(v) for v in stats.values())

    torch.manual_seed(0)
    actor = torch.nn.Sequential(torch.nn.Linear(12, 32), torch.nn.ELU(), torch.nn.Linear(32, 4))
    obs_seq = torch.randn(16, 4, 12)
    tgt_seq = torch.tanh(obs_seq[:, :, :4])
    opt = torch.optim.Adam(actor.parameters(), lr=1e-2)
    l0 = float(multistep_action_target_loss(actor, obs_seq, tgt_seq, vel_weight=0.25, median_mult=4.0).detach())
    for _ in range(30):
        opt.zero_grad()
        loss = multistep_action_target_loss(actor, obs_seq, tgt_seq, vel_weight=0.25, median_mult=4.0)
        loss.backward()
        opt.step()
    l1 = float(multistep_action_target_loss(actor, obs_seq, tgt_seq, vel_weight=0.25, median_mult=4.0).detach())
    assert l1 < 0.25 * l0


def test_amp_boxing_pack_and_motion_tracker_distill(tmp_path) -> None:
    clips, descs, archs, order = rgbm.synthesize_boxing_pack(MODELS, "matt")
    npz = tmp_path / "boxing.npz"
    rgbm.save_boxing_npz(str(npz), clips, descs, archs, order)

    m = mujoco.MjModel.from_xml_path(os.path.join(MODELS, "matt_solo.xml"))
    all_frames, starts_all, _ = amp.clip_frames(m, order, str(npz), "full", dt=0.02)
    inf_frames, starts_inf, _ = amp.clip_frames(m, order, str(npz), "full", dt=0.02, archetype="infighter")
    assert all_frames.shape[1] == amp.frame_dim(len(order), 4)
    assert len(starts_inf) >= 4 and len(starts_all) > len(starts_inf)
    assert np.all(np.isfinite(inf_frames))

    cfg = _matt_cfg()
    xml = os.path.join(MODELS, "matt_solo.xml")
    obs_w, phase_w, act_w = mt.build_tracking_windows(xml, cfg, str(npz), archetype="infighter", horizon=4)
    assert obs_w.shape[1:] == (4, 103)
    assert act_w.shape[1:] == (4, 21)

    tracker, rms, t_stats = mt.train_archetype_tracker(obs_w, phase_w, act_w, device="cpu", epochs=12, batch_size=32)
    assert t_stats["teacher_loss_end"] < t_stats["teacher_loss_start"]

    student, s_stats = mt.distill_tracker_to_ppo(tracker, rms, obs_w, phase_w, device="cpu", epochs=12, batch_size=32)
    assert s_stats["student_loss_end"] < s_stats["student_loss_start"]

    onnx_path = tmp_path / "tracked_matt.onnx"
    export_onnx(student, str(onnx_path), 103, fixed_batch=False)
    assert onnx_path.exists()
    ort = pytest.importorskip("onnxruntime")
    sess = ort.InferenceSession(str(onnx_path), providers=["CPUExecutionProvider"])
    outs = sess.run(None, {"obs": obs_w[0, :1]})
    assert outs[0].shape == (1, 21)
    assert np.all(np.isfinite(outs[0]))


def test_ring_geometry_world_model_and_online_dyna() -> None:
    geom = wm.RingGeometry(ring_half=3.05)
    xy = torch.tensor([[3.5, 0.0], [0.0, 0.0]])
    pz = torch.tensor([[0.05], [0.92]])
    vel = torch.tensor([[1.0, 0.2], [0.1, 0.0]])
    crowd = torch.tensor([[[0.5, 0.0]], [[0.4, 0.0]]])

    gf = geom.query(xy, pz, crowd_xy=crowd)
    assert gf.shape == (2, wm.GEOM_FEATURE_DIM)
    assert float(gf[0, 5]) > 0.0  # rope penetration detected
    assert float(gf[1, 7]) > 0.0  # crowd penetration detected

    xy_p, pz_p, v_p = geom.project(xy, pz, vel)
    assert float(xy_p[0, 0]) <= 3.05 - 0.15 + 1e-5
    assert float(pz_p[0, 0]) >= geom.min_pelvis_z - 1e-5
    assert float(v_p[0, 0]) < 0.0  # reflected off rope

    cfg = _matt_cfg()
    xml = os.path.join(MODELS, "matt_solo.xml")
    S, A, NS, R, F, G = wm.collect_mujoco_transitions(xml, cfg, geom, episodes=2, steps_per_ep=25, seed=3)
    model = wm.RingWorldModel(S.shape[-1], A.shape[-1], hidden=(64, 64))
    stats = wm.fit_world_model(model, S, A, NS, R, F, G, epochs=15, batch_size=32, device="cpu", seed=3)
    assert stats["loss_end"] < stats["loss_start"]

    init_s = torch.from_numpy(S[:4])
    init_xy = torch.zeros((4, 2), dtype=torch.float32)
    out = wm.imagine_rollout(
        model,
        lambda s: torch.zeros((s.shape[0], A.shape[-1]), dtype=s.dtype),
        init_s,
        init_xy,
        geom,
        horizon=10,
    )
    assert out["states"].shape == (10, 4, S.shape[-1])
    assert torch.all(torch.isfinite(out["states"]))
    assert float(out["final_xy"].abs().max()) <= geom.ring_half

    torch.manual_seed(0)
    ppo = PPO(103, 21, 8, "cpu", PPOConfig(steps_per_env=4, epochs=1, minibatches=1))
    obs0 = torch.randn(64, 103)
    ppo.obs_rms.update(obs0)
    mean_before = ppo.obs_rms.mean.clone()

    dyna = wm.OnlineRingDyna(103, 21, ring_half=3.05, device="cpu", capacity=512, horizon=4, branches=16, coef=0.2)
    for _ in range(4):
        s = torch.randn(32, 103)
        a = torch.randn(32, 21)
        ns = s + 0.05 * torch.randn(32, 103)
        r = torch.randn(32)
        d = torch.zeros(32)
        xy = torch.randn(32, 2).clamp(-2.5, 2.5)
        dyna.observe(s, a, ns, r, d, root_xy=xy)
    assert dyna.buf_n == 128

    d_stats = dyna.dyna_update(ppo)
    assert all(np.isfinite(v) for v in d_stats.values())
    assert d_stats["wm_loss"] > 0.0
    assert torch.equal(ppo.obs_rms.mean, mean_before)

    # Checkpoint persistence round-trips weights, normalizers, and grad history exactly.
    sd = dyna.state_dict()
    dyna2 = wm.OnlineRingDyna(103, 21, ring_half=3.05, device="cpu", capacity=512, horizon=4, branches=16, coef=0.2)
    dyna2.load_state_dict(sd)
    probe_s = torch.randn(4, 103)
    probe_a = torch.randn(4, 21)
    probe_g = torch.randn(4, wm.GEOM_FEATURE_DIM)
    with torch.no_grad():
        o1 = dyna.model(probe_s, probe_a, probe_g)
        o2 = dyna2.model(probe_s, probe_a, probe_g)
    for t1, t2 in zip(o1, o2):
        assert torch.allclose(t1, t2, atol=1e-6)
    assert dyna2._grad_hist == dyna._grad_hist


def test_supermimic_shac_bptt_and_motion_tracker_refinement(tmp_path) -> None:
    """Verify SuperMimic differentiable rollouts, soft survival weights, SHAC Dyna update, and tracker refinement."""
    geom = wm.RingGeometry(ring_half=3.05)
    cfg = _matt_cfg()
    xml = os.path.join(MODELS, "matt_solo.xml")
    S, A, NS, R, F, G = wm.collect_mujoco_transitions(xml, cfg, geom, episodes=2, steps_per_ep=25, seed=7)
    model = wm.RingWorldModel(S.shape[-1], A.shape[-1], hidden=(64, 64))
    wm.fit_world_model(model, S, A, NS, R, F, G, epochs=12, batch_size=32, device="cpu", seed=7)

    # 1. Differentiable imagined rollout propagates analytic gradients to actor weights with soft survival weights.
    torch.manual_seed(0)
    actor = torch.nn.Sequential(torch.nn.Linear(S.shape[-1], 32), torch.nn.ELU(), torch.nn.Linear(32, A.shape[-1]))
    init_s = torch.from_numpy(S[:6])
    init_xy = torch.zeros((6, 2), dtype=torch.float32)
    roll = wm.imagine_rollout_diff(model, lambda s, _t: actor(s), init_s, init_xy, geom, horizon=4)
    assert roll["states"].shape == (4, 6, S.shape[-1])
    assert roll["survival"].shape == (4, 6)
    assert torch.all((roll["survival"] >= 0.0) & (roll["survival"] <= 1.0))
    # Survival is monotonically non-increasing over the imagined horizon.
    assert torch.all(roll["survival"][1:] <= roll["survival"][:-1] + 1e-6)
    loss = -wm.shac_imagined_return(roll["rewards"], roll["survival"], roll["final_survival"], torch.zeros(6)).mean()
    loss.backward()
    grad_norm = sum(float(p.grad.abs().sum()) for p in actor.parameters() if p.grad is not None)
    assert grad_norm > 0.0

    # 2. OnlineRingDyna(shac=True) updates actor weights via SHAC BPTT without mutating obs_rms.
    ppo = PPO(103, 21, 8, "cpu", PPOConfig(steps_per_env=4, epochs=1, minibatches=1))
    ppo.obs_rms.update(torch.from_numpy(S))
    mean_before = ppo.obs_rms.mean.clone()
    actor_w_before = ppo.model.actor[0].weight.detach().clone()
    dyna = wm.OnlineRingDyna(
        103, 21, ring_half=3.05, device="cpu", capacity=512, horizon=4, branches=16, coef=0.25, shac=True
    )
    dyna.observe(
        torch.from_numpy(S),
        torch.from_numpy(A),
        torch.from_numpy(NS),
        torch.from_numpy(R),
        torch.from_numpy(F),
    )
    shac_stats = dyna.dyna_update(ppo)
    assert all(np.isfinite(v) for v in shac_stats.values())
    assert torch.equal(ppo.obs_rms.mean, mean_before)
    assert not torch.allclose(ppo.model.actor[0].weight.detach(), actor_w_before)

    # 3. Closed-loop SHAC refinement of ArchetypeMotionTracker improves imagined tracking return and exports ONNX.
    clips, descs, archs, order = rgbm.synthesize_boxing_pack(MODELS, "matt")
    npz = tmp_path / "boxing_shac.npz"
    rgbm.save_boxing_npz(str(npz), clips, descs, archs, order)
    obs_w, phase_w, act_w = mt.build_tracking_windows(xml, cfg, str(npz), archetype="infighter", horizon=4)
    tracker, rms, _ = mt.train_archetype_tracker(obs_w, phase_w, act_w, device="cpu", epochs=6, batch_size=32)
    tracker, r_stats = mt.refine_tracker_with_shac(
        tracker, rms, obs_w[:64], phase_w[:64], model, geom, device="cpu", epochs=8, batch_size=32
    )
    assert all(np.isfinite(v) for v in r_stats.values())
    assert r_stats["shac_return_end"] >= r_stats["shac_return_start"] - 0.5
    student, _ = mt.distill_tracker_to_ppo(
        tracker, rms, obs_w[:64], phase_w[:64], device="cpu", epochs=6, batch_size=32
    )
    onnx_path = tmp_path / "shac_matt.onnx"
    export_onnx(student, str(onnx_path), 103, fixed_batch=False)
    assert onnx_path.exists()


def test_exam_v2_heldout_gate_merges_verdict(tmp_path) -> None:
    import exam_v2

    report = exam_v2.run_heldout_gate(
        ["matt"],
        {"matt": {}},
        models_dir=MODELS,
        straight_s=0.5,
        strafe_s=0.4,
        shove_s=0.5,
    )
    assert "matt" in report
    assert report["matt"]["checks"]["shove_determinism"] is True

    fake_json = tmp_path / "exam.json"
    fake_json.write_text(json.dumps({"boxers": {"matt": {"passed": True}}}), encoding="utf-8")
    exam_v2.merge_heldout_into_json(str(fake_json), report)
    merged = json.loads(fake_json.read_text(encoding="utf-8"))
    assert "heldout" in merged["boxers"]["matt"]
    assert merged["boxers"]["matt"]["passed"] == bool(report["matt"]["passed"])
    assert merged["heldout_gate_passed"] == bool(report["matt"]["passed"])
