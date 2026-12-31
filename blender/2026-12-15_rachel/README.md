# Rachel (2026-12-15): AccuRig FBX to the game's GLB

Source: the owner's `RIGGED_ACCURIG_Rachel.fbx` (REFS folder on the owner's drive; AccuRig's Unreal skeleton, 118 bones,
92 CC facial/viseme shape keys, 4K textures). Rigged by AccuRig, not here: its weights are used as they are.

    blender -b --factory-startup -P fbx_to_glb.py -- RIGGED_ACCURIG_Rachel.fbx SK_Rachel.glb Rachel 1.65 2048

What the script does (headless, Blender 5.2):
- deletes the unweighted `ik_*` helper bones (111 bones are left; the arm and leg skin sits on AccuRig's twist bones,
  which `glb_to_rig.fit_radii` counts with their parent limb);
- keeps four mouth shapes for `LipSync`: `Jaw_Open`, `V_Wide`, `V_Tight-O` (renamed `V_Tight_O`), `V_Open`;
- applies the 0.01 import scale and scales the figure to 1.65 m (the file is 1.10 units tall), feet on z = 0;
- scales the textures to 2048 and drops the unconnected metallic map; mesh `SK_Rachel`, material `M_Rachel`.

Then `scripts/compress_assets.py`'s `compress_glb(max_dim=2048)` (albedo to JPEG: 11.5 MB -> 6.7 MB), and
`Training/tools/new_boxer.py rachel ... --bone-map rigs/rachel_bone_map.json` (waist = `spine_03`; see the roster's note).
