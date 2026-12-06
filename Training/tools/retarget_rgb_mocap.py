"""Retarget local RGB MoCap (e.g. toyxyz_RGBMocap) captures onto PoBox's 21-joint boxers for AMP and tracking.

Accepts three input kinds and writes an AMP-compatible .npz (same 28-column row layout as tools/retarget_clips.py:
root x, y, z in leg lengths, root quat wxyz, 21 joint angles at 50 fps):

  1. BVH files with CMU, Mixamo, SMPL, or UE Mannequin bone names (resolved through BONE_ALIASES).
  2. 3D keypoint/joint JSON or NPZ files: {"fps": 30, "joints": {name: [[x,y,z], ...]}, "up": "y"|"z",
     optional "foot_contact": [[l, r], ...]}.
  3. FBX files (via --blender PATH, which extracts world joint positions to JSON in headless Blender).

Also provides `--starter-pack` to generate clean kinematic starter clips (jab/cross, hooks, short-reach infighting,
sidestep, backpedal, slow get-up) in clips/boxing.npz so `train_box.py --stage v2 --amp` works immediately and can
be blended with or replaced by real RGB MoCap recordings.

    python tools/retarget_rgb_mocap.py --input path/to/captures --out clips/boxing.npz
    python tools/retarget_rgb_mocap.py --starter-pack --out clips/boxing.npz
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import subprocess
import sys
import tempfile
from typing import Dict, Iterable, List, Mapping, Sequence, Tuple

import mujoco
import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
if os.path.join(HERE, "tools") not in sys.path:
    sys.path.insert(0, os.path.join(HERE, "tools"))

from retarget_clips import FPS, forward, parse_bvh, place, rot, unit  # noqa: E402

RGB_RAW_DIR = os.path.join(HERE, "clips", "rgb_raw")
SUPPORTED_EXTS = (".bvh", ".json", ".npz", ".fbx")

# Canonical bone roles mapped to common aliases from CMU, Mixamo, SMPL/RGB MoCap, and UE Mannequin rigs.
BONE_ALIASES: Dict[str, Tuple[str, ...]] = {
    "pelvis": ("Hips", "Pelvis", "pelvis", "mixamorig:Hips", "root"),
    "torso": ("Spine2", "Spine1", "Chest", "spine_02", "spine_03", "torso", "mixamorig:Spine2", "mixamorig:Spine1"),
    "hip_l": ("LeftUpLeg", "L_Hip", "left_hip", "thigh_l", "mixamorig:LeftUpLeg"),
    "knee_l": ("LeftLeg", "L_Knee", "left_knee", "calf_l", "shin_l", "mixamorig:LeftLeg"),
    "ankle_l": ("LeftFoot", "L_Ankle", "left_ankle", "foot_l", "mixamorig:LeftFoot"),
    "toe_l": ("LeftToeBase", "L_Foot", "left_foot", "ball_l", "toe_l", "mixamorig:LeftToeBase"),
    "hip_r": ("RightUpLeg", "R_Hip", "right_hip", "thigh_r", "mixamorig:RightUpLeg"),
    "knee_r": ("RightLeg", "R_Knee", "right_knee", "calf_r", "shin_r", "mixamorig:RightLeg"),
    "ankle_r": ("RightFoot", "R_Ankle", "right_ankle", "foot_r", "mixamorig:RightFoot"),
    "toe_r": ("RightToeBase", "R_Foot", "right_foot", "ball_r", "toe_r", "mixamorig:RightToeBase"),
    "shoulder_l": ("LeftArm", "L_Shoulder", "left_shoulder", "upperarm_l", "upper_arm_l", "mixamorig:LeftArm"),
    "elbow_l": ("LeftForeArm", "L_Elbow", "left_elbow", "lowerarm_l", "forearm_l", "mixamorig:LeftForeArm"),
    "wrist_l": ("LeftHand", "L_Wrist", "left_wrist", "hand_l", "glove_l", "mixamorig:LeftHand"),
    "shoulder_r": ("RightArm", "R_Shoulder", "right_shoulder", "upperarm_r", "upper_arm_r", "mixamorig:RightArm"),
    "elbow_r": ("RightForeArm", "R_Elbow", "right_elbow", "lowerarm_r", "forearm_r", "mixamorig:RightForeArm"),
    "wrist_r": ("RightHand", "R_Wrist", "right_wrist", "hand_r", "glove_r", "mixamorig:RightHand"),
}

# Boxing archetype tags used to group clips for archetype-conditioned motion tracking & distillation.
ARCHETYPE_TAGS: Dict[str, Tuple[str, ...]] = {
    "slugger": ("hook", "overhand", "heavy", "cross"),
    "infighter": ("infight", "uppercut", "bob", "weave", "body"),
    "outboxer": ("jab", "sidestep", "backpedal", "circle"),
    "swarmer": ("combo", "flurry", "pressure", "jab_cross"),
    "getup": ("getup", "rise", "standup"),
}

# Y-up (x left, y up, z forward) -> MuJoCo Z-up (x forward, y left, z up).
M_YUP_TO_ZUP = np.array([[0.0, 0.0, 1.0], [1.0, 0.0, 0.0], [0.0, 1.0, 0.0]], dtype=np.float64)


def resolve_bones(available: Iterable[str]) -> Dict[str, str]:
    """Match canonical skeleton roles against a capture's bone names (case-insensitive fallback)."""
    names = list(available)
    lower_map = {n.lower(): n for n in names}
    found: Dict[str, str] = {}
    for role, aliases in BONE_ALIASES.items():
        for alias in aliases:
            if alias in names:
                found[role] = alias
                break
            if alias.lower() in lower_map:
                found[role] = lower_map[alias.lower()]
                break
    required = (
        "pelvis",
        "torso",
        "hip_l",
        "knee_l",
        "ankle_l",
        "hip_r",
        "knee_r",
        "ankle_r",
        "shoulder_l",
        "elbow_l",
        "wrist_l",
        "shoulder_r",
        "elbow_r",
        "wrist_r",
    )
    missing = [r for r in required if r not in found]
    if missing:
        raise ValueError(f"capture is missing required skeleton joints: {', '.join(missing)}")
    return found


