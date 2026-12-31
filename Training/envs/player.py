"""Command-conditioned boxing humanoid environment for human 1P/2P/Bag control across all 8 boxers.

    python train_box.py --stage player --xml models/v3/matt_bag.xml --run-name player6_matt

Observation layout (112 floats, strictly appending after PoBox's 103-float contract & legacy 108-float layout):
    [0..99]    base boxing observation (BoxingEnv: pelvis, 21 joints, feet, target, gloves, ring)
    [100..102] fighter state (reserve, own daze share, opponent daze share) when obs_state=True, else 0
    [103..111] player commands (PLAYER_CMD = 9):
                 103: move_fwd  [-0.6, +1.0] m/s in heading frame (+ forward, - back)
                 104: move_lat  [-0.6, +0.6] m/s in heading frame (+ left, - right)
                 105: punch_l   {0, 1} any left punch trigger (jab, hook, or uppercut)
                 106: punch_r   {0, 1} any right punch trigger (jab/cross, hook, or uppercut)
                 107: guard     {0, 1} tight high guard / block command
                 108: hook_l    {0, 1} left hook modifier (when punch_l=1)
                 109: hook_r    {0, 1} right hook modifier (when punch_r=1)
                 110: upper_l   {0, 1} left uppercut modifier (when punch_l=1)
                 111: upper_r   {0, 1} right uppercut modifier (when punch_r=1)

Auto-facing: the humanoid always turns to keep facing the opponent/target while executing
commanded planar movement, 6 distinct punches (L/R jab, L/R hook, L/R uppercut), or guard.
Works on both bag models (K=1, e.g. models/v3/matt_bag.xml) and sparring models (K=2).
"""

from __future__ import annotations

import math
from typing import Dict

import mujoco
import torch
import warp as wp

from .boxing import to_heading
from .footwork import CMD
from .match import MatchEnv

PLAYER_CMD = 9  # move_fwd, move_lat, punch_l, punch_r, guard, hook_l, hook_r, upper_l, upper_r
PLAYER_OBS_DIM = 100 + CMD + PLAYER_CMD  # 112

# Command channel indices inside self.player_cmd (N, K, 9)
CH_FWD, CH_LAT, CH_PUNCH_L, CH_PUNCH_R, CH_GUARD = 0, 1, 2, 3, 4
CH_HOOK_L, CH_HOOK_R, CH_UPPER_L, CH_UPPER_R = 5, 6, 7, 8

# Command limits (m/s) shared with Unity's PlayerCommandInput
FWD_MIN, FWD_MAX = -0.6, 1.0
LAT_MAX = 0.6
PUNCH_WINDOW_S = 0.45


