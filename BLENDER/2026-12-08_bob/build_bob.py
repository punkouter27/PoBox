"""Builds the generic athletic boxing mannequin 'BOB' for PoBox one-player mode.

Run:
    "C:\\Program Files\\Blender Foundation\\Blender 5.2\\blender.exe" --background --python BLENDER/2026-12-08_bob/build_bob.py

Writes:
    Assets/Art/Exports/GLB/SK_Bob.glb   (skinned T-pose mesh, Mixamo bone names, 1.80 m)
    Assets/Art/Raw/Player/SK_Bob.blend  (archived Blender source)

Conventions (Blender side):
    Z up, figure faces -Y, figure's left at +X, feet at z = 0, 1 unit = 1 m.
    Rest pose: clean T-pose (arms along +/-X, legs straight down) matching Training/glb_to_rig.py
    and Training/rig_to_mjcf.py without needing arm straightening.
"""

import math
import os
import bpy
from mathutils import Matrix, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
GLB_DIR = os.path.join(ROOT, "Assets", "Art", "Exports", "GLB")
RAW_DIR = os.path.join(ROOT, "Assets", "Art", "Raw", "Player")
os.makedirs(GLB_DIR, exist_ok=True)
os.makedirs(RAW_DIR, exist_ok=True)

HEIGHT = 1.80
FWD = Vector((0.0, -1.0, 0.0))


class Builder:
    def __init__(self):
        self.verts = []
        self.faces = []
        self.fmat = []
        self.weights = []
        self.mats = []

    def mat(self, name: str) -> int:
        if name not in self.mats:
            self.mats.append(name)
        return self.mats.index(name)

    def add_vert(self, co, w: dict) -> int:
        self.verts.append(Vector(co))
        self.weights.append(dict(w))
        return len(self.verts) - 1

    def add_face(self, idx, mat: str) -> None:
        self.faces.append(list(idx))
        self.fmat.append(self.mat(mat))

    def loft(self, rings, n: int, cap_start: bool = True, cap_end: bool = True, zmin=None):
        idx = []
        for r in rings:
            row = []
            c = Vector(r["c"])
            u = Vector(r["u"])
            v = Vector(r["v"])
            for j in range(n):
                a = 2.0 * math.pi * j / n + math.pi / n
                p = c + u * (math.cos(a) * r["rx"]) + v * (math.sin(a) * r["ry"])
                if zmin is not None and p.z < zmin:
                    p.z = zmin
                row.append(self.add_vert(p, r["w"]))
            idx.append(row)
        for k in range(len(rings) - 1):
            for j in range(n):
                j2 = (j + 1) % n
                self.add_face([idx[k][j], idx[k][j2], idx[k + 1][j2], idx[k + 1][j]], rings[k]["m"])
        if cap_start:
            self.add_face(list(reversed(idx[0])), rings[0]["m"])
        if cap_end:
            self.add_face(idx[-1], rings[-1].get("mc", rings[-2]["m"]))
        return idx

    def sphere(self, c, r: float, w: dict, mat: str, seg: int = 16, rings: int = 10, scale=(1.0, 1.0, 1.0)):
        c = Vector(c)
        top = self.add_vert(c + Vector((0.0, 0.0, r * scale[2])), w)
        bot = self.add_vert(c - Vector((0.0, 0.0, r * scale[2])), w)
        rows = []
        for i in range(1, rings):
            t = math.pi * i / rings
            row = []
            for j in range(seg):
                a = 2.0 * math.pi * j / seg
                p = c + Vector(
                    (
                        math.sin(t) * math.cos(a) * r * scale[0],
                        math.sin(t) * math.sin(a) * r * scale[1],
                        math.cos(t) * r * scale[2],
                    )
                )
                row.append(self.add_vert(p, w))
            rows.append(row)
        for j in range(seg):
            j2 = (j + 1) % seg
            self.add_face([top, rows[0][j], rows[0][j2]], mat)
            self.add_face([bot, rows[-1][j2], rows[-1][j]], mat)
            for i in range(len(rows) - 1):
                self.add_face([rows[i][j], rows[i + 1][j], rows[i + 1][j2], rows[i][j2]], mat)

    def box(self, c, half, w: dict, mat: str, rot=None):
        c = Vector(c)
        rot = rot or Matrix.Identity(3)
        ids = []
        for z in (-1.0, 1.0):
            for y in (-1.0, 1.0):
                for x in (-1.0, 1.0):
                    ids.append(self.add_vert(c + rot @ Vector((x * half[0], y * half[1], z * half[2])), w))
        for f in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)):
            self.add_face([ids[i] for i in f], mat)