def infer_archetype(clip_name: str, explicit: str = "") -> str:
    """Assign a PoBox boxing archetype tag from an explicit label or clip filename."""
    if explicit:
        return explicit.strip().lower()
    low = clip_name.lower()
    for arch, keywords in ARCHETYPE_TAGS.items():
        if any(k in low for k in keywords):
            return arch
    return "allrounder"


def _frame_from_axes(left: np.ndarray, up: np.ndarray) -> np.ndarray:
    """Build orthonormal (T, 3, 3) rotation frames with columns [x=forward, y=left, z=up]."""
    z = unit(up)
    y = unit(left - np.sum(left * z, axis=-1, keepdims=True) * z)
    x = unit(np.cross(y, z))
    y = unit(np.cross(z, x))
    return np.stack([x, y, z], axis=-1)


def _stabilize_foot_contact(
    pos: np.ndarray, ankle_l: np.ndarray, ankle_r: np.ndarray, contact: np.ndarray | None = None
) -> np.ndarray:
    """Suppress monocular RGB MoCap vertical foot float/jitter by locking ground height on planted feet."""
    out = pos.copy()
    if contact is None:
        vl = np.linalg.norm(np.diff(ankle_l, axis=0, prepend=ankle_l[:1]), axis=-1)
        vr = np.linalg.norm(np.diff(ankle_r, axis=0, prepend=ankle_r[:1]), axis=-1)
        lo_z = np.minimum(ankle_l[:, 2], ankle_r[:, 2])
        thresh_v = np.percentile(np.concatenate([vl, vr]), 40) + 1e-4
        thresh_z = np.percentile(lo_z, 25) + 0.04
        contact = np.stack(
            [(vl <= thresh_v) & (ankle_l[:, 2] <= thresh_z), (vr <= thresh_v) & (ankle_r[:, 2] <= thresh_z)], axis=-1
        )
    planted = contact.astype(bool)
    ground_z = np.zeros(len(out), dtype=np.float64)
    for t in range(len(out)):
        if planted[t, 0] and planted[t, 1]:
            ground_z[t] = 0.5 * (ankle_l[t, 2] + ankle_r[t, 2])
        elif planted[t, 0]:
            ground_z[t] = ankle_l[t, 2]
        elif planted[t, 1]:
            ground_z[t] = ankle_r[t, 2]
        else:
            ground_z[t] = min(ankle_l[t, 2], ankle_r[t, 2])
    # Smooth ground reference slightly so transitions between planted feet stay continuous.
    if len(ground_z) >= 5:
        kernel = np.array([0.1, 0.2, 0.4, 0.2, 0.1], dtype=np.float64)
        ground_z = np.convolve(np.pad(ground_z, 2, mode="edge"), kernel, mode="valid")
    out[:, 2] -= ground_z - ground_z[0]
    return out


