# Alan (2026-12-16): Unity-humanoid FBX to the game's GLB

Source: the owner's `Alan_Unity_Tpose.fbx` (REFS/unity on the owner's drive). It is already rigged (Unity humanoid,
42 bones) and in metres (1.745 m). Two meshes: the suit body (3.4k vertices) and a scanned head (164k vertices,
skinned to Head, shape keys jawOpen and smile). `Alan_Unity_Walk.fbx` beside it is an animation and is not used:
the boxers are trained by pure RL.

    blender -b --factory-startup -P fbx_to_glb.py -- Alan_Unity_Tpose.fbx SK_Alan.glb 0.1

What the script does (headless, Blender 5.2):
- welds the head along its UV seams, then decimates it to 10% of its faces (164k -> 10k vertices). Unwelded, Decimate
  stops at 55k: every seam is an open edge it keeps;
- carries jawOpen (renamed `Jaw_Open`, the key LipSync opens) and smile (`Smile`) to the decimated head. Each kept
  vertex takes the offsets of its 4 nearest full-head vertices;
- joins body and head into one skinned mesh `SK_Alan` (materials `M_Alan_<part>`); exports GLB with skin and shape keys.

Then `scripts/compress_assets.py`'s `compress_glb(max_dim=2048)` (head albedo to JPEG: 4.1 MB -> 2.7 MB), and
`Training/tools/new_boxer.py alan ... --height 1.745 --mass 88 --bone-map rigs/alan_bone_map.json`.
