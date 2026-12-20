# PoBox

A boxing broadcast for phones. Two physics-driven boxers fight in a ring while the game films it with
cameras that cut on the action, scores it with three judges, and commentates. Nobody animates the boxers:
each is a body with 21 joints and a trained brain that decides, 50 times a second, where every joint goes.

One screen, nothing scrolls, portrait or landscape. Unity 6000.6.9f1 (URP, Cinemachine, UI Toolkit), the official MuJoCo
Unity plugin 4.1.0 for the fight's physics, and Unity Inference Engine for the brains. No PhysX in the fight.

## What is in it

- **Eight boxers**: Matt, Rachel, Nick, Trump, Grandma, Grandpa, Kim and Sokol (Soldat and Timmy joined on
  2026-11-16 and left on 2026-12-02; Rachel took Zombie's slot on 2026-12-15; the cup has eight slots), each built from its own
  rigged mesh, with mass and strength to match its size.
- **Three trained skills each**: footwork (stand under shoves, walk, turn), getting up from the canvas,
  and boxing. All trained in MuJoCo Warp on the GPU (`Training/`).
- **A bout**: a walk-on, three rounds of 45 seconds, stools between rounds, knockdowns with a count of ten,
  a referee who looks a boxer over after a get-up, and a knockout or a judges' decision. A ladder keeps Elo
  ratings on the device.
- **A crew**: the referee and the ring-card walker are MuJoCo bodies too, walking on trained footwork.
- **A free-for-all**: all eight in the ring at once (menu ALL).
- **A broadcast**: cameras, a scoreboard, commentary, a crowd, replays and a ring announcer.

## Tournament standard (shared across the Po games, 2026-11-22)

- **BYE**: a slot with nobody in it says BYE, on the first screen's 4x4 grid (`Runtime/UI/MenuView.cs`) and in
  the cup's bracket.
- **The cup** (`Runtime/League/Career.cs`, kept in `persistentDataPath/career8.json`): 8 slots, single elimination,
  seeded by rating in the order 1v8, 4v5, 2v7, 3v6. Old 16-slot `career.json` saves are left untouched but cannot
  be resumed in the new cup. BYEs take the bottom seeds; a BYE's
  opponent goes through unfought; BYE v BYE sends a BYE on; a draw goes to the higher seed; it runs itself bout to bout.
- **Elo** (`Runtime/League/Elo.cs`, `LeagueTable.cs`): every boxer starts at 1200, K 32 (spec of 2026-12-02; it was
  1000). Ratings no longer start from the CPU league in `Assets/_Project/Data/Resources/cpu_elo.json`, which is only
  shown as each boxer's CPU record on the ladder. The arithmetic is deterministic and zero-sum (changes rounded to
  three places). A fresh profile, a new boxer or the settings' reset starts at 1200.
- **The ladder's save** (`Runtime/League/LeagueStore.cs`): `league.json` in the device's save folder, with
  `schema_version` 2, every boxer's rating and record, and the last 500 matches. Saves are atomic (written to
  `.tmp`, flushed, swapped in), and the three files replaced last are kept as `.bak1`-`.bak3`. Reading falls back
  from a damaged file to a complete `.tmp`, then to the backups. The old PlayerPrefs ladder (`pobox.league.v1`,
  version 1) is read once, if there is no file, and moved up by 200, which keeps every gap. A file from a newer
  game is read but never written over. Tests: `EditorTests/LeagueStoreTests.cs`.
- **Brackets** (`Runtime/League/Bracket.cs`): single elimination, double elimination (losers' bracket, grand
  final, reset) and free-for-all heats (snake-seeded, at most eight a heat, down to a final of one), for any field.
  Seeding is by rating, with ties broken by a hash of the bracket's seed, so it always comes out the same. Byes go
  to the top seeds. A pure engine with `EditorTests/BracketTests.cs`. The menu's cup (`Career`) runs on it
  (2026-12-15): an eight-place single elimination (`size: 8`, so two boxers still meet in a FINAL), and a boxer added
  after the draw takes an unused bye (`Bracket.EnterLate`). Cup saves from before that are not resumed.
