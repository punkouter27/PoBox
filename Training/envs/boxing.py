"""GPU-vectorised boxing on MuJoCo Warp: one environment for both stages of training.

Stage 1, "bag"   one fighter and a hanging heavy bag. Learn to stand unaided, hold range, and hit hard.
Stage 2, "spar"  two fighters in a ring, both driven by the same policy (self-play). Hit and do not be hit.

Which stage it is comes from the model: a file with a second fighter in it is sparring. Everything else
is shared, and in particular the observation is the same 100 numbers in both, so the policy that learned
on the bag is the policy that starts sparring. What the bag stage calls "the target's head" and "the
target's body" are simply the top and the middle of the bag.

Observation, per fighter (all positions relative to its own pelvis, in its own heading frame):
    base_lin_vel(3) base_ang_vel(3) projected_gravity(3)
    joint_pos - default(21) joint_vel(21) last_action(21)
    foot_contact(2) base_height(1)
    target_head(3) target_body(3) target_head_velocity(3)
    own_gloves(2x3) opponent_gloves(2x3, zeros on the bag)
    opponent_facing(cos, sin; zeros on the bag) position_in_ring(2)
Action: PD joint targets, target = guard pose + action * action_scale (radians), 50 Hz.

A hit is measured from geometry, not from the solver's contact list (reading that back would stall the
GPU every step): a glove that arrives at the target's head or body closing faster than 1 m/s along the
surface normal, having been at least 30 cm clear of it, and a quarter of a second, since its last hit.
Its strength is that closing speed, capped at 9 m/s. A glove resting on the target, sliding over it or
bouncing on it scores once; a target that walks into a still glove scores nothing.
"""

from __future__ import annotations

import json
import math
import os
from typing import Dict

import mujoco
import mujoco_warp as mjw
import numpy as np
import torch
import warp as wp

from .bodies import lying_bodies  # noqa: E402,F401  (the Melee's downed bodies; plain mujoco, shared with the C exams)
from .boxing_base import BoxingOpsMixin  # noqa: E402
from .layers import sync_body_layers  # noqa: E402
from .reward_config import penalties  # noqa: E402
from .muscle import MODEL as HILL, HillDrive, is_hill, params_from  # noqa: E402
from .math3d import (  # noqa: E402,F401
    DEFAULT_FATIGUE_J,
    PUNCH_MASS,
    head_aim_funnel,
    punch_variety,
    quat_mul,
    quat_rotate_inverse,
    quat_yaw,
    realism4_terms,
    to_heading,
    yaw_quat,
)


