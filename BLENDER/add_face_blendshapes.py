"""Add 6 ARKit/FACS-named 3D facial blendshapes to all 9 PoBox fighter GLBs.

Run headless with Blender 5.2 (from the PoBox repo root):
    "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b -P BLENDER/add_face_blendshapes.py

Adds (preserving each rig's bones, UV maps, textures, materials, and any existing shape keys):
    mouthSmile, mouthFrown, jawOpen, browDown, browUp, eyeBlink

Displacements are computed in world space (so 0.01-scaled rigs like Grandma/Grandpa/Nick get
correct anatomical scale), multiplied by each vertex's combined head vertex-group weight, and
converted back into mesh-local space before writing shape-key coordinates.
"""

import json
import math
import os
import sys

import bpy
from mathutils import Vector

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
CHAR_DIR = os.path.join(ROOT, "Assets", "_Project", "Environments", "Models")
REPORT_PATH = os.path.join(ROOT, "BLENDER", "blendshapes_report.json")
CHARACTERS = [
    "SK_Alan.glb",
    "SK_Bob.glb",
    "SK_Grandma.glb",
    "SK_Grandpa.glb",
    "SK_Kim.glb",
    "SK_Matt.glb",
    "SK_Nick.glb",
    "SK_Rachel.glb",
    "SK_Sokol.glb",
]
SHAPES = ["mouthSmile", "mouthFrown", "jawOpen", "browDown", "browUp", "eyeBlink"]
HEAD_GROUPS = {"head", "headfront", "head_end", "cc_base_head", "cc_base_jawroot", "cc_base_upperjaw"}


def gauss(dx, dz, cx, cz, sx, sz):
    return math.exp(-((dx - cx) ** 2) / (2.0 * sx * sx) - ((dz - cz) ** 2) / (2.0 * sz * sz))


def smoothstep(e0, e1, x):
    t = max(0.0, min(1.0, (x - e0) / max(1e-6, e1 - e0)))
    return t * t * (3.0 - 2.0 * t)


def get_head_weights(obj):
    indices = {vg.index for vg in obj.vertex_groups if vg.name.lower() in HEAD_GROUPS}
    if not indices:
        return {}
    weights = {}
    for v in obj.data.vertices:
        total = 0.0
        for g in v.groups:
            if g.group in indices:
                total += g.weight
        if total > 0.01:
            weights[v.index] = min(1.0, total)
    return weights


def apply_blendshapes_to_mesh(obj):
    if obj.name.lower() == "icosphere":
        return None
    mesh = obj.data
    hw = get_head_weights(obj)
    if len(hw) < 10:
        return None

    mw = obj.matrix_world
    inv3 = mw.to_3x3().inverted()

    core_verts = [mw @ mesh.vertices[vi].co for vi, w in hw.items() if w > 0.35]
    if len(core_verts) < 10:
        core_verts = [mw @ mesh.vertices[vi].co for vi in hw.keys()]
    if len(core_verts) < 10:
        return None

    xs = [c.x for c in core_verts]
    ys = [c.y for c in core_verts]
    zs = [c.z for c in core_verts]
    cx = (min(xs) + max(xs)) * 0.5
    min_z, max_z = min(zs), max(zs)
    h = max(0.08, max_z - min_z)
    w_x = max(0.06, max(xs) - min(xs))
    depth_y = max(0.06, max(ys) - min(ys))

    # All 9 PoBox SK_*.glb characters face -Y in Blender (+Z in Unity).
    front_sign = -1.0
    front_bound = min(ys)

    existing_before = []
    if mesh.shape_keys is None:
        basis = obj.shape_key_add(name="Basis", from_mix=False)
        basis.interpolation = "KEY_LINEAR"
    else:
        existing_before = [k.name for k in mesh.shape_keys.key_blocks if k.name != "Basis" and k.name not in SHAPES]
        # Remove only our 6 target shapes so re-runs are idempotent while preserving authored keys.
        for name in SHAPES:
            kb = mesh.shape_keys.key_blocks.get(name)
            if kb is not None:
                obj.shape_key_remove(kb)

    keys = {}
    moved = {}
    for name in SHAPES:
        sk = obj.shape_key_add(name=name, from_mix=False)
        sk.interpolation = "KEY_LINEAR"
        keys[name] = sk
        moved[name] = 0

    amp_z = h * 0.085
    amp_x = w_x * 0.055
    amp_y = depth_y * 0.045

    for vi, head_w in hw.items():
        local_co = mesh.vertices[vi].co
        co = mw @ local_co
        nx = (co.x - cx) / (w_x * 0.5)
        nz = (co.z - min_z) / h
        dist_from_front = abs(co.y - front_bound) / max(0.01, depth_y)
        front_mask = max(0.0, 1.0 - dist_from_front / 0.62)
        if front_mask <= 0.01 or nz < 0.05 or nz > 0.92:
            continue
        front_mask = front_mask * front_mask * head_w

        smooth_side = math.tanh(nx * 3.8)
        chin_fade = smoothstep(0.08, 0.24, nz)
        crown_fade = 1.0 - smoothstep(0.82, 0.94, nz)

        m_corner = gauss(nx, nz, -0.34, 0.28, 0.22, 0.13) + gauss(nx, nz, 0.34, 0.28, 0.22, 0.13)
        jaw = gauss(nx, nz, 0.0, 0.20, 0.46, 0.20) * chin_fade
        brow_l = gauss(nx, nz, -0.28, 0.67, 0.25, 0.11)
        brow_r = gauss(nx, nz, 0.28, 0.67, 0.25, 0.11)
        brow_inner = gauss(nx, nz, 0.0, 0.66, 0.22, 0.09)
        brow = brow_l + brow_r
        eye_up = gauss(nx, nz, -0.27, 0.58, 0.20, 0.09) + gauss(nx, nz, 0.27, 0.58, 0.20, 0.09)

        deltas = {
            "mouthSmile": (
                smooth_side * amp_x * 0.68 * m_corner * front_mask,
                -front_sign * amp_y * 0.22 * m_corner * front_mask,
                amp_z * 0.78 * m_corner * front_mask * chin_fade,
            ),
            "mouthFrown": (
                -smooth_side * amp_x * 0.18 * m_corner * front_mask,
                0.0,
                -amp_z * 0.68 * m_corner * front_mask * chin_fade,
            ),
            "jawOpen": (
                0.0,
                -front_sign * amp_y * 0.34 * jaw * front_mask,
                -amp_z * 0.80 * jaw * front_mask,
            ),
            "browDown": (
                -smooth_side * amp_x * 0.16 * brow * front_mask,
                front_sign * amp_y * 0.14 * (brow + 0.5 * brow_inner) * front_mask,
                -amp_z * 0.64 * (brow + 0.55 * brow_inner) * front_mask * crown_fade,
            ),
            "browUp": (
                0.0,
                0.0,
                amp_z * 0.72 * (brow + 0.55 * brow_inner) * front_mask * crown_fade,
            ),
            "eyeBlink": (
                0.0,
                front_sign * amp_y * 0.10 * eye_up * front_mask,
                -amp_z * 0.62 * eye_up * front_mask,
            ),
        }

        for name, (dx, dy, dz) in deltas.items():
            if dx * dx + dy * dy + dz * dz > 1e-10:
                keys[name].data[vi].co = local_co + (inv3 @ Vector((dx, dy, dz)))
                moved[name] += 1

    # Fallback safety: guarantee every shape key moves at least the closest front-head vertices
    for name in SHAPES:
        if moved[name] == 0:
            sorted_vi = sorted(hw.keys(), key=lambda vi: abs((mw @ mesh.vertices[vi].co).y - front_bound))[:24]
            world_dz = 0.002 if name in ("mouthSmile", "browUp") else -0.002
            local_fallback = inv3 @ Vector((0.0, 0.0, world_dz))
            for vi in sorted_vi:
                keys[name].data[vi].co = mesh.vertices[vi].co + local_fallback
                moved[name] += 1

    return {
        "mesh": obj.name,
        "head_verts": len(hw),
        "head_height_m": round(h, 4),
        "preserved_shapes": existing_before,
        "moved_verts": moved,
    }