def retarget_positions(
    joints_world: Mapping[str, np.ndarray],
    fps: float,
    order: Sequence[str],
    lower: np.ndarray,
    upper: np.ndarray,
    up_axis: str = "z",
    foot_contact: np.ndarray | None = None,
) -> Tuple[np.ndarray, float]:
    """Solve PoBox's 21 joint angles directly from world 3D joint positions (T, 3).

    Works for RGB MoCap JSON/NPZ outputs (GVHMR / ExMR / SMPL / Blender FBX dumps) where 3D joint positions
    are available regardless of rest-pose bone roll conventions.
    """
    bones = resolve_bones(joints_world.keys())

    def get(role: str) -> np.ndarray:
        arr = np.asarray(joints_world[bones[role]], dtype=np.float64)
        if up_axis.lower() == "y":
            arr = arr @ M_YUP_TO_ZUP.T
        return arr

    pel_p = get("pelvis")
    tor_p = get("torso")
    T = len(pel_p)
    if T < 2:
        raise ValueError("capture must have at least 2 frames")

    hip_l, hip_r = get("hip_l"), get("hip_r")
    knee_l, knee_r = get("knee_l"), get("knee_r")
    ankle_l, ankle_r = get("ankle_l"), get("ankle_r")
    sh_l, sh_r = get("shoulder_l"), get("shoulder_r")
    el_l, el_r = get("elbow_l"), get("elbow_r")
    wr_l, wr_r = get("wrist_l"), get("wrist_r")

    pel_p = _stabilize_foot_contact(pel_p, ankle_l, ankle_r, foot_contact)
    pel_frame = _frame_from_axes(hip_l - hip_r, tor_p - pel_p)
    tor_frame = _frame_from_axes(sh_l - sh_r, 0.5 * (sh_l + sh_r) - pel_p)

    into = lambda frame, v: np.einsum("tji,tj->ti", frame, v)
    q: Dict[str, np.ndarray] = {}

    # Abdomen R = Rz(z) Ry(y) Rx(x)
    A = np.swapaxes(pel_frame, 1, 2) @ tor_frame
    q["abdomen_z"] = np.arctan2(A[:, 1, 0], A[:, 0, 0])
    q["abdomen_y"] = -np.arcsin(A[:, 2, 0].clip(-1.0, 1.0))
    q["abdomen_x"] = np.arctan2(A[:, 2, 1], A[:, 2, 2])

    leg = 0.0
    for s, hip, knee, ankle, sh, el, wr, toe_role, sign in (
        ("l", hip_l, knee_l, ankle_l, sh_l, el_l, wr_l, "toe_l", 1.0),
        ("r", hip_r, knee_r, ankle_r, sh_r, el_r, wr_r, "toe_r", -1.0),
    ):
        thigh_len = float(np.median(np.linalg.norm(knee - hip, axis=-1)))
        shin_len = float(np.median(np.linalg.norm(ankle - knee, axis=-1)))
        leg += 0.5 * (thigh_len + shin_len)

        d = unit(into(pel_frame, knee - hip))
        shin = unit(into(pel_frame, ankle - knee))
        z = -d
        # Infer knee flexion axis from thigh x shin when bent; blend smoothly with pelvis left axis when straight.
        bend_axis = np.cross(d, shin)
        bend_mag = np.linalg.norm(bend_axis, axis=-1, keepdims=True)
        fallback_y = np.broadcast_to(np.array([0.0, 1.0, 0.0]), (T, 3)).copy()
        y_raw = np.where(bend_mag > 0.12, bend_axis / (bend_mag + 1e-9), fallback_y)
        # Ensure knee hinge points consistently toward pelvis +y (left) so flexion stays non-negative.
        flip = np.where(y_raw[:, 1:2] < 0.0, -1.0, 1.0)
        y = unit(y_raw * flip - np.sum(y_raw * flip * z, axis=-1, keepdims=True) * z)
        x = unit(np.cross(y, z))

        q[f"hip_x_{s}"] = np.arctan2(y[:, 2], y[:, 1])
        q[f"hip_z_{s}"] = -np.arcsin(y[:, 0].clip(-1.0, 1.0))
        q[f"hip_y_{s}"] = np.arctan2(z[:, 0], x[:, 0])
        k = np.arctan2(-np.sum(shin * x, axis=-1), -np.sum(shin * z, axis=-1)).clip(0.0, None)
        q[f"knee_{s}"] = k

        if toe_role in bones:
            toe = get(toe_role)
            foot = unit(into(pel_frame, toe - ankle))
            th = np.stack([x, y, z], axis=-1)
            f = into(th @ rot(1, k), foot)
            q[f"ankle_y_{s}"] = np.arctan2(-f[:, 2], np.hypot(f[:, 0], f[:, 1]))
        else:
            q[f"ankle_y_{s}"] = np.zeros(T, dtype=np.float64)
        q[f"ankle_x_{s}"] = np.zeros(T, dtype=np.float64)

        u = unit(into(tor_frame, el - sh))
        w = unit(into(tor_frame, wr - el))
        q[f"shoulder_x_{s}"] = np.arctan2(sign * u[:, 2], sign * u[:, 1])
        q[f"shoulder_z_{s}"] = np.arcsin((-sign * u[:, 0]).clip(-1.0, 1.0))
        q[f"elbow_{s}"] = -sign * np.arccos(np.sum(u * w, axis=-1).clip(-1.0, 1.0))

    leg = max(leg, 1e-3)
    joints = np.stack([np.unwrap(q[n]) for n in order], axis=1)
    clipped = float(np.mean((joints < lower - 1e-6) | (joints > upper + 1e-6)))
    joints = joints.clip(lower, upper)

    # Canonicalize start at origin facing +x.
    yaw0 = np.arctan2(pel_frame[0, 1, 0], pel_frame[0, 0, 0])
    turn = rot(2, np.array(-yaw0))
    pos = (pel_p - pel_p[0] * np.array([1.0, 1.0, 0.0])) @ turn.T / leg
    pel_rot = turn @ pel_frame
    quat = np.zeros((T, 4), dtype=np.float64)
    for i in range(T):
        mujoco.mju_mat2Quat(quat[i], pel_rot[i].ravel())
        if i and quat[i] @ quat[i - 1] < 0.0:
            quat[i] *= -1.0

    # Resample to PoBox's 50 Hz control rate.
    dt = 1.0 / max(1e-3, float(fps))
    src = np.arange(T, dtype=np.float64) * dt
    dst = np.arange(0.0, src[-1] + 1e-9, 1.0 / FPS)
    if len(dst) < 2:
        dst = np.array([0.0, src[-1]])
    re = lambda a: np.stack([np.interp(dst, src, a[:, c]) for c in range(a.shape[1])], axis=1)
    row = np.concatenate([re(pos), unit(re(quat)), re(joints)], axis=1).astype(np.float32)
    return row, clipped


