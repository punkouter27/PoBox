"""RGB MoCap retargeter (Training/tools/retarget_rgb_mocap.py) & RoboDocker held-out exam (Training/tools/heldout_exam.py).

Pure C MuJoCo + numpy tests (`physics` tier — runs in CI without torch).
"""

from __future__ import annotations

import json
import os
import sys

import pytest

np = pytest.importorskip("numpy")
mujoco = pytest.importorskip("mujoco")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TRAINING = os.path.join(ROOT, "Training")
TOOLS = os.path.join(TRAINING, "tools")
for p in (TRAINING, TOOLS):
    if p not in sys.path:
        sys.path.insert(0, p)

import heldout_exam  # noqa: E402
import retarget_rgb_mocap as rgbm  # noqa: E402

pytestmark = pytest.mark.physics
MODELS = os.path.join(TRAINING, "models", "v2")


def _matt_cfg() -> dict:
    with open(os.path.join(MODELS, "matt_policy_config.json"), encoding="utf-8") as fh:
        return json.load(fh)


def _synthetic_yup_capture(n_frames: int = 30, fps: float = 30.0) -> dict:
    """Synthetic SMPL/Mixamo Y-up boxing jab sequence with gentle foot-contact bobbing."""
    t = np.linspace(0.0, (n_frames - 1) / fps, n_frames)
    jab = np.maximum(0.0, np.sin(2.0 * np.pi * t))
    bob = 0.02 * np.sin(4.0 * np.pi * t)

    def pt(x: float, y: float, z: float, dx=0.0, dy=0.0, dz=0.0) -> list[list[float]]:
        arr = np.stack(
            [
                np.full(n_frames, x) + dx,
                np.full(n_frames, y) + dy,
                np.full(n_frames, z) + dz,
            ],
            axis=-1,
        )
        return arr.tolist()

    return {
        "fps": fps,
        "up": "y",
        "archetype": "outboxer",
        "joints": {
            "Hips": pt(0.0, 0.95, 0.0, dy=bob),
            "Spine2": pt(0.0, 1.38, 0.02, dy=bob),
            "LeftUpLeg": pt(0.11, 0.90, 0.0, dy=bob),
            "LeftLeg": pt(0.11, 0.48, 0.05),
            "LeftFoot": pt(0.11, 0.08, 0.0),
            "LeftToeBase": pt(0.11, 0.05, 0.16),
            "RightUpLeg": pt(-0.11, 0.90, -0.05, dy=bob),
            "RightLeg": pt(-0.11, 0.48, -0.02),
            "RightFoot": pt(-0.11, 0.08, -0.06),
            "RightToeBase": pt(-0.11, 0.05, 0.10),
            "LeftArm": pt(0.20, 1.42, 0.02, dy=bob),
            "LeftForeArm": pt(0.22, 1.25, 0.24 + 0.15 * jab, dy=bob),
            "LeftHand": pt(0.14, 1.38, 0.42 + 0.35 * jab, dy=bob),
            "RightArm": pt(-0.20, 1.42, -0.02, dy=bob),
            "RightForeArm": pt(-0.22, 1.22, 0.16, dy=bob),
            "RightHand": pt(-0.12, 1.38, 0.30, dy=bob),
        },
        "foot_contact": [[1.0, 1.0] for _ in range(n_frames)],
    }


def test_retarget_rgb_mocap_json_to_pobox_28_cols(tmp_path) -> None:
    cfg = _matt_cfg()
    order = cfg["joint_order"]
    lo, hi = np.asarray(cfg["lower"]), np.asarray(cfg["upper"])

    cap_path = tmp_path / "jab_test.json"
    cap_path.write_text(json.dumps(_synthetic_yup_capture()), encoding="utf-8")

    row, clipped, arch = rgbm.retarget_json_or_npz(str(cap_path), order, lo, hi)
    assert arch == "outboxer"
    assert row.ndim == 2 and row.shape[1] == 7 + len(order)
    assert row.dtype == np.float32
    assert np.all(np.isfinite(row))
    assert np.all(row[:, 7:] >= lo - 1e-5) and np.all(row[:, 7:] <= hi + 1e-5)
    assert 0.0 <= clipped <= 1.0
    # Quaternions are unit length
    qnorm = np.linalg.norm(row[:, 3:7], axis=-1)
    assert np.allclose(qnorm, 1.0, atol=1e-4)


