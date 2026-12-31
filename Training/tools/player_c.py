"""C MuJoCo 4.1.0 exam & rollout harness for 112-input (and legacy 108-input) command-conditioned player policies.

    uv run --no-sync python Training/tools/player_c.py --name matt --policy Training/checkpoints/player6_matt/latest.pt
    uv run --no-sync python Training/tools/player_c.py --zero  # sanity-check zero-action baseline

Verifies balance, 4-direction movement, guard, and all 6 punch types in pure C MuJoCo:
    1. balance     stay upright for 5 s under trunk shoves with zero command
    2. move_*      track forward, backward, left strafe, right strafe while auto-facing target
    3. jab_l/r     left/right straight jab & cross pulses (R/T or Num 7/4)
    4. hook_l/r    left/right horizontal inward hook pulses (F/G or Num 8/5)
    5. upper_l/r   left/right rising uppercut pulses (V/B or Num 9/6)
    6. guard       guard command under shoves
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys

import mujoco
import numpy as np

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "tools"))
from eval_cmujoco import heading, yaw_of  # noqa: E402
from footwork_c import speed_limit  # noqa: E402

LEGACY_PLAYER_CMD = 5
LEGACY_PLAYER_OBS_DIM = 108
PLAYER_CMD = 9
PLAYER_OBS_DIM = 112


class PlayerWorld:
    """Single-world C MuJoCo harness matching PlayerEnv and Unity's MjBoxer 112-float (or legacy 108-float) contract."""

    def __init__(self, xml: str, cfg: dict, seed: int = 1, cmd_dim: int = PLAYER_CMD):
        self.cmd_dim = int(cmd_dim)
        self.m = m = mujoco.MjModel.from_xml_path(xml)
        speed_limit(m, "a_", cfg)
        self.d = mujoco.MjData(m)
        self.cfg = cfg
        self.rng = np.random.default_rng(seed)
        self.order = cfg["joint_order"]
        self.A = len(self.order)
        J, G, B, S = (
            mujoco.mjtObj.mjOBJ_JOINT,
            mujoco.mjtObj.mjOBJ_GEOM,
            mujoco.mjtObj.mjOBJ_BODY,
            mujoco.mjtObj.mjOBJ_SITE,
        )
        js = [mujoco.mj_name2id(m, J, "a_" + n) for n in self.order]
        self.jq = np.array([m.jnt_qposadr[j] for j in js])
        self.jv = np.array([m.jnt_dofadr[j] for j in js])
        self.pelvis = mujoco.mj_name2id(m, B, "a_pelvis")
        self.torso_body = mujoco.mj_name2id(m, B, "a_torso")
        self.head = mujoco.mj_name2id(m, G, "a_head_geom")
        self.glove = [mujoco.mj_name2id(m, G, f"a_glove_{s}") for s in "lr"]
        self.foot = [mujoco.mj_name2id(m, G, f"a_foot_{s}_geom") for s in "lr"]
        self.bag_head = mujoco.mj_name2id(m, S, "bag_head")
        self.bag_body = mujoco.mj_name2id(m, S, "bag_body")
        self.bag_geom = mujoco.mj_name2id(m, G, "bag_geom")
        self.cube_q, self.cube_v = [], []
        while (j := mujoco.mj_name2id(m, J, f"cube_{len(self.cube_q)}")) >= 0:
            self.cube_q.append(int(m.jnt_qposadr[j]))
            self.cube_v.append(int(m.jnt_dofadr[j]))
        self.key = m.key_qpos[0].copy()
        self.default = self.key[self.jq].copy()
        self.stand = float(self.key[2])
        self.lo, self.hi = np.array(cfg["lower"]), np.array(cfg["upper"])
        self.act_scale = np.array(cfg.get("action_scale_j", [cfg.get("action_scale", 0.5)] * self.A))
        self.act_clip = float(cfg.get("action_clip", 3.0))
        self.act_filter = float(cfg.get("action_filter", 0.0))
        self.ring_half = float(cfg.get("ring_half", 3.05))
        self.decim = int(cfg.get("control_decimation", 4))
        self.dt = m.opt.timestep * self.decim
        self.obs_state = bool(cfg.get("obs_state", False))
        self.reset()

    def reset(self) -> np.ndarray:
        mujoco.mj_resetData(self.m, self.d)
        self.d.qpos[:] = self.key
        self.d.qpos[2] = self.stand + 0.002
        self.d.qvel[:] = 0.0
        self.d.ctrl[:] = self.default
        mujoco.mj_forward(self.m, self.d)
        self.last = np.zeros(self.A)
        self.reserve = 1.0
        self.prev_head = self.target_head().copy()
        self.prev_glove = np.stack([self.d.geom_xpos[g].copy() for g in self.glove])
        self.head_vel = np.zeros(3)
        self.player_cmd = np.zeros(self.cmd_dim)
        return self.observe()

    def target_head(self) -> np.ndarray:
        if self.bag_head >= 0:
            return self.d.site_xpos[self.bag_head].copy()
        p = self.d.xpos[self.pelvis]
        return np.array([p[0] + 1.0, p[1], self.stand + 0.72])

    def target_body(self) -> np.ndarray:
        if self.bag_body >= 0:
            return self.d.site_xpos[self.bag_body].copy()
        p = self.d.xpos[self.pelvis]
        return np.array([p[0] + 1.0, p[1], self.stand + 0.25])

    def observe(self) -> np.ndarray:
        m, d = self.m, self.d
        mujoco.mj_kinematics(m, d)
        pos = d.xpos[self.pelvis]
        R = d.xmat[self.pelvis].reshape(3, 3)
        yaw = yaw_of(d.xquat[self.pelvis])
        lin_b = R.T @ d.qvel[0:3]
        ang_b = d.qvel[3:6]
        grav_b = -R[2]
        jp = d.qpos[self.jq] - self.default
        jv = d.qvel[self.jv]
        fc = np.zeros(2)
        for i, fg in enumerate(self.foot):
            gm = d.geom_xmat[fg].reshape(3, 3)
            sz = m.geom_size[fg]
            sole = d.geom_xpos[fg][2] - (abs(gm[2, 0]) * sz[0] + abs(gm[2, 1]) * sz[1] + abs(gm[2, 2]) * sz[2])
            fc[i] = 1.0 if sole < 0.005 else 0.0
        th, tb = self.target_head(), self.target_body()
        gl = [heading(d.geom_xpos[g] - pos, yaw) for g in self.glove]
        c, s = math.cos(yaw), math.sin(yaw)
        ring = np.array([-(c * pos[0] + s * pos[1]) / self.ring_half, -(-s * pos[0] + c * pos[1]) / self.ring_half])
        state = np.array([self.reserve, 0.0, 0.0]) if self.obs_state else np.zeros(3)
        obs = np.concatenate(
            [
                lin_b,
                ang_b,
                grav_b,
                jp,
                jv,
                self.last,
                fc,
                [pos[2]],
                heading(th - pos, yaw),
                heading(tb - pos, yaw),
                heading(self.head_vel - d.qvel[0:3], yaw),
                gl[0],
                gl[1],
                np.zeros(6),  # bag has no opponent gloves
                np.zeros(2),  # bag has no opponent facing
                ring,
                state,
                self.player_cmd,
            ]
        )
        return np.clip(obs, -100.0, 100.0).astype(np.float32)

    def step(self, action: np.ndarray, cmd: np.ndarray, shove_n: np.ndarray | None = None) -> dict:
        c = np.asarray(cmd, dtype=float).ravel()
        buf = np.zeros(self.cmd_dim, dtype=float)
        n = min(len(c), self.cmd_dim)
        buf[:n] = c[:n]
        self.player_cmd = buf
        a = np.clip(np.asarray(action, dtype=float), -self.act_clip, self.act_clip)
        if self.act_filter > 0.0:
            a = self.act_filter * self.last + (1.0 - self.act_filter) * a
        self.last = a
        target = np.clip(self.default + a * self.act_scale, self.lo, self.hi)
        for q0, v0 in zip(self.cube_q, self.cube_v):
            self.d.qpos[q0 : q0 + 7] = self.key[q0 : q0 + 7]
            self.d.qvel[v0 : v0 + 6] = 0.0
        self.d.xfrc_applied[self.torso_body, :3] = shove_n if shove_n is not None else 0.0
        for _ in range(self.decim):
            self.d.ctrl[: self.A] = target
            mujoco.mj_step(self.m, self.d)
        th = self.target_head()
        self.head_vel = (th - self.prev_head) / self.dt
        self.prev_head = th.copy()
        gl_now = np.stack([self.d.geom_xpos[g].copy() for g in self.glove])
        gl_vel = (gl_now - self.prev_glove) / self.dt
        self.prev_glove = gl_now
        pos = self.d.xpos[self.pelvis]
        R = self.d.xmat[self.pelvis].reshape(3, 3)
        yaw = yaw_of(self.d.xquat[self.pelvis])
        vel_h = heading(self.d.qvel[0:3], yaw)[:2]
        upright = float(R[2, 2])
        fell = bool(pos[2] < self.stand * 0.52 or upright < 0.35)
        head_pos = self.d.geom_xpos[self.head]
        gl_rel_h = np.stack([heading(gl_now[0] - head_pos, yaw), heading(gl_now[1] - head_pos, yaw)])
        gl_rel_z = np.array([float(gl_now[0][2] - head_pos[2]), float(gl_now[1][2] - head_pos[2])])
        gl_vel_h = np.stack([heading(gl_vel[0], yaw), heading(gl_vel[1], yaw)])
        abd_z_deg = float(np.rad2deg(self.d.qpos[self.jq[self.order.index("abdomen_z")]]))
        abd_y_deg = float(np.rad2deg(self.d.qpos[self.jq[self.order.index("abdomen_y")]]))
        return {
            "obs": self.observe(),
            "vel_h": vel_h,
            "upright": upright,
            "pelvis_z": float(pos[2]),
            "glove_vel": gl_vel,
            "glove_vel_h": gl_vel_h,
            "glove_pos": gl_now,
            "glove_rel_h": gl_rel_h,
            "glove_rel_z": gl_rel_z,
            "abd_z_deg": abd_z_deg,
            "abd_y_deg": abd_y_deg,
            "fell": fell,
        }


