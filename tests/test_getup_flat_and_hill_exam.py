"""Tests for flat-fall get-up orientation math and HillMuscle C MuJoCo exam parity."""

from __future__ import annotations

import copy
import json
import math
import sys
from pathlib import Path

import numpy as np
import pytest

torch = pytest.importorskip("torch")

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "Training"))
sys.path.insert(0, str(ROOT / "Training" / "tools"))

from envs.math3d import quat_mul, quat_rotate_inverse, yaw_quat  # noqa: E402
from envs.muscle import HillDrive, MuscleParams  # noqa: E402


def test_flat_fall_quaternions_are_horizontal_for_every_yaw() -> None:
    s2 = math.sqrt(0.5)
    poses = torch.tensor(
        [[s2, 0.0, s2, 0.0], [s2, 0.0, -s2, 0.0], [s2, s2, 0.0, 0.0], [s2, -s2, 0.0, 0.0]],
        dtype=torch.float32,
    )
    yaws = torch.linspace(-math.pi, math.pi, 8)
    g_world = torch.tensor([0.0, 0.0, -1.0])
    for pose in poses:
        q = quat_mul(yaw_quat(yaws), pose.unsqueeze(0).expand(len(yaws), 4))
        grav_b = quat_rotate_inverse(q, g_world.unsqueeze(0).expand(len(yaws), 3))
        upright = -grav_b[..., 2]
        assert torch.allclose(upright, torch.zeros_like(upright), atol=1e-5)


@pytest.mark.physics
def test_solo_and_exam_ring_hill_muscle_matches_hill_drive() -> None:
    import exam as exam_mod
    import footwork_c as fwc

    solo_xml = ROOT / "Training" / "models" / "v3" / "matt_solo.xml"
    solo_cfg_path = ROOT / "Training" / "models" / "v3" / "matt_policy_config.json"
    if not solo_xml.exists() or not solo_cfg_path.exists():
        pytest.skip("v3 matt solo model not present")

    cfg = copy.deepcopy(json.loads(solo_cfg_path.read_text(encoding="utf-8")))
    mp = MuscleParams(peak=0.85, tau_s=0.04, tau_scale=1.1)
    cfg["muscle"] = mp.block()
    cfg["speed_limit"] = True  # must be ignored when Hill is active

    solo = fwc.Solo(str(solo_xml), cfg, seed=7)
    assert solo.hill_params is not None

    # Reference batched HillDrive for the same joint state and action.
    A = solo.A
    hd = HillDrive(
        [mp],
        torch.tensor([cfg["force_limit"]], dtype=torch.float32),
        torch.tensor([cfg["velocity_limit"]], dtype=torch.float32),
        torch.tensor([cfg["lower"]], dtype=torch.float32),
        torch.tensor([cfg["upper"]], dtype=torch.float32),
        n=1,
    )
    kp = torch.as_tensor(solo.kp, dtype=torch.float32).view(1, 1, -1)
    action = np.linspace(-1.0, 1.0, A)
    want = np.clip(solo.default + action * solo.act_scale, solo.lo, solo.hi)
    q = solo.d.qpos[solo.jq].copy()
    qd = solo.d.qvel[solo.jv].copy()
    expected = hd.target(
        torch.as_tensor(want, dtype=torch.float32).view(1, 1, -1),
        torch.as_tensor(q, dtype=torch.float32).view(1, 1, -1),
        torch.as_tensor(qd, dtype=torch.float32).view(1, 1, -1),
        kp,
        torch.ones(1, 1),
        float(solo.dt),
    )[0, 0].numpy()

    solo.step(action)
    np.testing.assert_allclose(solo.d.ctrl[:A], expected, atol=1e-5)

    # Also verify ExamRing instantiates and drives cleanly with a Hill muscle block.
    spar_xml = ROOT / "Training" / "models" / "v3" / "matt_vs_zombie_spar.xml"
    spar_cfg_path = ROOT / "Training" / "models" / "v3" / "matt_vs_zombie_spar_policy_config.json"
    if spar_xml.exists() and spar_cfg_path.exists():
        scfg = copy.deepcopy(json.loads(spar_cfg_path.read_text(encoding="utf-8")))
        scfg["fighters"][0]["muscle"] = mp.block()
        ring = exam_mod.ExamRing(str(spar_xml), scfg, seed=3)
        assert ring.hill_params[0] is not None and ring.hill_params[1] is None
        ring.at_marks()
        ring.drive([action, np.zeros(A)])
        assert np.all(np.isfinite(ring.d.ctrl))
