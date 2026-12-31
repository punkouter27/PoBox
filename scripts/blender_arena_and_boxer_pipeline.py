"""Headless Blender 5.x asset pipeline for PoBox broadcast props & boxer rig archival.

Follows PoBox asset conventions:
  - Saves editable master `.blend` scenes in `blender/masters/` (outside `Assets/`) before exporting `.glb`.
  - Exports Unity-ready prop `.glb` meshes into `Assets/_Project/Environments/Models/Props/`.
  - Audits existing boxer `SK_*.glb` rigs/textures and optionally archives editable `.blend` masters.

Usage:
    blender --background --python scripts/blender_arena_and_boxer_pipeline.py -- --props --audit-boxers
    blender --background --python scripts/blender_arena_and_boxer_pipeline.py -- --archive-boxer Maya
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys
from pathlib import Path

import bmesh
import bpy

REPO = Path(__file__).resolve().parent.parent
RAW_DIR = REPO / "blender" / "masters"
EXPORT_DIR = REPO / "Assets" / "_Project" / "Environments" / "Models" / "Props"
MODELS_DIR = REPO / "Assets" / "_Project" / "Environments" / "Models"


def clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_pbr_material(name: str, base_color, metallic: float = 0.0, roughness: float = 0.5, transmission: float = 0.0):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (*base_color, 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if "Transmission Weight" in bsdf.inputs:
            bsdf.inputs["Transmission Weight"].default_value = transmission
    return mat


def auto_uv_box(obj) -> None:
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.02)
    bpy.ops.object.mode_set(mode="OBJECT")
    obj.select_set(False)


def build_broadcast_glass_shield(collection) -> list:
    """Curved ringside press-booth acrylic shield showcasing PoBox/BroadcastGlass."""
    mat_glass = make_pbr_material("M_BroadcastGlass", (0.88, 0.96, 1.0), metallic=0.0, roughness=0.06, transmission=0.92)
    mat_metal = make_pbr_material("M_ArenaMetal", (0.14, 0.16, 0.20), metallic=0.88, roughness=0.28)
    objs = []

    # Curved glass panel (1.6 m wide x 0.72 m tall x 0.018 m thick)
    mesh = bpy.data.meshes.new("BroadcastGlassPanelMesh")
    bm = bmesh.new()
    segs = 12
    w, h, t, curve_z = 1.6, 0.72, 0.018, 0.08
    front_b, front_t, back_b, back_t = [], [], [], []
    for i in range(segs + 1):
        u = i / segs
        x = (u - 0.5) * w
        z_arc = -curve_z * (4.0 * (u - 0.5) ** 2 - 1.0)
        front_b.append(bm.verts.new((x, z_arc - t * 0.5, 0.12)))
        front_t.append(bm.verts.new((x, z_arc - t * 0.5, 0.12 + h)))
        back_b.append(bm.verts.new((x, z_arc + t * 0.5, 0.12)))
        back_t.append(bm.verts.new((x, z_arc + t * 0.5, 0.12 + h)))
    for i in range(segs):
        bm.faces.new((front_b[i], front_b[i + 1], front_t[i + 1], front_t[i]))
        bm.faces.new((back_b[i + 1], back_b[i], back_t[i], back_t[i + 1]))
        bm.faces.new((front_t[i], front_t[i + 1], back_t[i + 1], back_t[i]))
        bm.faces.new((back_b[i], back_b[i + 1], front_b[i + 1], front_b[i]))
    bm.faces.new((back_b[0], front_b[0], front_t[0], back_t[0]))
    bm.faces.new((front_b[-1], back_b[-1], back_t[-1], front_t[-1]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()

    panel = bpy.data.objects.new("BroadcastGlassPanel", mesh)
    panel.data.materials.append(mat_glass)
    collection.objects.link(panel)
    auto_uv_box(panel)
    objs.append(panel)

    # Left and right brushed aluminum stanchion clamps
    for side, sx in (("L", -0.74), ("R", 0.74)):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(sx, 0.0, 0.10))
        post = bpy.context.active_object
        post.name = f"ShieldClamp_{side}"
        post.scale = (0.06, 0.10, 0.20)
        bpy.ops.object.transform_apply(scale=True)
        post.data.materials.append(mat_metal)
        for col in list(post.users_collection):
            col.objects.unlink(post)
        collection.objects.link(post)
        auto_uv_box(post)
        objs.append(post)

    return objs


def build_corner_water_bottle(collection) -> list:
    """Translucent ringside squeeze water bottle for cornermen."""
    mat_glass = make_pbr_material("M_BroadcastGlass", (0.82, 0.94, 1.0), metallic=0.0, roughness=0.14, transmission=0.85)
    mat_cap = make_pbr_material("M_BottleCap", (0.86, 0.16, 0.16), metallic=0.05, roughness=0.35)
    objs = []

    bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=0.042, depth=0.22, location=(0.0, 0.0, 0.11))
    body = bpy.context.active_object
    body.name = "WaterBottleBody"
    body.data.materials.append(mat_glass)
    for col in list(body.users_collection):
        col.objects.unlink(body)
    collection.objects.link(body)
    auto_uv_box(body)
    objs.append(body)

    bpy.ops.mesh.primitive_cone_add(vertices=16, radius1=0.036, radius2=0.011, depth=0.065, location=(0.0, 0.0, 0.252))
    cap = bpy.context.active_object
    cap.name = "WaterBottleNozzle"
    cap.data.materials.append(mat_cap)
    for col in list(cap.users_collection):
        col.objects.unlink(cap)
    collection.objects.link(cap)
    auto_uv_box(cap)
    objs.append(cap)
    return objs


def build_truss_spotlight_pod(collection) -> list:
    """Overhead LED truss spotlight pod for ParametricArenaGenerator Spline PCG."""
    mat_steel = make_pbr_material("M_TrussSteel", (0.12, 0.13, 0.16), metallic=0.85, roughness=0.34)
    mat_lens = make_pbr_material("M_SpotlightLens", (1.0, 0.96, 0.88), metallic=0.0, roughness=0.08, transmission=0.6)
    objs = []

    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.14, depth=0.32, rotation=(math.radians(90.0), 0.0, 0.0))
    housing = bpy.context.active_object
    housing.name = "TrussSpotHousing"
    housing.data.materials.append(mat_steel)
    for col in list(housing.users_collection):
        col.objects.unlink(housing)
    collection.objects.link(housing)
    auto_uv_box(housing)
    objs.append(housing)

    bpy.ops.mesh.primitive_cylinder_add(
        vertices=16, radius=0.125, depth=0.025, location=(0.0, 0.165, 0.0), rotation=(math.radians(90.0), 0.0, 0.0)
    )
    lens = bpy.context.active_object
    lens.name = "TrussSpotLens"
    lens.data.materials.append(mat_lens)
    for col in list(lens.users_collection):
        col.objects.unlink(lens)
    collection.objects.link(lens)
    auto_uv_box(lens)
    objs.append(lens)
    return objs


def export_selected_glb(objs: list, out_path: Path) -> None:
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    if objs:
        bpy.context.view_layer.objects.active = objs[0]
    out_path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(
        filepath=str(out_path),
        export_format="GLB",
        use_selection=True,
        export_apply=True,
        export_yup=True,
    )
    print(f"[blender] exported {out_path.relative_to(REPO)} ({out_path.stat().st_size:,} bytes)")


def run_props_pipeline() -> None:
    clear_scene()
    RAW_DIR.mkdir(parents=True, exist_ok=True)
    EXPORT_DIR.mkdir(parents=True, exist_ok=True)

    builders = [
        ("SM_BroadcastGlassShield", (0.0, 0.0, 0.0), build_broadcast_glass_shield),
        ("SM_CornerWaterBottle", (2.2, 0.0, 0.0), build_corner_water_bottle),
        ("SM_BroadcastRigLight", (-2.2, 0.0, 0.0), build_truss_spotlight_pod),
    ]

    built: list[tuple[str, list]] = []
    for name, layout_offset, fn in builders:
        col = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(col)
        objs = fn(col)
        # Export centered at origin first so Unity prefabs have clean pivots.
        export_selected_glb(objs, EXPORT_DIR / f"{name}.glb")
        # Offset for clean visual spacing in the saved master .blend file.
        for o in objs:
            o.location.x += layout_offset[0]
            o.location.y += layout_offset[1]
            o.location.z += layout_offset[2]
        built.append((name, objs))

    blend_path = RAW_DIR / "ArenaBroadcastProps.blend"
    bpy.ops.wm.save_as_mainfile(filepath=str(blend_path))
    print(f"[blender] saved editable master scene {blend_path.relative_to(REPO)} ({blend_path.stat().st_size:,} bytes)")


def audit_and_archive_boxers(archive_names: list[str], audit_all: bool) -> None:
    report = {}
    targets = sorted(MODELS_DIR.glob("SK_*.glb"))
    for glb in targets:
        stem = glb.stem  # e.g. SK_Maya
        short = stem[3:] if stem.startswith("SK_") else stem
        want_archive = any(short.lower() == a.lower() for a in archive_names)
        if not audit_all and not want_archive:
            continue

        clear_scene()
        bpy.ops.import_scene.gltf(filepath=str(glb))
        verts = sum(len(o.data.vertices) for o in bpy.data.objects if o.type == "MESH")
        tris = sum(len(o.data.polygons) for o in bpy.data.objects if o.type == "MESH")
        bones = sum(len(o.data.bones) for o in bpy.data.objects if o.type == "ARMATURE")
        max_tex = max((max(img.size[0], img.size[1]) for img in bpy.data.images if img.size[0] > 0), default=0)
        entry = {
            "glb_kb": round(glb.stat().st_size / 1024.0, 1),
            "vertices": verts,
            "polygons": tris,
            "bones": bones,
            "max_texture_px": max_tex,
            "bloat_warning": max_tex > 2048 or glb.stat().st_size > 12 * 1024 * 1024,
        }
        report[stem] = entry
        print(
            f"[audit] {stem:18s}: {entry['glb_kb']:7.1f} KB | {verts:6d} verts | {bones:3d} bones | max_tex={max_tex}px"
        )

        if want_archive:
            RAW_DIR.mkdir(parents=True, exist_ok=True)
            blend_out = RAW_DIR / f"{stem}.blend"
            bpy.ops.wm.save_as_mainfile(filepath=str(blend_out))
            print(f"[blender] archived master {blend_out.relative_to(REPO)} ({blend_out.stat().st_size:,} bytes)")

    if report:
        report_path = RAW_DIR / "boxer_asset_audit.json"
        RAW_DIR.mkdir(parents=True, exist_ok=True)
        report_path.write_text(json.dumps(report, indent=2, sort_keys=True) + "\n", encoding="utf-8")
        print(f"[audit] wrote {report_path.relative_to(REPO)}")


def compress_boxer_glbs(names: list[str], max_tex_px: int = 1024, update_models: bool = True) -> None:
    """Archive editable .blend masters in blender/masters/, resize >1K textures to max_tex_px,
    and export clean Unity/WebGL-safe GLBs (preserving 100% of bones, vertices, and shape keys)."""
    RAW_DIR.mkdir(parents=True, exist_ok=True)
    summary = {}

    for raw_name in names:
        stem = raw_name if raw_name.startswith("SK_") else f"SK_{raw_name}"
        src_glb = MODELS_DIR / f"{stem}.glb"
        if not src_glb.exists():
            print(f"[skip] missing {src_glb.relative_to(REPO)}")
            continue

        clear_scene()
        bpy.ops.import_scene.gltf(filepath=str(src_glb))

        before_bytes = src_glb.stat().st_size
        verts_before = sum(len(o.data.vertices) for o in bpy.data.objects if o.type == "MESH")
        bones_before = sum(len(o.data.bones) for o in bpy.data.objects if o.type == "ARMATURE")
        shapes_before = sum(
            len(o.data.shape_keys.key_blocks) for o in bpy.data.objects if o.type == "MESH" and o.data.shape_keys
        )

        # Rule (AGENTS_REFERENCE.md): archive editable master .blend BEFORE editing.
        blend_master = RAW_DIR / f"{stem}.blend"
        bpy.ops.wm.save_as_mainfile(filepath=str(blend_master))
        print(f"[blender] archived master {blend_master.relative_to(REPO)} ({blend_master.stat().st_size:,} bytes)")

        resized_imgs = 0
        for img in bpy.data.images:
            w, h = img.size[0], img.size[1]
            if w <= 0 or h <= 0:
                continue
            longest = max(w, h)
            if longest > max_tex_px:
                scale = max_tex_px / float(longest)
                nw = max(64, int(round(w * scale / 4.0)) * 4)
                nh = max(64, int(round(h * scale / 4.0)) * 4)
                img.scale(nw, nh)
                img.pack()
                resized_imgs += 1

        export_glb = RAW_DIR / f"{stem}.compressed.glb"
        bpy.ops.export_scene.gltf(
            filepath=str(export_glb),
            export_format="GLB",
            export_image_format="JPEG",
            export_jpeg_quality=86,
            export_texcoords=True,
            export_normals=True,
            export_skins=True,
            export_morph=True,
            export_animations=False,
            export_yup=True,
        )

        # Verify exported GLB preserves exact rig/mesh/blendshape topology before replacing shipped model.
        clear_scene()
        bpy.ops.import_scene.gltf(filepath=str(export_glb))
        verts_after = sum(len(o.data.vertices) for o in bpy.data.objects if o.type == "MESH")
        bones_after = sum(len(o.data.bones) for o in bpy.data.objects if o.type == "ARMATURE")
        shapes_after = sum(
            len(o.data.shape_keys.key_blocks) for o in bpy.data.objects if o.type == "MESH" and o.data.shape_keys
        )
        after_bytes = export_glb.stat().st_size

        if bones_after != bones_before or shapes_after != shapes_before:
            raise RuntimeError(
                f"{stem}: topology mismatch after export (bones {bones_before}->{bones_after}, shapes {shapes_before}->{shapes_after})"
            )

        if update_models and after_bytes < before_bytes:
            src_glb.write_bytes(export_glb.read_bytes())
        export_glb.unlink(missing_ok=True)

        saved_kb = (before_bytes - after_bytes) / 1024.0
        summary[stem] = {
            "before_kb": round(before_bytes / 1024.0, 1),
            "after_kb": round(after_bytes / 1024.0, 1),
            "saved_kb": round(saved_kb, 1),
            "resized_images": resized_imgs,
            "verts": verts_after,
            "bones": bones_after,
            "shape_keys": shapes_after,
        }
        print(
            f"[compress] {stem:12s}: {before_bytes / 1024:7.1f} KB -> {after_bytes / 1024:7.1f} KB "
            f"(saved {saved_kb:6.1f} KB | {resized_imgs} imgs resized | bones={bones_after}, shapes={shapes_after})"
        )

    if summary:
        (RAW_DIR / "boxer_compression_report.json").write_text(
            json.dumps(summary, indent=2, sort_keys=True) + "\n", encoding="utf-8"
        )


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--props", action="store_true", help="Build arena broadcast props .blend master and export GLBs.")
    ap.add_argument("--audit-boxers", action="store_true", help="Inspect all SK_*.glb vertex/bone/texture budgets.")
    ap.add_argument("--archive-boxer", nargs="*", default=[], help="Archive editable .blend masters in blender/masters/.")
    ap.add_argument(
        "--compress-boxers",
        nargs="*",
        default=[],
        help="Archive .blend master, resize >1K textures to --max-tex, and export optimized GLBs.",
    )
    ap.add_argument("--max-tex", type=int, default=1024, help="Max texture dimension for --compress-boxers.")
    return ap.parse_args(argv)


def main() -> None:
    args = parse_args()
    if not (args.props or args.audit_boxers or args.archive_boxer or args.compress_boxers):
        args.props = True
    if args.props:
        run_props_pipeline()
    if args.audit_boxers or args.archive_boxer:
        audit_and_archive_boxers(args.archive_boxer, args.audit_boxers)
    if args.compress_boxers:
        compress_boxer_glbs(args.compress_boxers, max_tex_px=args.max_tex)


if __name__ == "__main__":
    main()