def test_synthesize_boxing_pack_and_save_npz(tmp_path) -> None:
    clips, descs, archs, order = rgbm.synthesize_boxing_pack(MODELS, "matt")
    assert len(clips) >= 6
    assert {"slugger", "infighter", "outboxer", "swarmer"}.issubset(set(archs.values()))

    out = tmp_path / "boxing.npz"
    rgbm.save_boxing_npz(str(out), clips, descs, archs, order)
    z = np.load(str(out))
    assert float(z["fps"]) == 50.0
    assert list(z["joint_order"]) == order
    for name in clips:
        arr = z[name]
        assert arr.shape[1] == 28
        assert np.all(np.isfinite(arr))


def test_heldout_exam_runs_and_enforces_determinism(tmp_path) -> None:
    cfg = _matt_cfg()
    xml = os.path.join(MODELS, "matt_solo.xml")
    report = heldout_exam.run_heldout_exam(
        xml,
        cfg,
        policy_path=None,
        straight_s=0.6,
        strafe_s=0.5,
        shove_s=0.6,
        seeds=(9101,),
    )
    assert report["checks"]["shove_determinism"] is True
    assert report["metrics"]["determinism_max_qpos_diff"] == 0.0
    txt = heldout_exam.format_report(report)
    assert "heading_straight" in txt and "shove_determinism" in txt


def test_rgb_raw_folder_discovery_and_override(tmp_path) -> None:
    assert os.path.isdir(rgbm.RGB_RAW_DIR)
    assert os.path.isfile(os.path.join(rgbm.RGB_RAW_DIR, "README.md"))

    raw_dir = tmp_path / "rgb_raw"
    raw_dir.mkdir()
    (raw_dir / "README.md").write_text("ignore me", encoding="utf-8")
    cap = raw_dir / "trump_infight_uppercut.json"
    cap.write_text(json.dumps(_synthetic_yup_capture()), encoding="utf-8")

    found = rgbm.discover_raw_captures(str(raw_dir))
    assert found == [str(cap)]

    out_npz = tmp_path / "boxing_merged.npz"
    rgbm.main(["--input", str(raw_dir), "--starter-pack", "--models", MODELS, "--out", str(out_npz)])
    z = np.load(str(out_npz))
    assert "trump_infight_uppercut" in z.files
    assert "jab_cross_outboxer" in z.files


def test_queue_runner_applies_match_defaults_and_respects_opt_out(tmp_path) -> None:
    import queue_runner as qr

    fake_npz = tmp_path / "boxing.npz"
    fake_npz.write_bytes(b"ok")

    cmd = ["train_box.py", "--stage", "v2", "--xml", "models/v2/trump_bag.xml"]
    got = qr.apply_match_defaults(cmd, {"run": "trump_m1"}, clips_path=str(fake_npz))
    assert "--median-grad-clip" in got and "5.0" in got
    assert "--amp" in got

    # Opt-out and non-match stages stay untouched
    opt_out = qr.apply_match_defaults(cmd, {"run": "trump_m1", "defaults": False}, clips_path=str(fake_npz))
    assert opt_out == cmd
    foot = ["train_box.py", "--stage", "footwork", "--xml", "models/v2/matt_solo.xml"]
    assert qr.apply_match_defaults(foot, {"run": "matt_f1"}, clips_path=str(fake_npz)) == foot

    # Explicit median clip is preserved, not duplicated
    explicit = cmd + ["--median-grad-clip", "3.0"]
    got_exp = qr.apply_match_defaults(explicit, {"run": "trump_m2"}, clips_path=str(fake_npz))
    assert got_exp.count("--median-grad-clip") == 1 and "3.0" in got_exp
