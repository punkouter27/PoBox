# PoBox: live plan

Open items only. The plan as it stood on 2026-11-13, with every ticked task and the agreed design, is
[archive/tasks_2026-10.md](archive/tasks_2026-10.md). Task ids (D6, F1, G13 ...) are kept because the
logs and reports cite them. What was measured, run by run, is `rl_optimization_log.md`.

## Status (2026-12-10; versions reconciled to 4.1.0)

- The retrofit is done: the game runs on the embedded MuJoCo plugin 4.1.0 (Windows/Android/WebGL) with no PhysX in the fight (Phases 0, A, B, D1-D5).
- Eight AI boxers: Alan, Grandma, Grandpa, Kim, Matt, Maya, Nick, Rachel — all 8 also playable in 1P/2P/Heavy Bag via their shipped 12/12 6-punch player policies (`Assets/_Project/RL_Models/NAME/player.onnx`). Zombie was replaced by Rachel (2026-12-15), Trump by Alan (2026-12-16), and Sokol by Maya (2026-12-23).
- On the v3 body: Sokol, Nick (2026-11-02), Matt, Trump, Kim (2026-11-04), Rachel (built on it 2026-12-15, brains in training).
  Grandma and Grandpa are on v2: their v3 get-up fails (5 and 14 of 60).
- The referee and the ring-card walker are in the game on trained footwork.
- Open on v3: Trump's attack (0.11/s, mark 0.5), Kim's footing and carrying on, the under-pressure line for
  everyone, the grandparents' get-up.
- This PC (2026-11-13) is a fresh clone: no checkpoints, no `Training/.mj350` until installed, no Unity `Library`,
  an RTX 2060 with 6 GB. See `docs/AGENTS_REFERENCE.md` for the trainer's Python.

## Realism Roadmap (20 items, 2026-12-25)

### Phase 1 — Zero-retrain Unity, Physics, Rigging & Broadcast (shipped)
- [x] **#4 Kinetic-chain punch impulse** (`Fighter.ComputeEffectiveImpulse`): scales impulse by fighter mass, forward COM drive, planted foot, and throwing-arm fatigue.
- [x] **#11 Zone-specific physiology** (`Fighter.TakeHit`): heavy clean head shots boost daze (`1.15x`); clean body/liver shots drain reserve (`1.45x`) and stamina.
- [x] **#12 Per-arm local fatigue** (`Fighter.ArmFatigueL/R`): throwing punches fatigues that arm locally, recovering with rest and half on the stool.
- [x] **#13 Instant heavy-KO wave-off** (`Bout.ShouldWaveOffHeavyKo`): referee waves off brutal 0 HP shots (`>= heavyKoImpulse` N·s) immediately.
- [x] **#14 10-point-must judging** (`Judges.cs`): POWER, VOLUME (effective aggression), and CRAFT with ring-generalship tie-breaks.
- [x] **#16 Twist-bone roll & clavicle limits** (`SkinBinder.PoseTwistBones`): distributes forearm/upperarm twist on detailed rigs (e.g. Rachel) and tightens clavicle clamps (`±24°`, `2.2 cm`).
- [x] **#17 Exertion breathing & facial wear** (`FaceExpressionController.ComputeExertionModifiers`): mouth-breathing ramps below 55% reserve and eye-squint grows with head damage taken.
- [x] **#18 Directional sweat spray & scuffs** (`HitSpray.cs`, `CanvasMarks.cs`): spit/mist/dust keyed off glove velocity and floor impulses.
- [x] **#19 Physics-driven foley & crowd tension** (`AudioDirector`, `CrowdExcitement`): reactive hit/block/canvas audio and crowd excitement.
- [x] **#20 Unobstructed broadcast framing** (`MeleeCamera.ComputeClearPitch`): keeps wide camera pitch below the overhead truss and center screen (`maxHeight = 5.4 m`). Offline corner advice lives in `TacticalCornerEngine.cs`.