def retarget_bvh_any_rig(
    path: str, order: Sequence[str], lower: np.ndarray, upper: np.ndarray
) -> Tuple[np.ndarray, float]:
    """Retarget any BVH file (CMU, Mixamo, SMPL, RGB MoCap) onto PoBox's 21 joints."""
    names, parents, offsets, chans, data, dt = parse_bvh(path)
    _, P = forward(parents, offsets, chans, data)
    joints_world = {n: P[i] for i, n in enumerate(names)}
    return retarget_positions(joints_world, 1.0 / max(dt, 1e-4), order, lower, upper, up_axis="z")


def retarget_json_or_npz(
    path: str, order: Sequence[str], lower: np.ndarray, upper: np.ndarray
) -> Tuple[np.ndarray, float, str]:
    """Retarget a 3D keypoint JSON or NPZ capture (e.g., RGB MoCap / GVHMR / Blender dump)."""
    if path.lower().endswith(".json"):
        with open(path, encoding="utf-8") as fh:
            raw = json.load(fh)
        fps = float(raw.get("fps", 30.0))
        up = str(raw.get("up", "y"))
        joints = {k: np.asarray(v, dtype=np.float64) for k, v in raw["joints"].items()}
        fc = np.asarray(raw["foot_contact"], dtype=np.float64) if "foot_contact" in raw else None
        arch = str(raw.get("archetype", ""))
    else:
        z = np.load(path, allow_pickle=False)
        fps = float(z["fps"]) if "fps" in z else 30.0
        up = str(z["up"].item()) if "up" in z else "y"
        fc = np.asarray(z["foot_contact"], dtype=np.float64) if "foot_contact" in z else None
        arch = str(z["archetype"].item()) if "archetype" in z else ""
        skip = {"fps", "up", "foot_contact", "archetype"}
        joints = {k: np.asarray(z[k], dtype=np.float64) for k in z.files if k not in skip}
    row, clipped = retarget_positions(joints, fps, order, lower, upper, up_axis=up, foot_contact=fc)
    return row, clipped, arch


def extract_fbx_with_blender(fbx_path: str, blender_bin: str) -> str:
    """Invoke headless Blender to dump armature bone head positions from an FBX into a temp JSON file."""
    tmp_json = os.path.join(tempfile.gettempdir(), f"pobox_mocap_{os.path.basename(fbx_path)}.json")
    py_code = (
        "import bpy, json, sys\n"
        "bpy.ops.wm.read_factory_settings(use_empty=True)\n"
        f"bpy.ops.import_scene.fbx(filepath={fbx_path!r})\n"
        "arm = next((o for o in bpy.data.objects if o.type == 'ARMATURE'), None)\n"
        "if arm is None: raise SystemExit('No armature found in FBX')\n"
        "sc = bpy.context.scene\n"
        "f0, f1 = int(sc.frame_start), int(sc.frame_end)\n"
        "fps = sc.render.fps / max(1.0, sc.render.fps_base)\n"
        "out = {b.name: [] for b in arm.pose.bones}\n"
        "for f in range(f0, f1 + 1):\n"
        "    sc.frame_set(f)\n"
        "    mw = arm.matrix_world\n"
        "    for b in arm.pose.bones:\n"
        "        p = mw @ b.head\n"
        "        out[b.name].append([float(p.x), float(p.y), float(p.z)])\n"
        f"with open({tmp_json!r}, 'w', encoding='utf-8') as fh:\n"
        "    json.dump({'fps': fps, 'up': 'z', 'joints': out}, fh)\n"
    )
    subprocess.run([blender_bin, "-b", "--python-expr", py_code], check=True)
    return tmp_json