- **Match lifecycle hooks** (`Runtime/Sim/MatchLifecycle.cs`): `OnMatchStart`, `OnRoundEnd` (the bell; a
  knockout raises only the result) and `OnMatchComplete`, raised by `Bout` and `FreeForAll` the moment each
  happens. They carry plain data (names, scores, rating changes, no scene objects), so a bracket, a save or a
  headless run can follow matches without cameras, audio or the HUD. A listener that throws is logged and
  skipped.
- **Speed and determinism** (`Runtime/Sim/SpeedControl.cs`): 0.5x, 1x, 2x and 4x (the HUD's SPEED row), plus
  headless (`-speed headless` or `POBOX_SPEED`). Headless draws one frame in 60, pauses audio and lets a frame
  run up to a second of steps. Speed only changes how many physics steps run per real second, so a seeded match
  plays out the same at any speed:
  - the bout's and the free-for-all's rules (clock, count, bell, intro, break) run on the physics step;
  - the match's random draws come from `SimRandom`, seeded per match from `-seed` / `POBOX_SEED`;
  - times are measured on `Mj/SimClock` (whole steps since the match began), not `Time.time`;
  - the ring starts and stops MuJoCo on the step;
  - the brains' Burst arena (`Mj/MlpPolicy.cs`) is 64-byte aligned, so its sums round the same way on every load.

  `Tests/SpeedDeterminismTests.cs` fights the same bout at 1x, 4x and 1x again and compares both bodies at every
  one of 2,000 steps. The walk-on and the result card still run on real seconds: no physics runs in the walk-on,
  and the result is already decided when the card comes up.
- **Free-for-all** (`Runtime/Sim/FreeForAll.cs`, `Melee.unity`, menu ALL): exactly 8 players (`FreeForAll.Players`).
  The scene's own boxers are seated first; if there are fewer than eight, twins ("MATT II") fill the open seats.
- **Demo matches are rated** (`Runtime/League/RatedMatch.cs`): every completed bout, demo/attract ones included,
  moves the same ladder (draw = half a win each, no seed rule); a free-for-all is pairwise by placing with K 32 shared
  over the N - 1 opponents; a twin is its boxer (never rated against itself, counted once at its better placing).
  A bout left, restarted or abandoned records nothing, and none counts twice. The FFA board shows each Elo and change.

### Voice matrix: 5 emotions x 5 levels

Every boxer has a 5x5 voice grid: `AudioDirector.Play(fighter, Emotion5, level, volume)` (`Runtime/Audio/`,
`VoiceMatrix.Pick(boxer, Emotion5, level, voice)`), level 1 (barely) to 5 (all out). A twin ("MATT II") uses its
boxer's voice.

**The manifest**: `Assets/_Project/Data/Resources/Voices/voices.json` (schema `po-voice-manifest/2`; a `/1` file is
still read) lists every roster boxer (each folder under `Assets/_Project/Agents/Boxers` with a `config.json`) x 5
emotions x 5 levels: the file each cell uses, named `[VOX|SFX]_<Entity>_<Emotion>_<01-05>.(wav|ogg)`
(`Runtime/Audio/CueName.cs`; e.g. `matt/VOX_Matt_Hurt_03.wav`; the entity UpperCamelCase, exact case), whether it
`exists`, and the boxer's procedural `voice` (pitchHz, formantScale, breath, rasp, vibratoHz, vibratoDepth, tempo,
tremor, growl, timbre). Edit a `voice` there to change how a boxer sounds; never edit `exists` by hand.

**Adding a recording**: drop it in at the path the manifest lists (e.g. `Resources/Voices/matt/VOX_Matt_Hurt_03.wav`,
or the same name as `.ogg`). The delivery standard is **48 kHz, -16 LUFS integrated (±1), true peak at most -1.0
dBTP**. Importing it reruns the generator and checks the file (`Runtime/Audio/Loudness.cs`, a BS.1770-4 meter;
`CueCheck.cs`): one off the standard is a console warning saying what to fix ("-3.9 LUFS, not -16 ±1 (-12.1 dB to
fix)"). Menu **PoBox/Voices/Check recordings** checks them all into `Logs/voice_check.txt`; **PoBox/Voices/Rebuild
voices.json** logs "N of M clips recorded; missing: ...". The generator keeps the voices already in the file and adds
new roster boxers.