### Phase 2 — Pure-RL GPU training campaigns (pending owner GPU approval; no GPU jobs started)
- [ ] **#1 Hill-type muscles across roster**: enable `MuscleConfig.hill` (`envs/muscle.py` / `HillMuscle.cs`) and retrain all 8 boxers.
- [ ] **#3 Eliminate non-physical teleports**: ship passing referee `getup.onnx` (bar 80% unaided) and migrate Grandma/Grandpa to v3.
- [ ] **#6 Live-rule retraining**: retrain shipped brains under torque²/joint-speed² penalties (`Training/config/reward.json`) and `hit_min_v = 2.5 m/s`.
- [ ] **#7 Carrying-on & rope-escape handover banks**: expand mid-fight/rope-pinned handover states (`envs/boxing.py`).
- [ ] **#8 Distinct pure-RL styles**: extend Alan's blitz-cycle approach so all 8 boxers fight with distinct rhythms.
- [ ] **#9 Slips, pull-counters & parries**: add near-miss evasion + counter-window reward in `envs/boxing.py`.
- [ ] **#10 Survival clinching**: train hurt/dazed boxers (`hurt_start` + `clinch_w`) to tie up and smother until recovered.

### Phase 3 — Rig/Asset upgrades + retraining
- [ ] **#2 Physical damped neck DOFs**: add 2–3 neck joints to MJCF/prefabs for true chin-tuck and rotational head-acceleration KOs.
- [ ] **#5 Physical padded gloves & shoe–canvas friction**: standardize compliant glove contact (`solref`/`solimp`) and shoe traction.
- [ ] **#15 Rope-lean compliance & corner recovery**: tune sprung rope compliance and tie `Cornerman.cs` towel/ice motion to damage/fatigue.

## Cleanup leftovers (2026-12-15)

- [ ] Run the full EditMode + PlayMode suites on the cleaned UI (run so far: CupTests, BracketTests, OneScreenTests).

## Rachel (2026-12-15; took Zombie's slot)

- [x] Promoted after 1 h at the owner's request, all three brains `experimental`: footwork = Nick's shipped `policy.onnx`
      (passes her footwork exam 4/4), `match.onnx` from `rachel_match_n` (17 min from Nick's), `getup.onnx` from `rachel_up`.
      Exam 2/7 (guard, chin). Portrait taken and set on the Menu card.
- [x] Footwork training NaN (every boxer): a solver blow-up left NaN joints under a finite root; `envs/footwork.py` now
      treats any non-finite joint state as a fall; `envs/boxing.py` / `envs/getup.py` got the same guard the same day.
- [ ] Get-up: 0% unaided after 489 iterations. Longer run (and then the hand-over bank, which needs unaided rises).
- [ ] Match: longer gauntlet from `rachel_match_n` with the hand-over bank, then re-exam (mark: 7/7 lines).
- [ ] `tools/export_getup.py` builds a 100-input net; current get-up brains take 103 (exported by hand this time).
- [ ] Run MjParityTests and MjGateTests (PlayMode) for her; then `test_boxer_forge` and
      `RosterGridTests.ShippedRosterArchetypesAndValidation` should pass again.
- [ ] Optional: a recorded announcer name (`A_rachel.wav` is a Windows-voice stand-in); a boxing kit.

## Alan (2026-12-16; took Trump's slot)

- [x] Mesh: `BLENDER/2026-12-16_alan/fbx_to_glb.py` (Unity humanoid FBX; scanned head 164k -> 10k vertices; `Jaw_Open`,
      `Smile`) -> `SK_Alan.glb` (2.7 MB). 1.745 m, 88 kg (owner). `rigs/alan_bone_map.json`; v2/v3 bodies and the 7 pairs
      with real ropes; no self-contact in 25 poses.
- [x] Style "hit-and-run" (owner: stays away, then bursts in punching until tired, repeats): the blitz cycle in
      `envs/boxing.py` (style keys `blitz_hi/lo`, `blitz_w`, `rest_m`, `rest_w`, `rest_hit`), on his reserve; he reads
      the reserve (`obs_state`). The match CSV logs `blitz_share`.
- [x] Donors: Sokol's footwork (4/4 on Alan's body; Matt 3/4, Trump 2/4), Sokol's match and get-up.
      Before: stand 93% (FAIL), walk, turn 97%, corner 5%.