def load_policy(path: str):
    import torch

    ckpt = torch.load(path, map_location="cpu", weights_only=False)
    from ppo import ActorCritic, RunningMeanStd

    rms = RunningMeanStd(ckpt["obs_rms"]["mean"].shape[0], "cpu")
    rms.load_state_dict(ckpt["obs_rms"])
    w0 = ckpt["model"]["actor.0.weight"] if "actor.0.weight" in ckpt["model"] else ckpt["model"]["trunk.0.weight"]
    obs_dim = int(w0.shape[1])
    act_dim = int(ckpt["model"]["log_std"].shape[0])
    shared = "trunk.0.weight" in ckpt["model"]
    ac = ActorCritic(obs_dim, act_dim, shared=shared)
    ac.load_state_dict(ckpt["model"])
    ac.eval()

    def fn(obs: np.ndarray) -> np.ndarray:
        with torch.no_grad():
            x = rms.normalize(torch.from_numpy(obs).float())
            return ac.actor(x).numpy()

    fn.obs_dim = obs_dim
    return fn


def run_exam(xml: str, cfg: dict, policy_fn, solo_xml: str = "", cmd_dim: int | None = None) -> dict:
    if cmd_dim is None:
        od = getattr(policy_fn, "obs_dim", PLAYER_OBS_DIM)
        cmd_dim = max(LEGACY_PLAYER_CMD, int(od) - 103)
    w = PlayerWorld(xml, cfg, seed=7, cmd_dim=cmd_dim)
    w_move = PlayerWorld(solo_xml, cfg, seed=7, cmd_dim=cmd_dim) if solo_xml and os.path.exists(solo_xml) else w
    results = {"obs_dim": 103 + cmd_dim}

    # 1. Balance under shoves (5 s) + orthodox stance check (L & R hand heights tracked separately)
    obs = w.reset()
    fell = False
    blades, hinges, idle_lz, idle_rz = [], [], [], []
    for step in range(250):
        shove = np.array([-120.0, 40.0, 0.0]) if 60 <= step < 68 else None
        out = w.step(policy_fn(obs), np.zeros(cmd_dim), shove_n=shove)
        obs = out["obs"]
        if step >= 120:
            blades.append(out["abd_z_deg"])
            hinges.append(out["abd_y_deg"])
            idle_lz.append(float(out["glove_rel_z"][0]))
            idle_rz.append(float(out["glove_rel_z"][1]))
        fell = fell or out["fell"]
    results["balance"] = {
        "up": not fell,
        "pelvis_z": round(out["pelvis_z"], 3),
        "stance_blade_deg": round(float(np.mean(blades)), 1),
        "stance_hinge_deg": round(float(np.mean(hinges)), 1),
        "stance_hand_l_z": round(float(np.mean(idle_lz)), 3),
        "stance_hand_r_z": round(float(np.mean(idle_rz)), 3),
    }

    # 2. 4-direction movement on open floor (forward, backward, strafe left, strafe right)
    for key, target_v in (
        ("move_fwd", (0.6, 0.0)),
        ("move_back", (-0.45, 0.0)),
        ("move_strafe", (0.0, 0.4)),
        ("move_strafe_r", (0.0, -0.4)),
    ):
        obs = w_move.reset()
        v_errs, fell = [], False
        tv = np.array(target_v)
        for step in range(200):
            cmd = np.zeros(cmd_dim)
            cmd[0], cmd[1] = target_v[0], target_v[1]
            out = w_move.step(policy_fn(obs), cmd)
            obs = out["obs"]
            if step >= 50:
                v_errs.append(float(np.linalg.norm(out["vel_h"] - tv)))
            fell = fell or out["fell"]
        results[key] = {"up": not fell, "mean_v_err": round(float(np.mean(v_errs)), 3)}

    # 3. All 6 punch pulses: L/R jab, L/R hook, L/R uppercut
    punch_specs = [
        ("jab_l", 0, None),
        ("jab_r", 1, None),
    ]
    if cmd_dim >= PLAYER_CMD:
        punch_specs += [
            ("hook_l", 0, 5),
            ("hook_r", 1, 6),
            ("upper_l", 0, 7),
            ("upper_r", 1, 8),
        ]
    punch_trajs: dict[str, np.ndarray] = {}
    for label, idx, mod_ch in punch_specs:
        obs = w.reset()
        peak_cmd, peak_other, peak_inward, peak_up, fell = 0.0, 0.0, 0.0, 0.0, False
        peak_z, peak_twist, off_zs, traj = -1.0, 0.0, [], []
        for step in range(100):
            cmd = np.zeros(cmd_dim)
            if 20 <= step < 45:
                cmd[2 + idx] = 1.0
                if mod_ch is not None:
                    cmd[mod_ch] = 1.0
            out = w.step(policy_fn(obs), cmd)
            obs = out["obs"]
            spds = np.linalg.norm(out["glove_vel"], axis=-1)
            vh = out["glove_vel_h"][idx]
            if 20 <= step < 50:
                traj.append(out["glove_rel_h"][idx].copy())
                if float(spds[idx]) > peak_cmd:
                    peak_cmd = float(spds[idx])
                    peak_z = float(out["glove_rel_z"][idx])
                inward = float(-vh[1]) if idx == 0 else float(vh[1])
                peak_inward = max(peak_inward, inward)
                peak_up = max(peak_up, float(vh[2]))
                peak_other = max(peak_other, float(spds[1 - idx]))
                off_zs.append(float(out["glove_rel_z"][1 - idx]))
                if idx == 1:
                    peak_twist = max(peak_twist, out["abd_z_deg"])
                else:
                    peak_twist = min(peak_twist, out["abd_z_deg"])
            fell = fell or out["fell"]
        punch_trajs[label] = np.stack(traj) if traj else np.zeros((1, 3))
        results[label] = {
            "up": not fell,
            "peak_hand_mps": round(peak_cmd, 2),
            "peak_other_mps": round(peak_other, 2),
            "peak_inward_mps": round(peak_inward, 2),
            "peak_upward_mps": round(peak_up, 2),
            "punch_rel_z": round(peak_z, 3),
            "offhand_rel_z": round(float(np.mean(off_zs)), 3),
            "torso_twist_deg": round(peak_twist, 1),
        }
    if cmd_dim >= PLAYER_CMD:
        sep: dict[str, dict[str, float | bool]] = {}
        for side, sfx in (("left", "l"), ("right", "r")):
            tj, th, tu = punch_trajs[f"jab_{sfx}"], punch_trajs[f"hook_{sfx}"], punch_trajs[f"upper_{sfx}"]
            jh = float(np.sqrt(np.mean(np.sum((tj - th) ** 2, axis=-1))) * 100.0)
            ju = float(np.sqrt(np.mean(np.sum((tj - tu) ** 2, axis=-1))) * 100.0)
            hu = float(np.sqrt(np.mean(np.sum((th - tu) ** 2, axis=-1))) * 100.0)
            mn = min(jh, ju, hu)
            sep[side] = {
                "jab_vs_hook_cm": round(jh, 1),
                "jab_vs_upper_cm": round(ju, 1),
                "hook_vs_upper_cm": round(hu, 1),
                "min_pair_cm": round(mn, 1),
                "distinct_arcs": mn >= 6.0,
            }
        results["separation"] = sep
    # Legacy aliases for backwards compatibility
    results["punch_l"] = results["jab_l"]
    results["punch_r"] = results["jab_r"]

    # 4. Guard hold under shove
    obs = w.reset()
    fell = False
    for step in range(150):
        shove = np.array([-100.0, 0.0, 0.0]) if 50 <= step < 58 else None
        cmd = np.zeros(cmd_dim)
        cmd[4] = 1.0
        out = w.step(policy_fn(obs), cmd, shove_n=shove)
        obs = out["obs"]
        fell = fell or out["fell"]
    results["guard"] = {"up": not fell, "upright": round(out["upright"], 3)}
    return results


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", default="matt")
    ap.add_argument("--models", default=os.path.join(HERE, "models", "v3"))
    ap.add_argument("--policy", default="")
    ap.add_argument("--zero", action="store_true")
    args = ap.parse_args()

    xml = os.path.join(args.models, f"{args.name}_bag.xml")
    solo_xml = os.path.join(args.models, f"{args.name}_solo.xml")
    cfg = json.load(open(os.path.join(args.models, f"{args.name}_policy_config.json"), encoding="utf-8"))
    if args.policy:
        run_cfg = os.path.join(os.path.dirname(os.path.abspath(args.policy)), "latest_policy_config.json")
        if os.path.exists(run_cfg):
            rc = json.load(open(run_cfg, encoding="utf-8"))
            cfg["action_filter"] = float(rc.get("action_filter", cfg.get("action_filter", 0.35)))
        else:
            cfg["action_filter"] = float(cfg.get("action_filter", 0.35)) or 0.35
    if args.zero or not args.policy:
        fn = lambda obs: np.zeros(len(cfg["joint_order"]), dtype=np.float32)
    else:
        fn = load_policy(args.policy)
    res = run_exam(xml, cfg, fn, solo_xml=solo_xml)
    print(json.dumps(res, indent=2))


if __name__ == "__main__":
    main()
