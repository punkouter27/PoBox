"""Train boxing policies with PPO on MuJoCo Warp, and export them as ONNX for Unity.

    python train_box.py --xml models/matt_bag.xml --max-hours 0.8 --run-name bag_matt
    python train_box.py --xml models/matt_vs_zombie_spar.xml --max-hours 6 --run-name match \
                        --resume checkpoints/bag_matt/latest.pt checkpoints/bag_zombie/latest.pt

The stage is read from the model:
  * a model with a bag             one fighter learns to stand unaided and hit hard;
  * two copies of one fighter      one policy spars against itself;
  * two different fighters         each has its own policy and they learn against each other. This is
                                   the match: --resume then takes one checkpoint per fighter, in order.

House rules applied here:
  * TensorBoard is launched when training starts (http://localhost:6006).
  * Runs left over from earlier sessions are removed from TensorBoard first, unless --keep-old-runs.
  * Every save writes a .pt checkpoint, an .onnx export and a status file other tools can read.
"""

from __future__ import annotations

import argparse
import csv
import json
import os
import shutil
import sys
import time

import torch
from torch.utils.tensorboard import SummaryWriter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from envs.boxing import BoxingEnv  # noqa: E402
from envs.getup import GetUpEnv  # noqa: E402
from envs.footwork import FootworkEnv  # noqa: E402
from envs.match import MatchEnv  # noqa: E402
from envs.player import PlayerEnv  # noqa: E402
from envs.crowd import CrowdEnv  # noqa: E402
from envs import upgrades  # noqa: E402  (opt-in: domain randomisation, Hill muscle, energy, hit bank)
from ppo import PPO, PPOConfig, export_onnx  # noqa: E402
from runner import clean_obsolete_tensorboard, launch_tensorboard as _launch_tb  # noqa: E402


class _EveryName(dict):
    """A footwork model has one boxer: its bank, whatever the model calls it (envs/boxing.py reads handover.get(name))."""

    def __init__(self, path: str):
        super().__init__()
        self.path = os.path.abspath(path) if path else ""

    def get(self, key, default=None):
        return self.path or default


def _every_name(path: str):
    return _EveryName(path) if path else None


def launch_tensorboard(logdir: str, port: int) -> None:
    if _launch_tb(logdir, port):
        print(f"[tensorboard] http://localhost:{port}  (logdir {logdir})")
    else:
        print("[tensorboard] failed to launch")


