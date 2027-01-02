# RL optimisation log

Runs and decisions of the retrofit (plan: `tasks.md`), newest last. Earlier training is in `training/README.md`.

Entries from 2 to 31 October 2026 are in [archive/rl_optimization_log_2026-10.md](archive/rl_optimization_log_2026-10.md).

## 2026-11-01 17:33, carrying-on push v3f (owner: "do all" / "yes")
- `v3m5_sokol` (from v3m4), `v3m5_nick` (from v3m4), `v3m4_kim` (from v3m3): `--handover-share 0.75 --blend-steps 25`, 1 h,
  opponents the newest v3 brains; then `rules_v3f` (blend_steps 25 into their configs); `v3m5_trump` (from v3m_trump, the
  recipe of v3m_trump with `--weights matt=2 grandma=2 grandpa=2` this time). Exams on `logs/book_v3f.json`.
- Name clash: the exams were queued as `exam_v3f_*`, a name already used on 10-30/31, so the runner skipped them as done
  (idle 21:35-21:50); renamed `exam_v3g_*`. Queue job names must be new: check `logs/queue.state.json` first.
- Training ends: Sokol hits 0.77/s, falls 0.14 (0.18 -> 0.12 -> 0.14); Nick 0.89/s, 49% head, falls 0.07 -> 0.15; **Kim
  regressed: 0.26/s, falls 0.26 (v3m3 ended 0.53/s, 0.09)**; Trump 0.11 -> 0.06/s, falls 0.21.
- **Exams v3g (vs v3e this morning):** carrying on got worse for all three it was aimed at.

  | boxer | footing | attack | guard | chin | getting up | carrying on | vs v3e |
  |---|---|---|---|---|---|---|---|
  | Sokol | pass | pass 0.68/s 4.9 m/s | pass | pass | pass 54/60 | FAIL 44/54 (81%) | was 47/54; attack up |
  | Nick | pass | **pass** 0.87/s 4.3 m/s | pass | pass | pass 51/60 | FAIL 29/51 (57%) | was 36/55; attack now passes |
  | Kim | **FAIL 2.11/min** | FAIL 0.30/s | pass | pass | pass 54/60 | FAIL 42/54 | worse: keep v3m3 |
  | Trump (v3m5) | pass | FAIL 0.06/s | pass | pass 0.17/min | FAIL 33/60 | FAIL 26/33 | same; chin steadier |
  | Zombie | pass | pass 0.65/s | pass | pass | FAIL 42/60 | FAIL 35/42 | same brain |
  | Matt | pass | FAIL 0.24/s | pass | pass | FAIL 25/60 | FAIL 22/25 | same brain |
  | Grandpa | pass | FAIL 0.28/s | pass | pass | FAIL 0/60 | - | same brain |
  | Grandma | **FAIL 5.56/min** | FAIL 0.36/s | pass | pass | FAIL 0/60 | - | same brain, harder opponents |

  No boxer passes every line. More get-up starts made better punchers, not better carriers-on; the 0.5 s blend probably
  holds the get-up crouch too long into the bout.
- **Next, queued 23:30 (owner: "do all"):** `rules_v3h` (blend back to 15 for Sokol, Nick, Kim); `exam_v3h_sokol/nick`
  (get-up test only, tonight's brains at 0.3 s: was the blend the cause?); a new reward `--recover-w` (envs/boxing.py: in an
  episode begun from the hand-over bank, 0.2 a step for being up and recover_w x the fall penalty again for a fall in the
  first `--recover-s` 3 s; new CSV column `carry_on`, the share of bank starts up at 3 s, which read ~0.85 for Sokol's
  v3m4 in a smoke test against the exam's 0.87); `v3m6_sokol` (from v3m4), `v3m6_nick` (from v3m5), `v3m5_kim` (from
  v3m3), share 0.5, blend 15, recover-w 1.0, 1 h each; `exam_v3r_*` on `logs/book_v3r.json`.

## 2026-11-02 03:14, recover reward v3r (owner: "do all")
- `exam_v3h_*` (tonight's v3m5 brains, blend back to 0.3 s, get-up test only): Sokol carrying on 46/55 (was 44/54 at 0.5 s),
  Nick 23/47 (was 29/51). The blend length was not the cause.
- Training with `--recover-w 1.0` (share 0.5, blend 15, 1 h): `v3m6_sokol` carry_on 0.80 -> **0.95**, falls 0.11 -> 0.03,
  hits 0.86/s; `v3m6_nick` carry_on 0.89 flat, hits **1.17/s**, falls 0.06; `v3m5_kim` carry_on 0.89, hits 0.26/s, falls 0.22.
- **Exams v3r:**

  | boxer | footing | attack | guard | chin | getting up | carrying on |
  |---|---|---|---|---|---|---|
  | Sokol v3m6 | pass | pass 0.69/s 5.4 m/s | pass 47% | pass | pass 54/60 | FAIL 47/54 (87%) |
  | Nick v3m6 | pass | pass **1.47/s** 4.1 m/s, 43% head | pass 81% | pass | pass 51/60 | FAIL 23/51 (45%) |
  | Kim v3m5 | FAIL 1.78/min | FAIL 0.36/s 2.9 m/s | pass 81% | pass | pass 54/60 | FAIL 41/54 |

- **Training's carry_on (0.95) and the exam's (0.87) disagree.** The exam's get-up test drains the reserve while the get-up
  brain rises; the bank's states (and so training's hand-over starts) carry no reserve and start full. `exam_v2.py
  --getup-no-drain` is the test as the game runs it (Sim/Fighter.cs: get-up from reserve 0.5, nothing drained while rising).
  Run by hand on book_v3r, get-up test only: **Sokol carrying on PASS 53/57 (93%)** (drained: 47/55), getting up 57/60;
  Nick 31/58 no drain (17/47 drained). So under the game's rule Sokol v3m6 passes all six lines; under the exam as it has
  been run (drained) he is 2 short. Nick's gap is something else (the exam's opponent is Grandma, let go at the hand-over).
- Next (owner to choose): promote Sokol v3m6 on the game's rule (parity + gate tests first), or make the bank and training
  start hand-overs with a drained reserve so training matches the stricter exam.

## 2026-11-02 08:00, Sokol promoted on v3; tired hand-over starts (owner: "3")
- **Promoted:** Sokol on models/v3 with `v3f_sokol` (footwork), `v3m6_sokol` (match), `v3u4_sokol` (get-up, exported by
  `export_getup_v2.py` on exam_v3r_sokol). Parity 0 differences after regenerating the stale v3 fingerprints; MjParityTests
  3/3, MjGateTests 24/24. See docs/README.md 2026-11-02.
- **Tired starts:** `--handover-reserve X` (envs/boxing.py): a bank start begins with a reserve of 0 to X. Measured with
  learning off (lr 1e-9), v3m6_sokol v Grandma: carry_on 0.885 fresh, 0.833 with X = 0.5, so the fresh bank starts were
  part of training's 0.95 against the exam's 0.87.
- Queued: `v3m7_sokol` (from v3m6), `v3m7_nick` (from v3m6), `--handover-reserve 0.5 --recover-w 1.0`, share 0.5, blend 15,
  1 h; then `exam_v3t_*` (strict, drained) and `exam_v3tn_*` (get-up test under the game's rule) on `logs/book_v3t.json`.
  v3m7_sokol shared the GPU with Unity's play-mode tests for its first ~15 min (iteration 69 at 08:23).
- **Result (10:35):** tired starts did not move the exam's carrying-on line.

  | | strict (drained) carrying on | game rule (no drain) | attack | other lines |
  |---|---|---|---|---|
  | Sokol v3m7 | 47/54 (87%), same as v3m6 | **50/57 (88%), v3m6 was 53/57** | pass 0.58/s | all pass |
  | Nick v3m7 | 26/52 (50%), was 23/51 | 34/58 (59%), was 31/58 | pass **1.83/s** 5.0 m/s, 49% head | all pass |

  Training: v3m7_sokol carry_on 0.83 -> 0.80 (tired), v3m7_nick 0.91 -> 0.84, hits 1.30/s. Sokol v3m6 stays promoted.
  Nick's carrying on is a separate problem: ~85-90% in training against 50-59% in the exam whatever the start; next is to
  look at what puts him down in the exam's 3 s (it hands over facing Grandma, let go at that moment).

## 2026-11-02 12:15, why Nick falls after the hand-over: he gets up facing away (owner: "continue")
- `tools/carry_diag_v3.py`: the exam's get-up test under the game's rule, each hand-over measured, and each knockdown run
  twice from one seed: the opponent boxing (as the exam) and a ghost held in its guard. Nick v3m7 v Grandma, 38 hand-overs:
  up at 3 s 68% boxing, **53% with a ghost**; the opponent touched him first in 3 of 12 falls. The falls are his own.
  At the hand-over, falls v stayed up: **facing the opponent -0.07 v 0.72** (cosine), speed 0.24 v 0.15 m/s, actions at the
  clip 9% v 4%; reserve, height and tilt the same. Sokol v3m6: 38 of 39 up; the one fall faced away (-0.69) at 2 m/s.
- Cause: training's bank starts faced the other boxer within 0.6 rad (envs/boxing.py `yaw = facing + U(-0.6, 0.6)`); a
  boxer gets up facing wherever it fell. New `--handover-yaw` (default 0.6, as before): the spread for bank starts.
  Learning off, v3m7_nick v Grandma: carry_on **0.915 at 0.6, 0.53 at 3.14** (exam 50% strict, 59% game rule): training
  now shows the exam's failure.
- Queued: `v3m8_nick` (from v3m7, 1.5 h) and `v3m8_sokol` (from v3m6, the promoted one, 1 h), both `--handover-yaw 3.14
  --handover-reserve 0.5 --recover-w 1.0`; then `exam_v3y_*` (strict) and `exam_v3yn_*` (game rule) on `logs/book_v3y.json`.

## 2026-11-02 13:40, squaring up after a get-up, tried in the exam (owner: "yes" to preparing it as an option)
- `tools/exam.py --square-up v3f`: after the get-up, the footwork policy (checkpoints/v3f_NAME) turns the boxer to face its
  opponent on the turn command, as the game's walk-out does (MjBrain.Squaring: within 0.26 rad, under 0.3 m/s, after 0.5 s,
  or 3 s), the opponent held in its guard; then the hand-over as before. Off by default; nothing changed in the game.
- Game rule (no drain), 60 knockdowns: **Nick** (v3m7) 36/58 carried on (was 34/58): 43 squared up and 36 of those carried
  on (**84%**), but **15 of 58 fell while turning** (the footwork policy was taught to turn from a quiet stand, not from a
  get-up). **Sokol** (v3m6) 54/57 (was 53/57). Facing the opponent fixes the hand-over; the turn is the new weak step.
  Not put in the game. The facing lesson (`v3m8_nick`, `--handover-yaw 3.14`) attacks the same problem from the match side.