**What plays**, per cell: the recording if the manifest says it exists (loaded at the walk-on); otherwise the procedural imitation
(`VoiceSynth.Emotion5.cs`): a Rosenberg glottal pulse with jitter, shimmer and a subharmonic, aspiration noise,
four gliding formants, 1-4 syllables with consonants, per-emotion prosody, in the boxer's manifest voice;
deterministic per (boxer, emotion, level, take), made at the walk-on and cached. A missing manifest makes every
cell procedural (one warning). Cells are looked up in tables built when the manifest is read; nothing is searched for
while playing. A cell's takes are heard in turn (not at random) and start over each match, so a match sounds the same.

**Who may speak** (`VoiceScheduler.cs`): at most 4 lines at once (`AudioDirector.maxVoiceLines`), one at a time per
boxer, a cooldown per boxer after each; a line at level 4-5 cuts in over a weaker one (the boxer's own, or the
weakest playing when all 4 are taken), and the one cut off fades out over 30 ms instead of clicking. A line that must
be heard (the result) counts as 5. A 0..1 strength maps to levels in equal fifths (`VoiceMatrix.Level`).

| Emotion5 | Imitation (old emotion if recorded) | Heard at |
|---|---|---|
| angry | "hup!" / "rraah(-hah)" (Effort) | a heavy punch thrown (hook/uppercut 3-5, body 2-3) |
| happy | "heh", then laughs (Triumph) | a drawn bout (level 2) |
| hurt | "oof", gasp + "ugh", gasp + long cry at 5 (Pain 1-3, Groan 4-5) | a clean hit (level from its impulse), a knockdown (5), groans down or spent (4) |
| insult | "pfft-heh" / "nyah-nyah" (Taunt) | a far harder punch than usual (2-3), a knockdown scored (4) |
| celebrate | "yeah!" / "woo-hoo!" + laugh (Triumph) | a win (5 by stoppage or last one standing, 4 on the cards) |

Level 1 to 5 raises loudness, length, pitch range, rasp, syllable count and vibrato. Breath, panting, the dazed
moan and the loser's sigh stay as they were (Exhale, Pant, Dazed, Defeat, with the older synth).

### Roster grid (the first screen)

**The roster file**: `Assets/_Project/Data/Resources/Roster/roster.json` (schema `po-roster/1`), written by menu
**PoBox/Roster/Rebuild roster.json** (and on its own when a boxer's `config.json` or prefab is imported) from every
folder under `Assets/_Project/Agents/Boxers` with a `config.json`: id, name, height and mass, an **archetype** from the
boxer's trained `style` (`Runtime/UI/RosterManifest.cs`, `Archetypes.Of`: SLUGGER, COUNTER-PUNCHER, PRESSURE FIGHTER,
JABBER, BODY PUNCHER, OUT-BOXER, SWARMER, ALL-ROUNDER), and what loading the boxer found: both corner prefabs, a match
brain, a get-up brain, a voices.json entry. The game reads it in the background and checks every entry again
(lower-case unique id, a name, a human build, a known archetype, corners and a match brain).

**The grid** (`MenuView`, `Runtime/UI/RosterGrid.cs`): laid out for the roster, all cards one size, as many columns
as suit the space (`RosterGrid.Fit`: the eight are 4 x 2 in landscape, 3 x 3 in a 450 x 800 portrait phone), a BYE
card only where one finishes the last row, each card with its rating and streak, archetype and build. A card is
**READY** (tap to pick), **LOCKED** (failed a check, or not in the roster file: portrait dimmed, why in red in its
foot, cannot be picked, fought or drawn into the cup), **LOADING** (the roster file still being read, or that boxer's
arena loading after FIGHT) or **BYE** (an unassigned slot). Every card has every part from the start, and a state only changes text,
colour and visibility, so a state change moves nothing (`RosterGridMenuTests` puts every state on every card and
checks no card moves by half a pixel).

