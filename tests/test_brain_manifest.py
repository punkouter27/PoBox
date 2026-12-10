"""Tests for Training/tools/brain_manifest.py and Assets/_Project/RL_Models/brains_manifest.json."""

from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "Training" / "tools"))

import brain_manifest as bm  # noqa: E402


def test_repo_brains_manifest_matches_disk() -> None:
    errs = bm.verify_manifest()
    assert errs == [], f"Brain manifest validation failed: {errs}"


def test_brain_manifest_detects_silent_overwrite_and_strict_gate(tmp_path: Path) -> None:
    models = tmp_path / "RL_Models"
    (models / "Matt").mkdir(parents=True)
    onnx = models / "Matt" / "match.onnx"
    onnx.write_bytes(b"shipped-weights-v1")
    manifest = models / "brains_manifest.json"

    bm.sync_manifest(models_dir=models, manifest_path=manifest)
    assert bm.verify_manifest(models_dir=models, manifest_path=manifest, strict_gate=True) == []

    # Silent overwrite without recording must fail verification immediately.
    onnx.write_bytes(b"overwritten-experimental-weights")
    errs = bm.verify_manifest(models_dir=models, manifest_path=manifest)
    assert any("SHA-256 mismatch" in e for e in errs)

    # Recording as experimental passes standard check but fails strict release gate.
    bm.record_brain(
        "Matt/match.onnx", run_id="exp_matt", gate_status="experimental", models_dir=models, manifest_path=manifest
    )
    assert bm.verify_manifest(models_dir=models, manifest_path=manifest, strict_gate=False) == []
    strict_errs = bm.verify_manifest(models_dir=models, manifest_path=manifest, strict_gate=True)
    assert any("Strict gate failed" in e for e in strict_errs)
