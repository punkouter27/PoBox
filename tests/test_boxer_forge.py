"""Tests for scripts/boxer_forge.py automated Boxer Forge roster auditor."""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

from scripts import boxer_forge


def test_find_repo_root_and_audit_roster():
    root = boxer_forge.find_repo_root()
    summary = boxer_forge.audit_roster(root)

    assert summary["schema"] == "pobox-forge-audit/1"
    assert summary["boxer_count"] == 8
    assert summary["has_roster_manifest"] is True
    assert summary["has_voice_manifest"] is True

    by_id = {b["boxer_id"]: b for b in summary["boxers"]}
    for name in ("Matt", "Zombie", "Nick", "Trump", "Grandma", "Grandpa", "Kim", "Sokol"):
        assert name in by_id
        assert by_id[name]["has_config"] is True
        assert by_id[name]["has_mjcf"] is True
        assert len(by_id[name]["brains_found"]) == 3


def test_boxer_forge_cli_json_output():
    root = boxer_forge.find_repo_root()
    proc = subprocess.run(
        [sys.executable, str(Path(root) / "scripts" / "boxer_forge.py"), "--json"],
        capture_output=True,
        text=True,
        check=True,
    )
    payload = json.loads(proc.stdout)
    assert payload["boxer_count"] == 8
    assert payload["clean_count"] == 8