## Where the boxers stand (13 November 2026)

Six boxers are on the v3 body (`Training/models/v3`). Grandma and Grandpa are still on v2: on v3 they got up
5 and 14 times of 60 (2026-11-03), far below the mark.

The exam runs in plain C MuJoCo (`Training/tools/exam.py`; the game's version: 3.5.0 until 2026-11-20, then 3.15.0, which replayed every 3.5.0 recording to within 1e-5 rad; MuJoCo 4.1.0 everywhere since 2026-12-02, owner decision, and brains gated on older versions are legacy until re-gated on 4.1.0). It has six original lines (footing, attack,
guard, chin, getting up, carrying on) and, since 2026-11-03, a seventh: under pressure, punches landed
against the boxer's hardest opponent. Figures below are the last ones in
[docs/rl_optimization_log.md](docs/rl_optimization_log.md), with their dates. Get-up figures use the game's rule.

| Boxer | Body | Brains (footwork, boxing, get-up) | Last exam | Open |
|---|---|---|---|---|
| Nick | v3 | v3f, v3m9, v3u4 | All six lines pass: attack 1.68/s, getting up 58/60, carrying on 56/58 (2026-11-03) | Under pressure |
| Matt | v3 | v3f, v3p2, v3u5 | All six pass: attack 0.66/s, getting up 60/60, carrying on 59/60 (2026-11-04) | Under pressure: 0.02/s against Zombie (deleted 2026-12-15) |
| Rachel | v3 | `rachel_match3` match, `rachel_up2` get-up, Nick's footwork (all experimental) | 5/7 (footing, attack, guard, chin, getting up), 2026-12-16 | Under pressure v Matt 0.22/s (mark 0.25); carrying on 9/12 (mark 90%) |
| Sokol | v3 | v3f, v3m6, v3u4 | Footing, attack 0.58/s, guard, chin and getting up pass; carrying on 53/57 (2026-11-02) | Under pressure |
| Trump | v3 | v3f, v3c1, v3u4 | Footing and guard pass, getting up 59/60, carrying on 55/59 (2026-11-04) | Attack: 0.11/s, mark 0.5 |
| Kim | v3 | v3f, v3m3, v3u3 | Getting up 60/60 (2026-11-02) | Footing: about 2 falls a minute. Attack: 0.39/s (2026-11-03). Carrying on: 49/60 |
| Grandma | v2 | October brains | Not re-examined in November. October figures are in the [archived log](docs/archive/rl_optimization_log_2026-10.md) | Getting up on v3: 5/60 |
| Grandpa | v2 | October brains | As Grandma | Getting up on v3: 14/60 |

Nobody passed the under-pressure line when all eight were examined on 2026-11-03. Every boxer in the game
compiles to the trainer's model with no difference, and the Unity gate tests passed 24 of 24 on 2026-11-04.

## Run it

1. Open the project in Unity 6000.6.9f1.
2. Open `Assets/_Project/Scenes/Menu.unity` and press Play. Pick a boxer for each corner, then FIGHT. ALL starts the
   free-for-all.
3. `Assets/_Project/Scenes/Arena.unity` goes straight to the default pair. `Assets/_Project/Scenes/Melee.unity` is the
   free-for-all. `Assets/_Project/Scenes/Testbed.unity` checks one boxer alone with shoves and thrown cubes.
4. Open `Assets/_Project/Scenes/NickIntroPreview.unity` and press Play for a fixed front view of Nick's
   full 9.5-second capture on repeat. `NickFull.bytes` is separate from the five-second match intro.

Android: menu `PoBox/Android/Prepare`, then `PoBox/Android/Build APK` (arm64, Android 12 or later).