def mix(a: dict, b: dict, t: float = 0.5) -> dict:
    out = {}
    for k, v in a.items():
        out[k] = out.get(k, 0.0) + v * (1.0 - t)
    for k, v in b.items():
        out[k] = out.get(k, 0.0) + v * t
    return out


def zr(z: float, rx: float, ry: float, w: dict, m: str, cy: float = 0.0, cx: float = 0.0, **kw) -> dict:
    d = dict(c=(cx, cy, z), u=(1.0, 0.0, 0.0), v=(0.0, 1.0, 0.0), rx=rx, ry=ry, w=w, m=m)
    d.update(kw)
    return d


def xr(x: float, ry: float, rz: float, z: float, w: dict, m: str, cy: float = 0.0, sign: float = 1.0, **kw) -> dict:
    """Ring around +/-X axis for T-pose arms (positive u = forward -Y or back +Y, v = +Z)."""
    u = (0.0, -sign, 0.0)
    v = (0.0, 0.0, 1.0)
    d = dict(c=(x, cy, z), u=u, v=v, rx=ry, ry=rz, w=w, m=m)
    d.update(kw)
    return d


def joints() -> dict:
    """Anatomically standard 1.80 m adult athletic proportions in Blender Z-up T-pose."""
    k = HEIGHT / 1.80
    sh_z = 1.44 * k
    sh_x = 0.205 * k
    hip_x = 0.100 * k
    J = dict(
        hips=Vector((0.0, 0.0, 0.96 * k)),
        spine=Vector((0.0, 0.0, 1.06 * k)),
        spine1=Vector((0.0, 0.0, 1.21 * k)),
        spine2=Vector((0.0, 0.0, 1.36 * k)),
        neck=Vector((0.0, 0.0, 1.49 * k)),
        head=Vector((0.0, 0.0, 1.58 * k)),
        head_top=Vector((0.0, 0.0, 1.80 * k)),
    )
    for side, sx in (("Left", 1.0), ("Right", -1.0)):
        clav = Vector((sx * 0.07 * k, 0.0, 1.42 * k))
        sh = Vector((sx * sh_x, 0.0, sh_z))
        ua = 0.295 * k
        fa = 0.265 * k
        ha = 0.155 * k
        J[side + "Shoulder"] = clav
        J[side + "Arm"] = sh
        J[side + "ForeArm"] = sh + Vector((sx * ua, 0.0, 0.0))
        J[side + "Hand"] = sh + Vector((sx * (ua + fa), 0.0, 0.0))
        J[side + "HandEnd"] = sh + Vector((sx * (ua + fa + ha), 0.0, 0.0))
        J[side + "UpLeg"] = Vector((sx * hip_x, 0.0, 0.93 * k))
        J[side + "Leg"] = Vector((sx * hip_x, 0.0, 0.50 * k))
        J[side + "Foot"] = Vector((sx * hip_x, 0.0, 0.085 * k))
        J[side + "ToeBase"] = Vector((sx * hip_x, -0.145 * k, 0.030 * k))
        J[side + "ToeEnd"] = Vector((sx * hip_x, -0.215 * k, 0.020 * k))
    J["k"] = k
    return J


