# AGENTS.md — PoBox

Physics-driven Unity boxing broadcast (`Unity 6000.6.9f1`, URP 17.6, Cinemachine, UI Toolkit, Sentis, embedded MuJoCo `4.1.0`, no PhysX in fights). RL training runs in `Training/` with Python + MuJoCo Warp (no ML-Agents).

## Core rules

- **Unity app — do NOT use UNITE or `PoPunkouterSoftware`** (owner rule): Unreal apps use UNITE; Unity apps keep `Training/`. Never adopt UNITE contracts, sidecars, `unite_train.py`, or `PoPunkouterSoftware` queues.
- **Pure RL training only:** Never use mocap imitation, text-to-motion generators, or `--amp` / ADD discriminators. Train purely from MuJoCo physics, biomechanical/task rewards, curricula, and self-play.
- **Shipped brains keep running:** never reorder observations so an old brain fits a new loader.
- **GPU & Unity hygiene:** one GPU job at a time (no GPU training without owner approval); one Unity instance per project; never edit `.unity` files on disk while open in the editor.
- **Git hygiene:** `master` only; never commit build outputs (`Builds/`, `Library/`, `Temp/`, `Training/checkpoints/`, `Training/logs/`) or absolute local paths.
- **Agent rules:** run only tests related to changed code — never ALL tests. Always ask 3 follow-up questions. Any answer >100 words must include a simple TL;DR ≤20 words.

## Quick verification

```powershell
uv run --no-sync ruff check .
uv run --no-sync ruff format --check .
uv run --no-sync pytest -m "not train"
```

- **Unity tests:** `Unity.exe -batchmode -nographics -projectPath . -runTests -testPlatform EditMode -testResults <xml>` (PlayMode: `-force-d3d11`, no `-nographics`, `-assemblyNames PoBox.Tests`).
- **WebGL & `/diag`:** `pwsh -File scripts/publish_webgl.ps1` (deploys via `.github/workflows/webgl.yml` to Azure SWA `pobox`).

## Docs

- `docs/AGENTS_REFERENCE.md`, `docs/README.md`, `docs/tasks.md`, `docs/rl_optimization_log.md`.