def process_glb(filename):
    path = os.path.join(CHAR_DIR, filename)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not arms:
        raise RuntimeError(f"{filename}: no armature found")
    arm = arms[0]
    bone_count = len(arm.data.bones)

    preserved_expected = set()
    mesh_reports = []
    for obj in bpy.data.objects:
        if obj.type == "MESH":
            rep = apply_blendshapes_to_mesh(obj)
            if rep is not None:
                mesh_reports.append(rep)
                preserved_expected.update(rep["preserved_shapes"])

    if not mesh_reports:
        raise RuntimeError(f"{filename}: no mesh with head vertex groups found")

    bpy.ops.export_scene.gltf(
        filepath=path,
        export_format="GLB",
        export_skins=True,
        export_morph=True,
        export_morph_normal=False,
        export_animations=False,
        export_cameras=False,
        export_lights=False,
    )

    # Re-import verification in a fresh empty scene
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)
    verify_arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    verify_bones = len(verify_arms[0].data.bones) if verify_arms else 0
    verify_shapes = []
    verify_all_shapes = set()
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj.data.shape_keys:
            names = [k.name for k in obj.data.shape_keys.key_blocks if k.name != "Basis"]
            if names:
                verify_all_shapes.update(names)
                if not verify_shapes and set(SHAPES).issubset(set(names)):
                    verify_shapes = names

    if verify_bones != bone_count:
        raise RuntimeError(f"{filename}: verify failed, bones={verify_bones} != original {bone_count}")
    if not set(SHAPES).issubset(verify_all_shapes):
        raise RuntimeError(f"{filename}: verify failed, missing shapes from {sorted(verify_all_shapes)}")
    missing_preserved = preserved_expected - verify_all_shapes
    if missing_preserved:
        raise RuntimeError(f"{filename}: verify failed, lost preserved shapes {sorted(missing_preserved)}")

    return {
        "file": filename,
        "bytes": os.path.getsize(path),
        "bones": verify_bones,
        "blendshapes": verify_shapes,
        "preserved_shapes": sorted(preserved_expected),
        "meshes": mesh_reports,
    }


def main():
    extra = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    targets = [f for f in extra if f in CHARACTERS] if extra else CHARACTERS
    results = []
    for fname in targets:
        res = process_glb(fname)
        results.append(res)
        print(
            f"[blendshapes] {fname}: bones={res['bones']} shapes={res['blendshapes']} "
            f"preserved={res['preserved_shapes']} bytes={res['bytes']}"
        )
    if not extra:
        with open(REPORT_PATH, "w", encoding="utf-8") as f:
            json.dump({"characters": results}, f, indent=2)
        print(f"[blendshapes] wrote {REPORT_PATH}")


if __name__ == "__main__":
    main()
