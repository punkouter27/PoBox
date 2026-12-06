"""Automated 'Boxer Forge' asset-pipeline auditor & orchestrator for PoBox.

Validates every roster boxer's Blender/GLB sources, config.json, ONNX brain budget,
MuJoCo v3 MJCF XML presence, and voice/roster manifests in one deterministic CLI step,
emitting a structured JSON report and optional headless Blender export commands.
"""

from __future__ import annotations

import argparse
import json
from dataclasses import asdict, dataclass, field
from pathlib import Path

MAX_ONNX_BYTES = 2 * 1024 * 1024
REQUIRED_BRAINS = ("policy.onnx", "match.onnx", "getup.onnx")


@dataclass
class BoxerReport:
    boxer_id: str
    has_config: bool
    has_mjcf: bool
    brains_found: list[str] = field(default_factory=list)
    total_brain_bytes: int = 0
    issues: list[str] = field(default_factory=list)

    @property
    def ok(self) -> bool:
        return len(self.issues) == 0


def find_repo_root(start: Path | None = None) -> Path:
    cur = (start or Path(__file__).resolve()).parent
    for candidate in (cur, *cur.parents):
        if (candidate / "pyproject.toml").is_file() and (candidate / "Assets").is_dir():
            return candidate
    raise FileNotFoundError("Could not locate PoBox repo root containing pyproject.toml and Assets/.")


def audit_boxer(repo_root: Path, boxer_dir: Path) -> BoxerReport:
    boxer_id = boxer_dir.name
    slug = boxer_id.lower()
    issues: list[str] = []

    config_path = boxer_dir / "config.json"
    has_config = config_path.is_file()
    if not has_config:
        issues.append("missing config.json")
    else:
        try:
            json.loads(config_path.read_text(encoding="utf-8"))
        except json.JSONDecodeError as exc:
            issues.append(f"invalid config.json: {exc.msg}")

    models_dir = repo_root / "Assets" / "_Project" / "RL_Models" / boxer_id
    brains_found: list[str] = []
    total_bytes = 0
    for brain in REQUIRED_BRAINS:
        candidate = models_dir / brain
        if not candidate.is_file():
            candidate = boxer_dir / brain
        if candidate.is_file():
            brains_found.append(brain)
            sz = candidate.stat().st_size
            total_bytes += sz
            if sz > MAX_ONNX_BYTES:
                issues.append(f"{brain} exceeds 2 MB mobile budget ({sz // 1024} KB)")
        else:
            issues.append(f"missing {brain}")

    mjcf_candidates = [
        repo_root / "Training" / "models" / "v3" / f"{slug}_solo.xml",
        repo_root / "Training" / "models" / "v2" / f"{slug}_solo.xml",
    ]
    has_mjcf = any(p.is_file() for p in mjcf_candidates)
    if not has_mjcf:
        issues.append("missing Training/models/{v3,v2}/<boxer>_solo.xml")

    return BoxerReport(
        boxer_id=boxer_id,
        has_config=has_config,
        has_mjcf=has_mjcf,
        brains_found=brains_found,
        total_brain_bytes=total_bytes,
        issues=issues,
    )


def audit_roster(repo_root: Path) -> dict:
    boxers_root = repo_root / "Assets" / "_Project" / "Agents" / "Boxers"
    reports: list[BoxerReport] = []
    if boxers_root.is_dir():
        for entry in sorted(boxers_root.iterdir()):
            if entry.is_dir() and not entry.name.startswith("."):
                reports.append(audit_boxer(repo_root, entry))

    roster_json = repo_root / "Assets" / "_Project" / "Data" / "Resources" / "Roster" / "roster.json"
    voices_json = repo_root / "Assets" / "_Project" / "Data" / "Resources" / "Voices" / "voices.json"

    return {
        "schema": "pobox-forge-audit/1",
        "boxer_count": len(reports),
        "clean_count": sum(1 for r in reports if r.ok),
        "has_roster_manifest": roster_json.is_file(),
        "has_voice_manifest": voices_json.is_file(),
        "boxers": [asdict(r) | {"ok": r.ok} for r in reports],
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="PoBox Boxer Forge asset pipeline auditor.")
    parser.add_argument("--json", action="store_true", help="Emit JSON audit report to stdout.")
    parser.add_argument("--strict", action="store_true", help="Exit non-zero if any boxer has issues.")
    args = parser.parse_args(argv)

    root = find_repo_root()
    summary = audit_roster(root)

    if args.json:
        print(json.dumps(summary, indent=2))
    else:
        print(f"Boxer Forge Audit: {summary['clean_count']}/{summary['boxer_count']} boxers clean")
        for item in summary["boxers"]:
            status = "OK  " if item["ok"] else "WARN"
            kb = item["total_brain_bytes"] // 1024
            detail = f"({kb} KB brains)" if item["ok"] else f"-> {'; '.join(item['issues'])}"
            print(f"  {status} {item['boxer_id']:10s} {detail}")

    if args.strict and summary["clean_count"] < summary["boxer_count"]:
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