class BoxingEnv(BoxingOpsMixin):
    TERMS = [
        "alive",
        "upright",
        "height",
        "face",
        "range",
        "close",
        "hit",
        "taken",
        "block",
        "lin_z",
        "ang",
        "act",
        "rate",
        "energy",
        "qvel",
        "limit",
        "slip",
        "stance",
        "legs",
        "lean",
        "fall",
        "ko",
        "style",
        "rope",
        "cutoff",
        "clinch",
    ]
    MODE = ""  # a subclass that is its own stage of training names it here

    @property
    def geom_xmat(self) -> torch.Tensor:
        """Each geom's world rotation, (N, G, 3, 3). MuJoCo Warp 4.1 keeps only geom_xquat (w, x, y, z);
        cached once per physics step and invalidated whenever _physics_step/_physics_forward mutates dw."""
        cached = getattr(self, "_geom_xmat_cache", None)
        if cached is not None:
            return cached
        q = self.geom_xquat
        w, x, y, z = q.unbind(-1)
        mat = torch.stack(
            (
                1 - 2 * (y * y + z * z),
                2 * (x * y - w * z),
                2 * (x * z + w * y),
                2 * (x * y + w * z),
                1 - 2 * (x * x + z * z),
                2 * (y * z - w * x),
                2 * (x * z - w * y),
                2 * (y * z + w * x),
                1 - 2 * (x * x + y * y),
            ),
            -1,
        ).unflatten(-1, (3, 3))
        self._geom_xmat_cache = mat
        return mat

    def invalidate_geom_xmat(self) -> None:
        """Clears the cached rotation matrices after any MuJoCo Warp step, forward, or reset."""
        self._geom_xmat_cache = None

    def __init__(
        self,
        xml_path: str,
        num_envs: int,
        device: str = "cuda",
        seed: int = 0,
        control_decimation: int = 4,
        episode_len_s: float = 12.0,
        action_scale: float = 0.5,
        action_clip: float = 3.0,
        nconmax: int = 0,
        njmax: int = 0,
        cuda_graph: bool = True,
        obs_noise: float = 0.0,
        push_vel: float = 0.0,
        hit_w: float = 0.6,
        taken_w: float = 0.5,
        fall_penalty: float = 4.0,
        ko_bonus: float = 4.0,
        range_m: float = 0.78,
        hit_cap: float = 9.0,
        survivor_bootstrap: bool = False,
        daze: bool = False,
        daze_tau: float = 2.5,
        daze_lo: float = 14.0,
        daze_hi: float = 36.0,
        daze_weak: float = 0.45,
        daze_body: float = 0.3,
        legs_out_s: float = 0.7,
        block_w: float = 0.0,
        verbose: bool = False,
        handover: dict = None,
        handover_share: float = 0.15,
        speed_limit: bool = False,
        fatigue_j: float = 0.0,
        fatigue_rec_s: float = 20.0,
        fatigue_weak: float = 0.4,
        start_spread: float = 1.0,
        sep_hi: float = 2.2,
        rope_w: float = 0.0,
        cutoff_w: float = 0.0,
        action_rate_w: float = 0.0,
        obs_delay_max: int = 0,
        seek_w: float = 0.0,
        ropes_start: float = 0.0,
        hit_push: float = 0.0,
        stagger_v: float = 0.0,
        stagger_s: float = 0.3,
        stagger_drive: float = 0.55,
        hurt_full: float = 0.0,
        hurt_hi: float = 0.4,
        hurt_weak: float = 0.25,
        hurt_tau: float = 600.0,
        obs_state: tuple = (),
        body_drain: float = 0.0,
        clinch_w: float = 0.0,
        selfcontact_w: float = 0.0,
        repeat_decay: float = 1.0,
        combo_w: float = 0.0,
        combo_s: float = 0.8,
        hurt_start: float = 0.0,
        fatigue_ceiling: bool = False,
        slow_v: float = 0.0,
        head_mult: float = 1.0,
        arms_w: float = 0.0,
        bodies: int = 0,
        body_mult: float = 1.0,
        head_aim_w: float = 0.0,
        style_over: dict = None,
        escape_w: float = 0.0,
        flail_w: float = 0.0,
        action_filter: float = 0.0,
        blend_steps: int = 0,
        obs_delay: int = 0,
        realism_for: tuple = (),
        default_rules: bool = False,
        recover_w: float = 0.0,
        recover_s: float = 3.0,
        handover_reserve: float = 1.0,
        handover_yaw: float = 0.6,
        xcom_w: float = 0.0,
        stall_w: float = 0.0,
        stall_s: float = 2.0,
        domain_rand=None,
        muscle: str = "",
        muscle_over: dict = None,
        muscle_for: tuple = (),
        energy_w: float = None,
        hit_bank: str = "",
        hit_every_s: float = 4.0,
        hit_scale: float = 1.0,
        hit_min_v: float = 1.0,
        smother_w: float = 0.0,
        smother_m: float = 0.55,
        guard_w: float = 0.0,
        blade_w: float = 0.0,
        circle_w: float = 0.0,
        guard_pose_w: float = 0.0,
        guard_pose: str = "clips/guard_pose.json",
        accuracy_w: float = 0.0,
        accuracy_cap: float = 0.5,
        throw_w: float = 0.0,
        unanswered_decay: float = 1.0,
        head_share_w: float = 0.0,
        head_share_floor: float = 0.5,
        phys=None,
    ):
        wp.init()
        wp.config.verbose_warnings = verbose
        if device == "cpu":
            # The viewer's case: one world on the CPU, so that watching does not take the GPU from training.
            wp.set_device("cpu")
        else:
            wp.set_device(device)  # back from a CPU env made earlier in this process (the tests make both)
        self.device = device
        self.xml_path = os.path.abspath(xml_path)
        self.N = num_envs
        self.decimation = control_decimation
        self.action_scale = action_scale
        self.action_clip = action_clip
        self.obs_noise = obs_noise
        self.push_vel = push_vel
        self.hit_w, self.taken_w = hit_w, taken_w
        self.fall_penalty, self.ko_bonus = fall_penalty, ko_bonus
        # What the end of an episode means to the fighter left standing when the other one falls. Off, it
        # is an ending like any other, and that turned out to be a reason never to put anybody down: a
        # fighter earns about 0.8 a step just for standing in range, an episode has hundreds of steps
        # left in it, and the knockdown that ends it early pays 4. The eight-hour match of 2026-10-01
        # learned exactly that: 1.7 hits a second each, and 0.03 knockdowns a minute. On, the survivor's
        # episode is cut short rather than ended (its value is carried over, as at a time-out), so a
        # knockdown costs it nothing and the bonus is all profit.
        self.survivor_bootstrap = survivor_bootstrap
        # Being hit has a consequence, the one it has in the game (Sim/Fighter.cs). Every landed punch adds
        # its closing speed to the daze of the fighter who took it (in full to the head, a share to the
        # body), and the daze drains away with a time constant of a couple of seconds. Above daze_lo the
        # joint drives weaken, down to (1 - daze_weak) of their strength at daze_hi; at daze_hi the legs go
        # altogether for legs_out_s, which puts the fighter on the canvas. Without this a fighter that
        # stands and trades for ever loses nothing by it, and that is what eight hours of training found.
        self.daze_on = daze
        self.daze_tau, self.daze_lo, self.daze_hi = daze_tau, daze_lo, daze_hi
        self.daze_weak, self.daze_body, self.legs_out_s = daze_weak, daze_body, legs_out_s
        # Paid to a fighter whose glove or forearm is in the way of a punch coming at its head.
        self.block_w = block_w
        # How far from the guard an episode may begin, as a multiple of the usual 0.06 rad a joint and 0.15 m/s:
        # a boxer that has only ever started in its guard is lost when it is handed a body in any other state.
        self.start_spread = start_spread
        # The furthest apart two boxers begin. At 2.2 m a match policy never has to walk in: put 2.5 to 3.5 m from
        # its opponent, as a boxer is after a knockdown, Matt's fell over on the way in 22 of 60 trials, whether
        # the opponent boxed, stood still or was not there (carry_diag, 2026-10-03). That was "carrying on".
        self.sep_hi = sep_hi
        # Ringcraft, both off unless asked for: a charge for being walked onto the ropes by an opponent that holds
        # the middle of the ring, and a payment for doing that to the opponent (cutting the ring off). See step().
        self.rope_w, self.cutoff_w = rope_w, cutoff_w
        # Tying up, off unless asked for: paid to a hurt boxer (daze past half of where its legs go) for both gloves
        # resting on the opponent's trunk at no punching speed, chest to chest. Needs --daze; see step().
        self.clinch_w = clinch_w
        # Four more, all off unless asked for (2026-10-16, staged). action_rate_w: a charge on the squared change in
        # action between control steps on top of every stage's own small one, for smoother drives. obs_delay_max: the
        # observation is 0 to this many control steps late, drawn per fighter per episode (the last action, which
        # the boxer knows, is never late); the game mirrors it only from a config's rules_<brain> (2026-10-30), so this makes a brain robust
        # to lag. seek_w: paid per m/s of closing on the opponent while outside punching range, whatever the boxer's
        # style (Phase F2: the owner's "seek out the closest opponent and move forward to attack"; in a pair the
        # nearest on its feet is the one opponent). ropes_start: the share of episodes that begin as the free-for-
        # all's rounds do, both boxers at the ropes facing the middle (Phase F3).
        self.action_rate_w, self.obs_delay_max = action_rate_w, int(obs_delay_max)
        self.seek_w, self.ropes_start = seek_w, ropes_start
        if seek_w and not self.MODE:  # the bout's step only; footwork and get-up have steps of their own
            self.TERMS = self.TERMS + ["seek"]
        # Extrapolated CoM (xCoM) support-segment stability and anti-stall pressure shaping (both off by default).
        self.xcom_w, self.stall_w, self.stall_s = xcom_w, stall_w, stall_s
        if xcom_w and not self.MODE:
            self.TERMS = self.TERMS + ["xcom"]
        if stall_w and not self.MODE:
            self.TERMS = self.TERMS + ["stall"]
        # Five more, all off unless asked for (2026-10-16 night, staged). selfcontact_w: a charge per centimetre of
        # a boxer's own parts pressed into each other (MuJoCo's soft contacts: the harder they press, the deeper), for
        # the guard the footwork brain held against itself, arm actions at the clip (AGENTS: a small self-contact
        # penalty when a policy leans on it); the bout's and footwork's steps. repeat_decay: the third jab in a row is
        # worth repeat_decay^2 of the first (a punch is its hand and where it lands; a pause of 2 s starts afresh), for
        # the spam (tasks.md G14). combo_w: paid per m/s of a punch landing within combo_s of one from the other hand.
        # hurt_start: the share of episodes that begin dazed, 55-90% of the way to the legs going, so the clinch's pay
        # is ever earned (H7; needs --daze). fatigue_ceiling: a tired drive's torque is capped at what is left of its
        # force range, instead of its spring being weakened (a weak spring still reaches full torque on a big ask).
        self.selfcontact_w, self.repeat_decay, self.combo_w, self.combo_s = (
            selfcontact_w,
            repeat_decay,
            combo_w,
            combo_s,
        )
        self.hurt_start = hurt_start
        # slow_v: a landed punch slower than this (m/s) is worth (speed / slow_v)^2 of its pay, for the exam's attack line
        # (a mean landing speed of 4 m/s times the boxer's speed factor): pats stop paying. 0 = off.
        self.slow_v = slow_v
        # 2026-10-19: head_mult scales every fighter's head price (style "head", 1.5 by default): Matt landed 0% to the head.
        # arms_w: r["legs"]'s pull to the guard pose for the arms (shoulders, elbows), so the hands come back to the chin.
        self.head_mult, self.arms_w = head_mult, arms_w
        if selfcontact_w and self.MODE != "getup":  # getting up leans on its own arms by design
            self.TERMS = self.TERMS + ["self"]
        if combo_w and not self.MODE:
            self.TERMS = self.TERMS + ["combo"]
        if arms_w and not self.MODE:  # the bout's step only
            self.TERMS = self.TERMS + ["arms"]
        # 2026-10-19 day (head diagnostic, since retired): Matt and Sokol keep Nick's range but their fast gloves pass 21-28 cm below the
        # head (Nick, Zombie 6-9 cm), so the head's price is never met. head_aim_w pays per m/s a glove closes on the head
        # while within 25 cm of it (a dense lead to head height); body_mult scales the body's price as head_mult the head's.
        self.head_aim_w = head_aim_w
        if head_aim_w and not self.MODE:
            self.TERMS = self.TERMS + ["aim"]
        # 2026-10-30 (realism pass), both off unless asked for. escape_w: paid per m/s a boxer comes out of the last metre
        # before the ropes (the same `pinned` as rope_w's), charged as much for going in: a potential, so walking in and
        # out again nets nothing and only getting off the ropes pays. flail_w: a charge per (rad/s)^2 of a hand's
        # shoulder and elbow speed while that hand is not punching (no glove closing on the target within 60 cm in the
        # last 0.4 s), so arms move fast only to punch.
        self.escape_w, self.flail_w = escape_w, flail_w
        if escape_w and not self.MODE:
            self.TERMS = self.TERMS + ["escape"]
        if flail_w and self.MODE != "getup":
            self.TERMS = self.TERMS + ["flail"]
        # 2026-12-09 (realism pass 2, after watching the game's bouts: chest to chest all round, square and upright, hands
        # low, 0% to the head, 69% of "punches" landing). All off unless asked for; the bout's step only.
        # hit_min_v: the closing speed a glove needs for a landing to be a punch (m/s; 1.0 is the rule every shipped brain
        # was trained under). A shove from 30 cm at 1-2 m/s is not a punch: a real jab arrives at 5 m/s and more.
        # smother_w: a charge per step for standing chest to chest, rising from 0 at smother_m (pelvis to pelvis, m) to its
        # full weight 20 cm closer, so boxers fight at punching range and close in only to throw.
        # guard_w: paid per step for each idle hand (not punching for 0.4 s) at its side of the chin, 12 cm scale.
        # blade_w: paid per step for a bladed stance, one foot about 25 cm ahead of the other along the facing direction
        # (either foot, so a southpaw is as good as an orthodox boxer).
        # circle_w: paid per m/s of moving round the opponent (speed across the line between them, held to 0.8) while
        # within a metre of punching range: ring movement, angles, not standing planted.
        self.hit_min_v, self.smother_w, self.smother_m = float(hit_min_v), smother_w, smother_m
        self.guard_w, self.blade_w, self.circle_w = guard_w, blade_w, circle_w
        # Realism pass 3 (2026-12-09). guard_pose_w: paid per step for each idle hand (not punching for 0.4 s) whose arm
        # holds the guard real boxers hold between punches (tools/guard_pose.py from the CMU clips: elbows bent about
        # 2.3 rad, upper arms raised), and the trunk's slight forward lean, within each joint's spread there.
        # accuracy_w: real boxers land about one punch in three. Each fighter's punches thrown (a glove closing on the
        # head or body at 3.5 m/s or more, one a hand every 0.35 s; the game's and the exam's count) and landed are
        # averaged over about 10 s; every landing while that share is above accuracy_cap is charged by how far above.
        self.guard_pose_w, self.accuracy_w, self.accuracy_cap = guard_pose_w, accuracy_w, accuracy_cap
        # Realism pass 4 (2026-12-10): reward clean throws at range (even if blocked/slipped), decay unanswered
        # landed spam streaks, and steer body-only boxers toward head shots below head_share_floor. All off by default.
        self.throw_w = float(throw_w)
        self.unanswered_decay = float(unanswered_decay)
        self.head_share_w = float(head_share_w)
        self.head_share_floor = float(head_share_floor)
        for t, w in (
            ("smother", smother_w),
            ("guard", guard_w),
            ("blade", blade_w),
            ("circle", circle_w),
            ("gpose", guard_pose_w),
            ("accuracy", accuracy_w),
            ("throw", throw_w),
            ("head_share", head_share_w),
        ):
            if w and not self.MODE:
                self.TERMS = self.TERMS + [t]
        self._guard_pose_file = guard_pose
        # 2026-11-01 (carrying on): the exam's line is "still up 3 s after the match policy took over", and starting
        # more episodes from get-up states (--handover-share 0.75) made it worse. recover_w pays, in an episode begun
        # from the hand-over bank, 0.2 a step for being up and charges recover_w x the fall penalty again for falling,
        # both only for the first recover_s seconds: the hand-over itself is what is rewarded.
        self.recover_w, self.recover_s = recover_w, recover_s
        self.handover_reserve = handover_reserve
        self.handover_yaw = handover_yaw
        if recover_w and not self.MODE:
            self.TERMS = self.TERMS + ["recover"]
        # The share of the charges for effort (power, action size, action change) in force. The trainer holds it
        # at 0 while a skill is being found and brings it back (--effort-free-iters): charged from the first
        # step, a boxer that cannot punch yet learns that standing still is cheapest (bag_trump2, 2026-10-03).
        self.effort_scale = 1.0
        # The penalty weights of the training config (Training/config/reward.json): torque^2, joint speed^2, pelvis
        # angular velocity^2, action change^2 and foot slip, each its own weight. torque^2 and joint speed^2 came
        # 2026-11-20 and are charged (and logged, rt_torque / rt_jvel) only when their weight is not 0.
        self.pen = penalties(self.MODE or "boxing")
        # 2026-11-25 (opt-in): energy_w, when given, is the run's weight on the mechanical work sum |tau omega| (rt_work).
        if energy_w is not None:
            self.pen["mech_work"] = float(energy_w)
        self.TERMS = self.TERMS + [
            t for t, k in (("torque", "torque_sq"), ("jvel", "joint_vel_sq"), ("work", "mech_work")) if self.pen[k]
        ]
        # 2026-11-25 (the progressive batch): the hard physical limits (envs/constraints.py, a limits.PhysRanges): gravity
        # scale, motor torque caps, actuator lag and compliant stops, each applied at the last step of _drive. Its
        # range-of-motion charge is a reward term of its own (rt_rom) only when its weight is not 0.
        self._phys = phys
        if phys is not None and phys.rom_w > 0.0:
            self.TERMS = self.TERMS + ["rom"]
        # Three more upgrades of 2026-11-25, each off unless asked for: domain_rand (an envs.randomize.RandRanges),
        # hit_bank (a tools/hits_to_bank.py .npz; one shove from it every hit_every_s per fighter, impulses x hit_scale),
        # muscle "hill" (envs/muscle.py) for the fighters in muscle_for (all of them when it is empty), muscle_over its
        # parameters over the config's. A fighter whose config already has a muscle block runs it, as the game does.
        self._domain_rand, self._hit_bank = domain_rand, hit_bank
        self.hit_every_s, self.hit_scale = hit_every_s, hit_scale
        if muscle not in ("", HILL):
            raise ValueError(f"muscle must be '' or '{HILL}', not {muscle!r}")
        self.range_m = range_m
        self.hit_cap = hit_cap
        # How far a glove has to come back off the target before it can score again: a punch has a
        # wind-up, a pat does not.
        self.rearm_m = 0.30
        self.use_cuda_graph = cuda_graph and device.startswith("cuda")
        self.rng = torch.Generator(device=device)
        self.rng.manual_seed(seed)

        # bodies (2026-10-19, the Melee): that many boxers down on the canvas, solid, as the free-for-all leaves them; each
        # episode each lies somewhere in the ring clear of the two fighters (or, a quarter of the time, is taken away).
        # ponytail: a fixed lying shape on a mocap body, not a ragdoll, and not in the observation; a brain only feels it.
        self.n_bodies = int(bodies)
        self.m = lying_bodies(xml_path, self.n_bodies) if self.n_bodies else mujoco.MjModel.from_xml_path(xml_path)
        m = self.m
        self.spar = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_BODY, "b_pelvis") >= 0
        self.K = 2 if self.spar else 1
        self.mode = self.MODE or ("spar" if self.spar else "bag")
        self._prepare_model(m)
        sync_body_layers(m)  # MuJoCo 4.1 filters by body masks too: a layer moved in _prepare_model must reach them
        self.dt = float(m.opt.timestep) * control_decimation
        self.episode_len_s = float(episode_len_s)
        self.max_steps = int(episode_len_s / self.dt)

        base = os.path.basename(xml_path)
        stem = base[: base.rfind("_")]
        with open(os.path.join(os.path.dirname(xml_path), stem + "_policy_config.json"), "r", encoding="utf-8") as f:
            cfg = json.load(f)
        # A match between two different bodies carries one config per fighter; everything that depends
        # on the body (guard pose, joint limits, standing height, sizes) is therefore held per fighter.
        self.cfgs = cfg["fighters"] if "fighters" in cfg else [cfg] * self.K
        self.names = list(cfg["names"]) if "names" in cfg else [cfg.get("name", stem)] * self.K
        # style_over {name: {key: value}} (2026-10-19, train_gauntlet.py --style): a fighter's style keys replaced for this run only.
        self.cfgs = [
            dict(c, style={**c.get("style", {}), **style_over[n]}) if n in (style_over or {}) else c
            for n, c in zip(self.names, self.cfgs)
        ]
        self.hetero = self.K == 2 and self.names[0] != self.names[1]
        self.cfg = self.cfgs[0]
        order = self.cfg["joint_order"]
        self.A = len(order)
        self.obs_dim = 9 + 3 * self.A + 3 + 9 + 6 + 6 + 2 + 2
        # Sensor noise in each number's own units (times obs_noise): one size for all of them was the whole
        # signal of the gravity vector, which moves a few hundredths, and nothing to a joint speed of 20 rad/s.
        A_ = self.A
        self.noise_scale = torch.tensor(
            [0.05] * 3
            + [0.1] * 3
            + [0.005] * 3  # base velocity, turn rate, gravity
            + [0.01] * A_
            + [0.3] * A_
            + [0.0] * A_  # joint angles, joint speeds, last action (known exactly)
            + [0.0] * 2
            + [0.01]  # feet down, height
            + [0.02] * 6
            + [0.1] * 3  # target head and body, target head velocity
            + [0.02] * 12
            + [0.02] * 2
            + [0.01] * 2,  # gloves, facing, place in the ring
            device=device,
        )
        self.ring_half = float(cfg.get("ring_half", self.cfg.get("ring_half", 3.05)))

        # The Hill muscle, fighter by fighter: written into the fighter's config (its "muscle" block), which the run's
        # latest_*_policy_config.json carries to the game. It takes the place of the linear speed limit (its force-velocity
        # curve is that rule), so a muscled fighter's speed_limit is off.
        self.hill_k = [
            (muscle == HILL and (not muscle_for or n in muscle_for)) or is_hill(c)
            for n, c in zip(self.names, self.cfgs)
        ]
        self.muscle_params = [
            params_from(c.get("muscle") if is_hill(c) else None, **(muscle_over or {})) if h else None
            for h, c in zip(self.hill_k, self.cfgs)
        ]
        self.cfgs = [
            dict(c, muscle=p.block(), speed_limit=False) if p is not None else c
            for p, c in zip(self.muscle_params, self.cfgs)
        ]
        self.cfg = self.cfgs[0]

        # Fighter by fighter: a boxer trained under the rule can meet one that was not. default_rules (2026-10-30, AGENTS.md
        # section 3, the trainers pass it unless --legacy-rules): a fighter whose config does not say is trained with the
        # speed limit and DEFAULT_FATIGUE_J of fatigue; one whose config says (every shipped boxer: true, 20000) keeps its own.
        limited = [
            (speed_limit or bool(c.get("speed_limit", default_rules))) and not h for c, h in zip(self.cfgs, self.hill_k)
        ]
        self.limited = limited
        self.speed_limit = any(limited)
        self.rules_defaulted = [
            n for n, c in zip(self.names, self.cfgs) if default_rules and not ("speed_limit" in c and "fatigue_j" in c)
        ]
        if self.rules_defaulted:
            print(
                f"[rules] {', '.join(self.rules_defaulted)}: the config does not say, so the speed limit and fatigue are on "
                f"(default_rules). Write them into the boxer's models config (tools/set_rules.py) before the game plays this brain.",
                flush=True,
            )
        # Two rules of a brain (2026-10-30), each the fighter's own: from the argument for the fighters in realism_for (all
        # of them when it is empty), else from its config's rules_<brain> (what the game's MjBoxer reads for that brain).
        # action_filter: the action the drives get is filter x the last one + (1 - filter) x the policy's (0 = off); the
        # observation's last action is that one. obs_delay: the observation is this many control steps late (the last
        # action never is), at least; obs_delay_max still draws up to that many per episode on top, for robustness.
        self.brain = {"footwork": "footwork", "getup": "getup"}.get(self.MODE, "match")
        mine = lambda n: not realism_for or n in realism_for
        rules = [c.get(f"rules_{self.brain}", {}) for c in self.cfgs]
        self.act_filter_k = [
            float(action_filter) if action_filter and mine(n) else float(r.get("action_filter", 0.0))
            for n, r in zip(self.names, rules)
        ]
        self.delay_lo_k = [
            int(obs_delay) if obs_delay and mine(n) else int(r.get("obs_delay", 0)) for n, r in zip(self.names, rules)
        ]
        self.delay_hi_k = [
            max(lo, int(obs_delay_max), int(r.get("obs_delay_max", 0))) for lo, r in zip(self.delay_lo_k, rules)
        ]
        assert all(0.0 <= f < 1.0 for f in self.act_filter_k), "action_filter is a share of the last action: 0 <= f < 1"
        self.filter_on = any(f > 0.0 for f in self.act_filter_k)
        # blend_steps (2026-10-31): a brain taking the body eases in. For its first n control steps the target is
        # w x the pose the body had when it took over + (1 - w) x the brain's own, w = 1 - step / n (MjBoxer.Drive).
        self.blend_k = [
            int(blend_steps) if blend_steps and mine(n) else int(r.get("blend_steps", 0))
            for n, r in zip(self.names, rules)
        ]
        self.blend_on = any(b > 0 for b in self.blend_k)
        self.obs_delay_max = max(self.delay_hi_k)
        for p, c, on in zip(("a_", "b_"), self.cfgs, limited):
            if on:
                for n, fl, vl in zip(order, c["force_limit"], c["velocity_limit"]):
                    m.dof_damping[m.jnt_dofadr[mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_JOINT, p + n)]] += fl / vl
        d0 = mujoco.MjData(m)
        mujoco.mj_resetDataKeyframe(m, d0, 0)
        mujoco.mj_forward(m, d0)
        self.mw = mjw.put_model(m)
        self.mw.opt.warn_overflow = verbose
        # Two bodies touching each other, the floor and themselves need more room than one runner did.
        nconmax = (nconmax or (128 if self.spar else 64)) + 32 * self.n_bodies
        njmax = njmax or (512 if self.spar else 256)
        self.dw = mjw.put_data(m, d0, nworld=num_envs, nconmax=nconmax, njmax=njmax)

        self.qpos = wp.to_torch(self.dw.qpos)
        self.qvel = wp.to_torch(self.dw.qvel)
        self.ctrl = wp.to_torch(self.dw.ctrl)
        self.xquat = wp.to_torch(self.dw.xquat)
        self.xpos = wp.to_torch(self.dw.xpos)
        self.site_xpos = wp.to_torch(self.dw.site_xpos)
        self.geom_xpos = wp.to_torch(self.dw.geom_xpos)
        self.geom_xquat = wp.to_torch(self.dw.geom_xquat)  # geom_xmat (the property above) is read from it
        self.act_force = wp.to_torch(self.dw.actuator_force)
        if self.n_bodies:
            self.mocap_pos, self.mocap_quat = wp.to_torch(self.dw.mocap_pos), wp.to_torch(self.dw.mocap_quat)

        def ids(kind, fmt_name):
            out = []
            for p in ("a_", "b_")[: self.K]:
                i = mujoco.mj_name2id(m, kind, p + fmt_name)
                if i < 0:
                    raise ValueError(f"model has no {p}{fmt_name}")
                out.append(i)
            return out

        B, G, J = mujoco.mjtObj.mjOBJ_BODY, mujoco.mjtObj.mjOBJ_GEOM, mujoco.mjtObj.mjOBJ_JOINT
        L = lambda x: torch.tensor(x, device=device, dtype=torch.long)
        self.pelvis = L(ids(B, "pelvis"))
        self.g_head = L(ids(G, "head_geom"))
        self.g_torso = L(ids(G, "torso_geom"))
        self.g_glove = L([[mujoco.mj_name2id(m, G, p + f"glove_{s}") for s in "lr"] for p in ("a_", "b_")[: self.K]])
        self.g_foot = L([[mujoco.mj_name2id(m, G, p + f"foot_{s}_geom") for s in "lr"] for p in ("a_", "b_")[: self.K]])
        self.g_forearm = L(
            [[mujoco.mj_name2id(m, G, p + f"forearm_{s}_geom") for s in "lr"] for p in ("a_", "b_")[: self.K]]
        )
        roots = ids(J, "root")
        self.root_q = [int(m.jnt_qposadr[r]) for r in roots]
        self.root_v = [int(m.jnt_dofadr[r]) for r in roots]
        jq, jv = [], []
        for p in ("a_", "b_")[: self.K]:
            js = [mujoco.mj_name2id(m, J, p + n) for n in order]
            jq.append([int(m.jnt_qposadr[j]) for j in js])
            jv.append([int(m.jnt_dofadr[j]) for j in js])
        self.jq, self.jv = L(jq), L(jv)  # (K, A)
        # Actuators are written fighter by fighter in joint order, so the control vector is just the
        # flattened (K, A) target. Check rather than assume.
        for k, p in enumerate(("a_", "b_")[: self.K]):
            for i, n in enumerate(order):
                assert mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_ACTUATOR, p + n) == k * self.A + i

        F = lambda rows: torch.tensor(np.array(rows), device=device, dtype=torch.float32)
        K = self.K
        size = m.geom_size
        # Sizes straight from the model, per fighter. "Own" ones are shaped to broadcast over (N, K, glove).
        self.r_glove = F([size[int(self.g_glove[k, 0]), 0] for k in range(K)]).view(1, K, 1)
        self.r_head_k = F([size[int(self.g_head[k]), 0] for k in range(K)])
        self.r_torso_k = F([size[int(self.g_torso[k]), 0] for k in range(K)])
        self.torso_half_k = F([size[int(self.g_torso[k]), 1] for k in range(K)])
        self.foot_half = F([size[int(self.g_foot[k, 0])] for k in range(K)]).view(1, K, 1, 3)
        self.r_forearm = F([size[int(self.g_forearm[k, 0]), 0] for k in range(K)]).view(1, K, 1, 1)
        self.forearm_half = F([size[int(self.g_forearm[k, 0]), 1] for k in range(K)]).view(1, K, 1, 1)

        # A fighter's style: how it is paid, fighter by fighter, from its own config (rig_to_mjcf.py copies
        # it out of the rig file). Nothing here changes what a hit is or what it does to the one who takes
        # it: two fighters in one ring are paid differently for the same exchange, and that is what makes
        # one a brawler and the other a counter-puncher. A config with no style is the plain boxer.
        def style(key: str, default: float) -> torch.Tensor:
            return F([float(c.get("style", {}).get(key, default)) for c in self.cfgs])  # (K,)

        self.s_hit = style("hit", 1.0)  # what landing a punch is worth, as a multiple
        self.s_head, self.s_body = style("head", 1.5) * head_mult, style("body", 1.0) * body_mult
        self.s_hand = torch.stack([style("hand_l", 1.0), style("hand_r", 1.0)], -1)  # (K, 2)
        self.s_power = style("power", 1.0)  # above 1 a hard punch is worth more than its speed; below 1, less
        self.s_pace = style("pace_s", 0.6)  # the gap between punches that is paid in full
        self.s_taken = style("taken", 1.0)  # what being hit costs, as a multiple
        self.s_block = style("block_w", block_w)
        self.s_counter = style("counter", 1.0)  # a punch landed within a second of stopping one
        self.s_range = style("range_m", range_m)
        self.s_press = style("press", 0.0)  # paid for walking in on the target from outside its range
        self.s_crowd = style("crowd", 0.0)  # charged for standing closer than its range
        self.s_energy = style("energy", 1.0)
        # The blitz cycle (2026-12-16, Alan, the owner's "stays away for a couple seconds and then runs in with a burst
        # of punching until tired, then stays away again, and repeats"): a fighter whose style has blitz_hi > 0 is
        # either resting or blitzing, by its own reserve (envs/boxing_base._spend), with a gap between the two so it
        # does not flicker: it starts a blitz once the reserve is back to blitz_hi and ends it at blitz_lo. Blitzing,
        # it is paid blitz_w per m/s of walking in from outside its range, and its punches are worth what its style
        # says. Resting, it is paid rest_w per m/s of walking away while nearer than rest_m and charged rest_w per
        # metre inside rest_m; its punches are worth rest_hit of that, and the range term is not paid (it would pull
        # it back in). Which one it is in is not observed; its reserve is (obs_state), and its distance tells the two
        # apart in the gap. Pure reward shaping: nothing about the body or a punch changes.
        self.s_blitz_hi = style("blitz_hi", 0.0)
        self.s_blitz_lo = style("blitz_lo", 0.5)
        self.s_blitz_w = style("blitz_w", 0.0)
        self.s_rest_m = style("rest_m", 1.4)
        self.s_rest_w = style("rest_w", 0.0)
        self.s_rest_hit = style("rest_hit", 1.0)
        self.cycler = self.s_blitz_hi > 0.0  # (K,)
        self.cycle_on = bool(self.cycler.any()) and not self.MODE
        if self.cycle_on:
            self.TERMS = self.TERMS + ["cycle"]
        # Where each fighter's head, body and gloves are from its pelvis when it stands in its guard, in
        # its own heading: what a stand-in for it looks like to the other one (the game's MujocoRing keeps
        # the same four offsets for the same purpose).
        self.guard_head, self.guard_body, self.guard_glove = [], [], []
        for k in range(K):
            pel = int(self.pelvis[k])
            yaw0 = float(quat_yaw(torch.tensor(d0.xquat[pel], dtype=torch.float32)))
            c0, s0 = math.cos(yaw0), math.sin(yaw0)
            rel0 = lambda p: [
                c0 * (p[0] - d0.xpos[pel][0]) + s0 * (p[1] - d0.xpos[pel][1]),
                -s0 * (p[0] - d0.xpos[pel][0]) + c0 * (p[1] - d0.xpos[pel][1]),
                p[2] - d0.xpos[pel][2],
            ]
            self.guard_head.append(rel0(d0.geom_xpos[int(self.g_head[k])]))
            self.guard_body.append(rel0(d0.geom_xpos[int(self.g_torso[k])]))
            self.guard_glove.append([rel0(d0.geom_xpos[int(self.g_glove[k, i])]) for i in range(2)])
        self.guard_head, self.guard_body, self.guard_glove = F(self.guard_head), F(self.guard_body), F(self.guard_glove)

        if not self.spar:
            self.bag_q = int(m.jnt_qposadr[mujoco.mj_name2id(m, J, "bag_swing")])
            self.bag_v = int(m.jnt_dofadr[mujoco.mj_name2id(m, J, "bag_swing")])
            self.s_bag_head = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_SITE, "bag_head")
            self.s_bag_body = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_SITE, "bag_body")
            self.g_bag = mujoco.mj_name2id(m, G, "bag_geom")
            self.r_bag = float(m.geom_size[self.g_bag, 0])

        key = torch.tensor(m.key_qpos[0], device=device, dtype=torch.float32)
        self.default_qpos = key
        self.default_joint = key[self.jq].clone()  # (K, A)
        self.stand_height = torch.stack([key[q + 2] for q in self.root_q])  # (K,)
        self.joint_lo = F([c["lower"] for c in self.cfgs])  # (K, A)
        self.joint_hi = F([c["upper"] for c in self.cfgs])
        # Radians per unit of action, joint by joint: the config's action_scale_j where it has one (models/v3, each joint's
        # reach from the guard over the clip), else the one number for all of them, as every brain before v3 was trained.
        self.scale_ka = F([c.get("action_scale_j", [action_scale] * len(order)) for c in self.cfgs])  # (K, A)
        # The ceiling's numbers: each drive's force range from the model, per side (models/v3's are not symmetric).
        self.ceiling = torch.tensor(
            [fatigue_ceiling or bool(c.get("fatigue_ceiling", False)) for c in self.cfgs], device=device
        )
        fr = m.actuator_forcerange[: self.K * len(order)].reshape(self.K, len(order), 2)
        self.f_lo, self.f_hi = F(fr[..., 0]), F(fr[..., 1])
        self._kp = self._kv = None
        self.qvel_limit = F([c["velocity_limit"] for c in self.cfgs])  # (K, A): an old fighter's joints are slower
        # Two rules of a living body, each off unless asked for here or in the fighter's own config (which is
        # what the exam and the game read, so a policy trained under a rule is examined and played under it).
        # A muscle's strength falls with its speed: each joint is damped by its force limit over its speed
        # limit, so a drive pulling its hardest has nothing left over at the limit, which is then the body's
        # and not only a charge (the physics applies it every solver step). And a body tires: every
        # joule its drives put out is taken from a reserve that fills again over fatigue_rec_s; below half, the
        # drives weaken, down to (1 - fatigue_weak) with nothing left.
        # ponytail: the reserve is not in the observation (nor is the daze); a boxer cannot pace itself by it.
        # Give it an input with tools/widen_policy.py when pacing is wanted.
        self.fatigue_j_k = [
            float(fatigue_j or c.get("fatigue_j", DEFAULT_FATIGUE_J if default_rules else 0.0)) for c in self.cfgs
        ]
        self.fatigue_j = F(self.fatigue_j_k) * F(
            [float(c.get("strength", 1.0)) for c in self.cfgs]
        )  # (K,) a frail body has less
        self.fatigue_on = bool((self.fatigue_j > 0.0).any())
        self.tires = self.fatigue_j > 0.0  # (K,) which fighters tire
        self.fatigue_j = torch.where(self.tires, self.fatigue_j, torch.full_like(self.fatigue_j, float("inf")))
        self.fatigue_rec_s, self.fatigue_weak = fatigue_rec_s, fatigue_weak
        self.ceiling_on = self.fatigue_on and bool((self.ceiling & self.tires).any())
        # Four rules of a punch (2026-10-16, the owner's "50 head shots and no visible effect"), each the taker's
        # own, from its config or the argument, off unless asked for; the game's Fighter and MjRing do the same.
        # hit_push: a landed punch also pushes the taker's trunk, at the point it landed, with this share of the
        # punch's impulse (PUNCH_MASS x closing speed) over the next control step: MuJoCo's contact only passes on
        # the glove's own 0.8 kg, and the head is a ball on the trunk, so a head shot rocks the trunk back.
        # stagger_v: a head shot at least this fast holds the drives under stagger_drive for stagger_s.
        # hurt_full: punishment that lasts (the daze's input, draining over hurt_tau); at hurt_full the legs go at
        # (1 - hurt_hi) of daze_hi and the drives have lost hurt_weak. An episode begins anywhere up to 80% of it.
        # body_drain: a body shot takes the wind, this much of a tiring taker's reserve per m/s of the punch.
        # obs_state: the boxers (by name) whose last three numbers are their reserve, their own daze and the
        # opponent's as shares of where the legs go, in place of the command's zeros (the match stage only).
        rule = lambda arg, key: F([arg or float(c.get(key, 0.0)) for c in self.cfgs])
        self.hit_push, self.stagger_v, self.hurt_full = (
            rule(hit_push, "hit_push"),
            rule(stagger_v, "stagger_v"),
            rule(hurt_full, "hurt_full"),
        )
        self.body_drain = rule(body_drain, "body_drain")
        self.stagger_s, self.stagger_drive = stagger_s, stagger_drive
        self.hurt_hi, self.hurt_weak, self.hurt_tau = hurt_hi, hurt_weak, hurt_tau
        self.obs_state = torch.tensor(
            [n in obs_state or bool(c.get("obs_state", False)) for n, c in zip(self.names, self.cfgs)], device=device
        )
        # Host copies of fixed per-fighter values the step reads, so the step never reads the GPU back (a sync).
        self.obs_state_any = bool(self.obs_state.any())
        self.blend_n = torch.tensor(self.blend_k, device=device, dtype=torch.float32).view(1, -1)
        self.push_on = bool((self.hit_push > 0.0).any())
        if self.push_on:
            self.xfrc = wp.to_torch(self.dw.xfrc_applied)
            self.xipos = wp.to_torch(self.dw.xipos)
            self.b_torso = L(ids(B, "torso"))
            self.b_torso_i = [int(i) for i in ids(B, "torso")]
        leg = [i for i, n in enumerate(order) if n.split("_")[0] in ("hip", "knee", "ankle")]
        self.leg_idx = L(leg)
        self.arm_idx = L([i for i, n in enumerate(order) if n.split("_")[0] in ("shoulder", "elbow")])
        # Each hand's shoulder and elbow joints, left (the glove order's 0) then right (flail_w).
        self.hand_arm = L(
            [
                [i for i, n in enumerate(order) if n.split("_")[0] in ("shoulder", "elbow") and n.endswith(s)]
                for s in ("_l", "_r")
            ]
        )

        N, K, A = self.N, self.K, self.A
        z = lambda *shape: torch.zeros(*shape, device=device)
        self.last_action = z(N, K, A)
        self.prev_action = z(N, K, A)
        self.held = z(N, K, A)  # the pose a brain took the body in (blend_steps)
        self.step_count = z(N)
        self.episode_return = z(N, K)
        self.episode_len = z(N)
        self.armed = torch.ones(N, K, 2, dtype=torch.bool, device=device)  # per glove
        self.cool = z(N, K, 2)  # seconds before a glove can score again
        self.prev_closing = z(N, K, 2, 2)
        self.since_hit = torch.full((N, K), 99.0, device=device)  # seconds since this fighter landed one
        self.prev_glove = z(N, K, 2, 3)
        self.prev_head = z(N, K, 3)
        self.prev_body = z(N, K, 3)
        self.head_vel = z(N, K, 3)  # target head velocity, world
        self.prev_foot_xy = z(N, K, 2, 2)
        self.daze = z(N, K)
        self.legs_out = z(N, K)  # seconds the legs stay gone
        self.drive_scale = torch.ones(N, K, device=device)  # share of joint drive strength left
        self.reserve = torch.ones(N, K, device=device)  # what a tiring body has left, 0 to 1
        self.blitz = torch.ones(N, K, dtype=torch.bool, device=device)  # the blitz cycle's half (see the style)
        self.hurt = z(N, K)  # punishment that lasts, m/s of punches
        self.stagger = z(N, K)  # seconds a head shot holds the drives down
        self.legs_at = torch.full((N, K), float(daze_hi), device=device)  # the daze the legs go at, after the hurt
        self.push = z(N, K, 6)  # force and torque on the trunk next step
        self.prev_block = torch.zeros(N, K, 2, dtype=torch.bool, device=device)
        self.since_block = torch.full((N, K), 99.0, device=device)  # seconds since this fighter stopped a punch
        # The last punch each fighter landed, as hand x 2 + zone (-1 none), and how many in a row were that punch.
        self.last_kind = torch.full((N, K), -1, dtype=torch.long, device=device)
        self.streak = z(N, K)
        self.unanswered = z(N, K)
        self.prev_pinned = z(N, K)  # escape_w: last step's `pinned`
        self.since_punch = torch.full((N, K, 2), 99.0, device=device)  # flail_w: seconds since each hand punched
        self.since_throw = torch.full((N, K, 2), 99.0, device=device)  # accuracy_w: seconds since each hand threw
        self.thrown_avg = torch.full((N, K), 1.0, device=device)  # accuracy_w: punches thrown, a second, ~10 s average
        self.landed_avg = torch.full((N, K), 0.3, device=device)  # accuracy_w: punches landed, a second, ~10 s average
        self.head_avg = torch.full((N, K), 0.2, device=device)  # head_share_w: head landings, ~10 s average
        if self.guard_pose_w:
            gp = json.load(open(self._guard_pose_file))
            col = {j: order.index(j) for j in gp["joints"]}
            pose, spread = dict(zip(gp["joints"], gp["pose"])), dict(zip(gp["joints"], gp["spread"]))
            arm = lambda s: [f"shoulder_x_{s}", f"shoulder_z_{s}", f"elbow_{s}"]
            self.gp_idx = torch.tensor([[col[j] for j in arm(s)] for s in "lr"], device=device)  # (2,3)
            self.gp_pose = torch.tensor([[pose[j] for j in arm(s)] for s in "lr"], device=device)
            self.gp_tol = torch.tensor([[max(spread[j], 0.15) * 1.5 for j in arm(s)] for s in "lr"], device=device)
            self.gp_lean = (col["abdomen_y"], pose["abdomen_y"], max(spread["abdomen_y"], 0.1) * 1.5)
        self.act_filter = torch.tensor(self.act_filter_k, device=device).view(1, K, 1)
        self.gravity_world = torch.tensor([0.0, 0.0, -1.0], device=device)
        self._acc = {
            k: torch.zeros((), device=device)
            for k in (
                "ret_sum",
                "len_sum",
                "fell_sum",
                "done_n",
                "steps",
                "upright_sum",
                "dist_sum",
                "hits_head",
                "hits_body",
                "strength_sum",
                "strength_max",
                "glove_speed",
                "power_sum",
                "sat_sum",
                "ko_sum",
                "daze_sum",
                "weak_sum",
                "reserve_sum",
                "blitz_sum",
                "rec_ok",
                "rec_fell",
            )
        }
        self._acc.update({f"rt_{t}": torch.zeros((), device=device) for t in self.TERMS})
        # The same counts kept per fighter, for a match between two different ones.
        self._kacc = {
            k: torch.zeros(self.K, device=device)
            for k in (
                "hits",
                "speed",
                "fell",
                "ko",
                "ret",
                "blocks",
                "legs",
                "head",
                "rope",
                "cutoff",
                "clinch",
                "repeats",
                "combos",
                "self",
                "escape",
                "flail",
                "smother",
                "guard",
                "blade",
                "circle",
                "gpose",
                "accuracy",
                "thrown",
                "landed",
            )
        }
        if selfcontact_w:
            # Which fighter each shape belongs to (0 a_, 1 b_, -1 the ring, the floor, a cube or the bag).
            names = [mujoco.mj_id2name(m, mujoco.mjtObj.mjOBJ_BODY, int(b)) or "" for b in m.geom_bodyid]
            self.geom_owner = torch.tensor(
                [0 if n.startswith("a_") else 1 if (n.startswith("b_") and self.K == 2) else -1 for n in names],
                device=device,
                dtype=torch.long,
            )
        # Carrying on after a knockdown: a share of a fighter's episodes begin in a state its own get-up
        # policy left its body in (tools/make_handover_bank.py), not in its guard. `handover` maps a
        # fighter's name to that file; a fighter with no file starts every episode in its guard, as before.
        self.handover_share = handover_share
        self.bank = [None] * self.K
        for k, name in enumerate(self.names):
            path = (handover or {}).get(name)
            if path:
                z = np.load(path)
                self.bank[k] = {
                    key: torch.tensor(z[key], device=device, dtype=torch.float32)
                    for key in ("joint", "jvel", "z", "tilt", "lin", "ang")
                }
        # Which fighters began this episode from the bank (recover_w, the carrying-on stats).
        self.from_bank = torch.zeros(N, self.K, dtype=torch.bool, device=device)
        self._bank_use = torch.zeros(N, self.K, dtype=torch.bool, device=device)
        self._init_extra()
        self._init_upgrades()
        if self.obs_delay_max > 0:
            # Every caller of _observe (reset, each stage's step) gets the late observation; a subclass's own
            # _observe still reaches its base class's through super(), undelayed.
            self._obs_hist = None
            self._rows = torch.arange(N * K, device=device)
            # Each row's (fighter's) least and most lag; rows are (world, fighter), fighter fastest.
            self._lag_lo = torch.tensor(self.delay_lo_k, device=device, dtype=torch.long).repeat(N)
            self._lag_span = torch.tensor(
                [h - l + 1 for l, h in zip(self.delay_lo_k, self.delay_hi_k)], device=device, dtype=torch.long
            ).repeat(N)
            self._lag_plain = all(
                h - l + 1 == self.obs_delay_max + 1 for l, h in zip(self.delay_lo_k, self.delay_hi_k)
            )  # obs_delay_max's draw alone
            on_time = self._observe
            self._observe = lambda g: self._delayed(on_time(g))

        self._step_graph = None
        self._fwd_graph = None
        self._capture_graphs()
        self.reset()

    def _init_upgrades(self) -> None:
        """Domain randomisation, the Hill muscle and the hit bank, made after the stage's own set-up (which may give
        each world its own body) and before any CUDA graph is captured."""
        if self._domain_rand is not None:
            from .randomize import DomainRand

            self.dr = DomainRand(self, self._domain_rand)
            self._dr_obs_noise = float(self._domain_rand.obs_noise)
        if any(self.hill_k):
            F = lambda rows: torch.tensor(np.array(rows), device=self.device, dtype=torch.float32)
            plain = params_from(None)
            self.hill = HillDrive(
                [p or plain for p in self.muscle_params],
                F([c["force_limit"] for c in self.cfgs]),
                self.qvel_limit,
                self.joint_lo,
                self.joint_hi,
                self.N,
            )
            self.hill_on = torch.tensor(self.hill_k, device=self.device)
            n = self.K * self.A
            # A live view of each world's kp (the randomisation writes it in place).
            self._hill_kp = wp.to_torch(self.mw.actuator_gainprm)[:, :n, 0].reshape(-1, self.K, self.A)
        if self._hit_bank:
            from .hit_bank import HitShover

            self.hits = HitShover(self, self._hit_bank, self.hit_every_s, self.hit_scale)
        if self._phys is not None and self._phys.any:
            from .constraints import Constraints

            self.phys = Constraints(self, self._phys)

    def step(self, action: torch.Tensor):
        N, K, A = self.N, self.K, self.A
        action = self._take(action)
        self._drive(action)
        if self.push_on:
            # Last step's punches, on the trunks of those who took them, for this whole control step.
            for k in range(K):
                self.xfrc[:, self.b_torso_i[k]] = self.push[:, k]
        if self.push_vel > 0.0:
            # An occasional shove, about once every four seconds per fighter.
            for rv in self.root_v:
                shove = (torch.rand(N, generator=self.rng, device=self.device) < self.dt / 4.0).float()[:, None]
                self.qvel[:, rv : rv + 2].add_(shove * self._u(N, 2, lo=-self.push_vel, hi=self.push_vel))
        self._physics_step()
        self.step_count = self.step_count + 1.0

        g = self._geometry()
        lin_w, lin_b, ang_b, grav_b = self._base(g)
        pos, yaw = g["pos"], g["yaw"]
        upright = -grav_b[..., 2]

        # ---- gloves against the target's head and body
        glove = g["glove"]  # (N,K,2,3)
        v_glove = (glove - self.prev_glove) / self.dt
        self.head_vel = (g["t_head"] - self.prev_head) / self.dt
        v_head = self.head_vel[:, :, None]
        v_body = ((g["t_body"] - self.prev_body) / self.dt)[:, :, None]
        ax = g["t_axis"][:, :, None]

        def to_zone(centre, half):
            """Distance and direction from each glove to the nearest point of a zone's axis."""
            c = centre[:, :, None]
            along = ((glove - c) * ax).sum(-1)
            along = torch.minimum(torch.maximum(along, -half * torch.ones_like(along)), half * torch.ones_like(along))
            to = c + ax * along[..., None] - glove
            d = to.norm(dim=-1)
            return d, to / d.clamp_min(1e-4)[..., None]

        d_head, n_head = to_zone(g["t_head"], g["t_half_head"])
        d_body, n_body = to_zone(g["t_body"], g["t_half"])
        gap = torch.stack(
            [d_head - self.r_glove - g["t_r_head"], d_body - self.r_glove - g["t_r_body"]], -1
        )  # (N,K,2,2)
        # Speed along the surface normal only, so a glove sliding over the target is not a punch; and
        # the smaller of "closing on the target" and "moving at all", so a target that swings or walks
        # into a glove held still is not one either. (The first rehearsal found both: a glove rubbed up
        # and down the bag scored 17 "hits" a second at 11 m/s.)
        rel = torch.stack([((v_glove - v_head) * n_head).sum(-1), ((v_glove - v_body) * n_body).sum(-1)], -1)
        own = torch.stack([(v_glove * n_head).sum(-1), (v_glove * n_body).sum(-1)], -1)
        closing = torch.minimum(rel, own)
        # The step a glove arrives in, the contact has already slowed it: take the faster of this step
        # and the one before. Capped at what a trained boxer's glove does.
        speed = torch.maximum(closing, self.prev_closing).clamp(0.0, self.hit_cap)
        self.prev_closing = closing

        # One hit per landing, on whichever zone the glove is touching. To score again the glove has to
        # come away 30 cm and a quarter of a second has to pass.
        zone = gap.argmin(-1)  # (N,K,2): 0 head, 1 body
        nearest = gap.min(-1).values
        arriving = speed.gather(-1, zone[..., None]).squeeze(-1)
        self.cool = (self.cool - self.dt).clamp_min(0.0)
        landed = (nearest < 0.012) & self.armed & (arriving > self.hit_min_v) & (self.cool <= 0.0)  # (N,K,2)
        self.armed = (self.armed & ~landed) | (nearest > self.rearm_m)
        self.cool = torch.where(landed, torch.full_like(self.cool, 0.25), self.cool)
        to_the_head = landed & (zone == 0)
        strength = landed.float() * arriving * torch.where(zone == 0, 1.5, 1.0)
        # Paid in full only for a punch landing at least 0.6 s after the fighter's last, and falling off
        # with the square of anything quicker: five pats a second earn a third of what three punches in
        # two seconds do. (The second rehearsal settled on exactly those pats while the fall-off was linear.)
        pace = (self.since_hit / 0.6).clamp(0.0, 1.0).pow(2).clamp_min(0.05)
        plain = strength.sum(-1) * pace  # (N,K) what they are worth to anybody
        # The same punches as this fighter's own style prices them: which zone, which hand, how hard, how
        # often, and whether it has just stopped one. With no style this is `plain` exactly.
        k1 = lambda t: t.view(1, K, 1)
        worth = (
            landed.float()
            * arriving
            * (arriving / 6.0).clamp_min(0.1).pow(k1(self.s_power) - 1.0)
            * torch.where(zone == 0, k1(self.s_head), k1(self.s_body))
            * self.s_hand.view(1, K, 2)
        )
        if self.slow_v:
            worth = worth * (arriving / self.slow_v).clamp(max=1.0).pow(2)
        own_pace = (self.since_hit / self.s_pace).clamp(0.0, 1.0).pow(2).clamp_min(0.05)
        dealt = (
            worth.sum(-1)
            * own_pace
            * torch.where(self.since_block < 1.0, self.s_counter, torch.ones_like(self.s_counter))
        )
        # Which punch it was (the faster glove's, if both land): its hand and where it went. Counted always (a run with
        # the flags off is the baseline); paid only with repeat_decay below 1 and combo_w above 0.
        any_land, same, combo, combo_q, self.streak, self.last_kind = punch_variety(
            landed, arriving, zone, self.last_kind, self.streak, self.since_hit, self.combo_s
        )
        if self.repeat_decay < 1.0:
            dealt = dealt * torch.where(any_land, self.repeat_decay**self.streak, torch.ones_like(dealt))
        self.since_hit = torch.where(plain > 0.0, torch.zeros_like(self.since_hit), self.since_hit + self.dt)
        taken = plain.flip(1) if self.spar else torch.zeros_like(plain)

        # ---- what being hit does to a fighter, and what stopping a punch is worth
        legs_went = torch.zeros(N, K, dtype=torch.bool, device=self.device)
        blocked = torch.zeros(N, K, 2, dtype=torch.bool, device=self.device)
        stopped = torch.zeros(N, K, device=self.device)
        if self.spar:
            if self.push_on:
                # What each glove's punch pushes with, along the line from the glove to the zone, at the zone's surface.
                n = torch.where((zone == 0)[..., None], n_head, n_body)  # (N,K,2,3)
                reach = torch.where(zone == 0, d_head - g["t_r_head"], d_body - g["t_r_body"])
                at = glove + n * reach[..., None]
                j = landed.float() * arriving * PUNCH_MASS * self.hit_push.flip(0).view(1, K, 1)  # the taker's rule
                f = n * (j / self.dt)[..., None]
                arm = at - self.xipos[:, self.b_torso.flip(0)][:, :, None]  # from the taker's trunk
                self.push = torch.cat([f.sum(2), torch.cross(arm, f, dim=-1).sum(2)], -1).flip(1)
            if self.daze_on:
                received = (landed.float() * arriving * torch.where(zone == 0, 1.0, self.daze_body)).sum(-1).flip(1)
                self.daze = self.daze * math.exp(-self.dt / self.daze_tau) + received
                self.hurt = self.hurt * math.exp(-self.dt / self.hurt_tau) + received * (self.hurt_full > 0.0)
                h = self._hurt01()
                self.legs_at = self.daze_hi * (1.0 - self.hurt_hi * h)
                legs_went = (self.daze >= self.legs_at) & (self.legs_out <= 0.0)
                self.legs_out = torch.where(
                    legs_went, torch.full_like(self.legs_out, self.legs_out_s), (self.legs_out - self.dt).clamp_min(0.0)
                )
                self.daze = torch.where(legs_went, torch.zeros_like(self.daze), self.daze)
                weak = 1.0 - self.daze_weak * (
                    (self.daze - self.daze_lo) / (self.legs_at - self.daze_lo).clamp_min(1.0)
                ).clamp(0.0, 1.0)
                weak = weak * (1.0 - self.hurt_weak * h)
                if self.fatigue_on:
                    body_in = ((landed & (zone == 1)).float() * arriving).sum(-1).flip(1)
                    self.reserve = torch.where(
                        self.tires, (self.reserve - self.body_drain * body_in).clamp_min(0.0), self.reserve
                    )
                head_shot = (
                    (landed & (zone == 0)).float().mul(arriving).amax(-1).flip(1)
                )  # the fastest that hit my head
                rocked = (self.stagger_v > 0.0) & (head_shot >= self.stagger_v)
                self.stagger = torch.where(
                    rocked, torch.full_like(self.stagger, self.stagger_s), (self.stagger - self.dt).clamp_min(0.0)
                )
                weak = torch.where(
                    self.stagger > 0.0, torch.minimum(weak, torch.full_like(weak, self.stagger_drive)), weak
                )
                self.drive_scale = torch.where(self.legs_out > 0.0, torch.full_like(weak, 0.04), weak)
            # A block: the other fighter's glove, coming at this one's head at punching speed, is met by a
            # glove or a forearm before it gets there.
            theirs = glove.flip(1)  # (N,K,2,3) the gloves coming at me
            coming = speed[..., 0].flip(1)  # their closing speed on my head
            near_head = (d_head.flip(1) - g["own_r_head"]) < 0.45
            to_glove = (theirs[:, :, :, None] - glove[:, :, None]).norm(dim=-1).min(-1).values  # (N,K,2)
            fc = self.geom_xpos[:, self.g_forearm]  # (N,K,2,3) my forearms
            fax = self.geom_xmat[:, self.g_forearm][..., :, 2]
            off = theirs[:, :, :, None] - fc[:, :, None]  # (N,K,their glove,my forearm,3)
            along = (off * fax[:, :, None]).sum(-1)
            along = torch.maximum(torch.minimum(along, self.forearm_half), -self.forearm_half)
            to_arm = (off - fax[:, :, None] * along[..., None]).norm(dim=-1).min(-1).values
            r_their = self.r_glove.flip(1)
            touching = (to_glove < r_their + self.r_glove + 0.03) | (to_arm < r_their + self.r_forearm[..., 0] + 0.03)
            blocked = touching & (coming > 2.0) & near_head
            stopped = (coming * blocked.float()).sum(-1)
        new_block = blocked & ~self.prev_block
        self.prev_block = blocked
        self.since_block = torch.where(
            new_block.any(-1), torch.zeros_like(self.since_block), self.since_block + self.dt
        )

        # ---- where the fighter is relative to its target
        to_t = g["t_body"] - pos
        dist = to_t[..., :2].norm(dim=-1)
        bearing = torch.atan2(to_t[..., 1], to_t[..., 0])
        face = torch.cos(bearing - yaw)
        near = (nearest < 0.6).float()  # (N,K,2) glove within reach
        reaching = (closing.max(-1).values.clamp(0.0, 8.0) * near).max(-1).values

        # ---- ringcraft: who holds the middle of the ring. Measured always (logged per fighter, so a run with the
        # weights at 0 is the baseline for one with them on); paid only with --rope-w / --cutoff-w.
        rope_q = cut_q = escape_q = torch.zeros(N, K, device=self.device)
        if self.spar:
            xy = pos[..., :2]  # the ring's centre is (0, 0)
            pinned = self._pinned(xy)  # (N,K), see _pinned
            # Getting off the ropes (escape_w): m/s out of the ropes' last metre (negative going in), held to +-1.
            escape_q = ((self.prev_pinned - pinned) / self.dt).clamp(-1.0, 1.0)
            self.prev_pinned = pinned
            # Under pressure: the opponent is close and nearer the centre than I am, so it has the middle.
            from_centre = xy.norm(dim=-1)
            pressed = (dist < self.s_range + 0.8).float() * ((from_centre - from_centre.flip(1)) / 0.5).clamp(0.0, 1.0)
            rope_q = pinned * pressed
            # Cutting off: standing in the opponent's way to the centre (at the opponent, the cosine between the
            # way to the centre and the way to me; 1 squarely in it) while it is near the ropes, doubled while its
            # way out closes (its speed out from the centre, -1 to 1 m/s, so stepping in and out pays as standing).
            # Only facing it within reach: at the centre the cosine is 1 against anybody, and pays nothing unless
            # the opponent is also on the ropes and in range, so it cannot be farmed from the middle.
            unit = lambda v: v / v.norm(dim=-1, keepdim=True).clamp_min(1e-3)
            opp_xy = xy.flip(1)
            in_way = (unit(-opp_xy) * unit(xy - opp_xy)).sum(-1).clamp_min(0.0)
            out_v = (lin_w.flip(1)[..., :2] * unit(opp_xy)).sum(-1).clamp(-1.0, 1.0)
            engaged = ((dist < self.s_range + 0.3) & (face > 0.7)).float()
            cut_q = engaged * in_way * pinned.flip(1) * (1.0 + out_v)

        # ---- the clinch: how much of a hug this is (0..1, half a glove each), weighted by how hurt the hugger is.
        # Measured always, paid only with --clinch-w. A glove counts resting on the trunk (within 5 cm) and not
        # punching (under 1 m/s), with the pelvises within 0.55 m. ponytail: a glove on the chest is the stand-in for
        # an arm round the back; a reach-round measure if the brains learn to pat instead of tie up.
        clinch_q = torch.zeros(N, K, device=self.device)
        if self.spar and self.daze_on:
            resting = ((gap[..., 1] < 0.05) & (speed[..., 1] < 1.0)).float().mean(-1)
            hurt = (self.daze / self.legs_at.clamp_min(1.0) * 2.0 - 1.0).clamp(0.0, 1.0)
            clinch_q = resting * (dist < 0.55).float() * hurt

        # ---- feet
        contact = g["foot_contact"]
        foot_v = (g["foot_xy"] - self.prev_foot_xy) / self.dt
        foot_sep = (g["foot_xy"][:, :, 0] - g["foot_xy"][:, :, 1]).norm(dim=-1)

        jp = self.qpos[:, self.jq]
        jv = self.qvel[:, self.jv]
        tau = self.act_force.reshape(N, K, A)
        self._spend(tau, jv)
        if self.cycle_on:
            self.blitz = (self.blitz | (self.reserve >= self.s_blitz_hi)) & ~(self.reserve <= self.s_blitz_lo)

        # ---- reward
        r = {}
        r["alive"] = torch.full((N, K), 0.15, device=self.device)
        r["upright"] = 0.25 * upright.clamp_min(0.0)
        r["height"] = -1.0 * (self.stand_height - 0.08 - pos[..., 2]).clamp_min(0.0)
        r["face"] = 0.25 * face
        r["range"] = 0.3 * torch.exp(-(((dist - self.s_range) / 0.35) ** 2))
        r["close"] = 0.03 * reaching
        r["hit"] = self.hit_w * self.s_hit * dealt
        if self.cycle_on:
            resting = self.cycler & ~self.blitz  # (N, K)
            r["range"] = torch.where(resting, torch.zeros_like(r["range"]), r["range"])
            r["hit"] = torch.where(resting, self.s_rest_hit * r["hit"], r["hit"])
        r["taken"] = -self.taken_w * self.s_taken * self.hit_w * taken
        r["block"] = self.s_block * stopped
        # Footwork that belongs to a style: one fighter is paid to walk in, another charged for being crowded.
        toward = (lin_w[..., :2] * to_t[..., :2]).sum(-1) / dist.clamp_min(0.1)
        r["style"] = self.s_press * toward.clamp(-1.0, 1.0) * (dist > self.s_range).float() - self.s_crowd * (
            self.s_range - 0.12 - dist
        ).clamp_min(0.0)
        if self.cycle_on:
            way = toward.clamp(-1.0, 1.0)
            inside = (self.s_rest_m - dist).clamp_min(0.0)
            r["cycle"] = torch.where(
                resting,
                self.s_rest_w * (-way * (inside > 0.0).float() - inside),
                self.s_blitz_w * self.cycler * way * (dist > self.s_range).float(),
            )
        if self.seek_w:
            # The style's press, for every boxer and at its own weight (Phase F2). ponytail: in a pair the nearest
            # opponent on its feet is the one opponent; a crowd mode re-picks it every step (tasks.md F1).
            r["seek"] = self.seek_w * toward.clamp(-1.0, 1.0) * (dist > self.s_range).float()
        # At 0.05 each: about 0.035 a step on a rope, at most about 0.07 and 0.14 in a corner, all under the 0.4 that
        # alive and upright pay, so neither is worth ending an episode for, nor worth more than landing punches.
        none = torch.zeros(N, K, device=self.device)
        r["rope"] = -self.rope_w * rope_q if self.rope_w else none
        r["cutoff"] = self.cutoff_w * cut_q if self.cutoff_w else none
        r["clinch"] = self.clinch_w * clinch_q if self.clinch_w else none
        if self.escape_w:
            r["escape"] = self.escape_w * escape_q
        # flail_w: a hand is punching while its glove closes on the target faster than 1 m/s within 60 cm, and for 0.4 s
        # after (the way back to the guard is part of the punch). Measured always, charged only with --flail-w.
        punching = (closing.max(-1).values > 1.0) & (nearest < 0.6)  # (N,K,2)
        self.since_punch = torch.where(punching, torch.zeros_like(self.since_punch), self.since_punch + self.dt)
        flail_q = self._flail(self.qvel[:, self.jv], self.since_punch > 0.4)
        if self.flail_w:
            r["flail"] = -self.flail_w * flail_q
        if self.combo_w:
            r["combo"] = self.combo_w * combo_q
        # Realism pass 2 (see __init__): range, guard, stance and ring movement. Measured always, paid only when weighted.
        smother_q = ((self.smother_m - dist) / 0.2).clamp(0.0, 1.0)
        fwd = torch.stack([torch.cos(yaw), torch.sin(yaw), torch.zeros_like(yaw)], -1)  # (N,K,3)
        left = torch.stack([-torch.sin(yaw), torch.cos(yaw), torch.zeros_like(yaw)], -1)
        up = torch.tensor([0.0, 0.0, 1.0], device=self.device)
        chin = g["own_head"] + 0.10 * fwd - 0.10 * up  # (N,K,3)
        side = torch.tensor([0.08, -0.08], device=self.device).view(1, 1, 2, 1)  # left glove to the left of the chin
        pocket = chin[:, :, None] + side * left[:, :, None]  # (N,K,2,3)
        idle = (self.since_punch > 0.4).float()
        guard_q = (idle * torch.exp(-(((glove - pocket).norm(dim=-1) / 0.12) ** 2))).mean(-1)
        lead = ((g["foot_xy"][:, :, 0] - g["foot_xy"][:, :, 1]) * fwd[..., :2]).sum(-1).abs()
        blade_q = torch.exp(-(((lead - 0.25) / 0.10) ** 2)) * contact.all(-1).float()
        across = torch.stack([-to_t[..., 1], to_t[..., 0]], -1) / dist.clamp_min(0.1)[..., None]
        circle_q = (lin_w[..., :2] * across).sum(-1).abs().clamp_max(0.8) * (dist < self.s_range + 1.0).float()
        if self.smother_w:
            r["smother"] = -self.smother_w * smother_q
        if self.guard_w:
            r["guard"] = self.guard_w * guard_q
        # Realism pass 3 (see __init__): the real boxers' guard, and landing too many of what is thrown.
        if self.guard_pose_w:
            arms = jp[..., self.gp_idx]  # (N,K,2,3)
            per_hand = torch.exp(-0.5 * (((arms - self.gp_pose) / self.gp_tol) ** 2).mean(-1))  # (N,K,2)
            ci, cp, ct = self.gp_lean
            lean = torch.exp(-0.5 * ((jp[..., ci] - cp) / ct) ** 2)
            gpose_q = (idle * per_hand).mean(-1) * (0.5 + 0.5 * lean)
        else:
            gpose_q = none
        if self.guard_pose_w:
            r["gpose"] = self.guard_pose_w * gpose_q
        self.since_throw = self.since_throw + self.dt
        threw = (closing.max(-1).values >= 3.5) & (self.since_throw >= 0.35)
        threw = threw | (landed & (self.since_throw > 0.5))
        self.since_throw = torch.where(threw, torch.zeros_like(self.since_throw), self.since_throw)
        a = self.dt / 10.0
        self.thrown_avg = (1 - a) * self.thrown_avg + threw.float().sum(-1)
        self.landed_avg = (1 - a) * self.landed_avg + landed.float().sum(-1)
        opp_answered = (landed.any(-1) | new_block.any(-1)).flip(1) if self.spar else torch.zeros_like(landed.any(-1))
        throw_q, streak_mult, self.unanswered, head_deficit_q, self.head_avg = realism4_terms(
            threw,
            closing,
            landed,
            to_the_head,
            face,
            dist,
            self.s_range,
            self.smother_m,
            self.unanswered,
            opp_answered,
            self.since_hit,
            self.head_avg,
            self.landed_avg,
            self.dt,
            unanswered_decay=self.unanswered_decay,
            head_share_floor=self.head_share_floor,
        )
        if self.unanswered_decay < 1.0:
            r["hit"] = r["hit"] * streak_mult
        if self.throw_w:
            r["throw"] = self.throw_w * throw_q
        if self.head_share_w:
            r["head_share"] = -self.head_share_w * head_deficit_q
        share = self.landed_avg / self.thrown_avg.clamp_min(1.0)
        accuracy_q = (share - self.accuracy_cap).clamp_min(0.0) * landed.float().sum(-1)
        if self.accuracy_w:
            r["accuracy"] = -self.accuracy_w * accuracy_q
        if self.blade_w:
            r["blade"] = self.blade_w * blade_q
        if self.circle_w:
            r["circle"] = self.circle_w * circle_q
        if self.head_aim_w:
            r["aim"] = self.head_aim_w * head_aim_funnel(closing[..., 0], gap[..., 0])
        self_q = self._selfcontact() if self.selfcontact_w else none
        if self.selfcontact_w:
            r["self"] = -self.selfcontact_w * 100.0 * self_q  # per centimetre pressed in
        r["lin_z"] = -0.3 * lin_b[..., 2] ** 2
        r["ang"] = -self.pen["ang_vel_sq"] * (ang_b[..., :2] ** 2).sum(-1)
        r["act"] = -0.001 * self.effort_scale * (action**2).sum(-1)
        jerk = ((action - self.prev_action) ** 2).sum(-1)
        r["rate"] = -self.pen["action_rate"] * self.effort_scale * jerk - self.action_rate_w * jerk
        self._torque_terms(r, tau, jv)
        r["energy"] = -2.5e-4 * self.effort_scale * self.s_energy * (tau * jv).abs().clamp_max(2000.0).sum(-1)
        # House rule: joints move no faster than a person's.
        r["qvel"] = -0.1 * (jv.abs() - self.qvel_limit).clamp(0.0, 10.0).pow(2).sum(-1)
        r["limit"] = -0.5 * (
            (self.joint_lo + 0.05 - jp).clamp_min(0.0) + (jp - self.joint_hi + 0.05).clamp_min(0.0)
        ).sum(-1)
        r["slip"] = -self.pen["foot_slip"] * ((foot_v**2).sum(-1).clamp_max(25.0) * contact.float()).sum(-1)
        r["stance"] = -0.2 * (foot_sep - 0.30).abs()
        r["legs"] = -0.03 * ((jp - self.default_joint)[..., self.leg_idx] ** 2).sum(-1)
        if self.arms_w:
            r["arms"] = -self.arms_w * ((jp - self.default_joint)[..., self.arm_idx] ** 2).sum(-1)
        # Stand on your own feet. The dress rehearsal's fighters learned to prop themselves on the bag,
        # and then on each other, feet far behind and heads together like two cards. A head more than
        # 18 cm out from between the feet is leaning on something.
        feet_mid = g["foot_xy"].mean(2)
        r["lean"] = -1.5 * ((g["own_head"][..., :2] - feet_mid).norm(dim=-1) - 0.18).clamp_min(0.0)
        if self.xcom_w:
            # Extrapolated CoM (Hof et al.): pelvis XY + linear velocity / omega0 projected onto the foot-to-foot segment.
            omega0 = torch.sqrt(9.81 / self.stand_height.clamp_min(0.4)).view(1, K, 1)
            xcom_xy = pos[..., :2] + lin_w[..., :2] / omega0
            f0, f1 = g["foot_xy"][:, :, 0], g["foot_xy"][:, :, 1]
            seg = f1 - f0
            u = (((xcom_xy - f0) * seg).sum(-1) / (seg**2).sum(-1).clamp_min(1e-6)).clamp(0.0, 1.0)
            closest = f0 + u[..., None] * seg
            xcom_err = (xcom_xy - closest).norm(dim=-1)
            r["xcom"] = -self.xcom_w * (xcom_err - 0.10).clamp_min(0.0)
        if self.stall_w:
            stall = ((self.since_hit - self.stall_s) / 2.0).clamp(0.0, 1.0)
            r["stall"] = -self.stall_w * stall

        # ---- termination
        # A world whose solver blew up can have NaN joints under a root that still reads finite. Both fighters
        # share that world, so both fall (and are reset), paid only the fall: one NaN term cannot poison the batch.
        broken = ~(torch.isfinite(pos).all(-1) & torch.isfinite(jp).all(-1) & torch.isfinite(jv).all(-1))
        broken = broken.any(1, keepdim=True).expand(N, K)
        fell = (pos[..., 2] < self.stand_height * 0.6) | (upright < 0.4) | broken  # (N,K)
        timeout = self.step_count >= self.max_steps
        any_fell = fell.any(1)
        r["fall"] = -self.fall_penalty * fell.float()
        t = self.step_count.view(N, 1) * self.dt
        early = self.from_bank & (t <= self.recover_s)
        if self.recover_w:
            r["recover"] = early.float() * (0.2 * (~fell).float() - self.recover_w * self.fall_penalty * fell.float())
        # Carrying on as the exam counts it: of the bank starts, the share up at recover_s.
        self._acc["rec_fell"] += (early & fell).float().sum()
        self._acc["rec_ok"] += (
            (self.from_bank & ~fell & (t > self.recover_s) & (t <= self.recover_s + self.dt)).float().sum()
        )
        if self.spar:
            # Putting the other fighter down is the point; being there when they trip is worth little.
            other_fell = fell.flip(1) & ~fell
            r["ko"] = other_fell.float() * torch.where(self.since_hit < 1.5, self.ko_bonus, 0.5)
        else:
            r["ko"] = torch.zeros(N, K, device=self.device)
        reward = torch.where(broken, r["fall"], sum(r.values()))
        done = any_fell | timeout

        # ---- bookkeeping, all on the GPU
        for name in self.TERMS:
            self._acc[f"rt_{name}"] += torch.nan_to_num(r[name], 0.0, 0.0, 0.0).mean()
        self.episode_return = self.episode_return + reward
        self.episode_len = self.episode_len + 1.0
        df = done.float()
        a = self._acc
        a["ret_sum"] += (self.episode_return.mean(1) * df).sum()
        a["len_sum"] += (self.episode_len * df).sum()
        a["fell_sum"] += (any_fell.float() * df).sum()
        a["done_n"] += df.sum()
        a["steps"] += 1.0
        a["upright_sum"] += upright.mean()
        a["dist_sum"] += dist.mean()
        a["hits_head"] += to_the_head.float().sum() / (N * K)
        a["hits_body"] += (landed & ~to_the_head).float().sum() / (N * K)
        a["strength_sum"] += (landed.float() * arriving).sum()
        a["strength_max"] = torch.maximum(a["strength_max"], (landed.float() * arriving).max())
        a["glove_speed"] += v_glove.norm(dim=-1).max(-1).values.mean()
        a["power_sum"] += (tau * jv).abs().sum(-1).clamp_max(20000.0).mean()
        a["sat_sum"] += (action.abs() >= 0.99 * self.action_clip).float().mean()
        a["ko_sum"] += (r["ko"] >= self.ko_bonus).float().sum()
        a["daze_sum"] += self.daze.mean()
        a["weak_sum"] += (self.drive_scale < 0.999).float().mean()
        a["reserve_sum"] += self.reserve.mean()
        if self.cycle_on:
            a["blitz_sum"] += (self.blitz & self.cycler).float().sum() / (N * max(1, int(self.cycler.sum())))
        ka = self._kacc
        ka["blocks"] += new_block.float().sum((0, 2))
        ka["legs"] += legs_went.float().sum(0)
        ka["hits"] += landed.float().sum((0, 2))
        ka["head"] += to_the_head.float().sum((0, 2))
        ka["speed"] += (landed.float() * arriving).sum((0, 2))
        ka["fell"] += (fell.float() * df[:, None]).sum(0)
        ka["ko"] += (r["ko"] >= self.ko_bonus).float().sum(0)
        ka["ret"] += reward.sum(0)
        ka["rope"] += rope_q.sum(0)
        ka["cutoff"] += cut_q.sum(0)
        ka["clinch"] += clinch_q.sum(0)
        ka["repeats"] += same.float().sum(0)
        ka["combos"] += combo.float().sum(0)
        ka["self"] += self_q.sum(0)
        ka["escape"] += escape_q.sum(0)
        ka["flail"] += flail_q.sum(0)
        ka["smother"] += smother_q.sum(0)
        ka["guard"] += guard_q.sum(0)
        ka["blade"] += blade_q.sum(0)
        ka["circle"] += circle_q.sum(0)
        ka["gpose"] += gpose_q.sum(0)
        ka["accuracy"] += accuracy_q.sum(0)
        ka["thrown"] += threw.float().sum(-1).sum(0)
        ka["landed"] += landed.float().sum(-1).sum(0)

        self.prev_glove, self.prev_head, self.prev_body = glove.clone(), g["t_head"].clone(), g["t_body"].clone()
        self.prev_foot_xy = g["foot_xy"].clone()

        self._apply_reset(done)
        self._physics_forward()
        self._reseed_trackers(done)
        self._obs = self._observe(self._geometry())
        expand = lambda x: x[:, None].expand(N, K).reshape(N * K)
        cut_short = expand(timeout & ~any_fell)
        if self.spar and self.survivor_bootstrap:
            cut_short = cut_short | (any_fell[:, None] & ~fell).reshape(N * K)
        return self._obs, reward.reshape(N * K), expand(done), cut_short

    def get_stats(self) -> Dict[str, float]:
        a = {k: v.item() for k, v in self._acc.items()}
        n = max(1.0, a["done_n"])
        s = max(1.0, a["steps"])
        hits = a["hits_head"] + a["hits_body"]
        out = {
            "ep_return": a["ret_sum"] / n,
            "ep_len_s": a["len_sum"] / n * self.dt,
            "fall_rate": a["fell_sum"] / n,
            "upright": a["upright_sum"] / s,
            "distance": a["dist_sum"] / s,
            # Hits per fighter per second, and how hard: closing speed of the glove, m/s.
            "hits_per_s": hits / s / self.dt,
            "head_share": a["hits_head"] / max(1e-9, hits),
            "hit_speed": a["strength_sum"] / max(1.0, hits * self.N * self.K),
            "hit_speed_max": a["strength_max"],
            "glove_speed": a["glove_speed"] / s,
            "power": a["power_sum"] / s,
            "act_sat": a["sat_sum"] / s,
            "knockdowns_per_min": a["ko_sum"] / (self.N * max(1.0, self.K - 1)) / (s * self.dt) * 60.0,
            # Punches stopped on a glove or a forearm, per fighter per second; how dazed a fighter is on
            # average; and the share of the time a fighter's drives are weakened by it.
            "blocks_per_s": float(self._kacc["blocks"].sum().item()) / (s * self.dt * self.N * self.K),
            "legs_gone_per_min": float(self._kacc["legs"].sum().item()) / (s * self.dt * self.N * self.K) * 60.0,
            "daze": a["daze_sum"] / s,
            "weak_share": a["weak_sum"] / s,
            "reserve": a["reserve_sum"] / s,
            **({"blitz_share": a["blitz_sum"] / s} if self.cycle_on else {}),
        }
        out.update({f"rt_{t}": a[f"rt_{t}"] / s for t in self.TERMS})
        out["carry_on"] = a["rec_ok"] / max(1.0, a["rec_ok"] + a["rec_fell"])
        if self.hetero:
            ka = {k: v.tolist() for k, v in self._kacc.items()}
            seconds = s * self.dt * self.N
            for i, name in enumerate(self.names):
                out[f"{name}_hits_per_s"] = ka["hits"][i] / seconds
                out[f"{name}_hit_speed"] = ka["speed"][i] / max(1.0, ka["hits"][i])
                out[f"{name}_head_share"] = ka["head"][i] / max(1.0, ka["hits"][i])
                # Of the episodes that ended, the share that ended with this fighter on the floor.
                out[f"{name}_falls"] = ka["fell"][i] / n
                out[f"{name}_knockdowns_per_min"] = ka["ko"][i] / seconds * 60.0
                out[f"{name}_blocks_per_s"] = ka["blocks"][i] / seconds
                out[f"{name}_legs_gone_per_min"] = ka["legs"][i] / seconds * 60.0
                out[f"{name}_reward_per_step"] = ka["ret"][i] / (s * self.N)
                # Ringcraft, unweighted, a step: on the ropes under pressure (charged by --rope-w) and cutting off (paid by --cutoff-w).
                out[f"{name}_rope"] = ka["rope"][i] / (s * self.N)
                out[f"{name}_cutoff"] = ka["cutoff"][i] / (s * self.N)
                out[f"{name}_clinch"] = ka["clinch"][i] / (s * self.N)
                # Variety: the share of landed punches that were the last one again (same hand, same zone), and
                # combinations (the other hand within combo_s) a second; centimetres of its own parts pressed in.
                out[f"{name}_repeat_share"] = ka["repeats"][i] / max(1.0, ka["hits"][i])
                out[f"{name}_combos_per_s"] = ka["combos"][i] / seconds
                out[f"{name}_self_cm"] = ka["self"][i] * 100.0 / (s * self.N)
                # Getting off the ropes, m/s a step (positive out); idle arms' (rad/s)^2 a step (charged by --flail-w).
                out[f"{name}_escape"] = ka["escape"][i] / (s * self.N)
                out[f"{name}_flail"] = ka["flail"][i] / (s * self.N)
                # Realism pass 2, a step's mean: chest to chest (0..1), idle hands at the chin (0..1), bladed (0..1),
                # m/s round the opponent.
                for t in ("smother", "guard", "blade", "circle", "gpose"):
                    out[f"{name}_{t}"] = ka[t][i] / (s * self.N)
                # Realism pass 3: the share of thrown punches that landed.
                out[f"{name}_landed_share"] = float(ka["landed"][i]) / max(1.0, float(ka["thrown"][i]))
        for v in list(self._acc.values()) + list(self._kacc.values()):
            v.zero_()
        return out