def _make_clip(
    cfg: Mapping[str, object],
    duration_s: float,
    root_fn,
    joint_deltas_fn,
    m: mujoco.MjModel | None = None,
) -> np.ndarray:
    """Generate a smooth 50 Hz clip around a boxer's guard pose, clipped to joint limits."""
    order: Sequence[str] = cfg["joint_order"]  # type: ignore[assignment]
    default = np.asarray(cfg["default_joint_pos"], dtype=np.float64)
    lower = np.asarray(cfg["lower"], dtype=np.float64)
    upper = np.asarray(cfg["upper"], dtype=np.float64)
    jmap = {n: i for i, n in enumerate(order)}
    T = max(2, int(round(duration_s * FPS)))
    t = np.arange(T, dtype=np.float64) / FPS
    rows = np.zeros((T, 7 + len(order)), dtype=np.float64)
    for i, ti in enumerate(t):
        x, y, z, yaw = root_fn(ti, duration_s)
        rows[i, 0:3] = (x, y, z)
        rows[i, 3:7] = (np.cos(0.5 * yaw), 0.0, 0.0, np.sin(0.5 * yaw))
        q = default.copy()
        for name, delta in joint_deltas_fn(ti, duration_s).items():
            if name in jmap:
                q[jmap[name]] += delta
        rows[i, 7:] = np.clip(q, lower, upper)
    if m is not None:
        # Express root in leg lengths matching place()'s convention.
        B = mujoco.mjtObj.mjOBJ_BODY
        leg = sum(float(np.linalg.norm(m.body_pos[mujoco.mj_name2id(m, B, "a_" + n)])) for n in ("shin_l", "foot_l"))
        rows[:, :3] /= max(leg, 1e-3)
        placed = place(m, rows.astype(np.float32), list(order))
        rows[:, 2] = placed[:, 2] / max(leg, 1e-3)
    return rows.astype(np.float32)