def make_armature(J: dict):
    arm_data = bpy.data.armatures.new("SK_Bob_Rig")
    arm = bpy.data.objects.new("Armature", arm_data)
    bpy.context.scene.collection.objects.link(arm)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_data.edit_bones

    def bone(nm: str, h: Vector, t: Vector, parent: str = None, conn: bool = False):
        b = eb.new(nm)
        b.head = h
        b.tail = t
        b.align_roll(FWD)
        if parent:
            b.parent = eb[parent]
            b.use_connect = conn
        return b

    bone("Hips", J["hips"], J["spine"])
    bone("Spine", J["spine"], J["spine1"], "Hips", True)
    bone("Spine1", J["spine1"], J["spine2"], "Spine", True)
    bone("Spine2", J["spine2"], J["neck"], "Spine1", True)
    bone("Neck", J["neck"], J["head"], "Spine2", True)
    bone("Head", J["head"], J["head_top"], "Neck", True)

    for side in ("Left", "Right"):
        bone(side + "Shoulder", J[side + "Shoulder"], J[side + "Arm"], "Spine2")
        bone(side + "Arm", J[side + "Arm"], J[side + "ForeArm"], side + "Shoulder", True)
        bone(side + "ForeArm", J[side + "ForeArm"], J[side + "Hand"], side + "Arm", True)
        bone(side + "Hand", J[side + "Hand"], J[side + "HandEnd"], side + "ForeArm", True)
        bone(side + "UpLeg", J[side + "UpLeg"], J[side + "Leg"], "Hips")
        bone(side + "Leg", J[side + "Leg"], J[side + "Foot"], side + "UpLeg", True)
        bone(side + "Foot", J[side + "Foot"], J[side + "ToeBase"], side + "Leg", True)
        bone(side + "ToeBase", J[side + "ToeBase"], J[side + "ToeEnd"], side + "Foot", True)
        eb[side + "Foot"].align_roll(Vector((0.0, 0.0, 1.0)))
        eb[side + "ToeBase"].align_roll(Vector((0.0, 0.0, 1.0)))

    bpy.ops.object.mode_set(mode="OBJECT")
    return arm