- [x] `solid_fw_alan`: footwork 4/4, corner kept 28% (Sokol's donor: 3/4, 5%); promoted (`experimental`).
- [x] Queue after the hold: `solid_up_alan`, then `alan_bank` -> `alan_exam_before` -> `alan_match` (2.5 h,
      `--obs-state`, no seek or stall pressure: they would pull him in while resting) -> `alan_exam`. Nothing promoted:
      `alan_match` 2/7 as before; `solid_up_alan` 3/20 unaided (was 5/12); `solid_fw2_alan` corner 22% (ships 28%).
- [x] Unity at the hold (14:40): Trump deleted (prefabs, mesh, `A_trump.wav`, portrait; `RL_Models/Trump` became
      `RL_Models/Alan`, `Entrant_Trump` became `Entrant_Alan`, both keeping their GUIDs). Alan built (BuildBoxer, corners,
      fingerprint, reference hold), swapped in place in Arena, Melee, Testbed, TrainingBag, WalkRace and Menu, and in
      the `TeethAnnouncer` prefab. His brains: his own footwork, Sokol's match and get-up (`experimental`). The game's
      copy of his config has `obs_state` off until his own match brain ships, since Sokol's reads the walk command there.
- [x] Menu picture: taken in the walk-on (face to camera), 320x416, set on his card.
- [x] Trump's models/v3 files and checkpoints stay in Training (owner: delete from the game).
- [x] Distinct style (owner): his card reads HIT-AND-RUN, a new archetype only the blitz cycle gets (it was going to read
      SWARMER, as Nick's does). Code, tests and voice slots swapped Trump -> Alan; `A_alan.wav` (Windows voice, David
      Desktop, rate -4, as Rachel's).
- [x] After `alan_match`: show that he is distinct (`tools/style_trace.py`, report `docs/reports/2026-12-17-alan-morning.html`).
      He is NOT: flurry 0% and 2.0 runs in a minute on the game's brain (Sokol's), 0% and 3.3 on his own `alan_match`.
- [ ] Alan's style for real: a fight brain on his body whose cycle changes what he does (saw-tooth distance, flurries
      in the blitz half), checked with `style_trace.py` and in the game before it ships.
      2026-12-25: 8 h pure-RL campaign (`queue_alan_8h.json`, report `docs/reports/2026-12-25-alan-8h.html`) promoted
      `alan8h_final` -> `match.onnx` (`0.60/s`, `0.00/m` footing, `0.00` head taken/s, `0.88 m`, `84%` in range,
      `12%` blitz, `46` thrown/min vs baseline `0%` blitz, `99%` in range, `9` thrown/min) and `alan8h_up` -> `getup.onnx`
      (`15/20` in `2.4 s`, `10/12` PASS on 12-trial exams), both `experimental`; `solid_fw_alan` kept (`alan8h_fw`
      failed `stand` at `93%`). Still open: punch speed (`2.7` vs `4.0 m/s`), carrying on (`2/15`), and stronger retreat
      past `1.5 m` between bursts.

## Maya (2026-12-23; took Sokol's slot)