def synthesize_boxing_pack(
    models_dir: str, body: str = "matt"
) -> Tuple[Dict[str, np.ndarray], Dict[str, str], Dict[str, str], List[str]]:
    """Build a kinematic starter pack of boxing, strafe, and slow get-up clips for immediate AMP & tracking use."""
    cfg = json.load(open(os.path.join(models_dir, f"{body}_policy_config.json"), encoding="utf-8"))
    m = mujoco.MjModel.from_xml_path(os.path.join(models_dir, f"{body}_solo.xml"))
    h0 = float(cfg["stand_height"])
    order = list(cfg["joint_order"])

    specs = {
        "jab_cross_outboxer": (
            "jab-cross combination with guard snapback",
            "outboxer",
            2.4,
            lambda t, d: (
                0.18 * np.sin(2.0 * np.pi * t / d),
                0.04 * np.sin(4.0 * np.pi * t / d),
                h0,
                0.08 * np.sin(2.0 * np.pi * t / d),
            ),
            lambda t, d: {
                "abdomen_z": 0.25 * np.sin(2.0 * np.pi * 1.25 * t),
                "shoulder_z_l": -0.75 * max(0.0, np.sin(2.0 * np.pi * 1.25 * t)),
                "elbow_l": 0.85 * max(0.0, np.sin(2.0 * np.pi * 1.25 * t)),
                "shoulder_z_r": 0.85 * max(0.0, -np.sin(2.0 * np.pi * 1.25 * t)),
                "elbow_r": -0.95 * max(0.0, -np.sin(2.0 * np.pi * 1.25 * t)),
                "knee_l": 0.14 * (1.0 - np.cos(2.0 * np.pi * 1.25 * t)),
                "knee_r": 0.14 * (1.0 - np.cos(2.0 * np.pi * 1.25 * t)),
            },
        ),
        "hook_heavy_slugger": (
            "heavy lead and rear hooks with hip torque",
            "slugger",
            2.6,
            lambda t, d: (
                0.12 * t / d,
                0.05 * np.cos(2.0 * np.pi * t / d),
                h0 - 0.03,
                0.18 * np.sin(2.0 * np.pi * 0.9 * t),
            ),
            lambda t, d: {
                "abdomen_z": 0.42 * np.sin(2.0 * np.pi * 0.9 * t),
                "abdomen_y": 0.10,
                "shoulder_x_l": 0.55 * max(0.0, np.sin(2.0 * np.pi * 0.9 * t)),
                "shoulder_z_l": -0.60 * max(0.0, np.sin(2.0 * np.pi * 0.9 * t)),
                "shoulder_x_r": -0.60 * max(0.0, -np.sin(2.0 * np.pi * 0.9 * t)),
                "shoulder_z_r": 0.65 * max(0.0, -np.sin(2.0 * np.pi * 0.9 * t)),
                "hip_z_l": 0.18 * np.sin(2.0 * np.pi * 0.9 * t),
                "hip_z_r": -0.18 * np.sin(2.0 * np.pi * 0.9 * t),
            },
        ),
        "bob_weave_uppercut_infighter": (
            "compact crouch, bob-and-weave, and short-reach inside uppercut",
            "infighter",
            2.4,
            lambda t, d: (
                0.28 * t / d,
                0.16 * np.sin(2.0 * np.pi * 1.1 * t),
                h0 - 0.06 * (0.5 + 0.5 * np.cos(2.0 * np.pi * 1.1 * t)),
                0.12 * np.sin(2.0 * np.pi * 1.1 * t),
            ),
            lambda t, d: {
                "abdomen_y": 0.20 + 0.12 * np.cos(2.0 * np.pi * 1.1 * t),
                "abdomen_x": 0.18 * np.sin(2.0 * np.pi * 1.1 * t),
                "knee_l": 0.28 * (0.5 + 0.5 * np.cos(2.0 * np.pi * 1.1 * t)),
                "knee_r": 0.28 * (0.5 + 0.5 * np.cos(2.0 * np.pi * 1.1 * t)),
                "hip_y_l": -0.22 * (0.5 + 0.5 * np.cos(2.0 * np.pi * 1.1 * t)),
                "hip_y_r": -0.22 * (0.5 + 0.5 * np.cos(2.0 * np.pi * 1.1 * t)),
                "shoulder_x_r": -0.65 * max(0.0, np.sin(2.0 * np.pi * 1.1 * t)),
                "shoulder_z_r": 0.45 * max(0.0, np.sin(2.0 * np.pi * 1.1 * t)),
                "shoulder_x_l": 0.55 * max(0.0, -np.sin(2.0 * np.pi * 1.1 * t)),
            },
        ),
        "flurry_pressure_swarmer": (
            "forward pressure flurry with alternating short hooks and straights",
            "swarmer",
            2.2,
            lambda t, d: (0.45 * t / d, 0.03 * np.sin(2.0 * np.pi * 2.0 * t), h0 - 0.02, 0.0),
            lambda t, d: {
                "abdomen_z": 0.30 * np.sin(2.0 * np.pi * 2.0 * t),
                "shoulder_z_l": -0.70 * max(0.0, np.sin(2.0 * np.pi * 2.0 * t)),
                "elbow_l": 0.70 * max(0.0, np.sin(2.0 * np.pi * 2.0 * t)),
                "shoulder_z_r": 0.70 * max(0.0, -np.sin(2.0 * np.pi * 2.0 * t)),
                "elbow_r": -0.70 * max(0.0, -np.sin(2.0 * np.pi * 2.0 * t)),
                "hip_y_l": -0.24 * np.sin(2.0 * np.pi * 1.4 * t),
                "hip_y_r": 0.24 * np.sin(2.0 * np.pi * 1.4 * t),
                "knee_l": 0.28 * max(0.0, np.sin(2.0 * np.pi * 1.4 * t)),
                "knee_r": 0.28 * max(0.0, -np.sin(2.0 * np.pi * 1.4 * t)),
            },
        ),
        "sidestep_guard_outboxer": (
            "lateral boxing sidestep keeping guard up and zero heading veer",
            "outboxer",
            2.5,
            lambda t, d: (0.0, 0.85 * t / d, h0, 0.0),
            lambda t, d: {
                "hip_x_l": 0.26 * np.sin(2.0 * np.pi * 1.4 * t),
                "hip_x_r": -0.26 * np.sin(2.0 * np.pi * 1.4 * t),
                "knee_l": 0.22 * (0.5 + 0.5 * np.sin(2.0 * np.pi * 1.4 * t)),
                "knee_r": 0.22 * (0.5 - 0.5 * np.sin(2.0 * np.pi * 1.4 * t)),
                "ankle_y_l": -0.10 * np.sin(2.0 * np.pi * 1.4 * t),
                "ankle_y_r": 0.10 * np.sin(2.0 * np.pi * 1.4 * t),
            },
        ),
        "backpedal_guard_outboxer": (
            "controlled backward boxing retreat under guard",
            "outboxer",
            2.5,
            lambda t, d: (-0.85 * t / d, 0.0, h0, 0.0),
            lambda t, d: {
                "hip_y_l": 0.22 * np.sin(2.0 * np.pi * 1.3 * t),
                "hip_y_r": -0.22 * np.sin(2.0 * np.pi * 1.3 * t),
                "knee_l": 0.26 * max(0.0, -np.sin(2.0 * np.pi * 1.3 * t)),
                "knee_r": 0.26 * max(0.0, np.sin(2.0 * np.pi * 1.3 * t)),
                "abdomen_y": 0.08,
            },
        ),
        "peekaboo_body_rip_infighter": (
            "peek-a-boo slip inside with snappy alternating left-right body hooks",
            "infighter",
            2.6,
            lambda t, d: (
                0.35 * t / d,
                -0.14 * np.sin(2.0 * np.pi * 1.3 * t),
                h0 - 0.07 * (0.5 + 0.5 * np.sin(2.0 * np.pi * 1.3 * t)),
                -0.16 * np.sin(2.0 * np.pi * 1.3 * t),
            ),
            lambda t, d: {
                "abdomen_z": 0.38 * np.sin(2.0 * np.pi * 1.3 * t),
                "abdomen_y": 0.22,
                "abdomen_x": -0.15 * np.cos(2.0 * np.pi * 1.3 * t),
                "knee_l": 0.30,
                "knee_r": 0.30,
                "hip_y_l": -0.24,
                "hip_y_r": -0.24,
                "shoulder_x_l": 0.58 * max(0.0, np.sin(2.0 * np.pi * 1.3 * t)),
                "shoulder_z_l": -0.55 * max(0.0, np.sin(2.0 * np.pi * 1.3 * t)),
                "elbow_l": 0.45 * max(0.0, np.sin(2.0 * np.pi * 1.3 * t)),
                "shoulder_x_r": -0.62 * max(0.0, -np.sin(2.0 * np.pi * 1.3 * t)),
                "shoulder_z_r": 0.58 * max(0.0, -np.sin(2.0 * np.pi * 1.3 * t)),
                "elbow_r": -0.45 * max(0.0, -np.sin(2.0 * np.pi * 1.3 * t)),
            },
        ),
        "slip_counter_hook_infighter": (
            "outside slip under jab into explosive short lead hook and rear cross",
            "infighter",
            2.5,
            lambda t, d: (
                0.22 * t / d,
                0.18 * np.cos(2.0 * np.pi * 1.2 * t),
                h0 - 0.05 * max(0.0, np.cos(2.0 * np.pi * 1.2 * t)),
                0.22 * np.sin(2.0 * np.pi * 1.2 * t),
            ),
            lambda t, d: {
                "abdomen_z": 0.44 * np.sin(2.0 * np.pi * 1.2 * t),
                "abdomen_x": 0.22 * np.cos(2.0 * np.pi * 1.2 * t),
                "shoulder_x_l": 0.65 * max(0.0, np.sin(2.0 * np.pi * 1.2 * t)),
                "shoulder_z_l": -0.68 * max(0.0, np.sin(2.0 * np.pi * 1.2 * t)),
                "shoulder_z_r": 0.80 * max(0.0, -np.sin(2.0 * np.pi * 1.2 * t)),
                "elbow_r": -0.85 * max(0.0, -np.sin(2.0 * np.pi * 1.2 * t)),
                "hip_z_l": 0.16 * np.sin(2.0 * np.pi * 1.2 * t),
                "hip_z_r": -0.16 * np.sin(2.0 * np.pi * 1.2 * t),
            },
        ),
        "inside_shovel_combo_infighter": (
            "close-range step-in shovel hook to rear uppercut combo",
            "infighter",
            2.6,
            lambda t, d: (
                0.32 * t / d,
                0.08 * np.sin(2.0 * np.pi * 1.5 * t),
                h0 - 0.05,
                0.14 * np.sin(2.0 * np.pi * 1.5 * t),
            ),
            lambda t, d: {
                "abdomen_z": 0.34 * np.sin(2.0 * np.pi * 1.5 * t),
                "abdomen_y": 0.16,
                "shoulder_x_l": 0.62 * max(0.0, np.sin(2.0 * np.pi * 1.5 * t)),
                "shoulder_z_l": -0.52 * max(0.0, np.sin(2.0 * np.pi * 1.5 * t)),
                "elbow_l": 0.55 * max(0.0, np.sin(2.0 * np.pi * 1.5 * t)),
                "shoulder_x_r": -0.70 * max(0.0, -np.sin(2.0 * np.pi * 1.5 * t)),
                "shoulder_z_r": 0.55 * max(0.0, -np.sin(2.0 * np.pi * 1.5 * t)),
                "elbow_r": -0.60 * max(0.0, -np.sin(2.0 * np.pi * 1.5 * t)),
                "knee_l": 0.22,
                "knee_r": 0.22,
            },
        ),
        "overhand_cross_slugger": (
            "heavy stepping overhand right and follow-up left hook",
            "slugger",
            2.5,
            lambda t, d: (
                0.28 * t / d,
                -0.06 * np.sin(2.0 * np.pi * t / d),
                h0 - 0.04,
                0.24 * np.sin(2.0 * np.pi * 0.95 * t),
            ),
            lambda t, d: {
                "abdomen_z": 0.45 * np.sin(2.0 * np.pi * 0.95 * t),
                "abdomen_y": 0.14,
                "shoulder_x_r": -0.72 * max(0.0, np.sin(2.0 * np.pi * 0.95 * t)),
                "shoulder_z_r": 0.78 * max(0.0, np.sin(2.0 * np.pi * 0.95 * t)),
                "elbow_r": -0.75 * max(0.0, np.sin(2.0 * np.pi * 0.95 * t)),
                "shoulder_x_l": 0.60 * max(0.0, -np.sin(2.0 * np.pi * 0.95 * t)),
                "shoulder_z_l": -0.62 * max(0.0, -np.sin(2.0 * np.pi * 0.95 * t)),
            },
        ),
        "pressure_double_jab_swarmer": (
            "relentless forward double-jab into rear straight pressure",
            "swarmer",
            2.4,
            lambda t, d: (
                0.50 * t / d,
                0.04 * np.sin(2.0 * np.pi * 1.8 * t),
                h0 - 0.02,
                0.05 * np.sin(2.0 * np.pi * 1.8 * t),
            ),
            lambda t, d: {
                "abdomen_z": 0.28 * np.sin(2.0 * np.pi * 1.8 * t),
                "shoulder_z_l": -0.78 * max(0.0, np.sin(2.0 * np.pi * 2.4 * t)),
                "elbow_l": 0.80 * max(0.0, np.sin(2.0 * np.pi * 2.4 * t)),
                "shoulder_z_r": 0.82 * max(0.0, -np.sin(2.0 * np.pi * 1.2 * t)),
                "elbow_r": -0.82 * max(0.0, -np.sin(2.0 * np.pi * 1.2 * t)),
                "hip_y_l": -0.22 * np.sin(2.0 * np.pi * 1.5 * t),
                "hip_y_r": 0.22 * np.sin(2.0 * np.pi * 1.5 * t),
            },
        ),
        "circle_jab_outboxer": (
            "lateral circling off the center line with crisp lead jabs",
            "outboxer",
            2.6,
            lambda t, d: (0.10 * np.sin(2.0 * np.pi * t / d), 0.70 * t / d, h0, -0.18 * t / d),
            lambda t, d: {
                "hip_x_l": 0.22 * np.sin(2.0 * np.pi * 1.4 * t),
                "hip_x_r": -0.22 * np.sin(2.0 * np.pi * 1.4 * t),
                "shoulder_z_l": -0.75 * max(0.0, np.sin(2.0 * np.pi * 1.6 * t)),
                "elbow_l": 0.82 * max(0.0, np.sin(2.0 * np.pi * 1.6 * t)),
                "abdomen_z": 0.20 * np.sin(2.0 * np.pi * 1.6 * t),
            },
        ),
    }

    clips, descs, archs = {}, {}, {}
    for name, (desc, arch, dur, rfn, jfn) in specs.items():
        clips[name] = _make_clip(cfg, dur, rfn, jfn, m=m)
        descs[name] = desc
        archs[name] = arch
    return clips, descs, archs, order