def clean_old_runs(tb_root: str) -> None:
    for name in clean_obsolete_tensorboard(tb_root):
        print(f"[tensorboard] removed obsolete run {name}")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--xml", required=True)
    ap.add_argument("--num-envs", type=int, default=4096)
    ap.add_argument("--iters", type=int, default=1000000)
    ap.add_argument(
        "--max-hours", type=float, default=0.0, help="stop cleanly after this long, saving first. 0 = no limit"
    )
    ap.add_argument("--steps", type=int, default=24)
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument(
        "--resume",
        nargs="*",
        default=[],
        help="checkpoint to start from; for a match between two different fighters, one each, in the model's order",
    )
    ap.add_argument(
        "--reset-std",
        type=float,
        default=0.0,
        help="when resuming, put the exploration noise back to this. A policy that has converged "
        "on the bag explores too little to learn anything new against an opponent.",
    )
    ap.add_argument(
        "--kl-abort",
        type=float,
        default=1.0,
        help="stop if the first update after a resume moves the policy by more than this KL (0 = never)",
    )
    ap.add_argument("--run-name", default="")
    ap.add_argument("--save-every", type=int, default=50)
    ap.add_argument("--tb-port", type=int, default=6006)
    ap.add_argument("--no-tensorboard", action="store_true")
    ap.add_argument("--keep-old-runs", action="store_true")
    ap.add_argument("--no-cuda-graph", action="store_true")
    ap.add_argument("--lr", type=float, default=1e-3)
    ap.add_argument("--entropy-coef", type=float, default=0.005)
    ap.add_argument("--desired-kl", type=float, default=0.01)
    ap.add_argument("--lr-adapt", type=float, default=1.2)
    ap.add_argument(
        "--max-std",
        type=float,
        default=0.0,
        help="ceiling on the exploration noise. 0 = none. For a rung that refines a working policy: "
        "see PPOConfig.max_std for what happens without it",
    )
    ap.add_argument("--lr-max", type=float, default=1e-2, help="ceiling on the KL-adaptive learning rate")
    ap.add_argument(
        "--init-std",
        type=float,
        default=0.5,
        help="exploration noise at the start. At 0.8 a humanoid holding a pose is shaken off its "
        "feet inside a second and a half, and spends the run learning to cancel its own noise.",
    )
    ap.add_argument("--action-scale", type=float, default=0.5)
    ap.add_argument("--episode-s", type=float, default=12.0)
    ap.add_argument("--obs-noise", type=float, default=1.0, help="0 turns sensor noise off")
    ap.add_argument("--push-vel", type=float, default=0.4, help="size of the occasional shove, m/s. 0 turns it off")
    ap.add_argument("--hit-w", type=float, default=0.6)
    ap.add_argument("--taken-w", type=float, default=0.5)
    ap.add_argument("--fall-penalty", type=float, default=4.0)
    ap.add_argument("--ko-bonus", type=float, default=4.0)
    ap.add_argument(
        "--survivor-bootstrap",
        action="store_true",
        help="the fighter left standing when the other falls has its episode cut short, not ended: "
        "without this a knockdown costs the one who lands it the rest of the episode's reward",
    )
    ap.add_argument(
        "--stage",
        default="auto",
        choices=["auto", "getup", "footwork", "v2", "player", "crowd"],
        help="auto: bag or match, read from the model. getup: the fighters in the match model learn to "
        "stand back up after a knockdown (envs/getup.py); resume it from the match policies. "
        "v2: auto on the retrofit's bodies (models/v2), with the 103-number observation every v2 policy "
        "reads, so a boxer's footwork policy can be taken to the bag (envs/match.py). "
        "footwork: a boxer alone learns to stand, walk and turn while it is shoved and has cubes "
        "thrown at it (envs/footwork.py); resume it from a policy widened by tools/widen_policy.py. "
        "player: command-conditioned human player humanoid (108 obs: 103 + move/punch/guard commands, envs/player.py). "
        "crowd: K>=3 solid Free-for-All ring with nearest-standing-opponent 0.4 m switch margin (envs/crowd.py)",
    )
    ap.add_argument(
        "--walk-share", type=float, default=0.5, help="footwork: share of episodes that are a commanded walk"
    )
    ap.add_argument(
        "--turn-share", type=float, default=0.25, help="footwork: share that are a turn to face the stand-in"
    )
    ap.add_argument(
        "--disturb", type=float, default=1.0, help="footwork: size of the shoves and speed of the cubes; 0 is none"
    )
    ap.add_argument(
        "--randomise", type=float, default=0.15, help="footwork: each world's body is within this of the file's"
    )
    ap.add_argument(
        "--gesture",
        type=float,
        default=0.0,
        help="footwork: share of episodes with the right arm held from outside "
        "the brain (the referee's count, or arm up), as the game's MjCrew.Hold does",
    )
    ap.add_argument(
        "--rsi", type=float, default=0.0, help="footwork: share of walks begun at a moment of a walking clip"
    )
    ap.add_argument(
        "--handover",
        default="",
        help="footwork: states the boxer's match policy leaves its body in mid-fight (tools/make_fight_bank.py); "
        "a share of episodes begin in one, as the game hands it the body over a count and at the bell",
    )
    ap.add_argument(
        "--handover-share", type=float, default=0.4, help="footwork: share of episodes begun from --handover"
    )
    ap.add_argument(
        "--style-w",
        type=float,
        default=0.0,
        help="footwork: what a moment the judge takes for a walking clip's is paid (style.py); 0 is no judge",
    )
    ap.add_argument(
        "--daze",
        action="store_true",
        help="being hit weakens the joint drives, and enough of it takes the legs away (as in the game)",
    )
    ap.add_argument("--daze-tau", type=float, default=2.5, help="seconds for the daze to drain to a third")
    ap.add_argument("--daze-lo", type=float, default=14.0, help="daze at which the drives start to weaken")
    ap.add_argument("--daze-hi", type=float, default=36.0, help="daze at which the legs go")
    ap.add_argument("--daze-weak", type=float, default=0.45, help="share of drive strength lost just below --daze-hi")
    ap.add_argument(
        "--block-w", type=float, default=0.0, help="paid per m/s of a punch stopped on a glove or forearm, per step"
    )
    ap.add_argument("--slack-hi", type=float, default=2.6, help="getup: longest time the drives stay slack, seconds")
    ap.add_argument("--shove", type=float, default=2.5, help="getup: the shove that starts an episode, m/s")
    ap.add_argument(
        "--assist",
        type=float,
        default=0.6,
        help="getup: the helping hand the stage starts with, as a share of body weight; it comes down by itself",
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
        help="a fighter whose config does not say trains with neither the speed limit nor fatigue (before 2026-10-30). "
        "Default: it trains with both (AGENTS.md section 3); write them into its config before the game plays it",
    )
    ap.add_argument(
        "--action-filter",
        type=float,
        default=0.0,
        help="the drives get f x the last action + (1 - f) x the policy's (envs/boxing.py); 0 = off. Try 0.3-0.5. "
        "The game's MjBoxer does the same from the boxer config's rules_<brain>.action_filter",
    )
    ap.add_argument(
        "--obs-delay",
        type=int,
        default=0,
        help="the observation is at least this many control steps (20 ms) late, every episode (reaction delay); 0 = off. "
        "Try 3. The game's MjBoxer mirrors it from rules_<brain>.obs_delay",
    )
    ap.add_argument(
        "--flail-w",
        type=float,
        default=0.0,
        help="footwork and spar: charge per (rad/s)^2 of an idle hand's shoulder and elbow speed (envs/boxing.py); 0 = off. Try 1e-4",
    )
    ap.add_argument(
        "--escape-w",
        type=float,
        default=0.0,
        help="spar: pay per m/s of coming out of the ropes' last metre, charged as much going in (envs/boxing.py); 0 = off. Try 0.1",
    )
    ap.add_argument(
        "--cmd-fwd-max",
        type=float,
        default=1.0,
        help="footwork: the fastest forward walk asked for, m/s; a jog is 2-2.5",
    )
    ap.add_argument(
        "--slope-deg",
        type=float,
        default=0.0,
        help="footwork: each world's floor slopes up to this many degrees, any way; 0 = flat",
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
    ap.add_argument("--shove-max", type=float, default=30.0, help="footwork: the hardest shove, N s")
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
        "--xcom-w",
        type=float,
        default=0.0,
        help="charge per metre the extrapolated CoM leaves the foot support segment (beyond 10 cm); 0 = off. Try 0.8",
    )
    ap.add_argument(
        "--stall-w",
        type=float,
        default=0.0,
        help="anti-stall pressure penalty ramped after --stall-s seconds without landing a punch; 0 = off. Try 0.08",
    )
    ap.add_argument("--stall-s", type=float, default=2.0, help="seconds without a landed punch before --stall-w ramps")
    ap.add_argument(
        "--sym-coef",
        type=float,
        default=0.0,
        help="bilateral mirror-symmetry regularisation weight in PPO actor updates; 0 = off. Try 0.1",
    )
    ap.add_argument(
        "--selfcontact-w",
        type=float,
        default=0.0,
        help="footwork and spar: charge per cm of the boxer's own parts pressed into each other (envs/boxing.py); 0 = off. Try 0.02",
    )
    ap.add_argument(
        "--repeat-decay",
        type=float,
        default=1.0,
        help="spar: the same punch again is worth this times the last one's pay; 1 = off",
    )
    ap.add_argument(
        "--combo-w",
        type=float,
        default=0.0,
        help="spar: pay per m/s of a punch landed within 0.8 s of one from the other hand",
    )
    ap.add_argument(
        "--hurt-start", type=float, default=0.0, help="spar: share of episodes that begin dazed (needs --daze)"
    )
    ap.add_argument(
        "--fatigue-ceiling",
        action="store_true",
        help="spar: a tired drive's torque is capped instead of its spring weakened",
    )
    ap.add_argument(
        "--ropes-start",
        type=float,
        default=0.0,
        help="share of episodes that begin as a free-for-all round does: both boxers at the ropes, facing the "
        "middle (tasks.md F3); 0 = none. Try 0.3",
    )
    ap.add_argument(
        "--more-iters",
        type=int,
        default=0,
        help="stop after this many iterations of this run, wherever the count started. 0 = no such limit",
    )
    ap.add_argument(
        "--freeze",
        nargs="*",
        default=[],
        help="fighters in a match that box but do not learn: a sparring partner whose policy is to stay "
        "as it is. It plays its best punch (no exploration noise) and no latest_* is written for it",
    )
    ap.add_argument(
        "--career",
        action="store_true",
        help="also chart each learning fighter in TensorBoard as boxer_<name>, on one line that runs through "
        "every stage and every opponent it has had (the count is carried in its checkpoint)",
    )
    # ---- adversarial motion priors (amp.py) and the self-play league (league.py): opt-in, off by default ----
    ap.add_argument(
        "--amp",
        action="store_true",
        help="adversarial motion priors (amp.py): a discriminator over (s, s') of the clips pays a style reward; "
        "replaces --style-w's judge. Clips: clips/walk_turn.npz, or clips/getup.npz for --stage getup",
    )
    ap.add_argument("--amp-w", type=float, default=0.5, help="--amp: weight of the style reward beside the task's")
    ap.add_argument("--amp-clips", default="", help="--amp: clip file (.npz from tools/retarget_clips.py or amp.py)")
    ap.add_argument(
        "--amp-features",
        default="auto",
        choices=["auto", "legs", "full"],
        help="--amp: legs (trunk, legs, feet) or full (every joint, feet and gloves); auto = full for getup, else legs",
    )
    ap.add_argument("--amp-lr", type=float, default=1e-4, help="--amp: discriminator learning rate")
    ap.add_argument(
        "--amp-gp", type=float, default=5.0, help="--amp: gradient penalty weight on the clips' transitions"
    )
    ap.add_argument("--amp-buffer", type=int, default=200_000, help="--amp: replay buffer of policy transitions")
    ap.add_argument("--amp-batch", type=int, default=4096, help="--amp: discriminator minibatch (each side)")
    ap.add_argument(
        "--amp-archetype",
        default="",
        help="--amp: filter boxing clip pack to one archetype (slugger, infighter, outboxer, swarmer, getup)",
    )
    ap.add_argument(
        "--median-grad-clip",
        type=float,
        default=0.0,
        help="NablaMimic-style per-sample median-relative gradient clipping multiplier (e.g. 5.0); 0 = off",
    )
    # ---- TGI / NDMGym ring-grounded world-model Dyna rollouts (world_model.py): opt-in, off by default ----
    ap.add_argument(
        "--world-model-rollouts",
        action="store_true",
        help="fit RingWorldModel online and inject H-step TGI-grounded imagined Dyna rollouts into PPO",
    )
    ap.add_argument("--wm-horizon", type=int, default=8, help="--world-model-rollouts: imagined rollout steps H")
    ap.add_argument("--wm-branches", type=int, default=256, help="--world-model-rollouts: parallel imagined branches")
    ap.add_argument("--wm-every", type=int, default=5, help="--world-model-rollouts: run Dyna update every N iters")
    ap.add_argument("--wm-coef", type=float, default=0.25, help="--world-model-rollouts: auxiliary Dyna loss weight")
    ap.add_argument(
        "--wm-shac",
        action="store_true",
        help="--world-model-rollouts: use SuperMimic SHAC analytic BPTT with soft survival weights instead of Dyna PPO",
    )
    ap.add_argument(
        "--league",
        action="store_true",
        help="self-play league (league.py): the first fighter learns against a PFSP-sampled pool of frozen "
        "snapshots, shipped brains and an exploiter, driving the second fighter. Needs a two-fighter model",
    )
    ap.add_argument("--league-pool", nargs="*", default=[], help="--league: frozen opponents, .pt or .onnx")
    ap.add_argument(
        "--league-boxers",
        nargs="*",
        default=[],
        help="--league: shipped brains by boxer name (Assets/_Project/RL_Models)",
    )
    ap.add_argument("--league-brain", default="match", help="--league: which shipped brain of --league-boxers")
    ap.add_argument("--league-snapshot", type=int, default=50, help="--league: learner into the pool every N iters")
    ap.add_argument("--league-size", type=int, default=8, help="--league: most members in the pool")
    ap.add_argument("--league-pfsp", type=float, default=2.0, help="--league: PFSP exponent p in (1 - x)^p")
    ap.add_argument(
        "--league-exploit-share", type=float, default=0.125, help="--league: share of rings for the exploiter; 0 = none"
    )
    ap.add_argument(
        "--league-exploiter-reset", type=int, default=200, help="--league: exploiter to the pool and restarted every N"
    )
    upgrades.add_args(ap)
    args = ap.parse_args()

    torch.manual_seed(args.seed)
    device = "cuda"
    tb_root = os.path.join(HERE, "logs", "tb")
    if not args.keep_old_runs:
        clean_old_runs(tb_root)

    if args.stage == "getup":
        env = GetUpEnv(
            args.xml,
            args.num_envs,
            device=device,
            seed=args.seed,
            action_scale=args.action_scale,
            cuda_graph=not args.no_cuda_graph,
            obs_noise=args.obs_noise,
            slack_hi=args.slack_hi,
            shove=args.shove,
            assist=args.assist,
            speed_limit=args.speed_limit,
            action_rate_w=args.action_rate_w,
            obs_delay_max=args.obs_delay_max,
            action_filter=args.action_filter,
            obs_delay=args.obs_delay,
            default_rules=not args.legacy_rules,
            **upgrades.kwargs(args),
        )
    elif args.stage == "footwork":
        env = FootworkEnv(
            args.xml,
            args.num_envs,
            device=device,
            seed=args.seed,
            action_scale=args.action_scale,
            episode_len_s=args.episode_s,
            cuda_graph=not args.no_cuda_graph,
            obs_noise=args.obs_noise,
            fall_penalty=args.fall_penalty,
            walk_share=args.walk_share,
            turn_share=args.turn_share,
            disturb=args.disturb,
            randomise=args.randomise,
            rsi=args.rsi,
            shove_hi=args.shove_max,
            start_spread=args.start_spread,
            speed_limit=args.speed_limit,
            action_rate_w=args.action_rate_w,
            obs_delay_max=args.obs_delay_max,
            selfcontact_w=args.selfcontact_w,
            cmd_fwd_max=args.cmd_fwd_max,
            slope_deg=args.slope_deg,
            action_filter=args.action_filter,
            obs_delay=args.obs_delay,
            default_rules=not args.legacy_rules,
            flail_w=args.flail_w,
            gesture=args.gesture,
            handover=_every_name(args.handover),
            handover_share=args.handover_share,
            **upgrades.footwork_kwargs(args),
            **upgrades.kwargs(args),
        )
    elif args.stage == "player":
        env = PlayerEnv(
            args.xml,
            args.num_envs,
            device=device,
            seed=args.seed,
            action_scale=args.action_scale,
            episode_len_s=args.episode_s,
            cuda_graph=not args.no_cuda_graph,
            obs_noise=args.obs_noise,
            fall_penalty=args.fall_penalty,
            taken_w=args.taken_w,
            block_w=args.block_w,
            disturb=args.disturb,
            randomise=args.randomise,
            shove_hi=args.shove_max,
            cmd_fwd_max=args.cmd_fwd_max,
            start_spread=args.start_spread,
            speed_limit=args.speed_limit,
            fatigue_j=args.fatigue_j,
            fatigue_ceiling=args.fatigue_ceiling,
            action_rate_w=args.action_rate_w,
            obs_delay_max=args.obs_delay_max,
            action_filter=args.action_filter,
            obs_delay=args.obs_delay,
            default_rules=not args.legacy_rules,
            **upgrades.kwargs(args),
        )
    elif args.stage == "crowd":
        env = CrowdEnv(
            args.xml,
            args.num_envs,
            device=device,
            seed=args.seed,
            action_scale=args.action_scale,
            episode_len_s=args.episode_s,
            obs_noise=args.obs_noise,
            hit_w=args.hit_w,
            taken_w=args.taken_w,
            fall_penalty=args.fall_penalty,
            block_w=args.block_w,
            seek_w=args.seek_w if args.seek_w > 0.0 else 0.35,
            ropes_start=args.ropes_start if args.ropes_start > 0.0 else 0.7,
            daze=args.daze,
            daze_tau=args.daze_tau,
            daze_lo=args.daze_lo,
            daze_hi=args.daze_hi,
            daze_weak=args.daze_weak,
            speed_limit=args.speed_limit,
            fatigue_j=args.fatigue_j,
            fatigue_ceiling=args.fatigue_ceiling,
            action_filter=args.action_filter,
        )
    else:
        env = (MatchEnv if args.stage == "v2" else BoxingEnv)(
            args.xml,
            args.num_envs,
            device=device,
            seed=args.seed,
            action_scale=args.action_scale,
            episode_len_s=args.episode_s,
            cuda_graph=not args.no_cuda_graph,
            obs_noise=args.obs_noise,
            push_vel=args.push_vel,
            hit_w=args.hit_w,
            taken_w=args.taken_w,
            fall_penalty=args.fall_penalty,
            ko_bonus=args.ko_bonus,
            survivor_bootstrap=args.survivor_bootstrap,
            daze=args.daze,
            daze_tau=args.daze_tau,
            daze_lo=args.daze_lo,
            daze_hi=args.daze_hi,
            daze_weak=args.daze_weak,
            block_w=args.block_w,
            speed_limit=args.speed_limit,
            fatigue_j=args.fatigue_j,
            start_spread=args.start_spread,
            action_rate_w=args.action_rate_w,
            obs_delay_max=args.obs_delay_max,
            seek_w=args.seek_w,
            ropes_start=args.ropes_start,
            selfcontact_w=args.selfcontact_w,
            repeat_decay=args.repeat_decay,
            combo_w=args.combo_w,
            hurt_start=args.hurt_start,
            fatigue_ceiling=args.fatigue_ceiling,
            escape_w=args.escape_w,
            action_filter=args.action_filter,
            obs_delay=args.obs_delay,
            default_rules=not args.legacy_rules,
            flail_w=args.flail_w,
            xcom_w=args.xcom_w,
            stall_w=args.stall_w,
            stall_s=args.stall_s,
            **upgrades.kwargs(args),
        )
    N, K, A, D = env.N, env.K, env.A, env.obs_dim
    # One learner per distinct fighter. Two copies of the same fighter share one, and it learns from both.
    names = env.names if env.hetero else [env.names[0]]
    per_learner = N if env.hetero else N * K
    if args.league:  # the first fighter learns; the league drives the second (league.py)
        if args.freeze or args.stage in ("getup", "footwork"):
            raise SystemExit("--league is for a spar or match model, without --freeze")
        names, per_learner = [env.names[0]], N
    run_name = args.run_name or f"{env.mode}_{time.strftime('%Y%m%d_%H%M%S')}"
    tb_dir = os.path.join(tb_root, run_name)
    writer = SummaryWriter(tb_dir)
    os.makedirs(os.path.join(HERE, "logs"), exist_ok=True)
    with open(os.path.join(HERE, "logs", run_name + ".args.json"), "w", encoding="utf-8") as fh:
        json.dump(
            {
                "argv": sys.argv[1:],
                "args": vars(args),
                "mode": env.mode,
                "fighters": env.names,
                "started": time.strftime("%Y-%m-%d %H:%M:%S"),
            },
            fh,
            indent=2,
            sort_keys=True,
        )
    print("[run] " + " ".join([os.path.basename(sys.argv[0])] + sys.argv[1:]))
    if not args.no_tensorboard:
        launch_tensorboard(tb_root, args.tb_port)

    # Hold the minibatch near 24k samples whatever the population.
    minibatches = max(1, round(args.steps * per_learner / 24576))
    learners = []
    for _ in names:
        cfg = PPOConfig(
            steps_per_env=args.steps,
            lr=args.lr,
            desired_kl=args.desired_kl,
            entropy_coef=args.entropy_coef,
            minibatches=minibatches,
            lr_adapt=args.lr_adapt,
            init_std=args.init_std,
            max_std=args.max_std,
            lr_max=args.lr_max,
            sym_coef=args.sym_coef,
            median_grad_clip=args.median_grad_clip,
            **upgrades.ppo_kwargs(args),
        )
        ppo = PPO(D, A, per_learner, device, cfg)
        if args.sym_coef > 0.0 or args.mirror_aug > 0.0:
            from envs.symmetry import build_mirror_maps

            joint_order = env.cfgs[0]["joint_order"] if hasattr(env, "cfgs") else env.cfg["joint_order"]
            ppo.set_symmetry(
                *build_mirror_maps(
                    joint_order, D, device=device, obs_state_tail=bool(getattr(env, "obs_state_any", False))
                )
            )
        learners.append(ppo)

    amp_r = None
    if args.amp:
        from amp import AMPReward

        amp_r = AMPReward.for_env(
            env,
            args.stage,
            device,
            args.amp_w,
            clips=args.amp_clips,
            feature_set=args.amp_features,
            lr=args.amp_lr,
            gp=args.amp_gp,
            buffer=args.amp_buffer,
            batch=args.amp_batch,
            archetype=args.amp_archetype,
        )
        learners[0].set_amp(amp_r.disc)
        print(
            f"[amp] {len(amp_r.disc.expert):,} clip transitions of {amp_r.reader.dim} features each; style weight {args.amp_w:g}"
        )

    judge = None
    if args.stage == "footwork" and args.style_w > 0.0 and not args.amp:
        from style import Judge, clip_features

        judge = Judge(clip_features(env.m, env.cfg["joint_order"])[0], device)
        print(
            f"[style] the judge has {len(judge.real):,} moments from the clips; a moment like them pays {args.style_w:g}"
        )

    dyna = None
    if args.world_model_rollouts:
        from world_model import OnlineRingDyna

        ring_half = float(env.cfg.get("ring_half", 3.05))
        dyna = OnlineRingDyna(
            D,
            A,
            ring_half=ring_half,
            device=device,
            horizon=args.wm_horizon,
            branches=args.wm_branches,
            coef=args.wm_coef,
            median_grad_clip=args.median_grad_clip if args.median_grad_clip > 0.0 else 5.0,
            dt=env.dt,
            shac=bool(args.wm_shac),
        )
        mode_tag = "SHAC BPTT" if args.wm_shac else "TGI Dyna"
        print(
            f"[world_model] {mode_tag} rollouts active: H={args.wm_horizon}, B={args.wm_branches}, "
            f"every={args.wm_every} iters, coef={args.wm_coef:g}"
        )

    frozen = [n in args.freeze for n in names]
    if all(frozen):
        raise SystemExit("--freeze names every fighter in the model; nobody is left to learn")
    career = [0] * len(names)  # iterations each fighter has trained for, over all its stages
    start_iter = 0
    if args.resume:
        if len(args.resume) != len(learners):
            raise SystemExit(
                f"this model has {len(learners)} learner(s) ({', '.join(names)}); --resume needs one checkpoint for each"
            )
        for i, (name, ppo, path) in enumerate(zip(names, learners, args.resume)):
            extra = ppo.load(path)
            career[i] = int(extra.get("career", 0))
            if judge is not None and "judge" in extra:
                judge.load_state_dict(extra["judge"])
            if amp_r is not None and i == 0 and "amp" in extra:
                amp_r.disc.load_state_dict(extra["amp"])
            if dyna is not None and i == 0 and "world_model" in extra:
                dyna.load_state_dict(extra["world_model"])
            same_stage = extra.get("mode", "") == env.mode and extra.get("fighters", []) == env.names
            if same_stage:
                start_iter = int(extra.get("iter", 0))
            else:
                # A new stage is a new optimisation problem: the old run's learning rate has no business in it.
                ppo.cfg.lr = args.lr
            ppo.cfg.lr = min(ppo.cfg.lr, args.lr_max)
            print(
                f"{name}: resumed from {path} ({extra.get('mode', 'unknown stage')}, iteration {extra.get('iter', 0)})"
            )
            if args.reset_std > 0.0:
                with torch.no_grad():
                    ppo.model.log_std.fill_(float(torch.log(torch.tensor(args.reset_std))))
        if args.reset_std > 0.0:
            print(f"exploration noise reset to {args.reset_std:g}")

    # The progressive batch (2026-11-25): the encoder carried into this rung, held for its first iterations, and the
    # rung ladder. After --resume on purpose: a reused trunk is a deliberate override of whatever was resumed.
    prog = upgrades.attach(env, learners, args)

    lg = None
    if args.league:
        from league import LeagueTrainer

        lg = LeagueTrainer(
            env,
            learners[0],
            device,
            pool=args.league_pool,
            boxers=args.league_boxers,
            brain=args.league_brain,
            exploit_share=args.league_exploit_share,
            snapshot_every=args.league_snapshot,
            exploiter_reset=args.league_exploiter_reset,
            max_size=args.league_size,
            pfsp_p=args.league_pfsp,
            seed=args.seed,
        )
        saved_league = (
            os.path.join(os.path.dirname(os.path.abspath(args.resume[0])), "league.pt") if args.resume else ""
        )
        if saved_league and os.path.exists(saved_league):
            lg.load(saved_league)

    if args.more_iters > 0:
        args.iters = min(args.iters, start_iter + args.more_iters)

    ck_dir = os.path.join(HERE, "checkpoints", run_name)
    os.makedirs(ck_dir, exist_ok=True)
    from tools.run_record import brain_rules, write_run_config

    write_run_config(
        ck_dir,
        args,
        env,
        {"run_name": run_name, "mode": env.mode, "learners": names, "resume_from_iteration": start_iter},
    )
    csv_path = os.path.join(HERE, "logs", f"{run_name}.csv")
    new_csv = not os.path.exists(csv_path) or os.path.getsize(csv_path) == 0
    csv_f = open(csv_path, "a", newline="", encoding="utf-8")
    csv_w = csv.writer(csv_f)
    stat_keys = None
    status_path = os.path.join(HERE, "logs", f"{run_name}.status.json")
    tag = (lambda name: f"_{name}") if env.hetero else (lambda name: "")

    obs = env.reset()
    if amp_r is not None:
        amp_r.reset()
    total_steps = 0
    t_start = time.time()
    print(
        f"mode={env.mode} fighters={'+'.join(env.names)} learners={len(learners)} obs_dim={D} act_dim={A} worlds={N} "
        f"control_dt={env.dt:.3f}s batch={args.steps * per_learner:,} per learner in {minibatches} minibatches",
        flush=True,
    )

    def split(x: torch.Tensor):
        """A flat (N*K, ...) tensor as one piece per learner."""
        if lg is not None:  # the learner is the first fighter of every ring
            return [x.reshape(N, K, *x.shape[1:])[:, 0]]
        if not env.hetero:
            return [x]
        x = x.reshape(N, K, *x.shape[1:])
        return [x[:, k] for k in range(K)]

    def best_punch(ppo: PPO, o: torch.Tensor) -> torch.Tensor:
        """A frozen fighter's action: the policy's own choice, as the game plays it."""
        return ppo.model.actor(ppo.obs_rms.normalize(o, ppo.cfg.obs_clip))

    career_w = [
        SummaryWriter(os.path.join(tb_root, f"boxer_{n}")) if args.career and not fz else None
        for n, fz in zip(names, frozen)
    ]

    for it in range(start_iter, args.iters):
        t0 = time.time()
        upgrades.tick(env, args, it - start_iter)
        if args.effort_free_iters > 0:
            share = min(1.0, max(0.0, (it - start_iter - args.effort_free_iters) / args.effort_free_iters))
            env.effort_scale = share
        paid = torch.zeros((), device=device)
        with torch.no_grad():
            for _ in range(args.steps):
                prev_obs = obs if dyna is not None else None
                prev_xy = (
                    env.xpos[:, env.pelvis, :2].reshape(N * K, 2).clone()
                    if (dyna is not None and hasattr(env, "xpos"))
                    else None
                )
                acts = [best_punch(ppo, o) if fz else ppo.act(o) for ppo, o, fz in zip(learners, split(obs), frozen)]
                if lg is not None:
                    act = lg.actions(obs, acts[0])
                else:
                    act = torch.stack(acts, 1).reshape(N * K, A) if env.hetero else acts[0]
                obs, rew, done, timeout = env.step(act)
                if dyna is not None and prev_obs is not None:
                    dyna.observe(
                        split(prev_obs)[0],
                        split(act)[0],
                        split(obs)[0],
                        split(rew)[0],
                        split(done)[0],
                        root_xy=split(prev_xy)[0] if prev_xy is not None else None,
                    )
                if lg is not None:
                    lg.record(rew, done, timeout)
                if amp_r is not None:
                    rew = rew + amp_r.pay(done)
                if judge is not None:
                    # Paid for the moment the step ended in, where a walk is being judged and the episode goes on.
                    feat, judged = env.style_features(), env.style_mask() & ~done
                    pay = args.style_w * judge.reward(feat) * judged.float()
                    rew = rew + pay
                    judge.show(feat[judged])
                    paid += pay.mean()
                for ppo, r, d, t, fz in zip(learners, split(rew), split(done), split(timeout), frozen):
                    if not fz:
                        ppo.record(r, d, t)
        all_stats = [ppo.update(o) for ppo, o, fz in zip(learners, split(obs), frozen) if not fz]
        wm_stats = {}
        if dyna is not None and not frozen[0] and ((it - start_iter + 1) % max(1, args.wm_every) == 0):
            wm_stats = dyna.dyna_update(learners[0])
        # Averaged over the learners that report each number (--amp's discriminator numbers come from the first only).
        keys = dict.fromkeys(k for st in all_stats for k in st)
        stats = {k: sum(st[k] for st in all_stats if k in st) / sum(k in st for st in all_stats) for k in keys}
        if wm_stats:
            stats.update(wm_stats)
        total_steps += args.steps * N * K
        fps = args.steps * N * K / max(1e-6, time.time() - t0)
        s = env.get_stats()
        note = prog.update(s, it - start_iter)
        if note:
            print(note, flush=True)
        if judge is not None:
            s.update({"judge_loss": 0.0, "judge_on_clips": 0.0, "judge_on_boxer": 0.0, **judge.update()})
            s["rt_style"] = paid.item() / args.steps
        if amp_r is not None:
            s.update(amp_r.stats())
            if env.mode == "footwork":
                s["rt_style"] = s["rt_amp"]  # the footwork log line's style column
        if lg is not None:
            s.update(lg.end_iter(it, obs))
            s.update(lg.stats())
            if it % 10 == 0:
                print(
                    f"[league] score {s['league_score']:.2f} (draws {s['league_draws']:.0%}) | {lg.league.describe()}",
                    flush=True,
                )
        if not all(v == v for v in (stats["kl"], s["ep_return"])):  # NaN check
            print(f"[abort] NaN at iteration {it}; the last checkpoint is intact", flush=True)
            break
        if args.resume and stats["kl"] > args.kl_abort > 0.0 and it == start_iter:
            # 2026-12-16: a warm start from a shipped brain (tools/onnx_to_pt.py) at --lr 1e-3 was torn up by its first
            # update (KL 50-970 where 0.01 is the aim) and relearnt from nothing. Stopped here, before any checkpoint.
            print(
                f"[abort] the first update moved the policy by KL {stats['kl']:.2f} (over --kl-abort {args.kl_abort:g}): "
                "the warm start was torn up; run it again with a lower --lr (5e-5)",
                flush=True,
            )
            sys.exit(3)

        if stat_keys is None:
            stat_keys = sorted(s.keys())
            if new_csv:
                csv_w.writerow(["iter", "hours", "steps", "fps", "kl", "lr", "std"] + stat_keys)
        hours = (time.time() - t_start) / 3600.0
        csv_w.writerow(
            [
                it,
                f"{hours:.4f}",
                total_steps,
                int(fps),
                f"{stats['kl']:.5f}",
                f"{stats['lr']:.2e}",
                f"{stats['action_std']:.4f}",
            ]
            + [f"{s[k]:.5f}" for k in stat_keys]
        )
        csv_f.flush()
        for k, v in s.items():
            writer.add_scalar(f"env/{k}", v, it)
        for name, st in zip([n for n, fz in zip(names, frozen) if not fz], all_stats):
            for k, v in st.items():
                writer.add_scalar(f"ppo{tag(name)}/{k}", v, it)
        writer.add_scalar("perf/fps", fps, it)
        for i, (name, w) in enumerate(zip(names, career_w)):
            if w is None:
                continue
            career[i] += 1
            if env.hetero:
                line = {
                    k: s[f"{name}_{k}"]
                    for k in (
                        "hits_per_s",
                        "hit_speed",
                        "head_share",
                        "falls",
                        "knockdowns_per_min",
                        "blocks_per_s",
                        "reward_per_step",
                    )
                }
            else:
                line = {
                    "hits_per_s": s["hits_per_s"],
                    "hit_speed": s["hit_speed"],
                    "head_share": s["head_share"],
                    "falls": s["fall_rate"],
                }
            for k, v in line.items():
                w.add_scalar(f"career/{k}", v, career[i])

        if it % 10 == 0 and env.mode == "getup":
            print(
                f"it {it:6d} | {fps:7.0f} sps | ret {s['ep_return']:7.2f} | on its feet at the end {s['up_rate']:4.0%}, "
                f"from the floor {s['up_rate_from_floor']:4.0%}, unaided {s['up_rate_unaided']:4.0%} in {s['time_to_stand_unaided']:4.1f} s, help {s['assist']:.2f} "
                f"| height {s['height']:4.2f} upright {s['upright']:4.2f} "
                f"| kl {stats['kl']:.4f} lr {stats['lr']:.1e} std {stats['action_std']:.2f} | {hours * 60:6.1f} min",
                flush=True,
            )
            if env.hetero:
                print(
                    "          "
                    + " | ".join(
                        f"{n}: up from the floor {s[n + '_up_rate_from_floor']:.0%}, unaided {s[n + '_up_rate_unaided']:.0%}, help {s[n + '_assist']:.2f}"
                        for n in names
                    ),
                    flush=True,
                )
        elif it % 10 == 0 and env.mode == "footwork":
            print(
                f"it {it:6d} | {fps:7.0f} sps | ret {s['ep_return']:7.2f} | len {s['ep_len_s']:5.1f}s | falls: stand {s['stand_fall_rate']:4.2f} "
                f"walk {s['walk_fall_rate']:4.2f} turn {s['turn_fall_rate']:4.2f} | walk asked {s['speed_asked']:4.2f} did {s['speed']:4.2f} off {s['track_err']:4.2f} m/s "
                f"| faced in 3 s {s['turn_rate']:4.0%} | style {s['rt_style']:5.3f} "
                f"| kl {stats['kl']:.4f} lr {stats['lr']:.1e} std {stats['action_std']:.2f} | {hours * 60:6.1f} min",
                flush=True,
            )
        elif it % 10 == 0 and env.mode == "player":
            print(
                f"it {it:6d} | {fps:7.0f} sps | ret {s['ep_return']:7.2f} | len {s['ep_len_s']:5.1f}s | fall {s['fall_rate']:4.2f} "
                f"| v_err {s['v_err']:4.2f} m/s | face {s['face_err']:4.2f} rad "
                f"| cmd_hits/s {s['cmd_hits_s']:4.2f} (un_cmd {s['uncommanded_hits_s']:4.2f}) | up {s['upright']:4.2f} "
                f"| kl {stats['kl']:.4f} lr {stats['lr']:.1e} std {stats['action_std']:.2f} | {hours * 60:6.1f} min",
                flush=True,
            )
        elif it % 10 == 0 and env.mode == "crowd":
            print(
                f"it {it:6d} | {fps:7.0f} sps | ret {s['ep_return']:7.2f} | len {s['ep_len_s']:5.1f}s | fall {s['fall_rate']:4.2f} "
                f"| hits/s {s['hits_per_s']:4.2f} | sw/m {s['switches_per_min']:4.1f} | up {s['upright']:4.2f} "
                f"| kl {stats['kl']:.4f} lr {stats['lr']:.1e} std {stats['action_std']:.2f} | {hours * 60:6.1f} min",
                flush=True,
            )
        elif it % 10 == 0:
            print(
                f"it {it:6d} | {fps:7.0f} sps | ret {s['ep_return']:7.2f} | len {s['ep_len_s']:5.1f}s | fall {s['fall_rate']:4.2f} "
                f"| hits/s {s['hits_per_s']:5.2f} (head {s['head_share']:3.0%}) at {s['hit_speed']:4.1f} m/s, max {s['hit_speed_max']:4.1f} "
                f"| dist {s['distance']:4.2f} | kd/min {s['knockdowns_per_min']:5.2f} | blocks/s {s['blocks_per_s']:4.2f} | daze {s['daze']:4.1f} "
                f"| kl {stats['kl']:.4f} lr {stats['lr']:.1e} std {stats['action_std']:.2f} | {hours * 60:6.1f} min",
                flush=True,
            )
            if env.hetero:
                print(
                    "          "
                    + " | ".join(
                        f"{n}: {s[n + '_hits_per_s']:.2f} hits/s at {s[n + '_hit_speed']:.1f} m/s, down in {s[n + '_falls']:.0%} of endings, "
                        f"{s[n + '_knockdowns_per_min']:.2f} knockdowns/min, {s[n + '_blocks_per_s']:.2f} blocks/s"
                        for n in names
                    ),
                    flush=True,
                )
        if it % 10 == 0:
            with open(status_path, "w", encoding="utf-8") as fh:
                json.dump(
                    {
                        "run": run_name,
                        "mode": env.mode,
                        "fighters": env.names,
                        "iter": it,
                        "hours": hours,
                        "fps": fps,
                        "max_hours": args.max_hours,
                        "updated": time.strftime("%Y-%m-%d %H:%M:%S"),
                        "ppo": stats,
                        "env": s,
                    },
                    fh,
                    indent=2,
                )

        out_of_time = args.max_hours > 0.0 and (time.time() - t_start) >= args.max_hours * 3600.0
        if (it + 1) % args.save_every == 0 or it + 1 == args.iters or out_of_time:
            for k, (name, ppo) in enumerate(zip(names, learners)):
                ck = os.path.join(ck_dir, f"model_{it + 1:06d}{tag(name)}.pt")
                ppo.save(
                    ck,
                    {
                        "iter": it + 1,
                        "mode": env.mode,
                        "fighters": env.names,
                        "fighter": name,
                        "obs_dim": D,
                        "act_dim": A,
                        "action_scale": env.action_scale,
                        "run_name": run_name,
                        "career": career[k],
                        "xml": os.path.abspath(args.xml),
                        **({"judge": judge.state_dict()} if judge is not None else {}),
                        **({"amp": amp_r.disc.state_dict()} if amp_r is not None and k == 0 else {}),
                        **({"world_model": dyna.state_dict()} if dyna is not None and k == 0 else {}),
                        # What the viewer needs to show the policy in the world it was trained in.
                        "env": {
                            "daze": args.daze,
                            "daze_tau": args.daze_tau,
                            "daze_lo": args.daze_lo,
                            "daze_hi": args.daze_hi,
                            "daze_weak": args.daze_weak,
                            "block_w": args.block_w,
                            "speed_limit": env.speed_limit,
                            "fatigue_j": args.fatigue_j,
                            "rules": brain_rules(env, k if env.hetero else 0),
                        },
                    },
                )
                if frozen[k]:
                    # Kept beside its opponent's so the viewer shows the pair that trained; there is no
                    # latest_* for it, so nothing takes it for a newly trained policy.
                    continue
                shutil.copyfile(ck, os.path.join(ck_dir, f"latest{tag(name)}.pt"))
                try:
                    export_onnx(
                        ppo,
                        os.path.join(ck_dir, f"latest{tag(name)}.onnx"),
                        D,
                        fixed_batch=env.mode in ("footwork", "player"),
                    )
                except Exception as e:  # an export problem must never cost the run
                    print(f"[onnx] export failed: {e}", flush=True)
                manifest = dict(env.cfgs[k if env.hetero else 0])
                # The rules this brain was trained under, as the game reads them (speed_limit, fatigue_j, rules_<brain>).
                manifest.update(
                    {
                        "action_scale": env.action_scale,
                        "observation_size": D,
                        **brain_rules(env, k if env.hetero else 0),
                        "trained_by": {"run": run_name, "mode": env.mode, "against": env.names, "iterations": it + 1},
                    }
                )
                with open(os.path.join(ck_dir, f"latest{tag(name)}_policy_config.json"), "w", encoding="utf-8") as fh:
                    json.dump(manifest, fh, indent=2)
            if lg is not None:
                lg.save(ck_dir)
            # Keep one save in ten once they are old; a night of saves is otherwise gigabytes.
            saved = sorted(f for f in os.listdir(ck_dir) if f.startswith("model_"))
            keep_from = sorted({f[6:12] for f in saved})[-6:]
            for f in saved:
                if f[6:12] not in keep_from and int(f[6:12]) % (args.save_every * 10) != 0:
                    os.remove(os.path.join(ck_dir, f))
            print(f"saved iteration {it + 1} to {ck_dir}", flush=True)
        if out_of_time:
            print(f"[max-hours] reached {args.max_hours:g} h at iteration {it + 1}; stopped cleanly", flush=True)
            break

    writer.close()
    for w in career_w:
        if w is not None:
            w.close()
    csv_f.close()


if __name__ == "__main__":
    from tools.runs_hook import recorded  # the training runs grid (benchmark/runs.py)

    with recorded("train_box.py"):
        main()
