"""Getting up off the canvas: a stage of its own, trained from the match policies.

    python train_box.py --stage getup --xml models/matt_vs_zombie_spar.xml --run-name getup \
                        --resume checkpoints/match/latest_matt.pt checkpoints/match/latest_zombie.pt

The model is the match model, and both fighters are in it, but here they do not fight: each learns, with
its own policy, to stand back up. They are solid to each other and to the ropes (2026-12-16, the owner: "no
ghost, collisions always realistic"; before, the second was moved to a collision layer of its own, as the game
then moved a fighter that was down): a share go down beside the other, and a share against the ropes, which are
real ropes that give and part (rig_to_mjcf.ring_xml), so a get-up is learnt under them and off them too.

An episode is a knockdown as the game deals one (Sim/Fighter.cs): the fighter stands in its guard, is
shoved, and its joint drives go slack for a while. A short while, and it is a stumble to recover from;
a long one, and it is flat on the canvas. Then the drives come back and the rest of the episode is the
policy's. One number, the length of the slack, therefore runs the whole range from "catch yourself" to
"get up off the floor", and the policy that begins this stage already knows the easy end of it.

The observation is the match's hundred numbers, so the match policy is the starting point (house rule: a
new skill is trained from the previous rung, not from scratch). The opponent in it is a stand-in: the
other fighter's guard pose at a fixed spot a step or two away, which is exactly what the game shows a
fighter that is getting up (MujocoRing.Observe with a phantom).

Reward: how high the pelvis and the head are, how upright the trunk is, and, once standing, being in the
guard, still, and facing the stand-in, because the match policy takes over from there and has only ever
seen an opponent in front of it. Nothing ends an episode but the clock (house rule: self-contact and
contact with the floor are not failures here; they are how getting up is done).

Getting up from flat on the canvas is hard to stumble on by trial and error, so the stage starts with a
helping hand: an upward force on the trunk worth a share of the fighter's weight, which makes any
half-right movement succeed. The share comes down whenever the fighter is getting up most of the time and
goes back up when it is not, until there is none. One world in ten never gets the help, and the numbers
called "unaided" come only from those: they are what the game will see.
"""

from __future__ import annotations

import math
from typing import Dict

import mujoco
import numpy as np
import torch
import warp as wp

from .boxing import BoxingEnv, quat_mul, yaw_quat