def save_boxing_npz(
    out_path: str,
    clips: Mapping[str, np.ndarray],
    descriptions: Mapping[str, str],
    archetypes: Mapping[str, str],
    order: Sequence[str],
    ground: str = "sole",
) -> None:
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    np.savez_compressed(
        out_path,
        joint_order=np.array(order),
        fps=FPS,
        descriptions=json.dumps(dict(descriptions)),
        archetypes=json.dumps(dict(archetypes)),
        ground=ground,
        **clips,
    )


def discover_raw_captures(path: str) -> List[str]:
    """Return sorted capture file paths (.bvh/.json/.npz/.fbx) from a file or directory."""
    if not path or not os.path.exists(path):
        return []
    if os.path.isfile(path):
        return [path] if os.path.splitext(path)[1].lower() in SUPPORTED_EXTS else []
    found = [
        p for p in sorted(glob.glob(os.path.join(path, "*.*"))) if os.path.splitext(p)[1].lower() in SUPPORTED_EXTS
    ]
    return found


def main(argv: Sequence[str] | None = None) -> None:
    ap = argparse.ArgumentParser(description="Retarget local RGB MoCap captures into PoBox AMP clips (.npz).")
    ap.add_argument(
        "--input",
        default="",
        help="file or folder of .bvh / .json / .npz / .fbx captures (default: auto-scans clips/rgb_raw/)",
    )
    ap.add_argument("--starter-pack", action="store_true", help="include kinematic boxing/strafe starter clips")
    ap.add_argument("--models", default=os.path.join(HERE, "models", "v2"))
    ap.add_argument("--body", default="matt")
    ap.add_argument("--out", default=os.path.join(HERE, "clips", "boxing.npz"))
    ap.add_argument("--ground", default="sole", choices=["sole", "any"])
    ap.add_argument("--blender", default="", help="path to blender executable for .fbx captures")
    args = ap.parse_args(argv)

    cfg = json.load(open(os.path.join(args.models, f"{args.body}_policy_config.json"), encoding="utf-8"))
    order, lower, upper = list(cfg["joint_order"]), np.asarray(cfg["lower"]), np.asarray(cfg["upper"])

    clips: Dict[str, np.ndarray] = {}
    descs: Dict[str, str] = {}
    archs: Dict[str, str] = {}

    input_path = args.input or (RGB_RAW_DIR if os.path.isdir(RGB_RAW_DIR) else "")
    raw_paths = discover_raw_captures(input_path)

    if args.starter_pack or not raw_paths:
        c0, d0, a0, _ = synthesize_boxing_pack(args.models, args.body)
        clips.update(c0)
        descs.update(d0)
        archs.update(a0)

    for p in raw_paths:
        ext = os.path.splitext(p)[1].lower()
        stem = os.path.splitext(os.path.basename(p))[0]
        explicit_arch = ""
        if ext == ".bvh":
            row, clipped = retarget_bvh_any_rig(p, order, lower, upper)
        elif ext in (".json", ".npz"):
            row, clipped, explicit_arch = retarget_json_or_npz(p, order, lower, upper)
        elif ext == ".fbx":
            if not args.blender:
                raise SystemExit(f"{p} is .fbx: pass --blender <path-to-blender> to extract joints")
            jpath = extract_fbx_with_blender(p, args.blender)
            row, clipped, explicit_arch = retarget_json_or_npz(jpath, order, lower, upper)
        else:
            continue
        clips[stem] = row
        descs[stem] = f"rgb_mocap:{os.path.basename(p)}"
        archs[stem] = infer_archetype(stem, explicit_arch)
        print(f"[rgb_mocap] {stem}: {len(row) / FPS:.1f} s, {clipped:.1%} clipped, archetype={archs[stem]}")

    if not clips:
        raise SystemExit("no clips retargeted; pass --input <dir> or --starter-pack")
    save_boxing_npz(args.out, clips, descs, archs, order, ground=args.ground)
    print(f"wrote {args.out}: {len(clips)} clips, {sum(len(c) for c in clips.values()) / FPS:.1f} s total")


if __name__ == "__main__":
    main()
