"""Alan's Unity-humanoid FBX -> the game's GLB, headless:

    blender -b --factory-startup -P fbx_to_glb.py -- IN.fbx OUT.glb [HEAD_RATIO]

The source (the owner's `Alan_Unity_Tpose.fbx`) is a Unity humanoid skeleton (42 bones: Hips, Spine, Chest, UpperChest,
...), already in metres (1.745 m, feet on z = 0), in two meshes: the suit body (3.4k vertices) and a scanned head
(164k vertices, skinned to Head only, shape keys jawOpen and smile). What this does:

* the head is welded along its UV seams (the scan comes split on every one, which Decimate will not collapse across)
  and decimated to HEAD_RATIO of its faces (default 0.1: 164k -> about 10k vertices, which a phone and WebGL carry).
  A decimated mesh cannot keep shape keys, so each kept key is carried over: every kept vertex takes the offsets of
  its 4 nearest full-head vertices;
* jawOpen is renamed Jaw_Open, the name LipSync opens the mouth with; smile is kept as Smile;
* the body and the head are joined into one skinned mesh SK_Alan (materials M_Alan_<part>), as the roster's other
  meshes are; textures stay as they are (2048 head, 256 tie);
* GLB with skin and shape keys, no animation (the walk FBX beside it is not used: the boxers are pure RL).
"""

import sys

import bpy
from mathutils import Vector
from mathutils.kdtree import KDTree

argv = sys.argv[sys.argv.index("--") + 1 :]
src, out = argv[0], argv[1]
ratio = float(argv[2]) if len(argv) > 2 else 0.1
KEEP = {"jawOpen": "Jaw_Open", "smile": "Smile"}

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
body = bpy.data.objects["Alan_Body"]
full = bpy.data.objects["Alan_Head"]


def select_only(*objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


# The decimated copy: no shape keys (so the modifier can be applied), the same skin weights and materials. The scan
# comes split along every UV seam (82k open edges), which Decimate will not collapse across: weld it first (UVs live
# on the face corners, so they survive the weld).
select_only(full)
bpy.ops.object.duplicate()
head = bpy.context.active_object
head.name = "Alan_Head_Low"
select_only(head)
bpy.ops.object.shape_key_remove(all=True)
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.remove_doubles(threshold=1e-6)
bpy.ops.object.mode_set(mode="OBJECT")
dec = head.modifiers.new("decimate", "DECIMATE")
dec.ratio = ratio
# The armature modifier comes first on an imported mesh: apply only the decimation.
bpy.ops.object.modifier_move_to_index(modifier="decimate", index=0)
bpy.ops.object.modifier_apply(modifier="decimate")
print(f"head: {len(full.data.vertices)} -> {len(head.data.vertices)} vertices")

# The shape keys, carried from the full head: each kept vertex takes the inverse-distance mix of the offsets of its
# 4 nearest full-head vertices at rest (Decimate's collapse keeps vertices on the surface, so they sit close).
keys = full.data.shape_keys.key_blocks
tree = KDTree(len(full.data.vertices))
for i, v in enumerate(keys[0].data):
    tree.insert(v.co, i)
tree.balance()
near = []
for v in head.data.vertices:
    hits = tree.find_n(v.co, 4)
    w = [1.0 / max(d, 1e-6) for _, _, d in hits]
    near.append([(i, x / sum(w)) for (_, i, _), x in zip(hits, w)])
head.shape_key_add(name="Basis", from_mix=False)
for old, new in KEEP.items():
    if old not in keys:
        continue
    src_k, rest = keys[old].data, keys[0].data
    k = head.shape_key_add(name=new, from_mix=False)
    for v, mix in zip(k.data, near):
        off = sum(((src_k[i].co - rest[i].co) * w for i, w in mix), Vector())
        v.co = v.co + off
    print(f"shape key {old} -> {new}")
bpy.data.objects.remove(full, do_unlink=True)

# One mesh, as the game's other boxers.
select_only(body, head)
bpy.ops.object.join()
mesh = bpy.context.active_object
mesh.name = mesh.data.name = "SK_Alan"
for m in mesh.data.materials:
    if m is None:
        continue
    part = m.name.replace("Mat_", "").split("|")[0].strip().replace(" ", "")
    m.name = "M_Alan_" + ("Head" if part.startswith("Coarse") else part)
zs = [(mesh.matrix_world @ v.co).z for v in mesh.data.vertices]
kb = mesh.data.shape_keys.key_blocks
for k in kb[1:]:
    d = max((a.co - b.co).length for a, b in zip(k.data, kb[0].data))
    print(f"key {k.name}: moves up to {d * 100:.2f} cm")
print(
    f"SK_Alan: {len(mesh.data.vertices)} vertices, {min(zs):.3f} to {max(zs):.3f} m, "
    f"keys {[k.name for k in mesh.data.shape_keys.key_blocks] if mesh.data.shape_keys else []}, "
    f"materials {[m.name for m in mesh.data.materials if m]}"
)

select_only(mesh, arm)
bpy.ops.export_scene.gltf(
    filepath=out,
    export_format="GLB",
    use_selection=True,
    export_skins=True,
    export_morph=True,
    export_animations=False,
    export_apply=False,
)
print("wrote", out)
