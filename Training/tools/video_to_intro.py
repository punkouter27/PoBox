"""Reusable MP4-to-IntroClips motion-capture tool for PoBox corner walk-on animations.

Example:
    uv run --with mediapipe --with opencv-python python training/tools/video_to_intro.py \\
        --video "C:\\Users\\punko\\Downloads\\PXL_20261219_214014213.mp4" \\
        --name nick_intro --body nick --write-bytes \\
        --preview-mp4 nick_intro_preview.mp4 --contact-sheet nick_intro_contact_sheet.png
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import urllib.request

import mujoco
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from intro_clips import FPS, WINDOW, best_window, read, write, zeroed  # noqa: E402
from retarget_clips import check, place, rot, unit  # noqa: E402

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO = os.path.dirname(HERE)
CUSTOM_DIR = os.path.join(HERE, "clips", "custom_intros")
POSE_MODEL_DIR = os.path.join(HERE, "clips", "rgb_raw", "models")
POSE_MODEL_PATH = os.path.join(POSE_MODEL_DIR, "pose_landmarker_full.task")
POSE_MODEL_URL = (
    "https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_full/float16/latest/"
    "pose_landmarker_full.task"
)

# MediaPipe Pose 33-landmark indices
NOSE = 0
L_SH, R_SH = 11, 12
L_EL, R_EL = 13, 14
L_WR, R_WR = 15, 16
L_HIP, R_HIP = 23, 24
L_KNEE, R_KNEE = 25, 26
L_ANK, R_ANK = 27, 28
L_HEEL, R_HEEL = 29, 30
L_TOE, R_TOE = 31, 32


def _gaussian_smooth(arr: np.ndarray, sigma: float = 1.5) -> np.ndarray:
    """Zero-phase 1D Gaussian smoothing along axis 0 using pure NumPy."""
    if sigma <= 0.0 or len(arr) < 3:
        return arr
    radius = max(1, int(np.ceil(3.0 * sigma)))
    x = np.arange(-radius, radius + 1, dtype=np.float64)
    kernel = np.exp(-0.5 * (x / sigma) ** 2)
    kernel /= kernel.sum()
    padded = np.pad(arr, ((radius, radius), *([(0, 0)] * (arr.ndim - 1))), mode="edge")
    out = np.empty_like(arr, dtype=np.float64)
    flat_in = padded.reshape(padded.shape[0], -1)
    flat_out = out.reshape(out.shape[0], -1)
    for c in range(flat_in.shape[1]):
        flat_out[:, c] = np.convolve(flat_in[:, c], kernel, mode="valid")
    return out


def _interp_missing(arr: np.ndarray, valid: np.ndarray) -> np.ndarray:
    """Linearly interpolate frames where valid is False along axis 0."""
    if np.all(valid):
        return arr
    idx = np.arange(len(arr))
    good = idx[valid]
    if len(good) == 0:
        raise RuntimeError("No pose landmarks detected in any frame of the video.")
    out = arr.copy()
    flat = out.reshape(len(arr), -1)
    for c in range(flat.shape[1]):
        flat[:, c] = np.interp(idx, good, flat[good, c])
    return out


def extract_pose_landmarks(video_path: str) -> tuple[np.ndarray, np.ndarray, np.ndarray, float]:
    """Extract (world_xyz, image_xyz, visibility, src_fps) from an MP4 using MediaPipe Pose."""
    import cv2
    import mediapipe as mp

    cap = cv2.VideoCapture(video_path)
    if not cap.isOpened():
        raise FileNotFoundError(f"Could not open video: {video_path}")
    src_fps = float(cap.get(cv2.CAP_PROP_FPS) or 30.0)
    frames_rgb = []
    while True:
        ok, bgr = cap.read()
        if not ok:
            break
        frames_rgb.append(cv2.cvtColor(bgr, cv2.COLOR_BGR2RGB))
    cap.release()
    if not frames_rgb:
        raise RuntimeError(f"Video has 0 frames: {video_path}")

    n = len(frames_rgb)
    world = np.zeros((n, 33, 3), dtype=np.float64)
    img_lm = np.zeros((n, 33, 3), dtype=np.float64)
    vis = np.zeros((n, 33), dtype=np.float64)
    valid = np.zeros(n, dtype=bool)

    if hasattr(mp, "solutions") and hasattr(mp.solutions, "pose"):
        with mp.solutions.pose.Pose(
            static_image_mode=False,
            model_complexity=2,
            smooth_landmarks=True,
            min_detection_confidence=0.5,
            min_tracking_confidence=0.5,
        ) as pose:
            for i, rgb in enumerate(frames_rgb):
                res = pose.process(rgb)
                if res.pose_world_landmarks and res.pose_landmarks:
                    valid[i] = True
                    for k, lm in enumerate(res.pose_world_landmarks.landmark):
                        world[i, k] = (lm.x, lm.y, lm.z)
                    for k, lm in enumerate(res.pose_landmarks.landmark):
                        img_lm[i, k] = (lm.x, lm.y, lm.z)
                        vis[i, k] = lm.visibility
    else:
        from mediapipe.tasks import python as mp_python
        from mediapipe.tasks.python import vision

        os.makedirs(POSE_MODEL_DIR, exist_ok=True)
        if not os.path.exists(POSE_MODEL_PATH):
            print(f"Downloading MediaPipe pose landmarker to {POSE_MODEL_PATH} ...")
            urllib.request.urlretrieve(POSE_MODEL_URL, POSE_MODEL_PATH)
        opts = vision.PoseLandmarkerOptions(
            base_options=mp_python.BaseOptions(model_asset_path=POSE_MODEL_PATH),
            running_mode=vision.RunningMode.VIDEO,
            num_poses=1,
            min_pose_detection_confidence=0.5,
            min_pose_presence_confidence=0.5,
            min_tracking_confidence=0.5,
        )
        with vision.PoseLandmarker.create_from_options(opts) as landmarker:
            for i, rgb in enumerate(frames_rgb):
                mp_img = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
                ts_ms = int(round(i * 1000.0 / max(1.0, src_fps)))
                res = landmarker.detect_for_video(mp_img, ts_ms)
                if res.pose_world_landmarks and res.pose_landmarks:
                    valid[i] = True
                    for k, lm in enumerate(res.pose_world_landmarks[0]):
                        world[i, k] = (lm.x, lm.y, lm.z)
                    for k, lm in enumerate(res.pose_landmarks[0]):
                        img_lm[i, k] = (lm.x, lm.y, lm.z)
                        vis[i, k] = getattr(lm, "visibility", 1.0)

    world = _gaussian_smooth(_interp_missing(world, valid), sigma=1.5)
    img_lm = _gaussian_smooth(_interp_missing(img_lm, valid), sigma=1.5)
    vis = _interp_missing(vis, valid)
    return world, img_lm, vis, src_fps


def _wrap_and_disambiguate(
    joints: np.ndarray, order: list[str], lower: np.ndarray, upper: np.ndarray
) -> tuple[np.ndarray, float]:
    """Match intro_clips.retarget_wrapped: wrap into nearest range middle & disambiguate shoulder branch."""
    middle = 0.5 * (lower + upper)

    def wrap(q: np.ndarray, i: int) -> np.ndarray:
        return q - 2.0 * np.pi * np.round((q - middle[i]) / (2.0 * np.pi))

    def outside(q: np.ndarray, i: int) -> np.ndarray:
        return np.maximum(lower[i] - q, 0.0) + np.maximum(q - upper[i], 0.0)

    out = joints.copy()
    for i in range(len(order)):
        out[:, i] = wrap(out[:, i], i)
    for s in "lr":
        x, z = order.index(f"shoulder_x_{s}"), order.index(f"shoulder_z_{s}")
        ax, az = wrap(out[:, x] + np.pi, x), wrap(np.pi - out[:, z], z)
        other = outside(ax, x) + outside(az, z) < outside(out[:, x], x) + outside(out[:, z], z)
        out[other, x], out[other, z] = ax[other], az[other]
    clipped = float(np.mean((out < lower - 1e-6) | (out > upper + 1e-6)))
    return out.clip(lower, upper), clipped


def retarget_video_pose(
    world_mp: np.ndarray,
    img_lm: np.ndarray,
    src_fps: float,
    order: list[str],
    lower: np.ndarray,
    upper: np.ndarray,
) -> tuple[np.ndarray, dict[str, np.ndarray], float]:
    """Retarget MediaPipe 33-landmark sequences into PoBox 21-joint 50 Hz IntroClips rows."""
    # Map MediaPipe world (x right-of-image, y down, z away-from-camera) -> PoBox (+x forward toward camera, +y person's left, +z up)
    P = np.stack([-world_mp[..., 2], world_mp[..., 0], -world_mp[..., 1]], axis=-1)
    T = len(P)

    hip_mid = 0.5 * (P[:, L_HIP] + P[:, R_HIP])
    sh_mid = 0.5 * (P[:, L_SH] + P[:, R_SH])
    torso_up = unit(sh_mid - hip_mid)

    # Orthonormal pelvis frame: +y left (L_HIP - R_HIP), +x forward (y x up), +z up (x x y)
    py = unit(P[:, L_HIP] - P[:, R_HIP])
    px = unit(np.cross(py, torso_up))
    pz = unit(np.cross(px, py))
    pel = np.stack([px, py, pz], axis=-1)

    # Orthonormal torso frame: +y left (L_SH - R_SH), +x forward (y x up), +z up (x x y)
    ty = unit(P[:, L_SH] - P[:, R_SH])
    tx = unit(np.cross(ty, torso_up))
    tz = unit(np.cross(tx, ty))
    tor = np.stack([tx, ty, tz], axis=-1)

    into = lambda frame, v: np.einsum("tji,tj->ti", frame, v)

    q: dict[str, np.ndarray] = {}
    dirs: dict[str, np.ndarray] = {}

    # Abdomen: pel -> tor = Rz(z) Ry(y) Rx(x)
    A = np.swapaxes(pel, 1, 2) @ tor
    q["abdomen_z"], q["abdomen_y"], q["abdomen_x"] = (
        np.arctan2(A[:, 1, 0], A[:, 0, 0]),
        -np.arcsin(A[:, 2, 0].clip(-1.0, 1.0)),
        np.arctan2(A[:, 2, 1], A[:, 2, 2]),
    )

    leg_len = 0.0
    for s, hip_i, knee_i, ank_i, heel_i, toe_i, sh_i, el_i, wr_i, sign in (
        ("l", L_HIP, L_KNEE, L_ANK, L_HEEL, L_TOE, L_SH, L_EL, L_WR, 1.0),
        ("r", R_HIP, R_KNEE, R_ANK, R_HEEL, R_TOE, R_SH, R_EL, R_WR, -1.0),
    ):
        thigh_v = P[:, knee_i] - P[:, hip_i]
        shin_v = P[:, ank_i] - P[:, knee_i]
        leg_len += 0.5 * (
            float(np.median(np.linalg.norm(thigh_v, axis=-1))) + float(np.median(np.linalg.norm(shin_v, axis=-1)))
        )

        d = unit(into(pel, thigh_v))
        shin = unit(into(pel, shin_v))
        foot = unit(into(pel, P[:, toe_i] - P[:, heel_i]))

        z = -d
        # Knee hinge axis: cross(thigh, shin) points along +y in pelvis frame for natural forward knee bend.
        # Blend smoothly toward pelvis +y (0, 1, 0) when the knee is nearly straight (<10 deg) to avoid noise flips.
        bend_sin = np.linalg.norm(np.cross(d, shin), axis=-1)
        hinge = unit(np.cross(d, shin))
        # Flip if pointing opposite pelvis +y
        hinge = np.where((hinge[:, 1:2] < 0.0), -hinge, hinge)
        blend = np.clip((bend_sin - 0.08) / 0.14, 0.0, 1.0)[:, None]
        y = unit(blend * hinge + (1.0 - blend) * np.array([0.0, 1.0, 0.0]))
        y = unit(y - np.sum(y * z, axis=-1, keepdims=True) * z)
        x = unit(np.cross(y, z))

        q[f"hip_x_{s}"] = np.arctan2(y[:, 2], y[:, 1])
        q[f"hip_z_{s}"] = -np.arcsin(y[:, 0].clip(-1.0, 1.0))
        q[f"hip_y_{s}"] = np.arctan2(z[:, 0], x[:, 0])

        k = np.arctan2(-np.sum(shin * x, axis=-1), -np.sum(shin * z, axis=-1)).clip(0.0, None)
        q[f"knee_{s}"] = k

        th = np.stack([x, y, z], axis=-1)
        f_local = into(th @ rot(1, k), foot)
        # Neutral standing foot pitch in PoBox is ~0 rad forward along +x in shin frame
        q[f"ankle_y_{s}"] = np.arctan2(-f_local[:, 2], np.hypot(f_local[:, 0], f_local[:, 1]))
        q[f"ankle_x_{s}"] = np.zeros(T, dtype=np.float64)

        u = unit(into(tor, P[:, el_i] - P[:, sh_i]))
        w = unit(into(tor, P[:, wr_i] - P[:, el_i]))
        q[f"shoulder_x_{s}"] = np.arctan2(sign * u[:, 2], sign * u[:, 1])
        q[f"shoulder_z_{s}"] = np.arcsin((-sign * u[:, 0]).clip(-1.0, 1.0))
        q[f"elbow_{s}"] = -sign * np.arccos(np.sum(u * w, axis=-1).clip(-1.0, 1.0))

        dirs.update(
            {
                f"thigh_{s}": d,
                f"shin_{s}": shin,
                f"upper_arm_{s}": into(pel, P[:, el_i] - P[:, sh_i]),
            }
        )

    joints = np.stack([np.unwrap(q[n]) for n in order], axis=1)
    joints, clipped = _wrap_and_disambiguate(joints, order, lower, upper)

    # Image-space root sway (in leg lengths): horizontal hip midpoint drift scaled by image-space leg length
    img_hip_mid = 0.5 * (img_lm[:, L_HIP, :2] + img_lm[:, R_HIP, :2])
    img_leg = 0.5 * (
        np.linalg.norm(img_lm[:, L_HIP, :2] - img_lm[:, L_ANK, :2], axis=-1)
        + np.linalg.norm(img_lm[:, R_HIP, :2] - img_lm[:, R_ANK, :2], axis=-1)
    )
    scale = float(np.median(img_leg)) + 1e-6
    # +x image right -> -y PoBox (person's right), depth shift approximated as 0 for corner stay-in-place
    pos = np.zeros((T, 3), dtype=np.float64)
    pos[:, 1] = -(img_hip_mid[:, 0] - img_hip_mid[0, 0]) / scale
    pos[:, 2] = np.maximum(0.0, 1.0 - (img_hip_mid[:, 1] - img_hip_mid[0, 1]) / scale)

    # Normalize initial yaw so frame 0 faces +x
    yaw0 = np.arctan2(pel[0, 1, 0], pel[0, 0, 0])
    turn = rot(2, np.array(-yaw0))
    pel = turn @ pel
    quat = np.zeros((T, 4), dtype=np.float64)
    for i in range(T):
        mujoco.mju_mat2Quat(quat[i], pel[i].ravel())
        if i > 0 and quat[i] @ quat[i - 1] < 0.0:
            quat[i] *= -1.0

    # Resample from src_fps to 50 Hz
    src_t = np.arange(T, dtype=np.float64) / max(1.0, src_fps)
    dst_t = np.arange(0.0, src_t[-1], 1.0 / FPS)
    re = lambda a: np.stack([np.interp(dst_t, src_t, a[:, c]) for c in range(a.shape[1])], axis=1)
    rows = np.concatenate([re(pos), unit(re(quat)), re(joints)], axis=1).astype(np.float32)
    return rows, {k: unit(re(unit(v))) for k, v in dirs.items()}, clipped


def render_preview(
    video_path: str,
    start_s: float,
    window_rows: np.ndarray,
    model_xml: str,
    order: list[str],
    preview_mp4: str | None,
    contact_sheet: str | None,
) -> None:
    """Render side-by-side Original MP4 vs PoBox 3D MuJoCo boxer video and/or contact sheet."""
    import cv2

    m = mujoco.MjModel.from_xml_path(model_xml)
    d = mujoco.MjData(m)
    qpos = place(m, window_rows, order)

    cap = cv2.VideoCapture(video_path)
    src_fps = float(cap.get(cv2.CAP_PROP_FPS) or 30.0)
    src_frames = []
    while True:
        ok, bgr = cap.read()
        if not ok:
            break
        src_frames.append(bgr)
    cap.release()

    h = min(480, int(m.vis.global_.offheight or 480))
    w = min(480, int(m.vis.global_.offwidth or 480))
    renderer = mujoco.Renderer(m, height=h, width=w)
    cam = mujoco.MjvCamera()
    mujoco.mjv_defaultFreeCamera(m, cam)
    cam.lookat[:] = [0.0, 0.0, 0.92]
    cam.distance = 2.65
    cam.elevation = -8.0
    cam.azimuth = 180.0  # looking from +x toward origin (true front view of boxer facing +x)

    side_frames = []
    n_out = len(qpos)
    for i in range(n_out):
        t_rel = i / float(FPS)
        src_idx = min(len(src_frames) - 1, max(0, int(round((start_s + t_rel) * src_fps))))
        orig = src_frames[src_idx]
        # Center-crop 16:9 -> 1:1 (540x540) keeping the person centered
        oh, ow = orig.shape[:2]
        side = min(oh, ow)
        x0 = (ow - side) // 2
        y0 = (oh - side) // 2
        orig_sq = cv2.resize(orig[y0 : y0 + side, x0 : x0 + side], (w, h), interpolation=cv2.INTER_AREA)

        d.qpos[:28] = qpos[i]
        mujoco.mj_kinematics(m, d)
        cam.lookat[0] = float(qpos[i, 0])
        cam.lookat[1] = float(qpos[i, 1])
        renderer.update_scene(d, camera=cam)
        mj_rgb = renderer.render()
        mj_bgr = cv2.cvtColor(mj_rgb, cv2.COLOR_RGB2BGR)

        cv2.putText(
            orig_sq,
            f"Original MP4 (t={start_s + t_rel:.2f}s)",
            (14, 28),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.7,
            (255, 255, 255),
            2,
        )
        cv2.putText(
            mj_bgr,
            f"PoBox 3D ({os.path.splitext(os.path.basename(model_xml))[0].replace('_solo', '')})",
            (14, 28),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.7,
            (82, 217, 132),
            2,
        )
        side_frames.append(np.hstack([orig_sq, mj_bgr]))

    renderer.close()

    if contact_sheet:
        os.makedirs(os.path.dirname(os.path.abspath(contact_sheet)), exist_ok=True)
        picks = np.linspace(0, len(side_frames) - 1, 6, dtype=int)
        grid_rows = [
            np.hstack([side_frames[picks[0]], side_frames[picks[1]]]),
            np.hstack([side_frames[picks[2]], side_frames[picks[3]]]),
            np.hstack([side_frames[picks[4]], side_frames[picks[5]]]),
        ]
        sheet = cv2.resize(np.vstack(grid_rows), (1440, 1080), interpolation=cv2.INTER_AREA)
        cv2.imwrite(contact_sheet, sheet)
        print(f"wrote contact sheet: {contact_sheet}")

    if preview_mp4:
        os.makedirs(os.path.dirname(os.path.abspath(preview_mp4)), exist_ok=True)
        cmd = [
            "ffmpeg",
            "-y",
            "-loglevel",
            "error",
            "-f",
            "rawvideo",
            "-vcodec",
            "rawvideo",
            "-pix_fmt",
            "bgr24",
            "-s",
            f"{w * 2}x{h}",
            "-r",
            str(FPS),
            "-i",
            "-",
            "-an",
            "-c:v",
            "libx264",
            "-pix_fmt",
            "yuv420p",
            "-crf",
            "20",
            preview_mp4,
        ]
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        assert proc.stdin is not None
        for fr in side_frames:
            proc.stdin.write(fr.tobytes())
        proc.stdin.close()
        rc = proc.wait()
        if rc != 0:
            raise RuntimeError(f"ffmpeg failed ({rc})")
        print(f"wrote preview video: {preview_mp4}")


def main() -> None:
    ap = argparse.ArgumentParser(description="Extract a 5 s PoBox IntroClips animation from an MP4 video.")
    ap.add_argument("--video", required=True, help="Path to source MP4 video")
    ap.add_argument("--name", required=True, help="Clip name in IntroClips.bytes (e.g. nick_intro)")
    ap.add_argument("--body", default="nick", help="Boxer name for config/model check (default: nick)")
    ap.add_argument("--models", default=os.path.join(HERE, "models", "v3"), help="Solo MuJoCo models directory")
    ap.add_argument("--start", type=float, default=None, help="Optional manual window start in seconds")
    ap.add_argument("--preview-mp4", default=None, help="Optional side-by-side MP4 preview output path")
    ap.add_argument("--contact-sheet", default=None, help="Optional 6-frame contact sheet PNG output path")
    ap.add_argument(
        "--write-bytes", action="store_true", help="Also rebuild Assets/_Project/Data/Resources/IntroClips.bytes"
    )
    args = ap.parse_args()

    cfg_path = os.path.join(REPO, "Assets", "_Project", "Agents", "Boxers", args.body.title(), "config.json")
    cfg = json.load(open(cfg_path, encoding="utf-8"))
    order = cfg["joint_order"]
    lower, upper = np.array(cfg["lower"], dtype=np.float64), np.array(cfg["upper"], dtype=np.float64)
    model_xml = os.path.join(args.models, f"{args.body.lower()}_solo.xml")
    m = mujoco.MjModel.from_xml_path(model_xml)

    world_mp, img_lm, _, src_fps = extract_pose_landmarks(args.video)
    clip, dirs, clipped = retarget_video_pose(world_mp, img_lm, src_fps, order, lower, upper)

    n = int(WINDOW * FPS)
    if args.start is not None:
        s = max(0, min(len(clip) - n, int(round(args.start * FPS))))
        score, travel, turn = 0.0, 0.0, 0.0
    else:
        best = best_window(clip, order, anywhere=False)
        if best is None:
            best = best_window(clip, order, anywhere=True)
        assert best is not None, f"Video is shorter than {WINDOW}s ({len(clip) / FPS:.2f}s)"
        s, score, travel, turn = best

    win = zeroed(clip[s : s + n])
    e = check(m, place(m, win, order), {k: v[s : s + n] for k, v in dirs.items()}, order)
    print(
        f"{args.name}: src={len(clip) / FPS:.2f}s window={s / FPS:.2f}..{(s + n) / FPS:.2f}s "
        f"arms={score:.2f} walk={travel:.2f} turn={turn:.0f}deg clipped={clipped:.1%} "
        f"thigh={0.5 * (e['thigh_l'] + e['thigh_r']):.1f} shin={0.5 * (e['shin_l'] + e['shin_r']):.1f} "
        f"arm={0.5 * (e['upper_arm_l'] + e['upper_arm_r']):.1f}"
    )

    os.makedirs(CUSTOM_DIR, exist_ok=True)
    npz_path = os.path.join(CUSTOM_DIR, f"{args.name}.npz")
    np.savez(
        npz_path,
        rows=win,
        order=np.array(order),
        fps=np.array(FPS, dtype=np.int32),
        source_start_s=np.array(s / FPS, dtype=np.float32),
        window_s=np.array(WINDOW, dtype=np.float32),
        body=np.array(args.body),
    )
    print(f"saved custom clip: {npz_path}")

    if args.write_bytes:
        intro_bytes = os.path.join(REPO, "Assets", "_Project", "Data", "Resources", "IntroClips.bytes")
        if os.path.exists(intro_bytes):
            fps0, order0, clips = read(intro_bytes)
            assert order0 == order and int(fps0) == FPS
        else:
            clips = {}
        clips[args.name] = win
        write(intro_bytes, order, clips)
        print(f"updated {intro_bytes} ({len(clips)} clips)")

    if args.preview_mp4 or args.contact_sheet:
        render_preview(args.video, s / FPS, win, model_xml, order, args.preview_mp4, args.contact_sheet)


if __name__ == "__main__":
    main()