def build_body(J: dict) -> Builder:
    B = Builder()
    k = J["k"]
    BODY = "M_Bob_Body"
    JOINT = "M_Bob_Joints"
    SHORTS = "M_Bob_Shorts"
    BELT = "M_Bob_Belt"
    GLOVE = "M_Bob_Gloves"
    WRAP = "M_Bob_Wraps"
    BOOT = "M_Bob_Boots"
    SOLE = "M_Bob_Sole"
    VISOR = "M_Bob_Visor"

    H = {"Hips": 1.0}
    S0 = {"Spine": 1.0}
    S1 = {"Spine1": 1.0}
    S2 = {"Spine2": 1.0}
    NK = {"Neck": 1.0}
    HD = {"Head": 1.0}

    # Pelvis + athletic torso (slim enough inside T-pose shoulder clearance, athletic V-taper)
    torso_rings = [
        (0.84, 0.138, 0.095, 0.000, H, SHORTS),
        (0.91, 0.156, 0.106, 0.000, H, SHORTS),
        (0.97, 0.152, 0.104, 0.000, mix(H, S0, 0.25), BELT),
        (1.02, 0.148, 0.102, 0.000, mix(H, S0, 0.45), JOINT),
        (1.05, 0.144, 0.098, -0.002, S0, BODY),
        (1.13, 0.146, 0.100, -0.004, mix(S0, S1, 0.5), BODY),
        (1.22, 0.158, 0.108, -0.006, S1, BODY),
        (1.32, 0.172, 0.114, -0.006, mix(S1, S2, 0.6), BODY),
        (1.40, 0.174, 0.110, -0.002, S2, BODY),
        (1.45, 0.150, 0.094, 0.000, S2, BODY),
        (1.485, 0.070, 0.064, 0.004, mix(S2, NK, 0.6), JOINT),
    ]
    B.loft([zr(z * k, rx * k, ry * k, w, m, cy=cy * k) for z, rx, ry, cy, w, m in torso_rings], 24)

    # Neck + mannequin head + directional visor
    neck_rings = [
        (1.48, 0.062, 0.058, 0.004, NK, JOINT),
        (1.53, 0.056, 0.054, 0.004, NK, BODY),
        (1.575, 0.058, 0.056, 0.002, mix(NK, HD, 0.5), JOINT),
    ]
    B.loft([zr(z * k, rx * k, ry * k, w, m, cy=cy * k) for z, rx, ry, cy, w, m in neck_rings], 16)

    # Sculpted mannequin head (clean athletic oval, 0.088 m half-width -> v3 head sphere ~0.084 m)
    head_center = Vector((0.0, -0.006 * k, 1.685 * k))
    B.sphere(head_center, 0.100 * k, HD, BODY, seg=20, rings=12, scale=(0.86, 0.96, 1.12))
    # Subtle jawline/chin contour and forward-facing visor strip so facing direction is unambiguous
    B.box((0.0, -0.088 * k, 1.700 * k), (0.058 * k, 0.014 * k, 0.018 * k), HD, VISOR)
    B.box((0.0, -0.084 * k, 1.640 * k), (0.032 * k, 0.012 * k, 0.012 * k), HD, JOINT)

    # Arms (T-pose along +/-X) with articulated joint rings and sculpted 10 oz boxing gloves
    for side, sx in (("Left", 1.0), ("Right", -1.0)):
        UA = {side + "Arm": 1.0}
        FA = {side + "ForeArm": 1.0}
        HA = {side + "Hand": 1.0}
        sh = J[side + "Arm"]
        el = J[side + "ForeArm"]
        wr = J[side + "Hand"]
        he = J[side + "HandEnd"]
        z = sh.z

        # Shoulder cap sphere
        B.sphere(sh, 0.056 * k, mix(S2, UA, 0.65), JOINT, seg=14, rings=8)

        # Upper arm + elbow + forearm + wrist wrap loft along +/-X
        xs = [
            (sh.x + sx * 0.015 * k, 0.050, 0.050, UA, BODY),
            (sh.x + sx * 0.100 * k, 0.048, 0.050, UA, BODY),
            (sh.x + sx * 0.215 * k, 0.044, 0.045, UA, BODY),
            (el.x - sx * 0.020 * k, 0.041, 0.041, mix(UA, FA, 0.35), JOINT),
            (el.x + sx * 0.020 * k, 0.042, 0.042, mix(UA, FA, 0.65), JOINT),
            (el.x + sx * 0.085 * k, 0.044, 0.044, FA, BODY),
            (wr.x - sx * 0.045 * k, 0.036, 0.034, FA, WRAP),
            (wr.x + sx * 0.005 * k, 0.046, 0.044, mix(FA, HA, 0.6), WRAP),
        ]
        B.loft([xr(x, ry * k, rz * k, z, w, m, sign=sx) for x, ry, rz, w, m in xs], 16)
        B.sphere(el, 0.042 * k, mix(UA, FA, 0.5), JOINT, seg=12, rings=8)

        # Boxing glove centered along the hand bone
        glove_c = wr.lerp(he, 0.48)
        B.sphere(glove_c, 0.072 * k, HA, GLOVE, seg=16, rings=10, scale=(1.12, 0.96, 0.96))
        # Thumb bulge on the forward (-Y) side of the glove
        thumb_c = wr.lerp(he, 0.35) + Vector((0.0, -0.055 * k, 0.008 * k))
        B.sphere(thumb_c, 0.030 * k, HA, GLOVE, seg=10, rings=6, scale=(1.15, 0.85, 0.85))

    # Legs + boxing shorts + boots
    for side, sx in (("Left", 1.0), ("Right", -1.0)):
        TH = {side + "UpLeg": 1.0}
        SH = {side + "Leg": 1.0}
        FT = {side + "Foot": 1.0}
        TB = {side + "ToeBase": 1.0}
        hip = J[side + "UpLeg"]
        kn = J[side + "Leg"]
        an = J[side + "Foot"]
        cx = hip.x

        B.sphere(hip, 0.070 * k, mix(H, TH, 0.6), SHORTS, seg=14, rings=8)
        leg_rings = [
            (0.90, 0.076, 0.080, 0.000, TH, SHORTS),
            (0.76, 0.073, 0.076, 0.000, TH, SHORTS),
            (0.66, 0.068, 0.070, 0.000, TH, SHORTS),
            (0.65, 0.060, 0.062, 0.000, TH, BODY),
            (0.55, 0.054, 0.056, 0.000, TH, BODY),
            (0.515, 0.050, 0.052, 0.000, mix(TH, SH, 0.4), JOINT),
            (0.485, 0.050, 0.052, 0.000, mix(TH, SH, 0.6), JOINT),
            (0.40, 0.054, 0.058, 0.006, SH, BODY),
            (0.28, 0.044, 0.048, 0.004, SH, BODY),
            (0.21, 0.046, 0.048, 0.000, SH, BOOT),
            (0.11, 0.042, 0.045, 0.000, mix(SH, FT, 0.5), BOOT),
            (0.06, 0.044, 0.048, -0.010, FT, BOOT),
        ]
        B.loft([zr(z * k, rx * k, ry * k, w, m, cy=cy * k, cx=cx) for z, rx, ry, cy, w, m in leg_rings], 16)
        B.sphere(kn, 0.051 * k, mix(TH, SH, 0.5), JOINT, seg=12, rings=8)
        B.sphere(an, 0.042 * k, mix(SH, FT, 0.5), BOOT, seg=12, rings=8)

        # Boxing boot foot + sole resting cleanly on z = 0
        B.box((cx, -0.065 * k, 0.036 * k), (0.045 * k, 0.105 * k, 0.024 * k), mix(FT, TB, 0.3), BOOT)
        B.box((cx, -0.175 * k, 0.030 * k), (0.043 * k, 0.038 * k, 0.018 * k), TB, BOOT)
        B.box((cx, -0.088 * k, 0.008 * k), (0.047 * k, 0.128 * k, 0.008 * k), mix(FT, TB, 0.4), SOLE)

    return B


