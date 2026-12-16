"""AccuRig FBX -> game GLB, headless:  blender -b --factory-startup -P fbx_to_glb.py -- IN.fbx OUT.glb NAME [HEIGHT_M] [TEX_PX]

* the armature's 0.01 import scale is applied, then the figure is scaled so the crown is HEIGHT_M (0 keeps file units)
  with the feet on z = 0;
* ik_* helper bones (no skin weights) are deleted;
* shape keys: only the mouth shapes LipSync looks for are kept (V_Tight-O renamed V_Tight_O, the name it knows);
* textures are scaled to TEX_PX (default 2048); the unconnected metallic map is dropped;
* mesh SK_<Name>, material M_<Name>; GLB with skin + kept shape keys, no animation.
"""

import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1 :]
src, out, name = argv[0], argv[1], argv[2]
height = float(argv[3]) if len(argv) > 3 else 0.0
tex_px = int(argv[4]) if len(argv) > 4 else 2048
KEEP_KEYS = {"V_Open": "V_Open", "V_Wide": "V_Wide", "V_Tight-O": "V_Tight_O", "Jaw_Open": "Jaw_Open"}

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
assert len(meshes) == 1, [m.name for m in meshes]
mesh = meshes[0]

# shape keys first (transform_apply carries the kept ones along)
kb = mesh.data.shape_keys.key_blocks if mesh.data.shape_keys else []
for k in list(kb)[::-1]:
    if k.name == "Basis" or k is mesh.data.shape_keys.reference_key:
        continue
    if k.name in KEEP_KEYS:
        k.name = KEEP_KEYS[k.name]
        k.value = 0.0
    else:
        mesh.shape_key_remove(k)

# ik helper bones
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode="EDIT")
eb = arm.data.edit_bones
for b in [b for b in eb if b.name.startswith("ik_")]:
    eb.remove(b)
bpy.ops.object.mode_set(mode="OBJECT")

# apply the import scale, then scale to height with the feet on the floor
for o in bpy.data.objects:
    o.select_set(o in (arm, mesh))
bpy.context.view_layer.objects.active = arm
bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
dg = bpy.context.evaluated_depsgraph_get()
zs = [(mesh.matrix_world @ v.co).z for v in mesh.data.vertices]
lo, hi = min(zs), max(zs)
s = height / (hi - lo) if height > 0 else 1.0
arm.scale = (s, s, s)
arm.location.z = -lo * s
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

mesh.name = mesh.data.name = f"SK_{name}"
arm.name = f"{name}_Armature"
mat = mesh.data.materials[0]
mat.name = f"M_{name}"
for img in list(bpy.data.images):
    if img.name.endswith("_Metallic") and img.users <= 1:
        bpy.data.images.remove(img)
        continue
    if max(img.size) > tex_px:
        img.scale(tex_px, tex_px)
    img.name = f"T_{name}_{img.name.split('_')[-1]}"

zs = [(mesh.matrix_world @ v.co).z for v in mesh.data.vertices]
print(
    f"HEIGHT {max(zs) - min(zs):.4f} floor {min(zs):.4f} bones {len(arm.data.bones)} keys {[k.name for k in mesh.data.shape_keys.key_blocks]}"
)

bpy.ops.export_scene.gltf(
    filepath=out,
    export_format="GLB",
    use_selection=False,
    export_skins=True,
    export_morph=True,
    export_morph_normal=False,
    export_animations=False,
    export_yup=True,
    export_apply=False,
    export_image_format="AUTO",
)
print("WROTE", out)
