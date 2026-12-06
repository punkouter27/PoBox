# `Training/clips/rgb_raw/` — Local RGB MoCap Drop-In Folder

Drop local **RGB MoCap (`@toyxyz3` `toyxyz_RGBMocap`)** exports here to turn real boxing/get-up videos into PoBox AMP clips (`Training/clips/boxing.npz`).

## Supported Formats
- **`.bvh`** — CMU, Mixamo, SMPL, or UE Mannequin rigs (bone names matched via `BONE_ALIASES` in `Training/tools/retarget_rgb_mocap.py`)
- **`.json` / `.npz`** — 3D world joint positions (`{"fps": 30, "up": "y"|"z", "joints": {...}, "foot_contact": [[l, r], ...]}`)
- **`.fbx`** — extracted via headless Blender (`--blender <path-to-blender>`)

## Archetype Naming Convention
Filenames automatically tag each clip's archetype for `--amp-archetype` and `motion_tracker.py --archetype`:
- `slugger`: contains `hook`, `overhand`, `heavy`, or `cross`
- `infighter`: contains `infight`, `uppercut`, `bob`, `weave`, or `body` (e.g. `trump_infight_uppercut.bvh`)
- `outboxer`: contains `jab`, `sidestep`, `backpedal`, or `circle`
- `swarmer`: contains `combo`, `flurry`, `pressure`, or `jab_cross`
- `getup`: contains `getup`, `rise`, or `standup` (e.g. `grandma_slow_getup.bvh`)

## Build `clips/boxing.npz`
```powershell
# Retarget everything in clips/rgb_raw/ (falls back to/merges with the kinematic starter pack)
uv run --no-sync python Training/amp.py prep-boxing --starter-pack

# Or replace starter clips completely with only your recordings in clips/rgb_raw/
uv run --no-sync python Training/tools/retarget_rgb_mocap.py --input Training/clips/rgb_raw --out Training/clips/boxing.npz
```
Raw files dropped here are git-ignored; only the compact retargeted `Training/clips/boxing.npz` is versioned.
