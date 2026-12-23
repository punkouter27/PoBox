# PoBox: running history

Two physics-driven boxers fight in a ring while the game films it like a broadcast: cameras that cut on the
action, a scoreboard, three judges, a referee, a ladder, a crowd and a commentary line. The app starts on a
screen where the two boxers are picked. Portrait, one screen, nothing scrolls. Unity 6000.6.9f1, URP 17.6,
Cinemachine, UI Toolkit. The fight runs on the official MuJoCo Unity plugin 4.1.0, with no PhysX.

The editor version and the plugin version above are the current ones (`ProjectSettings/ProjectVersion.txt`,
`Packages/org.mujoco/package.json`); the dated entries below keep the version that was true when they were written.

This file is the running history, newest first. The overview is the root [README.md](../README.md), the live
plan is [tasks.md](tasks.md), the training log is [rl_optimization_log.md](rl_optimization_log.md), and
the house rules are [AGENTS.md](../AGENTS.md).

## Maya takes Sokol's slot (2026-12-23)

Owner: "replace sokol with Maya" (`RIGGED_MAYA.glb`, a Blender rig with a walk cycle). Sokol deleted outright, Maya a boxer-puncher, **1.40 m / 40 kg** (owner's numbers, 2026-12-23).
- **Mesh:** `RIGGED_MAYA.glb` -> `Assets/_Project/Environments/Models/SK_Maya.glb`; its walk cycle dropped and the six face blendshapes added in Blender headless (`BLENDER/add_face_blendshapes.py -- SK_Maya.glb`). 20 bones (hips, spine, chest, neck, head and .L/.R limbs), 18k vertices, one 1024 px texture. The mesh is 1.0 unit tall: the roster's 1.40 m sets the scale.
- **Body:** `tools/new_boxer.py` (trunk slimmed twice: torso 0.093, pelvis 0.107; 41.1 kg with gloves; no self-contact in 25 poses) then `tools/build_v3.py --only maya` (women's de Leva masses; head sphere 0.111 m, 95% of its 0.117 m half-width; cubes 8; 7 pair models). Unity's compile matches the trainer (`MjRetrofit.Check`: 0 differences).
- **Style:** Sokol's boxer-puncher weights kept (ALL-ROUNDER on the card). Age 1.0, speed 1.0, strength 0.60 (1.40 m against the 1.81 m reference).
- **Brains:** Sokol's shipped ONNX files carried over (`RL_Models/Maya/{policy,match,getup}.onnx`): `solid_fw_sokol` footwork, Sokol's match, `up2_sokol` get-up — all `experimental`; a footwork run of her own (`maya_fw`, warm from `solid_ws/policy_sokol.pt`) is queued. Gate fixtures recorded on her body in C MuJoCo from `solid_fw_sokol/latest.pt`: `reference_hold` (zero action, up 5.00 s), `reference_trajectory` (cube at 2 s, up 5.00 s), `falls.json` (4% over 25 episodes).
- **Game:** Sokol's prefabs, mesh, portrait, announcer clip and entrant removed; `Maya`, `Maya Red`, `Maya Blue` prefabs (`MjRetrofit.BuildBoxer/BuildCorners`); swapped in place in Arena, Melee and Testbed; TrainingBag, WalkRace and the Facial Expression Lab rebuilt; `Entrant_Sokol` -> `Entrant_Maya` and `RL_Models/Sokol` -> `RL_Models/Maya` (same GUIDs). Her voice (`VoiceProfile` f0 214 Hz), habits, SteppeWolf animal voice, `A_maya.wav` (Windows Zira voice), menu portrait taken in the arena's intro. Roster and voices manifests rebuilt (8 boxers, 8 ready); `docs/face_captures` and the facial-expressions showcase re-captured with Maya. EditMode 127/127, MjGateTests 24/24 (Maya included), CupTests, RosterGridMenuTests pass.

## Cleanup and optimization audit (2026-12-17)

- **Active roster (8 boxers):** Alan, Grandma, Grandpa, Kim, Matt, Nick, Rachel, Sokol (all 8 `policy.onnx` brains slimmed to ~862 KB with exact parity, verified in `Assets/_Project/RL_Models/brains_manifest.json`).
- **Pure RL & hygiene:** removed forbidden AMP/MoCap pipeline (`Training/amp.py`, `motion_tracker.py`, `Training/clips/*.bvh/*.npz`, `BoxingClipsTool.cs`), purged removed-boxer (`Trump`/`Zombie`) leftovers, pruned obsolete checkpoints/TensorBoard logs (~1.71 GB local), deleted `SCREENSHOTS/` and `docs/archive/`, and consolidated `Assets/Art/` into `Assets/_Project/Environments/` with `SK_<Name>.glb` naming.
- **UI/UX & CI:** simplified `Settings` (2×2 `AUDIO`/`PLAY`, X-Ray moved to Tab `DiagOverlay`), decluttered Arena `Hud` (removed `PunchCard`, `BrainCamPanel`, `HitMap`, `BalanceGauge`, peak `N·s`), extracted shared `PlayerControls.uxml`, aligned `Testbed` to `DiagOverlay`, cleaned `scripts/` and `.github/workflows/webgl.yml`, and relocated ~17 MB of test-only `reference_*.json` files to `tests/fixtures/mujoco/`.

## No ghosts and real ropes (2026-12-16)

The owner asked for no ghosts and realistic collisions at all times. The older entries below that describe ghost
layers (`SetGhost`, `SetBody`, the referee as a ghost) are history.

- **Contacts:** no body ever passes through another: boxer, referee, card walker, canvas, posts.
  - The only exception is a boxer leaving after the result (`MjRing.LayerLeaving`). It is solid to everything except
    the ropes.
  - Layers: boxers 1, world 2, crew 8, leaving 16. The ropes have contype 0 and conaffinity 1|8, so they touch bodies
    only, never each other or the posts.
- **Ropes:** the ropes are real bodies, 16 capsules each on two sprung slide joints, in the trainer's models and in
  Arena and Melee. A limp boxer can go out between them. `Fx/RopeFlex` draws the ropes from these bodies.
- **Neutral corner:** over a count, the boxer still standing walks on its footwork brain to the neutral corner farther
  from the one down (`MjBrain.ToNeutralCorner`). It is no longer held over the downed boxer. When the count ends, it
  squares up and boxes on.
- **Referee:** he is solid. When down, he rises on a get-up brain if his MjBody has one (`MjCrew.GetUp`). Otherwise
  he is put back on his feet, until his trained one is promoted.
- **Retraining:** `Training/logs/queue_solid.json` retrains every footwork brain from mid-fight states
  (`tools/make_fight_bank.py`), and every get-up brain among solid bodies and ropes, the referee's included.
- **Tests:** `RingRulesTests` is new. Its neutral-corner test fails until the footwork retrain is promoted.
- **Ring-out (owner):** a boxer whose pelvis goes 0.35 m past the rope line is knocked out at once
  (`Bout.RingOutNow`; the result reads "KO R2 0:31 · RING OUT"). Only the pelvis counts: a boxer draped over a rope
  boxes on, and one pushed through while still standing is out the moment its pelvis is. The commentary calls it
  ("X is OUT OF THE RING! Y wins: ..."). In the free-for-all, that boxer is out of the fight at once. The result card replays the fall twice: the last 4 s of the clip at a quarter of real speed
  (`MjReplay.NextSlower` / `NextLastSeconds`; `HudView.ringOutReplays`). The melee's replay button does the same.
- **Free-for-all:** a melee that ends with everyone counted out to ten is the rule working.
  `MjCollisionTests.EightBoxers` stops measuring there and judges by at least 500 steps.

## Where it stands (2026-11-13)

- **Eight boxers:** Matt, Zombie, Nick, Trump, Grandma, Grandpa, Kim, Sokol. Each has three brains (footwork,
  boxing, get-up) in `Assets/_Project/Agents/Boxers/NAME`. Ten bodies ship (Soldat and Timmy joined on
  2026-11-16) and the roster has sixteen slots (`MenuView`, the cup's round of 16); a slot nobody fills is a BYE.
- **Six are on the v3 body** (`Training/models/v3`: human force each way, per-joint action scale, de Leva
  masses): Sokol and Nick (2026-11-02), Zombie (2026-11-03), Matt, Trump and Kim (2026-11-04).
- **Grandma and Grandpa are still on v2.** On v3 they got up 5 and 14 times of 60 (2026-11-03). The last log
  entry says more of the same training will not do it; the approach is the owner's call.
- **Known weak lines on v3:** Trump's attack (0.11 punches landed a second, mark 0.5), Kim's footing (about
  2 falls a minute) and carrying on, and the under-pressure line, which nobody passed on 2026-11-03.
- **Crew:** a referee and a ring-card walker are MuJoCo bodies with trained footwork (`Assets/_Project/Agents/Crew`,
  `Training/models/crew`).
- **Last test counts on record (2026-12-05, later):** PlayMode 161/162 (WalkRace 5/5, OneScreen 90/90, SceneIntegrity
  6/6, MjGate 24/24, MjParity 3/3, MjCollision 3/3, FreeForAll 1/1, StateFlow 2/2), 0 `warning CS`. The one failure is
  `SpeedDeterminismTests`: the same seeded bout at 1x does not always repeat itself (the two outcomes differ from step
  250 or from step 2000, in the editor and in batchmode, alone or after the other fixtures); it fails the same with the
  day's walk race work taken out, so it is the bout's own, not yet found. It passed in the 140/140 run earlier the same
  day.
- The design documents in [20261004](20261004) describe the game as it was on 4 October (six boxers, v2 bodies).

## Rachel takes Zombie's slot (2026-12-15)

Owner: "replace the ZOMBIE with a skinned mesh named Rachel"; Zombie deleted outright, Rachel an infighter, 1.65 m / 54 kg.
- **Mesh:** the owner's AccuRig rig (`RIGGED_ACCURIG_Rachel.fbx`, Unreal skeleton) to `Assets/_Project/Environments/Models/SK_Rachel.glb`
  in Blender headless (`BLENDER/2026-12-15_rachel/`): ik bones dropped, four mouth shapes kept (`Jaw_Open`, `V_Wide`,
  `V_Tight_O`, `V_Open`; the first mesh `LipSync` can move by blend shape), 1.65 m, textures 2K (6.7 MB).
- **Body:** `tools/new_boxer.py` then `tools/build_v3.py --only rachel` (women's de Leva masses), 8 cubes, the speed limit,
  fatigue 8 kJ, the punch rules and `blend_steps` 15, as Kim's. The waist is `spine_03` (`Training/rigs/rachel_bone_map.json`):
  with the guessed `spine_01` the torso capsule sat in the thighs in every pose. No self-contact in 25 poses; she holds her
  guard 5 s with no brain in C MuJoCo; Unity's compile of her prefab matches the trainer's (the Arena's own 4 geoms aside, as Kim).
- **Style:** Timmy's infighter weights with power 1.4 (body 2.0, range 0.56, press 0.8): the card reads BODY PUNCHER.
- **Game:** `Rachel`, `Rachel Red`, `Rachel Blue` prefabs (`MjRetrofit.BuildBoxer/BuildCorners`; `Mesh()` now also finds
  `SK_NAME.glb`; a missing `models/v2/zero_policy.onnx` no longer stops `BuildBoxer`). Every scene's Zombie instance swapped in
  place (`PrefabUtility.ReplacePrefabAssetOfPrefabInstance`, so MatchSetup, the ring and the ladder keep their links);
  `Entrant_Zombie` renamed `Entrant_Rachel` (same GUID). Her voice: a woman's `VoiceProfile`, her own habits, the hyena call;
  the announcer's `A_rachel.wav` is Windows' David voice, an approximation of the other names' voice.
- **Brains:** none yet; she runs the zero policy until her queue (`Training/logs/queue_rachel.json`: footwork, get-up,
  hand-over bank, match, exam; pure RL, warm from Kim's brains) is examined and promoted. `test_boxer_forge` and
  `RosterGridTests.ShippedRosterArchetypesAndValidation` fail until then (no brains).

## Cleanup pass 2: the residue of the first one (2026-12-15)

The 2026-12-14 cleanup (`788b088`) pruned UXML and files but left code pointing at them. This pass:

- **Fixed what it broke:** `train_getup.py` imported the deleted `train_getup_cpu` (`renormalise` is now in
  `train_getup.py`); tests and tool defaults that read the deleted `models/v2/matt_*` now read `models/v3`
  (`build_v3.py` derives pair names from `models/v3`); `pyproject.toml` lost the deleted `server/` path and
  declares `tensorboard`/`pillow` (`train` group) and `playwright`/`imageio-ffmpeg` (new `tools` group).
  Git tracked `Entrant_GRANDMA.asset` etc. while the disk (and `RepoStandard`) use `Entrant_Grandma.asset`.
- **Removed dead game code** (about 3,300 lines of C# and 190 of USS): pre-fight bets (`Prediction`), the ring
  map, the per-screen debug panels and fps chips (the Tab `DiagOverlay` is the one overlay), `LocalLlmCorner`
  and the `Online/` folder, `ReplayArchive` (written, never read), `RingReflections` (a second probe over the
  scene's), the double render-scale governor (`BroadcastQualityGovernor` alone now, editor-gated, reading
  `PerfTelemetry`'s thermal headroom), one-off editor menus (`UpgradeWiring`, `ForwardPlusSetup`, `SceneExtras`,
  `ArenaVenueTool`), the menu's head-to-head strip, the HUD/Menu POBOX title (the version stays, bottom right).
  `DiagOverlay`'s benchmark button is editor/development-build only (its corner toggle stays, rule C12).
- **Simpler screens:** the menu has one SKILLS entry (the walk-race button opened the same eight events);
  WalkRace lost its mislabelled AGAIN (`restart`) button. `ShowcaseRunner` has its own file.
- **Retired one-off training tools:** `finish_realism4c`, `stage_v3` (+ `bench_match`, `train_resilient`,
  `rescale_actions`), `leaderboard`, `exam_rules`, `warm_player`, `head_diag`, `carry_diag_v3`, `mass_audit`,
  `rom_audit` (their reports are in `docs/archive/`), the staged realism4 queue, `pd_gains_proposal.json`; the
  `.mj350` (MuJoCo 3.5.0) paths are gone.
- **Repo:** old HTML reports moved to `docs/archive/{reports,2026-10-04}`; the one workflow now runs Python
  checks on push/PR and deploys only on a `webgl-*` release or a manual run (no `always()` / `needs` chain);
  `com.unity.modules.unitywebrequesttexture` dropped (glTFast uses it only behind its define);
  `scripts/clean.ps1` also clears `__pycache__`, `.pytest_cache`, `.ruff_cache`.
- **The cup runs on `Bracket`** (tournament-standard spec item 1): `Career` keeps its API and file but its draw
  and results are a saved eight-place `Bracket` (seeding ties broken by the bracket's hash); `Bracket` gained a
  minimum size and `EnterLate` (a newcomer takes an unused bye). Old `career8.json` saves are not resumed.
- **Kept on purpose:** `SCREENSHOTS/`
  (the UI-report standard), `com.unity.modules.accessibility` (URP's editor uses the namespace), Bob's
  `Bob Red/Green` prefab names (the `NAME Red/Blue` convention).
- **Scenes:** the `VideoClipExporter` and `IntentArrows` objects came out of `Arena.unity` / `Melee.unity` through the
  editor (`eval`), and both scripts are gone.
- **Two old test failures fixed:** the tank meter's fill is pinned to its track (it spilled 2 px when the pod
  shrank it); the knockdown test keeps its boxer down until it lands (a fresh boxer knocked down at the bell is
  down 2 s and gets up before reaching the canvas) and waits in game time, not frames.

## Realism pass 2: what a punch is, the judges, the tank, full rounds; new training terms (2026-12-09, later)

Three bouts watched in the WebGL build (Matt v Zombie, Kim v Zombie, Trump v Grandpa) against what a professional
bout looks like: the boxers stood chest to chest all round, square and upright, hands low; 0% of punches landed to the
head (a pro bout is about three quarters); Matt "landed" 69% (pros 30%), mostly 1-2 m/s shoves from inside; Kim landed
0 of 27 and won a round 10-9 on VOLUME; Zombie, forearm resting on Kim's glove, was credited with ~120 blocks a round;
Kim was "running on empty" 30 s into round 1. Changed in the game (no brain retrained for these):

1. **A punch is 2.5 m/s or more** (`MjRing.punchMinSpeed`, was 1.0, the trainer's `--hit-min-v`): slower is a touch,
   with no landed count, push, damage or daze.
2. **One block per punch** (`MjRing.TrackBlocks`): the attacking glove has to come 30 cm clear before another stop is
   counted against it.
3. **Activity alone scores nothing** (`Judges`): VOLUME's credit for punches thrown counts only once that boxer has
   landed one clean in the round (`ThrowingWithoutLandingScoresNothing`).
4. **The tank lasts a round** (`MjRing.staminaScale` 2.5 on every config's `fatigue_j` x strength; 1 = the trainer's).
5. **Harder shots rock for longer** (`Fighter.staggerSecondsMax` 0.9 s at twice the stagger speed; a body shot rocks
   from 1.5x it).
6. **PRO** (Settings, VIEW): full-length rounds, 3:00 with 1:00 on the stool, from the next bout (`Bout.FullRounds`).

1 and 4 hold the AI boxers only (`MjRing.Realism`): a player's boxer (config `player_commands`, Bob) keeps the trainer's
1 m/s and tank, which its brain was trained under; with them the 2P choreography of `PlayerModePlayTests` failed (the
Bobs did not close or retreat far enough), and passed 4/4 twice without them. Tests: EditMode 106/106, 0 `warning CS`;
PlayMode 176/178, then the two re-run: PlayerMode 4/4 (twice) after the scoping, and `RosterGridMenuTests` failing the
same with this pass's ring values taken out (card 1 436 px against 440: the menu grid, other work in progress).

For the brains (`Training/envs/boxing.py`, `train_gauntlet.py`, all off by default so past runs are unchanged):
`--hit-min-v`, `--smother-w` (chest to chest charged), `--guard-w` (idle hands at the chin), `--blade-w` (bladed
stance), `--circle-w` (moving round the opponent near range), and `--stall-w` / `--stall-s` wired into the gauntlet;
`tools/exam.py` reports `close_share` (time with the pelvises under 0.75 m; the shipped brains stand 0.62-0.81 m apart) and `mean_gap_m`, and takes `--hit-min-v`.
The staged runs are `Training/queues/queue_realism2_staged.json` (six v3 boxers, 30 min each, CMU-mocap AMP), run
the same evening (owner: "do all"; results in `rl_optimization_log.md`). **Matt promoted** (exam 3/7 -> 4/7, attack
now passes at 1.15 hits/s, chest to chest 33% -> 14% of the time); Zombie, Kim, Trump, Nick and Sokol keep their
shipped brains (each lost an exam line or head share).
The owner then had all six realism2 brains copied into the app (uncommitted; `git checkout
Assets/_Project/RL_Models` restores the shipped ones).

Realism pass 3 (overnight 2026-12-09/10, results in `rl_optimization_log.md`):
- **Referee breaks clinches** (`Referee.cs`, `MjCrew.SetSolid`, `MjRing.Part`): when the boxers stay within 0.55 m for
  2 s he steps in beside them, calls "Break!" and parts them with 260 N on each trunk for 1 s. Within 1.35 m of the
  fight (until 1.65 m) he is a ghost to the boxers, so punches pass through him; he keeps 2.1 m clear otherwise.
  PlayMode test `RefereeBreaksAClinchAsAGhost` added, not yet run (needs the editor closed).
- **Guard pose from mocap**: `Training/tools/guard_pose.py` -> `clips/guard_pose.json`; `--guard-pose-w` in training.
- **Teach them to miss**: the exam counts throws and reports landed share; `--accuracy-w` / `--accuracy-cap` in
  training; the gate requires landed share <= 50% and a head-share floor. All six 2 h runs failed the gate, so no
  brain changed: the accuracy term made them throw less, not miss more.
The owner then had all six realism3 brains copied into the app anyway (uncommitted, replacing the realism2 copies;
`git checkout Assets/_Project/RL_Models` restores the shipped ones).

## Boxers' sounds 2: human voices, breath debt, wear, Lombard, habits, the crowd's side (2026-12-10)

Ten more, to make each boxer sound like a person in a fight. The rules are pure in `HumanVoice`; the director applies
them in `AudioDirector.Human.cs` (each behind its own toggle under "Human realism").

1. **A voice from its body**: formants from height (vocal-tract length, from `standingPelvisHeight`), pitch from mass
   (manifest voices only; one built from its mass already has it), both clamped. The default boxer keeps its voice
   exactly. Lungs from height and mass set each `BreathModel`'s pace and depth.
2. **The cry lags the hit**: a head shot's hurt cue comes 60-150 ms later (later the harder and more dazed); past 85%
   dazed, often silent. A body shot's air is still forced out on the contact.
3. **Breath locked to punching** (`HumanVoice.AirDebt`, `BreathModel.Recover`): each punch's breath out is owed; when
   the combo stops, one deep breath in, ragged when much was owed. In the corner the breathing slows over the break.
4. **Wear** (`VoiceProfile.tilt/fry/nasal`, `VoiceSynth.Wear.cs`): hurt and the bout's progress move a boxer to tier 1
   or 2, and its 5x5 cells are rendered again: duller, breathier, creaky at the ends, nasal after face damage. One cell
   a frame in the background (`VoiceMatrix.WarmCell5`); until it is ready, the tier below plays.
   **Mouthguard** (`VoiceMatrix.mouthguard`, 0.6): angry, hurt and insult cells are said round it; celebrate and happy are not.
5. **Lombard**: against a loud hall, voices up to +4 dB and 9% higher, effort cues a level harder.
6. **Habits** (`HumanVoice.Habits`, `VoiceSynth.Habit`): snorts, guard clicks and lip smacks in lulls, a cough after
   a good body shot, a spit in the corner, a guard click at the next bell. Rates come from the boxer's name (TRUMP snorts,
   ZOMBIE smacks). A "chatty" share also scales its taunts.
7. **Impact**: a sub-100 Hz thump (`ImpactSynth.Thump`) under body shots and heavy head shots; a soft slap has its top
   rolled off (harder is brighter, not only louder); no clip or synth variant twice running.
8. **Clinch and feet**: a body-on-body thud when they come together fast, a soft canvas brush on small steps.
9. **Mix**: every landed punch pumps the crowd bus (up to `pumpDb`); voices are louder on close shots (ringside mic)
   and quieter on wide ones.
10. **Crowd**: gasps and swells 0.2-0.4 s after the punch; a rumble and an "ooh" as a hurt boxer is trapped on the
   ropes; a home corner (`homeCorner`, red by default) cheered harder, the visitor's big moments sometimes booed; the
   crowd chants a boxer's name (`VoiceSynth.Chant`, its syllables from the name).

Tests: `HumanRealismTests` (10). 9 ran outside Unity against the built assembly; the matrix one needs
`AudioClip`. EditMode in Unity not run (the editor had the project open).

## Boxers' sounds: contacts from one force pulse, where it landed, breath (2026-12-09)

Ten realism changes to the procedural sound of the boxers (`Assets/_Project/Core/Scripts/Runtime/Audio`):

1. **Flesh, not drums** (`ContactSynth`): each mode of what was struck is a resonator driven by noise times the
   contact's force, its ring cut to the set's Q (`maxQ`: flesh 3-6, bone 8-10, boards 18), its pitch gliding down
   from a crushed start (`glide`). The old modes were pure sines with Q near 40: a woodblock.
2. **One force pulse drives everything**: a half-sine as long as the contact (longer the harder, shorter the faster,
   a bottoming-out spike past 60% force); the slap is noise shaped by |dF/dt|, the crack, teeth, sweat and thump hang
   off the same timeline.
3. **Live** (`ImpactModalSettings.liveSynthesis`, on): every punch rendered as it lands from its own force, speed, place,
   sweat and height into a ring of reused clips per kind; the banks (made by the same renderer) are the fallback.
4. **Where it landed** (`ContactZones`, five new `ContactKind`s appended: Jaw, Nose, Temple, Liver, Arm): the contact
   point in the struck boxer's frame picks chin (teeth clack), nose (wet crunch), temple, forehead, liver/ribs, chest,
   forearm or glove. Their sets are in `ImpactModalSettings` (the asset got the four old sets' new fields).
5. **Winded** (`VoiceSynth.Winded`): a body shot forces the air out with the contact itself, cutting off what that boxer
   was saying; a heavy one wheezes and groans after.
6. **The punch's breath** (`VoiceSynth.PunchHiss`): "tss" through the teeth round a guard, let go when MuJoCo has the
   glove near speed (or at a per-punch lead); ragged, longer and lower when spent.
7. **Each boxer breathes** (`BreathModel`, one per boxer on a 3D source, `BreathAndWhooshSynth`): uneven in and out
   breaths, nose when fresh (snorts), mouth round the guard when spent (catch-breaths, a little voice), holds after a
   body shot and gasps. Not in a browser (no `OnAudioFilterRead`): WebGL keeps the panting takes.
8. **The glove's air** at about the fifth power of its speed, pitch eased, the loop fluttering with shed vortices; the
   old event-fired whoosh in `BreathAndWhooshSynth` is gone (it doubled the director's).
9. **The microphone's view**: a hit on the far side of the one struck is muffled and quieter, everything darkens with
   distance (a low-pass on each pool voice), the canvas reflection is in each live hit, a heavy one drives the
   microphone into a soft clip and a low thump.
10. **Between punches**: sweat rising round by round in every flesh contact, leather creaking and skin smacking in the
   clinch, rubber-sole stick-slip squeals on hard slides.

Tests: `AudioRealismTests` (13), EditMode 106/106. PlayMode not run that day (a training job had the GPU).

## Behaviour tests: the walk race (2026-12-05)

Menu TESTS (beside DEBUG) opens the behaviour tests, one scene each. The first is `WalkRace.unity`: the eight boxers
on their footwork brains walk 50 m on a straight eight-lane track (1.22 m lanes, start and finish lines, cones every
10 m, a gantry at the finish) in front of a stand. ON YOUR MARKS / SET / GO, a live order on the board, then a result
sheet: place, time, metres a second against the pace asked, falls, and how far each one strayed from its lane's
centre line. The menu has SPEED 1X/2X/4X, AGAIN, STANDINGS and MENU. Each runner is asked for the fastest walk it
was taught (1.0 m/s times its speed factor: Kim 1.1, the grandparents 0.75); the ring the brain feels is kept centred
on it, so its ring inputs stay in what it was taught.

- `Mj/MjTrack.cs` runs it (prefixes, start, steering, timing, falls stood up after 2 s, DNF at twice the expected
  time); `Broadcast/TrackCamera.cs` follows the pack; `UI/WalkRaceView.cs` + `UI/WalkRace.uxml` are the screen.
  `Editor/WalkRaceScene.cs` (menu PoBox/Scene/Build Walk Race) builds the scene from Testbed's world and the base
  prefabs and puts it in the build after Melee.
- **What it found:** the footwork brains, asked to walk straight from a stand, swing 40-60 degrees right in the first
  second and hold it (Matt, Zombie, Trump, Nick, Kim; Grandma does not). C MuJoCo shows the same with no steering
  (Matt 5.4 m right after 8 s), so it is the brains, not the game; the walk exam cannot see it, since it measures
  speed in the body's own frame. With a turn-only steer capped at 0.4 rad/s Matt strayed 3.8 m. `MjTrack.Steer` now
  uses all the brains were taught: turn up to 1 rad/s (times the speed factor) toward a point 1.5 m ahead on the
  centre line, and a sideways walk back to it (1 m/s a metre, at most 0.4 m/s), both in the body's frame.
- **Result (`WalkRaceTests`, 4x speed):** all eight finish without a fall; Kim 44.7 s (1.12 of 1.10 m/s), Matt 49.4,
  Trump 50.0, Nick 50.0, Sokol 50.3, Zombie 50.5, Grandpa 65.7, Grandma 67.0 (0.99-1.01 of the pace asked); at most
  10 cm off the centre line (mark: 61 cm, half a lane).
- A retrain with a heading term on the walk would remove the veer itself; not wanted (owner, 2026-12-05: the app is
  for the boxing, not the racing), so steering stays the answer.

### Walk race v2 (2026-12-05, later): events, steering effort, hazards, history, start, camera, atmosphere

- **Events** (menu EVENT): WALK, BACKWARD (facing back up the track), SIDESTEP (facing the stand) and SLALOM (a cone on
  each lane's centre line every 4 m, the path weaving 0.4 m either side), all inside `_draw_cmd`'s ranges; PACE 100,
  80, 60 or 40% of the event's top (forward 1.0 m/s, backward and sideways 0.4, times the speed factor).
- **Steering effort:** what steering asked beyond what the path itself needs, as a share of the most the brain was
  taught (STEER on the result) and as mean and peak walk and turn corrections (readings). It shows what a lane-keeping
  result hides: on the walk Nick needs 37%, Trump 18%, Kim and Grandpa 9%.
- **Hazards** (menu): every runner shoved every 3-6 s (10-30 N s) and a cube from the testbed's pool thrown at somebody
  every 1.5-3 s, from a seeded generator (the same race meets the same hazards). On the walk nobody fell: 10-15 shoves
  and 1-7 cubes each, the same places, times within 0.4 s of the clear race.
- **History:** every finished race goes into `Application.persistentDataPath/walkrace_history.json` (newest 200) with
  each runner's brain fingerprint (`MlpPolicy.Fingerprint`, FNV-1a over the weights; `MjBoxer.BrainId`). The result
  sets each time beside the last race run with the same settings (green quicker, red slower, NEW for a changed brain).
  Two clear walks in a row gave the same times to 0.1 s: the race is deterministic.
- **Start:** a beep at ON YOUR MARKS and at SET, the bell at GO; REACT is the time from GO to 10 cm down the track
  (0.14-0.26 s on the walk, 0.28-0.48 s backward and sideways). ROLLING START eases the pace in over 1 s.
- **Camera** (menu CAMERA, or tap a name on the board): AUTO, PACK, SIDE (from the stand), FOLLOW (close behind one
  runner) and FINISH (high in the stand level with the line; AUTO cuts to it while somebody is within 5 m of the line;
  slow motion at 0.35x as the leader crosses).
- **Atmosphere:** a name tag over each runner (its place once over the line, DOWN on the canvas), lane numbers painted
  behind the start, a finish tape a lane in halves that swing open as each runner breaks it, the crowd's bed, swell,
  applause and groan, and the announcer ("the winner", the name; "down" at a fall). Sound and dressing are
  `Audio/RaceAudio.cs` and `Broadcast/TrackDressing.cs`; nothing new is a MuJoCo body.
- **Results** (`WalkRaceTests`, 4x; every runner finishes unless said):

  | Event | Times | Pace of asked | Falls | Most off path |
  |---|---|---|---|---|
  | Walk | Kim 44.7 s ... Grandma 67.0 s | 0.99-1.02 | none | 10 cm |
  | Slalom | Kim 45.6 s ... Grandma 68.5 s | 0.97-1.00 | none | 11 cm |
  | Backward | Sokol 119.8 s ... Grandpa 199.6 s | 0.80-1.05 | Matt 1 | 15 cm |
  | Sidestep | Kim 121.1 s ... Grandma 182.7 s | 0.90-1.03 | Sokol 3, Grandma 3 | Grandma 126 cm |

  Walk and slalom are held to the marks (over the line, within a fifth of the pace, inside half a lane, and no fall on
  the slalom); backward and sidestep are run to their end and logged, with no marks: they are where the brains are weak.
- UI report: `SCREENSHOTS/2026-12-05-walk-race-v2/` (after only: the race was never built before).

### UP-DOWN (2026-12-05, later): ten falls and get-ups, as fast as each can

- **The drill** (menu EVENT UP-DOWN, `MjTrack.Event.UpDown`; owner's choices): ten reps on the start line. Odd reps the
  legs go (drives at 0.04, as a knockdown leaves them); even reps it is shoved over standing on its footwork brain (a
  push on the trunk of 1.6 N s a kg from a seeded side, 1.5 times harder each time it stays up, legs going after the
  third). Down, it lies 2 s (a bout's count holds it 1.5-4.2 s), then its get-up brain has it as `MjBrain.BeginGetUp`
  hands it over (reserve at least 0.5, drives whole, the get-up speed share). Up is the get-up exam's: pelvis at 0.88
  of standing height and upright for 1.5 s. Not up within 8 s (the hold aside) is DNF. Time is GO to the last hold.
- **Spacing:** the field stands in three rows 3 m apart down the track (lanes 1, 4, 7; 2, 5, 8; 3, 6), so a body on
  the canvas is clear of the lanes beside it. Side by side (1.22 m) bodies tangled and few got up at all.
- **Result columns:** TIME, REPS, BEST / AVG / WORST get-up (s, from the hand-over to standing), PUSH (shoves it took);
  the board shows `3/10 DOWN|RISE|FALL`, the tags the reps. History key `UP-DOWN|x10|hold 1.5|seed 1`; the brain
  recorded for a drill is the get-up brain (`Runner.Brain`).
- **Results** (Unity, 4x; the run is deterministic within a session, not between sessions):

  | Boxer | Reps | Best / mean get-up | Note |
  |---|---|---|---|
  | Grandpa | 10 (70.0 s) | 1.8 / 2.8 s | the only one to finish |
  | Grandma | 9 | 1.7 / 2.8 s | |
  | Zombie | 4-9 | 1.5 / 2.4 s | |
  | Matt, Nick, Trump, Kim, Sokol | 1-2 | 1.2-4.6 s | out on rep 2 or 3: lying flat (pelvis 0.17 m, upright 0.15) |

  **The weakness it shows:** every get-up brain stands from a crouch or a sit (the legs-go rep leaves them at ~0.7 m),
  but most cannot stand from flat on the front or back. Unproven: whether the bout's hand-over (stand-in opponent in
  front, at its real distance) helps them there. Proposed check: the C get-up harness (`footwork_c.py
  --getup-policy`) from flat starts, before any training is talked about.
- `WalkRaceTests.UpDownRunsTenFallsAndGetUps` holds the drill, not the brains (everybody goes down, ends finished or
  out, the shoved reps are shoved, somebody gets up twice); the table is logged. UI report:
  `SCREENSHOTS/2026-12-05-updown/`.

### Ten skills events and the SKILLS CONTEST (2026-12-05, later)

- **Events** (`Mj/MjTrack.Skills.cs`, walk race menu rows 2-3), each scored by its own measure, ranked at the end:
  GET-UP FLAT (laid flat four ways, get-up brain), SHOVE LADDER (pushes from four sides, x1.35 each, until it falls),
  TURN TEST (the exam's turn, eight bearings), STOP-AND-GO (six stops at full pace: run-on, time to still, go
  reaction), SHUTTLE RUN (4 x 10 m, turn times), FIGURE-8 (two laps, error off the curve left and right), CUBE STORM
  (16 cubes 4-19 m/s: sway, knocked off its spot), PAD WORK (boxing brain, 30 s at a still stand-in: hits, rate, glove
  speed, falls), CHASE (1.2 m behind a hare that speeds up and slows: gap error), ENDURANCE (3 min walking forward and
  back under shoves, reserve drained as in a bout: falls early and late, when it ran empty).
- **What they show** (Unity, all eight):

  | Event | Best | Worst | The weakness |
  |---|---|---|---|
  | Get-up flat | Nick 4/4, mean 1.4 s | Grandpa, Sokol 3/4 (both fail face down) | from a clean lying pose all but two stand every time: UP-DOWN's failures come from the poses real falls leave |
  | Shove ladder | Matt, Nick 1.3 N s/kg | Grandpa 0.7 (from the front) | front and left are the weak sides for most |
  | Turn test | Sokol 8/8 | Kim, Trump, Zombie, Grandpa 6/8, two falls each | the 170-degree turns: they spin at up to 8 rad/s and overshoot |
  | Stop-and-go | Nick, Trump 9 cm | Kim 22 cm | all stop inside 0.7 s; nobody falls |
  | Shuttle | Kim 41.5 s | Matt one 19 s turn; Grandma, Grandpa slowest | turning round on the spot |
  | Figure-8 | Sokol 1 cm | Zombie 5 cm (right turns 9) | steering hides it: small for all |
  | Cube storm | Nick, sway 12 deg, 6 cm | Sokol down at cube 14 (17 m/s), Grandma knocked 70 cm | only Sokol falls |
  | Pad work | Nick 54 hits, Zombie 41 | Grandma, Grandpa 0; Trump 8 falls, Kim 7, Sokol 6 | most boxing brains fall over working the pads |
  | Chase | Grandma, Sokol 1 cm | Kim 13 cm worst | speed tracking is good for all |
  | Endurance | Matt 18 falls | Grandpa 41 | **every boxer's reserve is empty 17-30 s in**, then it falls about every 5-10 s |

- **SKILLS CONTEST** (main menu, over CUP / FIGHT / ALL): the walk race scene runs the fifteen events in turn at 4x
  (clear, full pace, standing start), the result of each for 6 s (NEXT skips), then a final scoreboard. Each event is
  rated into a skills Elo of its own (`League/SkillsContest.cs`): every pair of boxers is a game won by the one placed
  higher (both out, or level, a draw), K 32 / 7 a pair, all from the ratings before the event, so it is zero-sum. Saved
  after every event in `persistentDataPath/skills_elo.json` (`schema_version` 1, ratings, events, wins, the newest 50
  scoreboards), written to a .tmp and swapped in, the last file kept as .bak and read if the file is damaged. The
  scoreboard ranks by Elo won in the contest, then wins, then mean place.
- **First full contest** (editor, 8x, about 4 minutes): Nick +94.6 (1294.6; 4 wins, 11 podiums), Matt +35.0, Sokol
  +29.7, Kim +12.5, Grandma -19.5, Zombie -26.9, Trump -47.5, Grandpa -77.8. Totals sum to 8 x 1200.
- Tests: `WalkRaceTests.EverySkillEventRunsToItsEnd` (ten), `SkillsContestRunsFromStartToFinalScoreboard` (the whole
  contest, short versions of each event, from the menu's request: order, one winner an event, zero-sum, scoreboard
  order, file, backup, damaged-file fallback); `OneScreenTests` for the menu and the new tables. UI report:
  `SCREENSHOTS/2026-12-05-skills-contest/`.

### Eight events (2026-12-05, later): the fifteen cut to one per skill

- **Kept** (owner: "only the optimal 8"), one for each thing a boxer needs, in the contest's order: WALK, BACKWARD,
  SIDESTEP (footwork three ways), TURN TEST (pivoting to face), SHOVE LADDER (balance under hits), PAD WORK (punching),
  UP-DOWN (getting up from real falls), ENDURANCE (stamina). Menu: two rows of four.
- **Removed, with why:** SLALOM and FIGURE-8 (steering; TURN TEST covers it, and FIGURE-8 told them apart by 1-5 cm),
  SHUTTLE RUN (walking and turning: WALK and TURN), STOP-AND-GO (ENDURANCE walks, stops and walks again), GET-UP FLAT
  (UP-DOWN tests getting up from the poses real falls leave), CUBE STORM (SHOVE LADDER measures the same with a known
  push; only Sokol fell), CHASE (every boxer 1-3 cm: it separates nobody). Their code, menu buttons, tests and the
  slalom's cones (removed from the scene through the editor) went with them; with no weave left a lane's path is its
  centre line. Old runs of the removed events stay in `walkrace_history.json` under their names.
- **Stamina, measured** (no training): the reserve drains by |torque x speed| summed over the joints
  (`MjBoxer.Tire`, 8000 J x strength, back over 20 s), so it runs empty once that passes 400 x strength watts (192 W
  for Grandpa, 441 W for Trump). Backed out of the reserve sampled live in ENDURANCE, as a share of that line for the
  field (median): standing 0.28, walking back at 0.4 pace 1.05, walking forward at 0.8 pace **1.62** (340-770 W). In
  the fight log's bouts since 2026-11-16 boxers stood still most of the time (about 20-30 W) and spent 140-1100 W
  whenever they moved. So walking empties a boxer in a bout as fast as on the track; bouts only hide it by standing
  still. Also: ENDURANCE drained the reserve while a boxer was down and getting up, which a bout (`MjRing`) does not.
- **Why, and what changed:** the walking (footwork) brains were trained with fatigue off (`Training/envs/footwork.py`,
  `fatigue_on = False`); only the match brains were trained with it (`envs/boxing.py`), and they learned to stand
  still. Owner's choice (2026-12-05): ENDURANCE no longer drains the reserve, as the walking brains were taught; it
  is 3 min of walking under shoves, columns FALLS, EARLY, LATE, FELL (first fall), DOWN (seconds on the floor),
  DRIFT. Result, all eight: **no falls at all** in 3 min (drift 4-13 cm). Every one of the 17-41 falls before came
  from the drain, and the event separated nobody.
- **So the shoves grow** (owner, 2026-12-05): every 3-6 s from a random side, a kilogram's worth each as SHOVE LADDER's,
  0.2 N s/kg at GO rising evenly to 2.0 at 3 min (give or take a quarter). Columns FALLS, EARLY, LATE, FELL (first
  fall), PUSH (the push that did it), DRIFT. Unity, all eight:

  | Boxer | Falls (early / late) | First fall | Push then |
  |---|---|---|---|
  | Zombie | 19 (2 / 17) | 86 s | 1.1 |
  | Nick | 19 (2 / 17) | 53 s | 0.7 |
  | Sokol | 21 (3 / 18) | 49 s | 0.8 |
  | Matt | 21 (3 / 18) | 37 s | 0.6 |
  | Kim | 24 (4 / 20) | 52 s | 0.8 |
  | Trump | 25 (7 / 18) | 43 s | 0.7 |
  | Grandpa | 27 (8 / 19) | 38 s | 0.7 |
  | Grandma | 29 (9 / 20) | 41 s | 0.6 |

  Walking, they go down at 0.6-1.1 N s/kg, under SHOVE LADDER's standing 0.7-1.8: a walking boxer is easier to floor.
  Past about 1.2 everybody falls to nearly every push, so the second half's falls are much alike; the first half
  and the first fall are where they differ.
- Tests: `WalkRaceTests` 10/10 (the contest asserts it runs every event once, eight in all); `OneScreenTests` for the
  menu and the tables. UI report: `SCREENSHOTS/2026-12-05-eight-events/`.

## MuJoCo 4.1 collision layers in the game: body masks follow the geoms (2026-12-05)

MuJoCo 4.1 also filters contacts by each body's `body_contype`/`body_conaffinity`, which the compiler sets to the OR
of the body's geoms and nothing updates afterwards. The trainer was fixed on 2026-12-02 (`3e9a192`,
`Training/envs/layers.py`); the game was not, and it moves geoms between layers at run time: the downed boxer's ghost
layer (`MjRing.SetGhost`), the free-for-all's states (`SetBody`), the walk out after a result (`SetLeaving`), the
ring's world layers at bind and the crew's (`MjCrew.SetLayers`). Measured in the game before the fix: a boxer on the
leaving layer went 90 cm through the canvas (only the pelvis shape still met it), and every stale mask was 1/1
against geoms of 19/27 on the world body.

`Mj/MjLayers.SyncBodies` (the twin of `sync_body_layers`) recomputes the body masks after each of those five writes.
`MjCollisionTests.ALayerChangedAtRunTimeStillStandsOnTheCanvas` holds Matt Red on the leaving layer for 2 s of a bout:
fails without the fix (-89.5 cm, stale masks), passes with it (lowest shape 1.4 cm above the canvas, no stale mask).
The ghost layer itself cannot be held by a test (`MjBrain` writes the down state every frame) but goes through the
same writes. Every match brain promoted on 2026-12-03 was in this suite: PlayMode 140/140.

## Cleanup pass: one reference check, one naming rule, two split classes (2026-11-25 update)

A pass over the repo's hygiene, done from a measurement rather than a grep. Two editor menu items now do the
measuring, and three tests keep it true.

**The audit (`Assets/_Project/Core/Scripts/Editor/RepoStandard.cs`).** `PoBox/Repo/Standard Report` writes
`Temp/repo-standard.txt`: the naming violations, and the assets nothing reaches, walked with
`AssetDatabase.GetDependencies` from the build scenes, all of `Assets/_Project/Scenes` (the tests open
`Testbed.unity` by path), every `Resources` folder, and the render pipeline assets that hang off
`ProjectSettings/QualitySettings.asset`. A text grep is not a substitute and was measured to be unsafe: the
seven icons in `UI/Icons` are reached through `project://database/...` URLs in `Theme.uss` and the Arena
lightmaps through the binary `LightingData.asset`, so a GUID scan calls 16 live assets dead.

**What the report found, and what was removed or renamed.** 116 naming violations; 12 assets unreached.
`PoBox/Repo/Apply Standard Fixes` then, all with `AssetDatabase.MoveAsset`/`RenameAsset` so every GUID — and
so every scene and prefab reference — is kept: 11 prop prefabs took `PF_`, 23 materials and 4 strays moved into
`Environments/Materials` as `M_`, 64 first-party clips took `A_` (the Kenney pack keeps its own names), and the
ten `Entrant_NAME` profiles became `Entrant_<Name>` (MjRetrofit now finds a profile by its display name, not by
a file name it used to build). Deleted: the 7 pre-rename materials (`Pad_Red` and friends, which
`UpgradeWiring` had already superseded), Lil Matt's announcer take (he was retired 2026-10-16) and
`Audio/Real/whoosh.wav` (the glove whoosh is synthesised), Unity's `Assets/_Recovery` crash scene, and four
`InitTestScene*.unity` files an interrupted test run had left. `scripts/run_tests.ps1` sweeps those now.

**Two classes split, no behaviour change.** `MjBoxer.Observation.cs` holds the observation pass
(`Heading`, `StandIn`, `Observe`, `Bodies`) and `MjRing.Seats.cs` holds where a boxer is put (`Place`, `Hold`,
`Release`, `SetDown`…). `MjBoxer.Observe` now narrows each number into the policy's `float[]` as it clamps it, so
`Infer` converts nothing for a narrow brain; a wide one copies the 103 and narrows only the three body inputs.

**Runtime hygiene.** The keyboard-only controls (`F1`–`F4`, space, `R`, the free camera's WASD) are
`#if UNITY_EDITOR || DEBUG`, so a release player keeps only Escape and Tab. The diagnostics overlay no longer
lays anything out or searches the scene while it is hidden, finds the boxers once a second while it is up, and
shows draw calls, set-pass calls and garbage a frame. The app mode, the docked panels and the static switches
share one place: `ScreenChrome.Show` for the docking (the three screens had drifted, one hiding all three
panels and two hiding only the opposite one) and `RuntimeState` for the statics, which clears every published
`Instance` at `SubsystemRegistration`.

**What was tried and put back.** Removing packages by grep is not safe here: `com.unity.pipeline` is the
bridge the Unity CLI talks to the editor over, and taking it out of `manifest.json` left the editor unable to
answer a single command (a `TypeLoadException` in `PipelineServerStartup`), which is how this was found.
`Packages/manifest.json` is unchanged.

**The gates.** `RepoStandardTests` (EditMode) fails on a new unprefixed prop, material or first-party clip, on
an `Entrant_` that is not PascalCase, and on a boxer with a brain and no ladder entry; `RuntimeStandardTests`
pins the 103/106 observation layout, the static reset and the docking rule; `tests/test_repo_standard.py`
(fast tier) checks that the docs name the Unity version in `ProjectVersion.txt`, the plugin version the trainer
pins, and everyone on the roster, and that no staged training queue still puts a second MuJoCo on
`PYTHONPATH`. That last one was real: 81 entries across 8 staged queues pointed at `Training/.mj350`
(MuJoCo 3.5.0) while the game, the trainer and `pyproject.toml` are 3.15.0; the folder and the entries are
gone (the folder to `../PoBox_quarantine_2026-11-25/`, with the abandoned checkpoints `r0_matt`, `r1_matt`,
`_benchmark` and `_benchmark_warm`).

`scripts/clean.ps1 -DryRun` lists the generated output (Build/, Builds/, Logs/, Temp/, the stray WebGL burst
artifact at `Data/Plugins/`, `MUJOCO_LOG.TXT`) and deletes only what git does not track: 815 MB on this PC.

## Older history

Everything from 30 September to 31 October 2026 is in
[archive/README_history_2026-10.md](archive/README_history_2026-10.md), moved there word for word on
2026-11-13. It also holds the first build's reference sections: "What was built", "Measured", "Running it"
and "Things that cost time, worth knowing". The plan as it stood, with every ticked task, is
[archive/tasks_2026-10.md](archive/tasks_2026-10.md). The October training log is
[archive/rl_optimization_log_2026-10.md](archive/rl_optimization_log_2026-10.md).

## Progressive training: physical limits, a rung ladder, terrain, obstacles (2026-11-25, later)

Twenty more trainer upgrades, the progressive set: what a body physically is, how a skill is grown from the one
below it, and what the rung above a walk asks for. **All of them are off unless their flag is given**: with no new
flag the envs are exactly as they were and every shipped brain stays valid. Unity ML-Agents and UE5
LearningAgents are not in this repo (AGENTS.md: no ML-Agents); every item is in the repo's own PPO
(`Training/ppo.py`) and its MuJoCo Warp envs.

**Physical constraints on the agent** (`Training/envs/limits.py`, `envs/constraints.py`; on `train_box.py`, one
group, applied as the last thing a drive target passes through):

| What | Flag | Notes |
|---|---|---|
| Gravity scaling | `--gravity-scale 0.1` | each world feels g x (1 +- s); the observation's "down" is that g |
| Motor torque caps | `--torque-cap 0.7`, `--torque-var` | the drive's force range, scaled a world, written into `mw.actuator_forcerange` and into the target |
| Actuator latency | `--act-lag 8 --lag-var 0.2` | first-order motor lag, 8 Hz bandwidth (separate from `--domain-rand`'s integer delay) |
| Compliant joint stops | `--soft-limit 0.08 --rom-w 0.01` | inside the last 0.08 rad of a joint's range the target gives way; the press is charged (rt_rom) |
| Range-of-motion readout | (with `--soft-limit`) | `rom_use` in the run's stats |

**Curriculum and hierarchical reuse** (`envs/curriculum.py`, `config/progression.json`, `hierarchy.py`):

| What | Flag | Notes |
|---|---|---|
| The rung ladder: balance -> walk -> sprint -> navigate | `--curriculum auto` (or a rung's name) | promotes/demotes on the run's own stats, with a hold and an EMA; the rung's knobs are written into the live env |
| Sprint rung | `--sprint-share 0.5` | walk episodes that ask for 1.4 m/s up to `cmd_fwd_max`, paid for a stride past 0.35 s |
| Obstacle navigation rung | `--nav-share 0.3 --nav-obstacles 2` | a goal 2-4 m away, cubes parked across the line, the command steers to it (envs/nav.py) |
| A shared encoder | `--shared-encoder` | one trunk behind actor and critic: half the parameters, one body state |
| Freeze the low-level encoder | `--freeze-layers 2 --freeze-until 200` | the new rung learns its head on top of locomotion, then the encoder is let go |
| Reuse a trunk across stages | `--reuse-trunk checkpoints/<run>/latest.pt` | copies the encoder (never the head), shared or separate |
| Mirror data augmentation | `--mirror-aug 0.5` | half of each rollout is trained mirrored, so one step teaches both sides |

**Behavioural expansion** (`envs/terrain.py`, `envs/momentum.py`, `envs/nav.py`, plus the get-up stage that
already exists):

| What | Flag | Notes |
|---|---|---|
| Terrain adaptation | `--terrain` (all classes), `--terrain mild,steep`, `--terrain-bump` | flat/mild/steep floors drawn every episode: slope (tilted gravity), friction, uneven-ground kicks |
| Momentum-aware turning | `--momentum-w 0.1 --turn-accel 12` | the yaw command ramps at 12 rad/s^2; yaw jerk beyond it is charged (rt_mom) |
| Leaning into a turn | `--lean-w 2` | the centripetal lean height x v x w / g is asked for and the miss charged (rt_tilt) |
| Recovery behaviours | `--stage getup` (existing), `nav` goals | the get-up brain is the recovery rung; a navigation episode is a recovery from a shove off line |

Not done in this pass, and deliberately: none of these are mirrored into the game (the game runs the nominal
body, as with `--domain-rand`), the C MuJoCo exams do not model the terrain classes or the motor lag, and no
run has used any of it yet (the GPU had another session's job on it). What was verified: `tests/test_rl_progression.py`
(16 tests: the formulas and the ladder in the fast tier, a full footwork env with every flag on, the shared
encoder with mirroring, freezing and a trunk copied between a shared and a separate policy).

**First runs, the same afternoon (2026-11-25, verification only: 3 x 128, 30 x 512 and 20 x 512 worlds, minutes
each, deleted after):** the trainer takes every flag in one run (curriculum, terrain, navigation, sprint, torque cap
0.7, 8 Hz lag, soft stops, gravity +-5%, momentum and lean, mirroring, a shared encoder held for 2 layers) with no
NaN and about 9,600 samples/s at 512 worlds on this PC's GPU; rt_rom, rt_tilt, rt_mom, rt_torque and the terrain
shares are all non-zero in the run's CSV. Two things the runs showed and fixed: a rung promotion could not turn its
own subsystem on (a run starting at `balance` that reached `navigate` got the `nav_share` knob but no goals, because
the nav env was only built at start-up), and a rung's default silently overwrote a knob given on the command line
(`--nav-share 0.3 --curriculum auto` spent the whole balance rung at 0). Now `curriculum.apply` calls the env's
`after_rung`, which lists the rung's terms and builds what it needs, a curriculum run declares every rung's column at
iteration 0 (so a promotion never widens the CSV), and an explicit flag wins over the rung (`kept from the command
line` in the log). `--terrain` alone now means every class, as the table says. Tests: 19 in
`tests/test_rl_progression.py`, 170 in the fast tier.

## Twenty upgrades: motion priors, a league, muscles, spray, decals, lip-sync, chat votes (2026-11-25)

Twenty upgrades went in on one day: eight in the trainer, twelve in the game. **Every trainer one is off unless
its flag is given**, so the shipped brains and the parity tests are untouched. In the game, the new pieces are
placed in the scenes and prefabs by one idempotent menu item, `PoBox/Setup/Wire 2026-11 Upgrades`
(`Editor/UpgradeWiring.cs`).

**Trainer** (`Training/`; flags on `train_box.py`, defaults off):

| What | Flag | Files |
|---|---|---|
| Adversarial motion priors: a discriminator over (s, s') judges style instead of clip tracking | `--amp`, `--amp-w 0.5` | `amp.py`, `ppo.py` (`PPO.set_amp`) |
| AMP for the get-up stage, on 6 CMU get-up takes (140_01-04, 08, 09) | `--stage getup --amp` | `amp.py prep-getup [--fetch]` -> `clips/getup.npz` |
| Self-play league: frozen snapshots + shipped brains, PFSP sampling, an exploiter | `--league`, `--league-boxers ...` | `league.py` |
| Domain randomisation: friction, mass, PD gains, actuator delay, dt jitter, sensor noise | `--domain-rand` | `envs/randomize.py`, `config/domain_rand.json` |
| Hill muscle: activation lag, force-length, force-velocity (replaces the linear speed limit) | `--muscle hill` | `envs/muscle.py`; Unity `Mj/HillMuscle.cs`, `Mj/MuscleConfig.cs` |
| Mechanical work penalty, sum of abs(torque x speed) | `--energy-w` (`mech_work` in `reward.json`, 0) | `envs/boxing_base.py` |
| Real hits as training shoves, from the fight log | `--hit-bank PATH` | `tools/hits_to_bank.py`, `envs/hit_bank.py` |
| Teacher-student distillation (privileged teacher, DAgger student on the 103 numbers) | `train_distill.py` | `train_distill.py` |

The Hill muscle runs in Unity only for a boxer whose `config.json` has a `muscle` block (none does yet), so
parity is unchanged; a brain trained with it writes the block and `speed_limit: false` into its policy config.
The C MuJoCo exams do not model the muscle yet: port it there before promoting such a brain.

**Game:**

- **Impact spray** (`Fx/HitSpray.cs`): spit on head punches over 6 m/s, mist off clean body punches, a ring of
  canvas dust at the first heavy landing after a knockdown. Built-in particles (VFX Graph needs compute shaders,
  which WebGL lacks), `Emit` only, no allocations.
- **Bruise swelling and sweat** (`FighterOverlay.shader`, `FighterSkin`): the 8 bruise marks now raise the head's
  overlay a few millimetres; a wet sheen grows with rounds and fatigue.
- **Blood and fall decals** (`CanvasMarks`): 8 blood and 6 scuff projectors that stay for the bout.
- **Splines** (`com.unity.splines` 2.9.2, already pulled in by Cinemachine): the ropes can take a spline rest
  shape and now have UVs; a **dolly camera** on an arc of rail films the intro before the first bell
  (`Fx/BroadcastDolly.cs`, `Shot.Dolly`, `BroadcastDirector.dollyCam`).
- **Towels** over the top rope at the red and blue posts (`Fx/VerletCloth.cs`, CPU Verlet, no PhysX).
- **CC0 materials** from ambientCG (`Environments/Textures/AmbientCG`, credits beside them): braided rope,
  leather pads, canvas fabric, towel.
- **Lip-sync** (`Audio/LipSync.cs` on every corner prefab): the procedural voices write a mouth track; Timmy and
  Zombie move their jaw bone, the others need a mouth transform assigned (no mesh has mouth blendshapes).
- **Modal impact sound** (`ImpactModalSettings`): resonances by contact (head, body, glove, canvas), louder and
  brighter with the measured impulse and glove speed.
- **Reactive crowd** (`CrowdExcitement`): punch rate, big hits, daze and knockdowns drive the crowd's level, a
  roar layer and how far the figures move (`_PoBoxCrowdExcite`).
- **Colour commentary** from Claude (`server/corner_proxy.py` `POST /commentary`, `Commentary.cs`): a round
  summary at each bell, a line after a knockdown at most every 45 s. Needs `ANTHROPIC_API_KEY` on the proxy;
  off or slow (5 s), the canned lines carry on. /diag lists it as Off until the proxy is hosted.
- **Chat votes** (`Online/ChatCorner.cs`, `ChatVote.cs`): between rounds Twitch chat votes `!pressure` /
  `!defend` / ...; the winner changes how the boxer spends energy next round. The brains have no tactics input,
  so the words cannot change which punches are thrown.
- **New boxer in one command**: `python Training/tools/new_boxer.py NAME mesh.glb --bone-map mixamo`
  (rig, MJCF, capsule fit, self-collision check, roster entry).

Also: `pyproject.toml` and `uv.lock`, deleted by accident in `0fdbc09`, are back (CI's `uv sync` needs them).

## Walk-on moves: shadow boxing from motion capture, no training (2026-11-23)

The 10 s walk-on shows each boxer's signature warm-up for 5 s, red first and then blue. Nick uses his
video capture; the other signatures use CMU motion capture. Nothing is trained: MuJoCo is stopped, so `Sim/IntroMoves.cs`
writes each frame's pose into qpos, runs the kinematics and lets the meshes follow, as the instant replay does.
The clip is turned to the boxer's corner, scaled by its legs, held inside its joint limits, its lower sole kept
on the floor (`MjBoxer.ShowPose`), and eased in from the guard over 0.6 s. When the walk-on ends the bout places
the boxers in their guards on their marks as before.

- **Clips:** `Training/tools/intro_clips.py` (CMU takes 14_01, 14_02, 14_03, 13_17, 15_13, 80_10, 143_23) writes
  `Assets/_Project/Data/Resources/IntroClips.bytes` (7 clips, 196 kB). Each take's 5 s window that moves the
  arms most while the pelvis stays within a step and turns under 50 degrees. Left out: 17_10 (walks off),
  79_94 flexing (leans back past the hips' range), 141_16 wave (2.5 s).
- **Fix found on the way:** `retarget_clips.retarget` unwraps the shoulder angle from the first frame, and a
  boxing guard (upper arm straight ahead) makes it jump a whole turn; the clamp then bent the arm 20-36 degrees
  wrong. `intro_clips.retarget_wrapped` wraps every frame into range and takes the shoulder's other solution
  (x + pi, pi - z) when it fits better. `walk_turn.npz` (training) is untouched: its clips never go there.
- **Signature moves** (owner: yes): every shipped boxer has its own clip (`IntroMoves.Signatures()`, the
  component's starting `byBoxer`), played at the boxer's own `speed` from config.json (Grandma and Grandpa 0.75,
  Kim 1.1), Zombie at 0.7 and Timmy at 1.15 on top. Two corners with the same move start half a clip apart.
- **The winner's celebration** (owner: yes): from the result until the referee raises its hand (at most
  `Referee.raiseAfter` = 6 s), the winner, already held standing where it won (`MjRing.HoldPose`, re-placed every
  step while the loser is simulated), takes the arms and trunk of a `celebrate_*` clip over its gloves-up stance
  each frame (`MjRing.ChangeHeldPose`, `MjBrain.Celebrating`). Clips: chicken dance (20_01), waving (13_26),
  jumping-jack arms (14_06); 10 clips, 280 kB in all.
- **Movens-5M** (owner: yes, looked at, nothing downloaded): the Hugging Face card
  (`wendell0218/Movens-5M`) says only "License: other"; the human part is SMPL-X (whose body model has its
  own non-commercial licence), the robot part is Unitree G1 joints; its labels are mostly dance styles, with no
  boxing or celebration type seen. Needs the licence read and the owner's yes before any of it ships.
- **Tunable** on the `IntroMoves` component (on the Bout's object in Arena): on/off, a clip and speed per boxer
  (`byBoxer`), the pool, blend-in seconds, speed, celebrations on/off and which.
- **Tests:** `tests/test_intro_clips.py` (physics tier: every clip on every shipped body, 11 passed),
  EditMode `IntroClipsTests`, PlayMode `WalkOnMovesTests` (writes `Build/Shots/walkon_*.png` at 1600x900 and
  450x800).
- **Not yet done on this PC (no Unity licence in batchmode, no Unity Hub installed):** adding the component to
  Arena (menu `PoBox/Scene/Add Walk-on Moves To Arena`, or `-executeMethod
  PoBox.EditorTools.SceneExtras.AddIntroMoves`), and running the EditMode/PlayMode tests and screenshots.

## Back to the dressing room; round-2 brains for Timmy and Soldat (2026-11-17)

- **The walk-off.** Eight seconds into the result (`MjBrain.leaveAfter`), after the referee has raised the winner's
  hand, both boxers walk slowly (0.35 m/s, footwork policy) to their own corner, turn, and go out over the side
  beside it. A leaving boxer is on its own collision bit (`MjRing.SetLeaving`, bit 16; 8 is the crew's) that only
  the floor shares, so it passes through the ropes; past the apron edge it is hidden and parked until the next
  bout places it. The referee lets go of the hand when they leave; the broadcast holds a still wide shot on the
  ring centre (`BroadcastDirector.WalkingOff`) instead of framing the gap between the two, which had sent the
  camera into the dark hall. Arena: `resultsSeconds` 26, `cupBackSeconds` 24, so the cup shows the walk.
  The ring is 1.3 m above the hall floor and MuJoCo's floor is a plane at canvas height, so they vanish at the
  apron rather than climb down.
- **Brains:** Timmy 6/7 exam lines (was 3), Soldat 5/7 (was 3), Soldat on his own footwork. Testbed now holds
  Timmy and Soldat, so MjGateTests covers them (30/30).

## Sixteen: the cup, the free-for-all and the voice matrix (2026-11-16)

- **Cup (League/Career.cs):** sixteen slots seeded by the ladder (1 v 16, 8 v 9, ...), BYEs for empty slots; with
  the eight boxers the round of 16 is all walkovers (one "R16 BYES" line on the sheet). A boxer added later takes a
  BYE whose walkover is not used yet (`Career.Fill`). AUTO (on for a new cup): the bracket counts down and fights the
  next bout; the arena goes back to the bracket 10 s after a cup result (`HudView.cupBackSeconds`,
  `MenuView.CupReturning`). Cups won per boxer in PlayerPrefs `pobox.cup.titles`. An old eight-slot `career.json`
  is dropped (NEW CUP).
- **Free-for-all:** Melee.unity holds sixteen: the eight and a twin each ("MATT II", the boxer's Blue prefab, authored
  in the scene), prefixes a_..p_, sixteen colours, a compact board. Placings (winner, the rest by the judges' score,
  then the eliminated, last out first) move the ladder's Elo (`LeagueTable.ReportPlacings`, K 32 shared over pairs; a
  twin counts as its boxer at its better place).
- **Voice matrix (Audio/VoiceMatrix.cs):** boxer x emotion (exhale, effort, pain, groan, pant, dazed, taunt, triumph,
  defeat), from the first tier that has it: recorded clips `A_Voice_<Boxer>_<Emotion>_<n>` under any
  `Resources/Voices` folder; the shared low/high takes (half the picks, five emotions); a procedural source-filter
  voice per boxer (`VoiceSynth`, `VoiceProfile`). New calls: a dazed moan, a laugh after a knockdown scored, a roar for
  the winner, a sigh for the loser and for each boxer counted out of a free-for-all.
- **Measured, 16 in the melee (editor, desktop):** a brain call is 0.28-0.36 ms, almost all Inference Engine overhead
  (a batch of 16 on one network costs 0.33 ms); 16 brains are 5.5-8 ms per 20 ms control step. Batching helps only
  twins on the same brain (14 distinct networks of 16 in a sample).
- **Direct brains (Mj/MlpPolicy.cs):** every brain's graph (Sub, Div, Clip, Dense, Elu) is read once into a flat
  buffer and run as one Burst job on the calling thread, safety checks off, `[NoAlias]` Dense. Plain C# was 1.3 ms, the
  Burst job 0.048 ms against the Inference Engine's 0.35 ms; in the live 16-boxer melee the brains went from about 8
  to 2.8 ms a control step. `MjBoxer.DirectBrains` (on) switches it; a graph it cannot run stays on the Inference
  Engine with a warning. `MlpPolicyTests` 2/2 (every shipped brain within 1e-4 of the Inference Engine, and faster),
  MjParityTests 3/3, MjGateTests 24/24.
- Tests: `CupTests` 7/7 (cup, fill, placings Elo, procedural voices, clip names). Not yet: the UI screenshot report,
  a listen to the procedural voices, the 16-boxer frame rate on a phone.

## Timmy and Soldat, the referee's raise, solid falls, a 16-slot menu (2026-11-16, evening)

- **Timmy (9th boxer)**: the owner's AccuRig FBX staged in `BLENDER/2026-11-16_timmy/stage.py` (its clips posed it into
  spikes; the mesh did not sit on its skeleton and was fitted onto it by the skin weights; legs straightened from 27
  degrees apart; 1.76 m, 73 kg). Persona **infighter**: range 0.56 m, body 2.0, lead hand 1.3. Warm start Sokol.
- **Soldat (10th)**: an unrigged mesh, rigged in `BLENDER/2026-11-16_soldat/rig.py` (joints from the mesh's own slices,
  Mixamo names, heat weights; 1.84 m, 87 kg). Persona **marksman**: the rear hand 1.6 to the head from 0.84 m. Warm start Matt.
- Both: v3 bodies, 0 differences Unity against the trainer, corners in Arena, a slot each in the free-for-all (in place of
  GRANDMA II and GRANDPA II), menu cards, ladder entrants, their own procedural voices. **Training is still running**
  (`Training/logs/queue_timmy.json`); until their brains are promoted they run the zero placeholder and fall if picked.
  Timmy's footwork exam: stand, turn and joints pass, walking falls 0.203 a minute (mark 0.2).
- **Referee raises the winner's hand**: at the result he stands at the winner's left facing the camera the result came up
  on and lifts his right arm with the winner's left (`MjBoxer.RaisedLeft`, `MjBrain.HandRaisedByReferee`); within a metre of
  his spot he is set on it and held (`MjCrew.PinPose`: his walking brain cannot balance an arm overhead). Measured: hands
  1.74 and 1.90 m up, 0.19 m apart.
- **Falls are solid in a pair's bout** (`MjRing.solidDowned`): a boxer down is no longer passed through; the free-for-all's
  layers, the one held over a count kept on the standing layer. Pass-through overlap 18 cm -> 0 over several knockdowns.
- **Menu**: a 4 x 4 grid of 16 slots, EMPTY cards for the unfilled ones (`MenuView.Grid`).
- Tests: MjGate 24/24, StateFlow 2/2. **FreeForAllTests fails** (2 of 4 boxers land a punch in its first 20 s) while
  training saturates the GPU; to re-run when it has finished.

## Play-through fixes: twins that could not be hurt, the 16-boxer pile-up (2026-11-16, later)

- **Twins took no punch damage.** Their MjBrain had no `ring` (a scene override the Red instances had), so the ring's
  punches never reached them; they took the top seven places of a melee on 0 punches landed. FreeForAll now wires
  every boxer's brain and `ringHalf` before switching it on; FreeForAllTests checks it. The ladder moves of that
  melee were reversed exactly. The scene's `colours` held 8 (twins wore their boxer's): 16 now.
- **Pile-up:** sixteen in the six-metre ring lost fourteen inside half a round. Now `maxInRing` 8: the rest wait off
  stage (held, hidden, brains skipped: `MjRing.SetIdle`) and tag in, one per boxer counted out and one every 12 s
  while fewer than 10 are in; the counted out are carried off at the break; nobody wins while anybody waits; those
  who never got in are not rated. Board rows show NEXT.
- Smaller: the compact board's text spilled (rows 66 px); the call sat on the fourth row (under-board variables
  moved for sixteen); the cup's byes line ran off ("R16 8 BYES · ALL THROUGH"); AUTO showed OFF before any cup;
  ReportPlacings would have dropped every record after a CPU-ratings change (it now keeps them, as Load does);
  every procedural voice is made before the bell; all three brains load at Awake (the first knockdown loaded the
  get-up brain mid-fight); the HUD debug key MODE/SEED was clipped on every phone (OneScreenTests red since cf8c28a).
- Open: the grandparents still go down from light punches and cannot get up (V1, a training question).

## Overnight 2: the referee and card walker walk on their own, Matt punches (2026-11-04)

- Report `docs/archive/reports/2026-11-04-overnight.html`; best weights `docs/archive/reports/2026-11-04-overnight-weights.json`.
- **Crew:** referee and ring-card walker built from the stylised figures (`Training/tools/build_crew.py`, models/crew),
  footwork trained from Sokol's and Nick's (`crewf1_*`), the referee again with his arm held (`--gesture`, `crewf2`).
  Every C MuJoCo footwork line passes; both in the game (Assets/_Project/Agents/Crew, Mj/MjCrew), 0 differences from the trainer.
  Game-side: the crew changes episode only from standing (MjCrew.GoTo); a fallen referee is stood back up at a quiet moment.
- **Matt** `v3p2_matt` + `v3u5_matt`: all six original lines pass (attack 0.18 -> 0.66/s); fails only the new
  under-pressure line, on Zombie. Not promoted (owner's call).
- **Trump, Kim:** punching lessons did not take (with a fresh critic too, `train_gauntlet.py --reset-critic`); kept as
  they were. **Grandma, Grandpa:** not trained; their get-up needs a design decision.
- **Morning lessons (2026-11-04):** Matt promoted (v3f/v3p2/v3u5). Trump closing distance (`v3c1_trump`, press 1.2,
  range 0.5): attack 0.05 -> 0.11/s, guard passes again; still short of 0.5, not promoted. Kim footing (`v3f2_kim`, fall
  penalty 30): worse (attack 0.07/s, 2.0 falls a minute); stays on v3m3.
- **Trump promoted (owner: "promote brains")** onto the v3 body: footwork v3f_trump, boxing v3c1_trump, get-up v3u4_trump.
  0 differences; MjParity 3/3, MjGate 24/24, StateFlow 2/2, OneScreen 74/74. Kim then moved too (owner's call): footwork v3f_kim, boxing
  v3m3_kim, get-up v3u3_kim; 0 differences. Her boxing still falls about twice a minute in the exam.

## Overnight training: Nick passes everything, Matt gets up (2026-11-03)

- About 9 h of lessons in urgency order (owner: "EXTENDED TRAINING (10 hours)"). Report with charts:
  `docs/archive/reports/2026-11-03-overnight.html`; best brains per boxer: `docs/archive/reports/2026-11-03-overnight-weights.json`.
- **Nick** `v3m9_nick` (reward for staying up doubled, get-ups facing any way): carrying on 97% under the game's rule
  (was 84%): all six lines pass. Ready to replace v3m8 in the game.
- **Zombie** passes all six lines under the game's get-up rule with his existing v3 brains; moved to v3 in the working
  tree (parity 0 differences) but not committed: the Unity tests were blocked by a save-scene dialog.
- **Matt** `v3u5_matt` get-up: 54/60 (was 31/60), carrying on 53/54. Attack still fails, so he stays on v2.
- **Grandma** 5/60 and **Grandpa** 14/60 get up (both were 0/60): a start, far below the mark. **Trump**'s attack lesson
  `v3m6_trump` made him fall more (the critic diverged) and was stopped; v3m5 stays.
- Game side, uncommitted: `Bout.refereeCheckSeconds` (2 s): after a get-up the opponent stays held while the referee looks
  the boxer over, no punch scores, a fall continues the count. Waits for the Unity tests with Zombie.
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

## Sokol on the v3 body, the first boxer through the exam's six lines (2026-11-02)

- **Sokol is promoted on models/v3** (owner: "3", promote and tighten training): footwork `v3f_sokol`, boxing
  `v3m6_sokol` (the new `--recover-w` reward), get-up `v3u4_sokol`. He passes footing, attack, guard, chin and getting up
  in the C exam; carrying on is 53/57 (93%) under the game's get-up rule (`exam_v2.py --getup-no-drain`, reserve 0.5,
  nothing drained while rising) and 47/54 (87%) under the exam's stricter drained rule. The other seven stay on v2.
- `MjRetrofit` builds a boxer from `models/v3` / `rigs/v3` when it is in `OnV3` (just `sokol`); everything else as before.
  `BuildCorners` no longer writes the old daze numbers (2.5/14/42/0.3) over Fighter's own (3.5/9/26/0.45, review fix a8cd70d);
  a rebuild had been undoing that fix.
- The v3 fingerprints were stale (written before the 10-30 de Leva/trunk rebuild): regenerated under MuJoCo 3.5.0.
  Unity's Sokol then compiles to the trainer's model with 0 differences. New C MuJoCo recordings for the gate tests
  (reference trajectory, 25 fall episodes: 0% down, the guard held). MjParityTests 3/3, MjGateTests 24/24.
- In the game: Sokol v Nick, unanimous decision 30-27 x3 (160 landed to 80, no knockdowns); a forced knockdown
  (`down 0`): up within 10 s and still up 6 s later. The free-for-all ran with no errors.
- **Nick joins him on v3** the same afternoon (owner's word, at five of six lines; carrying on 84% under the game's rule):
  `v3f_nick`, `v3m8_nick` (a lesson whose get-up starts face any way: `--handover-yaw`), `v3u4_nick`. Parity 0 differences,
  gate tests 24/24. Nick beat Sokol by KO in round 2; forced down once, he got up but fell twice more inside 25 s.