- [x] Mesh: `RIGGED_MAYA.glb` -> `SK_Maya.glb` (walk cycle dropped, six face blendshapes added by `BLENDER/add_face_blendshapes.py`).
- [x] Body: 1.40 m / 40 kg (owner); `new_boxer.py` (trunk slimmed twice) + `build_v3.py` (women's de Leva masses, head 0.111 m, cubes 8, 7 pairs); Unity compile 0 differences.
- [x] Style: Sokol's boxer-puncher weights kept (ALL-ROUNDER). Age 1.0, speed 1.0, strength 0.60.
- [x] Brains: Sokol's shipped policy/match/get-up ONNX carried over (`experimental`, donors); gate fixtures on her body (falls 4% / 25).
- [x] Game: Sokol deleted; Maya prefabs; swapped in Arena/Melee/Testbed; TrainingBag, WalkRace and FaceLab rebuilt; voice, habits, animal voice, announcer clip, portrait, entrant profile, roster/voices manifests; face captures and showcase re-captured with Maya.
- [x] Her own brains (`config/queue_maya.json`, 27 jobs, 19:22-08:28): `maya_fw` 3/4 -> `maya_fw2` **4/4** (walk 0.03 m/s off) -> `maya_fw3`/`fw4` 4/4 (corner handover 10-12%, weak); `maya_up`->`up2`->`up3` get-up 12/12 in 1.8 s; `maya_match_final` boxing exam **5/7** (footing 0.00, attack 1.00/s, guard 58%, chin 0.00, get-up 11/12; **under pressure** and **carrying on** fail). Imported: `policy.onnx` <- `maya_fw3`, `match.onnx` <- `maya_match_final`, `getup.onnx` <- `maya_up3` (slimmed, max_diff 0.0; manifest recorded, `experimental`); gate fixtures re-recorded (5.00 s up, 0% falls / 25).
- [x] Overnight behaviour queue ran (behaviours: corner handover, get-up rounds, ringcraft rope/cutoff/circle + guard/blade/escape, pressure hurt-start/head-share/head-aim/seek/stall, craft combo/repeat/throw/accuracy, final polish; `exam_v2` after each, `style_trace` before/after).
- [x] Skills contest, old vs new brains (2026-12-24): Maya's Elo 1136.59 -> **1192.05** (mean place 7.0 -> 5.0, 0 -> 3 podiums); WALK 8->6, BACKWARD 8->2, SIDESTEP 7->7, TURN TEST 8->6, SHOVE LADDER 4->3, PAD WORK 8->2, UP-DOWN 8->5, ENDURANCE 5->6; logs `Training/logs/skills_compare_old.json` / `_new.json`.
- [x] Menu portrait retaken from a walk-on frame (the intro guard put an arm across her face).
- [x] Menu: SWAP and RAND chips removed (`Menu.uxml`, `MenuView.cs`); settings gear kept.
- [ ] Recorded announcer name (`A_maya.wav` is the Windows Zira stand-in) and her own recorded voice clips.

## No ghosts, real ropes (2026-12-16, owner)

- [x] No body passes through another. The one exception: a leaving boxer passes the ropes. Real sprung ropes in the
      trainer and the game. Neutral corner over a count. The referee is solid.
- [ ] `queue_solid.json`: footwork from mid-fight states (8 boxers), then get-ups among solid bodies and ropes
      (8 boxers plus the referee), then exams. Promote only what beats its `*_before` exam.
- [ ] Referee `getup.onnx` (`solid_up_referee` reached 33% unaided over its last 250 iterations, bar 80%: not shipped): export at 103 inputs, and set `getUpPolicy` on his MjBody in the
      Arena. Until then he is teleported back to his feet when down (the last non-physical step left).
- [x] `solid_fw2_*` (owner 2026-12-16): all eight walking brains again with hand-over share 0.7, after Alan's runs;
      promote what beats the shipped exam. Only Matt's did (corner 25% vs 22%); promoted 2026-12-17.
- [ ] PlayMode gates after promotion: `RingRulesTests.OverACountTheOtherGoesToANeutralCorner` and
      `MjCollisionTests.EightBoxersDoNotGoThroughEachOther`. The melee ending with everyone counted out to ten is the rule (owner, 2026-12-16): the test now stops there and judges by at least 500 steps.
- [x] Ring-out = instant KO with two slow-motion replays of the fall (bout and free-for-all). Test:
      `RingRulesTests.OutOfTheRingIsAKnockoutReplayedTwiceSlowly`. It compiles but has not been run yet.
- [ ] Referee walking from his get-up's hand-over states: `solid_fw_referee` passed in C MuJoCo (4/4, corner 40% vs 13%)
      but lay down on the canvas in the game 2 s into his first count (A/B replay, old brain stays up): reverted. Needs
      an in-game check (or his count walk in the trainer) before the next try.
- [ ] 2 pm pause (`solid_hold` creates `logs/queue.hold`): promote the walking brains that beat their `*_before` exams,
      run the corner-walk and ring-out tests in Unity, then delete the hold.
- [x] fightlog separator shows as "Â·" (mojibake) — normalized to ASCII `|` with explicit UTF-8 in `FightLog.cs`.

## Rules while working

- **Parity rule:** if a boxer stands in C MuJoCo and falls in Unity, stop training and fix the cause first.
- One GPU job at a time. Do not start one while another session's run is on the GPU.
- Every training run: clear obsolete TensorBoard runs, start TensorBoard and the viewer, log the run and the
  decision in `rl_optimization_log.md`. Runs over 30 minutes: close the Unity editor, and write the HTML chart
  report (three charts, three reading levels) that `AGENTS.md` asks for.
- Scenes and prefabs are authored in the editor through the Unity CLI or MCP, not generated by code.
- A UI change gets an annotated before/after screenshot in an HTML report.
- Tick a task when it is done and verified. Commit to `master` at the end of each numbered group.

## Exam lines and pass marks

The boxing exam (`Training/tools/exam.py`, C MuJoCo 4.1.0) has seven lines: footing, attack, guard, chin, getting
up, carrying on, and under pressure (since 2026-11-03: at least 0.25 punches landed a second against the boxer's
hardest opponent). The footwork exam is `Training/tools/footwork_c.py --exam`.

| Rung | Behaviour | Pass mark |
|---|---|---|
| R0 | Stand | upright 20 s under 10-30 N s shoves and 1 kg cubes at 5 m/s, 95% of episodes |
| R1 | Walk | tracks 0.3-1.0 m/s within 0.15 m/s over 10 s; at most 0.2 falls a minute |
| Gate | Unity parity | replay output difference under 1e-4; 5 s closed loop: upright in both, cadence within 10%, RMS torque within 15%; fall rate within 0.05 of C MuJoCo over 25 episodes |
| R2 | Turn | opponent anywhere in 360 degrees; faces within 15 degrees inside 3 s, 90% |
| R3 | Get up | standing unaided 1.5 s within 8 s, 80% (60% within 9 s for the grandparents) |
| R4 | Attack | at least 0.5 punches landed a second at 4 m/s times the boxer's speed factor |
| R5 | Guard | stops at least 30% of head shots, or takes under 0.3 a second |
| R6 | Chin | legs taken at most 1.5 times a minute under the daze rule |
| R7 | Carrying on, footing | up 3 s after a get-up, 90%; at most 0.2 unprovoked falls a minute against all opponents |

Every rung also has to keep each joint's 99th-percentile speed under its human limit.

---

## The v3 move (the current front)

- [ ] V1 Grandma and Grandpa on v3. Get-up: 5/60 and 14/60 with `v3u5` (2026-11-03); the helping hand stuck at
      22-24% and 0% unaided. More of the same will not do it: strength (their "age") or getting up off the ropes
      is the owner's call. Attack and footing also fail for both on v3.
      2026-11-13: `v3u7_grandpa` get-up passes 59/60 in 2.7 s against Grandma (Match still fails: 48/59 up at 3 s);
      `v3u6_grandma` get-up 27/30 in 4.2 s in `exam_v3m_grandma`. Attack and match still need work.
- [ ] V2 Trump's attack: 0.11/s with `v3c1_trump` (mark 0.5). His reach is the roster's shortest (0.44 m shoulder
      to wrist); the punching recipe did not work with or without a fresh critic.
      2026-12-09: `gauntlet_trump_v2` (7-opponent `train_gauntlet.py` on 4.1.0, `--value-huber 10 --hit-w 2.5 --seek-w 0.40 --fall-penalty 18`)
      promoted to `Trump/match.onnx`: doubled 4.1.0 attack (`0.05/s at 1.6 m/s` -> `0.11/s at 2.1 m/s`, `58%` head, landing on all 7 opponents)
      while keeping `0.00 falls/min` footing and `0.00/min` chin; still below 0.5/s mark.
- [ ] V3 Kim: footing about 2 falls a minute, attack 0.39/s, carrying on 49/60 on `v3m3_kim`. `v3p1`, `v3p2` and
      `v3f2` were worse.
      2026-12-09: `gauntlet_kim_v3` (`sokol=2`) hit `0.69/s` (`0.00 falls/min` vs 6/7) but dropped carry-on (`9/10 -> 8/12`)
      and Sokol footing (`0.67 -> 1.33/min`); kept shipped Kim (`4/7`). Next pass needs `--handover` bank starts.
- [ ] V4 Under pressure: 0 of 8 passed on 2026-11-03. Matt and Zombie land 0.02/s on each other (a stand-off).
- [x] V5 Nick, Sokol, Matt, Zombie: re-run the CPU Elo (`tools/elo.py`) after the November promotions.
      2026-11-13: 112-bout `tools/elo.py` run written to `Assets/_Project/Data/Resources/cpu_elo.json` (`Nick 1448`, `Kim 1334`,
      `Sokol 1334`, `Matt 1075`, `Zombie 830`, `Grandpa 773`, `Trump 734`, `Grandma 471`; `Grandma/match.onnx`
      currently holds `v3m_grandma` which scored `1-26-1`).

These replace the October items they grew out of: C6, C7, C8, D7, D8, D9, G8, G13, K11, K12, H8, R11.
Their notes are in the archive.

## Progressive training (2026-11-25)

The batch is in (`Training/envs/limits.py`, `curriculum.py`, `terrain.py`, `nav.py`, `momentum.py`, `Training/hierarchy.py`;
flags in `Training/README.md`, tables in `docs/README.md`). Short verification runs only (2026-11-25: minutes each,
every flag in one run, no NaN; two defects fixed, see the entry in `docs/README.md`); nothing has trained to a brain.

- [ ] P1 Run the ladder once: `--stage footwork --curriculum auto --terrain --nav-share 0.3` on `models/v2/matt_solo.xml`
      warm from Matt's footwork brain, 1 h, then `tools/footwork_c.py --exam`. What to look for: the rung log line
      (`[curriculum] rung ...`, printed every 10 iterations) reaching `sprint`, `nav_rate` climbing above 0.5 (it
      only can once a rung asks for walks and the navigate rung is in; `--nav-share` is kept, not overwritten),
      and no rise in `stand_fall_rate` after a promotion.
- [ ] P2 Do the hard limits cost the punch: a match run with `--torque-cap 0.7 --act-lag 8` against the same seed
      without them, `hits/s` and `hit_speed` compared. A cap that costs punches is a cap the game should not adopt.
- [ ] P3 Mirror augmentation and a shared encoder on a shipping run: `--mirror-aug 0.5 --shared-encoder --sym-coef 0.1`
      for one match run; check `mirror_aug` in the CSV and that the exported ONNX still matches Unity
      (`MjParityTests`), since the shared trunk is a new graph shape.

## Phase D: on a phone

- [x] D6 Android build with the 3.5.0 arm64 library; run on a phone; frame pacing and inference cost measured.
      2026-10-04: runs on a Pixel 9 Pro (Android 17): 60 FPS, frame 16.7 ms, physics 0.46 ms, 1.2 GB. Open: a
      longer session on the phone, and heat.
      2026-11-13: Pixel 9 Pro `261113` 1v1 + 8-way Melee run verified: `60 FPS`, frame `16.7 ms` (worst `16.8 ms`),
      physics `0.64-1.05 ms`, brains `2.90-3.20 ms`, GPU `8.3-8.6 ms`, `SETPASS 45`, `TRIS 83.9k`, `GC 0.0 kB`,
      memory `1556-1640 MB`, `SCALE 0.80`; `dumpsys thermalservice` `Thermal Status: 0`.
- [ ] G10 A device run of SHARE and Twitch chat (the Android paths are not compiled in the editor).
      2026-11-13: SHARE verified on Pixel 9 Pro (KO card saved via MediaStore to `Pictures/PoBox` and opened
      native Android Sharesheet). Twitch chat still untested on device.
- [ ] I8 A phone run of the new effects (the ripple's full-screen copy and the replay's depth of field cost most),
      and of the beams' look in the overhead shot.
- [ ] J10 A phone run of every state (back button, cutouts, frame pacing, heat). Goes with D6, G10, I8.

## Phase F: the free-for-all (owner, 2026-10-15)

The free-for-all (`Assets/_Project/Scenes/Melee.unity`, `FreeForAll`) runs the 1-on-1 brains in a crowd: each sees one
opponent (the nearest on its feet), every body is solid, and bodies pile. Bumping into a third boxer (never seen
in training) makes them fall, and a get-up policy taught with one opponent standing clear often cannot rise beside
other bodies. The game works round it. Training is the real fix. The owner's ask: **a motivation to seek out where
the closest opponent is and move forward to attack.**

- [x] F1 `envs/crowd.py` + `tools/build_crowd.py` (`--stage crowd` in `train_box.py`): 4-fighter solid-body crowd mode
      in the 6.1 m ring (2026-12-09), observing the nearest opponent on its feet (103 obs) with 0.4 m switch hysteresis;
      covered by `tests/test_crowd_env.py`.
- [x] F2 *(flag in, 2026-10-16: `--seek-w`; wired into `CrowdEnv` 2026-12-09)* Reward for closing on the nearest
      opponent on its feet when outside punching range, plus hit, guard, and fall terms.
- [x] F3 *(first half in, 2026-10-16: `--ropes-start`; perimeter spawns wired in `CrowdEnv` 2026-12-09)* Episodes start
      at the ropes facing in; open: mid-melee bank starts and multi-hour training (`ffa_crowd_matt2` 20 min smoke rejected
      by anti-regression gate).
- [ ] F4 Get-up in a crowd: `envs/getup.py` with bodies lying beside and over the learner, so a get-up policy
      learns to climb out of a pile.
- [x] F5 Exam: `Training/tools/ffa_exam.py` (C MuJoCo 4.1.0 free-for-all benchmark: slips/min, hits/min, KOs) built and
      baselined on all 8 shipped boxers (`Training/logs/ffa_baseline.json`, 2026-12-09: Matt `3.80/m`, Kim `6.27/m`, Trump `19.41/m`).
- [ ] G11 Free-for-all slips in the first 20 s: needs the crowd training above.
- [ ] R12 Train boxers to step round bodies on the canvas: `--bodies N` built and staged
      (`Training/queues/queue_melee_staged.json`); `--obs-bodies` exists in `train_gauntlet.py`. Not run on v3.

## Boxing quality

- [ ] M3 The punch mix: repeat share rose for all eight after m10; try repeat decay 0.4, combo 0.3, head weighted up.
- [ ] G14 The spam itself: a charge for the same punch over and over (flags `--repeat-decay`, `--combo-w` are in).
- [ ] H7 Clinch training: episodes that start dazed (`--hurt-start`), so `--clinch-w` is ever paid.
- [ ] G15 A real neck (head body on a soft joint) in the bodies.
- [ ] I7 Head spheres: 95% of the head's half-width is in models/v3 (K10); check the six v3 boxers, and the
      grandparents when they move.

## Game features

- [ ] H6 The cornerman against the real API (needs `ANTHROPIC_API_KEY` for `server/corner_proxy.py`), and on a
      phone (plain HTTP or https).

## Assets

- [ ] G7 Blender arena props left over from 2026-10-16 (venue props I3 were done later; check what is still missing).
- [ ] R14 Open hands (only Matt has fingers), Kim's stretching arms, Grandma's pale hair (the menu portraits leave
      gloves off by design).

## Housekeeping

- [ ] L2 Training disk clean-up. Moot on this PC (no checkpoints on disk); still open on the PC that holds the runs.
- [ ] L11 Play-mode tests (OneScreen, StateFlow, SceneIntegrity, FreeForAll, MjParity, MjGate) after any change.
      Last counts on record (2026-11-13, 124/125 PlayMode passed): MjParity 3/3, MjGate 24/24,
      OneScreen 74/74, SceneIntegrity 5/5, StateFlow 2/2, Feature 3/3, MjCollision 2/2, Mujoco 11/11,
      FreeForAll 0/1 (failed: only 2 boxers landed a punch in 20 s, Expected >= 4).