WebGL (live at https://gentle-mushroom-0d162090f.6.azurestaticapps.net, status at `/diag`): `scripts/publish_webgl.ps1`
runs the EditMode tests, builds the player on this PC and publishes a `webgl-*` release, which
`.github/workflows/webgl.yml` deploys. In the browser, `Tab` (or the corner button on a touch screen) shows FPS,
the bout's reward, inference latency and the curriculum stage; after 30 s without input the game runs a demo.

Tests: Unity fixtures in `Assets/_Project/Core/Scripts/Tests` (`MjParityTests`, `MjGateTests`, `MjCollisionTests`,
`OneScreenTests`, `StateFlowTests`, `SceneIntegrityTests`, `FreeForAllTests`, `FeatureTests`, ...) and Python in
`tests/` (`uv run pytest`; tiers `-m physics`, `-m train`). How to run them is in [AGENTS.md](AGENTS.md).

## Documentation

- [docs/README.md](docs/README.md): where the project stands and the running history, newest first.
- [docs/tasks.md](docs/tasks.md): the live plan, open items only.
- [docs/rl_optimization_log.md](docs/rl_optimization_log.md): the training log, run by run, November onward.
- [AGENTS.md](AGENTS.md): concise repo rules, commands, and pointer to [docs/AGENTS_REFERENCE.md](docs/AGENTS_REFERENCE.md).
- [Training/README.md](Training/README.md): the trainer.
- [docs/archive](docs/archive): the October history, plan and training log, moved word for word.
- [docs/archive/reports](docs/archive/reports): dated training and UI reports (older passes).

The design set in [docs/archive/2026-10-04](docs/archive/2026-10-04) is a snapshot of 4 October 2026: six boxers on the v2
bodies, before the free-for-all, the crew and v3. The architecture still holds; the boxer figures do not.

| Document | What it covers |
|---|---|
| [architecture_overview.md](docs/archive/2026-10-04/architecture_overview.md) | The decision loop, what a boxer senses and controls, scoring, tuning settings |
| [architecture_dashboard.html](docs/archive/2026-10-04/architecture_dashboard.html) | Component map, step-by-step sequence diagrams, data model |
| [creatures_dashboard.html](docs/archive/2026-10-04/creatures_dashboard.html) | Scorecards per boxer, with an Executive and a Technical view |
| [abilities_and_training.html](docs/archive/2026-10-04/abilities_and_training.html) | The abilities grid and three annotated TensorBoard charts |
| [model_summary.md](docs/archive/2026-10-04/model_summary.md) | Every brain file and every body |
| [scene_layout.html](docs/archive/2026-10-04/scene_layout.html) | The ring and testbed to scale, spawn points, engine setup |
| [creature_benchmarks.html](docs/archive/2026-10-04/creature_benchmarks.html) | Learning speed, energy and smoothness, running cost |
| [training_metrics_guide.md](docs/archive/2026-10-04/training_metrics_guide.md) | The training charts in plain English |

## Folder map

```
Assets/_Project/Scenes        Menu, Arena, Melee, Testbed
Assets/_Project/Agents/Boxers/NAME   one boxer: prefabs, config.json, three ONNX brains, test recordings
Assets/_Project/Agents/Crew          the referee and the ring-card walker
Assets/_Project/Core/Scripts/Mj    the fight's physics loop on the MuJoCo plugin (MjRing, MjBoxer, MjCrew)
Assets/_Project/Core/Scripts/Runtime  bout rules, judges, cameras, commentary, HUD, sound, effects
Assets/_Project/Core/Scripts/Editor   importer (MjRetrofit), scene and asset tools, Android and WebGL builds
Assets/_Project/Core/Scripts/Tests    play-mode tests, including the training-to-Unity gate
Packages/org.mujoco  the MuJoCo plugin 4.1.0 (embedded; native libs also in Assets/Plugins/MuJoCo, Assets/Plugins/WebGL/MuJoCo)
Training/            the trainer: environments, PPO, exams, body models (v2, v3, crew)
server/              the cornerman's key-holding proxy
scripts/             WebGL publish/deploy, play-mode test runner, screenshots.py (before/after reports)
tests/               Python tests (pytest)
BLENDER/             Blender sources
docs/                history, plan, training log, archive and dated reports
SCREENSHOTS/         before/after reports of UI and graphics passes (scripts/screenshots.py writes one per change)
```