class PlayerEnv(MatchEnv):
    """Unified balance + auto-face + move + left/right punch + guard environment."""

    TERMS = [
        "alive",
        "upright",
        "height",
        "face",
        "track",
        "steps",
        "punch_cmd",
        "punch_hit",
        "punch_form",
        "retract",
        "punch_disc",
        "guard_hands",
        "guard_cmd",
        "stance_pose",
        "block",
        "taken",
        "arms",
        "legs",
        "stance",
        "lin_z",
        "ang",
        "act",
        "rate",
        "energy",
        "qvel",
        "limit",
        "slip",
        "lean",
        "fall",
    ]
    MODE = "player"

    def __init__(
        self,
        xml_path: str,
        num_envs: int,
        disturb: float = 1.0,
        shove_every_s: float = 3.5,
        shove_hi: float = 28.0,
        cmd_fwd_max: float = FWD_MAX,
        cmd_lat_max: float = LAT_MAX,
        punch_w: float = 3.0,
        guard_w: float = 0.8,
        **kw,
    ):
        self.disturb = float(disturb)
        self.shove_every_s = float(shove_every_s)
        self.shove_hi = float(shove_hi)
        self.cmd_fwd_max = float(cmd_fwd_max)
        self.cmd_lat_max = float(cmd_lat_max)
        self.punch_w = float(punch_w)
        self.guard_w = float(guard_w)
        kw.setdefault("nconmax", 96)
        kw.setdefault("njmax", 384)
        super().__init__(xml_path, num_envs, **kw)

    def _init_extra(self) -> None:
        super()._init_extra()
        N, K, dev, m = self.N, self.K, self.device, self.m
        self.obs_dim = self.base_obs_dim + CMD + PLAYER_CMD
        z = lambda *shape: torch.zeros(*shape, device=dev)
        L = lambda x: torch.tensor(x, device=dev, dtype=torch.long)

        self.player_cmd = z(N, K, PLAYER_CMD)
        self.cmd_timer = z(N, K)  # seconds left before re-sampling movement/guard
        self.punch_timer = z(N, K, 2)  # seconds left in active [L, R] punch window
        self.punch_hit_this_cmd = torch.zeros(N, K, 2, dtype=torch.bool, device=dev)
        self.retract_timer = z(N, K, 2)  # seconds left in post-punch snap-back retraction window
        self.air = z(N, K, 2)
        self.was_down = torch.ones(N, K, 2, dtype=torch.bool, device=dev)

        # Shove disturbance buffers (same physical impulse model as FootworkEnv)
        self.xfrc = wp.to_torch(self.dw.xfrc_applied)
        self.b_torso = [mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_BODY, p + "torso") for p in ("a_", "b_")[:K]]
        self.shove_left = z(N, K)
        self.shove_force = z(N, K, 3)
        self.frail = torch.tensor([min(1.0, float(c.get("strength", 1.0))) for c in self.cfgs], device=dev)
        self.quick = torch.tensor([float(c.get("speed", 1.0)) for c in self.cfgs], device=dev)

        order = self.cfg["joint_order"]
        self.arm_l_idx = L(
            [i for i, n in enumerate(order) if n.endswith("_l") and n.split("_")[0] in ("shoulder", "elbow")]
        )
        self.arm_r_idx = L(
            [i for i, n in enumerate(order) if n.endswith("_r") and n.split("_")[0] in ("shoulder", "elbow")]
        )
        self.arm_idx = L([i for i, n in enumerate(order) if n.split("_")[0] in ("abdomen", "shoulder", "elbow")])
        self.idx_abd_z = order.index("abdomen_z")
        self.idx_abd_y = order.index("abdomen_y")
        self.idx_shx_l = order.index("shoulder_x_l")
        self.idx_shx_r = order.index("shoulder_x_r")
        self.idx_shz_l = order.index("shoulder_z_l")
        self.idx_shz_r = order.index("shoulder_z_r")
        self.idx_elb_l = order.index("elbow_l")
        self.idx_elb_r = order.index("elbow_r")
        self.idx_knee_l = order.index("knee_l")
        self.idx_knee_r = order.index("knee_r")

        # Orthodox boxing guard pockets in own head-relative heading frame: [fwd, left, up_from_head]
        # Lead left glove sits slightly forward at cheekbone height; rear right glove stays glued to right jaw.
        self.stance_pocket_l = torch.tensor([0.24, 0.08, -0.05], device=dev)
        self.stance_pocket_r = torch.tensor([0.14, -0.15, -0.04], device=dev)
        # Tighter high-shell pockets when actively holding Guard
        self.guard_pocket_l = torch.tensor([0.20, 0.09, -0.02], device=dev)
        self.guard_pocket_r = torch.tensor([0.17, -0.10, -0.02], device=dev)

        # Telemetry accumulators (mirrors FootworkEnv's _f/_ft)
        self._f = {
            k: torch.zeros((), device=dev)
            for k in (
                "steps",
                "done_n",
                "ret_sum",
                "len_sum",
                "fell_sum",
                "up_sum",
                "power_sum",
                "cmd_v_err",
                "cmd_face_err",
                "cmd_punches",
                "cmd_hits",
                "uncommanded_hits",
                "guard_steps",
            )
        }
        self._ft = {t: torch.zeros((), device=dev) for t in self.TERMS}

    def _sample_commands(self, mask: torch.Tensor, in_range: torch.Tensor | None = None) -> None:
        """Draw diverse human-like boxing commands for masked (N, K) fighters.

        When in_range is provided, punch commands fire preferentially when Bob is within arm's reach
        of the bag/opponent (50% punches) while far-away states bias toward locomotion (60% move) so
        the policy gets rich signal for both open-floor footwork and crisp in-range strikes.
        """
        N, K, dev = self.N, self.K, self.device
        u = self._u(N, K)
        if in_range is None:
            in_range = torch.ones(N, K, dtype=torch.bool, device=dev)

        # In range: 10% idle, 30% move, 12% guard, 48% punches (8% each: L/R jab, L/R hook, L/R uppercut)
        # Far away: 10% idle, 64% move (all 4 directions including backup), 14% guard, 12% punches (2% each)
        is_idle = u < 0.10
        is_guard = torch.where(in_range, (u >= 0.40) & (u < 0.52), (u >= 0.74) & (u < 0.88))
        is_punch = torch.where(in_range, u >= 0.52, u >= 0.88)
        p_pick = self._u(N, K)
        is_jab_l = is_punch & (p_pick < 1.0 / 6.0)
        is_jab_r = is_punch & (p_pick >= 1.0 / 6.0) & (p_pick < 2.0 / 6.0)
        is_hook_l = is_punch & (p_pick >= 2.0 / 6.0) & (p_pick < 3.0 / 6.0)
        is_hook_r = is_punch & (p_pick >= 3.0 / 6.0) & (p_pick < 4.0 / 6.0)
        is_upper_l = is_punch & (p_pick >= 4.0 / 6.0) & (p_pick < 5.0 / 6.0)
        is_upper_r = is_punch & (p_pick >= 5.0 / 6.0)
        is_pl = is_jab_l | is_hook_l | is_upper_l
        is_pr = is_jab_r | is_hook_r | is_upper_r

        fwd = self._u(N, K, lo=FWD_MIN, hi=self.cmd_fwd_max) * self.quick.view(1, K)
        lat = self._u(N, K, lo=-self.cmd_lat_max, hi=self.cmd_lat_max) * self.quick.view(1, K)
        # Half of move commands are pure cardinal keyboard presses (fwd, back, left strafe, right strafe)
        # so WASD / Arrow keys track crisply in every single direction without falling or stalling.
        card = self._u(N, K) < 0.55
        c_dir = self._u(N, K)
        c_mag = self._u(N, K, lo=0.55, hi=1.0) * self.quick.view(1, K)
        c_fwd = torch.where(
            c_dir < 0.25,
            c_mag * self.cmd_fwd_max,
            torch.where(c_dir < 0.50, c_mag * FWD_MIN, torch.zeros_like(c_mag)),
        )
        c_lat = torch.where(
            (c_dir >= 0.50) & (c_dir < 0.75),
            c_mag * self.cmd_lat_max,
            torch.where(c_dir >= 0.75, -c_mag * self.cmd_lat_max, torch.zeros_like(c_mag)),
        )
        fwd = torch.where(card, c_fwd, fwd)
        lat = torch.where(card, c_lat, lat)
        # Idle -> zero move; guard -> half-speed defensive footwork or still; punch -> gentle step-in or planted
        fwd = torch.where(is_idle, torch.zeros_like(fwd), fwd)
        lat = torch.where(is_idle, torch.zeros_like(lat), lat)
        fwd = torch.where(is_guard, fwd * 0.45, fwd)
        lat = torch.where(is_guard, lat * 0.45, lat)
        step_in = (self._u(N, K) < 0.45).float()
        fwd = torch.where(is_pl | is_pr, step_in * self._u(N, K, lo=0.0, hi=0.40), fwd)
        lat = torch.where(is_pl | is_pr, step_in * self._u(N, K, lo=-0.20, hi=0.20), lat)

        new_cmd = torch.stack(
            [
                fwd,
                lat,
                is_pl.float(),
                is_pr.float(),
                is_guard.float(),
                is_hook_l.float(),
                is_hook_r.float(),
                is_upper_l.float(),
                is_upper_r.float(),
            ],
            -1,
        )
        new_timer = torch.where(
            is_pl | is_pr,
            self._u(N, K, lo=0.8, hi=1.6),
            self._u(N, K, lo=1.5, hi=3.2),
        )
        new_pt = torch.stack(
            [
                torch.where(is_pl, torch.full((N, K), PUNCH_WINDOW_S, device=dev), torch.zeros(N, K, device=dev)),
                torch.where(is_pr, torch.full((N, K), PUNCH_WINDOW_S, device=dev), torch.zeros(N, K, device=dev)),
            ],
            -1,
        )

        m3 = mask[..., None]
        self.player_cmd = torch.where(m3, new_cmd, self.player_cmd)
        self.cmd_timer = torch.where(mask, new_timer, self.cmd_timer)
        self.punch_timer = torch.where(m3, new_pt, self.punch_timer)
        self.punch_hit_this_cmd = torch.where(m3, torch.zeros_like(self.punch_hit_this_cmd), self.punch_hit_this_cmd)

    def _apply_reset(self, mask: torch.Tensor) -> None:
        super()._apply_reset(mask)
        # On a bag model (K=1), vary Bob's starting distance from the bag (0.65 m to 1.85 m) so half of
        # episodes begin in punching range and half begin with open floor ahead to walk into range.
        if self.K == 1 and not self.spar:
            far_start = self._u(self.N) < 0.5
            x_off = torch.where(far_start, self._u(self.N, lo=-1.10, hi=-0.35), self._u(self.N, lo=-0.15, hi=0.08))
            y_off = self._u(self.N, lo=-0.35, hi=0.35)
            r0 = self.root_q[0]
            self.qpos[:, r0] = torch.where(mask, self.qpos[:, r0] + x_off, self.qpos[:, r0])
            self.qpos[:, r0 + 1] = torch.where(mask, self.qpos[:, r0 + 1] + y_off, self.qpos[:, r0 + 1])
            in_range = (~far_start)[:, None]
        else:
            in_range = torch.ones(self.N, self.K, dtype=torch.bool, device=self.device)
        m1 = mask[:, None].expand(self.N, self.K)
        self._sample_commands(m1, in_range=in_range)
        self.shove_left = torch.where(m1, torch.zeros_like(self.shove_left), self.shove_left)
        self.retract_timer = torch.where(m1[..., None], torch.zeros_like(self.retract_timer), self.retract_timer)
        self.air = torch.where(m1[..., None], torch.zeros_like(self.air), self.air)
        self.was_down = torch.where(m1[..., None], torch.ones_like(self.was_down), self.was_down)

    def _observe(self, g) -> torch.Tensor:
        self.obs_dim = self.base_obs_dim + CMD
        base = super()._observe(g)  # (N*K, 103)
        self.obs_dim = self.base_obs_dim + CMD + PLAYER_CMD
        cmd = self.player_cmd.reshape(-1, PLAYER_CMD)
        return torch.cat([base, cmd], -1)

    def _shove(self) -> None:
        if self.disturb <= 0.0:
            return
        N, K = self.N, self.K
        start = (self._u(N, K) < self.dt / self.shove_every_s) & (self.shove_left <= 1e-6)
        ang = self._u(N, K, lo=-math.pi, hi=math.pi)
        secs = self._u(N, K, lo=0.10, hi=0.20)
        newtons = self._u(N, K, lo=8.0, hi=self.shove_hi) * self.disturb * self.frail.view(1, K) / secs
        force = torch.stack([torch.cos(ang), torch.sin(ang), torch.zeros_like(ang)], -1) * newtons[..., None]
        self.shove_force = torch.where(start[..., None], force, self.shove_force)
        self.shove_left = torch.where(start, secs, (self.shove_left - self.dt).clamp_min(0.0))
        for k in range(K):
            self.xfrc[:, self.b_torso[k], :3] = self.shove_force[:, k] * (self.shove_left[:, k] > 1e-6).float()[:, None]

    def step(self, action: torch.Tensor):
        N, K, A = self.N, self.K, self.A
        if self.C:
            self.qpos[:, self.cube_qi] = self.cube_park[None].expand(N, -1, -1)
            self.qvel.index_fill_(1, self.cube_vi.flatten(), 0.0)
        action = self._take(action)
        self._drive(action)
        if self.push_on:
            for k in range(K):
                self.xfrc[:, self.b_torso_i[k]] = self.push[:, k]
        self._shove()
        self._physics_step()
        self.step_count = self.step_count + 1.0

        g = self._geometry()
        lin_w, lin_b, ang_b, grav_b = self._base(g)
        pos, yaw = g["pos"], g["yaw"]
        upright = -grav_b[..., 2]

        # ---- punch detection (same geometry as BoxingEnv) ----
        glove = g["glove"]  # (N, K, 2, 3)
        v_glove = (glove - self.prev_glove) / self.dt
        self.head_vel = (g["t_head"] - self.prev_head) / self.dt
        v_head = self.head_vel[:, :, None]
        v_body = ((g["t_body"] - self.prev_body) / self.dt)[:, :, None]
        ax = g["t_axis"][:, :, None]

        def to_zone(centre, half):
            c = centre[:, :, None]
            along = ((glove - c) * ax).sum(-1)
            along = torch.minimum(torch.maximum(along, -half * torch.ones_like(along)), half * torch.ones_like(along))
            to = c + ax * along[..., None] - glove
            d = to.norm(dim=-1)
            return d, to / d.clamp_min(1e-4)[..., None]

        d_head, n_head = to_zone(g["t_head"], g["t_half_head"])
        d_body, n_body = to_zone(g["t_body"], g["t_half"])
        gap = torch.stack([d_head - self.r_glove - g["t_r_head"], d_body - self.r_glove - g["t_r_body"]], -1)
        rel = torch.stack([((v_glove - v_head) * n_head).sum(-1), ((v_glove - v_body) * n_body).sum(-1)], -1)
        own = torch.stack([(v_glove * n_head).sum(-1), (v_glove * n_body).sum(-1)], -1)
        closing = torch.minimum(rel, own)
        speed = torch.maximum(closing, self.prev_closing).clamp(0.0, self.hit_cap)
        self.prev_closing = closing

        zone = gap.argmin(-1)  # (N, K, 2): 0 head, 1 body
        nearest = gap.min(-1).values
        arriving = speed.gather(-1, zone[..., None]).squeeze(-1)
        self.cool = (self.cool - self.dt).clamp_min(0.0)
        landed = (nearest < 0.012) & self.armed & (arriving > 1.0) & (self.cool <= 0.0)  # (N, K, 2)
        self.armed = (self.armed & ~landed) | (nearest > self.rearm_m)
        self.cool = torch.where(landed, torch.full_like(self.cool, 0.25), self.cool)

        # ---- blocks & taken (for K=2 sparring) ----
        blocked = torch.zeros(N, K, device=self.device)
        taken = torch.zeros(N, K, device=self.device)
        if K == 2:
            to_head = landed & (zone == 0)
            # Check if defender's glove/forearm intercepted incoming head shot
            head_spd = arriving * to_head.float()
            taken = head_spd.sum(-1).flip(1) + 0.7 * (arriving * (landed & (zone == 1)).float()).sum(-1).flip(1)
            if self.block_w > 0.0:
                blocked = (self.block_w * (self.player_cmd[..., CH_GUARD] > 0.5).float()) * (
                    (nearest < 0.12) & (arriving > 1.5)
                ).float().sum(-1).flip(1)

        # ---- movement & facing geometry ----
        vel_h = to_heading(lin_w, yaw)[..., :2]  # (N, K, 2)
        cmd_v = self.player_cmd[..., :2]
        v_err = (vel_h - cmd_v).norm(dim=-1)
        moving_now = (cmd_v.norm(dim=-1) > 0.10).float()
        still = 1.0 - moving_now

        to_t = g["t_body"] - pos
        off = torch.atan2(to_t[..., 1], to_t[..., 0]) - yaw
        off = torch.atan2(torch.sin(off), torch.cos(off)).abs()

        p_cmd = self.player_cmd[..., CH_PUNCH_L : CH_PUNCH_R + 1]  # (N, K, 2)
        any_punch = (p_cmd.sum(-1) > 0.5).float()
        guard_on = (self.player_cmd[..., CH_GUARD] > 0.5).float()

        contact = g["foot_contact"]
        foot_v = (g["foot_xy"] - self.prev_foot_xy) / self.dt
        jp = self.qpos[:, self.jq]
        jv = self.qvel[:, self.jv]
        tau = self.act_force.reshape(N, K, A)
        self._spend(tau, jv)
        away = jp - self.default_joint

        # ---- rewards ----
        r: Dict[str, torch.Tensor] = {}
        r["alive"] = torch.full((N, K), 0.20, device=self.device)
        r["upright"] = 0.30 * upright.clamp_min(0.0)
        r["height"] = -1.2 * (self.stand_height - 0.08 - pos[..., 2]).clamp_min(0.0)
        r["face"] = 0.45 * (torch.cos(off) + torch.exp(-((off / 0.22) ** 2)))

        # Velocity tracking across all 4 directions (stronger when moving + linear anti-stall slope so
        # AMP / stance shaping can never trap Bob standing still when the human presses WASD/Arrows)
        track_scale = (1.25 + 1.55 * moving_now) * (1.0 - 0.30 * any_punch)
        r["track"] = track_scale * (
            0.5 * torch.exp(-((v_err / 0.5) ** 2)) + 0.5 * torch.exp(-((v_err / 0.2) ** 2))
        ) - 0.65 * moving_now * (1.0 - any_punch) * (v_err - 0.15).clamp_min(0.0)

        # Crisp foot steps when moving
        self.air = self.air + self.dt * (~contact).float()
        foot_land = contact & ~self.was_down
        r["steps"] = 0.9 * ((self.air - 0.20) * foot_land.float()).sum(-1) * moving_now
        self.air = torch.where(contact, torch.zeros_like(self.air), self.air)
        self.was_down = contact

        # Commanded punching — real boxing biomechanics (jab & cross kinetic chain):
        # 1) Head/chin-prioritized closing speed (prevents low stiff belly pokes)
        head_close = closing[..., 0].clamp(0.0, 8.0)  # (N, K, 2)
        body_close = closing[..., 1].clamp(0.0, 8.0)
        best_closing = torch.maximum(head_close, 0.45 * body_close)
        not_yet_hit = (~self.punch_hit_this_cmd).float()
        r["punch_cmd"] = self.punch_w * 0.34 * (p_cmd * not_yet_hit * best_closing).sum(-1)

        # 2) Sparse landing bonus (head/chin clean strikes pay 1.8x vs body)
        cmd_landed = landed & (p_cmd > 0.5)
        zone_mult = torch.where(zone == 0, 1.8, 1.0)
        r["punch_hit"] = self.punch_w * 2.6 * (cmd_landed.float() * arriving * zone_mult).sum(-1)
        self.punch_hit_this_cmd = self.punch_hit_this_cmd | cmd_landed

        # 3) Biomechanical kinetic chain for all 6 punch types (L/R jab, L/R hook, L/R uppercut):
        own_head = g["own_head"]  # (N, K, 3)
        gl_h = to_heading(glove[:, :, 0] - own_head, yaw)
        gr_h = to_heading(glove[:, :, 1] - own_head, yaw)
        vgl_h = to_heading(v_glove[:, :, 0], yaw)  # heading-frame glove velocity [fwd, +left, +up]
        vgr_h = to_heading(v_glove[:, :, 1], yaw)
        abd_z = jp[..., self.idx_abd_z]
        abd_zv = jv[..., self.idx_abd_z]
        abd_y = jp[..., self.idx_abd_y]
        shx_l = jp[..., self.idx_shx_l]
        shx_r = jp[..., self.idx_shx_r]
        shz_l = jp[..., self.idx_shz_l]
        shz_r = jp[..., self.idx_shz_r]
        elb_l = jp[..., self.idx_elb_l]
        elb_r = jp[..., self.idx_elb_r]
        knee_l = jp[..., self.idx_knee_l]
        knee_r = jp[..., self.idx_knee_r]

        def funnel(err: torch.Tensor, tight: float, wide: float) -> torch.Tensor:
            return 0.55 * torch.exp(-((err / tight) ** 2)) + 0.45 * torch.exp(-((err / wide) ** 2))

        pl_on = p_cmd[..., 0] * not_yet_hit[..., 0]
        pr_on = p_cmd[..., 1] * not_yet_hit[..., 1]
        hook_l_on = (self.player_cmd[..., CH_HOOK_L] > 0.5).float() * pl_on
        hook_r_on = (self.player_cmd[..., CH_HOOK_R] > 0.5).float() * pr_on
        upper_l_on = (self.player_cmd[..., CH_UPPER_L] > 0.5).float() * pl_on
        upper_r_on = (self.player_cmd[..., CH_UPPER_R] > 0.5).float() * pr_on
        jab_l_on = pl_on * (1.0 - hook_l_on) * (1.0 - upper_l_on)
        jab_r_on = pr_on * (1.0 - hook_r_on) * (1.0 - upper_r_on)
        fwd_drive = funnel(abd_y - 0.16, 0.18, 0.50)

        # Penalize low straight/hook punches, backward whole-body lean-back, and telegraphing behind shoulders.
        head_over_hips_x = to_heading(own_head - pos, yaw)[..., 0]
        lean_back_pen = (0.02 - head_over_hips_x).clamp_min(0.0)
        flare_l = (-0.02 - gl_h[..., 0]).clamp_min(0.0)
        flare_r = (-0.02 - gr_h[..., 0]).clamp_min(0.0)
        jab_low_pen = (-0.18 - gl_h[..., 2]).clamp_min(0.0)
        cross_low_pen = (-0.18 - gr_h[..., 2]).clamp_min(0.0)
        upper_low_pen_l = (-0.36 - gl_h[..., 2]).clamp_min(0.0)
        upper_low_pen_r = (-0.36 - gr_h[..., 2]).clamp_min(0.0)

        # Left Jab (R / Num7): straight chin-height forward snap, bladed lead shoulder (minimal lateral hook flare)
        jab_h = funnel(gl_h[..., 2] - (-0.06), 0.14, 0.42)
        jab_ext = funnel(elb_l - (-0.20), 0.40, 1.10)
        jab_twist = funnel(abd_z - (-0.42), 0.28, 0.70)
        jab_fwd = 0.22 * vgl_h[..., 0].clamp(0.0, 6.0)
        jab_form = jab_l_on * (
            0.55 * jab_h
            + 0.65 * jab_ext
            + jab_fwd
            + 0.30 * jab_twist
            + 0.25 * fwd_drive
            - 0.12 * vgl_h[..., 1].abs().clamp(0.0, 5.0)
            - 1.2 * jab_low_pen
            - 1.8 * lean_back_pen
            - 1.6 * flare_l
        )

        # Right Cross (T / Num4): straight chin-height forward snap, +abd_z rear torso whip
        cross_h = funnel(gr_h[..., 2] - (-0.06), 0.14, 0.42)
        cross_ext = funnel(elb_r - 0.20, 0.40, 1.10)
        cross_twist = funnel(abd_z - 0.42, 0.28, 0.70)
        cross_under_rot = (0.26 - abd_z).clamp_min(0.0)
        cross_whip = 0.18 * abd_zv.clamp(0.0, 4.0)
        cross_fwd = 0.22 * vgr_h[..., 0].clamp(0.0, 6.0)
        cross_form = jab_r_on * (
            0.55 * cross_h
            + 0.65 * cross_ext
            + cross_fwd
            + 0.70 * cross_twist
            + cross_whip
            + 0.25 * fwd_drive
            - 0.12 * vgr_h[..., 1].abs().clamp(0.0, 5.0)
            - 1.2 * cross_low_pen
            - 1.8 * lean_back_pen
            - 1.6 * flare_r
            - 0.9 * cross_under_rot
        )

        # Left Hook (F / Num8): ~85 deg bent elbow (never straight), wide horizontal chin-height inward sweep (-y)
        hook_l_h = funnel(gl_h[..., 2] - (-0.05), 0.14, 0.40)
        hook_l_bend = funnel(elb_l - (-1.45), 0.30, 0.75)
        hook_l_straight_pen = (0.90 - (-elb_l)).clamp_min(0.0)
        hook_l_inward = 0.42 * (-vgl_h[..., 1]).clamp(0.0, 6.0)
        hook_l_arc = 0.35 * funnel(gl_h[..., 1] - 0.24, 0.16, 0.38)
        hook_l_twist = funnel(abd_z - (-0.52), 0.30, 0.75) + 0.20 * (-abd_zv).clamp(0.0, 4.0)
        hook_l_form = hook_l_on * (
            0.45 * hook_l_h
            + 0.75 * hook_l_bend
            + hook_l_inward
            + hook_l_arc
            + 0.50 * hook_l_twist
            + 0.20 * fwd_drive
            - 0.95 * hook_l_straight_pen
            - 1.2 * jab_low_pen
            - 1.6 * lean_back_pen
        )

        # Right Hook (G / Num5): ~85 deg bent elbow (never straight), wide horizontal chin-height inward sweep (+y)
        hook_r_h = funnel(gr_h[..., 2] - (-0.05), 0.14, 0.40)
        hook_r_bend = funnel(elb_r - 1.45, 0.30, 0.75)
        hook_r_straight_pen = (0.90 - elb_r).clamp_min(0.0)
        hook_r_inward = 0.42 * vgr_h[..., 1].clamp(0.0, 6.0)
        hook_r_arc = 0.35 * funnel(gr_h[..., 1] - (-0.24), 0.16, 0.38)
        hook_r_twist = funnel(abd_z - 0.52, 0.30, 0.75) + 0.20 * abd_zv.clamp(0.0, 4.0)
        hook_r_form = hook_r_on * (
            0.45 * hook_r_h
            + 0.75 * hook_r_bend
            + hook_r_inward
            + hook_r_arc
            + 0.50 * hook_r_twist
            + 0.20 * fwd_drive
            - 0.95 * hook_r_straight_pen
            - 1.2 * cross_low_pen
            - 1.6 * lean_back_pen
        )

        # Left Uppercut (V / Num9): compact bent elbow (~95 deg, never straight), strong upward (+z) scoop to chin
        upper_l_bend = funnel(elb_l - (-1.65), 0.30, 0.75)
        upper_l_straight_pen = (1.05 - (-elb_l)).clamp_min(0.0)
        upper_l_rise = 0.48 * vgl_h[..., 2].clamp(0.0, 6.0)
        upper_l_zone = funnel(gl_h[..., 2] - (-0.18), 0.22, 0.48)
        upper_l_line = funnel(gl_h[..., 1] - 0.06, 0.20, 0.50)
        upper_l_form = upper_l_on * (
            0.75 * upper_l_bend
            + upper_l_rise
            + 0.40 * upper_l_zone
            + 0.30 * upper_l_line
            + 0.14 * (-abd_zv).clamp(0.0, 4.0)
            + 0.20 * fwd_drive
            - 0.95 * upper_l_straight_pen
            - 0.15 * (-vgl_h[..., 2]).clamp(0.0, 4.0)
            - 1.2 * upper_low_pen_l
            - 1.4 * lean_back_pen
        )

        # Right Uppercut (B / Num6): compact bent elbow (~95 deg, never straight), strong upward (+z) + rear hip whip
        upper_r_bend = funnel(elb_r - 1.65, 0.30, 0.75)
        upper_r_straight_pen = (1.05 - elb_r).clamp_min(0.0)
        upper_r_rise = 0.48 * vgr_h[..., 2].clamp(0.0, 6.0)
        upper_r_zone = funnel(gr_h[..., 2] - (-0.18), 0.22, 0.48)
        upper_r_line = funnel(gr_h[..., 1] - (-0.06), 0.20, 0.50)
        upper_r_form = upper_r_on * (
            0.75 * upper_r_bend
            + upper_r_rise
            + 0.40 * upper_r_zone
            + 0.30 * upper_r_line
            + 0.25 * funnel(abd_z - 0.35, 0.30, 0.75)
            + 0.16 * abd_zv.clamp(0.0, 4.0)
            + 0.20 * fwd_drive
            - 0.95 * upper_r_straight_pen
            - 0.15 * (-vgr_h[..., 2]).clamp(0.0, 4.0)
            - 1.2 * upper_low_pen_r
            - 1.4 * lean_back_pen
        )

        # Keep upper arms tucked near real boxing shoulder_x (~ +-76 deg = +-1.33 rad) instead of pinning at +-170 deg
        tuck_l = funnel(shx_l - (-1.33), 0.28, 0.65)
        tuck_r = funnel(shx_r - 1.33, 0.28, 0.65)
        over_roll = (-shx_l - 1.85).clamp_min(0.0) + (shx_r - 1.85).clamp_min(0.0)
        r["punch_form"] = (
            0.95 * (jab_form + cross_form + hook_l_form + hook_r_form + upper_l_form + upper_r_form)
            + 0.35 * (tuck_l + tuck_r)
            - 1.2 * over_roll
            - 0.8 * (flare_l + flare_r)
            - 0.6 * lean_back_pen
        )

        # 4) Fast straight-line retraction right back to cheekbone/jaw guard after punching
        d_st_l = (gl_h - self.stance_pocket_l).norm(dim=-1)
        d_st_r = (gr_h - self.stance_pocket_r).norm(dim=-1)
        ret_l = (self.retract_timer[..., 0] > 0.0).float() * funnel(d_st_l, 0.16, 0.45)
        ret_r = (self.retract_timer[..., 1] > 0.0).float() * funnel(d_st_r, 0.16, 0.45)
        r["retract"] = 0.75 * (ret_l + ret_r)

        # 5) Discipline: penalize landing or wild swinging with an uncommanded hand
        uncommanded_land = landed & (p_cmd <= 0.5)
        uncommanded_spd = (1.0 - p_cmd) * (closing.max(-1).values.clamp(0.0, 8.0) - 1.8).clamp_min(0.0)
        r["punch_disc"] = -0.9 * (uncommanded_land.float() * arriving).sum(-1) - 0.06 * uncommanded_spd.sum(-1)

        # Always-on high boxing guard for every non-punching hand (doubled for the opposite hand during a punch
        # so the free hand stays glued to the cheekbone/jaw like a real boxer instead of dropping to the waist).
        # Combine Cartesian pocket funnel + direct elbow/shoulder fold + linear anti-droop floor (-0.16 m below head)
        # so neither arm can get trapped hanging down by the thigh.
        w_l = (1.0 - p_cmd[..., 0]) * (1.0 + 0.90 * p_cmd[..., 1])
        w_r = (1.0 - p_cmd[..., 1]) * (1.0 + 0.90 * p_cmd[..., 0])
        fold_l = 0.5 * funnel(elb_l - (-2.00), 0.45, 1.30) + 0.5 * funnel(shz_l - (-1.30), 0.45, 1.30)
        fold_r = 0.5 * funnel(elb_r - 2.00, 0.45, 1.30) + 0.5 * funnel(shz_r - 1.30, 0.45, 1.30)
        droop_l = (-0.16 - gl_h[..., 2]).clamp_min(0.0)
        droop_r = (-0.16 - gr_h[..., 2]).clamp_min(0.0)
        r["guard_hands"] = 0.60 * (
            w_l * (0.65 * funnel(d_st_l, 0.16, 0.48) + 0.35 * fold_l)
            + w_r * (0.65 * funnel(d_st_r, 0.16, 0.48) + 0.35 * fold_r)
        ) - 1.50 * (w_l * droop_l + w_r * droop_r)

        # Commanded tight high-shell guard: pull both gloves even tighter to the forehead/temples
        d_guard = (gl_h - self.guard_pocket_l).norm(dim=-1) + (gr_h - self.guard_pocket_r).norm(dim=-1)
        r["guard_cmd"] = self.guard_w * guard_on * funnel(d_guard, 0.22, 0.65)
        r["block"] = blocked
        r["taken"] = -self.taken_w * taken

        # Orthodox boxing stance posture (when not throwing a right cross):
        # bladed torso (abdomen_z ~ -20 deg, tight enough not to over-twist to -45 deg during strafing),
        # slight athletic forward hinge (abdomen_y ~ +8 deg), and soft athletic knees (~25 deg).
        not_cross = 1.0 - p_cmd[..., 1]
        blade_ok = funnel(abd_z - (-0.32), 0.18, 0.45)
        hinge_ok = funnel(abd_y - 0.14, 0.16, 0.45)
        knees_ok = 0.5 * (funnel(knee_l - 0.55, 0.22, 0.55) + funnel(knee_r - 0.55, 0.22, 0.55))
        locked_knee = (0.35 - knee_l).clamp_min(0.0) + (0.35 - knee_r).clamp_min(0.0)
        r["stance_pose"] = 0.66 * not_cross * (0.40 * blade_ok + 0.32 * hinge_ok + 0.28 * knees_ok) - 0.95 * locked_knee

        # Light arm regularization only against extreme droop; guard_hands drives real high-guard geometry
        r["arms"] = torch.zeros(N, K, device=self.device)
        r["legs"] = -0.015 * still * (away[..., self.leg_idx] ** 2).sum(-1)

        # Staggered orthodox foot placement in heading frame: lead left foot ahead (+0.26 m) & left (+0.20 m)
        f_delta = g["foot_xy"][:, :, 0] - g["foot_xy"][:, :, 1]  # (N, K, 2) world XY (left - right)
        cy, sy = torch.cos(yaw), torch.sin(yaw)
        stag_fwd = f_delta[..., 0] * cy + f_delta[..., 1] * sy
        stag_lat = -f_delta[..., 0] * sy + f_delta[..., 1] * cy
        r["stance"] = -0.22 * still * ((stag_fwd - 0.26).abs() + (stag_lat - 0.20).abs())

        # Physical smoothness & PoBox C9/C10 penalties
        r["lin_z"] = -0.3 * lin_b[..., 2] ** 2
        r["ang"] = -self.pen["ang_vel_sq"] * (ang_b[..., :2] ** 2).sum(-1)
        r["act"] = -0.001 * self.effort_scale * (action**2).sum(-1)
        jerk = ((action - self.prev_action) ** 2).sum(-1)
        r["rate"] = -self.pen["action_rate"] * self.effort_scale * jerk - self.action_rate_w * jerk
        self._torque_terms(r, tau, jv)
        easy = 1.0 - 0.65 * torch.maximum(moving_now, any_punch)
        power_w = (tau * jv).abs().clamp_max(2000.0).sum(-1)
        r["energy"] = -(1.8e-4 + 2.2e-4 * still * (1.0 - any_punch)) * self.effort_scale * power_w
        r["qvel"] = -0.1 * (jv.abs() - self.qvel_limit).clamp(0.0, 10.0).pow(2).sum(-1)
        r["limit"] = -0.5 * (
            (self.joint_lo + 0.05 - jp).clamp_min(0.0) + (jp - self.joint_hi + 0.05).clamp_min(0.0)
        ).sum(-1)
        r["slip"] = -self.pen["foot_slip"] * easy * ((foot_v**2).sum(-1).clamp_max(25.0) * contact.float()).sum(-1)
        r["lean"] = -1.2 * easy * ((g["own_head"][..., :2] - g["foot_xy"].mean(2)).norm(dim=-1) - 0.20).clamp_min(0.0)

        fell = (pos[..., 2] < self.stand_height * 0.52) | (upright < 0.35)
        r["fall"] = -self.fall_penalty * fell.float()
        reward = sum(r.values())

        # ---- update command timers (decay active punch window, trigger retraction, resample expired) ----
        was_p_active = p_cmd > 0.5
        self.punch_timer = (self.punch_timer - self.dt).clamp_min(0.0)
        self.retract_timer = (self.retract_timer - self.dt).clamp_min(0.0)
        # Clear punch_l / punch_r and hook/uppercut modifiers once their window ends OR once that punch landed cleanly
        p_active = (self.punch_timer > 0.0) & (~self.punch_hit_this_cmd)
        just_finished = was_p_active & (~p_active)
        self.retract_timer = torch.where(just_finished, torch.full_like(self.retract_timer, 0.30), self.retract_timer)
        self.player_cmd[..., CH_PUNCH_L : CH_PUNCH_R + 1] = p_active.float()
        self.player_cmd[..., CH_HOOK_L] = self.player_cmd[..., CH_HOOK_L] * p_active[..., 0].float()
        self.player_cmd[..., CH_HOOK_R] = self.player_cmd[..., CH_HOOK_R] * p_active[..., 1].float()
        self.player_cmd[..., CH_UPPER_L] = self.player_cmd[..., CH_UPPER_L] * p_active[..., 0].float()
        self.player_cmd[..., CH_UPPER_R] = self.player_cmd[..., CH_UPPER_R] * p_active[..., 1].float()

        self.cmd_timer = self.cmd_timer - self.dt
        resample = self.cmd_timer <= 0.0
        if resample.any():
            in_range_now = to_t[..., :2].norm(dim=-1) < 1.15
            self._sample_commands(resample, in_range=in_range_now)

        # ---- termination & telemetry ----
        timeout = self.step_count >= self.max_steps  # (N,)
        any_fell = fell.any(-1)  # (N,)
        env_done = any_fell | timeout  # (N,)
        boot = timeout & ~any_fell  # (N,)

        self.last_action = action
        self.prev_action = action
        self.prev_glove = glove.clone()
        self.prev_head = g["t_head"].clone()
        self.prev_body = g["t_body"].clone()
        self.prev_foot_xy = g["foot_xy"].clone()

        self.episode_return = self.episode_return + reward
        self.episode_len = self.episode_len + 1.0
        self._f["steps"] += float(N * K)
        self._f["up_sum"] += upright.sum()
        self._f["power_sum"] += (tau * jv).abs().sum()
        self._f["cmd_v_err"] += v_err.sum()
        self._f["cmd_face_err"] += off.sum()
        self._f["cmd_punches"] += any_punch.sum()
        self._f["cmd_hits"] += cmd_landed.float().sum()
        self._f["uncommanded_hits"] += uncommanded_land.float().sum()
        self._f["guard_steps"] += guard_on.sum()
        for t, val in r.items():
            if t in self._ft:
                self._ft[t] += val.sum()
        if env_done.any():
            dmask = env_done[:, None].expand(N, K)
            self._f["done_n"] += dmask.float().sum()
            self._f["ret_sum"] += self.episode_return[dmask].sum()
            self._f["len_sum"] += self.episode_len[env_done].sum() * K
            self._f["fell_sum"] += fell[dmask].float().sum()
            self._apply_reset(env_done)
            self._physics_forward()
            self._reseed_trackers(env_done)
            g = self._geometry()

        obs = self._observe(g)
        expand = lambda x: x[:, None].expand(N, K).reshape(N * K)
        return (
            obs,
            reward.reshape(N * K),
            expand(env_done),
            expand(boot),
        )

    def get_stats(self) -> Dict[str, float]:
        s = max(float(self._f["steps"].item()), 1.0)
        dn = max(float(self._f["done_n"].item()), 1.0)
        cmd_hits_s = float(self._f["cmd_hits"].item()) / (s * self.dt)
        out = {
            "ep_return": float(self._f["ret_sum"].item()) / dn,
            "ep_len_s": float(self._f["len_sum"].item()) / dn * self.dt,
            "fall_rate": float(self._f["fell_sum"].item()) / dn,
            "upright": float(self._f["up_sum"].item()) / s,
            "v_err": float(self._f["cmd_v_err"].item()) / s,
            "face_err": float(self._f["cmd_face_err"].item()) / s,
            "cmd_hits_s": cmd_hits_s,
            "hits_per_s": cmd_hits_s,
            "uncommanded_hits_s": float(self._f["uncommanded_hits"].item()) / (s * self.dt),
            "power_w": float(self._f["power_sum"].item()) / s,
        }
        for t, val in self._ft.items():
            out[f"r_{t}"] = float(val.item()) / s
        for buf in (self._f, self._ft):
            for v in buf.values():
                v.zero_()
        return out

    stats = get_stats
