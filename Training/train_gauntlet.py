"""One boxer learns against several opponents at once, none of whom is learning.

    python train_gauntlet.py --name matt --resume checkpoints/defend/latest_matt.pt \
        --against zombie=checkpoints/defend/latest_zombie.pt nick=checkpoints/r5_nick_v_lilmatt/latest_nick.pt ... \
        --daze --max-hours 0.6

Why this exists. The league of 2026-10-02 put two learners in a ring and three times they agreed a truce:
both stopped punching, because for the weaker one not boxing was the best deal on offer and the stronger
one could not reach it. And a boxer that learns against one opponent at a time forgets the last one (Matt
and Zombie had only ever boxed each other; against Nick, Matt landed a third of what he lands on Zombie,
against Lil Matt almost nothing). Here the opponents are frozen, so there is nobody to agree a truce with,
and they are all in front of the learner in the same batch, so there is nothing to forget.

Each opponent is its own set of rings (envs/boxing.py, the match model of that pair); the learner has one
policy and one PPO batch across all of them. The opponents play their best punch (no exploration noise).
The numbers are logged per opponent: `v_NICK/hits_per_s` and so on in TensorBoard, one column each in the
log line.

--models DIR      look for the pair models here first (models/guard holds Matt's guard style)
--weights         relative share of rings per opponent, e.g. zombie=2 (default 1 each)
Everything else is train_box.py's (the daze rule, the block payment, the ceilings on noise and learning rate).
"""

from __future__ import annotations

import argparse
import csv
import json
import os
import shutil
import sys
import time

import numpy as np
import torch
from torch.utils.tensorboard import SummaryWriter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from envs.boxing import BoxingEnv  # noqa: E402
from envs.match import MatchEnv  # noqa: E402
from envs.step_graph import StepGraph  # noqa: E402
from ppo import PPO, PPOConfig, export_onnx, obs_dim_of  # noqa: E402


def done_rule(text: str):
    """'key>=value' or 'key<=value' -> a test on a dict of the learner's numbers."""
    for op in (">=", "<="):
        if op in text:
            key, value = (x.strip() for x in text.split(op))
            v = float(value)
            return (lambda s: s[key] >= v) if op == ">=" else (lambda s: s[key] <= v)
    raise SystemExit(f"--done-when: '{text}' is not key>=value or key<=value")


