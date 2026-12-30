"""Brain provenance manifest for shipped and experimental ONNX policies.

Every ONNX file under ``Assets/_Project/RL_Models/`` is recorded in
``Assets/_Project/RL_Models/brains_manifest.json`` with its SHA-256 hash, byte size,
role, body generation, MuJoCo version, training run id, and gate status.

Usage:
    uv run --no-sync python Training/tools/brain_manifest.py --check
    uv run --no-sync python Training/tools/brain_manifest.py --check --strict-gate
    uv run --no-sync python Training/tools/brain_manifest.py --sync
    uv run --no-sync python Training/tools/brain_manifest.py --record Matt/match.onnx \\
        --run realism4_matt --gate passed --notes "5/7 exam lines, 42% landed, 55% head"
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MODELS_DIR = ROOT / "Assets" / "_Project" / "RL_Models"
MANIFEST_PATH = MODELS_DIR / "brains_manifest.json"
VALID_GATES = ("passed", "legacy", "experimental", "placeholder")
PINNED_MUJOCO = "4.1.0"

# Known metadata defaults for existing shipped roster entries when bootstrapping a manifest.
BODY_GEN_BY_BOXER = {
    "Grandma": "v2",
    "Grandpa": "v2",
    "Kim": "v3",
    "Matt": "v3",
    "Nick": "v3",
    "Sokol": "v3",
    "Maya": "v3",
    "Alan": "v3",
    "Rachel": "v3",
    "Referee": "crew",
    "Cardwalker": "crew",
    "Placeholder": "placeholder",
}


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def discover_onnx(models_dir: Path = MODELS_DIR) -> list[str]:
    found = []
    for p in sorted(models_dir.rglob("*.onnx")):
        found.append(p.relative_to(models_dir).as_posix())
    return found


def infer_meta(rel_path: str) -> tuple[str, str, str]:
    """Return (boxer, role, body_gen) from a path relative to Assets/_Project/RL_Models."""
    parts = rel_path.split("/")
    stem = Path(rel_path).stem
    if rel_path == "zero_policy.onnx":
        return "Placeholder", "placeholder", "placeholder"
    if len(parts) >= 2 and parts[0] == "Player":
        boxer = parts[1]
        role = "getup" if stem == "getup" else "player"
        return boxer, role, BODY_GEN_BY_BOXER.get(boxer, "player_v3")
    boxer = parts[0]
    if boxer in ("Referee", "Cardwalker"):
        return boxer, "crew", "crew"
    role = {"policy": "footwork", "match": "match", "getup": "getup", "player": "player"}.get(stem, stem)
    return boxer, role, BODY_GEN_BY_BOXER.get(boxer, "v3")


def _git_modified_models(root: Path = ROOT) -> set[str]:
    try:
        out = subprocess.check_output(
            ["git", "status", "--porcelain", "--", "Assets/_Project/RL_Models"],
            cwd=str(root),
            text=True,
            stderr=subprocess.DEVNULL,
        )
    except Exception:
        return set()
    dirty = set()
    prefix = "Assets/_Project/RL_Models/"
    for line in out.splitlines():
        if len(line) < 4:
            continue
        p = line[3:].strip().strip('"').replace("\\", "/")
        if p.startswith(prefix):
            dirty.add(p[len(prefix) :])
    return dirty


def load_manifest(manifest_path: Path = MANIFEST_PATH) -> dict:
    if not manifest_path.exists():
        return {"schema_version": 1, "mujoco_version": PINNED_MUJOCO, "brains": []}
    return json.loads(manifest_path.read_text(encoding="utf-8"))


def save_manifest(data: dict, manifest_path: Path = MANIFEST_PATH) -> None:
    data["brains"] = sorted(data.get("brains", []), key=lambda b: b["path"])
    manifest_path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


def sync_manifest(models_dir: Path = MODELS_DIR, manifest_path: Path = MANIFEST_PATH) -> dict:
    existing = {b["path"]: b for b in load_manifest(manifest_path).get("brains", [])}
    dirty = _git_modified_models(models_dir.parents[2]) if models_dir == MODELS_DIR else set()
    brains = []
    for rel in discover_onnx(models_dir):
        fp = models_dir / rel
        digest = sha256_file(fp)
        size = fp.stat().st_size
        boxer, role, body_gen = infer_meta(rel)
        prev = existing.get(rel)
        if prev and prev.get("sha256") == digest:
            entry = dict(prev)
            entry["size_bytes"] = size
        else:
            if role == "placeholder":
                gate, run_id, notes = "placeholder", "zero_policy", "Untrained zero-action stand-in."
            elif rel in dirty:
                gate, run_id, notes = (
                    "experimental",
                    f"uncommitted_{boxer.lower()}_{role}",
                    "Uncommitted experimental ONNX copy in working tree; fails strict release gate.",
                )
            elif body_gen == "v2":
                gate, run_id, notes = "legacy", f"v2_{boxer.lower()}_{role}", "Shipped v2 brain (pending v3 migration)."
            else:
                gate, run_id, notes = "passed", f"shipped_{boxer.lower()}_{role}", "Committed shipped brain."
            entry = {
                "path": rel,
                "boxer": boxer,
                "role": role,
                "body_gen": body_gen,
                "mujoco_version": PINNED_MUJOCO,
                "run_id": run_id,
                "gate_status": gate,
                "sha256": digest,
                "size_bytes": size,
                "notes": notes,
            }
        brains.append(entry)
    data = {"schema_version": 1, "mujoco_version": PINNED_MUJOCO, "brains": brains}
    save_manifest(data, manifest_path)
    return data


def record_brain(
    rel_path: str,
    run_id: str,
    gate_status: str,
    notes: str = "",
    mujoco_version: str = PINNED_MUJOCO,
    models_dir: Path = MODELS_DIR,
    manifest_path: Path = MANIFEST_PATH,
    body_gen: str = "",
) -> dict:
    rel = rel_path.replace("\\", "/").lstrip("/")
    prefix = "Assets/_Project/RL_Models/"
    if rel.startswith(prefix):
        rel = rel[len(prefix) :]
    if gate_status not in VALID_GATES:
        raise ValueError(f"gate_status must be one of {VALID_GATES}, got {gate_status!r}")
    fp = models_dir / rel
    if not fp.exists():
        raise FileNotFoundError(f"ONNX file not found: {fp}")
    data = load_manifest(manifest_path)
    by_path = {b["path"]: b for b in data.get("brains", [])}
    boxer, role, inferred_gen = infer_meta(rel)
    by_path[rel] = {
        "path": rel,
        "boxer": boxer,
        "role": role,
        "body_gen": body_gen or inferred_gen,
        "mujoco_version": mujoco_version,
        "run_id": run_id,
        "gate_status": gate_status,
        "sha256": sha256_file(fp),
        "size_bytes": fp.stat().st_size,
        "notes": notes,
    }
    data["brains"] = list(by_path.values())
    save_manifest(data, manifest_path)
    return by_path[rel]


def verify_manifest(
    models_dir: Path = MODELS_DIR,
    manifest_path: Path = MANIFEST_PATH,
    strict_gate: bool = False,
) -> list[str]:
    """Return a list of validation errors (empty list = valid)."""
    errors: list[str] = []
    if not manifest_path.exists():
        return [f"Missing manifest: {manifest_path}"]
    data = load_manifest(manifest_path)
    entries = data.get("brains", [])
    by_path: dict[str, dict] = {}
    for entry in entries:
        p = entry.get("path", "")
        if not p:
            errors.append("Manifest entry missing path")
            continue
        if p in by_path:
            errors.append(f"Duplicate manifest entry: {p}")
        by_path[p] = entry

    disk = set(discover_onnx(models_dir))
    for missing in sorted(disk - set(by_path)):
        errors.append(f"ONNX file missing from brains_manifest.json: {missing}")
    for extra in sorted(set(by_path) - disk):
        errors.append(f"Manifest entry missing on disk: {extra}")

    for rel in sorted(disk & set(by_path)):
        entry = by_path[rel]
        fp = models_dir / rel
        actual_sha = sha256_file(fp)
        actual_size = fp.stat().st_size
        if entry.get("sha256") != actual_sha:
            errors.append(
                f"SHA-256 mismatch for {rel}: manifest has {entry.get('sha256', '')[:12]}, disk has {actual_sha[:12]}"
            )
        if int(entry.get("size_bytes", -1)) != actual_size:
            errors.append(f"Size mismatch for {rel}: manifest has {entry.get('size_bytes')}, disk has {actual_size}")
        gate = entry.get("gate_status", "")
        if gate not in VALID_GATES:
            errors.append(f"Invalid gate_status {gate!r} for {rel}")
        elif strict_gate and gate == "experimental":
            errors.append(f"Strict gate failed: {rel} is marked experimental (run_id={entry.get('run_id')})")
        if not entry.get("run_id"):
            errors.append(f"Missing run_id for {rel}")
    return errors


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Manage and verify Assets/_Project/RL_Models/brains_manifest.json.")
    ap.add_argument("--sync", action="store_true", help="Create or update manifest entries for all ONNX files.")
    ap.add_argument("--check", action="store_true", help="Verify every ONNX file against brains_manifest.json.")
    ap.add_argument("--strict-gate", action="store_true", help="Fail --check if any brain is marked experimental.")
    ap.add_argument(
        "--record", type=str, default="", help="Update one ONNX entry (relative to Assets/_Project/RL_Models)."
    )
    ap.add_argument("--run", type=str, default="", help="Training run id for --record.")
    ap.add_argument("--gate", type=str, default="passed", choices=VALID_GATES, help="Gate status for --record.")
    ap.add_argument("--body-gen", type=str, default="", help="Optional body_gen override for --record (e.g. v3).")
    ap.add_argument("--notes", type=str, default="", help="Notes for --record.")
    args = ap.parse_args(argv)

    if args.sync:
        data = sync_manifest()
        exp = sum(1 for b in data["brains"] if b["gate_status"] == "experimental")
        print(f"Synced {len(data['brains'])} brains ({exp} experimental) -> {os.path.relpath(MANIFEST_PATH, ROOT)}")
        return 0
    if args.record:
        if not args.run:
            ap.error("--record requires --run")
        entry = record_brain(args.record, args.run, args.gate, args.notes, body_gen=args.body_gen)
        print(f"Recorded {entry['path']} ({entry['gate_status']}, sha256={entry['sha256'][:12]})")
        return 0
    if args.check or not (args.sync or args.record):
        errs = verify_manifest(strict_gate=args.strict_gate)
        if errs:
            for e in errs:
                print(f"ERROR: {e}", file=sys.stderr)
            return 1
        data = load_manifest()
        exp = sum(1 for b in data["brains"] if b["gate_status"] == "experimental")
        print(f"OK: {len(data['brains'])} brains verified ({exp} experimental).")
        return 0
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