class GetUpEnv(BoxingEnv):
    TERMS = [
        "height",
        "head",
        "upright",
        "stood",
        "pose",
        "still",
        "face",
        "feet",
        "act",
        "rate",
        "energy",
        "qvel",
        "limit",
    ]
    MODE = "getup"

    def __init__(
        self,
        xml_path: str,
        num_envs: int,
        slack_lo: float = 0.15,
        slack_hi: float = 2.6,
        shove: float = 2.5,
        stand_share: float = 0.12,
        assist: float = 0.6,
        **kw,
    ):
        self.slack_lo, self.slack_hi, self.shove, self.stand_share = slack_lo, slack_hi, shove, stand_share
        self.assist0 = assist
        speed_ramp = kw.pop("speed_ramp", -1.0)
        # The game's getup_speed_share (2026-10-18): the share held where it starts, never moved by the controller below.
        self.speed_fixed = kw.pop("speed_fixed", False)
        self.assist_max = kw.pop("assist_max", 0.75)
        # 2026-10-31: the hand fades while the aided rate is over fade_above (0.6 made v3 stall at 14-51% help), and a
        # share of the worlds go without it from the start (0.1 before).
        self.fade_above = kw.pop("fade_above", 0.6)
        self.unaided_share = kw.pop("unaided_share", 0.1)
        # Flat-fall starts (2026-12-10, UP-DOWN): lay a share of episodes flat on the canvas (prone, supine, left/right side).
        self.flat_share = float(kw.pop("flat_share", 0.0))
        # Real collisions (2026-12-16): the share of knockdowns shoved into the ropes from half a metre or so, the share
        # that go down close beside the other fighter, the stand-in opponent as far as a neutral corner (the game sends
        # the one standing there for the count), and the two fighters solid to each other (off: the old ghost layers).
        self.rope_share = float(kw.pop("rope_share", 0.3))
        self.near_share = float(kw.pop("near_share", 0.3))
        self.opp_far = float(kw.pop("opp_far", 4.0))
        self.solid_partner = bool(kw.pop("solid_partner", True))
        # The game (2026-10-18) takes nothing from the reserve while the get-up brain has the body: off = no drain here either.
        self.drain = not kw.pop("no_drain", False)
        kw.setdefault("episode_len_s", 10.0)
        kw["push_vel"] = 0.0  # the shove is given at the start of the episode, by the reset
        kw["daze"] = False
        super().__init__(xml_path, num_envs, **kw)
        # The speed limit eased in (2026-10-18, Grandma): her shipped get-up stands 30 of 30 without the speed limit's damping
        # and 0 of 30 with it, fatigue or not. speed_share is how much of that damping (force / speed limit a joint) is on;
        # it climbs while the learners get up from a real fall (at any time, as the exam counts) more than 60% of the time and
        # drops under 40%. Off (-1): all of it.
        self.speed_share, self.speed_ema, self.speed_watch = 1.0, 0.0, list(range(self.K))
        self.speed_ramp = speed_ramp >= 0.0
        if self.speed_ramp:
            m_nv = self.m.nv
            extra = np.zeros(m_nv)
            for p, c, on in zip(("a_", "b_"), self.cfgs, self.limited):
                if on:  # envs/boxing.py's resolution: the argument, the config, or default_rules
                    for n, fl, vl in zip(c["joint_order"], c["force_limit"], c["velocity_limit"]):
                        extra[self.m.jnt_dofadr[mujoco.mj_name2id(self.m, mujoco.mjtObj.mjOBJ_JOINT, p + n)]] += fl / vl
            # self.m.dof_damping already holds the extra; each world's (randomised) damping is that times its own factor.
            frac = np.divide(extra, self.m.dof_damping, out=np.zeros(m_nv), where=self.m.dof_damping > 0)
            self._damp = wp.to_torch(self.mw.dof_damping)
            self._damp_full = self._damp.clone()
            self._damp_frac = torch.tensor(frac, device=self.device, dtype=self._damp.dtype)
            self.set_speed_share(speed_ramp)
        else:
            # Respect per-fighter getup_speed_share in config (e.g., Grandma 0.5 vs Grandpa 1.0) to match exam.py & Unity.
            cfg_shares = [float(c.get("getup_speed_share", 1.0)) for c in self.cfgs]
            if any(s < 1.0 for s in cfg_shares):
                m_nv = self.m.nv
                damp = wp.to_torch(self.mw.dof_damping)
                scale = np.ones(m_nv, dtype=np.float64)
                for p, c, on, s in zip(("a_", "b_"), self.cfgs, self.limited, cfg_shares):
                    if on and s < 1.0:
                        for n, fl, vl in zip(c["joint_order"], c["force_limit"], c["velocity_limit"]):
                            d = self.m.jnt_dofadr[mujoco.mj_name2id(self.m, mujoco.mjtObj.mjOBJ_JOINT, p + n)]
                            if self.m.dof_damping[d] > 0:
                                frac = (fl / vl) / self.m.dof_damping[d]
                                scale[d] = 1.0 - (1.0 - s) * frac
                damp.mul_(torch.tensor(scale, device=self.device, dtype=damp.dtype))

    def set_speed_share(self, s: float) -> None:
        self.speed_share = float(min(1.0, max(0.0, s)))
        if self.speed_ramp:
            self._damp.copy_(self._damp_full * (1.0 - (1.0 - self.speed_share) * self._damp_frac))

    # ---- set-up --------------------------------------------------------------------------------
    def _prepare_model(self, m) -> None:
        if not self.spar or self.solid_partner:
            return  # the model's own layers: everything solid to everything (the ropes only to bodies)
        # The old ghost layers: fighter A stays on layer 1, fighter B goes to layer 2, and everything else (canvas,
        # posts) is on both: each fighter touches the ring and itself, and neither touches the other.
        for g in range(m.ngeom):
            name = mujoco.mj_id2name(m, mujoco.mjtObj.mjOBJ_GEOM, g) or ""
            layer = 1 if name.startswith("a_") else 2 if name.startswith("b_") else 3
            if name.startswith("rope_"):
                m.geom_conaffinity[g] = 3  # a rope meets both fighters and never another rope or a post
                continue
            m.geom_contype[g] = layer
            m.geom_conaffinity[g] = layer

    def _init_extra(self) -> None:
        N, K, dev = self.N, self.K, self.device
        z = lambda *shape: torch.zeros(*shape, device=dev)
        self.slack = z(N, K)  # seconds of slack drives left
        self.opp_xy = z(N, K, 2)  # where each fighter's stand-in opponent stands
        self.stood_for = z(N, K)  # seconds it has been standing without a break
        self.first_up = torch.full((N, K), -1.0, device=dev)  # seconds after the drives came back that it first stood
        self.since_drives = z(N, K)
        self.head_stand = (self.stand_height + self.guard_head[:, 2]).view(1, K)
        self._g = {
            k: torch.zeros((), device=dev) for k in ("steps", "done_n", "ret_sum", "h_sum", "up_sum", "power_sum")
        }
        self._gk = {
            k: torch.zeros(K, device=dev) for k in ("up_end", "ends", "t_up", "n_up", "ret", "pose_err", "st_n")
        }
        self._gk_floor = {
            k: torch.zeros(K, device=dev) for k in ("up_end", "ends")
        }  # the episodes that began with a real fall
        self._gt = {t: torch.zeros((), device=dev) for t in self.TERMS}
        self.was_floored = torch.zeros(N, K, dtype=torch.bool, device=dev)
        self._gk_raw = {k: torch.zeros(K, device=dev) for k in ("up_end", "ends", "t_up", "n_up")}  # the unaided worlds
        # The helping hand: an upward force on the trunk, as a share of body weight, per fighter.
        self.xfrc = wp.to_torch(self.dw.xfrc_applied)  # (N, nbody, 6): force, then torque
        self.b_torso = [mujoco.mj_name2id(self.m, mujoco.mjtObj.mjOBJ_BODY, p + "torso") for p in ("a_", "b_")[:K]]
        self.weight = torch.tensor(
            [float(self.m.body_subtreemass[int(self.pelvis[k])]) * 9.81 for k in range(K)], device=dev
        )
        self.assist = torch.full((K,), float(self.assist0), device=dev)
        self.up_ema = torch.zeros(K, device=dev)
        self.aided = (torch.arange(N, device=dev) >= max(1, int(N * self.unaided_share))).float()[
            :, None
        ]  # (N,1); the first tenth go without

    # ---- reset ---------------------------------------------------------------------------------
    def _reset_states(self):
        N, A, dev = self.N, self.A, self.device
        q = self.default_qpos.unsqueeze(0).repeat(N, 1)
        v = torch.zeros(N, self.qvel.shape[1], device=dev)
        self._new_slack, self._new_opp, self._new_flat = [], [], []
        # What kind of episode each fighter has, first: where it may go down depends on it (a body laid flat
        # is never put across a rope, a post or the other fighter).
        kinds = []
        for k in range(self.K):
            u_kind = self._u(N)
            standing = u_kind < self.stand_share
            kinds.append((standing, (~standing) & (u_kind < self.stand_share + self.flat_share)))
        spots, towards = self._knockdown_spots(kinds)
        for k in range(self.K):
            rq, rv = self.root_q[k], self.root_v[k]
            spot, toward = spots[k], towards[k]
            yaw = self._u(N, lo=-math.pi, hi=math.pi)
            q[:, rq : rq + 2] = spot
            q[:, rq + 2] = self.stand_height[k] + 0.002
            q[:, rq + 3 : rq + 7] = yaw_quat(yaw)
            q[:, self.jq[k]] = self.default_joint[k] + self._u(N, A, lo=-0.1, hi=0.1)
            # Some episodes are simply standing in the guard: what the end of every other episode looks
            # like, so that it is not forgotten while the floor is being learned.
            standing, flat = kinds[k]
            slack = torch.where(
                standing | flat, torch.zeros(N, device=dev), self._u(N, lo=self.slack_lo, hi=self.slack_hi)
            )
            # A long slack comes with a hard shove and a short one with a nudge, so the short ones are
            # stumbles a standing policy can already save.
            hard = (0.2 + 0.8 * slack / self.slack_hi)[:, None]
            # Beside the ropes, the shove is at them: from half a metre, a hard one can put the body through.
            at_rope = (toward.abs().sum(-1) > 0.0)[:, None]
            shove = torch.where(
                at_rope,
                toward * (self.shove * self._u(N, lo=0.5, hi=1.0))[:, None] + self._u(N, 2, lo=-0.3, hi=0.3),
                self._u(N, 2, lo=-self.shove, hi=self.shove),
            )
            push = torch.where(
                (standing | flat)[:, None],
                torch.where(flat[:, None], torch.zeros(N, 2, device=dev), self._u(N, 2, lo=-0.3, hi=0.3)),
                shove * hard,
            )
            v[:, rv : rv + 2] = push
            v[:, rv + 3 : rv + 6] = torch.where(
                (standing | flat)[:, None],
                torch.zeros(N, 3, device=dev),
                self._u(N, 3, lo=-2.5, hi=2.5) * hard,
            )
            if self.flat_share > 0.0:
                # Four cardinal flat orientations (prone, supine, left side, right side) composed with random yaw.
                s2 = math.sqrt(0.5)
                poses = torch.tensor(
                    [[s2, 0.0, s2, 0.0], [s2, 0.0, -s2, 0.0], [s2, s2, 0.0, 0.0], [s2, -s2, 0.0, 0.0]],
                    device=dev,
                    dtype=q.dtype,
                )
                pick = torch.randint(0, 4, (N,), generator=self.rng, device=dev)
                flat_q = quat_mul(yaw_quat(yaw), poses[pick])
                q[:, rq + 2] = torch.where(flat, torch.full((N,), 0.18, device=dev, dtype=q.dtype), q[:, rq + 2])
                q[:, rq + 3 : rq + 7] = torch.where(flat[:, None], flat_q, q[:, rq + 3 : rq + 7])
            # The stand-in opponent: from a step away (the punch came from it) to a neutral corner's distance (the
            # game sends the one standing there for the count), in front or to the side.
            bearing = yaw + self._u(N, lo=-1.0, hi=1.0)
            dist = self._u(N, lo=0.9, hi=max(2.0, self.opp_far))
            opp = spot + torch.stack([torch.cos(bearing), torch.sin(bearing)], -1) * dist[:, None]
            self._new_slack.append(slack)
            self._new_opp.append(opp.clamp(-self.ring_half + 0.4, self.ring_half - 0.4))
            self._new_flat.append(flat)
        return q, v

    def _knockdown_spots(self, kinds):
        """Where each fighter goes down (N,2), and the way to the ropes it is shoved (N,2; zero: not at the ropes).

        Anywhere a step in from the ropes; rope_share of the falls half a metre or so from one side, shoved at it; the
        second fighter near_share of the time close beside the first (0.7 m between pelvises standing, 2 m if either is
        laid flat), and never closer than that, so nothing starts inside anything.
        """
        N, dev = self.N, self.device
        lim = self.ring_half - 0.35
        sides = torch.tensor([[1.0, 0.0], [-1.0, 0.0], [0.0, 1.0], [0.0, -1.0]], device=dev)
        spots, towards = [], []
        for k in range(self.K):
            flat = kinds[k][1]
            spot = torch.where(flat[:, None], self._u(N, 2, lo=-2.0, hi=2.0), self._u(N, 2, lo=-lim, hi=lim))
            toward = torch.zeros(N, 2, device=dev)
            if self.rope_share > 0.0:
                normal = sides[torch.randint(0, 4, (N,), generator=self.rng, device=dev)]
                tangent = torch.stack([-normal[:, 1], normal[:, 0]], -1)
                at = normal * (self.ring_half - self._u(N, lo=0.3, hi=0.8))[:, None]
                at = at + tangent * self._u(N, lo=-(lim - 0.3), hi=lim - 0.3)[:, None]
                rope = (self._u(N) < self.rope_share) & ~flat
                spot = torch.where(rope[:, None], at, spot)
                toward = torch.where(rope[:, None], normal, toward)
            if k > 0:
                first = spots[0]
                gap = torch.where(kinds[0][1] | flat, 2.0, 0.7)
                near = self._u(N) < self.near_share
                ang = self._u(N, lo=-math.pi, hi=math.pi)
                d = gap + torch.where(near, self._u(N, lo=0.0, hi=0.4), self._u(N, lo=0.8, hi=2.3))
                u = torch.stack([torch.cos(ang), torch.sin(ang)], -1)
                beside = (first + u * d[:, None]).clamp(-lim, lim)
                other = (first - u * d[:, None]).clamp(-lim, lim)
                beside = torch.where(((beside - first).norm(dim=-1) >= gap)[:, None], beside, other)
                move = near | ((spot - first).norm(dim=-1) < gap)
                spot = torch.where(move[:, None], beside, spot)
                toward = torch.where(move[:, None], torch.zeros_like(toward), toward)
                # Both clamps into one corner: towards the middle, which there is always room for.
                inward = -first / first.norm(dim=-1, keepdim=True).clamp_min(1e-3)
                spot = torch.where(((spot - first).norm(dim=-1) < gap)[:, None], first + inward * gap[:, None], spot)
            spots.append(spot)
            towards.append(toward)
        return spots, towards

    def _apply_reset(self, mask: torch.Tensor) -> None:
        super()._apply_reset(mask)
        m1 = mask[:, None]
        slack = torch.stack(self._new_slack, 1)
        self.slack = torch.where(m1, slack, self.slack)
        self.opp_xy = torch.where(mask[:, None, None], torch.stack(self._new_opp, 1), self.opp_xy)
        self.drive_scale = torch.where(self.slack > 0.0, torch.full_like(self.slack, 0.04), torch.ones_like(self.slack))
        self.stood_for = torch.where(m1, torch.zeros_like(self.stood_for), self.stood_for)
        self.first_up = torch.where(m1, torch.full_like(self.first_up, -1.0), self.first_up)
        self.since_drives = torch.where(m1, torch.zeros_like(self.since_drives), self.since_drives)
        flat = torch.stack(self._new_flat, 1)
        self.was_floored = torch.where(m1, flat, self.was_floored)

    def _place_bodies(self, mask: torch.Tensor, q: torch.Tensor) -> None:
        """F4 get-up in a pile: downed bodies placed 0.15-0.85 m beside each fighter's spot (25% away)."""
        N, dev = self.N, self.device
        lim = self.ring_half - 0.5
        for j in range(self.n_bodies):
            k = j % self.K
            base = q[:, self.root_q[k] : self.root_q[k] + 2]
            ang = self._u(N, lo=-math.pi, hi=math.pi)
            rad = self._u(N, lo=0.15, hi=0.85)
            xy = (base + torch.stack([torch.cos(ang), torch.sin(ang)], -1) * rad[:, None]).clamp(-lim, lim)
            there = self._u(N) > 0.25
            away = torch.tensor([30.0 + 5.0 * j, 30.0], device=dev).expand(N, 2)
            xy = torch.where(there[:, None], xy, away)
            pos = torch.cat([xy, torch.zeros(N, 1, device=dev)], -1)
            self.mocap_pos[:, j] = torch.where(mask[:, None], pos, self.mocap_pos[:, j])
            self.mocap_quat[:, j] = torch.where(
                mask[:, None], yaw_quat(self._u(N, lo=-math.pi, hi=math.pi)), self.mocap_quat[:, j]
            )

    # ---- what the fighter is shown -------------------------------------------------------------
    def _geometry(self) -> Dict[str, torch.Tensor]:
        g = super()._geometry()
        if not self.spar:
            return g
        pos = g["pos"]
        # The stand-in faces the fighter, wherever the fighter has got to.
        their_yaw = torch.atan2(pos[..., 1] - self.opp_xy[..., 1], pos[..., 0] - self.opp_xy[..., 0])  # (N,K)
        c, s = torch.cos(their_yaw), torch.sin(their_yaw)

        def place(local: torch.Tensor, stand: torch.Tensor) -> torch.Tensor:
            """A point given in the other fighter's guard frame, put in the world at the stand-in's spot."""
            x = self.opp_xy[..., 0] + c * local[..., 0] - s * local[..., 1]
            y = self.opp_xy[..., 1] + s * local[..., 0] + c * local[..., 1]
            return torch.stack([x, y, (stand + local[..., 2]).expand_as(x)], -1)

        other = lambda t: t.flip(0)  # the other fighter's numbers, indexed by this fighter
        stand = other(self.stand_height).view(1, self.K)
        g["t_head"] = place(other(self.guard_head)[None], stand)
        g["t_body"] = place(other(self.guard_body)[None], stand)
        og = other(self.guard_glove)  # (K,2,3)
        g["opp_glove"] = torch.stack([place(og[None, :, i], stand) for i in range(2)], 2)  # (N,K,2,3)
        g["opp_yaw"] = their_yaw
        return g

    # ---- step ----------------------------------------------------------------------------------
    def step(self, action: torch.Tensor):
        N, K, A = self.N, self.K, self.A
        action = self._take(action)
        self._drive(action)
        lift = self.assist.view(1, K) * self.weight.view(1, K) * self.aided * (self.slack <= 0.0).float()
        for k in range(K):
            self.xfrc[:, self.b_torso[k], 2] = lift[:, k]
        self._physics_step()
        self.step_count = self.step_count + 1.0

        g = self._geometry()
        lin_w, lin_b, ang_b, grav_b = self._base(g)
        pos, yaw = g["pos"], g["yaw"]
        upright = -grav_b[..., 2]
        self.head_vel = (g["t_head"] - self.prev_head) / self.dt

        active = self.slack <= 0.0  # the drives are back: the policy's time
        h = (pos[..., 2] / self.stand_height).clamp(0.0, 1.05)
        head_h = (g["own_head"][..., 2] / self.head_stand).clamp(0.0, 1.05)
        standing = (h > 0.88) & (upright > 0.85) & active
        st = standing.float()
        self.was_floored = self.was_floored | (h < 0.6) | (upright < 0.4)

        jp = self.qpos[:, self.jq]
        jv = self.qvel[:, self.jv]
        tau = self.act_force.reshape(N, K, A)
        if self.drain:
            self._spend(tau, jv)
        to_t = g["t_body"] - pos
        face = torch.cos(torch.atan2(to_t[..., 1], to_t[..., 0]) - yaw)
        contact = g["foot_contact"]
        foot_v = (g["foot_xy"] - self.prev_foot_xy) / self.dt

        r = {}
        r["height"] = 1.0 * h.clamp_max(1.0)
        r["head"] = 0.6 * head_h.clamp_max(1.0)
        r["upright"] = 0.4 * (upright + 1.0) * 0.5
        r["stood"] = 0.5 * st
        # Once up: in the guard, still, and facing the opponent, which is where the match policy takes over.
        # The pull back to the guard has to be felt from anywhere. As first written (0.8 * exp(-2 * mean
        # square)) it was nearly flat a long way from the guard, and Matt learned to stand up into a pose
        # of his own, arms straight and trunk twisted, 0.5 rad a joint off his guard, and hold it for ever:
        # the match policy, handed that body, fell over in a third of the trials (2026-10-02). So: a part
        # that falls off in a straight line with the distance, and a part that pays for being exact.
        pose_err = (jp - self.default_joint).abs().mean(-1)
        # (0.8 a radian was still too gentle: 0.04 a joint a step, lost in the noise of the returns; Matt's
        # stance moved 0.47 to 0.40 rad in forty minutes. 2.5 is 0.12 a joint a step.)
        r["pose"] = st * (1.5 * torch.exp(-4.0 * ((jp - self.default_joint) ** 2).mean(-1)) - 2.5 * pose_err)
        r["still"] = 0.4 * st * torch.exp(-((lin_w[..., :2] ** 2).sum(-1) + 0.1 * (ang_b**2).sum(-1)))
        r["face"] = 0.4 * st * face
        r["feet"] = -self.pen["foot_slip"] * st * ((foot_v**2).sum(-1).clamp_max(25.0) * contact.float()).sum(-1)
        r["act"] = -0.0005 * (action**2).sum(-1)
        jerk = ((action - self.prev_action) ** 2).sum(-1)
        r["rate"] = -self.pen["action_rate"] * jerk - self.action_rate_w * jerk
        self._torque_terms(r, tau, jv)
        if self.pen["ang_vel_sq"]:
            r["still"] = r["still"] - self.pen["ang_vel_sq"] * (ang_b[..., :2] ** 2).sum(-1)
        r["energy"] = -1.0e-4 * (tau * jv).abs().clamp_max(2000.0).sum(-1)
        # House rule: joints move no faster than a person's.
        r["qvel"] = -0.1 * (jv.abs() - self.qvel_limit).clamp(0.0, 10.0).pow(2).sum(-1)
        r["limit"] = -0.5 * (
            (self.joint_lo + 0.05 - jp).clamp_min(0.0) + (jp - self.joint_hi + 0.05).clamp_min(0.0)
        ).sum(-1)
        # While the drives are slack nothing the policy does changes anything, so nothing is paid for it.
        reward = sum(r.values()) * active.float()

        # A world whose solver blew up can have NaN joints under a root that still reads finite: it ends (and is
        # reset) and is paid nothing, so one NaN term cannot poison the batch.
        finite = torch.isfinite(pos).all(-1) & torch.isfinite(jp).all(-1) & torch.isfinite(jv).all(-1)  # (N,K)
        broken = ~finite.all(-1)
        reward = torch.where(broken[:, None], torch.zeros_like(reward), reward)
        timeout = self.step_count >= self.max_steps
        done = timeout | broken

        # ---- bookkeeping
        self.since_drives = torch.where(active, self.since_drives + self.dt, self.since_drives)
        self.stood_for = torch.where(standing, self.stood_for + self.dt, torch.zeros_like(self.stood_for))
        just_up = (self.stood_for >= 0.5) & (self.first_up < 0.0)
        self.first_up = torch.where(just_up, self.since_drives, self.first_up)
        self.episode_return = self.episode_return + reward
        self.episode_len = self.episode_len + 1.0
        df = done.float()
        a = self._g
        a["steps"] += 1.0
        a["done_n"] += df.sum()
        a["ret_sum"] += (self.episode_return.mean(1) * df).sum()
        a["h_sum"] += h.mean()
        a["up_sum"] += upright.mean()
        a["power_sum"] += (tau * jv).abs().sum(-1).clamp_max(20000.0).mean()
        for name in self.TERMS:
            self._gt[name] += torch.nan_to_num(r[name], 0.0, 0.0, 0.0).mean()
        ended_up = (self.stood_for >= 0.5).float() * df[:, None]
        floored = self.was_floored.float() * df[:, None]
        gk = self._gk
        gk["up_end"] += ended_up.sum(0)
        gk["ends"] += df.sum().expand(K)
        gk["t_up"] += (self.first_up.clamp_min(0.0) * (self.first_up >= 0.0).float() * floored).sum(0)
        gk["n_up"] += ((self.first_up >= 0.0).float() * floored).sum(0)
        gk["ret"] += reward.sum(0)
        gk["pose_err"] += (pose_err * st).sum(0)
        gk["st_n"] += st.sum(0)
        self._gk_floor["up_end"] += (ended_up * floored * self.aided).sum(0)
        self._gk_floor["ends"] += (floored * self.aided).sum(0)
        raw = floored * (1.0 - self.aided)
        self._gk_raw["up_end"] += (ended_up * raw).sum(0)
        self._gk_raw["ends"] += raw.sum(0)
        got_up = (self.first_up >= 0.0).float() * raw
        self._gk_raw["t_up"] += (self.first_up.clamp_min(0.0) * got_up).sum(0)
        self._gk_raw["n_up"] += got_up.sum(0)

        self.slack = (self.slack - self.dt).clamp_min(0.0)
        self.drive_scale = torch.where(self.slack > 0.0, torch.full_like(self.slack, 0.04), torch.ones_like(self.slack))
        self.prev_glove, self.prev_head, self.prev_body = g["glove"].clone(), g["t_head"].clone(), g["t_body"].clone()
        self.prev_foot_xy = g["foot_xy"].clone()

        self._apply_reset(done)
        self._physics_forward()
        self._reseed_trackers(done)
        self._obs = self._observe(self._geometry())
        expand = lambda x: x[:, None].expand(N, K).reshape(N * K)
        return self._obs, reward.reshape(N * K), expand(done), expand(timeout & ~broken)

    def get_stats(self) -> Dict[str, float]:
        a = {k: v.item() for k, v in self._g.items()}
        n, s = max(1.0, a["done_n"]), max(1.0, a["steps"])
        floor_ends = self._gk_floor["ends"].sum().item()
        # The helping hand follows how often each fighter gets up with it.
        ends_k = self._gk_floor["ends"]
        if float(ends_k.min().item()) >= 8.0:
            rate_k = self._gk_floor["up_end"] / ends_k
            self.up_ema = 0.9 * self.up_ema + 0.1 * rate_k
            step = torch.where(self.up_ema > self.fade_above, -0.004, torch.where(self.up_ema < 0.3, 0.004, 0.0))
            self.assist = (self.assist + step).clamp(0.0, self.assist_max)
        if self.speed_ramp and not self.speed_fixed:
            w = self.speed_watch
            ends = float((self._gk_floor["ends"][w] + self._gk_raw["ends"][w]).sum().item())
            if ends >= 8.0:
                # The exam's measure: up (half a second standing) at any time after a real fall, not still up at the end.
                rate = float(self._gk["n_up"][w].sum().item()) / ends
                self.speed_ema = 0.9 * self.speed_ema + 0.1 * rate
                if self.speed_ema > 0.6 or self.speed_ema < 0.4:
                    self.set_speed_share(self.speed_share + (0.005 if self.speed_ema > 0.6 else -0.005))
        raw_ends = self._gk_raw["ends"].sum().item()
        out = {
            "ep_return": a["ret_sum"] / n,
            "ep_len_s": self.episode_len_s,
            # Of the episodes that ended, the share that ended with the fighter on its feet; and the same
            # for only those episodes in which it really went down.
            "up_rate": self._gk["up_end"].sum().item() / max(1.0, self._gk["ends"].sum().item()),
            "up_rate_from_floor": self._gk_floor["up_end"].sum().item() / max(1.0, floor_ends),
            "floored_share": floor_ends / max(1.0, self._gk["ends"].sum().item() * 0.9),
            "up_rate_unaided": self._gk_raw["up_end"].sum().item() / max(1.0, raw_ends),
            "time_to_stand_unaided": self._gk_raw["t_up"].sum().item() / max(1.0, self._gk_raw["n_up"].sum().item()),
            "assist": self.assist.mean().item(),
            "speed_share": self.speed_share,
            "time_to_stand": self._gk["t_up"].sum().item() / max(1.0, self._gk["n_up"].sum().item()),
            "height": a["h_sum"] / s,
            "upright": a["up_sum"] / s,
            "power": a["power_sum"] / s,
            # The match stage's headline numbers, which mean nothing here, so that anything reading a
            # status file finds them.
            "fall_rate": 0.0,
            "hits_per_s": 0.0,
            "head_share": 0.0,
            "hit_speed": 0.0,
            "hit_speed_max": 0.0,
            "distance": 0.0,
            "knockdowns_per_min": 0.0,
            "glove_speed": 0.0,
            "act_sat": 0.0,
        }
        out.update({f"rt_{t}": self._gt[t].item() / s for t in self.TERMS})
        for i, name in enumerate(self.names):
            out[f"{name}_up_rate"] = self._gk["up_end"][i].item() / max(1.0, self._gk["ends"][i].item())
            out[f"{name}_up_rate_from_floor"] = self._gk_floor["up_end"][i].item() / max(
                1.0, self._gk_floor["ends"][i].item()
            )
            out[f"{name}_time_to_stand"] = self._gk["t_up"][i].item() / max(1.0, self._gk["n_up"][i].item())
            out[f"{name}_reward_per_step"] = self._gk["ret"][i].item() / (s * self.N)
            out[f"{name}_up_rate_unaided"] = self._gk_raw["up_end"][i].item() / max(1.0, self._gk_raw["ends"][i].item())
            out[f"{name}_assist"] = self.assist[i].item()
            # How far from its guard the boxer is while it stands, radians a joint: what the match policy is handed.
            out[f"{name}_pose_err"] = self._gk["pose_err"][i].item() / max(1.0, self._gk["st_n"][i].item())
        for group in (self._g, self._gk, self._gk_floor, self._gk_raw, self._gt):
            for v in group.values():
                v.zero_()
        return out