def make_material(name: str, rgb, roughness: float = 0.5, metallic: float = 0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*rgb, 1.0)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    return m


def materials() -> dict:
    return {
        "M_Bob_Body": make_material("M_Bob_Body", (0.76, 0.78, 0.82), roughness=0.42, metallic=0.10),
        "M_Bob_Joints": make_material("M_Bob_Joints", (0.14, 0.16, 0.20), roughness=0.55, metallic=0.25),
        "M_Bob_Visor": make_material("M_Bob_Visor", (0.12, 0.58, 0.92), roughness=0.18, metallic=0.35),
        "M_Bob_Shorts": make_material("M_Bob_Shorts", (0.10, 0.14, 0.24), roughness=0.68, metallic=0.0),
        "M_Bob_Belt": make_material("M_Bob_Belt", (0.92, 0.94, 0.96), roughness=0.55, metallic=0.0),
        "M_Bob_Gloves": make_material("M_Bob_Gloves", (0.82, 0.16, 0.16), roughness=0.35, metallic=0.05),
        "M_Bob_Wraps": make_material("M_Bob_Wraps", (0.92, 0.92, 0.90), roughness=0.80, metallic=0.0),
        "M_Bob_Boots": make_material("M_Bob_Boots", (0.10, 0.11, 0.14), roughness=0.45, metallic=0.05),
        "M_Bob_Sole": make_material("M_Bob_Sole", (0.88, 0.88, 0.86), roughness=0.75, metallic=0.0),
    }


def to_mesh(B: Builder, name: str, mats: dict):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in B.verts], [], B.faces)
    me.update()
    for mname in B.mats:
        me.materials.append(mats[mname])
    for i, poly in enumerate(me.polygons):
        poly.material_index = B.fmat[i]
        poly.use_smooth = True
    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        for li in poly.loop_indices:
            v = B.verts[me.loops[li].vertex_index]
            uv.data[li].uv = (v.x * 0.5 + 0.5, v.z / HEIGHT)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)

    # Create vertex groups and assign normalized skin weights
    groups = {}
    for vi, wdict in enumerate(B.weights):
        total = sum(wdict.values()) or 1.0
        for gname, w in wdict.items():
            if gname not in groups:
                groups[gname] = ob.vertex_groups.new(name=gname)
            groups[gname].add([vi], w / total, "REPLACE")
    return ob


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    J = joints()
    arm = make_armature(J)
    B = build_body(J)
    body = to_mesh(B, "Bob_Body", materials())
    body.parent = arm
    mod = body.modifiers.new("Armature", "ARMATURE")
    mod.object = arm

    tris = sum(len(p.vertices) - 2 for p in body.data.polygons)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    body.select_set(True)
    bpy.context.view_layer.objects.active = arm

    glb = os.path.join(GLB_DIR, "SK_Bob.glb")
    bpy.ops.export_scene.gltf(
        filepath=glb,
        use_selection=True,
        export_format="GLB",
        export_yup=True,
        export_apply=False,
        export_animations=False,
        export_skins=True,
        export_materials="EXPORT",
        export_texcoords=True,
        export_normals=True,
    )
    blend = os.path.join(RAW_DIR, "SK_Bob.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    print(f"BUILT SK_Bob tris={tris} verts={len(body.data.vertices)} -> {glb}")


if __name__ == "__main__":
    build()