def pair_xml(a: str, b: str, first: str) -> str:
    for folder in ([first] if first else []) + [os.path.join(HERE, "models", "v3")]:
        for x, y in ((a, b), (b, a)):
            p = os.path.join(folder, f"{x}_vs_{y}_spar.xml")
            if os.path.exists(p):
                return p
    raise SystemExit(f"no match model for {a} and {b}")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--name", required=True, help="the boxer that learns")
    ap.add_argument(
        "--kl-abort",
        type=float,
        default=1.0,
        help="stop if the first update after a resume moves the policy by more than this KL (0 = never)",
    )
    ap.add_argument("--resume", required=True)
    ap.add_argument("--against", nargs="+", required=True, help="opponent=checkpoint, one or more")
    ap.add_argument("--weights", nargs="*", default=[])
    ap.add_argument("--models", default="")
    ap.add_argument("--run-name", default="")
    ap.add_argument("--num-envs", type=int, default=2304, help="rings in all, shared out among the opponents")
    ap.add_argument("--steps", type=int, default=24)
    ap.add_argument("--max-hours", type=float, default=0.6)
    ap.add_argument("--more-iters", type=int, default=0)
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--save-every", type=int, default=50)
    ap.add_argument("--device", default="cuda")
    ap.add_argument(
        "--no-step-graph",
        action="store_true",
        help="step the envs eagerly instead of as one CUDA graph each (envs/step_graph.py)",
    )
    ap.add_argument("--lr", type=float, default=3e-4)
    ap.add_argument(
        "--foe-state",
        action="store_true",
        help="an opponent whose checkpoint was trained with obs_state reads its reserve and daze too, as in the game "
        "(without it an opponent sees zeros there: an empty reserve)",
    )
    ap.add_argument("--lr-max", type=float, default=5e-4)
    ap.add_argument(
        "--bodies",
        type=int,
        default=0,
        help="the Melee: this many boxers down on the canvas as solid obstacles (envs/boxing.py)",
    )
    ap.add_argument("--head-mult", type=float, default=1.0, help="the head's price (style head, 1.5) times this; try 2")
    ap.add_argument(
        "--body-mult",
        type=float,
        default=1.0,
        help="the body's price (style body) times this; Sokol's 0%% head: try 0.5",
    )
    ap.add_argument(
        "--head-aim-w",
        type=float,
        default=0.0,
        help="pay per m/s a glove closes on the head within 25 cm of it (envs/boxing.py); try 0.05",
    )
    ap.add_argument(
        "--style",
        nargs="*",
        default=[],
        help="the learner's style keys replaced for this run, e.g. range_m=0.7 crowd=0 (its config's 'style')",
    )
    ap.add_argument(
        "--arms-w",
        type=float,
        default=0.0,
        help="pull of the shoulders and elbows to the guard pose, as the legs' 0.03; try 0.01",
    )
    ap.add_argument("--gamma", type=float, default=0.99, help="0.99 at 50 Hz looks 2 s ahead; 0.995 looks 4 s")
    ap.add_argument("--entropy-coef", type=float, default=0.0)
    ap.add_argument("--reset-std", type=float, default=0.0)
    ap.add_argument(
        "--reset-critic",
        action="store_true",
        help="a fresh critic over the resumed actor (2026-11-04: Trump's "
        "v3m5 critic came in with a value loss of 2e5 and every lesson from it ran away)",
    )
    ap.add_argument("--max-std", type=float, default=0.35)
    ap.add_argument("--episode-s", type=float, default=12.0)
    ap.add_argument("--obs-noise", type=float, default=1.0)
    ap.add_argument("--push-vel", type=float, default=0.4)
    ap.add_argument("--hit-w", type=float, default=0.6)
    ap.add_argument("--taken-w", type=float, default=0.5)
    ap.add_argument("--fall-penalty", type=float, default=4.0)
    ap.add_argument("--ko-bonus", type=float, default=6.0)
    ap.add_argument("--no-survivor-bootstrap", action="store_true")
    ap.add_argument("--daze", action="store_true")
    ap.add_argument("--daze-tau", type=float, default=2.5)
    ap.add_argument("--daze-lo", type=float, default=14.0)
    ap.add_argument("--daze-hi", type=float, default=42.0)
    ap.add_argument("--daze-weak", type=float, default=0.45)
    ap.add_argument(
        "--daze-body",
        type=float,
        default=0.3,
        help="share of a body shot's speed that dazes (the game's Fighter: 0.45)",
    )
    ap.add_argument(
        "--obs-bodies",
        action="store_true",
        help="match: three more inputs (106), the nearest downed body (envs/match.py); a 103 brain is widened with zero weights",
    )
    ap.add_argument("--block-w", type=float, default=0.0)
    ap.add_argument(
        "--rope-w",
        type=float,
        default=0.0,
        help="ringcraft: charge a step for being on the ropes or in a corner while a close opponent holds the centre. Try 0.05",
    )
    ap.add_argument(
        "--cutoff-w",
        type=float,
        default=0.0,
        help="ringcraft: pay a step for cutting the ring off (between a roped opponent and the centre, facing it in reach). Try 0.05",
    )
    ap.add_argument(
        "--speed-limit",
        action="store_true",
        help="every fighter: a drive's torque falls to nothing as its joint nears its speed limit (envs/boxing.py). "
        "Without it each fighter's config says; a config that does not say gets it (see --legacy-rules)",
    )
    ap.add_argument(
        "--fatigue-j",
        type=float,
        default=0.0,
        help="a bout: joules a full-strength boxer's drives can put out before they tire, for every fighter; 0 = each "
        "config's own, and 20000 for a config that does not say (see --legacy-rules)",
    )
    ap.add_argument(
        "--legacy-rules",
        action="store_true",
        help="a fighter whose config does not say trains with neither the speed limit nor fatigue (before 2026-10-30)",
    )
    ap.add_argument(
        "--action-filter",
        type=float,
        default=0.0,
        help="the learner's drives get f x its last action + (1 - f) x the policy's (envs/boxing.py); 0 = off. Try 0.3-0.5. "
        "Opponents keep their config's rules_match; the game's MjBoxer reads the same",
    )
    ap.add_argument(
        "--obs-delay",
        type=int,
        default=0,
        help="the learner's observation is at least this many control steps (20 ms) late (reaction delay); 0 = off. Try 3",
    )
    ap.add_argument(
        "--flail-w",
        type=float,
        default=0.0,
        help="charge per (rad/s)^2 of an idle hand's shoulder and elbow speed, a hand not punching (envs/boxing.py); 0 = off. Try 1e-4",
    )
    ap.add_argument(
        "--escape-w",
        type=float,
        default=0.0,
        help="ringcraft: pay per m/s of coming out of the ropes' last metre, charged as much going in (envs/boxing.py); 0 = off. Try 0.1",
    )
    ap.add_argument(
        "--start-spread",
        type=float,
        default=1.0,
        help="how far from the guard an episode may begin, as a multiple of the usual 0.06 rad and 0.15 m/s",
    )
    ap.add_argument(
        "--effort-free-iters",
        type=int,
        default=0,
        help="no charge for power or for action size and change for this many iterations of the run, then "
        "brought back over as many again: for a stage in which a skill has first to be found",
    )
    ap.add_argument(
        "--action-rate-w",
        type=float,
        default=0.0,
        help="charge per squared change in action between control steps, on top of the stage's own small one; "
        "0 = off. For smoother, less buzzy drives. Try 0.01 (doubles the stage's own)",
    )
    ap.add_argument(
        "--obs-delay-max",
        type=int,
        default=0,
        help="each episode the observation is 0 to this many control steps (20 ms each) late, drawn per fighter; "
        "0 = off. The game's is not late: this only makes a brain robust to lag. Try 2",
    )
    ap.add_argument(
        "--seek-w",
        type=float,
        default=0.0,
        help="pay per m/s of closing on the opponent while outside punching range, whatever the style "
        "(tasks.md F2); 0 = off. Try 0.3",
    )
    ap.add_argument(
        "--clinch-w",
        type=float,
        default=0.0,
        help="ringcraft: pay a hurt boxer (needs --daze) for tying up, both gloves resting on the opponent's trunk, chest to chest. Try 0.1",
    )
    ap.add_argument(
        "--ropes-start",
        type=float,
        default=0.0,
        help="share of episodes that begin as a free-for-all round does: both boxers at the ropes, facing the "
        "middle (tasks.md F3); 0 = none. Try 0.3",
    )
    ap.add_argument("--sep-max", type=float, default=2.2, help="the furthest apart the two boxers begin an episode, m")
    ap.add_argument("--no-onnx", action="store_true")
    ap.add_argument(
        "--handover",
        default="",
        help="states the learner's get-up policy leaves it in (tools/make_handover_bank.py); "
        "a share of its episodes begin in one",
    )
    ap.add_argument("--handover-share", type=float, default=0.15)
    ap.add_argument(
        "--recover-w",
        type=float,
        default=0.0,
        help="in an episode begun from the hand-over bank: 0.2 a step for "
        "being up and this x the fall penalty again for falling, for the first --recover-s seconds (2026-11-01)",
    )
    ap.add_argument("--recover-s", type=float, default=3.0)
    ap.add_argument(
        "--handover-yaw",
        type=float,
        default=0.6,
        help="an episode begun from the hand-over bank faces the other "
        "boxer to within this many radians; 3.14 = any way, as a boxer gets up wherever it fell (2026-11-02)",
    )
    ap.add_argument(
        "--handover-reserve",
        type=float,
        default=1.0,
        help="an episode begun from the hand-over bank starts with a "
        "reserve of 0 to this (needs --fatigue-ceiling or fatigue_j); 1 = as any other episode (2026-11-02)",
    )
    ap.add_argument(
        "--blend-steps",
        type=int,
        default=0,
        help="the learner's brain eases in over this many control steps "
        "from the pose it took the body in (15 = 0.3 s); write it into its config (set_brain_rules.py) for the game",
    )
    ap.add_argument(
        "--stage",
        default="spar",
        choices=["spar", "match"],
        help="match: the retrofit's bodies and its 103-number observation (envs/match.py); give --models models/v3",
    )
    ap.add_argument(
        "--randomise", type=float, default=0.15, help="match: each world's body is within this of the file's"
    )
    ap.add_argument(
        "--hit-push",
        type=float,
        default=0.0,
        help="a landed punch pushes the taker's trunk with this share of its impulse (envs/boxing.py); try 0.6",
    )
    ap.add_argument(
        "--stagger-v",
        type=float,
        default=0.0,
        help="a head shot this fast (m/s) holds the taker's drives down for a moment; try 5",
    )
    ap.add_argument(
        "--hurt-full",
        type=float,
        default=0.0,
        help="punishment that lasts: m/s of punches taken for the full effect; try 400",
    )
    ap.add_argument(
        "--body-drain",
        type=float,
        default=0.0,
        help="a body shot takes this much of the taker's reserve per m/s (envs/boxing.py); try 0.0025",
    )
    ap.add_argument(
        "--obs-state",
        action="store_true",
        help="match: the learner reads its reserve, its daze and the opponent's in the command's three numbers",
    )
    ap.add_argument(
        "--selfcontact-w",
        type=float,
        default=0.0,
        help="charge per cm of the learner's own parts pressed into each other (envs/boxing.py); try 0.02",
    )
    ap.add_argument(
        "--repeat-decay",
        type=float,
        default=1.0,
        help="the same punch again (hand and zone) is worth this times the last one's pay; 1 = off, try 0.6",
    )
    ap.add_argument(
        "--combo-w",
        type=float,
        default=0.0,
        help="pay per m/s of a punch landed within --combo-s of one from the other hand; try 0.1",
    )
    ap.add_argument("--combo-s", type=float, default=0.8)
    # Realism pass 2 (2026-12-09, envs/boxing.py): all off by default.
    ap.add_argument(
        "--hit-min-v", type=float, default=1.0, help="closing speed (m/s) a landing needs to be a punch; try 2.5"
    )
    ap.add_argument("--smother-w", type=float, default=0.0, help="charge for standing chest to chest; try 0.3")
    ap.add_argument("--smother-m", type=float, default=0.55, help="--smother-w: pelvis gap (m) it starts at")
    ap.add_argument("--guard-w", type=float, default=0.0, help="pay for idle hands at the chin; try 0.15")
    ap.add_argument("--blade-w", type=float, default=0.0, help="pay for a bladed stance; try 0.08")
    ap.add_argument("--circle-w", type=float, default=0.0, help="pay per m/s round the opponent near range; try 0.1")
    ap.add_argument("--guard-pose-w", type=float, default=0.0, help="pay idle arms in the mocap guard; try 0.15")
    ap.add_argument(
        "--guard-pose", default="clips/guard_pose.json", help="--guard-pose-w: tools/guard_pose.py's output"
    )
    ap.add_argument("--accuracy-w", type=float, default=0.0, help="charge landings above --accuracy-cap; try 0.5")
    ap.add_argument("--accuracy-cap", type=float, default=0.5, help="--accuracy-w: landed share of thrown it starts at")
    ap.add_argument(
        "--throw-w", type=float, default=0.0, help="pay for clean throws at range (even if blocked/slipped); try 0.15"
    )
    ap.add_argument(
        "--unanswered-decay",
        type=float,
        default=1.0,
        help="decay consecutive unanswered landed hits (1 = off, try 0.75)",
    )
    ap.add_argument(
        "--head-share-w",
        type=float,
        default=0.0,
        help="charge body-only landings while rolling head share is below --head-share-floor; try 0.6",
    )
    ap.add_argument("--head-share-floor", type=float, default=0.5, help="--head-share-w target head share")
    ap.add_argument("--stall-w", type=float, default=0.0, help="charge for going stall-s without landing; try 0.08")
    ap.add_argument("--stall-s", type=float, default=2.0)
    ap.add_argument(
        "--hurt-start",
        type=float,
        default=0.0,
        help="share of episodes that begin dazed, 55-90%% of the way to the legs going (needs --daze); try 0.25",
    )
    ap.add_argument(
        "--median-grad-clip",
        type=float,
        default=0.0,
        help="NablaMimic-style per-sample median-relative gradient clipping multiplier (e.g. 5.0); 0 = off",
    )
    ap.add_argument(
        "--sym-coef",
        type=float,
        default=0.0,
        help="bilateral mirror-symmetry regularisation weight in PPO actor updates; 0 = off. Try 0.05-0.1",
    )
    ap.add_argument(
        "--mirror-aug",
        type=float,
        default=0.0,
        help="share of every rollout added mirrored through the sagittal plane (0 = off, try 0.5)",
    )
    ap.add_argument("--amp", action="store_true", help="adversarial motion priors (amp.py) across all gauntlet rings")
    ap.add_argument("--amp-w", type=float, default=0.35, help="--amp: weight of the style reward beside the task's")
    ap.add_argument("--amp-clips", default="", help="--amp: clip file (.npz; default clips/boxing.npz)")
    ap.add_argument("--amp-features", default="full", choices=["auto", "legs", "full"])
    ap.add_argument("--amp-archetype", default="", help="--amp: filter boxing pack to one archetype")
    ap.add_argument("--amp-gp", type=float, default=10.0, help="--amp: gradient penalty weight")
    ap.add_argument("--amp-noise", type=float, default=-1.0, help="--amp: feature jitter (<0 = auto)")
    ap.add_argument(
        "--world-model-rollouts",
        action="store_true",
        help="fit RingWorldModel online across gauntlet rings and inject TGI-grounded Dyna rollouts",
    )
    ap.add_argument("--wm-horizon", type=int, default=8)
    ap.add_argument("--wm-branches", type=int, default=256)
    ap.add_argument("--wm-every", type=int, default=5)
    ap.add_argument("--wm-coef", type=float, default=0.15)
    ap.add_argument(
        "--slow-v",
        type=float,
        default=0.0,
        help="a landed punch slower than this (m/s) pays (speed / slow_v)^2 of its worth; try 4",
    )
    ap.add_argument(
        "--fatigue-ceiling",
        action="store_true",
        help="a tired drive's torque is capped at what is left of its force range, not its spring weakened",
    )
    ap.add_argument(
        "--done-when",
        default="",
        help="stop once these hold for --done-window iterations in a row, e.g. "
        "'hits_per_s>=1.5,falls<=0.03,repeat_share<=0.5' (the learner's numbers, as logged under env/)",
    )
    ap.add_argument("--done-window", type=int, default=40)
    ap.add_argument(
        "--value-huber",
        type=float,
        default=0.0,
        help="train the critic on a Huber loss with this delta (ppo.py PPOConfig.value_huber; 0 = plain MSE)",
    )
    ap.add_argument(
        "--vloss-guard",
        type=float,
        default=10.0,
        help="stop, without saving, once the value loss has stayed above "
        "this many times its baseline (median of the run's iterations 50-150) for --vloss-window iterations: "
        "the critic is diverging and the last save is the good one (2026-11-15, v3m2_grandma/grandpa). 0 = off",
    )
    ap.add_argument("--vloss-window", type=int, default=10)
    ap.add_argument(
        "--no-cut-bootstrap",
        action="store_true",
        help="value time-outs and survivor cuts as terminal "
        "(ppo.py PPOConfig.bootstrap_cuts; a test of the critic runaway, 2026-11-15)",
    )
    args = ap.parse_args()

    torch.manual_seed(args.seed)
    dev = args.device
    opponents = [a.split("=", 1) for a in args.against]
    weights = dict((w.split("=")[0], float(w.split("=")[1])) for w in args.weights)
    share = np.array([weights.get(o, 1.0) for o, _ in opponents])
    counts = np.maximum(16, np.round(args.num_envs * share / share.sum() / 16).astype(int) * 16)
    run = args.run_name or f"gauntlet_{args.name}"

    def reads_state(ck):
        # An opponent whose brain was trained reading its reserve and daze (as the game gives every shipped brain).
        path = ck if os.path.isabs(ck) else os.path.join(HERE, ck)
        return bool(
            torch.load(path, map_location="cpu", weights_only=False)
            .get("extra", {})
            .get("env", {})
            .get("obs_state", False)
        )

    envs, side, foes = [], [], []
    for i, ((opp, ck), n) in enumerate(zip(opponents, counts)):
        xml = pair_xml(args.name, opp, args.models)
        extra_env = {"randomise": args.randomise, "obs_bodies": args.obs_bodies} if args.stage == "match" else {}
        env = (MatchEnv if args.stage == "match" else BoxingEnv)(
            xml,
            int(n),
            device=dev,
            seed=args.seed + i,
            episode_len_s=args.episode_s,
            obs_noise=args.obs_noise,
            push_vel=args.push_vel,
            hit_w=args.hit_w,
            taken_w=args.taken_w,
            fall_penalty=args.fall_penalty,
            ko_bonus=args.ko_bonus,
            survivor_bootstrap=not args.no_survivor_bootstrap,
            daze=args.daze,
            daze_tau=args.daze_tau,
            daze_lo=args.daze_lo,
            daze_hi=args.daze_hi,
            daze_weak=args.daze_weak,
            daze_body=args.daze_body,
            block_w=args.block_w,
            handover={args.name: args.handover if os.path.isabs(args.handover) else os.path.join(HERE, args.handover)}
            if args.handover
            else None,
            handover_share=args.handover_share,
            start_spread=args.start_spread,
            sep_hi=args.sep_max,
            speed_limit=args.speed_limit,
            fatigue_j=args.fatigue_j,
            rope_w=args.rope_w,
            cutoff_w=args.cutoff_w,
            clinch_w=args.clinch_w,
            action_rate_w=args.action_rate_w,
            obs_delay_max=args.obs_delay_max,
            seek_w=args.seek_w,
            ropes_start=args.ropes_start,
            hit_push=args.hit_push,
            stagger_v=args.stagger_v,
            hurt_full=args.hurt_full,
            body_drain=args.body_drain,
            obs_state=((args.name,) if args.obs_state else ()) + ((opp,) if args.foe_state and reads_state(ck) else ()),
            selfcontact_w=args.selfcontact_w,
            repeat_decay=args.repeat_decay,
            combo_w=args.combo_w,
            combo_s=args.combo_s,
            hurt_start=args.hurt_start,
            fatigue_ceiling=args.fatigue_ceiling,
            slow_v=args.slow_v,
            head_mult=args.head_mult,
            arms_w=args.arms_w,
            bodies=args.bodies,
            body_mult=args.body_mult,
            head_aim_w=args.head_aim_w,
            style_over={args.name: {s.split("=")[0]: float(s.split("=")[1]) for s in args.style}}
            if args.style
            else None,
            escape_w=args.escape_w,
            flail_w=args.flail_w,
            action_filter=args.action_filter,
            blend_steps=args.blend_steps,
            obs_delay=args.obs_delay,
            realism_for=(args.name,),
            default_rules=not args.legacy_rules,
            recover_w=args.recover_w,
            recover_s=args.recover_s,
            handover_reserve=args.handover_reserve,
            handover_yaw=args.handover_yaw,
            hit_min_v=args.hit_min_v,
            smother_w=args.smother_w,
            smother_m=args.smother_m,
            guard_w=args.guard_w,
            blade_w=args.blade_w,
            circle_w=args.circle_w,
            guard_pose_w=args.guard_pose_w,
            guard_pose=args.guard_pose,
            accuracy_w=args.accuracy_w,
            accuracy_cap=args.accuracy_cap,
            throw_w=args.throw_w,
            unanswered_decay=args.unanswered_decay,
            head_share_w=args.head_share_w,
            head_share_floor=args.head_share_floor,
            stall_w=args.stall_w,
            stall_s=args.stall_s,
            **extra_env,
        )
        assert env.hetero and args.name in env.names and opp in env.names, f"{xml} holds {env.names}"
        envs.append(env)
        side.append(env.names.index(args.name))
        ck_path = ck if os.path.isabs(ck) else os.path.join(HERE, ck)
        foe = PPO(min(env.obs_dim, obs_dim_of(ck_path)), env.A, 1, dev, PPOConfig())  # a 103 brain reads the first 103
        foe.load(ck_path)
        foes.append(foe)
        print(f"  against {opp}: {int(n)} rings of {os.path.relpath(xml, HERE)}, its policy {ck}", flush=True)
    D, A = envs[0].obs_dim, envs[0].A
    total_n = int(sum(e.N for e in envs))
    minibatches = max(1, round(args.steps * total_n / 24576))
    cfg = PPOConfig(
        steps_per_env=args.steps,
        lr=args.lr,
        entropy_coef=args.entropy_coef,
        minibatches=minibatches,
        lr_adapt=1.2,
        init_std=0.5,
        max_std=args.max_std,
        lr_max=args.lr_max,
        gamma=args.gamma,
        value_huber=args.value_huber,
        bootstrap_cuts=not args.no_cut_bootstrap,
        median_grad_clip=args.median_grad_clip,
        sym_coef=args.sym_coef,
        mirror_aug=args.mirror_aug,
    )
    ppo = PPO(D, A, total_n, dev, cfg)
    if args.sym_coef > 0.0 or args.mirror_aug > 0.0:
        from envs.symmetry import build_mirror_maps

        ppo.set_symmetry(
            *build_mirror_maps(
                envs[0].cfgs[side[0]]["joint_order"],
                D,
                device=dev,
                obs_state_tail=bool(args.obs_state),
            )
        )
        print(f"[sym] mirror_aug={args.mirror_aug:g}, sym_coef={args.sym_coef:g}", flush=True)
    extra = ppo.load(
        args.resume if os.path.isabs(args.resume) else os.path.join(HERE, args.resume), widen=args.obs_bodies
    )
    amp_disc = None
    amp_readers = None
    if args.amp:
        from amp import AMP, BOXING_CLIPS, EnvReader, clip_frames, clip_transitions

        clip_file = args.amp_clips or BOXING_CLIPS
        feat_set = "full" if args.amp_features == "auto" else args.amp_features
        f_arr, starts_a, _ = clip_frames(
            envs[0].m,
            envs[0].cfgs[side[0]]["joint_order"],
            clip_file,
            feat_set,
            prefix=("a_", "b_")[side[0]],
            dt=envs[0].dt,
            archetype=args.amp_archetype,
        )
        amp_disc = AMP(
            clip_transitions(f_arr, starts_a),
            dev,
            gp=args.amp_gp,
            clip_noise=None if args.amp_noise < 0.0 else args.amp_noise,
        )
        amp_readers = [EnvReader(e, feat_set) for e in envs]
        if "amp" in extra:
            try:
                amp_disc.load_state_dict(extra["amp"])
            except Exception:
                pass
        ppo.set_amp(amp_disc)
        print(
            f"[amp] gauntlet: {len(amp_disc.expert):,} transitions ({args.amp_archetype or 'all'}, noise={amp_disc.clip_noise:.2f}, gp={args.amp_gp:g}, w={args.amp_w:g})",
            flush=True,
        )
    dyna = None
    if args.world_model_rollouts:
        from world_model import OnlineRingDyna

        ring_half = float(envs[0].cfgs[side[0]].get("ring_half", 3.05))
        dyna = OnlineRingDyna(
            D,
            A,
            ring_half=ring_half,
            device=dev,
            horizon=args.wm_horizon,
            branches=args.wm_branches,
            coef=args.wm_coef,
            median_grad_clip=args.median_grad_clip if args.median_grad_clip > 0.0 else 5.0,
            dt=envs[0].dt,
        )
        if "world_model" in extra:
            try:
                dyna.load_state_dict(extra["world_model"])
            except Exception:
                pass
        print(
            f"[world_model] gauntlet TGI Dyna active: H={args.wm_horizon}, B={args.wm_branches}, every={args.wm_every}, coef={args.wm_coef:g}",
            flush=True,
        )
    cfg.lr = min(args.lr, args.lr_max)
    if args.obs_state and not extra.get("env", {}).get("obs_state", False):
        # First time with the state in the command's place: those three numbers were always zero, so their scale says
        # nothing (m1_matt's was 0.77, not the near-zero one would expect) and the first layer's weights on them were
        # never trained. Give them a sensible scale and start
        # their weights at zero, so the policy begins exactly where it was and learns what the numbers mean.
        with torch.no_grad():
            s = slice(100, 103)  # the command's place (the Melee's three body numbers come after it)
            ppo.obs_rms.mean[s] = torch.tensor([0.7, 0.3, 0.3], device=ppo.obs_rms.mean.device)
            ppo.obs_rms.var[s] = 0.05
            ppo.model.actor[0].weight[:, s] = 0.0
            ppo.model.critic[0].weight[:, s] = 0.0
        print("[obs-state] the last three inputs start at zero weight", flush=True)
    if args.reset_std > 0.0:
        with torch.no_grad():
            ppo.model.log_std.fill_(float(np.log(args.reset_std)))
    if args.reset_critic:
        with torch.no_grad():
            for m in ppo.model.critic.modules():
                if isinstance(m, torch.nn.Linear):
                    torch.nn.init.orthogonal_(m.weight, gain=float(np.sqrt(2)))
                    torch.nn.init.zeros_(m.bias)
            torch.nn.init.orthogonal_(ppo.model.critic[-1].weight, gain=1.0)
        for prm in ppo.model.critic.parameters():
            ppo.opt.state.pop(prm, None)
        print("[reset-critic] a fresh critic over the resumed actor", flush=True)
    if args.max_std > 0.0:
        with torch.no_grad():
            ppo.model.log_std.clamp_(max=float(np.log(args.max_std)))
    career = int(extra.get("career", 0))
    start = int(extra.get("iter", 0)) if extra.get("run_name") == run else 0
    iters = start + args.more_iters if args.more_iters > 0 else 10**9
    print(
        f"[run] {run}: {args.name} from {args.resume} ({extra.get('mode', '?')}, iteration {extra.get('iter', 0)}) against "
        f"{', '.join(o for o, _ in opponents)}; {total_n} rings, batch {args.steps * total_n:,} in {minibatches} minibatches",
        flush=True,
    )

    os.makedirs(os.path.join(HERE, "logs"), exist_ok=True)
    writer = SummaryWriter(os.path.join(HERE, "logs", "tb", run))
    ck_dir = os.path.join(HERE, "checkpoints", run)
    os.makedirs(ck_dir, exist_ok=True)
    from tools.run_record import brain_rules, write_run_config

    write_run_config(
        ck_dir,
        args,
        envs,
        {
            "run_name": run,
            "learner": args.name,
            "against": dict(opponents),
            "rings": {o: e.N for (o, _), e in zip(opponents, envs)},
            "resume_from_iteration": start,
        },
    )
    csv_path = os.path.join(HERE, "logs", f"{run}.csv")
    new_csv = not os.path.exists(csv_path) or os.path.getsize(csv_path) == 0
    csv_f = open(csv_path, "a", newline="", encoding="utf-8")
    csv_w = csv.writer(csv_f)
    keys = None
    stop_file = os.path.join(HERE, "logs", f"{run}.stop")
    with open(os.path.join(HERE, "logs", f"{run}.args.json"), "w", encoding="utf-8") as fh:
        json.dump(
            {
                "argv": sys.argv[1:],
                "args": vars(args),
                "mode": args.stage,
                "fighters": [args.name],
                "against": [o for o, _ in opponents],
                "started": time.strftime("%Y-%m-%d %H:%M:%S"),
            },
            fh,
            indent=2,
            sort_keys=True,
        )

    def mine(env, k, t):  # the learner's rows of a flat (N*2, ...) tensor
        return t.reshape(env.N, 2, *t.shape[1:])[:, k]

    obs = [e.reset() for e in envs]
    amp_prev = [mine(e, k, r()) for e, k, r in zip(envs, side, amp_readers)] if amp_readers is not None else None
    # Each env's whole step as one CUDA graph: eagerly the trainer's Python thread, launching ~1,250 kernels per env
    # step, is what the GPU waits on. Its outputs are overwritten by the env's next step; obs[i] is read before that.
    use_graph = not args.no_step_graph and dev.startswith("cuda")
    steppers = [StepGraph(e) if use_graph else e.step for e in envs]
    per = (
        "hits_per_s",
        "hit_speed",
        "head_share",
        "falls",
        "blocks_per_s",
        "legs_gone_per_min",
        "knockdowns_per_min",
        "reward_per_step",
        "rope",
        "cutoff",
        "clinch",
        "repeat_share",
        "combos_per_s",
        "self_cm",
        "escape",
        "flail",
        "smother",
        "gpose",
        "landed_share",
    )
    done_when = [done_rule(c) for c in args.done_when.split(",") if c.strip()]
    good_for = 0
    vl_base, vl_bad = [], 0
    t_start = time.time()
    total = 0
    for it in range(start, iters):
        t0 = time.time()
        if args.effort_free_iters > 0:
            share = min(1.0, max(0.0, (it - start - args.effort_free_iters) / args.effort_free_iters))
            for e in envs:
                e.effort_scale = share
        with torch.no_grad():
            for _ in range(args.steps):
                obs_me_prev = torch.cat([mine(e, k, o) for e, k, o in zip(envs, side, obs)])
                xy_me_prev = (
                    torch.cat([e.xpos[:, e.pelvis[k], :2] for e, k in zip(envs, side)])
                    if (dyna is not None and hasattr(envs[0], "xpos"))
                    else None
                )
                a_me = ppo.act(obs_me_prev)
                rews, dones, cuts = [], [], []
                at = 0
                for i, (e, k) in enumerate(zip(envs, side)):
                    theirs = mine(e, 1 - k, obs[i])[:, : foes[i].obs_rms.mean.shape[0]]
                    a_foe = foes[i].model.actor(foes[i].obs_rms.normalize(theirs, 10.0))
                    pair = [None, None]
                    pair[k], pair[1 - k] = a_me[at : at + e.N], a_foe
                    at += e.N
                    obs[i], rew, done, cut = steppers[i](torch.stack(pair, 1).reshape(e.N * 2, A))
                    r_me = mine(e, k, rew)
                    d_me = mine(e, k, done)
                    if amp_disc is not None and amp_readers is not None and amp_prev is not None:
                        nxt_f = mine(e, k, amp_readers[i]())
                        trans = torch.cat([amp_prev[i], nxt_f], -1)
                        keep = ~d_me.bool()
                        r_me = r_me + args.amp_w * amp_disc.reward(trans) * keep.float()
                        amp_disc.observe(trans[keep])
                        amp_prev[i] = nxt_f
                    rews.append(r_me)
                    dones.append(d_me)
                    cuts.append(mine(e, k, cut))
                rew_cat, done_cat, cut_cat = torch.cat(rews), torch.cat(dones), torch.cat(cuts)
                if dyna is not None:
                    obs_me_next = torch.cat([mine(e, k, o) for e, k, o in zip(envs, side, obs)])
                    dyna.observe(obs_me_prev, a_me, obs_me_next, rew_cat, done_cat, root_xy=xy_me_prev)
                ppo.record(rew_cat, done_cat, cut_cat)
        stats = ppo.update(torch.cat([mine(e, k, o) for e, k, o in zip(envs, side, obs)]))
        if dyna is not None and ((it - start + 1) % max(1, args.wm_every) == 0):
            stats.update(dyna.dyna_update(ppo))
        total += args.steps * total_n
        sps = args.steps * total_n / max(1e-6, time.time() - t0)
        rows, terms = {}, {}
        for (opp, _), e in zip(opponents, envs):
            s = e.get_stats()
            for k in e.TERMS:  # the reward's terms, both fighters' mean, weighted by rings (as train_box.py logs them)
                terms[k] = terms.get(k, 0.0) + s[f"rt_{k}"] * e.N / total_n
            rows[opp] = {
                "fall_rate": s["fall_rate"],
                "ep_return": s["ep_return"],
                "their_hits_per_s": s[f"{opp}_hits_per_s"],
                "their_falls": s[f"{opp}_falls"],
                "their_head_share": s[f"{opp}_head_share"],
                "carry_on": s["carry_on"],
            }  # only the learner starts from its hand-over bank
            rows[opp].update({k: s[f"{args.name}_{k}"] for k in per})
            if "blitz_share" in s:  # a blitz-cycle style (envs/boxing.py): the share of the time it is blitzing
                rows[opp]["blitz_share"] = s["blitz_share"]
        w = {o: e.N / total_n for (o, _), e in zip(opponents, envs)}
        mean = {k: sum(rows[o][k] * w[o] for o in rows) for k in next(iter(rows.values()))}
        if not (stats["kl"] == stats["kl"] and mean["ep_return"] == mean["ep_return"]):
            print(f"[abort] NaN at iteration {it}; the last checkpoint is intact", flush=True)
            break
        if stats["kl"] > args.kl_abort > 0.0 and it == start:
            # 2026-12-16: a warm start from a shipped brain (tools/onnx_to_pt.py) at --lr 1e-3 was torn up by its first
            # update (KL 50-970 where 0.01 is the aim) and relearnt from nothing. Stopped here, before any checkpoint.
            print(
                f"[abort] the first update moved the policy by KL {stats['kl']:.2f} (over --kl-abort {args.kl_abort:g}): "
                "the warm start was torn up; run it again with a lower --lr (5e-5)",
                flush=True,
            )
            sys.exit(3)
        hours = (time.time() - t_start) / 3600.0
        career += 1
        if keys is None:
            keys = sorted(mean.keys())
            if new_csv:
                csv_w.writerow(
                    ["iter", "hours", "steps", "fps", "kl", "lr", "std", "value_loss"]
                    + keys
                    + [f"{o}:{k}" for o in rows for k in keys]
                )
        csv_w.writerow(
            [
                it,
                f"{hours:.4f}",
                total,
                int(sps),
                f"{stats['kl']:.5f}",
                f"{stats['lr']:.2e}",
                f"{stats['action_std']:.4f}",
                f"{stats['value_loss']:.4f}",
            ]
            + [f"{mean[k]:.5f}" for k in keys]
            + [f"{rows[o][k]:.5f}" for o in rows for k in keys]
        )
        csv_f.flush()
        if args.vloss_guard > 0.0:
            rel = it - start
            if 50 <= rel < 150:
                vl_base.append(stats["value_loss"])
            elif rel >= 150 and vl_base:
                base = float(np.median(vl_base))
                vl_bad = vl_bad + 1 if stats["value_loss"] > args.vloss_guard * base else 0
                if vl_bad >= args.vloss_window:
                    print(
                        f"[abort] critic diverging at iteration {it}: value loss {stats['value_loss']:.1f}, over "
                        f"{args.vloss_guard:g}x its baseline {base:.1f} for {vl_bad} iterations; not saved, the last "
                        f"checkpoint is the one to keep",
                        flush=True,
                    )
                    break
        for k, v in mean.items():
            writer.add_scalar(f"env/{k}", v, it)
        for o in rows:
            for k, v in rows[o].items():
                writer.add_scalar(f"v_{o.upper()}/{k}", v, it)
        for k, v in stats.items():
            writer.add_scalar(f"ppo_{args.name}/{k}", v, it)
        for k, v in terms.items():
            writer.add_scalar(f"reward/{k}", v, it)
        writer.add_scalar("perf/fps", sps, it)
        if it % 10 == 0:
            print(
                f"it {it:6d} | {sps:7.0f} sps | {args.name}: {mean['hits_per_s']:.2f} hits/s at {mean['hit_speed']:.1f} m/s, down {mean['falls']:.0%}, "
                f"{mean['blocks_per_s']:.2f} blocks/s, legs {mean['legs_gone_per_min']:.2f}/min | "
                + " | ".join(
                    f"{o}: {rows[o]['hits_per_s']:.2f}/s v {rows[o]['their_hits_per_s']:.2f}/s, down {rows[o]['falls']:.0%} v {rows[o]['their_falls']:.0%}"
                    for o in rows
                )
                + f" | kl {stats['kl']:.4f} lr {stats['lr']:.1e} std {stats['action_std']:.2f} | {hours * 60:5.1f} min",
                flush=True,
            )
            with open(os.path.join(HERE, "logs", f"{run}.status.json"), "w", encoding="utf-8") as fh:
                json.dump(
                    {
                        "run": run,
                        "mode": args.stage,
                        "fighters": [args.name],
                        "iter": it,
                        "hours": hours,
                        "fps": sps,
                        "max_hours": args.max_hours,
                        "updated": time.strftime("%Y-%m-%d %H:%M:%S"),
                        "ppo": stats,
                        "env": mean,
                        "against": rows,
                    },
                    fh,
                    indent=2,
                )
        if done_when:
            good_for = good_for + 1 if all(rule(mean) for rule in done_when) else 0
        stopping = (
            os.path.exists(stop_file)
            or (args.max_hours > 0.0 and hours >= args.max_hours)
            or (done_when and good_for >= args.done_window)
        )
        if (it + 1) % args.save_every == 0 or it + 1 == iters or stopping:
            ck = os.path.join(ck_dir, f"model_{it + 1:06d}_{args.name}.pt")
            # The first opponent's policy is kept beside it, so the viewer has a pair to show (as train_box.py
            # does for a frozen partner); there is no latest_* for it, so nothing takes it for a new policy.
            foes[0].save(
                os.path.join(ck_dir, f"model_{it + 1:06d}_{opponents[0][0]}.pt"),
                {
                    "iter": it + 1,
                    "mode": args.stage,
                    "fighters": envs[0].names,
                    "fighter": opponents[0][0],
                    "run_name": run,
                    "xml": os.path.abspath(pair_xml(args.name, opponents[0][0], args.models)),
                },
            )
            ppo.save(
                ck,
                {
                    "iter": it + 1,
                    "mode": args.stage,
                    "fighters": envs[0].names,
                    "fighter": args.name,
                    "obs_dim": D,
                    "act_dim": A,
                    "action_scale": envs[0].action_scale,
                    "run_name": run,
                    "career": career,
                    "against": [o for o, _ in opponents],
                    "xml": os.path.abspath(pair_xml(args.name, opponents[0][0], args.models)),
                    **({"amp": amp_disc.state_dict()} if amp_disc is not None else {}),
                    **({"world_model": dyna.state_dict()} if dyna is not None else {}),
                    "env": {
                        "daze": args.daze,
                        "daze_tau": args.daze_tau,
                        "daze_lo": args.daze_lo,
                        "daze_hi": args.daze_hi,
                        "daze_weak": args.daze_weak,
                        "daze_body": args.daze_body,
                        "obs_bodies": args.obs_bodies,
                        "bodies": args.bodies,
                        "block_w": args.block_w,
                        "rope_w": args.rope_w,
                        "cutoff_w": args.cutoff_w,
                        "clinch_w": args.clinch_w,
                        "seek_w": args.seek_w,
                        "speed_limit": envs[0].speed_limit,
                        "fatigue_j": args.fatigue_j,
                        "hit_push": args.hit_push,
                        "stagger_v": args.stagger_v,
                        "hurt_full": args.hurt_full,
                        "body_drain": args.body_drain,
                        "obs_state": args.obs_state,
                        "selfcontact_w": args.selfcontact_w,
                        "repeat_decay": args.repeat_decay,
                        "combo_w": args.combo_w,
                        "hurt_start": args.hurt_start,
                        "fatigue_ceiling": args.fatigue_ceiling,
                        "slow_v": args.slow_v,
                        "escape_w": args.escape_w,
                        "flail_w": args.flail_w,
                        "rules": brain_rules(envs[0], side[0]),
                    },
                },
            )
            shutil.copyfile(ck, os.path.join(ck_dir, f"latest_{args.name}.pt"))
            if not args.no_onnx:
                try:
                    export_onnx(
                        ppo, os.path.join(ck_dir, f"latest_{args.name}.onnx"), D, fixed_batch=args.stage == "match"
                    )
                    manifest = dict(envs[0].cfgs[side[0]])
                    # The rules this brain was trained under, as the game reads them (speed_limit, fatigue_j, rules_match).
                    manifest.update(
                        {
                            "action_scale": envs[0].action_scale,
                            "observation_size": D,
                            **brain_rules(envs[0], side[0]),
                            "trained_by": {
                                "run": run,
                                "mode": args.stage,
                                "against": [o for o, _ in opponents],
                                "iterations": it + 1,
                            },
                        }
                    )
                    with open(
                        os.path.join(ck_dir, f"latest_{args.name}_policy_config.json"), "w", encoding="utf-8"
                    ) as fh:
                        json.dump(manifest, fh, indent=2)
                except Exception as e:
                    print(f"[onnx] export failed: {e}", flush=True)
            saved = sorted(f for f in os.listdir(ck_dir) if f.startswith("model_"))
            keep = sorted({f[6:12] for f in saved})[-3:]
            for f in saved:
                if f[6:12] not in keep and int(f[6:12]) % (args.save_every * 10) != 0:
                    os.remove(os.path.join(ck_dir, f))
            print(f"saved iteration {it + 1} to {ck_dir}", flush=True)
        if stopping:
            why = (
                f", {args.done_when} held for {good_for} iterations"
                if done_when and good_for >= args.done_window
                else ""
            )
            print(f"[stop] after iteration {it + 1}, {hours:.2f} h{why}", flush=True)
            break
    writer.close()
    csv_f.close()
    if os.path.exists(stop_file):
        os.remove(stop_file)


if __name__ == "__main__":
    from tools.runs_hook import recorded  # the training runs grid (benchmark/runs.py)

    with recorded("train_gauntlet.py"):
        main()