- **Result (15:46):**

  | | strict carrying on | game rule | attack | other lines |
  |---|---|---|---|---|
  | Nick v3m8 | **39/58 (67%)**, was 26/52 | **49/58 (84%)**, was 34/58 | pass 1.51/s, 54% head | all pass |
  | Sokol v3m8 | 46/54 (85%), v3m6 47/54 | 53/57 (93%), v3m6 53/57 | pass 0.72/s | all pass |

  Training ends: v3m8_nick carry_on (any facing) 0.41 -> 0.58, flat for the last 30 min; v3m8_sokol 0.43 -> 0.49, hits
  0.86 -> 0.68/s. Nick's game-rule carrying on rose 25 points; 4 more of 58 would pass (90%). Nick v3m8 with `--square-up
  v3f`: 36/58, worse (the turn is still where he falls). Sokol v3m8 ties v3m6; v3m6 stays promoted. No promotion.

## 2026-11-02 16:35, Nick promoted on v3 (owner: "import brains and test scene")
- Nick on models/v3 with `v3f_nick` (footwork), `v3m8_nick` (match, the facing lesson), `v3u4_nick` (get-up, exported on
  exam_v3y_nick). Five of six lines; carrying on 84% under the game's rule (49/58), 67% strict. Promoted on the owner's
  word below the 90% mark. Parity 0 differences; MjParityTests 3/3; MjGateTests 24/24 (Nick's and Sokol's three each).
- In the game: Nick v Sokol, **Nick by KO in R2** (102 landed to 100, Sokol down twice, Nick never down). A forced
  knockdown (`down 0`) on Nick: he got up, then went down twice more within 25 s (Sokol credited with one): TKO R1. The
  hand-over is still his weak moment. Free-for-all: no errors.

## 2026-11-02 20:00, overnight: Nick's staying-up lesson, the other six toward v3, a referee check (owner: "yes")
- Game-rule get-up exams (`exam_v3zn_NAME`, `--skip box chin --getup-no-drain`, book_v3y) for the six still on v2:

  | | getting up | carrying on | the strict lines (exam_v3g) |
  |---|---|---|---|
  | Zombie (v3u4/v3m4) | pass 56/60 | pass 51/56 (91%) | footing, attack, guard, chin pass |
  | Trump (v3u4/v3m5) | pass 56/60 | pass 53/56 | attack FAIL 0.06/s |
  | Matt (v3u4/v3m4) | FAIL 31/60 | FAIL 25/31 | attack FAIL 0.24/s |
  | Kim (v3u3/v3m3) | pass 60/60 | FAIL 51/60 (85%) | footing FAIL 2.1/min, attack FAIL 0.30/s |
  | Grandma, Grandpa (v3u4) | FAIL 0/60 | - | attack FAIL |

- **Zombie promoted on v3** (all six lines, on Sokol's standard): `v3f_zombie`, `v3m4_zombie`, `v3u4_zombie` (get-up
  exported on exam_v3zn_zombie). Parity 0 differences; reference 250 steps up; 0% of 25 fall episodes down.
- Queued: `v3m9_nick` (from v3m8, `--recover-w 2.0`, any facing, 2 h) and its exams on `book_v3z`; `v3u5_grandma`,
  `v3u5_grandpa` (2 h), `v3u5_matt` (1.5 h): get-up from v3u4 with the hand fading more slowly (`--fade-above 0.6`, was
  0.45); `v3m6_trump` (from v3m5, 2 h, `--handover-yaw 3.14`; v3m5 ended at 0.06 hits/s, 21% falls, still climbing);
  then `exam_v3wn_*` (game rule) and `exam_v3w_trump` on `book_v3w`. About 10 h.
- Game side: `Bout.refereeCheckSeconds` (2 s). After a get-up the count phase holds on while the referee looks the boxer
  over: the opponent stays held in its guard (`MjBrain`), no punch scores, a fall in that time continues the count. Forced
  knockdowns on Nick v Sokol: once he stayed up for the rest of the round (before: TKO); once he fell twice more after the
  check (TKO R2). It removes the punch at the hand-over, not the falls of his own after it.
- **v3m9_nick result (22:24):** training carry_on 0.59 -> 0.66 (2 h, 942 iterations, hits 1.26/s, falls 0.22 -> 0.19).
  Exam: **game rule getting up 58/60, carrying on 56/58 (97%; v3m8 49/58)**; strict: footing, attack 1.68/s at 4.1 m/s,
  guard 65%, chin, getting up 49/60 pass, carrying on 38/49 (78%; v3m8 39/58 = 67%). **Nick v3m9 passes all six lines on
  Sokol's standard** (the game's get-up rule): candidate to replace v3m8 in the game.
- Correction: match runs train at 14-15k samples/s with or without Unity (v3m5_trump, v3m8_nick, v3m8_sokol all 14-15k);
  the ~60k figure is the footwork env. v3m9_nick was not slowed by the editor.
- **v3m6_trump stopped at ~1.3 h (owner away; unattended call):** reward fell from iteration ~120 on (ep_return 237 ->
  123), falls 0.43 -> 0.72, carry_on 0.25 -> 0.16, hits flat at 0.04-0.06/s. The any-facing get-up starts
  (`--handover-yaw 3.14`) that lifted Nick pulled Trump down; the good early checkpoints were pruned (kept: 450+). Stopped
  with `logs/v3m6_trump.stop`, its exams taken off the queue, book_v3w's Trump back on v3m5; v3m5 stays his best match brain.
- **v3u5_matt (01:12):** training unaided get-up 0.05 -> ~0.30, assist 0.20 -> 0.13 (1.5 h, 2410 iterations). Exam,
  game rule: **getting up 54/60 (was 31/60), carrying on 53/54 (98%)**: both pass. Matt still fails attack (0.24/s strict,
  exam_v3g) on v3m4, so not yet a full six-line pass.
- **v3u5_grandma (03:14):** 2 h, 3357 iterations; training unaided get-up stayed ~0 (peak 0.003), assist 0.36 -> 0.24,
  aided up rate ~0.46. Exam, game rule: getting up **5/60** (was 0/60; mark 60% within 9 s), carrying on 2/5. Fails. The
  slower fade alone does not get her up; her get-up needs another approach (strength/pose, or a different partner start).
- **v3u5_grandpa (05:15):** 2 h, 3302 iterations; training unaided ~0, assist 0.35 -> 0.29, aided up rate 0.35 -> 0.49.
  Exam, game rule: getting up **14/60** (was 0/60), carrying on 9/14. Fails.
- **v3m6_trump, why:** its value_loss climbed from ~150 to over 500,000 in the last 20 minutes (the critic diverged)
  while the reward fell; the any-facing get-up starts made his episodes much shorter and harder to value.
- **Night summary (05:20):** passes all six lines: Nick v3m9 (new), Zombie v3m4/v3u4 (found on the game rule), Sokol
  (in the game). Matt's get-up now passes (v3u5, exported); his attack still fails. Trump, Kim, Grandma, Grandpa stay on
  v2. Exports: `v3u5_matt` get-up ONNX; Grandma/Grandpa not exported (the export gate refused their failing exams).
  Manifest `docs/archive/reports/2026-11-03-overnight-weights.json` (copy of training/logs/overnight_2026-11-03_weights.json);
  report `docs/archive/reports/2026-11-03-overnight.html`. Nothing promoted into Unity unattended.

- **Morning (2026-11-03, Unity open):** Nick promoted with `v3m9_nick` boxing (only `match.onnx` changes; the body and
  get-up are v3u4 as before). `MjParityTests` 3/3, `MjGateTests` 24/24, `StateFlowTests` 2/2. Referee check committed.
  Bouts: Nick beat Zombie by TKO in R1 (67 thrown, 52 landed, 3 knockdowns); 0 errors. **Zombie's v3 move held back:**
  in the game the v3m4 brain hardly punches: 3 thrown against Nick, 2 in three rounds against Sokol, 39 in three rounds
  against Matt, where the v2 brain threw 110-180 against Matt and stopped him. The exam's attack line (0.65/s) does
  not see it; it is a passive brain under pressure, not a parity fault (parity 0 differences). Zombie stays on v2
  until his attack is trained against the strong boxers.

- **Zombie punching lessons (2026-11-03, 12:10-13:28, owner: "ok. you have 60 minutes max", then "another 60 minutes").**
  New exam line `under pressure` (`tools/exam.py`): punches landed a second against the boxer's *hardest* opponent,
  mark 0.25 (the attack line's mean hid Zombie hitting only the weak ones). v3m4 failed it: 0.02/s against Kim.
  `v3m5_zombie` (from v3m4; hit_w 2.2, taken_w 0.7, block_w 0.25, weights nick/sokol/kim/trump=2, 0.6 h): Nick
  0.11 -> 1.5/s in the exam, but value loss rose 10 -> 200 after iteration 150 (the v3m6_trump pattern). `v3m6_zombie`
  (from v3m5 model_000200, weights kim=4 matt=3 sokol=3, `--lr-max 6e-5`, 0.6 h): value loss steady. Exam
  (`exam_v3q_zombie`, rounds 2, game-rule get-up): attack 1.14/s (was 0.71), Kim 1.42, Nick 1.22, Sokol 0.20, Matt 0.02
  (the exam's v3 Matt does not engage: no blocks, no hits either way); getting up 60/60, carrying on 58/60; under
  pressure still FAIL (Matt). **In the game:** against Sokol 92 thrown, 73 landed (was 2/0), against Nick a TKO win in
  R1 (3 knockdowns). Parity 3/3, gate 24/24. **Zombie promoted on v3** (v3f footwork, v3m6 boxing, v3u4 get-up).
  Report: `docs/archive/reports/2026-11-03-zombie-punching.html`.

## 2026-11-03 22:20, overnight 2: the crew's footwork, then punching under pressure

- **Crew bodies** (owner: "use rl training for ringcard girl and referee"): rigs from the stylised figures
  (`glb_to_rig.py` on Assets/Art/Exports/GLB/SK_Referee, SK_RingCardWalker), built the v3 way by the new
  `tools/build_crew.py` (human force, per-joint action, de Leva masses, damping standing, Nick's rules of a living body)
  into `models/crew`, with their own rest pose (`rig_to_mjcf.py` "stance_deg": the referee's arms hanging, the walker's
  right arm up with the card). The walker's thighs were 7 mm inside her torso in every pose: thigh radius 0.0735 -> 0.065.
  Both clear the self-contact check; Unity compiles both with 0 differences from the trainer.
- `crewf1_referee` (from v3f_sokol) and `crewf1_cardwalker` (from v3f_nick): footwork, 1 h each, then footwork_c exams.
- **exam_v3r_all** (rounds 2, new "under pressure" line): 0 of 8 pass. The hardest opponent is Matt for six of them: his
  v3m4 brain lands 0.18/s and keeps away, so nobody lands on him either. Attack fails for Trump (0.03/s), Matt (0.18),
  Kim (0.39), Grandma (0.35), Grandpa (0.22); footing for Kim, Grandma, Grandpa.
- Queued: `v3p1_matt`, `v3p1_trump`, `v3p1_kim` (v3m6_zombie's recipe: hit_w 2.2, taken_w 0.7, block_w 0.25,
  --lr-max 6e-5, 1 h; each boxer's opponents it landed under 0.25/s on drawn 3x), then their exams.
- Not queued: Grandma's and Grandpa's get-up. v3u5 ended with the helping hand stuck at 22-24% and 0% unaided: more of the
  same will not do it; strength (their "age") or getting up off the ropes is the owner's call.
- **23:35** `crewf1_referee` (1600 it, 0.89 h): footing exam in C MuJoCo 3.5.0 passes every line (stand 100%, walk off by
  0.02 m/s with no falls, turn 100%, joints at 0.35 of their speed limit). Promoted into his Unity body (Assets/Crew,
  not a boxer). In the game he walked to his spots but fell: (1) the steering turned him out of mid-stride whenever the
  moving target drifted (never trained: a turn always starts from standing) -> MjCrew.GoTo now stops before it turns, the
  goal moves only when the fight moves it 0.6 m, spots 0.9 m inside the ropes, 0.6 m/s; (2) with his right arm held up over
  the brain at the result he still fell twice in 36 s. RL fix: `envs/footwork.py --gesture SHARE` (new): in that share of
  episodes the right arm is held as the game holds it (the count's stroke once a second, or straight up) and those joints
  do not count against the arms term. Queued `smoke_gesture` (2 iterations) and `crewf2_referee` (from crewf1, gesture
  0.35, 0.75 h) after the walker's exams. Game-side safety net: a referee down is stood back in his corner at the next
  walk-on, intro or break, or after 4 s.
- **00:31** `crewf1_cardwalker` exam passes every line (stand 100%, walk off by 0.008 m/s, no falls, turn 100%, joints 0.48);
  promoted into her Unity body. `smoke_gesture` ran clean (deleted). `crewf2_referee` (gesture 0.35) at iteration 2762:
  falls 0.0%, turns 100%, arms term steady.
- **01:31** `crewf2_referee` (gesture 0.35, to iteration 3000): exam passes every line (stand 100%, walk off 0.009 m/s, no
  falls, turn 100%, joints 0.36); promoted into his Unity body. `v3p1_matt` at 0.83 h: hits 0.02 -> 0.47/s (Kim 1.20,
  Nick 0.86, Trump 0.60, Grandma 0.67, Grandpa 0.31, Sokol 0.17, Zombie 0.03), falls 0.45 -> 0.09, value loss 62 -> 143
  (no runaway).
- **02:31** `v3p1_matt` (1.0 h): exam attack 0.18 -> 0.62/s (fails on speed, 3.8 m/s against 4.0; all body), under
  pressure 0.02/s against Sokol and Zombie. Queued `v3p2_matt` from it (zombie=4 sokol=4 nick=3 trump=3).
  `v3p1_trump` **stopped** at 0.7 h: it resumed v3m5's critic with a value loss of 2.2e5 already; it climbed to 2.5e6,
  falls rose 0.34 -> 0.48 and hits stayed 0.04/s. New `train_gauntlet.py --reset-critic` (a fresh critic over the
  resumed actor, its Adam state dropped); queued `v3p2_trump` with it after Kim.
- **03:31** `v3p1_kim` (1.0 h): its critic ran away like Trump's (value loss 51 -> 1,331 at it 350), hits peaked at 0.27/s
  (it 200) and fell to 0.20, falls 0.22 -> 0.25. Only its 400-460 checkpoints survive the pruning (little between them):
  its exam takes the latest. Queued `v3p2_kim` (from v3m3, --reset-critic, --lr-max 3e-5, fall penalty 18) after
  v3p2_matt: the queue holds work to about 06:50.
- **04:31** `v3p2_trump` (--reset-critic): the fresh critic held (value loss 38 -> 15 through 0.5 h; a late spike to 1.3e4
  in the last minutes), falls 0.57 -> 0.19-0.24, but hits stayed 0.05/s against everyone. Stability was not all of it:
  his reach is the roster's shortest (0.44 m shoulder to wrist, roster.json) and at range_m 0.60 he lands on boxers that
  come to him. Next for him (morning proposal): a closing-distance lesson (press / range in his style), not more of this.
- **05:31** `v3p2_matt` at 0.97 h: hits 0.72/s (Sokol 0.02 -> 0.47, Nick 1.33, Trump 1.11, Kim 1.10), Zombie still 0.04;
  falls 0.09, value loss 6-8 throughout (lr-max 6e-5, no runaway). Queued `v3p3_matt` (from it, zombie=6 sokol=2, 0.75 h)
  after v3p2_kim to keep the GPU busy to about 07:40.
- **06:31 exams** (rounds 2, 60 get-up trials, game rule): `v3p2_matt` **attack passes** (0.66/s at 4.3 m/s; v3m4 0.18 at
  3.0), footing and guard pass, under pressure 0.02/s against Zombie only (Sokol now 0.47 in training). Its get-up lines
  failed because the book still pairs it with v3u4_matt (34/60); v3u5_matt passed 54/60 last night. `v3p1_matt`: attack
  0.62 at 3.8 m/s (fails on speed). `v3p2_trump`: attack 0.05/s, guard now FAIL (21%): kept on v3m5. `v3p1_kim`: attack
  0.42 (0.39 before), footing worse (2.0 falls a minute): kept on v3m3. `v3p2_kim` (fresh critic, lr-max 3e-5): hits 0.12/s
  and its value loss ran away again (1.3e5) near the end: Kim and Trump do not learn to punch from this recipe; their
  problem is elsewhere (Kim's footing, Trump's reach). `v3p3_matt` (Zombie) runs next to about 07:35.
- **07:31** `v3p3_matt` (Zombie 6x, 0.75 h) made him worse (hits 0.48 -> 0.40, Zombie 0.08, value loss to 2.1e3; exam
  attack 0.51 at 3.4 m/s fails): v3p2 stays. **v3p2_matt with v3u5_matt's get-up** (exam_v3p2u5_matt): footing, attack
  (0.66/s at 4.3 m/s), guard, getting up 60/60, carrying on 59/60 all pass; under pressure 0.02/s against Zombie.
- **Night summary:** crew trained and in the game (referee crewf2, walker crewf1, every footwork line passes). Matt passes
  the six original lines (proposed for promotion). Trump and Kim: the Zombie/Matt recipe does not work for them, with or
  without a fresh critic. Report `docs/archive/reports/2026-11-04-overnight.html`, weights `docs/archive/reports/2026-11-04-overnight-weights.json`.
- **2026-11-04 morning (owner: "ok")** Matt promoted on the v3 body: footwork v3f_matt (exam passes; references recorded
  in C MuJoCo 3.5.0: walk, falls 0% of 25, hold), boxing v3p2_matt, get-up v3u5_matt. Parity 0 differences; MjParity 3/3,
  MjGate 24/24, StateFlow 2/2, OneScreen 74/74. Bouts: v Sokol 25 of 30 landed to 1 (decision), v Zombie a stand-off
  (5 and 3 thrown), as the exam's under-pressure line said.
- **Next lessons (owner: "yes"):** `v3c1_trump` closing distance: his style press 0.4 -> 1.2 and range_m 0.60 -> 0.50
  (models/v3/trump_policy_config.json; paid for walking in on the target from outside its range), from v3m5 with a fresh
  critic, lr-max 6e-5, 1 h. `v3f2_kim` footing in the bout: from v3m3, fall penalty 12 -> 30, hit_w 2.2 -> 1.5,
  taken_w 1.0, fresh critic, lr-max 3e-5, 1 h. (Her footwork brain passes its exam; the falls are the boxing brain's.)
- **10:39 exams** (rounds 2, 60 get-up trials): `v3c1_trump` (closing distance): attack 0.11/s at 3.3 m/s (v3p2 0.05; mark
  0.5 at 4.0), guard back to PASS (49% stopped; v3p2 21%), footing, getting up 59/60, carrying on 55/59 pass; under
  pressure 0.00 against Grandma. Better than v3m5/v3p2 but not good enough to promote; kept on file. `v3f2_kim` (fall
  penalty 30): footing still 2.0 falls a minute, attack 0.07/s at 1.4 m/s (v3p1 0.42), carrying on 50/60 FAIL: the lesson
  made her worse; she stays on v3m3. Neither promoted.
- **2026-11-04 afternoon (owner: "promote brains")** Trump moved to the v3 body (MjRetrofit OnV3): footwork v3f_trump
  (exam passes; references recorded in C MuJoCo 3.5.0: walk, falls 0% of 25, hold), boxing v3c1_trump (attack 0.11/s,
  guard, footing, getting up 59/60, carrying on pass), get-up v3u4_trump (exported to ONNX here; it had none). Check:
  0 differences. Kim not promoted: v3f2 is worse than v3m3, and her v3 stack still fails footing (2.0 falls a minute).
- **Kim promoted (owner: "put kim on new brain")** onto the v3 body: footwork v3f_kim (exam passes; references in C
  MuJoCo 3.5.0: walk, falls 0% of 25, hold), boxing v3m3_kim (her best v3 boxing: v3p1 and v3f2 were worse), get-up
  v3u3_kim (exported to ONNX here). Check: 0 differences. Her boxing still fails footing in the exam (about 2 falls a
  minute) and carrying on (49/60). Trump checked: already on his newest brains (v3f, v3c1, v3u4).

## 2026-11-13 10:40, a new PC, and the grandparents toward v3 (owner: "do 1 2 3 4 5 6 7 8 9 12 13 16 17 18 19 20" of the top-20 list)
- **This PC:** a fresh clone on a laptop (i7-10750H, 16 GB, RTX 2060 6 GB). No checkpoints, logs or `.mj350` came with it.
  Trainer Python: `../PoOlympic/training/.venv` (3.11.17, mujoco 3.11.0, mujoco_warp 3.11.0, warp 1.17.0, torch 2.14.0+cu130).
  MuJoCo 3.5.0 for the exams: `uv pip install --python <venv python> --target training/.mj350 mujoco==3.5.0`.
  Speed here: match gauntlet 8.3k samples/s at 2352 rings (the old PC 14-15k), footwork 23-35k (the old PC ~60k).
- **Warm starts:** every shipped brain rebuilt into `checkpoints/onnx/{footwork,match,getup}_NAME.pt` (`tools/onnx_to_pt.py`; the
  grandparents' match brains with `--obs-state`). No v3 run of the old PC is on this disk: the grandparents' v3f/v3u/v3m
  checkpoints are gone, so they start again from their shipped v2 brains rescaled (`checkpoints/v3/*_grandma|grandpa.pt`).
- **Where the roster stands (configs):** Matt, Zombie, Nick, Sokol, Kim, Trump on the v3 body (fatigue 8000, ceiling, no
  obs_state); Grandma and Grandpa on v2 (fatigue 20000, obs_state, Grandma `getup_speed_share` 0.5).
- **Why the grandparents' v3 get-up failed (0/60, then 5/60 and 14/60 after v3u5):** Grandma's v2 lesson of 2026-10-18 (she
  cannot rise under the full speed limit; the game holds it at half while her get-up brain has the body) was never carried to
  v3: no `getup_speed_share` in any models/v3 config, no `--speed-share` in the v3u recipes. Measured today (C MuJoCo 3.5.0,
  game rule, 20 knockdowns, shipped v2 get-up brains rescaled to v3): Grandma 0/20 at share 1, 2/20 at 0.5, 1/20 at 0.25,
  2/20 at 0; Grandpa 0/20 at every share. So the rescale alone does not carry a get-up to v3 either: both need the lesson.
- `tools/set_rules.py --getup-speed-share` (new). **`getup_speed_share` 0.5 set for Grandma and Grandpa in models/v3**
  (15 configs). For Grandpa this is a new rule (on v2 he rises under the full limit, 49/60): the owner's call to keep.
- **Queued** (`logs/queue.json`): `v3f_grandma`, `v3f_grandpa` (footwork from the rescaled brains, 0.5 h each, the staged
  recipe) and their footwork exams; `v3u6_grandma`, `v3u6_grandpa`: get-up from the rescaled brain, Matt's shipped v3 get-up
  frozen as the partner, `--speed-share 0.5 --no-drain --fresh-assist NAME --fade-above 0.6 --lr 3e-5`, std 0.3 (max 0.4),
  1.5 h each; then `exam_v3u6_*` (60 knockdowns, game rule, `logs/book_u6.json`).
- Baseline exam of all eight on models/v3 with the brains on this disk: `logs/exam_base_1113.json` (book_base, rounds 2).

## 2026-11-13 Sprint Update (finished before 14:30)
- **Footwork v3 exams (`models/v3`):**
  - `v3f_grandma` (550 it, 0.5 h): PASS 4/4 (`stand 1.00`, `walk err 0.0121 / falls 0.0`, `turn 0.90`, `elbow_r 0.423`). Archived `pass-v3f-grandma`.
  - `v3f_grandpa` (468 it, 0.5 h): 3/4 (`turn 0.8333` short of `0.90`). Resumed in `v3f2_grandpa` (+0.1 h, to it 565, `--walk-share 0.4 --turn-share 0.4`): PASS 4/4 (`stand 0.9667`, `walk err 0.0180 / falls 0.0`, `turn 0.9667`, `knee_l 0.520`). Archived `pass-v3f2-grandpa`.
- **Get-up & match handover (`models/v3`, `getup_speed_share 0.5`):**
  - `v3u6_grandma` (1753 it, 1.50 h): PASS getting up (`54 of 60`, avg `3.6 s`); `carrying on` `25/54` against un-retuned `match_grandma.pt`. Archived `v3u6-grandma-getup90`. Handover bank `logs/handover_v3_grandma.npz` (800 states) built via updated `tools/make_handover_bank.py --models`.
  - `v3u6_grandpa`: time-boxed stop at it 293 (0.23 h, archived `v3u6-grandpa-it293`, partial `1/60`).
  - `v3m_grandma` (handover + `--blend-steps 15`, 31 it, 0.07 h): too short to reach boxing competence from footwork (`0.00/s` hits, `12.00/m` falls, `3/27` carry-on, `27/30` get-up PASS, `29%` guard PASS). Archived `sprint-v3m-grandma`. Needs full 1 to 2 h run.
- **Trump closing distance (`v3c2_trump`):** Synced `rigs/v3/trump.json` + `trump*_policy_config.json` via `tools/set_rules.py --style` (`range_m=0.48, press=1.5, pace_s=0.45, body=1.0, taken=0.4`) and fixed `exam.py` `action_filter` parity. 43-it probe (`0.07 h`) lifted head share `43% -> 64%`, attack speed `2.3 -> 3.0 m/s`, and pressure `0.00 -> 0.02/s`, with footing regression (`1.33/m`) and carry-on `26/29`; kept shipped `v3c1` (archived `probe-v3c2-trump`).
- **Infra, tooling & smoke checks:**
  - Verified `tools/smoke_realism.py` (`exit 0`, all checks passed) and `F4` multi-body `getup` (`smoke_f4_getup`, 10 it, `bodies=2`, `exit 0`).
  - Added `tools/ffa_exam.py` (3-bout `ffa_base_1113.json`: `7.46` slips/boxer/m, `31.29` hits/boxer/m, `40` KDs, `50%` beat count), `tools/archive_checkpoints.py`, `rig_to_mjcf.py` + `build_v3.py --neck`, and `envs/boxing.py` split (`math3d.py`, `boxing_base.py`, `boxing.py`).
  - Refreshed `Assets/Resources/cpu_elo.json` (`tools/elo.py --models models/v3 --book logs/book_base.json --bouts 2 --workers 3`, 56 bouts, 439 s): Nick 1242, Grandma 1154, Kim 1127, Sokol 1075, Matt 976, Zombie 847, Grandpa 789, Trump 789.
- **Unity, Android, Art:**
  - `PoBox/Assets/Scripts/Runtime/{Audio,UI}` split; `PoBox/Packages/org.mujoco` test cleanup fix; `Tools/run_tests.ps1` `124/125` passed (`FreeForAllTests 0/1`: 3/8 boxers landed vs `>=4`).
  - `Assets/Models/{Grandma,Kim,Sokol}.glb` updated and weight-checked (`SCREENSHOTS/2026-11-13-hands-hair/report.html`).
  - Android APK built (`PoBox/Build/Android/PoBox.apk`, 340,460,565 bytes; 889.27 MB raw packed GLB textures flagged as primary cut); ADB deploy blocked with no device attached.
  - Report: `docs/archive/reports/2026-11-13-sprint.html` with charts in `docs/archive/reports/2026-11-13-sprint-charts/`.
- **Results by 14:30** (queue.log; all exams C MuJoCo 3.5.0):
  - `v3f_grandma` (0.5 h, 550 iterations, 23-35k samples/s): footwork exam passes every line (stand 100%, walk off by 0.01 m/s,
    no falls, turn 90%, joints 0.42 of the limit).
  - `v3f_grandpa` (0.5 h, 468 it): stand 100%, walk passes, **turn 83% FAIL** (mark 90%). `v3f2_grandpa` (from it, 0.1 h,
    `--walk-share 0.4 --turn-share 0.4`): stand 97%, walk passes, turn 97%, joints 0.52: passes.
  - **`v3u6_grandma` (1.5 h, 1753 it, half speed limit while rising): getting up 54 of 60 in 3.6 s: passes** (mark 60% within
    9 s; the old PC's v3u5 without the share: 5/60). Carrying on 25/54 with her rescaled v2 match brain: fails, her match lesson next.
  - `v3u6_grandpa` was stopped by a stop file at 0.23 h (iteration 293): 1/60. Carried on below as `v3u7_grandpa`.
  - Baseline, the brains on this disk on models/v3, rounds 2, 30 knockdowns, game rule (`logs/exam_base_1113.json`): no boxer
    passes "under pressure" (0.00-0.07/s on the hardest opponent, Matt for five of them). Attack: Zombie 0.90/s, Nick 0.93,
    Sokol 0.69 pass; Matt 0.55 at 3.8 m/s (speed), Kim 0.44, Trump 0.11, Grandma 0.16, Grandpa 0.06 fail. Footing fails for
    Kim (3.3 falls/min), Grandma (11.3) and Grandpa (2.7) (the last two on rescaled v2 brains). Head share: Matt 0%, Sokol 0%.
  - Also run in a stretch of this session whose notes were lost (13:45-14:30; the other open session, codematt-4a, confirms it
    did none of it): `v3c2_trump` (0.07 h; attack 0.11/s, footing 1.33 falls/min: no gain) and `v3m_grandma`
    (0.07 h; attack 0.00): neither usable. `Assets/Resources/cpu_elo.json` was also written at 14:29 from 2 bouts a pair with the
    grandparents on their rescaled v2 brains on v3 bodies, which the game does not run: **not a valid ladder; do not commit it**.
    The Elo is re-run (6 bouts a pair) once both grandparents have v3 brains.
- **Queued 14:33 (batch 3):** `v3u7_grandpa` (from v3u6_grandpa's iteration 293, same recipe, 1.5 h) + exam;
  `bank_v3b_grandma` (hand-over bank from v3u6_grandma); `v3m2_grandma` (the staged v3m recipe from her rescaled match brain,
  against the six shipped v3 brains and Grandpa's rescaled one, 2304 rings, `--lr 3e-5 --lr-max 6e-5 --handover-share 0.5
  --handover-yaw 3.14 --recover-w 1.0 --blend-steps 15`, 1.5 h) + full exam on `logs/book_b3m.json`.

## 2026-11-15 18:20, three hours on the grandparents' boxing brains (owner: "training as needed next 3 hours", PoBox)
- **Why:** V1 is the front. Both grandparents now have v3 get-ups that pass (`v3u6_grandma` 54/60, `v3u7_grandpa` 59/60), but
  their boxing brains are the rescaled v2 ones (carrying on 25/54 and 48/59; footing 11.3 and 2.7 falls a minute). Batch 3's
  `v3m2_grandma` was queued on 2026-11-13 but never ran (no checkpoint, not in queue.state).
- **Queued (`logs/queue.json`):** `bank_v3_grandpa` (hand-over bank from `v3u7_grandpa`, 800 states; Grandma's bank from
  `v3u6_grandma` already exists, so `bank_v3b_grandma` was dropped); `v3m2_grandma` (the batch-3 recipe: from her rescaled
  match brain, `--obs-state`, fresh critic, `--lr 3e-5 --lr-max 6e-5`, `--handover-share 0.5 --handover-yaw 3.14 --recover-w 1.0
  --blend-steps 15`, `--fall-penalty 12`, 2304 rings, against the six shipped v3 brains + Grandpa's rescaled one) cut from 1.5 h to
  **1.1 h** to fit both in the window; its exam (30 knockdowns, `logs/book_b3m.json`); `set_rules_grandpa` (blend-steps 15);
  `v3m2_grandpa`, the same recipe against the six + the new `v3m2_grandma`, 1.1 h, and its exam (`logs/book_b3p.json`).
- Machine: RTX 2060 6 GB, Unity closed, no other session on the GPU at 18:20.
- **19:33 `v3m2_grandma` (1.1 h, 554 it, ~7.9k samples/s) exam, 30 knockdowns:** footing 10.67 falls/min FAIL (base 11.3), attack
  0.01/s at 1.1 m/s FAIL, under pressure 0.00 FAIL, guard PASS (46% stopped), chin PASS (0.19/min), getting up 26/30 in 3.7 s PASS,
  carrying on 12/26 FAIL (base 25/54, same 46%). Training: falls 24% -> 86% when hand-over episodes began, best 42% at it 350, back to
  61% at the end; she learned to block (0.03 -> 0.75/s) and stopped punching. **Not promoted.** Reading: the rescaled v2 match brain
  falls over by itself on v3 and 1.1 h does not mend it. Her `v3f_grandma` footwork passes (stand 100%, no falls).
- **Queued 19:35 `v3m3_grandma`** (0.5 h probe, after Grandpa's run): same recipe, warm start from `v3f_grandma/latest.pt` instead,
  no `--obs-state` (her v3 config has none), `--fall-penalty 20`, Grandpa's new `v3m2_grandpa` as the 7th opponent; exam on `logs/book_b3g.json`.
- **20:42 `v3m2_grandpa` (1.1 h, 549 it, ~8k samples/s) exam, 30 knockdowns:** footing **16.0** falls/min FAIL (base 2.7: worse),
  attack 0.01/s at 0.5 m/s FAIL, under pressure 0.00 vs Kim FAIL, guard PASS (57% stopped, 0.14 head shots/s), chin PASS,
  getting up 30/30 in 2.9 s PASS, carrying on 21/30 FAIL (base 48/59). **Not promoted.** Training: falls 9% -> 90% (hand-over
  episodes) -> best 44% at it 250, then back to 82% at the end; return 210 -> 63.
- **Why both v3m2 runs fell apart: the critic diverged.** `value_loss` in both CSVs climbs geometrically from about it 275 while
  the episode return stays bounded: grandma 30 (it 220) -> 148 -> 3.7k -> 32k -> 101k -> 442k -> **1.49M** (it 550); grandpa
  170 (it 250) -> 810 -> 3.4k -> 11k -> 32k -> 96k -> 221k -> **741k** (it 410). Both policies peak at it 250-350 and degrade
  from there. kl stays 0.006-0.009 and lr sits at lr-max 6e-5, so the actor's steps are not the cause. `v3c2_trump` (11-13,
  43 it) was already rising 29 -> 272. Suspect: the time-out / survivor bootstrap in `ppo.py` `_gae` (`rew + gamma*val[t]*timeout`
  feeds V(s_t) into its own target) with a fresh critic, `--handover-share 0.5` (many short bank episodes ending in falls or cuts)
  and `--recover-w 1.0`. **Not fixed tonight (core trainer change; owner's call).** Rule until then: in a gauntlet run with
  `--reset-critic`, watch value_loss; anything over ~10x its it-100 value means stop and keep the last good save.
  Saves on disk only from it 450/500, already past the turn: none are worth examining.
- **20:55 trainer change (owner: "do recommended"):** `ppo.py` `PPOConfig.value_huber` (opt-in Huber critic loss, delta in return
  units; the logged `value_loss` stays the plain MSE so CSVs compare) and `train_gauntlet.py --value-huber`, plus a divergence guard
  on by default: `--vloss-guard 10 --vloss-window 10` stops the run *without saving* once the value loss stays over 10x its baseline
  (median of the run's iterations 50-150), so the last periodic save is the pre-divergence brain. On reading `_gae` again, the
  time-out bootstrap `rew + gamma*V(s_t)*timeout` is the rsl_rl convention (the env auto-resets, so the true terminal state's value is
  not available); bootstrapping from the terminal observation would need `envs/boxing.py` to observe before reset (an extra
  observe a step). Not done: the Huber loss and the guard come first, and the next runs will show whether that is enough.
- **Queued:** `v3m4_grandpa` (the v3m2 recipe + `--value-huber 10 --save-every 25`, against the six shipped v3 brains + Grandma's
  rescaled match brain, 1.1 h) + exam on `logs/book_b4p.json`. Grandma's re-run is decided on the `v3m3_grandma` probe's exam.
- **21:14 `v3m3_grandma` probe (0.5 h, 249 it, from `v3f_grandma`, fall penalty 20, no obs-state) exam:** footing **6.67**
  falls/min (v3m2 10.67), attack 0.00, under pressure 0.00, guard PASS (36%), chin PASS (0.00), getting up 26/30 PASS, carrying on
  13/26. Training falls stayed 74-87% (the hand-over episodes) and value_loss began to climb at it 240 (35 -> 149): the critic
  turn comes at ~250 with or without obs-state and at fall penalty 20, so it is not the recipe's reward terms.

## 2026-11-15 21:15, ten hours overnight (owner: "training as needed for next 10 hours")
- Every gauntlet run from here: `--value-huber 10 --save-every 25`, guard on (default). Queue, about 21:15 -> 02:45:
  `v3m4_grandpa` (1.1 h) + exam; `v3m4_grandma` (resumes `v3m3_grandma` with its critic, 1.1 h) + exam; `v3c3_trump` (V2: the
  v3c2 recipe, which in 0.07 h lifted head share 43 -> 64% and pressure 0 -> 0.02, now 1.5 h; style already range 0.48 / press 1.5)
  + exam; `bank_v3c_kim` (from her shipped v3 get-up) and `v3m4_kim` (V3: from her shipped `v3m3_kim`, fresh critic, lr 1e-4..2e-4,
  hand-over 0.5, recover-w 1, blend 15, 1.5 h) + exam. Note: on 11-01 `v3p2_kim`'s value loss also ran away (1.3e5), so "Kim and
  Trump do not learn from this recipe" may have been the critic too.
- Exam books `logs/book_n4g|n3t|n4k.json`: the grandparents' opponents are their rescaled v3 match brains (the v3m2 brains are broken).
- 02:45 -> ~06:30: follow-ups chosen on these exams; report and commit by ~07:00.
- **22:05 `v3m4_grandpa`** (Huber 10, guard): **the guard stopped it at it 410** (value loss 571 vs baseline 42.5); the save at it 400
  is the brain. The Huber loss put the turn off from ~275 to ~350 but did not remove it. Training: falls 89% -> 45%, carry-on 0.26 ->
  0.52, return 73 -> 250. Exam (30 KDs, `book_b4p`): footing 4.00/min FAIL (old brain 2.7, v3m2 16.0), attack 0.03/s FAIL, under
  pressure 0.00 FAIL, guard PASS 64%, chin PASS, getting up 30/30 in 2.5 s PASS, carrying on 25/30 (83%; old 81%, v3m2 70%) FAIL.
  Best v3 Grandpa match brain so far; not promoted (footing). Queued `v3m5_grandpa`: from its it-400 save with a *fresh critic*
  (restarts the critic's clock), 1.0 h, + exam on `book_n5p`.
- **22:41 `v3m4_grandma`** (resumed `v3m3_grandma` with its 249-it critic, Huber 10): **guard stop at it 274** (value loss 1176 vs
  66.6). Exam (`book_n4g`): footing 6.67 FAIL, attack 0.00 FAIL, guard PASS 43% (0.07 blocks/s), chin PASS, getting up 27/30 in
  4.2 s PASS, carrying on **8/27** FAIL (probe 13/26). No gain; `v3m3_grandma` stays her best v3 match brain. Across five runs the
  critic turns ~250-350 iterations after it was made, whatever the recipe: it is the critic's age, not the lesson. Grandma gets no
  more GPU tonight: her body (strength 0.53, speed 0.75 on v3) may be the limit, which is the owner's call (tasks.md V1).
- **23:00 diagnosis (CPU, while Trump trains):** the observation normaliser is not it (count ~1e9 from the ONNX rebuilds, so it is
  effectively frozen; smallest variance 6e-4, none near zero). The critics are: on the same 4096 random inputs, the diverged ones
  predict V mean -1319 / -2216 (v3m2_grandma it 500 / 554, min -18k) and -4730 (v3m2_grandpa it 549, min -43k), last-layer
  weight norms growing 2.9 -> 3.7; the guarded v3m4_grandpa it 400: mean -31, min -312. Returns are ~+200: the critic runs away
  *downward*. Rewards are bounded, so the suspect is the self-referential `gamma*V(s_t)` added at time-outs and survivor cuts.
  New opt-in `PPOConfig.bootstrap_cuts` / `train_gauntlet.py --no-cut-bootstrap` (such steps valued as terminal). **Test:**
  `v3m5_grandpa` now runs with it (fresh critic, guard on). If its critic stays sane past it ~350, that is the cause.
  Kim's `v3m4_kim` also gets `--no-cut-bootstrap`; `v3c3_trump` (running, bootstrap on) is the control.
- **22:57 `v3c3_trump`** (control, bootstrap on, lr 3e-4..5e-4, gamma 0.995): **guard stop at it 159** (value loss 42,913 vs 493),
  the fastest runaway yet (highest lr and gamma of the night). Training: falls 0 -> 55% -> 31%, hits 0.01 -> 0.11/s, head share
  22 -> 59%. Exam (it 150, `book_n3t`): footing PASS 0.00, attack 0.05/s at 1.4 m/s FAIL (v3c1 0.11 at 3.3), under pressure 0.00,
  guard PASS 50%, chin PASS, getting up 28/30 PASS, carrying on 24/28 FAIL (v3c1 55/59). Not better than the shipped v3c1.
  Queued the clean A/B: **`v3c4_trump` = the same command + `--no-cut-bootstrap`** (1.5 h) + exam on `book_n4t`.
- **00:33 `v3m4_kim` (`--no-cut-bootstrap`, Huber 10, fresh critic, 1.5 h, ran the full 886 iterations):** the critic
  stayed sane for the whole run: value loss 50-60 from iteration 25 to 885, no trend and no guard stop. Every critic
  that bootstrapped at cuts this week blew up between iterations 150 and 410 (v3m2 x2, v3m4_grandma, v3c3_trump, and
  v3p2_kim on 11-01). This is the first strong evidence that the time-out/survivor-cut bootstrap causes the divergence.
  Trump's A/B (`v3c4_trump`) will confirm it on one boxer. Training falls went from 0.44 to 0.20-0.24. Exam (book_n4k)
  against the shipped `v3m3_kim` (exam_base_1113):
  footing 1.33 vs 3.33 falls a minute (better, still FAIL: mark 0.2), attack 0.35/s at 2.9 m/s vs 0.44 at 3.6 (worse),
  under pressure 0.00 vs Zombie (0.02 before), guard 61% vs 72% (PASS both), chin PASS, getting up 30/30 in 1.9 s,
  carrying on 24/30 vs 26/30. Verdict: kept on file, not proposed; she trades punch for footing. The critic result is
  what matters here.
- **01:35 `v3m5_grandpa` (from v3m4_grandpa it 400, fresh critic, `--no-cut-bootstrap`, Huber 10, 1 h, 501 iterations, no guard
  stop):** critic sane again: value loss 47 at iteration 40, settling to 34-37 from iteration 200 to 500. Training falls
  0.62 -> 0.28. Exam (book_n5p) against v3m4_grandpa: footing **1.33** vs 4.00 falls a minute (baseline rescaled v2: 2.7;
  best Grandpa yet, still FAIL), attack 0.01/s at 0.4 m/s (still about nothing), guard 69% vs 64% (0.77 blocks/s), chin
  0.00 legs/min, getting up 29/30 in 3.0 s, carrying on 24/29 vs 25/30. Verdict: the best Grandpa on footing and guard,
  proposed to the owner as a candidate (not promoted). He still does not punch; that is a reward problem, not a critic one.
- **01:40 queued `v3m5_grandma`:** the v3m4_grandma command (from v3m3_grandma, fall penalty 20) plus `--reset-critic`
  (v3m4 kept the critic and had diverged by iteration 274) and `--no-cut-bootstrap`, 1.5 h, exam on book_n5g. Grandma got the
  flag because her two earlier runs were cut short by the divergence before they could show anything.
- **03:08 A/B result, `v3c4_trump` = exactly the `v3c3_trump` command + `--no-cut-bootstrap`:** v3c3 (bootstrap on) value
  loss 391 -> 940 (it 120) -> 42,913 and guard stop at iteration 159. v3c4 (flag) ran the full 1.5 h, 938 iterations, no
  guard stop: value loss 300-550 to iteration 760, then 600-730 to the end. That is a slow rise (about x1.7 over 900
  iterations) as the hit rate grew 0.11 -> 0.19/s and returns with it, not the geometric runaway. **Confirmed: bootstrapping
  V(s_t) at time-outs and survivor cuts makes this critic diverge.** Same result on Kim and Grandpa (3 of 3 runs sane with
  the flag; 6 of 6 recent runs without it diverged). The proper fix is to bootstrap from the true next state (needs
  `envs/boxing.py` to observe before reset); until then `--no-cut-bootstrap` is the safe setting. Making it the default is
  the owner's call. Exam (book_n4t) against shipped v3c1: attack 0.11/s at 2.0 m/s (0.11 at 2.3), footing 1.33 falls a minute
  (FAIL; 0.00), guard 46% (63%), carrying on 24/28 (27/29). Not better as a boxer; kept on file, not proposed.
- **03:10 queued `v3m6_grandpa`** (last training slot, about 04:40-05:45): from v3m5_grandpa (his best footing), the same
  recipe with the flag and a fresh critic, `--hit-w` 1.5 -> 3.0 and `--seek-w` 0.3 -> 0.6, 1 h. Tests whether he starts
  punching now that he stays up. Exam on book_n6p.
- **04:40 `v3m5_grandma` (from v3m3_grandma, fresh critic, `--no-cut-bootstrap`, Huber 10, fall penalty 20, 1.5 h, 761
  iterations, no guard stop):** critic sane (value loss 59 at iteration 50, falling to 24-31 from iteration 250 on; v3m4_grandma
  diverged at 274). That makes it 4 of 4 runs sane with the flag. Training: falls share 0.86 -> 0.43-0.54 (half the episodes start from
  a hand-over), carry_on 0.20 -> 0.39-0.44. Exam (book_n5g) against v3m3_grandma: **footing PASS, 0.00 falls a minute against
  all seven** (6.67 before; the rescaled v2 baseline was 11.3; also 0 dazed falls except 1.33/min against Zombie), guard 29% vs
  36% (PASS), chin PASS, getting up 27/30 in 4.2 s, carrying on 10/27 vs 13/26 (FAIL), attack 0.00 (as before). Verdict:
  Grandma's first footing pass in a bout and her best boxing brain; proposed to the owner as a candidate (not promoted).
  She does not punch at all, and the first seconds after a get-up are her weak spot. Next for her: the punch-reward recipe
  if v3m6_grandpa shows it works.
- **05:42 `v3m6_grandpa` (from v3m5_grandpa, fresh critic, flag, `--hit-w` 3.0, `--seek-w` 0.6, 1 h, 503 iterations, no guard
  stop):** critic sane (value loss 35-47; 5 of 5 runs with the flag). Exam (book_n6p) against v3m5_grandpa: **footing PASS 0.00
  falls a minute** (1.33), guard 66% (PASS), chin PASS, getting up 30/30 in 2.5 s, carrying on 26/30 (24/29), attack 0.01/s
  at 0.8 m/s (unchanged). Verdict: Grandpa's best brain (footing, get-up and carry-on all at their best), proposed as a
  candidate, not promoted. **Doubling the hit reward did not make him punch:** training hits stayed at 0.02-0.04/s the whole
  run. Punch speed is 0.4-0.8 m/s against a mark of 3.0, so the weight is not the limit: with almost no landed hits there is
  nothing for the reward to reinforce. Suspects for the next session: the muscle speed limit and fatigue on the old bodies
  capping fist speed, and the hit counter's minimum speed. Check what fist speed the grandparents' arms can reach at all
  (a scripted max-effort jab in C MuJoCo) before training more for punching. No Grandma punch run queued for that reason.
- **05:45 GPU left idle** for the last 45 minutes: no job worth starting would finish and be examined before 06:30.

## 2026-11-16 10:05, ten more hours (to about 20:00)

- **10:07 `v3m6_grandma` queued and started:** from v3m5_grandma (her footing pass), same recipe with the flag and a fresh
  critic, `--handover-share` 0.5 -> 0.7 and `--recover-w` 1.0 -> 2.0, 1.5 h. Aimed at her weak spot: carrying on 10/27.
  Exam on book_n6g.
- **Why the grandparents don't punch, part 1: it is not the body.** New `tools/fist_speed.py` (C MuJoCo 3.5.0, pelvis held,
  speed-limit damping on, right arm at every full-effort combination for 0.4 s, `logs/fist_speed.json`): peak glove speed
  Matt 13.9, Kim 12.6, Trump 12.2, **Grandma 9.0, Grandpa 9.0 m/s**. Their arms have half the force and 3/4 the speed
  limits, but they can still reach three times the 3.0 m/s mark (a hit counts above 1 m/s).
- **Part 2: the recipe.** Their match recipe carries `--arms-w 0.01` (a pull of the shoulders and elbows to the guard) and
  `--slow-v 4.0` (a punch slower than 4 m/s pays (v/4)^2: a first clumsy 1.5 m/s punch earns 14%). Kim's recipe, which
  punches, has neither. Hypothesis: together they leave no gradient towards punching for a weak, slow arm.
- **10:20 queued `v3m7_grandpa`:** from v3m6_grandpa (footing pass), same recipe without `--arms-w` and `--slow-v`, `--hit-w`
  2.0, flag, fresh critic, 1.5 h. Exam on book_n7p.

## 2026-11-16 15:35, Timmy, the ninth boxer: v3 body and the first queue (owner: "add timmy ... train and give unique fighting style")
- Mesh: the owner's `TIMMY_unity_rigged.fbx` (AccuRig). Staged in `BLENDER/2026-11-16_timmy/stage.py`: its four clips
  posed it into spikes (imported without them); in Blender the mesh did not sit on its skeleton (stood up while the bones
  lay along -Y, and lower), so it was moved onto them by a similarity fit of each bone's centre to the weighted centre of
  the vertices it drives (6 bones, residual 0.74 -> 0.034 m); legs straightened from 27 degrees apart; 1.76 m. A test pose
  deforms cleanly. `Assets/Models/Timmy.glb`.
- Body: `build_roster.py --only timmy` (73.1 kg, pelvis 0.877 m, no self-contact in 25 poses after one trunk slimming),
  `build_v3.py --only timmy` (head 0.113 m from a half-width of 0.119, ankle -42/208 N m).
- Style, persona **infighter** ("body-snatcher"), the roster's gap: range_m 0.56 (the shortest), body 2.0, head 0.7,
  hand_l 1.3, power 1.5, pace 0.45, press 0.8, crowd 0, taken 0.7, counter 1.2, energy 0.9.
- Warm starts: Sokol's shipped v3 brains (the nearest build, 1.83 m 83 kg), his per-joint action scale written into the
  ONNX checkpoints and rescaled onto Timmy (`tools/warm_from_boxer.py`; ratio 0.991-1.000, targets moved under 2e-6 rad).
- Queue `logs/queue_timmy.json` (its own state; the 58-job `logs/queue.json` of another session left alone; its runner had
  died after starting v3m6_grandma at 10:07): v3f_timmy (footwork, 0.5 h) + exam, v3u_timmy (get-up against a frozen Matt,
  1 h, done at 0.85) + hand-over bank, v3m_timmy (gauntlet against the eight shipped match brains, 1.5 h, the newest
  recipe's terms) + exam on `logs/book_v3_timmy.json`. About 3.5 h of GPU.

## 2026-11-16 15:50, Soldat, the tenth boxer, queued behind Timmy (owner: "also import soldat. rig him with blender / train him")
- Mesh: `soldat_unity.fbx`, one mesh with no skeleton and no weights (A-pose). Rigged in `BLENDER/2026-11-16_soldat/rig.py`:
  joints found from the mesh (leg and arm slices, the fingertip, the deltoid's edge), Mixamo names, Blender heat weights
  (0 vertices left bare), 1.84 m. Two corrections from the build's own check: the crotch detector found 0.34 of height
  (trouser legs touching), so hip and knee are set by proportion (0.48, 0.285); and the pelvis joint level with the hips
  made the trunk slim 8 times (to 58% of the body) to clear the thighs: the pelvis joint 0.015 and the spine root 0.075
  above the hips, as every other rig has them, and it builds with no slimming (trunk 0.128 m, 90%). Test pose clean.
- Style, persona **marksman** ("the sniper"): hand_r 1.6 (no one else is paid for the rear hand), range_m 0.84, head 1.7,
  body 0.6, power 1.4, pace 0.6, counter 1.3, crowd 0.4; Grandpa's lesson kept (taken 1.0, press 0.3).
- Warm starts: Matt's shipped v3 brains (1.86 m 85 kg; ratios 1.000-1.032). Jobs v3f/v3u/v3m_soldat + exams appended to
  `logs/queue_timmy.json`; his gauntlet includes Timmy's new match brain.
- Also today: the phone-layout tests' free-for-alls were being rated (FreeForAll.rated, new today) and moved the owner's
  ladder by up to 700 points; the tests now switch rating off and the ratings were put back.
- 18:07 (owner: "continue training for next 3 hours"): v3m_soldat cut to 1.0 h so Soldat's whole set ends about 21:15;
  Timmy's game brain is v3m_timmy at about iteration 460 (17:59), promoted uncommitted; Soldat runs Matt's until his own.
- 18:39 **exam_v3m_timmy** (iteration 654, 1.5 h): footing, guard (41%), chin pass; attack 0.46/s at 5.6 m/s (mark 0.5,
  1% to the head: the body-snatcher's style), under pressure 0.04/s v Matt, getting up 41/60, carrying on 17/41 fail.
  Promoted into Assets (uncommitted) in place of the 17:59 snapshot. Soldat's queue started 18:39.

### 2026-11-16 20:00 — round 2 for Timmy and Soldat queued (owner: "training for another 10 hours")
Appended to `training/logs/queue_timmy.json` after Soldat's first set (ends ~21:00), about 8 h, finishing ~05:00:
- `v3u2_timmy` get-up top-up from v3u_timmy (1.5 h, done-when 0.9): his exam got up only 68%. Then `bank_v3b_timmy`.
- `v3m2_timmy` match from v3m_timmy (2 h, new hand-over bank, Soldat added to the gauntlet), `exam_v3m2_timmy` (`book_v3b_timmy.json`).
- `v3u2_soldat` (1 h), `bank_v3b_soldat`, `v3m2_soldat` from v3m_soldat (2.5 h, faces v3m2_timmy), `exam_v3m2_soldat`.
Nothing is promoted automatically; promote after comparing the exams against round 1.

### 2026-11-17 — round 2 results, promoted
Exam (exam_v2, 60 trials, 12 rounds), round 1 -> round 2:
- **Timmy 3/7 -> 6/7.** Attack 0.46 -> 0.54/s (pass), getting up 41/60 -> 60/60 in 2.2 s, carrying on 17/41 -> 57/60, chin worst 0.44 -> 0.
  Still failing: under pressure, 0.02/s against Matt (mark 0.25).
- **Soldat 3/7 -> 5/7.** Getting up 31/60 -> 57/60, carrying on 22/31 -> 55/57, guard 34% -> 59%, now 38% to the head (his marksman style).
  Still failing: attack 0.10/s at 2.0 m/s (marks 0.5, 4.0), under pressure 0 against Zombie.
- Promoted (uncommitted): `PromoteBoxing` timmy v3m2/v3u2, soldat v3m2/v3u2 (get-up ONNX via `tools/export_getup_v2.py`), and Soldat's own
  footwork `Promote("soldat","v3f_soldat")` (stand 100%, walk pass, turn 83% vs mark 90%) replacing Matt's.
- Timmy and Soldat were missing from `Testbed.unity`'s roster ("the model has no a_root" in MjGateTests); added. MjGateTests 30/30.

### 2026-11-22 — trainer speed: each env step as one CUDA graph (owner: "do 1 2 3 4")
The benchmark (`benchmark.ps1 -Run`, RTX 2060 laptop) said "CPU-bound": GPU 69% busy, the trainer's one Python thread at 98%
of a core. The profile: ~8,700 kernel launches per rollout step (~1,250 per opponent env: the reward, reset and observation
in torch), ~18 us of CPU each. The warp physics was already a graph; the torch around it was not.
- Removed the step's GPU->CPU syncs (`Normal(validate_args=False)`, `obs_state_any`, `blend_n`, `b_torso_i`, `index_fill_`),
  which a graph cannot hold. Alone they changed nothing (296 -> 296 ms).
- `envs/step_graph.py` (`StepGraph`) captures a whole `env.step` (warp physics + torch) as one CUDA graph, pinning the
  attributes the step rebinds; `train_gauntlet.py` uses it unless `--no-step-graph`. From the same state a replay matches the
  eager step to float noise (`tests/test_step_graph.py`); the MuJoCo Warp solver itself is not bit-deterministic run to run.
- **Benchmark 296 -> 216 ms/step, 15.5k -> 21.2k env steps/s (1.37x).** GPU 97% busy, Python thread 17%, verdict now "at power
  limit" only. Legion Performance mode, Windows "Best performance" and the 85 W GPU limit alone: no change (CPU-bound then).
- Other trainers (`train_box.py`, `train_getup.py`, ...) still step eagerly; the same wrapper should fit them.

## 2026-11-23 00:10, training as needed, open-ended (owner: "search for what needs training and train indefinitely as needed")
- PC: RTX 5070 Ti Laptop (12 GB). No checkpoints on disk: the ten shipped brains rebuilt with `tools/onnx_to_pt.py` into
  `Training/checkpoints/shipped/` (`match_` with obs_state as trained, `match0_` as the game feeds it, `getup_`, `policy_`).
  Note: `uv run --group train` re-syncs torch to the CPU build; use `uv run --no-sync` after installing the CUDA build.
- **Baseline exam (exam_v2, models/v3, `--getup-no-drain`, all ten, `logs/exams/base_{game,state}_*.json`), game feed:**
  Matt 4/7, Zombie 5/7, Nick 4/7, Trump 3/7, Grandma 3/7, Grandpa 3/7, Kim 3/7, Sokol 4/7, Timmy 4/7, Soldat 4/7.
  Footing collapsed for the old roster **against Timmy and Soldat** (never in their gauntlets): Trump v Soldat 8.7 own +
  19.3 hit falls a minute, Grandma v Timmy 12.3, Grandpa v Timmy 7.7, Kim v Timmy 3.0. Under pressure: 0 of 10.
- **obs_state gap:** every v3 promotion (11-02 to 11-13) dropped `"obs_state": true` from the boxer configs while the v3
  recipe trains with `--obs-state`, so the game feeds zeros (MjBoxer.cs line 538). Measured: state fed vs zeros differs
  within exam noise (e.g. Matt attack 0.48 v 0.33/s, Sokol 5/7 v 4/7, Trump 3/7 both). Not fixed; owner's call.
- **Timmy/Soldat rules gap, fixed:** their configs (models/v3 and the game's copy) had no `speed_limit`, `fatigue_j`,
  `hit_push`, `stagger_v`, `hurt_full`, `body_drain`: trained under default rules + the recipe's punch rules, the game ran
  them with no speed damping, no fatigue and no hit push. Written in (Matt's values, fatigue 20000 J = DEFAULT_FATIGUE_J).
  MjParityTests / MjGateTests still to run in Unity for the two.
- **Round v4 queued** (`logs/make_queue_v4.py`): a gauntlet against all nine others (Timmy and Soldat weighted up),
  `--reset-critic --no-cut-bootstrap --value-huber 10`, 1.25 h each, then the exam: Trump, Grandpa, Grandma, Kim.
- **00:28 `v4m_trump` faulted** (CUDA 719, "unspecified launch failure", GPU at 82-86 C: the laptop driver fault of
  2026-10-02) at iteration 130, save at 125. `tools/train_resilient.py --gauntlet` now wraps every queued run (restart from
  the last save; it now also drops `--reset-critic` on a restart, which would otherwise throw away the critic each time).
  Lengths are given as `--more-iters` (about 9.6 iterations a minute; 700 = about 1.2 h), `--max-hours 0`.
  Trump carries on as `v4m2_trump` from the save at 130, critic kept.
- 00:35 and 00:53: two more faults (`v4m2_trump`), each logged by Windows as nvlddmkm event 13 then 153 (the driver resets
  the GPU, which also drives the display). Three faults in 40 min at 4608 rings, 78-86 C. Queue rebuilt at **3072 rings**;
  Trump carries on as `v4m3_trump` from v4m2's save (about 250 iterations in all so far), 450 more.
- **01:45 `v4m3_trump` done** (about 450 iterations from shipped, 3072 rings; two more faults at 01:39/01:41, picked up by
  the wrapper). Exam (`logs/exams/v4m3_trump.json`) v shipped: **footing 2.33 v 8.67 falls a minute** (v Soldat 2.33,
  was 8.67 own + 19.3 from hits), attack 0.14/s at 1.8 m/s (0.16 at 2.9), guard 47% pass, chin pass, getting up 29/30,
  carrying on 25/29 (23/28), under pressure 0.00. Still 3/7; footing is the gain. Not promoted. Queued `v4m4_trump` (about
  700 more from it) after Kim. Exams now run beside the queue (CPU), not as queue jobs that leave the GPU idle 20 min.
  (A change to `train_resilient.py`'s iteration count was made and taken back: train_gauntlet.py starts a new run name at
  iteration 0 whatever save it resumes, so the wrapper's total-from-0 count was right.) Restarts now wait 180 s to cool.
- **03:05 `v4m_grandpa` done** (700 iterations from shipped, 3072 rings, three faults picked up by the wrapper). Exam v
  shipped: **footing PASS 0.00 falls a minute (7.67; v Timmy 7.67 own + 8.67 hit before)**, guard 26% pass, chin pass (worst
  2.00 legs/min v Nick), getting up 29/30 in 2.8 s, carrying on 22/29 (22/29), attack 0.04/s (0.06), under pressure 0.00.
  **4/7, was 3/7, no line worse: a candidate for the game** (not promoted; promotion needs the editor: PromoteBoxing +
  MjParityTests/MjGateTests). Still no punch: the old note (11-16) stands, it is the recipe, not the arm.
- **04:28 `v4m_grandma` done** (700 iterations, two faults). Exam v shipped: footing 4.00 v 12.33 falls a minute (v Kim,
  Soldat, Trump now 0; left: Timmy 4.00, Nick 3.00), attack 0.00, guard 46% pass, chin pass, getting up 26/30 in 4.0 s,
  carrying on 8/26 (10/26). 3/7 as before; not a candidate. Queued `v4m2_grandma` from it (critic kept, 700 more, weights
  timmy=4 nick=3 zombie=2 trump=2) after v4m4_trump.
- **05:50 `v4m_kim` done** (700 iterations). Exam v shipped: footing 2.00 v 3.00 (v Timmy 0.67 v 3.00, v Sokol 2.00 v
  1.67), but **attack 0.12/s v 0.41/s** (v Nick 0.20 v 1.98), carrying on 24/30 (25/30). Worse as a boxer: shipped Kim
  stays; the gauntlet trades her punch for footing (as v3m4_kim did on 11-15). Not repeated.
- Queued `v4m_soldat` after v4m2_grandma: Soldat's attack (0.10/s) with `--hit-w 2.0 --seek-w 0.3`, weights zombie, sokol,
  matt = 2 (his hardest), fresh critic, 700 iterations.
- **07:09 `v4m4_trump` done** (700 more from v4m3, no faults). Exam: footing 1.00 falls a minute (v4m3 2.33, shipped 8.67;
  all v Soldat), attack 0.10/s at 1.6 m/s (0.14, 0.16), carrying on **18/30** (25/29, 23/28), guard 48%, chin, getting up
  30/30. Mixed: every round makes him more defensive and slower-handed. **Of the Trump brains, `v4m3_trump` is the
  better candidate** (footing 2.33, carrying on 25/29); still 3/7, not proposed. No more Trump gauntlets on this recipe:
  his punch (shortest reach, 0.44 m) needs a different lesson.
- 07:30 hand-over banks `logs/handover_v4_{grandpa,grandma,trump,nick,sokol,kim}.npz` (make_handover_v2, models/v3, the
  shipped get-up brains, 1500 states each). Queued carry-on runs `v4r_*` (11-02 recipe: `--handover-share 0.5
  --blend-steps 15 --recover-w 1.0 --handover-reserve 0.5`, 500 iterations; all four configs already blend 15):
  Grandpa from v4m_grandpa (critic kept), Sokol and Nick from shipped (fresh critic), Trump from v4m3_trump.
- **08:52 `v4m2_grandma` done** (700 more from v4m_grandma, five faults). Exam: footing 3.00 (v Timmy 0, v Nick 3.00),
  **guard FAIL 23%** (46%), carrying on 14/26 (8/26; shipped 10/26), attack 0.00, chin and getting up pass. 2/7: not a
  candidate. Grandma's gauntlets stop here: footing moves, nothing else, and never a punch (tasks.md V1: her body,
  strength 0.53 / speed 0.75, is the owner's call). Faults are getting closer together (five in 1.7 h, 77-86 C).
- **09:26 `v4m_soldat` stopped at iteration 250** (of 700): training hits 0.00-0.03/s at 0.6-1.5 m/s from the first
  iteration on; `--hit-w 2.0 --seek-w 0.3` gives nothing to reinforce when he almost never lands (Grandpa's lesson of
  11-16 again). Soldat's punch needs a different lesson (a scripted punch to imitate, or a reward for fist speed
  towards the target before contact), not more hit weight. Carry-on runs `v4r_*` started at 09:26 with Grandpa.
- **10:00 Grandpa promoted into Assets (uncommitted, tests pending):** `v4m_grandpa` exported to ONNX (same 1x103 input,
  `actions`/`value` outputs as shipped), rebuilt to a checkpoint with obs_state off and examined as the game feeds it
  (`logs/exams/promote_grandpa_game.json`): footing PASS 0.00, guard 52%, chin, getting up 29/30, carrying on 22/29, attack
  0.03/s: 4/7, as in training. Copied over `Assets/_Project/RL_Models/Grandpa/match.onnx` (.meta kept, so the prefab's
  reference holds; the shipped file is kept outside the repo). **MjParityTests / MjGateTests not run:** Unity on this PC
  stops at "No valid Unity Editor license found" (editor and batchmode alike) until the license is activated in Unity Hub.
- 10:40 (owner: "finish up in 5 mins"): Unity licensed (Personal) and opened; `Assets/_Project/Core/Scripts/Editor/DevBridge.cs`
  (a file-polled command bridge in place of the missing Unity CLI) compiled with 0 warnings; its first capture script did not
  run (a line-count bug, fixed). Editor closed; ProjectSettings churn (a Sentis WebGL define) reverted. Not done: the capture
  report and MjParityTests/MjGateTests for Grandpa's promoted brain. Queue resumed: v4r_sokol, v4r_nick, v4r_trump.

## 2026-11-24, nine hours as needed (owner: "search for what needs training and train 9 hours as needed")

- **Last night's carry-on exams** (`logs/exams/v4r_*`, run but not logged), each against the shipped brain:
  **Nick `v4r` is better on every line**: footing PASS 0.00 (0.67), attack 1.34/s (0.97), guard 67% (46%), chin worst
  1.00 (3.00), getting up 29/30 in 1.7 s, carrying on 24/29 (24/29): 5/7 (4/7), a candidate for the game.
  **Trump `v4r`**: footing 0.33 (8.67; mark 0.2), carrying on 25/28 (23/28; mark 90%), guard 69%, attack 0.18/s
  (0.16): 3/7 but close on two lines, better than v4m3_trump on all. Sokol `v4r2`: attack 0.28 (0.40), carrying on
  22/28 (25/28), worse. Grandpa `v4r` v the promoted v4m_grandpa: footing 2.00 (0.00), guard 71% (52%), worse.
- Every boxer lands 0.00/s on Matt and takes nothing from him (his shipped match brain keeps away): "under pressure"
  fails against him for most of the roster. Not a training target today; noted.
- **Queue (`logs/make_queue_v4r.py`, ~9 h)**: the carry-on recipe where footing is the main fail: Zombie (1.33),
  Timmy and Soldat (0.33 each), fresh critic from shipped (new banks `logs/handover_v4_{zombie,timmy,soldat}.npz`);
  Trump and Nick carry on from their v4r saves (critic kept); Kim from shipped with `--hit-w 2.0` (v4m_kim lost
  her punch at 1.5); then second rounds for Zombie, Trump and Nick. 500 iterations each (~55 min at 3072 rings).
  Exams run beside it (`logs/exam_watch.py`).
- **23:44 `v4r_zombie` done** (500 iterations, fresh critic). Exam v shipped: **footing PASS 0.00 (1.33)**, attack 0.50/s
  FAIL (0.79 pass), guard 47% (72%), chin, getting up 26/30, carrying on 24/26: 5/7 as before, footing traded for punch.
  `v4r2_zombie` (queued) now carries on with `--hit-w 2.0` to win the punch back.
- **00:17 `v4r2_trump` done** (500 more from v4r_trump, critic kept). Exam: **footing PASS 0.00** (v4r 0.33, shipped 8.67),
  **carrying on PASS 27/28** (25/28, 23/28), guard 70%, chin, getting up 28/30; attack 0.13/s at 1.8 m/s (0.18, 0.16).
  **5/7, shipped 3/7: a candidate for the game** (not promoted: needs the editor, PromoteBoxing + MjParity/MjGate).
  His punch is still the open line (tasks.md V2).
- **00:48 `v4r2_nick` done** (500 more from v4r_nick, critic kept; ~31 min, the trainer now runs 13-23k sps). Exam:
  footing PASS 0.00, attack PASS 1.87/s (v4r 1.34, shipped 0.97), **under pressure PASS 0.77/s v Grandma, his hardest**
  (the first pass of that line on v3), guard 70%, chin worst 0.00 (3.00 shipped), getting up 28/30 in 1.7 s; carrying
  on 23/28 FAIL (24/29). **6/7, shipped 4/7: the best boxer brain on record; a candidate for the game.**
- **01:15 `v4r_timmy` done** (500 from shipped, fresh critic). Exam v shipped: footing 0.33 (0.33), attack 0.46/s (0.43),
  guard 52% (35%), chin worst 0.33 (0.00), getting up 29/30, carrying on 28/29 (27/30): 4/7 as before, small gains, near
  the mark on footing and attack. A second round goes on the queue's tail.
- **01:41 `v4r_soldat` done** (500 from shipped, fresh critic). Exam: footing PASS 0.00 (0.33), carrying on 25/26, guard
  33%, chin, getting up 26/30, but **attack 0.00/s at 0.3 m/s (0.10)**: 5/7 on paper because he stopped punching. Not a
  candidate; `v4r2_soldat` taken off the queue (it would build on a boxer who does not throw). His punch needs the
  different lesson of 11-23 (a punch to imitate, or fist speed towards the target), not this recipe.
- **02:07 `v4r_kim` done** (500 from shipped, fresh critic, `--hit-w 2.0`). Exam v shipped: footing 1.67 (3.00), but
  **attack 0.17/s (0.41)**, carrying on 25/29 (25/30), guard 65%, chin, getting up 29/30: 2/7 v 3/7. Third time (v3m4_kim
  11-15, v4m_kim 11-23, now) the gauntlet trades her punch for footing, more hit weight or not. `v4r2_kim` taken off;
  shipped Kim stays. Her footing needs a lesson that does not cost the punch.
- **02:33 `v4r2_zombie` done** (500 more from v4r_zombie, `--hit-w 2.0`). Exam: footing PASS 0.00, **attack PASS 0.79/s**
  (v4r 0.50, shipped 0.79: the punch is back), guard 48%, chin, getting up 28/30; carrying on 23/28 FAIL (v4r 24/26,
  shipped 29/30). 5/7 like shipped, now trading carrying on for footing. `v4r3_zombie` (queued) carries on.
- **02:59 `v4r3_trump` done** (500 more from v4r2_trump). Exam: footing 1.33 FAIL, attack 0.09/s, carrying on 26/29 FAIL,
  guard 75%: 3/7, worse than v4r2_trump (5/7). **`v4r2_trump` stays his best**; no more Trump rounds on this recipe.
- 03:10 queue extended (runs take ~27 min): `v4r_matt` (attack 0.33, nobody lands on him; new bank
  `logs/handover_v4_matt.npz`) and `v4r3_sokol` from shipped at `--hit-w 2.0` (what gave Zombie his punch back), then
  a second round of each.
- **03:20 `v4r3_nick` done** (400 more from v4r2_nick). Exam: 6/7 again: footing 0.00, attack 1.97/s, under pressure 0.64/s
  (v Sokol), guard 68%, chin, getting up 30/30; carrying on 23/30 FAIL (v4r2 23/28). Level with v4r2_nick: carrying on
  sits at 23-24 of ~29 over three rounds; the recipe does not move it for Nick. Either is the candidate (v4r2_nick first,
  fewer head shots taken: 0.25 v 0.30). No more Nick rounds.
- **03:45 `v4r2_timmy` done** (500 more from v4r_timmy). Exam: **attack PASS 0.66/s** (v4r 0.46, shipped 0.43), getting up
  30/30, carrying on 27/30, guard 47%, chin; footing 1.33 FAIL (0.33, 0.33). 5/7 v shipped 4/7, but his footing got
  worse while his punch came: a candidate only if 1.33 falls a minute is acceptable (worst v one opponent).
- **04:12 `v4r3_zombie` done** (500 more from v4r2_zombie, `--hit-w 2.0`). Exam: **footing PASS 0.00** (shipped 1.33),
  attack PASS 0.84/s (0.79), **carrying on PASS 28/29** (v4r2 23/28), guard 49%, chin, getting up 29/30; under pressure
  0.00 v Soldat FAIL. **6/7, shipped 5/7: a candidate for the game.**
- **04:38 `v4r_matt` done** (500 from shipped, fresh critic, `--hit-w 2.0`). Exam v shipped: attack 0.48/s (0.33; mark
  0.5), but **footing 1.33 FAIL (0.00)**, getting up 23/30 FAIL (his get-up brain, unchanged), carrying on 23/23, guard,
  chin: 3/7 v 4/7. Matt and Zombie still land nothing on each other. `v4r2_matt` (queued) gets one round to bring the
  footing back, as Zombie's second round brought his punch back.
- 04:50 queue extended: `v4r4_zombie` (one more on the 6/7 brain) and `v4r3_timmy` (`--fall-penalty 16` for his footing).
- **05:03 `v4r3_sokol` done** (500 from shipped, fresh critic, `--hit-w 2.0`). Exam v shipped: footing 0.33 FAIL (0.00),
  attack 0.26/s (0.40), guard 11% (27%), carrying on 24/27: 3/7 v 4/7. Sokol on this recipe twice now, worse both times:
  shipped Sokol stays. `v4r4_sokol` off; in its place `v4r4_nick` from v4r2_nick with `--handover-share 0.7
  --recover-w 2.0` for his one failing line.
- **05:29 `v4r2_matt` done** (500 more from v4r_matt). Exam: **footing PASS 0.00 again**, attack 0.42/s (shipped 0.33,
  mark 0.5), guard 56% (33%), chin, carrying on 22/23; getting up 23/30 FAIL (get-up brain, untouched). 4/7 like
  shipped but a better boxer; still nothing either way v Zombie. `v4r3_matt` queued for the punch.
- **05:55 `v4r4_zombie` done** (500 more from v4r3_zombie). Exam: footing 0.00, attack 0.80/s, guard 43%, getting up
  29/30, carrying on 25/29 FAIL: 5/7, below v4r3_zombie. **`v4r3_zombie` stays his best.** Last job queued: `v4r4_matt`
  (400 more from v4r3_matt) to fill to the ninth hour.
- **06:20 `v4r3_timmy` done** (500 more from v4r2_timmy, `--fall-penalty 16`). Exam: **footing PASS 0.00** (v4r2 1.33,
  shipped 0.33), **attack PASS 0.65/s** (shipped 0.43), guard 38%, chin, getting up 30/30, carrying on 27/30; under
  pressure 0.00 v Grandma. **6/7, shipped 4/7: a candidate for the game.** The higher fall penalty brought the footing
  back without costing the punch.
- **06:45 `v4r4_nick` done** (500 from v4r2_nick, `--handover-share 0.7 --recover-w 2.0`). Exam: 6/7, carrying on 22/29
  FAIL (v4r2 23/28): weighting the hand-over up did not move it. Nick's carrying on is not this recipe's to fix; the
  misses are worth reading in the viewer (what happens in the 3 s after the get-up brain hands over).
  `v4r2_nick` stays his candidate.
- **07:11 `v4r3_matt` done** (500 more from v4r2_matt). Exam: footing 0.00, **attack 0.49/s** (mark 0.5; shipped 0.33),
  guard 33%, chin, carrying on 22/23; getting up 23/30 FAIL (get-up brain). 4/7, one hundredth short on attack.
- **07:32 `v4r4_matt` done** (400 more from v4r3_matt). Exam: attack 0.39/s, carrying on 21/23: below v4r3_matt, which
  stays his best (4/7, attack 0.49).
- **Close, 07:45.** 19 runs in 8.6 h. Candidates for the game (none promoted; promotion needs the editor, then
  MjParityTests/MjGateTests): **`v4r2_nick` 6/7 (4/7), `v4r3_zombie` 6/7 (5/7), `v4r3_timmy` 6/7 (4/7), `v4r2_trump`
  5/7 (3/7)**; `v4r3_matt` 4/7 but attack 0.49 v 0.33. Kim, Soldat and Sokol stay on shipped. Report:
  `docs/archive/reports/2026-11-25-v4r.html`. All new brains include the torque² / joint-speed² penalties (AGENTS.md deviation).

## 2026-11-25 09:00, the four candidates into Assets (owner: "load the latest trained RL brain ... run the app ... report")

- Exported `v4r2_nick`, `v4r3_zombie`, `v4r3_timmy`, `v4r2_trump` to ONNX (`Training/logs/export_v4r.py`, fixed batch:
  obs 1x103, actions 1x21, value 1x1, as shipped) and copied each over `Assets/_Project/RL_Models/NAME/match.onnx`
  (.meta kept; shipped files and MANIFEST in `../PoBox_quarantine_2026-11-25/`). Uncommitted.
- **Examined as the game feeds them** (obs_state off, `logs/exams/game_*`), v shipped as the game feeds it (`base_game_*`):
  Nick **6/7** (4/7; carrying on 22/30 the one fail), Zombie **6/7** (5/7; under pressure 0.02), Timmy **5/7** (4/7;
  footing 1.67 fails this way, 0.00 with its state), Trump **4/7** (3/7; footing 0.67 v 8.67, attack 0.15). All four beat
  what they replace.
- Unity did not open: the licensing client reports "Access token is unavailable" and 0 entitlements (as on 11-23). The
  in-game run, screenshots, GIFs, gizmo checks and MjParityTests/MjGateTests wait for the licence (Unity Hub sign-in).

## 2026-11-25 11:10, symmetry + xCoM + anti-stall benchmark (`bench_sym_xcom_matt`, `v3_sym_xcom_kim`)
- Added bilateral mirror-symmetry regularisation (`Training/envs/symmetry.py`, `PPOConfig.sym_coef`), extrapolated CoM support-segment penalty (`--xcom-w`), and anti-stall pressure shaping (`--stall-w` / `--stall-s`) in `8c4a0e9`.
- `bench_sym_xcom_matt` (50 iters, 4.9M steps, 2.3 min on RTX 2060 at 36.7k sps, `models/v3/matt_spar.xml`): verified zero throughput overhead; `hits/s` 0.00 -> 0.41/s, `rt_stall` -0.080 -> -0.047, `rt_jvel` dropped 3.3x (-0.0134 -> -0.0041).
- `v3_sym_xcom_kim` (574 iters, 56.4M steps, 25.1 min at 36.5k sps, `models/v3/kim_spar.xml`, `--sym-coef 0.1 --xcom-w 0.8 --stall-w 0.08 --repeat-decay 0.4 --combo-w 0.3 --max-std 0.45`): peaked around iter 380-400 (`ret 381.9`, `1.46 hits/s`, `36% head`, `fall 0.01`, `sym_loss 0.057`, `rt_qvel 0.000`), then drifted as `action_std` climbed to `0.44`.
- **C MuJoCo exam (`exam_v2.py --models models/v3 --only kim --rounds 1 --trials 20`):**
  - Baseline (`checkpoints/onnx/match_kim.pt`): 3/7 pass — footing FAIL `1.33/min`, attack FAIL `0.45/s` (3.7 m/s, 21% head), under pressure FAIL `0.04/s` vs zombie, guard pass `65%`, chin pass `0.00/min`, get-up pass `18/20`, carrying on FAIL `15/18`.
  - `v3_sym_xcom_kim/model_000400.pt`: 3/7 pass (**REJECTED**, `REJECTED.txt` written) — footing FAIL `22.67/min` (worst vs trump), attack FAIL `0.32/s` (2.7 m/s, 39% head), under pressure FAIL `0.00/s` vs matt, guard pass `31%`, chin pass `0.00/min`, get-up pass `18/20`, carrying on FAIL `9/18`.
- **Decision:** Keep Kim's shipped brain. Self-play (`train_box.py`) overfits to mirror-opponent spacing and lacks the handover bank; next step is wiring `--sym-coef`, `--xcom-w`, and `--stall-w` into multi-opponent `train_gauntlet.py` with `--max-std 0.35`.

## 2026-11-25 12:40, first AMP + league run (`v3_amp_league_matt`, 1 h)
- Same settings as `bench_sym_xcom_matt` (`models/v3/matt_spar.xml`, warm from `checkpoints/onnx/match_Matt.pt`,
  `--sym-coef 0.1 --xcom-w 0.8 --stall-w 0.08`) plus the upgrades of `d4a2036`: `--amp --amp-w 0.3` (walk_turn
  clips, legs features) and `--league --league-boxers Zombie Nick Sokol Kim` (shipped match brains driving the
  sparring partner's body, Matt's snapshots every 50 iterations, an exploiter on 1/8 of the rings);
  `--max-std 0.35` as the entry above recommends. `--max-hours 1.0`. Unity closed.
- Why: the entry above found self-play against a mirror overfits its spacing; a league of other brains is the
  cheapest test of that before porting the flags to `train_gauntlet.py`.
- Early: 35k sps without the viewer (29k with); iteration 60 at 3 min: `hits/s 0.52`, `fall 0.24`, `kd/min 0.61`;
  the league score fell from 0.50 to 0.16-0.32 once the pool's other brains came in.
- Fixed on the way: `view_box.py` failed on every v2 checkpoint (`rules` in the saved env settings); it now maps
  them to `default_rules`.
- Stopped by the owner at iteration 110 (about 6 min; "train later"): `hits/s 0.62`, `fall 0.21`, `kd/min 0.49`,
  league score 0.13. Checkpoints `model_000025..100.pt` kept in `checkpoints/v3_amp_league_matt` (not examined).
- Next, when training resumes: `exam_v2.py --only matt` on a full-length run against the shipped brain.

## 2026-11-25 14:40, the progressive batch: hard limits, a rung ladder, terrain, obstacles, momentum, encoder reuse (no run)
- Twenty trainer upgrades, all off by default (the tables are in `docs/README.md`, "Progressive training"). Physical
  limits (`envs/limits.py`, `envs/constraints.py`): `--gravity-scale` (g x 1 +- s a world, the observation's down with
  it), `--torque-cap` / `--torque-var` (the drive's force range, written into `mw.actuator_forcerange` and into the
  target), `--act-lag` / `--lag-var` (first-order motor lag, separate from `--domain-rand`'s integer delay),
  `--soft-limit` / `--rom-w` (the last radians of a joint's range give way; the press is rt_rom, `rom_use` in the stats).
- Curriculum and reuse (`envs/curriculum.py`, `config/progression.json`, `hierarchy.py`): the ladder balance -> walk ->
  sprint -> navigate (`--curriculum auto`, promote/demote on the run's own stats with a hold and an EMA, the rung's knobs
  written into the live env so no optimiser state is lost), `--sprint-share`, `--nav-share` / `--nav-obstacles`
  (`envs/nav.py`: a goal 2-4 m out, cubes parked across the line, the steering command on the observation's own three
  command numbers, arrival ends the episode as a cut so the value carries over), `--shared-encoder`,
  `--freeze-layers N --freeze-until K`, `--reuse-trunk CKPT` (the encoder only, never the head), `--mirror-aug`.
- Behaviour (`envs/terrain.py`, `envs/momentum.py`): `--terrain` (flat/mild/steep floors drawn every episode: slope as
  tilted gravity, contact friction, uneven-ground kicks), `--momentum-w` (yaw jerk beyond a 12 rad/s^2 command ramp) and
  `--lean-w` (the centripetal lean height x v x w / g).
- Not run: the GPU had another session's job on it (`nvidia-smi` 50%, 2.4 GB), and no shipped brain needs these. The
  design intent is the owner's ask: a physically constrained agent that climbs balance -> walk -> sprint -> navigate
  without retraining the encoder, with recovery (get-up) and momentum-aware turning as the behaviours beside it.
- Verified: `tests/test_rl_progression.py`, 16 passed. Fast tier: the limit formulas (a cap is never exceeded, a stop
  gives way at the limit, the lag alpha), terrain weights and unit tilts, steering, the yaw ramp and the lean, the ladder
  (promotion/demotion hysteresis, a NaN never promotes, only knobs the env has are written). Train tier: a 2-world
  `matt_solo` footwork env with every flag on, stepped 40 times (rt_goal, rt_sprint, rt_mom, rt_tilt, rt_rom all
  charged; `terrain_*` and `rom_use` in the stats); a shared encoder trained with mirror augmentation then held (the
  trunk does not move, the head does); a trunk copied from a shared checkpoint into a separate policy. The wiring was also
  run once outside the trainer: a run started at `balance` promoted to `walk` at the fifth good update and wrote
  `walk_share 0.5`, `cmd_fwd_max 1.0` into the live env, and the held encoder was released at its iteration.
- Next, when the GPU is free: a 1 h `--stage footwork --curriculum auto --terrain` run on `models/v2/matt_solo.xml` warm
  from Matt's footwork brain, then `tools/footwork_c.py --exam` on it; and a `--torque-cap 0.7 --act-lag 8` run of the
  match stage to see whether the cap costs punches.

## 2026-11-25 15:40, the progressive batch on the GPU for the first time: three short runs, two defects fixed
- Three minutes-long runs with every new flag on, so the wiring is proved on a real trainer, not only in the tests:
  3 x 128 worlds (all flags at once: curriculum auto, terrain flat,mild,steep, nav 0.3, sprint 0.2, torque cap 0.7,
  act-lag 8 Hz, soft stops, gravity +-5%, momentum and lean, mirror 0.5, shared encoder, 2 layers held until 1),
  30 x 512 (the same, the encoder let go at 10) and 20 x 512 at `--curriculum navigate`.
- Results: no NaN in any of them; 7,700-10,200 sps at 512 worlds; `rt_rom`, `rt_tilt`, `rt_mom`, `rt_torque`,
  `rom_use` and `terrain_flat/mild/steep` (0.58 / 0.42 / 0.25) all move in `logs/smoke_*.csv`; the shared encoder
  printed `5,675 of 190,251 parameters (3%)` while held and released at its iteration. The runs were deleted
  (`checkpoints/smoke_*`, `logs/smoke_*`), nothing trained to a brain.
- Defect 1, the ladder could not turn a rung on: `nav_env` (and the turning charges) were built only in the env's
  constructor, so a run starting at `balance` that promoted to `navigate` got `nav_share` 0.35 and no goals, cubes or
  `rt_goal` — `nav_rate` could never leave 0, which is exactly the check P1 asks for. Fixed: `FootworkEnv.after_rung`
  lists the rung's terms and builds its goals/charges, `curriculum.apply` calls it, and a curriculum run declares every
  rung's terms at iteration 0 so a promotion never widens the CSV. A declared term whose rung is not reached reads 0.
- Defect 2, a rung overwrote the command line: `--nav-share 0.3 --curriculum auto` logged `starting at balance` with
  `nav_share` written back to 0 and spent every balance iteration without navigation episodes. Fixed: the knobs named on
  the command line are re-applied after each rung (`kept from the command line: nav_share` in the log); a knob nobody
  named still follows the rung (`walk_share 0.0` at balance).
- Also: `--terrain` alone used to be an argparse error although `docs/README.md` promised "all classes"; it now means
  every class, and a comma list still keeps some.
- Verified after the fix: `tests/test_rl_progression.py` 19 passed (three new: `apply` tells the env a rung moved, a
  rung leaves the command line's knobs alone, a promotion to `navigate` builds the goals and pays rt_goal), the fast tier
  170 passed, `ruff check` and `ruff format --check` clean, and the same 20-iteration run now logs
  `kept from the command line: nav_share`. `--terrain` alone, on the trainer, drew 0.42 / 0.36 / 0.22 of
  flat / mild / steep.

## 2026-12-02 20:45, nine hours on MuJoCo 4.1.0 (owner: "search for what needs training in this app and train 9 hours without stopping / show training in Mujoco viewer as it trains")

- **What needs training:** since `121c61b` (today) the game runs MuJoCo 4.1.0 and every shipped brain was gated on
  3.x ("legacy until re-gated on 4.1.0", AGENTS.md). So: re-exam all ten shipped brains on 4.1.0, then re-train the
  match brains on 4.1.0 physics, warm from what ships. No UNITE (owner, again today: no Unity app uses it).
- **The trainer did not run on 4.1.0** (pinned, never run): mujoco-warp 4.1.0 dropped `Data.geom_xmat`. Fixed in
  `4c60f1a` (`BoxingEnv.geom_xmat` rebuilt from `geom_xquat`, equal to C MuJoCo's to 5e-7); `view_box.py` also failed
  on gauntlet checkpoints (`obs_state` saved as a bool). The venv now holds mujoco / mujoco-warp 4.1.0 (`uv pip
  install`, CUDA torch kept). C MuJoCo 4.1.0 keeps `xmat` / `geom_xmat` / `ncon`, so the exams are unchanged.
- **Warm starts rebuilt:** the v4r checkpoints are not on this PC and `checkpoints/onnx` predates the 11-25
  promotions and has no Timmy/Soldat. All thirty shipped brains converted to `checkpoints/ship1202/`
  (`onnx_to_pt.py`; book `logs/book_ship1202.json`). Hand-over banks on 4.1.0 from the shipped get-up brains:
  `logs/handover_41_NAME.npz` (C MuJoCo, built on the CPU before the GPU was free).
- **Baseline:** `exam_v2.py --models models/v3 --getup-no-drain --trials 30 --rounds 8`, shipped brains, 4.1.0,
  `logs/exams/b41/` (CPU, run while the GPU had the R1 job).
- **Launch** (from PoPunkouterSoftware, as the owner wants): `scripts/global/run_gpu_queue.ps1` with
  `.local/queues/pobox_9h_20261202.json`: a CPU job waits for the UNITE R1 walk run (another session's, owner chose to
  queue behind it), then PoBox's `tools/queue_runner.py --queue logs/queue_box1202.json` for 9 h (stop file
  `logs/queue_box1202.stop`). The runner opens `view_box.py` on every run (follows the newest save) and TensorBoard.
- **Queue** (`logs/make_queue_1202.py`): per boxer `n41_NAME` (500 from shipped, fresh critic, the 11-02 carry-on
  recipe, all nine others frozen on shipped, 3072 rings, rules from each boxer's config as in the game; v4r's per-boxer
  changes: `--hit-w 2.0` for Matt/Kim/Sokol, `--fall-penalty 16` Timmy, `--hit-w 2.0 --seek-w 0.3` Soldat), then
  `n41b_NAME` (500 more, critic kept). `logs/exam_watch_1202.py` exams each finished run on the CPU (`logs/exams/n1202/`).
- **21:15, second 4.1.0 break, in the exam (and the game): `3e9a192`.** The first baseline read 0 of 30 get-ups for
  every boxer. Same brain, same seed: MuJoCo 3.15 7 of 8 in 1.6 s, 4.1 0 of 8. Cause: 4.1 also filters contacts by
  `body_contype`/`body_conaffinity` (compile-time OR of each body's geoms), so `ExamRing.ghost` putting the downed
  boxer on layer 2 cut it off the canvas and it sank (pelvis at 10% of standing height, upright). Fix:
  `envs/layers.sync_body_layers` after every run-time layer change (exam ghost; `BoxingEnv` after `_prepare_model`,
  which `envs/getup.py` uses to put fighter B on layer 2: a 4.1 get-up run would have trained on a floor B falls
  through). Fixed: Matt 7 of 8 in 1.6 s, carrying on 6 of 7, as 3.15. Boxing lines match 3.15 within a round's noise.
  **The game is expected to have the same fault** on the 4.1.0 plugin: `MjRing.cs`, `MjCrew.cs` and `MjRing.Seats.cs`
  rewrite geom layers at run time. Not fixed (needs the editor and MjParityTests/MjGateTests). Baseline restarted.
  Banks are unaffected (`cgetup` only zeroes the bag's layers). Tests: fast + physics 142 passed; failing and not from
  this: the two 3.5.0 replay recordings (known since `121c61b`) and `test_r1_guest` (UNITE contract v3 changed today).
- **22:40, roster down to eight (owner: Timmy and Soldat out, everywhere, now).** Queue rebuilt mid-night: no Timmy or
  Soldat runs, and neither is an opponent in any run not yet started (`n41_sokol`, already running, keeps them);
  `logs/book_ship1202.json` and `exam_v2.NAMES` are the eight, so exams from here on are against seven opponents
  (the 4.1.0 baseline above was against nine: compare per opponent). Game side: `becbb7b`.
- **4.1.0 baseline (shipped brains, game feed, fixed exam):** Nick 6/7 (carrying on 26/30), Zombie 6/7 (under
  pressure), Sokol 4/7 (footing 1.17, attack 0.33), Kim 4/7 (footing 2.50, attack 0.32), Grandpa 4/7 (attack 0.02,
  carrying on 22/28), Matt 3/7 (footing 1.83, attack 0.08, carrying on 22/25), Grandma 3/7 (footing 7.83, attack
  0.00, carrying on 5/24), Trump 3/7 (footing 0.33, attack 0.13). Queue order weakest-first; Nick, Zombie one round
  each, Kim one (the gauntlet took her punch three times on 3.x).
- **22:32 `n41_matt` done** (500 from shipped, 41 min). Exam: **footing PASS 0.00** (1.83), attack 0.21/s (0.08),
  guard 56%, chin, getting up 25/30, carrying on 22/25: **4/7 v 3/7**. `n41b_matt` queued.
- **23:08 `n41_sokol` done.** Exam (against seven): **footing PASS 0.00** (1.17), attack 0.46/s at 4.0 m/s (0.33),
  guard 31% with head shots taken 0.01/s (0.12), getting up 28/30, carrying on 27/28: **5/7 v 4/7**. Still short:
  attack (mark 4.0 m/s), and under pressure 0.02/s against Zombie, now his hardest. `n41b_sokol` queued.
- **23:46 `n41_trump` done: no better.** Footing **worse**, 1.33 falls a minute (0.33); attack 0.17/s at 2.4 m/s
  (0.13), guard 80% (73%): **3/7 either way**. Round 2 no longer carries on from it: `n41b_trump` replaced at 00:05
  by `n41f_trump` (500 from shipped, fresh critic, `--fall-penalty 20` instead of 12; `AGAIN` in
  `logs/make_queue_1202.py`).
- **00:36 `n41_kim` done: a trade, not a win.** **Footing PASS 0.00** (2.50), chin legs 0.05/min (0.41); but attack
  0.21/s at 3.4 m/s (0.32 at 2.9), guard 63% (73%), carrying on 26/30 just under the mark (27/30): **4/7 either way**.
  Under pressure 0.04/s against Grandpa, now her hardest (Zombie was). One round only, as planned; which to ship is
  the owner's call (the new one stays up, the old one hits harder).
- **01:16 `n41_grandpa` done: 5/7 v 4/7.** **Carrying on PASS 26/28** (22/28), chin legs 0.00/min (0.20), head shots
  taken 0.00/s (0.19); footing and getting up kept. Attack still 0.02/s, now at 0.8 m/s (1.5): he lands on Kim, Nick
  and Trump only. `n41b_grandpa` (queued) gets `--hit-w 2.0` as Matt and Sokol had (`ROUND2` in
  `logs/make_queue_1202.py`, the queue file edited in place).
- **01:53 `n41_grandma` done: 2/7 v 3/7, but on her feet far more.** Footing 1.50 falls a minute (7.83), carrying on
  8/24 (5/24), blocks 0.48/s (0.17); chin now FAILS, legs 1.50/min, 8.50 against Nick (2.16 head shots a second).
  Attack still nothing (0.01/s). `n41b_grandma` carries on from it as queued: the footing is the bigger gain, and the
  chin is one opponent.
- **02:28 `n41_zombie` done: worse, 4/7 v 6/7; the shipped Zombie stays.** Attack 0.34/s (0.58, though that was
  against nine and Timmy and Soldat are gone: per opponent he lands more on Grandma, 0.50 v 0.39), carrying on 23/29
  (27/28); guard 62% (39%), blocks 1.03/s. Nick, his hardest now, he does not land on at all (blocks 5.33/s). One
  round only, as planned.
- **The other five promoted too (owner, 12-03: "take latest brains and use them", then "best of last night"):**
  Kim `n41_kim` (4/7 v 4/7: footing for punch), Nick `n41_nick` (6/7 v 6/7: punch for carrying on), Grandma
  `n41_grandma` (2/7 v 3/7: falls 1.50/min v 7.83, chin worse against Nick), Zombie `n41_zombie` (4/7 v 6/7), Trump
  `n41_trump` (4/7 v 4/7, footing 1.33 v 0.33). The owner's call over the exam for the last three: all eight now box
  with brains trained on 4.1.0. Same interface (batch 1, as shipped, so the .meta files are unchanged); the replaced
  files in `../PoBox_quarantine_2026-12-03/` and in git. Unity tests not yet run on these five (the editor was closed).
- **Promoted (owner: "pomote brains"): Matt `n41b_matt`@150, Sokol `n41_sokol`, Grandpa `n41_grandpa`.** Each run's
  `latest_NAME.onnx` (obs 1x103, actions 1x21, value 1x1, opset 17, as shipped; trained with obs_state off, so the
  exams above are as the game feeds them) copied over `Assets/_Project/RL_Models/NAME/match.onnx`, .meta kept so the
  prefabs' references hold (checked: Matt.prefab's matchPolicy is the new asset). The replaced files are in
  `../PoBox_quarantine_2026-12-03/` and in git. MjParityTests 3/3, MjGateTests 24/24, the whole PlayMode suite 139/139 (parity and gate check the walking
  `policy.onnx` and the physics, not the match brain; the match brains' gate is the C MuJoCo exam). Kim, Nick,
  Grandma, Zombie, Trump keep their shipped brains.
- **06:47 `n41b_kim` (round 2, fresh critic, hit-w 2.0): 4/7 again; the shipped Kim stays.** It gave round 1's
  footing back (1.17 falls a minute; round 1 0.00, shipped 2.50) for carrying on (28/30; round 1 26/30, shipped
  27/30), and punches less still: 0.11/s at 2.6 m/s (round 1 0.21, shipped 0.32), guard 40% (63%, 73%). All three
  Kim brains pass 4 of 7; `n41_kim` (no falls, legs 0.05/min) is the trade to offer the owner, not this one.
- **06:50 the nine hours end.** Queue empty; stopped the queue runner, the exam watcher, both viewer keepers and the
  last viewer (GPU back to 0%).
- **06:14 `n41c_matt` (round 2 again, fresh critic): 5/7, a tie with `n41b_matt`@150; that one stays the candidate**
  (a tie goes to the run trained less). Attack 0.26/s at 4.6 m/s (0.22 at 4.8), guard 49% (57%), under pressure
  0.02/s against Grandpa either way; footing, chin, getting up 25/30 and carrying on 23/25 the same. The fresh critic
  ran to iteration 490 without diverging and arrived where the diverged run's last save already was.
- **06:02 the queue ran dry with 48 minutes of the nine hours left: `n41b_kim` added** (round 2 from `n41_kim`, fresh
  critic, `--hit-w 2.0` as round 1), ends about 06:40. Kim had one round; she is the closest trade to a win.
- **05:38 `n41b_grandma` (fresh critic): 2/7 again; the shipped Grandma stays on lines.** Footing 1.33 (round 1 1.50,
  shipped 7.83), but chin worse: legs 2.76/min, 19.33 against Nick (8.50). No punches at all (0.00/s), carrying on 8/24.
  She stays up far better than the shipped brain and can take nothing from Nick; the owner may still prefer her on her
  feet. Not a candidate by the exam.
- **05:04 `n41b_grandpa` (fresh critic, hit-w 2.0): 4/7, behind round 1 (5/7).** Attack 0.01/s at 0.3 m/s (round 1
  0.02 at 0.8): the bigger hit weight did not make him punch; carrying on 25/28 fails again (26/28). **Round 1
  (`n41_grandpa`) stays Grandpa's candidate.** His style (`pace_s` 0.8, `hand_l` 1.4) asks for a slow jabber; an
  attack mark of 3.0 m/s may be the wrong mark for him rather than the training's failing.
- **04:28 `n41f_trump` (from shipped, fresh critic, fall penalty 20): no better; the shipped Trump stays.** Footing
  1.33 falls a minute again (shipped 0.33), carrying on 24/27 now fails (26/28), attack 0.11/s (0.13), guard 66%
  (73%). Two tries, two reward settings, the same 1.33: what this recipe does to the heaviest body (109 kg), not the
  fall weight. Worth a look at his falls in the viewer before another night on him.
- **03:52 `n41b_sokol` (fresh critic, ran all 500): 5/7, a little behind round 1.** Attack 0.36/s at 3.7 m/s (round 1
  0.46 at 4.0), carrying on 26/26 (27/28); under pressure 0.02/s, now against Grandma. **Round 1 (`n41_sokol`) stays
  Sokol's candidate.**
- **03:16 `n41b_matt` (its save at 150) is the best Matt yet: 5/7** (round 1 4/7, shipped 3/7). Carrying on now
  PASSES 23/25 (22/25), punches at 4.8 m/s (2.7), guard 57%; attack 0.22/s still short of the mark, 0% to the head.
  `n41c_matt` stays queued; the better of the two is the candidate.
- **03:04 `n41b_matt` stopped itself at iteration 159: the critic diverged** (value loss 64013, over 10x its 544
  baseline for 10 iterations; the guard kept the last save, 150). Round 2 kept round 1's critic; round 1's fresh
  critic with the value Huber never diverged. So every round-2 run not yet started (`n41b_sokol`, `n41b_grandpa`,
  `n41b_grandma`) gets `--reset-critic --no-cut-bootstrap --value-huber 10`, and `n41c_matt` (round 2 again, fresh
  critic) is queued last; about 80 minutes of slack before 06:50 pays for it. Matt's hits by then: 0.28-0.37/s,
  flat, with Zombie's and Nick's on him rising over the last 30 iterations.
- **03:04 `n41_nick` done: 6/7 either way, a trade.** Attack 1.56/s at 4.6 m/s (1.40), guard 78% (73%), chin legs
  0.00/min (0.15), under pressure 0.87/s against Sokol; but carrying on **18/30** (26/30): after the hand-over from the
  get-up brain he goes down again far more often. One round only. Ship the shipped Nick unless the owner prefers the
  harder hitter; the carrying-on drop is the kind a player sees.
- **02:16 the queue waited 1.5 min for the GPU** after `n41_zombie` (its viewer was still up, and the exam starting).
  Closed the finished run's viewer by hand at 02:18; `n41_nick` started at 02:18:16.
- **Viewer** (owner: "show training in Mujoco viewer as it trains"): two died in the NVIDIA OpenGL driver (21:56-21:58,
  with a driver reset); later ones closed cleanly (exit 0, cause unknown). `logs/viewer_keeper_1202.py` reopens one on
  the run training (two minutes after its first save, so the queue's own goes first) and closes it when the run ends:
  a viewer takes about 36% of the GPU, and the queue will not start a run over 25% (the keeper's first version held
  the queue 40 s at 23:08).

## 2026-12-05, the game side of the 4.1 layer fault (owner: "body collision")

- The fault `3e9a192` left open in the game (see 2026-12-02 21:15) was real: a boxer on the leaving layer went 90 cm
  through the canvas in Unity. Fixed with `Mj/MjLayers.SyncBodies` after every run-time layer write in `MjRing`,
  `MjRing.Seats` and `MjCrew`; regression test `MjCollisionTests.ALayerChangedAtRunTimeStillStandsOnTheCanvas`
  (red without the fix, green with it). PlayMode 140/140, which also covers the five match brains promoted on 12-03
  without a test run. No training was affected: the trainer and the exams have synced their masks since 12-02.
- **Footwork brains re-gated on 4.1.0 (owner: "do only footwork recheck").** `tools/footwork_c.py --exam` (C MuJoCo
  4.1.0, 30 episodes of each kind, CPU) on every shipped `policy.onnx`, converted fresh to `checkpoints/regate1205/`;
  boxers on `models/v3`, crew on `models/crew`; results in `logs/exams/fw1205/`. **All ten pass R0-R2:** stand 97-100%
  (mark 95%), walk 0.01-0.03 m/s off (0.15) with no falls, joints at most 0.55 of their limits. Turn 90-100% (90%):
  Grandma and Zombie sit exactly on the mark (90%), the rest 97-100%. Footwork and get-up are no longer legacy; the
  match brains' gate (exam_v2, 2026-12-03) still stands at 2/7 to 6/7.
- **Walk race: the footwork brains veer at the start of a walk (game-side steering, no training).** `WalkRace.unity`
  (menu TESTS) walks all eight 50 m in lanes. Asked for a straight walk from a stand, Matt, Zombie, Trump, Nick and
  Kim swing 40-60 degrees right in the first second and hold that heading with no turn asked; C MuJoCo 4.1.0 on the
  `regate1205` checkpoints does the same (Matt -48 degrees at 1 s, 5.4 m right after 8 s; Grandma within 13 degrees).
  The walk exam (`footwork_c.py`) measures speed in the heading frame, so it passes them. Turn-only steering capped at
  0.4 rad/s left Matt 3.8 m out of lane; turn up to 1 rad/s plus a sideways walk back (both inside `_draw_cmd`'s
  ranges) keeps all eight within 10 cm in Unity (12 cm in C MuJoCo), at 0.99-1.01 of the pace asked, no falls.
  Proposed, not run: a heading-hold term for walks and a walk-exam line on heading drift.
- **Walk race v2: four events as a footwork check (game-side, no training).** Same steering law, generalised to a facing
  and a path. Unity, 4x, all eight: WALK 0.99-1.02 of the pace asked, no falls, at most 10 cm off; SLALOM (0.4 m either
  side, 8 m wave) 0.97-1.00, no falls, 11 cm; BACKWARD (0.4 m/s x speed) 0.80-1.05, Matt falls once; SIDESTEP (0.4 m/s
  x speed, facing the stand) 0.90-1.03, Sokol and Grandma fall 3 times each and Grandma strays 1.26 m. C MuJoCo agrees
  (sidestep: Matt and Sokol fall, Grandma 1.77 m off; backward: Trump falls). Steering effort on the walk ranks how hard
  each brain veers: Nick 37%, Trump 18%, Grandma 17%, Sokol 17%, Zombie 15%, Matt 13%, Kim 9%, Grandpa 9%. No retrain
  (owner: the app is for the boxing).
- **UP-DOWN drill: ten falls and get-ups (game-side, no training).** Legs-go and shoved reps by turns, 2 s down, the
  bout's get-up hand-over, up = 0.88 height and upright for 1.5 s, 8 s limit. Unity, 4x: Grandpa 10/10 (70 s, mean
  get-up 2.8 s), Grandma 9, Zombie 4-9; Matt, Nick, Trump, Kim, Sokol out on rep 2-3. From a crouch every get-up brain
  stands in 1-2 s; from flat (pelvis 0.17 m) most never do. Proposed, not run: a C MuJoCo get-up check from flat starts.
- **Ten skills events and a skills contest (game-side, no training).** GET-UP FLAT from clean lying poses: six of eight
  4/4 (Grandpa, Sokol fail face down), so UP-DOWN's failures are the poses real falls leave, not lying flat as such.
  SHOVE LADDER floors at 0.7-1.8 N s/kg, front and left weakest. TURN TEST 6-8/8, falls on the 170-degree turns (spins
  at up to 8 rad/s). PAD WORK (boxing brain, still stand-in): Nick 54 hits, Zombie 41, Grandma and Grandpa 0, Trump,
  Kim, Sokol fall 6-8 times in 30 s. ENDURANCE: every reserve empty 17-30 s into walking under shoves (MjBoxer.Tire,
  as a bout drains it), then 17-41 falls in 3 min: the fatigue model or the gait's work is the thing to look at.
  First contest: Nick +95 skills Elo, Grandpa -78.
- **Eight events; stamina measured (game-side, no training).** The fifteen walk race events cut to one a skill: WALK,
  BACKWARD, SIDESTEP, TURN TEST, SHOVE LADDER, PAD WORK, UP-DOWN, ENDURANCE (the rest overlapped or separated nobody).
  Stamina: `MjBoxer.Tire` empties the reserve above 400 x strength W of |torque x speed|. Sampled live in ENDURANCE:
  standing 0.28 of that, walking back at 0.4 pace 1.05, forward at 0.8 pace 1.62 (340-770 W); bouts in the fight log
  sit at ~20-30 W standing and 140-1100 W moving. Walking empties a boxer in a bout too; bouts hide it by standing
  still. Open question for the owner: is the fatigue budget too small, or the footwork gait's joint work too high?
- **ENDURANCE without the drain (owner's choice).** The footwork brains were trained with fatigue off
  (`envs/footwork.py`), so ENDURANCE no longer drains the reserve. 3 min walking forward and back under 10-30 N s
  shoves: all eight, zero falls, drift 4-13 cm. The 17-41 falls before were all the drain's. The walk gait is steady;
  its joint work (1.6x the reserve's budget at 0.8 pace) is what a footwork retrain with fatigue on would have to cut.
  Then the shoves were made to grow (0.2 to 2.0 N s/kg over the 3 min, per kilogram): first falls at 37-86 s and
  0.6-1.1 N s/kg (Zombie best, Matt earliest), 19-29 falls in all (Grandma most). Walking floors them at lower pushes
  than SHOVE LADDER's standing 0.7-1.8.

## 2026-12-08, generic human-player humanoid Bob — Stage 1 (`player_bob_s1`, 30 min)
- **Setup:** new v3 humanoid `bob` (1.80 m, 79.1 kg, `SK_Bob.glb` Mixamo mannequin, 0 self-collisions across 25 poses,
  0 Unity MuJoCo parity diffs). Trained from scratch on `Training/models/player/bob_bag.xml` with `PlayerEnv`
  (108 obs = 103 base + `[move_fwd, move_lat, punch_l, punch_r, guard]`), 2,048 worlds, `--max-hours 0.5`,
  `--speed-limit --fatigue-ceiling --action-filter 0.35`, no `--max-std` cap.
- **Training curve:** 1,365 iters (~67.1M steps, ~37.5k sps on RTX 2060, 0 NaN). Return plateaued around `1050-1100`,
  `fall_rate` 0.03-0.10, `upright` 0.99, `face_err` 0.04-0.05 rad, `v_err` 0.22 m/s, `cmd_hits/s` 0.01-0.03.
  However, action `std` drifted monotonically from `0.50` -> `0.67` (iter 450) -> `1.05` (iter 1365).
- **C MuJoCo 4.1.0 exam (`Training/tools/player_c.py`):**

  | Checkpoint | Balance (120 N shove) | Move fwd (`v_err`) | Punch L (cmd / other) | Punch R (cmd / other) | Guard (100 N shove) |
  |---|---|---|---|---|---|
  | `model_000500.pt` (std ~0.68) | **UP** (`z=0.911`) | up (`0.528 m/s`) | up (`1.64 / 1.10 m/s`) | up (`2.31 / 0.90 m/s`) | **UP** (`upright 0.998`) |
  | `model_001000.pt` (std ~0.90) | FAIL (`z=0.130`) | up (`0.615 m/s`) | FAIL (`2.08 / 1.17 m/s`) | up (`2.49 / 1.23 m/s`) | up (`0.824`) |
  | `latest.pt` (iter 1365, std 1.05) | FAIL (`z=0.098`) | up (`0.627 m/s`) | up (`1.84 / 0.81 m/s`) | up (`2.00 / 0.93 m/s`) | **UP** (`upright 0.999`) |

- **Findings & next fix (`player_bob_s1b`):**
  1. Uncapped `std` drift (0.50 -> 1.05) degraded standing balance after iter 500: add `--max-std 0.50 --entropy-coef 0.002`.
  2. Walking forward into the fixed heavy bag (0.78 m ahead) blocked locomotion discovery from scratch: train movement on
     open floor / warm-start from a Bob footwork brain (widened 103 -> 108) or add CMU walking RSI + stronger `track`
     contrast.
  3. Commanded hand separation emerged early (`2.31` vs `0.90 m/s`), but `r_punch_cmd` (`0.005/step`) was dwarfed by
     `r_track + r_face` (`1.8/step`): raise `punch_w` and bias punch commands when within arm's reach of the bag/target.

## 2026-12-08, Bob Stage 1b (`player_bob_s1b`, 45 min) — 6/6 PASS & promoted
- **Setup:** widened Matt's v3 103-input footwork brain to 108 inputs (`Training/tools/warm_player.py`: `vx, vy -> 103..104`,
  fresh critic), trained on `Training/models/player/bob_bag.xml` with range-aware punch sampling, randomized start distance
  (0.65-1.85 m), `punch_w=3.0`, `--reset-std 0.40 --max-std 0.50 --entropy-coef 0.002`, `--speed-limit --fatigue-ceiling`,
  `--action-filter 0.35`, `--disturb 1.0 --shove-max 28.0`, 2,048 worlds, 45 min.
- **Training curve:** 1,925 iters (~94.6M steps, ~35.5k sps, 0 NaN). `std` held steady at `0.40-0.42` throughout;
  `v_err` dropped `0.32 -> 0.19 m/s`, `face_err` `0.05 rad`, `fall_rate` `0.03-0.08`, `cmd_hits/s` climbed 10x to `0.10/s`
  (2.5-3x `un_cmd 0.03-0.04/s`).
- **C MuJoCo 4.1.0 exam (`Training/tools/player_c.py`, 6/6 PASS):**
  - `balance` (120 N shove): **UP** (`pelvis_z = 0.947 m`)
  - `move_fwd` (0.6 m/s open floor): **UP** (`mean_v_err = 0.167 m/s`)
  - `move_strafe` (0.4 m/s open floor): **UP** (`mean_v_err = 0.125 m/s`)
  - `punch_l`: **UP**, left **`6.18 m/s`** vs idle right `0.85 m/s` (7.3x separation)
  - `punch_r`: **UP**, right **`6.36 m/s`** vs idle left `2.08 m/s` (3.1x separation)
  - `guard` (100 N shove): **UP** (`upright = 0.973`)
- **Promoted:** `player_bob_s1b/latest.onnx` -> `Assets/_Project/RL_Models/Player/Bob/policy.onnx` on `Bob.prefab`
  (`action_filter = 0.35`), shared by `Bob Red.prefab`, `Bob Green.prefab`, and `TrainingBag.unity`.

## 2026-12-08, Bob Stage 2 sparring (`player_bob_s2`, 24 min) & Get-Up (`getup_bob`, 21 min)
- **Stage 2 sparring (`player_bob_s2`):** resumed `player_bob_s1b/latest.pt` on `Training/models/player/bob_spar.xml`
  (1,024 rings = 2,048 sparring Bobs, `--daze --block-w 0.25 --reset-std 0.35 --max-std 0.45 --entropy-coef 0.002`,
  `--speed-limit --fatigue-ceiling --action-filter 0.35`), 1,065 iters (~52M steps, ~37k sps, 0 NaN). Final sparring:
  `ret 1095-1137`, `len 11.8-12.0 s`, `fall 0.00-0.03`, `v_err 0.18-0.19 m/s`, `face 0.04-0.05 rad`, `std 0.38`.
- **C MuJoCo 4.1.0 exam (`player_c.py`, 6/6 PASS):**
  - `balance`: **UP** (`0.895 m`), `move_fwd`: **UP** (`0.138 m/s`), `move_strafe`: **UP** (`0.157 m/s`)
  - `punch_l`: **UP**, **`7.05 m/s`** left vs `0.67 m/s` idle right (10.5x separation)
  - `punch_r`: **UP**, **`7.74 m/s`** right vs `1.94 m/s` left
  - `guard`: **UP** (`upright = 0.983`)
- **Get-up (`getup_bob`):** `train_getup.py --stage v2 --models models/player --a bob --b matt --freeze matt` warmed from
  Matt's v3 `getup.onnx` (103 obs, `--fresh-assist bob --assist 0.25 --no-drain --speed-limit`), 1,282 iters (~51k sps,
  21 min, 0 NaN). Reached `help 0.000`, **95% from the floor, 100% unaided in 2.0 s** at 100% speed limit.
- **Promoted:** `player_bob_s2/latest.onnx` -> `Assets/_Project/RL_Models/Player/Bob/policy.onnx` and
  `getup_bob/latest_bob.onnx` -> `Assets/_Project/RL_Models/Player/Bob/getup.onnx` on `Bob.prefab` (shared by Red & Green).

## 2026-12-09, Bob orthodox boxing stance & kinetic-chain punches (`bob_9h_a_bag_form` + `bob_9h_b_mirror_spar`)
- **Problem diagnosed from live playtesting & `player_c.py`:** `player_bob_s2` leaned `-20.7 deg` backward, dropped idle
  gloves to waist/thigh (`-0.467 m` L / `-0.706 m` R), and threw low belly/thigh punches (`-0.445 m` L, `-0.742 m` R)
  with the non-punching hand dangling (`-0.772 m`).
- **Fix (`0c36ddf`, `Training/envs/player.py`, `Training/tools/bob_9h_pipeline.py`):** added two-scale shaping funnels +
  linear anti-droop floor (`-0.16 m` below head) + direct elbow/shoulder fold for always-on high jaw guard on every
  non-punching hand, bladed orthodox stance (`-20 deg` torso blade, `+8 deg` forward lean, staggered feet), head-first
  chin-height jab/cross kinetic chain (`abdomen_z` snap/whip + elbow extension), and `0.30 s` straight-line retraction;
  expanded `player_c.py` to 8 lines (`balance`, `move_fwd`, `move_back`, `move_strafe`, `move_strafe_r`, `punch_l`,
  `punch_r`, `guard`).
- **Overnight run (4.5 h before server restart paused Phases 3-6):**
  - **Phase 1 (`bob_9h_a_bag_form`, 2.5 h, 2,048 worlds) — 8/8 PASS (`score 84.41`):**
    - Stance: **`-22.5 deg`** orthodox blade, `+0.5 deg` hinge, right glove **`-0.066 m`** (+64 cm), left **`-0.185 m`** (+28 cm).
    - 4-way footwork (all UP): fwd `0.117`, back `0.111`, strafe L `0.116`, strafe R `0.115 m/s`.
    - Left jab: `5.07 m/s`, chin height **`-0.123 m`**, `-31.6 deg` snap, right offhand **`-0.091 m`** (was `-0.772 m`).
    - Right cross: **`10.28 m/s`**, eye/chin height **`-0.013 m`** (+73 cm), left offhand **`-0.125 m`**.
    - Guard: UP (`0.899`).
  - **Phase 2 (`bob_9h_b_mirror_spar`, 2.0 h, 1,024 rings, 5,140 iters, `ret 2090`, `fall 0.01`, `len 12.0 s`):** 7/8
    (`+4.5 deg` hinge, `-0.071 m` jab, `10.51 m/s` cross at `+0.004 m`; `move_back` drifted on open floor — will
    recover during Phase E polish when Phases 3-6 resume).
- **Promoted:** `bob_9h_a_bag_form/latest.onnx` -> `Assets/_Project/RL_Models/Player/Bob/policy.onnx`. Unity PlayMode
  `PlayerModePlayTests` 3/3 passed (heavy bag peak hit speed jumped `2.72 -> 4.54 m/s`), visually verified in
  `SCREENSHOTS/2026-12-08-bob-player-modes/`.
- **Live 2P Playtest & Promotion (`364966a`):** 6-beat live 2P choreography (`PlayerModePlayTests`) caught that bag-only
  `bob_9h_a_bag_form` fell on sharp reversals in live 2P contact, while `bob_9h_b_mirror_spar` (2.0 h, 5,140 iters) +
  `moveAccel = 3.2 m/s^2` command smoothing in `PlayerCommandInput.cs` passed **4/4 PlayMode** and **93/93 EditMode**
  with **0 falls** across all 6 beats (`SCREENSHOTS/2026-12-09-2p-live-playtest/`). Promoted `bob_9h_b_mirror_spar`.
- **Short anti-lean/Nick A/B (`bob_polish_nick` 20 m -> `bob_polish_2p` 10 m) — rejected by 2P PlayMode gate:**
  improved `stance_hinge_deg` (`+10.4 deg`) and `move_back` (`0.148 m/s`) on bag exam, but 20 m against aggressive
  frozen Nick taught a back-pedaling reflex (`2.78 -> 3.79 m` during 2P forward advance, bag peak dropped to `1.99 m/s`,
  `move_strafe_r` failed). Kept `bob_9h_b_mirror_spar` as shipped `policy.onnx`; retained the anti-lean-back and
  anti-flare shaping in `Training/envs/player.py` for future multi-hour runs.

## 2026-12-09, Real CMU Optical Mocap AMP for Bob (`bob_cmu_amp`) + F1-F3 Crowd & V2/V3 Experiments
- **Real human optical mocap benchmark (`Training/tools/retarget_cmu_boxing.py` -> `Training/clips/cmu_boxing.npz`):**
  fetched and retargeted 6 CMU boxing BVH trials (`13_17`, `13_18`, `14_01..03`, `15_13`), keeping the 3 sub-degree
  (`< 3 deg` upper-arm error: `0.0-0.1 deg`) captures (`13_17`, `13_18`, `15_13` = **143.1 s**, `7,149` transitions).
  Comparing `bob_9h_b_mirror_spar` against real CMU boxers exposed pinned `shoulder_x` (`-140/+167 deg` vs human
  `-102..-35 / -6..+90 deg`), locked rear knee (`7.4 deg` vs human `32..68 deg`), and under-rotated cross (`+1.4 deg`
  vs human `+21.3 deg`).
- **Pure-RL CMU-AMP Bob (`bob_cmu_amp`, 25 min, `bob_spar.xml`, `--amp --amp-clips clips/cmu_boxing.npz --amp-features full --amp-w 0.25`):**
  869 iters (~30k sps, `ret 2136`, `len 12.0 s`, `fall 0.00`, `cmd_hits/s 0.10-0.12`, `un_cmd 0.01`, `guard 0.921`).
  Fixed all three joint discrepancies while staying **100% pure RL** (zero canned animations):
  - `shoulder_x_r` (right elbow tuck): `+166.5 deg` -> **`+79.2 deg`** (inside human `-6..+90 deg`).
  - `abdomen_z` (right cross rotation): `+1.4 deg` -> **`+19.8 deg`** (human `+21.3 deg`).
  - `knee_l / knee_r`: `14.5 / 7.4 deg` -> **`29.2 / 20.0 deg`** idle (up to `40.9 / 34.6 deg` active).
  - `abdomen_y` on jab: **`+6.4..+16.3 deg`** (human `+2.1..+20.2 deg`); idle hands **`-0.118 / -0.038 m`**;
    right cross **`8.10 m/s`** vs `1.96 m/s` offhand (**4.1x** separation).
  - **Promoted:** `bob_cmu_amp/latest.onnx` -> `Assets/_Project/RL_Models/Player/Bob/policy.onnx`. Unity PlayMode
    `PlayerModePlayTests` **4/4 passed** (0 falls across all 6 live 2P beats), visually verified & refreshed in
    `SCREENSHOTS/2026-12-09-2p-live-playtest/2p_live_playtest.gif`.
- **Phase F1-F3 Crowd (`ffa_crowd_matt2`, 20 min, 512 4-fighter solid rings):** fixed `CrowdEnv` parity (`action_clip=3.0`,
  heading-frame `ring_xy`, relative `t_hvel - lin_w`, `brain_rules` attributes); ran 322 iters cleanly (`0 NaN`,
  `42-48 sw/m`). `ffa_exam.py` (4 bouts x 2 rounds): `slips=20.45/m, hits=1.2/m` vs shipped Matt `3.80/m, 6.3/m`
  -> rejected by anti-regression gate (needs multi-hour run with fresh critic).
- **V2 Trump (`v3_trump_atk`, 25 min vs Matt) & V3 Kim (`v3_kim_foot`, 25 min vs Sokol):**
  - `v3_trump_atk`: tripled attack (`0.05/s at 1.6 m/s` -> **`0.17/s at 2.6 m/s`, `68%` head**; `0.24/s at 3.7 m/s` &
    `0.00 falls/min` vs Matt, guard `64% -> 74%`), but single-opponent training regressed footing vs unseen Kim/Grandma
    (`2/7` vs shipped `3/7`) -> kept shipped Trump.
  - `v3_kim_foot`: fixed footing vs Sokol (`0.67/min` -> **`0.00/min`**, 4x hits vs Sokol), but single-opponent training
    regressed footing vs unseen Grandma/Zombie (`2/7` vs shipped `4/7`) -> kept shipped Kim. Confirms V2/V3 require
    7-opponent `train_gauntlet.py`.
- **7-opponent `train_gauntlet.py` (`--stage match --models models/v3`, `--reset-critic --no-cut-bootstrap --value-huber 10 --vloss-guard 10`, 1,568 rings, 30 min each):**
  - **`gauntlet_trump_v2`** (749 iters, 30m15s, ~16k sps, 0 NaN, 0 critic divergence; `--hit-w 2.5 --head-mult 1.4 --head-aim-w 0.05 --seek-w 0.40 --fall-penalty 18 --daze --block-w 0.25 --reset-std 0.30 --max-std 0.38 --lr 2e-4`):
    C MuJoCo 4.1.0 `exam_v2.py` (`--trials 12 --rounds 4 --skip-heldout` vs 7 shipped opponents): **3/7** (same lines passed as shipped, strict offensive upgrade with zero fall regression):
    - `footing`: **PASS `0.00 falls/min`** across all 7 opponents (solved the `1.33/min` regression of 2026-12-02 `n41_trump` / `n41f_trump`).
    - `attack`: **`0.11/s at 2.1 m/s, 58% head`** (**2.2x** shipped `0.05/s at 1.6 m/s, 41% head`), landing on all 7 opponents (`0.33/s at 3.0 m/s 100% head` vs Nick, `0.18/s at 2.6 m/s 88% head` vs Kim, `0.02/s` vs Grandma where shipped was `0.00/s`).
    - `guard`: **PASS 58%** (`0.29 blocks/s` vs shipped `0.19/s`); `chin`: **PASS `0.00 legs/min`** (eliminated `1.33/min` dazed falls vs Zombie); `getup` / `carry-on`: `5/12`, `2/5` (identical to shipped).
    - **Promoted:** `gauntlet_trump_v2/latest_trump.onnx` -> `Assets/_Project/RL_Models/Trump/match.onnx` (`1x103 -> 1x21` verified).
  - **`gauntlet_kim_v3`** (764 iters, 30m15s, ~16.2k sps, 0 NaN, `--weights sokol=2 --hit-w 2.2 --head-aim-w 0.04 --seek-w 0.35 --fall-penalty 18 --daze --block-w 0.25 --reset-std 0.28 --max-std 0.36 --lr 2e-4`):
    C MuJoCo 4.1.0 `exam_v2.py`: **3/7 vs shipped 4/7** -> **rejected by anti-regression gate (kept shipped Kim)**. Attack volume jumped **7.7x** (`0.09 -> 0.69/s`, `2.84/s at 4.1 m/s` vs Grandma, `1.73/s at 4.2 m/s` vs Matt), `0.00 falls/min` vs 6 of 7 opponents, and getting up rose `10/12 -> 12/12`, but Sokol footing worsened (`0.67 -> 1.33/min`) and carrying on dropped `9/10 -> 8/12` (needs handover bank starts `--handover` + higher Sokol weight to fix Sokol without losing carry-on).
  - `gauntlet_kim_v3b` (stopped early at iter 310 / 24 min): `--slow-v 4.0` + `--handover-yaw 3.14 --handover-share 0.35` collapsed hits (`0.03/s`) and raised falls (`38-50%`); kept shipped Kim.

## 2026-12-09, Bob 4-Way Movement Recovery + 2P Sparring (`bob_4way_final`, 8/8 PASS & promoted)
- **Root cause diagnosed from live 2P playtest:** `bob_cmu_amp` (`--amp-w 0.25`) degraded lateral & backward footwork (`move_back` FAIL `0.996 m/s`, `move_strafe` FAIL `0.837 m/s`, `move_fwd` `0.277 m/s`) because CMU boxing mocap clips (`13_17`, `13_18`, `15_13`) contain forward/stationary shadowboxing with zero lateral sidestepping, so the AMP discriminator penalized hip/ankle lateral abduction. Meanwhile Bob's `fatigue_j = 8000` drained to `TIRED` (`55%` tank) after 35 s of standing guard.
- **Fixes:**
  1. `Training/envs/player.py`: added 55% pure cardinal 4-way movement command sampling (fwd/back/left/right matching WASD/Arrows), raised in-range move share (`20% -> 35%`), boosted moving `r["track"]` with linear `(v_err - 0.15)` anti-stall penalty, and doubled idle power penalty.
  2. Raised `fatigue_j` (`8000 -> 18000`) in both `Training/models/player/bob_policy_config.json` and `Assets/_Project/Agents/Player/Bob/config.json`.
  3. `PlayerCommandInput.cs`: moved hardware keyboard polling to `Update()` (cached for 200 Hz `FixedUpdate`); `HudView.Board.cs`: human players now show `P1`/`P2` badges instead of `BOT`.
- **Ablations & final run:**
  - `bob_cmu_move_a` (20 m bag, `--amp-w 0.10`) & `bob_cmu_move_b` (25 m spar, `--amp-w 0.08`): recovered `move_fwd` (`0.126`) & `move_back` (`0.147-0.179`), confirming AMP still fought lateral strafe (`move_strafe`/`move_strafe_r` failed).
  - `bob_4way_spar` (20 m spar from `bob_9h_a_bag_form`, old critic): suffered `-104` critic shock; still climbing at iter 648.
  - **`bob_4way_final` (30 m, 1,149 iters `5100 -> 6249`, `bob_spar.xml`, 1,024 rings = 2,048 sparring Bobs, warm-started from `bob_9h_b_mirror_spar` with freshly reset critic, no AMP conflict, full CMU joint shaping in `player.py`):** `26-28k sps`, `0 NaN`, `ret 2089`, `len 11.8-12.0 s`, `fall 0.01`, `v_err 0.20 m/s`, `face 0.09 rad`, `un_cmd 0.00-0.01`.
- **C MuJoCo 4.1.0 exam (`Training/tools/player_c.py` — 8/8 PERFECT PASS on `bob_4way_final/model_006200.pt`):**
  - `balance`: **UP**, `move_fwd`: **UP** (`0.104 m/s`), `move_back`: **UP** (`0.146 m/s`), `move_strafe`: **UP** (`0.138 m/s`), `move_strafe_r`: **UP** (`0.131 m/s`)
  - `punch_l`: **UP** (`4.84 m/s`), `punch_r`: **UP** (`8.56 m/s`), `guard`: **UP**
  - (`latest.pt` / iter 6249 also passed 8/8 on `player_c.py`, but tripped Green Bob on Beat 6 of live 2P PlayMode; `model_006200.pt` passed **4/4 PlayMode** with 0 falls: `sep 1.96 -> back 3.26 -> pocket 1.48`, `red=1 green=1 head=1 peak=7.30 m/s`, and **106/106 EditMode**.)
- **Promoted:** `bob_4way_final/model_006200.pt` -> `Assets/_Project/RL_Models/Player/Bob/policy.onnx`.

## 2026-12-09 16:59, realism pass 2 staged runs (owner: "do all")
- `realism2_{matt,zombie,kim,trump,nick,sokol}` from `Training/queues/queue_realism2_staged.json`: each from its shipped
  match brain (`tools/onnx_to_pt.py`), against the other seven shipped brains, 30 min, `--hit-min-v 2.5 --smother-w 0.3
  --smother-m 0.85 --guard-w 0.15 --blade-w 0.08 --circle-w 0.1 --combo-w 0.1 --stall-w 0.08`, CMU-mocap AMP 0.25;
  Kim with `--head-mult 2.0 --head-aim-w 0.15` (the others 1.4 / 0.05).
- The runner started Matt at 16:59 while another session's `bob_4way_final` held the GPU (99%): held the queue, killed
  it (log `realism2_matt.aborted.log`), restarted 17:09 once no other trainer had run for 60 s. Throughput ~4,700 sps
  (AMP and seven opponents; the MuJoCo viewer costs 2-3%), so ~220 iterations a run.
- Exam: `tools/exam_v2.py --rounds 4 --trials 12 --hit-min-v 2.5` with the shipped get-up brain, against the shipped
  match brain under the same rules (`logs/exams/realism2_shipped.json`). Gate: no exam line lost, head share no more than
  0.02 lower, close share (pelvises under 0.75 m) no more than 0.02 higher.

  | boxer | lines | hits/s | head share | close share | gap | verdict |
  |---|---|---|---|---|---|---|
  | Matt | 3/7 -> 4/7 (+attack) | 0.12 -> 1.15 | 0% -> 0% | 33% -> 14% | 0.78 -> 0.86 m | **promoted** |
  | Zombie | 4/7 -> 4/7 (+attack, -getting up) | 0.23 -> 1.01 | 94% -> 68% | 39% -> 25% | 0.77 -> 0.82 m | keep shipped |
  | Kim | 5/7 -> 3/7 (-footing, -carrying on) | 0.08 -> 0.04 | 15% -> 7% | 33% -> 29% | 0.78 -> 0.83 m | keep shipped |
  | Trump | 3/7 -> 2/7 (-footing) | 0.05 -> 0.05 | 92% -> 62% | 79% -> 67% | 0.67 -> 0.70 m | keep shipped |
  | Nick | 4/7 -> 4/7 | 0.86 -> 1.60 | 61% -> 54% | 59% -> 47% | 0.72 -> 0.77 m | keep shipped (head only) |
  | Sokol | 5/7 -> 5/7 (+attack, -carrying on) | 0.24 -> 0.90 | 0% -> 0% | 42% -> 34% | 0.76 -> 0.81 m | keep shipped |

- Every run fought further apart and (but Kim and Trump) threw more, so the smother/circle terms work; but 30 min
  of fine-tuning under the new reward cost each boxer a line or head share. The stronger head reward did not help Kim.
  Nick's brain fails on head share alone (`checkpoints/realism2_nick/latest_nick.onnx`, if wanted by hand).
- Next, if wanted: longer runs (2 h) for the five, or a lower `--smother-w` so the head and get-up skills are kept.
- Rewatched in the local WebGL build v261210 (`publish_webgl.ps1 -NoPublish`, EditMode 106/106): the promoted Matt
  landed 70 of 73 in round 1 v Zombie, every one a right to the body at ~10 N-s, leaning back at arm's length, Zombie
  throwing once. Range is better, but a near-100% body pump is not boxing: the exam's attack line rewards it. Kim v
  Sokol: Sokol landed 14 of 27 (52%) and dropped Kim twice in 13 s with 10 N-s body shots. Consider reverting Matt
  (`git checkout Assets/_Project/RL_Models/Matt/match.onnx`) or adding a landed-share and head-share floor to the gate.

## 2026-12-09 21:24, realism pass 3 overnight runs (owner: "teach them to miss", 9 h budget)
- Owner then had all six `realism2_*` brains copied into `Assets/_Project/RL_Models/<Name>/match.onnx` (uncommitted;
  five of them failed the realism2 gate). `models/v3` (the exam's "shipped") still holds the committed brains.
- New terms (`envs/boxing.py`, off by default): `--guard-pose-w` (idle hands and trunk held at the CMU guard pose,
  `clips/guard_pose.json` from `tools/guard_pose.py`: slowest 30% of frames with both elbows past 1.0 rad, 2,134 of
  7,155), `--accuracy-w` / `--accuracy-cap` (penalty on landed hits while the 10 s landed/thrown share is above the cap).
  `tools/exam.py` now counts throws the game's way (glove closing on head or body at >= 3.5 m/s, 0.35 s per hand) and
  reports `thrown_per_s` and `landed_share`.
- `Training/queues/queue_realism3_staged.json`: each from its shipped brain against the other seven, 2 h (Trump 1 h),
  base flags as realism2 plus `--head-mult 2.0 --head-aim-w 0.10 --guard-w 0.1 --accuracy-w 0.5 --accuracy-cap 0.45`.
  Changed during the night: `--guard-pose-w` 0.15 (Sokol) -> 0.4 (gpose sat at ~4% of its maximum); after Sokol,
  `--head-mult 3.0 --head-aim-w 0.20 --accuracy-w 1.0` for Nick on; after Matt, `--smother-w 0.15` for Zombie on (both
  first runs fled to range, close share 42 -> 9% and 33 -> 1%).
- Gate (`exam_v2 --rounds 4 --trials 12 --hit-min-v 2.5` v `logs/exams/realism3_shipped.json`): lines >= shipped and
  none lost; landed share <= 50%; head share >= min(25%, shipped + 5 pts) when shipped is under 25%, else >= shipped
  - 2 pts; close share <= shipped + 2 pts.

  | boxer | lines | hits/s | landed share | head share | close share | verdict |
  |---|---|---|---|---|---|---|
  | Sokol | 5/7 -> 4/7 (-carrying on) | 0.24 -> 0.23 | 59% -> 66% | 0% -> 2% | 42% -> 9% | keep |
  | Matt | 3/7 -> 3/7 | 0.12 -> 0.17 | 83% -> 77% | 0% -> 0% | 33% -> 1% | keep |
  | Nick | 4/7 -> 5/7 (+under pressure) | 0.86 -> 2.08 | 35% -> 60% | 61% -> 58% | 59% -> 49% | keep |
  | Zombie | 4/7 -> 4/7 (+attack, -getting up) | 0.23 -> 0.85 | 91% -> 95% | 94% -> 76% | 39% -> 55% | keep |
  | Trump | 3/7 -> 2/7 (-footing) | 0.05 -> 0.11 | 33% -> 26% | 92% -> 72% | 79% -> 77% | keep |
  | Kim | 5/7 -> 3/7 (-footing, -carrying on) | 0.08 -> 0.19 | 23% -> 51% | 15% -> 0% | 33% -> 25% | keep |

- Nick aborted at iteration 611 (critic value loss 10x baseline); judged on the iteration-600 save. All others ran to time.
- Findings: the accuracy term does not lower landed share (only Trump's fell). It taxes the hits that land and gives
  nothing for throwing, so the cheapest answer is to throw less, not to throw more that miss. Next try: reward throws
  (closing glove speed at range) or charge per unanswered landed streak, and weigh a miss-on-a-blocking-opponent case.
  The head reward at 3x did not hold head share against the stronger hit pull. Halving `--smother-w` brought close
  range back (Zombie 55%). Nick (`checkpoints/realism3_nick/latest_nick.onnx`) is the best by hand: +1 line, 2.4x the
  hits, head share 1 pt short, landed 60%.

## 2026-12-10 11:30, realism pass 4 pilot on Matt (`realism4_matt_pilot`, 30 min) — rejected by gate
- **Setup:** new Realism Pass 4 terms in `Training/envs/math3d.py` + `Training/envs/boxing.py` (`--throw-w 0.15
  --unanswered-decay 0.75 --head-share-w 0.6 --head-share-floor 0.50`, dropping `--accuracy-w`), `--smother-w 0.15
  --guard-pose-w 0.35 --head-mult 2.5 --head-aim-w 0.15 --median-grad-clip 5.0`, 1,568 rings against all 7 shipped
  opponents, CMU-AMP 0.25, 0.50 h (`Training/logs/realism4_matt_pilot.log`).
- **Training curve:** 198 iters (~7.45M steps, ~4,050 sps, 0 NaN, 0 critic divergence, viewer attached). Training
  `landed_share` dropped to **46.1%** (iter 197), `repeat_share` **38.8%**, `hit_speed` **4.40 m/s**, falls dropped
  from 32-35% to **1-5%**; `head_share` stayed **0%**.
- **C MuJoCo 4.1.0 exam (`exam_v2.py --models models/v3 --only matt --rounds 4 --trials 12 --hit-min-v 2.5`,
  `Training/logs/exams/realism4_matt_pilot.json`) vs shipped & realism3 Matt:**

  | run | lines | hits/s | hit speed | landed share | head share | close share | mean gap | verdict |
  |---|---|---|---|---|---|---|---|---|
  | shipped Matt | 3/7 | 0.12 | — | 83% | 0% | 33% | 0.78 m | baseline |
  | `realism3_matt` (2 h) | 3/7 | 0.17 | — | 77% | 0% | 1% | — | keep shipped |
  | `realism4_matt_pilot` (30 m) | 3/7 | 0.10 | 4.2 m/s (5.1-6.7 landed) | **73%** (33-50% vs Kim/Nick/Sokol) | 0% | **5.1%** | 0.87 m | **reject (keep shipped)** |

- **Findings:** Realism Pass 4 improved range (`close_share` 33% -> 5.1%, `mean_gap` 0.87 m without fleeing) and cut
  landed share vs active opponents (33% vs Sokol, 40% vs Nick, 50% vs Kim; 46% in training), with crisp 5.1-6.7 m/s
  shots and `0.00 falls/min` footing. However, **head share stayed 0%** because Matt's warm-start policy throws at body
  height (>25 cm below head), outside `head_aim_w`'s 25 cm radius, so `head_share_w` penalized body shots without giving
  a smooth gradient to lift punches to chin height. Next fix: widen `head_aim_w` to a smooth height/distance funnel (as in
  `envs/player.py`) and raise `--body-mult 0.4` before queueing the full 2 h `queue_realism4_staged.json` runs.

## 2026-12-10 12:55, realism pass 4b pilot on Matt (`realism4b_matt_pilot`, 30 min) — solved landed share (36.9%), 0% head
- **Setup:** replaced hard `< 25 cm` cutoff in `head_aim_w` with two-scale smooth Gaussian funnel `head_aim_funnel`
  (`Training/envs/math3d.py`, 45 cm + 15 cm scales), `--body-mult 0.35 --head-mult 3.0 --head-aim-w 0.25
  --head-share-w 0.4 --throw-w 0.15 --unanswered-decay 0.75 --smother-w 0.15 --guard-pose-w 0.35 --amp-w 0.25
  --median-grad-clip 5.0`, 1,568 rings, 0.50 h (`Training/logs/realism4b_matt_pilot.log`).
- **Training curve:** 203 iters (~7.64M steps, ~4,150 sps, 0 NaN, 0 critic divergence). Training `landed_share` hit
  **30.7%**, `hits_per_s` climbed to **0.34/s**, `falls` dropped to **1.1%**, `head_share` cracked non-zero (`3.6%` at
  iter 200) right at the 30-min mark.
- **C MuJoCo 4.1.0 exam (`Training/logs/exams/realism4b_matt_pilot.json`) vs shipped, realism3 & realism4 Matt:**

  | run | lines | hits/s | thrown/s | landed share | head share | guard | close share | mean gap | verdict |
  |---|---|---|---|---|---|---|---|---|---|
  | shipped Matt | 3/7 | 0.12 | ~0.14 | 83% | 0% | pass | 33% | 0.78 m | baseline |
  | `realism3_matt` (2 h) | 3/7 | 0.17 | ~0.22 | 77% | 0% | pass | 1% | — | keep shipped |
  | `realism4_matt_pilot` (30 m) | 3/7 | 0.10 | 0.14 | 73% | 0% | 43% | 5.1% | 0.87 m | reject |
  | `realism4b_matt_pilot` (30 m) | 3/7 | **0.43** | **1.18** | **36.9%** | 0% | **55%** | **5.2%** | **0.86 m** | **reject (head 0%)** |

- **Findings:** **Breakthrough on "teach them to miss"**: `realism4b` is the first run to hit pro-level accuracy
  (**36.9% landed share**, down from 83% shipped / 77% realism3) while multiplying output **3.6x** (`0.12 -> 0.43/s`),
  boosting guard to **55%** (`0.01 head taken/s`), keeping `0.00 falls/min` footing and `0.00 legs/min` chin, and holding
  clean boxing range (`5.2%` close share, `0.86 m` gap). Only `head_share` stayed 0% in deterministic eval because
  Matt's warm start (`match_matt.pt`) is entrenched at body height. Next: run a 30 m pilot on **Nick** (already 61%
  head) to confirm full gate pass on head-throwing boxers, and break Matt/Sokol's body-only basin with a short
  head-only heavy-bag warm-up before gauntlet fine-tuning.

## 2026-12-10 13:36, realism pass 4b pilot on Nick (`realism4b_nick_pilot`, 30 min) — passed landed/head/range/pressure, 1 footing line short
- **Setup:** exact same `realism4b` settings as Matt (`--body-mult 0.35 --head-mult 3.0 --head-aim-w 0.25` smooth funnel,
  `--head-share-w 0.4 --throw-w 0.15 --unanswered-decay 0.75 --smother-w 0.15 --guard-pose-w 0.35 --amp-w 0.25
  --median-grad-clip 5.0`), 1,568 rings, 0.50 h (`Training/logs/realism4b_nick_pilot.log`).
- **Training curve:** 203 iters (~7.64M steps, ~4,184 sps, 0 NaN, 0 critic divergence — fixed `realism3_nick`'s critic
  abort). Final training: `hits/s 1.33/s` at `4.7-4.8 m/s`, `head_share 58.2-59.1%`, `landed_share 40.1-41.6%`,
  `falls 2.1%`.
- **C MuJoCo 4.1.0 exam (`Training/logs/exams/realism4b_nick_pilot.json`) vs shipped & realism3 Nick:**

  | run | lines | hits/s | landed share | head share | close share | guard | footing | verdict |
  |---|---|---|---|---|---|---|---|---|
  | shipped Nick | 4/7 | 0.86 | 35% | 61% | 59% | pass | pass | baseline |
  | `realism3_nick` (2 h, aborted it 611) | 5/7 (+pressure) | 2.08 | 60% (FAIL) | 58% (FAIL) | 49% | pass | pass | keep shipped |
  | **`realism4b_nick_pilot` (30 m)** | **4/7** (+pressure, -footing) | **1.64** (4.8 m/s) | **45.0% (PASS)** | **59% (PASS)** | **51.3% (PASS)** | **63% (PASS)** | FAIL (1.0/m Kim, 1.33/m Sokol; 0.00 vs 5/7) | **keep shipped (footing polish next)** |

- **Findings:** First realism brain to pass **all four realism criteria at once** in C MuJoCo 4.1.0: `landed_share`
  **45.0%** (`<= 50%`), `head_share` **59%** (`>= 59%`), `close_share` **51.3%** (`<= 61%`), and `under pressure`
  **PASS** (`0.41/s` vs Sokol, mark `0.25/s`), with `1.64 hits/s` at `4.8 m/s`, `63%` guard, and `0.00 legs/min` chin.
  Only `footing` slipped against Kim (`1.00/min`) and Sokol (`1.33/min`). Next: 30-min polish resuming from
  `realism4b_nick_pilot/latest_nick.pt` with `--weights sokol=2 kim=2 --fall-penalty 26` to lock in `5/7` lines + full
  realism gate pass and promote Nick.

## 2026-12-10 14:31, realism pass 4b Nick footing polish (`realism4b_nick_polish`, 30 min) — best realistic Nick (38.5% landed, 68% head, 0.00/m vs 6/7)
- **Setup:** resumed `checkpoints/realism4b_nick_pilot/latest_nick.pt` with `--weights sokol=2 kim=2 --fall-penalty 26
  --lr 1.5e-4 --reset-std 0.24 --max-std 0.30 --reset-critic --no-cut-bootstrap --value-huber 10 --vloss-guard 10
  --median-grad-clip 5.0` and all `realism4b` terms, 1,568 rings, 0.50 h (`Training/logs/realism4b_nick_polish.log`).
- **Training curve:** 199 iters (~7.49M steps, ~4,120 sps, 0 NaN, 0 critic divergence). Final training: `hits/s 1.14-1.22/s`
  at `4.7-4.8 m/s`, `head_share 57.7-58.1%`, `landed_share 34.4-37.5%`, `smother 0.43`.
- **C MuJoCo 4.1.0 exam (`Training/logs/exams/realism4b_nick_polish.json`) vs shipped, realism3 & realism4b pilot Nick:**

  | run | lines | hits/s | landed share | head share | close share | guard | getting up | footing | verdict |
  |---|---|---|---|---|---|---|---|---|---|
  | shipped Nick | 4/7 | 0.86 | 35% | 61% | 59% | pass | pass | pass | baseline |
  | `realism3_nick` (2 h, aborted) | 5/7 | 2.08 | 60% FAIL | 58% FAIL | 49% | pass | pass | pass | reject |
  | `realism4b_nick_pilot` (30 m) | 4/7 | 1.64 (4.8 m/s) | 45.0% PASS | 59% PASS | 51.3% PASS | 63% | 9/12 FAIL | Kim 1.0, Sokol 1.33 | reject |
  | **`realism4b_nick_polish` (30 m)** | **4/7** | **1.56 (4.9 m/s)** | **38.5% PASS** | **68% PASS** | **56.4% PASS** | **72% PASS** | **12/12 (1.6 s) PASS** | **0.00/m vs 6/7** (Sokol 1.33/m) | **keep shipped (strict gate); best by hand** |

- **Findings:** Eliminated Kim falls completely (`1.00 -> 0.00/min`), lifted `head_share` to **68%** (+7 pts over shipped),
  tightened `landed_share` to **38.5%**, raised `guard` to **72%**, and hit **12/12 (100%)** getting up in `1.6 s`.
  Only Sokol footing (`1.33/min`) prevented an automatic `5/7` gate pass, so shipped `Nick/match.onnx` is preserved by
  the strict anti-regression gate (`checkpoints/realism4b_nick_polish/latest_nick.onnx` ready for manual promotion or a
  final Sokol-weighted pass).

## 2026-12-14 20:44 – 2026-12-15 06:19, realism pass 4c overnight 10 h campaign (owner: "1. yes 2. yes 3. promot regardless")
- **Setup:** 11-job unattended queue (`Training/logs/queue_realism4c.json`, 9h35m total, 0 NaN, 0 critic divergence, RTX 2060, Unity closed, TensorBoard + MuJoCo viewer attached). Warm starts rebuilt from `Assets/_Project/RL_Models/*/match.onnx` via `tools/onnx_to_pt.py`.
  - Block 1 (`0.50 h` each): head-only warm-up (`--body-mult 0.0 --head-mult 4.5 --head-aim-w 0.50 --head-share-w 0.8 --head-share-floor 0.70`) for Matt and Sokol against Grandma/Grandpa/Trump to break their `0%` head-shot basin.
  - Block 2 (`1.00–1.50 h` each): full 7-opponent `realism4b` gauntlet (`--hit-min-v 2.5 --throw-w 0.15 --unanswered-decay 0.75 --head-share-w 0.4 --guard-pose-w 0.35 --amp-w 0.25 --median-grad-clip 5.0`) tailored per boxer.
  - Block 3 (`0.50 h` each): peer-realism sparring polish for Matt and Nick against the newly trained Block 2 `realism4c_*` roster.
  - Block 4 (`tools/finish_realism4c.py`): promoted all 6 trained brains into `Assets/_Project/RL_Models/{Matt,Nick,Sokol,Zombie,Kim,Trump}/match.onnx` and synced `brains_manifest.json`.
- **Final training metrics (10/10 runs exit 0):**

  | run | iters | hrs | sps | hits/s | speed | landed% | head% | falls% | smother |
  |---|---|---|---|---|---|---|---|---|---|
  | `realism4c_matt_headbag` | 400 | 0.49 | 8,593 | 0.19 | 3.3 m/s | 17.1% | **27.5%** | 19.2% | 0.22 |
  | `realism4c_sokol_headbag` | 410 | 0.50 | 9,030 | 0.41 | 3.5 m/s | 23.0% | **27.7%** | 6.6% | 0.25 |
  | `realism4c_nick` | 610 | 1.48 | 4,724 | **1.37** | **4.6 m/s** | **42.5%** | **66.1%** | 13.1% | 0.38 |
  | `realism4c_matt` | 600 | 1.48 | 4,659 | 0.38 | 3.4 m/s | **24.0%** | **10.4%** | **8.8%** | **0.21** |
  | `realism4c_sokol` | 540 | 1.25 | 4,579 | **0.58** | 3.7 m/s | **30.3%** | **34.2%** | **7.0%** | 0.28 |
  | `realism4c_zombie` | 550 | 1.25 | 4,626 | **1.32** | **4.6 m/s** | 72.6% | **76.9%** | **3.6%** | 0.27 |
  | `realism4c_kim` | 430 | 1.00 | 4,593 | 0.12 | 3.9 m/s | **33.2%** | 0.0% | 42.1% | 0.24 |
  | `realism4c_trump` | 430 | 0.98 | 4,731 | 0.19 | 3.5 m/s | **21.3%** | **58.9%** | 42.0% | 0.54 |
  | `realism4c_matt_spar` | 210 | 0.48 | 4,850 | 0.28 | 3.4 m/s | **20.3%** | 7.2% | 17.7% | 0.22 |
  | `realism4c_nick_spar` | 210 | 0.48 | 4,626 | 1.14 | 4.4 m/s | **38.6%** | **74.2%** | 28.3% | 0.40 |

- **Key breakthroughs:**
  - **Sokol** broke `0%` head share completely (`0% -> 34.2% head`, `30.3%` pro-range accuracy, `0.58 hits/s`, `7.0%` falls).
  - **Matt** broke `0%` head share (`0% -> 27.5%` headbag, `10.4%` gauntlet, `24.0%` landed, `0.21` smother).
  - **Nick** reached `74.2%` head share and `38.6%` landed share after peer sparring (`realism4c_nick` also hit `1.37/s` at `13.1%` falls).
  - **Zombie** cut landed share from `91–95%` to `72.6%` with `76.9%` head and `3.6%` falls.
  - **Kim** (`0.0%` head, `42.1%` falls) and **Trump** (`42.0%` falls) still need a dedicated headbag + low-LR stability pass.
  - Note: `finish_realism4c.py`'s automated `exam_v2.py` call needed `--models models/v3` (fixed afterwards); all 6 brains were promoted and `brains_manifest.json` synced cleanly.

## 2026-12-15, C MuJoCo 4.1.0 baseline exam on promoted `realism4c` roster
- **Exam (`Training/logs/exams/realism4c_promoted.json`, `--models models/v3 --rounds 4 --trials 12 --hit-min-v 2.5 --skip-heldout` against the promoted `realism4c` roster + shipped Grandma/Grandpa, 943 s CPU):**

  | boxer | lines | hits/s | landed% | head% (hit-wt) | close% | gap | worst footing | getting up | carrying on |
  |---|---|---|---|---|---|---|---|---|---|
  | Kim | 3/7 | 0.26 | 100.3% | 1.8% | 40.2% | 0.81 m | FAIL 3.00/m | pass 10/12 | FAIL 6/10 |
  | Matt | 2/7 | 0.22 | 21.3% | 3.2% | 15.4% | 0.83 m | FAIL 1.33/m | FAIL 9/12 | FAIL 6/9 |
  | Nick | 4/7 | 1.56 | 50.9% | 89.9% | 46.8% | 0.77 m | FAIL 2.67/m | pass 11/12 | FAIL 2/11 |
  | Sokol | 3/7 | 0.88 | 49.0% | 76.6% | 29.2% | 0.84 m | FAIL 0.33/m | pass 10/12 | FAIL 7/10 |
  | Trump | 1/7 | 0.20 | 20.9% | 72.4% | 57.5% | 0.74 m | FAIL 11.00/m | FAIL 7/12 | FAIL 1/7 |
  | Zombie | 3/7 | 1.44 | 82.9% | 75.4% | 34.3% | 0.80 m | FAIL 1.00/m | FAIL 7/12 | FAIL 4/7 |

- **Takeaways:** Sokol (`76.6%` head, `49.0%` landed, `0.33/m` worst falls) and Nick (`89.9%` head, `50.9%` landed) show the strongest boxing realism, while **Trump** (`11.00 falls/m` vs Sokol, `1/7` carry-on) and **Kim** (`3.00 falls/m`, `1.8%` head, `0.00/s` vs Matt) are the top priorities. Owner rule recorded in `AGENTS.md`: **pure RL training only** (no mocap/AMP imitation).

## 2026-12-15 15:41 – 16:48, pure-RL Trump & Kim + `--mirror-aug`/`--sym-coef` test (`purerl_trump`, `purerl_kim`) — rejected (both kept)
- **Setup:** Pure RL (zero `--amp`, zero `--guard-pose-w`), wired `--mirror-aug 0.5 --sym-coef 0.05` into `Training/train_gauntlet.py` (`--stage match --models models/v3 --num-envs 1568 --randomise 0.15 --fall-penalty 28 --hit-min-v 2.5 --lr 1.5e-4 --reset-critic --no-cut-bootstrap --value-huber 10 --vloss-guard 10 --median-grad-clip 5.0`), 30 min (`0.50 h`) each from pre-`realism4c` stable `checkpoints/onnx/match_{trump,kim}.pt` against the promoted `realism4c` roster, TensorBoard + leashed viewer active.
- **C MuJoCo 4.1.0 exam (`Training/logs/exams/purerl_trump_kim.json` vs `realism4c_promoted.json`):**

  | boxer / run | lines | hits/s | landed% | head% | close% | gap | worst footing | getting up | carrying on | verdict |
  |---|---|---|---|---|---|---|---|---|---|---|
  | Trump (`realism4c`) | 1/7 | 0.20 | 20.9% | 72.4% | 57.5% | 0.74 m | FAIL 11.00/m | 7/12 | 1/7 | baseline |
  | Trump (`purerl_trump`) | **2/7** (+chin) | 0.10 | 21.6% | 58.3% | 61.3% | 0.74 m | FAIL **4.33/m** | 6/12 | 2/6 | **reject (keep)** |
  | Kim (`realism4c`) | 3/7 | 0.26 | 100.3% | 1.8% | 40.2% | 0.81 m | FAIL 3.00/m | 10/12 | 6/10 | baseline |
  | Kim (`purerl_kim`) | 3/7 | 0.04 | 59.4% | 0.0% | 33.7% | 0.87 m | FAIL 9.33/m | 11/12 | 4/11 | **reject (keep)** |

- **Root cause diagnosed (important pure-RL finding for task P3):**
  - On iteration 0, `--sym-coef 0.05 --mirror-aug 0.5` collided with the resumed **asymmetric orthodox bladed stance** (`kl 34.49` on iter 0!), tearing footing apart immediately (`down 0% -> 48-68%` on Trump, `0% -> 85%` on Kim) and slamming adaptive `lr` to `1.0e-5` so neither boxer could recover in 30 min. Bilateral symmetry regularisation conflicts with warm-started bladed boxing stances (`--blade-w`); reserve `--mirror-aug`/`--sym-coef` for symmetric Footwork or from-scratch runs without a fixed orthodox/southpaw warm start.
  - Also noted: CUDA step-graph capture fell back to eager stepping (`~4.3k sps`) due to an unpinned CPU-to-CUDA copy during capture.
- **Decision:** Neither brain promoted; next pure-RL pass on Trump & Kim should drop `--mirror-aug` and `--sym-coef` (`0.0`) so iter-0 KL stays clean.

## 2026-12-15 17:00, Rachel (new boxer, Zombie's slot): queue_rachel (owner: "build + train overnight")
- Body `models/v3/rachel_*` (1.65 m, 55.1 kg with gloves, women's de Leva masses, strength 0.71, speed 1.05), infighter
  style (Timmy's, power 1.4). Rules as Kim's: speed limit, fatigue 8 kJ, hit_push 0.6, stagger 5, hurt_full 400, drain 0.0025,
  `rules_match.blend_steps` 15. Zero-action hold in C MuJoCo 4.1.0: up for 5.00 s.
- Queue `logs/queue_rachel.json` (every job `defaults: false`, so no `--amp` is injected; pure RL, no style judge, no clip starts):
  `rachel_fw` footwork from Kim's shipped `policy.onnx` (1 h cap) -> footwork exam, reference trajectory and 25-episode
  falls -> `rachel_up` get-up from Kim's get-up brain beside frozen Matt (`--fade-above 0.45 --unaided-share 0.3 --done-when 0.8`,
  1.25 h) -> hand-over bank -> `rachel_match` gauntlet against the seven shipped match brains from Kim's `realism4c` match brain
  (purerl flags; body 0.7 / head 2.0, seek 0.45, smother 0.10 at 0.60 m, hand-over share 0.5, blend 15; 2.5 h) ->
  `exam_v2 --only rachel` with `logs/exams/book_rachel.json`. Started after the `purerl_trump_kim` runner exits.
- Not yet promoted: `MjRetrofit.Promote("rachel", "rachel_fw")` and `PromoteBoxing("rachel", "rachel_match", "rachel_up")`
  only after the exam, then MjParity/MjGate, `brain_manifest.py --record`, and her portrait (dev `portraits`).
- **17:20 update (owner cut it to 1 hour, then "see her in the game"):**
  - Footwork training on this PC is broken for her: `train_box --stage footwork` hits `[abort] NaN` at iteration 2-4 both
    warm (Kim's `policy.onnx`, iter-0 `kl 251`) and fresh (`--init-std 0.3`, iter-0 `kl 0.014`); CPU MuJoCo random-action
    stress of `rachel_solo.xml` is clean, so the NaN is in the Warp footwork path, not the body. Open task.
  - Shipped footwork brains on her body (`footwork_c.py --exam`, C MuJoCo 4.1.0): Kim's stand **0%** (falls), Trump's stand
    100% / turn 50%, **Nick's passes all four** (12 episodes: stand 100%, walk off 0.02 m/s, turn 100%, joints 0.44), 0/25 down
    in the falls test. Nick's `policy.onnx` ships as hers (`checkpoints/rachel_fw_nick`), no training.
  - `rachel_up` (Kim's get-up beside frozen Matt, 489 it): from the floor 38-57%, **unaided 0%**, help 0.28 at the end. Exported
    by hand at 103 inputs, actor only (`tools/export_getup.py` still builds a 100-input net: bug).
  - Hand-over bank skipped: it keeps only unaided rises, so at 0% it would run 9,000 CPU episodes and save nothing.
  - Match from Kim's brain: `down 87-96%`, 0.04 hits/s, stopped at it 30. Restarted from **Nick's** (`rachel_match_n`,
    0.28 h, no hand-over): iter-0 `kl 1.22`, 0.45-0.5 hits/s, down 46-72% by it 30.
  - `rachel_match_n` ended at it 123 (0.28 h): 0.25 hits/s, down 86% (worse than at it 10). `exam_v2 --only rachel`:
    **2/7** (guard pass 74% stopped, chin pass 0.10/min; footing FAIL 14/min v Trump, attack 0.31/s, under pressure 0.01/s
    v Matt, getting up 0/6, carrying on 0/0).
  - Promoted anyway at the owner's request ("1 hour ... then I want to see her in the game"): `Rachel/policy.onnx` (Nick's),
    `match.onnx` (`rachel_match_n`), `getup.onnx` (`rachel_up`), all `experimental` in the manifest (`--check` OK, 29).
    First Arena bout: Matt KO R1 0:41; Rachel 0/2 thrown, 7 blocked, down twice. Mesh, HUD name and corner all render.
- **19:20, footwork NaN found and fixed (every boxer, not only Rachel):** Kim fresh hit it too (abort at it 3-6 in 4 of 6 runs,
  with or without the CUDA graph). A probe on the reward sum: one world's joint `qpos`/`qvel` go NaN in the solver while the
  root position still reads finite, so `fell` (root-only `isfinite`) never resets it and its NaN terms (`track`, `yaw`,
  `arms`, `legs`, `energy`, ...) poison `ep_return`. `envs/footwork.py`: `broken` = any non-finite root, joint position or
  velocity -> falls (reset) and is paid only the fall; per-term stats `nan_to_num`. Seeds 1 and 2 (both aborted before) now
  run 20 iterations clean at 50k sps. `envs/boxing.py` and `envs/getup.py` use the same root-only check: not changed.
- **Overnight (owner: "do all"), `queue_rachel` appended:** `rachel_up2` (get-up from `rachel_up`, 2 h) -> `rachel_bank2`
  (`--n 400`, so at 0% unaided it stops after 2,400 knockdowns) -> `rachel_match2` from `rachel_match_n`, 3.5 h, own critic,
  `--mirror-aug 0 --sym-coef 0` (the 17:00 Trump/Kim finding), hand-over bank only if `rachel_bank2` made one ->
  `exam_v2` 12 trials (`logs/exams/rachel2.json`). Promote only if it beats 2/7. Footwork stays Nick's (passes 4/4).
- **19:50, the same guard in the match and get-up envs (owner: yes):** `envs/boxing.py` `broken` = any non-finite root, joint
  position or velocity of either fighter -> the whole world falls (both reset, no KO bonus, no survivor bootstrap), paid
  only the fall; `envs/getup.py` ends the world and pays 0. Per-term stats `nan_to_num` in both. `MatchEnv`/`GetUpMatchEnv`
  inherit it. CPU probe (NaN put into one world's joint after physics): reward finite, that world done, others not, obs
  finite, in both envs; `test_boxing_env_xcom_and_stall_terms` passes. `rachel_up2` had already imported the old code;
  `rachel_match2` picks it up. Footwork for Rachel stays Nick's (owner: either).
- **Overnight results (owner: "train as needed until 9am"):**
  - `rachel_up2` (resume `rachel_up`, Matt frozen): stopped early at it 3902 (21:17, `--done-when 0.8`). The help faded to
    0.000; Rachel from the floor 84-88%, **unaided 68-95%** (was 0%). Matt beside her: unaided 45-53%.
  - `rachel_bank2`: 400 hand-over states from 917 knockdowns in 30 s (CPU).
  - `rachel_match2` (resume `rachel_match_n`, bank share 0.5, `--mirror-aug 0 --sym-coef 0`, 3.5 h, 1478 it, ~4.8k sps):
    down 86% -> 37% by it 570, hits 0.25 -> 0.80/s. No NaN (the new guard was live).
  - `exam_v2` 12 trials (`logs/exams/rachel2.json`): **5/7** (was 2/7). Footing 0.00 falls/min; attack 1.12/s at 4.3 m/s;
    guard 70%; chin 0.00 legs/min; getting up 12/12 in 1.7 s. Fails: under pressure 0.11/s v Matt (mark 0.25), carrying on
    10/12 (mark 90%).
  - Promoted at 00:55 by copying (Unity closed): `match.onnx` <- `rachel_match2`, `getup.onnx` <- `rachel_up2` (hand export,
    103 obs, actor only; same I/O as before), both `experimental` in the manifest (`--check` OK, 29). Old pair kept in the
    session scratchpad. `rachel_match3` (resume `rachel_match2`, 5 h, then `rachel3.json`) started 00:50 from
    `queue_rachel_am.json`; it replaces `match.onnx` only if it scores higher.
  - `rachel_match3` (resume `rachel_match2`, 5 h, 2218 it): training falls 37% -> 29%, hits v Matt 0.10 -> 0.40/s. Exam
    (`rachel3.json`) **5/7**: attack 1.46/s at 4.9 m/s, under pressure 0.22/s v Matt (mark 0.25), carrying on 9/12, chin
    worst 1.33 legs/min (mark 1.5), still 0 falls.
  - `rachel_match4` (resume `rachel_match3`, Matt weight 2 -> 4, 1.6 h): exam (`rachel4.json`) **5/7** but a different
    5: carrying on 11/12 (passes) and 0.88/s v Matt, yet footing fails (2.0 own falls/min v Matt and v Sokol) and
    Grandpa becomes the hardest opponent (0.44 -> 0.02/s). Over-weighting one opponent made her reckless: rejected.
  - **Promoted at 07:40: `match.onnx` <- `rachel_match3`** (ties `rachel_match2` at 5/7, but twice as close on its fail,
    harder attack against six of seven, no own falls). Manifest `experimental`, `--check` OK. Report:
    `docs/reports/2026-12-16-rachel-overnight.html`. Next: a short run from `rachel_match3` at the old weights with a
    larger hand-over share for carrying on; or accept her at 5/7.


## 2026-12-16 — No ghosts, real ropes, neutral corner (owner: "there should be no ghost and collisions should always be realistic")

- **Rules (owner):** no body ever passes through another. The only exception is a boxer leaving after the result: it
  passes the ropes, and is solid to everything else. Over a count, the boxer still standing walks to a neutral corner
  and is not held over the one down. The ropes are real, so a limp boxer can go through the gaps. The referee is solid
  and gets up with a trained get-up brain.
- **Trainer models:** the four box walls are replaced by 16 rope bodies, each on two sprung slide joints (stiffness
  out 1000 / up 500, critically damped, 2 kg, friction 0.3), plus four posts. Ropes are ct 0 / ca 1|8, so they touch
  bodies only. Done by `tools/real_ropes.py` (47 of 75 models rewritten in place; all compile) and by
  `rig_to_mjcf.ring_xml` for new models. Shove test: 4 of 48 limp falls go out between the ropes, 0 NaN. Stiffness 3000
  acted like a trampoline (bodies thrown back 1 m).
- **`envs/getup.py`:** the partner is solid by default; `--ghost-partner` gives the old behaviour. Knockdown spots
  near the ropes (`--rope-share 0.3`, shoved into them) and beside the other boxer (`--near-share 0.3`, at least
  0.7 m apart); the stand-in opponent can be up to 4 m away (`--opp-far`). Probe: 0 NaN; 118 of 512 at the ropes
  after 1.5 s, 0 through them.
- **`tools/exam.py` getting up:** the other boxer waits in the farther neutral corner, solid; no ghosts.
- **Game:** ghost layers removed (`MjRing`, `MjCrew`, `Referee`); the leaving layer meets everything except the ropes;
  real ropes in Arena and Melee (`RopeFlex` draws them from the bodies); `MjBrain.ToNeutralCorner` / `NeutralCorner`.
- **PlayMode (related tests only):**
  - `RefereeTests` 3/3, including `RefereeBreaksAClinchSolid` (never a ghost).
  - `MjCollisionTests`:
    - `TwoBoxers`: deepest 5.8 cm on their feet and 5.2 cm with one down; 0 ghost overlap; 26 of 2504 steps over 3 cm.
    - `ALayerChanged`: passes.
    - `EightBoxers`: **fails**, because the melee ended (everyone counted out) after 1230 of 2500 control steps. Its
      overlap numbers are fine: 4.5 cm deepest, 0 ghost. The shipped get-ups cannot rise among solid bodies yet.
  - New `RingRulesTests`:
    - `TheRopesAreBodiesOnSprings`: passes (16 bodies, 32 joints, finite).
    - `OverACountTheOtherGoesToANeutralCorner`: **fails**. The standing boxer is no longer held, but its footwork
      brain sank and fell within 1.5 s in 2 of 2 trials.
- **Why the neutral-corner walk falls:** footwork episodes only ever began at the keyframe, within ±0.06 rad. The match
  brain hands over a body 0.29-0.42 rad per joint off it, crouched and moving. New `tools/make_fight_bank.py` records
  1500 standing mid-fight states per boxer from the shipped match brains, boxing Matt on CPU with real ropes; these are
  the boxers' own states (pure RL). `envs/footwork.py` begins a share of episodes from that bank
  (`train_box.py --handover logs/fight_X.npz --handover-share 0.4`, the same format as the match's hand-over bank).
  `tools/footwork_c.py --exam --handover BANK` adds a "corner" line: from a fight state, turn and walk 2-3 m at
  0.7 m/s, stopping and turning round as `MjBrain` does. Kim's shipped footwork: 60% from calm, **23% from a fight
  state** (mark 90% kept feet, 80% got there).
- **Queue `logs/queue_solid.json` (27 jobs, at most 16.7 GPU hours):**
  - `solid_fw_X` for 8 boxers: 0.4 h each, warm from the shipped `policy.onnx`, followed by its exam.
  - `solid_up_X` for 8 boxers plus the referee: stage v2, solid partner, real ropes, warm from the shipped `getup.onnx`.
    The referee starts from Matt's get-up brain. Each run is 1.5 h at most, `--done-when 0.8`.
  - `exam_v2` getting-up, 20 trials (`logs/exams/solid.json`).
  - Baselines before training: `logs/exams/solid_fw_before_X.json` and `logs/exams/solid_before.json`.
- **Baselines before training (CPU, shipped brains):**
  - Footwork (`solid_fw_before_X.json`): all 8 pass stand, walk and turn from the stance. All 8 **fail the corner
    walk from a mid-fight state**. Kept their feet: Grandma 20%, Grandpa 25%, Kim 12%, Matt 35%, Nick 17%, Sokol 48%,
    Trump 32%, Rachel 15% (mark 90%).
  - Getting up on the new ring (`solid_before.json`; 20 trials each; solid; the other boxer in the far neutral
    corner; falls up to 2.4 m from the middle): Grandma 0, Grandpa 4, Kim 1, Matt 1, Nick 4, Rachel 8, Sokol 6,
    Trump 0. 0 of 8 boxers pass.
  - Probe on Rachel, 16 each:
    - old placement (opponent 0.9-2 m in front, falls within ±1.6 m): 14 up;
    - opponent in the far corner: 11;
    - falls within ±2.4 m, opponent near: 12;
    - both: 7.
  - So the shipped get-up brains have not seen an opponent 3-5 m away; that is the main cost, the ropes a smaller one.
  - Trump on the pre-ropes model from git: 2 of 8 under the old placement. The rope rewrite is not the cause; his
    shipped get-up brain is weak once nothing is a ghost.
- **Later (owner):**
  - Ring-out = instant KO, with two slow-motion replays of the fall (game only, no training).
  - The referee's walking brain is retrained from the states his new get-up brain leaves him in (queued:
    `solid_bank_referee` from `solid_up_referee`, then `solid_fw_referee` with `--gesture 0.35`, 0.4 h, then its exam).
  - `solid_hold` after the last walking exam holds the queue for the 2 pm in-game checks.
  - Smoke test: `make_handover_bank --models models/crew --name referee` works (13 states from 240 knockdowns on
    Matt's get-up brain). The shipped referee walking brain: 10% on the corner walk from those states.
- **11:10, warm starts torn up by their first update (every trainer):**
  - Resuming from a shipped brain converted by `tools/onnx_to_pt.py` (no optimizer state) at the default `--lr 1e-3`,
    the first update moved the policy by a KL of 143 (`solid_fw_grandma`), 252 (`rachel_fw`) and 973 (`rachel_up`),
    where the target is 0.01. The run relearnt from nothing: at iteration 10 Grandma fell in 100% of episodes.
  - Cause: Adam's first steps are full size on every weight. A fresh network barely moves; a trained one swings.
  - CPU test, 64 worlds: `--lr 1e-3` gave KL 50; `--lr 5e-5` gave 0.045. Every queued job now has `--lr 5e-5`.
    `solid_fw_grandpa` began at KL 0.017.
  - Guard (owner: yes): `--kl-abort` (default 1.0) in `train_box`, `train_getup` and `train_gauntlet`. If the first
    update after a resume goes over it, the run exits with code 3 before any checkpoint. Tested on CPU: KL 50.5 ->
    exit 3, nothing saved.
  - `solid_fw_grandma` (the run with the bug) was examined anyway: corner kept 20% -> 32%, but turn 90% -> 77%.
    `solid_fw_grandma_lr` redoes it before the hold.
  - Exam jobs now point at `latest.pt`; single-boxer footwork runs do not write `latest_<name>.pt`.
- **Rachel's match again (owner: yes):**
  - `rachel_bank3`: hand-over states from `solid_up_rachel`.
  - `rachel_exam5_before`: the shipped match brain on the new ring.
  - `rachel_match5`: `rachel_match3`'s recipe, resumed from its checkpoint, `--lr 5e-5`, 2.5 h, opponents the shipped
    brains, real ropes and solid bodies.
  - `rachel_exam5`. All of these come after the referee's jobs.
- **Hold:** the queue waits at `solid_hold` (about 14:45) until the owner has watched a bout.

## 2026-12-16 12:40, Alan (new boxer, Trump's slot; owner: "replace trump with Alan")

- **Owner's answers:** 88 kg; style "stays away for a couple seconds, then runs in with a burst of punching until
  tired, then stays away again, and repeats"; delete Trump outright; swap Trump's queued runs for Alan's.
- **Mesh:** `Alan_Unity_Tpose.fbx`: Unity humanoid skeleton (42 bones), suit body (3.4k vertices) and a scanned head
  (164k vertices, shape keys jawOpen and smile). The head came split along every UV seam (82k open edges), so Decimate
  stalled at 55k. Welding first gave 10k at ratio 0.1. The shape keys were carried over by nearest vertices
  (Surface Deform refused the scan's polygons). Jaw opens 1.2 cm. GLB 4.1 -> 2.7 MB after compress_glb.
- **Body:** 89.1 kg with gloves, pelvis 0.90 m in the guard. new_boxer slimmed the trunk 4 times before no part touched
  another. Head sphere 0.083 m (95% of 8.7 cm, measured on the scan; the fit's 5.6 cm was his neck).
- **Blitz cycle (new reward, pure RL):** a fighter with style `blitz_hi > 0` blitzes from a reserve of 0.85 down to 0.55,
  then rests until it is back. Blitzing pays 0.8 per m/s of walking in from outside range, and punches are paid by his
  style (`pace_s` 0.3, `energy` 0.7 so a burst spends). Resting pays 0.4 per m/s of walking away inside 1.5 m, charges
  0.4 a metre inside it, pays punches at 0.3 and drops the range term. CPU smoke test with random actions: the reserve
  falls and recovers, 24 switches in 400 steps, and his reserve reaches his inputs.
- **Donor walking brains on Alan (C MuJoCo, 9 episodes each):**
  - Sokol: all 4 pass.
  - Matt: turn 67% FAIL.
  - Trump: stand 44%, turn 67% FAIL.
  - Nick: turn 44%, joint 1.02 FAIL.
  - Grandpa: walk and turn FAIL.
  - Sokol's is the warm start (`checkpoints/solid_ws/{policy,match,getup}_alan.pt`). Before (30 episodes): stand 93%
    FAIL, walk pass, turn 97% pass, corner 5% kept feet.
- **Fight bank:** 1500 states, 641 s of Sokol's match brain in Alan's body against Matt (26 falls), 0.56 rad off the
  stance on average.
- **CPU dry run of `alan_match`** (8 worlds, 2 iterations): 7 opponents, `[obs-state]` inputs start at zero weight,
  first-update KL 0.028.
- **Queue:**
  - `solid_fw_alan` and its exam go before the hold; `solid_up_alan` goes with the get-ups.
  - After the referee: `alan_bank` -> `alan_exam_before` -> `alan_match` -> `alan_exam`.
  - Trump is out of `rachel_match5`'s opponents and out of `book_solid.json`; Alan is in it.
- **13:05 (owner):** after the hold, Alan's get-up and match runs go first. At the hold the runner is restarted with a
  9 am limit (it was 18 h from 10:48, so 4:48 am). His card reads HIT-AND-RUN; if his first match run still looks too
  much like the others, the contrast is made stronger (longer rests, farther away, faster bursts). Menu picture: one
  that shows his face clearly. At the hold the owner watches Alan's first bout, then Kim vs Rachel.
- **13:10 (owner):** Alan's first bout at the hold is against Matt. Commit Alan's work only once the Unity side is in.
  Tomorrow's report gets a short slow-motion clip of his first blitz.

## 2026-12-16 14:35, the hold: walking brains from mid-fight states, Alan in the game

- **Footwork exams** (`tools/footwork_c.py --exam`, 30 episodes each; corner = kept its feet / got there from a
  mid-fight state):

  | Boxer | Before: lines, corner | After: lines, corner | Promoted |
  |---|---|---|---|
  | Grandma (`_lr` rerun) | 4/4, 20% | 4/4, 32% | yes |
  | Grandpa | 4/4, 25% | 3/4 (turn 83%), 22% | no |
  | Kim | 4/4, 12% | 4/4, 15% | yes |
  | Matt | 4/4, 35% | 4/4, 23% | no |
  | Nick | 4/4, 17% | 4/4, 48% | yes |
  | Sokol | 4/4, 48% | 4/4, 50% | yes |
  | Rachel | 4/4, 15% | 4/4, 30% | yes |
  | Alan (Sokol donor) | 3/4, 5% | 4/4, 28% | yes |

  Grandma's first run failed (turn 77%). New reference trajectories and fall rates come from C MuJoCo (0 of 25 down
  for each). MjParity 3/3, MjGate 24/24.
- **Still failing:** `RingRulesTests.OverACountTheOtherGoesToANeutralCorner`. Rachel (blue in the Arena) falls on the
  way, on her old brain (0/3) and on the new one (0/4). The new brain is kept: it is no worse here and twice as good in
  the exam. A 30% hand-over is still mostly falls; the fix is more hand-over training (share above 0.4) or a slower
  walk command in the game for the first second after a count starts.
- **Passing:** `OutOfTheRingIsAKnockoutReplayedTwiceSlowly` (first run), `TheRopesAreBodiesOnSprings`,
  `MjCollisionTests.EightBoxersDoNotGoThroughEachOther`, `CupTests` 6/6, RosterGrid, HumanRealism, PolishSuite and
  CueName, `test_boxer_forge`, and `test_body_rules -k alan` (5 tests, no longer skipped).
- **Alan vs Matt in the editor:** deterministic, the same every time. At the bell Alan charges about 2 m and Matt goes
  down by the ropes. Matt's get-up flailing carries his pelvis under the ropes (3.41 m against the 3.40 line): KO R1
  0:44, RING OUT. This comes from Sokol's match brain on Alan's heavier body, not his own blitz (he has no match
  training yet).
- **Runner:** restarted at 14:37 with `--max-hours 18.35` (stops at 9 am), still held for the owner's watch.
- **15:00 (owner: yes):** a second walking round for all eight boxers, to stop the neutral-corner falls:
  `solid_fw2_<name>` with its exam, after `alan_exam`. The hand-over share is 0.7 (was 0.4); 0.4 h each at `--lr 5e-5`.
  Each starts from the boxer's shipped walking brain (the `solid_fw_*` winners; Grandpa and Matt from `solid_ws`).
  Promote the ones that beat the shipped exam, then rerun `RingRulesTests.OverACountTheOtherGoesToANeutralCorner`.
  The queue after the hold now asks for about 22 h at its limits against about 17 h to 9 am; whatever is left
  (`rachel_match5`, `solid_exam` last) waits for the next run. Backup: `logs/queue_solid.before_fw2.json`.
- **16:05 (owner: yes):** the eight boxers' get-up runs are cut from 1.5 h to 1 h; they still stop early at 80% unaided.
  The referee's stays at 1.5 h, since his brain is promoted only at 80% or better. The queue now asks for 18.1 h at its
  limits. Backup: `logs/queue_solid.before_up1h.json`.
- **16:34 (owner: yes):** Unity closed and the hold released; `solid_up_alan` started. Alan vs Matt was not watched (it goes in the morning report instead).
- **22:14 (owner: "1. yes 2. yes 3. yes"):** at 9 am, winners are promoted, tested, then committed and pushed without waiting. The morning report covers Alan vs Matt, Kim vs Rachel, and Alan's style against the other seven (distance over a bout, blitz share). Queue at 32/57, all exit 0. `solid_fw2_matt` corner 25% (shipped 35%): not promoted. Alan's extra get-up was not moved ahead of Rachel's fight run (no answer yet).

## 2026-12-17 09:00, the queue's end: promotions, Alan's style, the morning report

The runner stopped cleanly at 08:58 (`--max-hours 18.35`): 54 of 57 jobs, all exit 0. `rachel_match5` ran 15 minutes of its
2.5 h; `rachel_exam5` and `solid_exam` (cut off) were run by hand after 9 am (exams only, no training).

| Brain | In the game | Overnight | Decision |
|---|---|---|---|
| Walking round 2, Matt (`solid_fw2_matt`) | corner 22% | 4/4, corner 25% | promoted |
| Walking round 2, the other seven | corner 15-50% | 15-35%, Grandpa and Sokol 3/4 | kept |
| Referee walking (`solid_fw_referee`) | 4/4, corner 13% | 4/4, corner 40%, 0/25 down | promoted, **reverted**: fell in the game |
| Get-up Kim / Matt / Nick / Rachel / Sokol (exam_v2, 20 trials) | 1, 1, 4, 8, 6 of 20 | 7, 3, 6, 14, 7 of 20 | promoted |
| Get-up Alan / Grandma / Grandpa | 5/12, 0/20, 4/20 | 3/20, 0/20, 0/20 | kept |
| Referee get-up (`solid_up_referee`) | none | 33% unaided (last 250 it), bar 80% | not shipped |
| Rachel match 5 | 4/7 (footing pass) | 4/7 (footing FAIL 2/min) | kept |

- Get-up ONNX exported at 103 inputs, actor only (`ppo.export_onnx`), max difference to torch 3e-5; all `experimental` in
  the manifest (`--check`: 29 verified). Matt via `MjRetrofit.Promote` (reference trajectory and falls: 0/25 down).
- Unity tests after promotion: MjGate 24/24, MjParity 3/3, Referee 3/3, RingRules 2/3 (the neutral-corner walk still fails).
- **Referee:** in Alan vs Matt the new walking brain lay down at about 2 s into his first count (pelvis 0.26 m at 4.3 s).
  The same bout, stepped identically, with his old brain: pelvis 0.90 m. Reverted. A C MuJoCo exam is not enough for a
  brain whose in-game job (walking to a downed boxer, counting with gestures) it never practises.
- **Alan's style** (`tools/style_trace.py`, new: 180 s vs Matt per boxer, the game's brains, flurry = 3 thrown in 1.5 s):
  Alan in the game (Sokol's fight brain) flurry 0%, 2.0 runs in a minute, 0.83 m average; his own `alan_match` 0%, 3.3,
  0.98 m. Nick 76%, Rachel 42%, Matt/Sokol 10%. He is not distinct yet; the blitz cycle is only a reward switch.
- In the game: Alan vs Matt draw, double KO R1 0:44 (Matt lost his feet 1.0 s after the bell, Alan stood over him through
  the count, then fell; 0 landed). Kim vs Rachel draw, double KO R1 0:23 (Rachel 34 of 93 landed, Kim 7 of 12).
- Report: `docs/reports/2026-12-17-alan-morning.html` (3 charts, slow-motion clip of Alan's walk-in at the bell).

## 2026-12-17 11:55, realism upgrade queue (owner approved)
- Queued pure-RL `Training/config/queue_realism_upgrade.json` (12 jobs, zero `--amp`, MuJoCo 4.1.0, `--handover-yaw 3.14 --handover-reserve 0.5 --recover-w 1.0` on match runs):
  1. `alan_blitz_match` (2.5 h, `--obs-state`, warm from `alan_match`) + `alan_blitz_trace` (`tools/style_trace.py`)
  2. `rachel_v3_match` (2.5 h, warm from `rachel_match5`)
  3. Solid-body/real-rope get-ups (`up2_*`, 1.5 h max each, `--done-when 0.8`, `0.6` for grandparents) for Alan, Rachel, Referee (`models/crew`), Matt, Kim, Nick, Sokol, Grandma, and Grandpa.
- Decision: run against clean `master` commit after today's cleanup, ONNX slimming, and UI/gameplay/visual/AI runtime fixes; promote only brains that beat shipped exam marks.

## 2026-12-18 06:00, overnight `up2_*` get-up promotions + clean match queue to 9:00 AM
- Match runs from the first half of `queue_realism_upgrade.json` were evaluated and held back (neither beat shipped):
  - `alan_blitz_match` (`it 700`, `--vloss-guard 10` stop): `2/7` vs shipped `2/7` (guard `46% -> 63%`, chin `0.10 -> 0.00` legs/min, blitz `0% -> 2%`, but head share `12% -> 0%`, attack `0.31/s @ 2.8 m/s`). Kept shipped.
  - `rachel_v3_match` (`it 1270`, resumed from drifted `rachel_match5`): `3/7` vs shipped `4/7` (recovered `2.00 -> 1.33` falls/min vs `rachel_match5`, `0.58/s` vs Matt, but still trailed shipped `0.00` falls/min and `38%` head share). Kept shipped.
- Solid-body/real-rope get-ups (`up2_*`, 90 min each, `help` faded to `0.000`, `exam_up2_roster` 20 trials):

| Boxer | Shipped | New `up2_*` (`exam_v2`, 20 trials) | Decision |
|---|---|---|---|
| Nick | 6/20 (30%) | **18/20 (90%, PASS)** in 2.8 s, carry 4/18 | promoted (`passed`) |
| Rachel | 14/20 (70%) | **18/20 (90%, PASS)** in 1.9 s, carry 3/18 | promoted (`passed`) |
| Kim | 7/20 (35%) | **17/20 (85%, PASS)** in 2.9 s, carry 2/17 | promoted (`passed`) |
| Sokol | 7/20 (35%) | **14/20 (70%)** in 2.9 s, carry 4/14 | promoted (`experimental`) |
| Alan | 5/12 donor / 3/20 solid | **13/20 (65%)** in 2.6 s, carry 1/13 | promoted (`experimental`) |
| Matt | 3/20 (15%) | **9/20 (45%)** in 1.9 s, carry 2/9 | promoted (`experimental`) |
| Grandma / Grandpa | 0/20, 4/20 | 0/20, 0/20 | kept shipped |
| Referee (`up2_referee`) | none | 65% unaided (was 33%, bar 80%) | kept unshipped |

- All 6 promoted get-up brains exported as 103-input actor-only ONNX (`export_getup.py`, ~862 KB) to `Assets/_Project/RL_Models/<Name>/getup.onnx` and verified via `brain_manifest.py --check`.
- Extended queue through 9:00 AM with clean match runs resumed directly from shipped `solid_ws/match_*.pt`: `rachel_clean_match` (1.5 h, `--lr 3e-5`, `--fall-penalty 35`, `matt=3`) and `alan_clean_match` (1.25 h, `--obs-state`, `--head-mult 1.8`, `--hit-w 3.0`, `--seek-w 0.25`, `--vloss-guard 25`).

## 2026-12-18 08:55, morning cutoff: all 21 jobs finished at 08:33, Alan match promoted
- `alan_clean_match` (`it 546`, 75 min, resumed from shipped `solid_ws/match_alan.pt`, `--obs-state`):
  - **Exam:** `3/7` (was `2/7` Sokol donor): **footing PASS `0.00` falls/min** across all 7 opponents (was `1.33/min` FAIL), guard `49%` (`0.01` head shots taken/s vs `0.12/s`), chin `0.00` legs/min (was `0.10`), carry-on `1/4` (was `0/5`), `style_trace`: `0.76 m`, `99%` in range, `0` falls.
  - **Promoted** to `Assets/_Project/RL_Models/Alan/match.onnx` (`103->21`, 1,713 KB) and flipped `"obs_state": true` in `Assets/_Project/Agents/Boxers/Alan/config.json` (matching `Training/models/v3/alan_policy_config.json`).
- `rachel_clean_match` (`90 min`, resumed from shipped `solid_ws/match_rachel.pt`):
  - **Exam:** `4/7` (tied with shipped `4/7`): **attack `1.22/s @ 5.1 m/s, 38% head`** (was `1.16/s`), **under pressure PASS `0.29/s` vs Matt** (7x shipped `0.04/s`), `0.00` falls/min against 6/7 opponents, `1.33` falls/min vs Sokol.
  - **Promoted** (owner approved) to `Assets/_Project/RL_Models/Rachel/match.onnx` (`103->21`, 1,713 KB).
- Verification: `brain_manifest.py --check` (`29/29` verified, 18 experimental; Kim/Nick/Rachel get-ups upgraded to `passed`), targeted pytest (`test_brain_manifest`, `test_repo_standard`, `test_boxer_forge`, `test_body_rules`: **49 passed**). Queue runner stopped cleanly before 9:00 AM; GPU idle at 0% / 40.7 C.

## 2026-12-21 09:30, overnight 11h queue on RTX 5070 Ti: Kim & Matt match promoted
- Fresh clone setup (`uv sync --group train`, `torch 2.11.0+cu128`, `warp 1.19.0`, `mujoco 4.1.0`, `mujoco-warp 4.1.0`). Rebuilt all 16 shipped ONNX warm-start `.pt` checkpoints into `checkpoints/solid_ws/` (`--obs-state` for Alan) plus fresh 1,500-state handover banks for Rachel and Kim.
- Queue `logs/queue_night_11h.json` ran 23:26–07:26 (pure RL, no `--amp`, `--kl-abort 1.0`):
  - `up3_sokol` (45 min, `1,543` it, exit 0), `up3_matt` (75 min, `2,433` it, exit 0), `up3_referee` (90 min, `2,933` it, exit 0, `60–67%` unaided — below 80% ship bar).
  - `up3_alan` exited with code **3** on iter 0 (`KL 5.82 > --kl-abort 1.0` at `--lr 5e-5`), protecting warm start and cascading `FileNotFoundError` to `exam_up3_roster`, `bank_alan_up3`, `alan_blitz2_match`, `exam_night_11h_match`, and `trace_alan_blitz2`.
  - `bank_matt_up3` (exit 0, 154 handover states from 9,000 knockdowns).
  - `rachel_match6` (90 min, `807` it, exit 0), `kim_v3_match` (90 min, `812` it, exit 0), `matt_v3_match` (75 min, `672` it, exit 0).
- Graded manually on CPU with `tools/exam_v2.py` (no-drain get-ups, 20 trials; match rounds 2, 12 trials, `--hit-min-v 2.5`) against `checkpoints/solid_ws/` shipped baselines:

| Brain | Shipped baseline | Overnight candidate | Decision |
|---|---|---|---|
| `up3_sokol` get-up | 14/20 (70%) in 2.9 s | 13/20 (65%) in 4.2 s | kept shipped |
| `up3_matt` get-up | 9/20 (45%) in 1.9 s | 4/20 (20%) in 2.1 s | kept shipped |
| `up3_referee` get-up | none | 60–67% unaided (bar 80%) | kept unshipped |
| `kim_v3_match` | 2/7: footing FAIL 3.33/m, atk 0.07/s @ 2.3 m/s (11% head), guard 57%, chin 0.10/m, carry 0/7 | **3/7: footing PASS 0.00/m**, atk **0.52/s @ 3.2 m/s (27% head)**, guard 64%, chin 0.00/m, carry 2/8 | **promoted (`experimental`)** |
| `matt_v3_match` | 2/7: footing FAIL 3.33/m, atk 0.12/s @ 3.5 m/s (13% head), guard 67%, chin 0.00/m | 2/7: footing **1.33/m**, atk **0.46/s @ 2.9 m/s (12% head)** (3.8x hits/s), guard 65%, chin 0.00/m | **promoted (`experimental`)** |
| `rachel_match6` | **4/7**: footing 0.00/m, atk **1.11/s @ 5.0 m/s (31% head)**, guard 60%, chin 0.10/m | 3/7: footing 0.00/m, atk FAIL 1.05/s @ 3.8 m/s (26% head), guard 63%, chin 0.10/m | kept shipped |

- Promoted `Assets/_Project/RL_Models/Kim/match.onnx` (`sha256=f28b9bc34dde`) and `Assets/_Project/RL_Models/Matt/match.onnx` (`sha256=ec777de5db33`) via `brain_manifest.py --record`. Next: re-run Alan (`up3_alan` at `--lr 1.5e-5` -> `bank_alan_up3` -> `alan_blitz2_match`).

## 2026-12-23, Maya (new boxer, Sokol's slot; owner: "replace sokol with Maya")
- **Mesh:** the owner's `RIGGED_MAYA.glb` (Blender rig, 20 bones, a walk cycle) -> `SK_Maya.glb` (walk dropped; six face blendshapes added by `BLENDER/add_face_blendshapes.py`). 18k vertices; the file is 1.0 unit tall, so the roster's height sets the scale.
- **Size (owner, 16:15: "1.4m and 40kg"):** the body was first built at the tool's default 1.74 m / 90.8 kg, then rebuilt at **1.40 m / 40 kg** (women's de Leva masses): `new_boxer.py maya --persona boxer-puncher --cubes 8` (trunk slimmed twice: torso 0.093, pelvis 0.107; 41.1 kg with gloves; no self-contact in 25 poses), `build_v3.py --only maya` (head 0.111 m, 95% of its 0.117 m half-width; 7 pair models; strength 0.60). `MjRetrofit.Check`: 0 differences. Prefabs and scenes rebuilt from the Sokol state for the new body.
- **Donor brains:** Sokol's shipped `policy.onnx` (`solid_fw_sokol`), `match.onnx` and `getup.onnx` (`up2_sokol`) carried over to `RL_Models/Maya/`; `brains_manifest.py --check` 29 verified. No GPU run yet: owner approved `maya_fw` (footwork, 0.4 h, 2048 envs, warm from `checkpoints/solid_ws/policy_sokol.pt`) + its footwork exam, queued in `Training/config/queue_maya.json` (running via `logs/queue_maya.json`).
- **Gate fixtures on her 1.40 m body (C MuJoCo 4.1.0, `solid_fw_sokol/latest.pt`):** reference hold, zero action, up 5.00 s (was 2.30 s at 90.8 kg); reference trajectory with the cube at 2 s, up 5.00 s; falls 4% over 25 episodes (1 of 25).
- **Game:** Sokol deleted (prefabs, mesh, `A_sokol.wav`, portrait, entrant, RL_Models, boxer folder; his Training models/rigs/checkpoints stay); Maya prefabs built (`MjRetrofit.BuildBoxer/BuildCorners`), swapped in place in Arena, Melee and Testbed; TrainingBag, WalkRace and FacialExpressionLab rebuilt (the lab scales Maya 1.4x: her mesh is 1.0 unit); voice (f0 214 Hz), habits, SteppeWolf animal voice, `A_maya.wav` (Zira stand-in), portrait from the arena intro; roster/voices rebuilt (8/8 ready). `Entrant_Sokol` -> `Entrant_Maya`, `RL_Models/Sokol` -> `RL_Models/Maya` (GUIDs kept). Face captures and the facial-expressions showcase re-captured with Maya.
- **Tests:** EditMode 127/127; PlayMode MjGateTests 24/24 (Maya in the gate), CupTests, RosterGridMenuTests; pytest `test_boxer_forge`, `test_intro_clips`, `test_body_rules` 56 passed (1 skipped: sokol's v3 body kept without a config).
- **19:20 (owner asked "fully trained to box and a good photo"):** `maya_fw` was 3/4 (walk 0.157 vs 0.15) and the arena-intro portrait had her arm across her face. Portrait retaken from a walk-on frame (shadow-box guard, face clear) and the research resumed: `maya_fw2` (0.4 h, from `checkpoints/maya_fw/latest.pt`) -> `maya_fw2_exam`; `maya_up` (get-up, 1.5 h, warm from `solid_ws/getup_sokol.pt` + `getup_matt.pt`); `maya_bank` (`make_handover_bank.py` -> `logs/handover_maya.npz`); `maya_match` (1.5 h gauntlet vs 7, warm from `solid_ws/match_sokol.pt`, handover share 0.35, same settings as `alan_clean_match`); `maya_exam` (`config/book_maya.json`). Queued in `config/queue_maya.json`; not promoted yet.
- **19:50 (owner: "train maya until 9am. find behaviours to train"):** `maya_fw2_exam` **4/4** (walk 0.03 m/s off; turn 93%). Overnight queue extended (27 jobs, ends ~08:45): behaviours picked from the trainer's reward/ring-craft set — footwork corner handover (`maya_fight_bank` -> `maya_fw3`/`maya_fw4`, share 0.7), get-up rounds (`maya_up2`/`maya_up3`), `maya_ring` (rope 0.10, cutoff 0.10, circle 0.12, guard 0.20, blade 0.10, escape 0.05), `maya_pressure` (hurt-start 0.25, head-share 0.6/floor 0.5, head-aim 0.20, seek 0.30, stall 0.05, weights matt=3 alan=2 nick=2 rachel=2), `maya_craft` (combo 0.15, repeat-decay 0.5, throw 0.15, accuracy 0.5/cap 0.5, head-share), `maya_match_final` (lr 3e-5); `exam_v2` after each (`config/book_maya_*.json`) and `style_trace` before/after.

## 2026-12-24 10:45, Maya's new brains imported; skills contest old vs new
- **Imported** (owner: "import new brains and run 16 events and see if old brain or new brain is better"): `RL_Models/Maya/policy.onnx` <- `checkpoints/maya_fw3/latest.onnx`, `match.onnx` <- `checkpoints/maya_match_final/latest_maya.onnx`, `getup.onnx` <- `checkpoints/maya_up3` (`export_getup.py`, slimmer 1713.7 -> 862.4 KB, max_diff 0.0); manifest recorded (sha256 42167074b587 / 30d939e8eb61 / 55500b6fa244, all `experimental`); gate fixtures re-recorded on `maya_fw3` (reference trajectory up 5.00 s, falls 0% / 25).
- **Skills contest, full length at 8x, old brains vs new brains** (old = Sokol donors, new = the three above; `Training/logs/skills_compare_old.json` / `skills_compare_new.json`):
  - Maya's Elo 1136.59 (-63.41, 0 podiums, mean place 7.0) -> **1192.05 (-7.95, 3 podiums, mean place 5.0)**. New field top: Nick +65.79, Matt +34.95, Rachel +15.72, Kim +4.36, Maya -7.95, Alan -19.04, Grandma -27.82, Grandpa -66.00.
  - Per event (place old -> new): WALK 8 (DNF, 27 falls) -> 6 (50.8 s, 0 falls); BACKWARD 8 (DNF) -> 2 (125.6 s); SIDESTEP 7 -> 7 (0 falls); TURN TEST 8 (2 falls) -> 6 (0.4 s mean, 6/8); SHOVE LADDER 4 -> 3 (1.3 N s/kg all sides); PAD WORK 8 (1 hit, 6 falls) -> 2 (19 hits, 5 falls); UP-DOWN 8 (DNF) -> 5 (DNF, 6 falls); ENDURANCE 5 (22 falls) -> 6 (25 falls).
- Menu: SWAP and RAND chips removed from the top bar (owner); the settings gear stays. `Menu.uxml`, `MenuView.cs` (`SwapCorners`/`RandomPair` removed).

## 2026-12-25 08:53, Alan 8-hour pure-RL campaign (`queue_alan_8h.json`)
- Owner approved 8-hour Alan run (`Training/config/queue_alan_8h.json`, 16 jobs, 7.25 h GPU cap, `--max-hours 8.0`, RTX 2060 6 GB, Unity closed).
- Stages: baseline exam/trace -> `alan8h_up` (1.5 h, `--lr 1.5e-5`) + exam + handover bank -> `alan8h_blitz` (2.0 h, `--obs-state --seek-w 0 --stall-w 0` vs current 7 shipped opponents including Maya) -> `alan8h_pressure` (1.75 h) -> `alan8h_final` (1.5 h, `--handover-share 0.50 --recover-w 1.5`) -> `alan8h_fw` (0.5 h corner handover) + exams/traces.
- **Completed (16/16 jobs exit 0, `08:52-16:23`, runner exited cleanly at `16:53`):**

  | Stage | Exam lines | Footing | Attack (head %) | Guard (taken/s) | Get-up | Carry-on | Style trace (dist / in-range / blitz / thr/m) |
  |---|---|---|---|---|---|---|---|
  | Baseline (`alan_clean_match` / `up2_alan`) | `3/7` (12) | `0.00/m` PASS | `0.34/s @ 2.3 m/s` (`0%`) | `34%` (`0.01`) | `4/12` (`2.9 s`) | `1/4` | `0.77 m` / `99%` / `0%` / `9` |
  | `alan8h_up` (2,368 it, 1.5 h) | — | — | — | — | `13/20` (`2.3 s`) | `5/13` | — |
  | `alan8h_blitz` (2.0 h) | `3/7` (12) | `1.33/m` FAIL | `0.39/s @ 2.7 m/s` (`15%`) | `51%` (`0.02`) | `10/12` (`2.4 s`) PASS | `2/10` | `0.82 m` / `97%` / `18%` / `48` |
  | `alan8h_pressure` (1.75 h) | `4/7` (12) | `0.00/m` PASS | `0.56/s @ 3.0 m/s` (`10%`) | `84%` (`0.01`) | `10/12` (`2.4 s`) PASS | `2/10` | `0.82 m` / `92%` / `10%` / `32` |
  | **`alan8h_final`** (1.5 h) | `3/7` (20) | `0.00/m` PASS | **`0.60/s @ 2.7 m/s`** (`10%`) | `55%` (**`0.00`**) | **`15/20`** (`2.4 s`) | `2/15` | **`0.88 m` / `84%` / `12%` / `46`** |
  | `alan8h_fw` (0.5 h) | `2/4` | `stand 93%` FAIL | — | — | — | — | corner handover `33%` (was `28%`) |

- **Promoted (`experimental`, owner approved):**
  - `Alan/getup.onnx` <- `alan8h_up` (actor-only export, `883,151 B`, `max_diff 4.77e-6`, `sha256=ba832a715e64`).
  - `Alan/match.onnx` <- `alan8h_final` (`1,754,786 B`, `obs_state=true`, `sha256=358a82f4ff7e`; beats `alan8h_pressure` on hits/s `0.60` vs `0.56`, head shots taken `0.00` vs `0.01`, blitz `12%` vs `10%`, spacing `0.88 m / 84%` vs `0.82 m / 92%`, thrown/min `46` vs `32`).
  - `Alan/policy.onnx` kept on shipped `solid_fw_alan` (`4/4` PASS; `alan8h_fw` rejected on `stand 93%`).
- **Report:** `docs/reports/2026-12-25-alan-8h.html`.

## 2026-12-25 20:53, 12-hour pure-RL realism campaign (`queue_realism_12h.json`)
- Owner approved 12-hour campaign (`Training/config/queue_realism_12h.json`, 28 jobs, 7 exam books `config/book_r12h_*.json`, `10.75 h` GPU budget + `~0.65 h` CPU banks/exams/traces, `--max-hours 12.0` hard cap, RTX 2060 6 GB, Unity Editor closed).
- **Pure RL only:** zero `--amp`, zero `--guard-pose-w`, zero UNITE/`PoPunkouterSoftware`; all brains remain 103->21 (`--obs-state --foe-state` auto-detected by `exam_v2.py` / `style_trace.py`). No auto-promotion overnight: every candidate is gated by C MuJoCo 4.1.0 `exam_v2.py` + `style_trace.py` before export.
- **Schedule (expected finish ~08:15–08:53 on 2026-12-26):**
  1. **Referee get-up (`1.50 h` GPU):** `ref12h_up` (resumed from `up2_referee`, `65%` unaided -> `--done-when 0.85`, `--lr 1.5e-5`) + `ref12h_bank` (`models/crew`).
  2. **Matt (`4.75 h` GPU):** baseline exam/trace -> `matt12h_up` (`1.25 h`, from `up2_matt` `45%` vs frozen `nick`) + exam + bank -> `matt12h_realism` (`2.00 h`, 7-opp gauntlet, `--hit-min-v 2.5 --action-rate-w 0.01 --flail-w 1e-4 --clinch-w 0.12 --rope-w 0.08 --cutoff-w 0.08 --escape-w 0.10 --ropes-start 0.25 --handover-share 0.35`) + exam/trace -> `matt12h_final` (`1.50 h`, `--hurt-start 0.25 --clinch-w 0.15 --accuracy-w 0.4 --handover-share 0.50 --recover-w 1.5`) + exam/trace.
  3. **Rachel (`3.00 h` GPU):** bank (`up2_rachel`, `90%`) + baseline exam/trace -> `rachel12h_realism` (`1.75 h`, `--weights maya=3 matt=2 nick=2 kim=2 alan=2`) + exam/trace -> `rachel12h_final` (`1.25 h`, `--hurt-start 0.25 --handover-share 0.50`) + exam/trace.
  4. **Nick (`1.50 h` GPU):** bank (`up2_nick`, `90%`) + baseline exam/trace -> `nick12h_realism` (`1.50 h`, `--hurt-start 0.20 --clinch-w 0.14 --handover-share 0.45 --accuracy-w 0.4`) + exam/trace.
- **Completed (`28/28` jobs `exit 0` at `08:12:28`, queue stopped cleanly at `08:53:13`, `--max-hours 12.0`, RTX 2060 now idle):**
  - **Hotfix (`23:55`):** All 5 `train_gauntlet.py` jobs initially hit `KeyError: 'blitz_share'` at line 810 (`alan` emits `blitz_share`, the other 6 opponents do not). Fixed by averaging `common_keys` across all opponents (`ruff check` / `ruff format --check` clean), cleaned crashed outputs, reset state to the 13 succeeded jobs, and reran the remaining 15 jobs cleanly (`exit 0`).
  - **Results (C MuJoCo 4.1.0 `exam_v2.py` + `style_trace.py`; no `.onnx` auto-overwritten):**

  | Character / Run | Exam lines | Footing | Attack (head %) | Under pressure | Guard (taken/s) | Chin | Get-up (avg) | Carry-on | Verdict |
  |---|---|---|---|---|---|---|---|---|---|
  | Referee `ref12h_up` (2,426 it) | — | — | — | — | — | — | `76.7%` last-250 (`96.7%` peak, `89.7%` floor, `help 0.0`) | `400/1211` bank | **Hold** (below consistent 80% bar; sweep ckpts) |
  | Matt base (12 tr) | `3/7` | `0.00/m` PASS | `0.61/s @ 2.8` (`26%`) | `0.00/s` v kim | `43%` (`0.00`) | `0.00/m` | `4/12` (`2.9 s`) | `1/4` (`25%`) | — |
  | Matt `matt12h_up` (1,989 it, 20 tr) | `0/2` | — | — | — | — | — | **`12/20` (`60%`, `2.2 s`)** | **`3/12`** | Candidate (`experimental`, was `9/20`) |
  | Matt `matt12h_final` (20 tr) | `3/7` | `0.00/m` PASS | `0.92/s @ 3.2` (`14%`) | `0.00/s` v alan | **`50%`** (`0.00`) | `0.00/m` | `10/20` (`1.7 s`) | `2/10` (`20%`) | Candidate (`experimental`; head dipped) |
  | Rachel base (12 tr) | `5/7` | `0.00/m` PASS | `1.00/s @ 4.7` (`44%`) | `0.00/s` v matt | `70%` (`0.42`) | `0.00/m` | `10/12` (`2.5 s`) | `4/10` (`40%`) | — |
  | **Rachel `rachel12h_final`** (20 tr) | **`5/7`** | **`0.00/m` PASS** | **`1.26/s @ 4.5` (`48%`)** | `0.00/s` v matt | `70%` (`0.37`) | `0.67/m` | **`18/20` (`2.0 s`)** | **`11/18` (`61%`)** | **Recommend promote** |
  | Nick base (12 tr) | `2/7` | `2.67/m` FAIL | `1.45/s @ 3.9` (`67%`) | `0.00/s` v matt | `75%` (`0.25`) | `0.67/m` | `8/12` (`2.9 s`) | `1/8` (`13%`) | — |
  | **Nick `nick12h_realism`** (20 tr) | **`5/7`** | **`0.00/m` PASS** | **`2.07/s @ 5.1` (`61%`)** | **`0.21/s` v matt** | **`77%` (`0.22`)** | **`0.00/m`** | **`16/20` (`2.4 s`)** | **`13/16` (`81%`)** | **Recommend promote** |
  | Alan 8h final (ref, 20 tr) | `3/7` | `0.00/m` PASS | `0.60/s @ 2.7` (`10%`) | `0.00/s` v grandpa | `55%` (`0.00`) | `0.00/m` | `15/20` (`2.4 s`) | `2/15` (`13%`) | Reference |
  | Maya final (ref, 12 tr) | `5/7` | `0.00/m` PASS | `1.00/s @ 4.6` (`0%`) | `0.00/s` v matt | `58%` (`0.08`) | `0.00/m` | `11/12` (`1.3 s`) | `5/11` (`45%`) | Reference |

- **Report:** `docs/reports/2026-12-26-realism-12h.html` (3 SVG charts, 3 reading levels, baseline + Alan 8h + Maya comparison).
- **Promotions (`2026-12-26 09:35`, owner approved; all `103 -> 21`, ORT-verified, `gate=experimental`):**
  - `Nick/match.onnx` <- `nick12h_realism` (`sha256=f9326edc2076`, `1,754,786 B`, `"obs_state": true` in Unity & `models/v3`)
  - `Rachel/match.onnx` <- `rachel12h_final` (`sha256=683c517753b4`, `1,754,786 B`, `"obs_state": true` in Unity & `models/v3`)
  - `Matt/match.onnx` <- `matt12h_final` (`sha256=774eb4716a33`, `1,754,786 B`, `"obs_state": true` in Unity & `models/v3`)
  - `Matt/getup.onnx` <- `matt12h_up` via `export_getup.py` (`sha256=bf2d5a45495f`, `1,754,801 B`)
- **Referee `ref12h_up` C MuJoCo 4.1.0 sweep (64 KDs each, `assist=0.0`, `models/crew`):** `up2_referee` `43/64 (67%)` GotUp8s / `21/64 (33%)` Handover1.5s; `model_000500` `67% / 31%`; `model_002000` `58% / 44% (3.20 s)`; `model_002300` `66% / 33%`; `model_002426` `66% / 33%`. None cleared `80%` ship bar — kept unshipped.
- **Verification:** `brain_manifest.py --check` (`OK: 29 brains verified (18 experimental)`), `pytest -k "brain_manifest or body_rules"` (`47 passed, 1 skipped`), Unity EditMode `BrainManifestTests` (`1/1`), Unity PlayMode `MjParityTests` (`3/3`).

## 2026-12-29 21:55, 10-hour Wave 2 pure-RL campaign (`queue_realism_wave2.json`, owner approved: Alan + Grandpa full damping + auto-promote)
- **Setup:** 25-job pure-RL queue (`Training/config/queue_realism_wave2.json`, `9.0 h` GPU budget + `~0.75 h` CPU banks/exams/traces/gate, `--max-hours 10.5`, RTX 2060 6 GB idle, Unity Editor closed, zero `--amp`, zero UNITE/`PoPunkouterSoftware`).
- **Pre-flight fixes applied:**
  - `Training/envs/getup.py`: automatically applies per-fighter `getup_speed_share` from `*_policy_config.json` when `--speed-share`/`--speed-ramp` is omitted, matching `tools/exam.py` and Unity.
  - `Training/tools/set_rules.py`: removed `getup_speed_share` from `models/v3/grandpa*_policy_config.json` so **Grandpa trains under full speed damping (`1.0`)** while **Grandma keeps `0.5`** simultaneously in `grandw2_up`; bumped Alan's `style` (`rest_w=0.7`, `power=1.6`) for stronger retreat between bursts and faster punches.
  - `Training/tools/make_handover_bank.py` + `Training/train_gauntlet.py`: graceful no-crash fallback if a get-up policy yields 0 handover states; wired `grandmaw2_bank` and `grandpaw2_bank` into the grandparents' match runs.
  - `Training/tools/promote_wave2.py` + `tests/test_promote_wave2.py`: strict C MuJoCo 4.1.0 auto-promotion gate at the end of the queue (Referee `>=80%` over 64 KDs; Grandma/Grandpa get-up strict gain & `>=50%`; Kim/Grandma/Grandpa/Alan match strict gain with zero footing/guard/chin/line regression; ORT parity `< 1e-4`, `obs_state=true` & `brains_manifest.json` sync).
- **Schedule (~9.75 h total, expected finish ~07:45 on 2026-12-30):**
  1. `refw2_up` (`1.5 h` GPU, Referee `models/crew`, `--done-when 0.85`) + `refw2_bank`
  2. `grandw2_up` (`1.5 h` GPU, Grandma `0.5` + Grandpa `1.0`) + `grandw2_up_exam` + `grandmaw2_bank` + `grandpaw2_bank`
  3. `kimw2_bank` + baseline exam/trace + `kimw2_realism` (`1.5 h` GPU) + final exam/trace
  4. `grandmaw2_base_exam` + `grandmaw2_realism` (`1.5 h` GPU) + `grandmaw2_final_exam`
  5. `grandpaw2_base_exam` + `grandpaw2_realism` (`1.5 h` GPU) + final exam/trace
  6. `alanw2_base_exam/trace` + `alanw2_polish` (`1.5 h` GPU, `--handover-share 0.55 --recover-w 1.8 --hit-w 3.6 --head-mult 2.2`) + final exam/trace
  7. `refw2_up2` (`1.25 h` GPU, `--slack-lo 1.6 --slack-hi 2.6 --flat-share 0.35 --done-when 0.0`, added at Hour 1 after `refw2_up` false-exited at iter 59 on easy stumbles with `21/64` C MuJoCo)
  8. `wave2_promote` (`tools/promote_wave2.py` -> `Training/logs/exams/wave2_promotion_summary.json`)
- **Completed (`26/26` jobs `exit 0` at `06:40:26`, ~8.75 h wall, RTX 2060 idle `0% / 44 °C`):**

  | Character / Role | Baseline (C MuJoCo 4.1.0) | Wave 2 Candidate | ORT `max_diff` | Verdict |
  |---|---|---|---|---|
  | **Kim** (`match.onnx`, `kimw2_realism`) | `4/7`: `0.00/m` falls, `0.54/s @ 3.0 m/s` (`43%` head), `69%` guard, `0.76/m` chin, `5/16` carry | **`4/7`**: `0.00/m` falls, **`1.35/s @ 3.9 m/s` (`48%` head)**, **`73%` guard**, `0.67/m` chin, **`7/17` carry** | `2.86e-6` | **Auto-promoted (`v3`, `experimental`)** |
  | **Grandma** (`match.onnx`, `grandmaw2_realism`) | `2/7`: `7.33/m` falls, `0.00/s`, `64%` guard (`0.92` head taken/s) | **`2/7`**: **`1.33/m` falls (5.5× drop)**, `0.00/s`, `55%` guard (`0.76` head taken/s), `1.43/m` chin | `1.91e-6` | **Auto-promoted (`v3`, `experimental`)** |
  | **Grandpa** (`match.onnx`, `grandpaw2_realism`) | `2/7`: `2.67/m` falls, `0.00/s`, `65%` guard (`0.15` head/s), `0.86/m` chin | **`2/7`**: **`1.33/m` falls (2× drop)**, `0.00/s`, **`86%` guard (`0.00` head/s)**, **`0.00/m` chin** (it 350, vloss-guard) | `4.77e-6` | **Auto-promoted (`v3`, `experimental`)** |
  | Alan (`match.onnx`, `alanw2_polish`) | `3/7`: `0.00/m` falls, `0.71/s @ 2.8 m/s`, `46%` guard, `2/15` carry | `2/7`: **`2.00/m` falls FAIL**, `0.33/s @ 2.7 m/s`, `65%` guard, `5/15` carry | — | **Rejected (kept `alan8h_final`)** |
  | Grandma (`getup.onnx`, `grandw2_up`, `0.5` damp) | `0/20` (`0%`) | **`7/20` (`35%`)** in `5.3 s` (no-drain); `400` handover states built | — | **Held (`<50%` floor)** |
  | Grandpa (`getup.onnx`, `grandw2_up`, `1.0` damp) | `0/20` (`0%`) | **`5/20` (`25%`)** in `2.9 s` (no-drain); `74` handover states built | — | **Held (`<50%` floor)** |
  | Referee (`getup.onnx`, `refw2_up2`, 64 KDs) | `21/64` (`32.8%`) on `refw2_up` | **`30/64` (`46.9%`)** in `5.17 s` (`model_002200_referee.pt`, bar `80%`) | — | **Held (`<80%` bar)** |

- **Promotions verified:** `Kim/match.onnx` (`sha256=fe1e6f860f85`), `Grandma/match.onnx` (`sha256=fabf9aa2594a`), `Grandpa/match.onnx` (`sha256=397954d48058`), `obs_state: true` synced in `Training/models/v3` and Unity `Assets/_Project/Agents/Boxers/{Kim,Grandma,Grandpa}/config.json`, `brain_manifest.py --check` (`OK: 29 brains verified`). Report: `docs/reports/2026-12-30-realism-wave2.html`.

## 2026-12-30 11:30, 8-boxer WASD player modes + combined 10-hour pure-RL queue (`queue_wasd_wave3_10h.json`, owner approved)
- **Game & asset refactor:** Removed legacy Bob Red/Green 1P/2P models (`Assets/_Project/Agents/Player`, `Assets/_Project/RL_Models/Player`, `SK_Bob.glb`, `M_Bob_{Red,Green}.mat`, `Training/models/player`, `Training/rigs/player`, `Training/tools/build_player.py`). Added `MjBoxer.playerPolicy` (`108 -> 21` inputs) + `HumanControlled` + `rules_player` across all 8 roster boxers so 1P vs AI, 2P Local (Red WASD vs Blue Arrows), and 1P Heavy Bag all play with the selected 8-boxer picks (`Arena.unity`, `TrainingBag.unity`, `FacialExpressionLab.unity` cleaned/rebuilt; EditMode `12/12` passed, PlayMode `PlayerModePlayTests` `3/4` on seed donor).
- **Combined 10 h pure-RL queue (`Training/config/queue_wasd_wave3_10h.json`, 24 jobs, `9.25 h` GPU + `~0.65 h` CPU, `--max-hours 10.5`, RTX 2060 idle, Unity closed):**
  - **Phase 1 (`3.15 h` GPU):** Per-boxer `train_box.py --stage player` on `models/v3/<name>_bag.xml` (warm from `checkpoints/player_ws/bob_player.pt`, `--action-filter 0.35`) for `maya`, `kim`, `grandma`, `grandpa` (`0.5 h` each), `matt` (`0.4 h`), `alan`, `nick`, `rachel` (`0.25 h` each) -> `tools/promote_player_8.py` (grades all 8 on C MuJoCo 4.1.0 `player_c.py`, ORT parity `<1e-4`, auto-promotes `Assets/_Project/RL_Models/<Boxer>/player.onnx`).
  - **Phase 2 (`6.10 h` GPU):** `grandw3_up` (`1.5 h`, Grandma `0.5` damp + Grandpa `1.0` full damp, `--flat-share 0.25`) + banks; `refw3_up` (`1.5 h`, `--flat-share 0.45`); `grandmaw3_offense` & `grandpaw3_offense` (`1.25 h` each, `--hit-min-v 1.9 --hit-w 4.5 --throw-w 0.35 --fall-penalty 28 --lr-max 8e-5`, graded at `2.5 m/s` `--getup-no-drain`); `kimw3_speed` (`0.6 h`, closing `3.9 -> 4.4 m/s` for `5/7`) -> `tools/promote_wave3.py` (strict C MuJoCo 4.1.0 gate + ORT parity + `brains_manifest.json` sync).
- **12:22 — Upgraded to 6-punch human controls & 112-float player observation contract (owner request):**
  - **Controls:** P1 Red `WASD` move, `R/T` left/right jab, `F/G` left/right hook, `V/B` left/right uppercut, `Space/LShift` guard; P2 Blue `Arrows` move, `Numpad 7/4` left/right jab, `Numpad 8/5` left/right hook, `Numpad 9/6` left/right uppercut, `RShift/Num0` guard (`PlayerCommandInput.cs`, `HudView.cs`, `PlayerControls.uxml`, `Menu.uxml`).
  - **Backwards-compatible 112-float obs (`103 + 9`):** Appended `[108..111] = [hook_l, hook_r, upper_l, upper_r]` after unchanged `[0..107]`. `MjBoxer.cs` supports both 112-input and legacy 108-input `player.onnx`; `train_box.py` passes `widen=(args.stage == "player")` into `PPO.load` so 108-dim checkpoints warm-start seamlessly into 112-dim runs.
  - **Pure RL & C MuJoCo exam:** Added distinct biomechanical rewards for L/R hooks (bent elbow, inward lateral sweep, torso whip) and L/R uppercuts (compact bent elbow, upward `+z` drive) in `Training/envs/player.py`; upgraded `tools/player_c.py` and `tools/promote_player_8.py` to grade all 12 skills (`balance`, 4 moves, `guard`, `jab_l/r`, `hook_l/r`, `upper_l/r`). Verified `pytest tests/test_player_env.py` (`3/3`, incl. 112-obs CPU rollout), `ruff` clean, Unity EditMode `PlayerHumanoidTests` (`6/6`).
  - **Restarted Phase 1 (`3.35 h` GPU -> `9.45 h` total):** `player6_maya` (resuming/widening `player_maya/latest.pt`, `0.45 h`), `player6_kim` (resuming/widening `player_kim/latest.pt`, `0.45 h`), `player6_grandma`/`player6_grandpa` (`0.5 h`), `player6_matt` (`0.4 h`), `player6_alan`/`player6_nick`/`player6_rachel` (`0.35 h` each) -> `promote_player_8.py --prefix player6_` -> Wave 3 (`6.10 h`).
- **Completed (`24/24` jobs `exit 0` at `22:11:24`, ~9.8 h wall, 12 brains auto-promoted, `brains_manifest.py --check: OK`):**
  - **Phase 1 (`8/8` `player.onnx`, `112`-obs 6-punch, all `12/12` `passed`):** `Alan` (`0.116 m/s`, sep `1.1/1.5 cm`), `Grandma` (`0.158`, `0.7/1.0 cm`), `Grandpa` (`0.123`, `1.5/2.0 cm`), `Kim` (`0.120`, `2.2/2.1 cm`), `Matt` (`0.095`, `1.3/2.5 cm`), `Maya` (`0.180`, **`6.7/7.1 cm` distinct**), `Nick` (`0.193`, `1.6/3.4 cm`), `Rachel` (`0.161`, `0.9/4.9 cm`). Deleted superseded `player_maya`, `player_kim`, and `player_ws`.
  - **Phase 2 (`Wave 3`):**
    - **`Grandma/getup.onnx` (`grandw3_up`):** **Promoted** (`1/20 -> 25/40 = 62.5%` pooled across 40 KDs, `3.2 s`, `max_diff=7.63e-6`).
    - **`Grandpa/getup.onnx` (`grandw3_up`, full `1.0` speed damping):** **Promoted** (`0/20 -> 24/40 = 60.0%` pooled across 40 KDs, `2.8–3.2 s`, `max_diff=1.14e-5`; removed `getup_speed_share` from Unity `Grandpa/config.json`).
    - **`Grandpa/match.onnx` (`grandpaw3_offense`):** **Promoted** (`2/7 -> 4/7`, `0.00/m` falls PASS, `85%` guard, `0.10/m` chin, `9/15` carry, `obs_state=true`, `max_diff=1.43e-6`).
    - **`Kim/match.onnx` (`kimw3_speed`):** **Promoted** (`4/7`, `1.26 -> 1.57/s @ 4.43 m/s`, `0.00/m` falls, `20/20` get-up, carry `30% -> 40%`, `obs_state=true`, `max_diff=5.72e-6`).
    - Held cleanly: `Grandma/match.onnx` (`1.33/m` falls vs Kim; kept Wave 2 `0.00/m`), `Referee/getup.onnx` (`30/64 -> 34/64 = 53.1% < 80%` bar).
  - Report: `docs/reports/2026-12-30-wasd-wave3.html`.
  - Unity PlayMode fix & check: zeroed opponent-glove/facing obs slots `[90..97]` in `MjBoxer.Observation.cs` for bag-trained player policies (`108`/`112` inputs, AI brains untouched) → PlayMode **`7/7` PASSED** (`PlayerModePlayTests 4/4` + `MjParityTests 3/3`), EditMode `136/136` PASSED.

## 2026-12-30 22:49 → 2026-12-31 08:23, Wave 4 overnight pure-RL campaign (`queue_wave4_overnight_9am.json`, owner approved till 09:00 AM)
- **Setup:** 22-job pure-RL queue (`9.20 h` GPU + CPU exams/auto-promotions, `--max-hours 10.1`, RTX 2060 idle, Unity closed, zero `--amp`, zero UNITE). Upgraded `Training/envs/player.py` with bent-elbow & forward/inward/upward 6-punch contrast rewards and `promote_player_8.py` with arc-separation tie-breaker (`>= +1.5 cm`).
- **Completed (`22/22` jobs `exit 0` at `08:23:48`, ~9.55 h wall, 6 brains auto-promoted, `brains_manifest.py --check: OK`):**
  - **Phase 1 (`player6p_*` + `promote_player6p`, 4 upgraded, all 8/8 `12/12`):** `Alan` (`0.116 -> 0.084 m/s`, sep `1.3 -> 3.1 cm`, `R 5.0`), `Rachel` (`0.161 -> 0.110 m/s`, sep **`2.9 -> 4.9 cm`, `L 5.1 / R 4.8 cm`**), `Nick` (`0.188 -> 0.102 m/s`), `Grandma` (`0.158 -> 0.132 m/s`, sep `0.8 -> 1.2 cm`). `Matt` (`0.092 m/s`, sep `1.9 -> 3.1 cm`), `Grandpa`, and `Kim` kept shipped `12/12`.
  - **Phase 2 (`Wave 4`, 2 match upgrades -> 8/8 roster unified on `v3` `obs_state=true`):**
    - **`Maya/match.onnx` (`mayaw4_realism`):** **Promoted (`3/7 -> 4/7`)** — `attack PASS 1.04/s @ 6.22 m/s`, `0.00/m` falls, head shots taken `-3.1×` (`1.16 -> 0.37/s`), chin `0.57 -> 0.10/m`, carry `58% -> 74%`, `obs_state=true` synced (`max_diff=2.86e-6`).
    - **`Alan/match.onnx` (`alanw4_realism`):** **Promoted (`3/7 -> 4/7`)** — fixed Wave 2 footing regression (`0.67/m -> 0.00/m` PASS), guard `45% -> 64%`, `0.00/m` chin, head share `18% -> 23%`, carry `25% -> 38%` (`max_diff=5.25e-6`).
    - Held cleanly: `Grandma/match.onnx` & `Grandpa/match.onnx` (rejected `1.33/m` footing regression; confirmed resuming from defensive Wave 2/3 match policies remains in a block-only local minimum — future elderly offense should warm-start from bag policies), `Referee/getup.onnx` (`34/64 = 53.1% < 80%` bar).
  - Report: `docs/reports/2026-12-31-wave4-overnight.html`.

## 2026-12-31 / 2027-01-01, Referee get-up + Rachel height adaptation + Wave 5 12-hour pure-RL campaign (`queue_12h_v5.json`, owner approved: 12 h)
- **Shipped earlier (`5a24ac2`, `79fa752`):**
  - **`Referee/getup.onnx` (`ref_up_v4`, 21 min pure RL from `up2_nick` with `--fresh-assist referee`):** **Promoted** (`88%` unaided floor recovery in `2.0 s`, `help 0.000`, `ORT 1.91e-5`, `542.6 KB` FP16, wired onto `Referee.prefab`).
  - **`Rachel/match.onnx` (`rachel_height_v5`, 15 min pure RL vs `maya=6 kim=2 nick=2`):** **Promoted** (`0.00/m` falls, overall attack `1.20 -> 1.47/s @ 4.9 m/s`, head `55% -> 65%`, **hits vs 1.40 m Maya `+96%` (`0.26 -> 0.51/s`)** while Maya's hits dropped `-44%`, guard `63% -> 71%`, chin `2.89 -> 2.00/m`).
  - `grandpa_offense_v5` (15 min resumed from `grandpaw3_offense`): rejected (`0.01 hits/s`, `1.45 blocks/s`) — confirmed resuming from defensive Wave 3 stays locked in block-only shell.
- **Wave 5 12-hour pure-RL queue (`Training/config/queue_12h_v5.json`, 22 jobs, `11.15 h` GPU + `~0.48 h` CPU, `--max-hours 12.0`, RTX 2060 6 GB idle, Unity closed, zero `--amp`, zero UNITE):**
  - **Phase A (`3.90 h` GPU):** Two-stage bag -> match breakout for **Grandpa** (`w5_bag_grandpa` `0.45 h` from `policy_grandpa.pt` -> `w5_match_grandpa` `1.50 h` with `--reset-critic`) and **Grandma** (`w5_bag_grandma` `0.45 h` from `solid_fw_grandma_lr` -> `w5_match_grandma` `1.50 h` with `--reset-critic`) to escape the `0.00/s` block-only local minimum.
  - **Phase B (`2.75 h` GPU):** **Matt** complete upgrade — `w5_up_matt` (`1.25 h`, `60% -> 80%+` get-up PASS) + handover bank + `w5_match_matt` (`1.50 h`, `3/7 -> 5/7+` punch speed `>=4.0 m/s`, head share `>=40%`, carry-on).
  - **Phase C (`1.50 h` GPU):** **Alan** Hit-and-Run speed & carry-on (`w5_match_alan`, `--seek-w 0 --stall-w 0`, `2.7 -> 4.0+ m/s`, carry-on `38% -> 75%+`).
  - **Phase D (`3.00 h` GPU):** Championship polish for **Maya** (`0.85 h`, carry-on `74% -> 90%+` + head-aim), **Kim** (`0.75 h`, carry-on `40% -> 85%+`), **Nick** (`0.70 h`, pushing `5/7 -> 7/7` full pass), and **Rachel** (`0.70 h`, pulling chin `2.00 -> <=1.5/m` + carry-on while keeping `+96%` vs Maya).
  - **Phase E (`w5_promote`):** `Training/tools/promote_wave5.py` runs apples-to-apples C MuJoCo 4.1.0 exams (`--rounds 2 --trials 20 --getup-no-drain --hit-min-v 2.5 --skip-heldout`), enforces strict zero-regression gates, exports FP16-slimmed ONNX winners with ORT parity verification, syncs `brains_manifest.json`, cleans intermediate `model_*.pt` files, and writes `Training/logs/exams/wave5_promotion_summary.json`.

## 2027-01-02 02:37 -> ~10:37, Wave 6 8-hour pure-RL extension (`queue_8h_v6.json`, owner approved: 8 more hours)
- **Wave 5 mid-run diagnosis (at 02:37, 19/22 jobs done, `w5_match_rachel` active):**
  - `w5_up_matt` lifted Matt get-up to `79–83%` floor / `71–75%` unaided (`help 0.000`, `2,015 it`); `w5_match_kim` (`1.07/s @ 4.2 m/s`, `0.27–0.39/s` vs Matt), `w5_match_matt` (`0.43/s @ 3.6 m/s`, `1.04/s` vs Nick), `w5_match_alan` (`0.38/s @ 3.3 m/s`), `w5_match_maya`, and `w5_match_nick` (`1.19/s @ 4.9 m/s`, `2.94/s` vs Maya) all completed `exit 0`.
  - Root cause of Grandpa/Grandma `0.00/s` bag runs discovered: their config `style` (`range_m=0.8–0.9`, `crowd=0.5`, `energy=1.2–1.3`, `taken=1.4`) kept them outside punching range (`dist 0.85–0.91 m`). `w5_match_grandpa` also tripped `--kl-abort 1.0` (`KL 2.67`) at `--lr 5e-5`.
- **Chained Wave 6 (`queue_8h_v6.json`, `--after logs/w5_done.done --max-hours 8.0`, starts immediately after `w5_promote` + `w5_done` at ~03:28, zero GPU contention):**
  - **Grandpa & Grandma cross-body breakout (`1.50 h` each):** warm-start from same-height `kimw3_speed/latest_kim.pt` (identical 21-joint `103`-obs `obs_state=true` layout) with `--reset-critic --lr 2e-5 --kl-abort 3.0 --style range_m=0.65 press=0.8 crowd=0.0 energy=0.8 taken=0.9 pace_s=0.35 block_w=0.02`.
  - **Get-up upgrades (`2.25 h`):** `w6_up_matt` (`1.00 h` from `w5_up_matt`, pushing `75% -> 85%+` PASS) + `w6_up_grandparents` (`1.25 h` dual-learner Grandma + Grandpa from `grandw3_up`, pushing `60% -> 80%`).
  - **Speed & under-pressure finish (`1.50 h`):** `w6_match_alan` (`0.75 h` vs `matt=4`, lifting `3.3 -> 4.0+ m/s`) + `w6_match_matt` (`0.75 h` vs `kim=4 alan=3`, lifting `3.6 -> 4.0+ m/s`).
  - **Automated gate (`w6_promote`):** `Training/tools/promote_wave6.py` layers any Wave 5 promotions into its baseline, runs apples-to-apples C MuJoCo 4.1.0 exams, promotes strict-gain winners with FP16 slimming + ORT parity + `brains_manifest.json` sync, and writes `Training/logs/exams/wave6_promotion_summary.json`.






