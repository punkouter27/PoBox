using System;
using UnityEngine;
using PoBox.League;

namespace PoBox.Sim
{
    public enum BoutPhase { Intro, Fight, Count, RoundBreak, Results, WalkOn }

    /// <summary>
    /// The rules. The walk-on, rounds, the clock, the count over a fighter on the canvas, the three judges'
    /// cards, who won and how, and then the next pairing off the ladder. It also owns time: the speed chosen
    /// in the menu goes through here, so there is exactly one place that touches the time scale.
    ///
    /// A bout ends inside the distance when a fighter fails to beat the count of ten, or has no health
    /// left; otherwise it goes to the judges (<see cref="Judges"/>), who may not agree.
    /// </summary>
    public class Bout : MonoBehaviour
    {
        public static Bout Instance { get; private set; }
        /// <summary>Physics is stepping. False between rounds and while the result is up.</summary>
        public static bool SimRunning { get; internal set; }
        /// <summary>The fighters are allowed to throw.</summary>
        public static bool Fighting => Instance != null ? Instance.Phase == BoutPhase.Fight : FreeForAll.Instance != null && FreeForAll.Instance.Phase == FreeForAll.Stage.Fight;
        /// <summary>Seconds of fighting so far in this bout.</summary>
        public static float Clock { get; internal set; }

        [Header("Cast")]
        public Fighter red;
        public Fighter blue;
        public Transform redCorner;
        public Transform blueCorner;
        public Transform redNeutral;
        public Transform blueNeutral;
        [Tooltip("Where each fighter stands for the walk-on: in its own corner, by the post. Empty: at its starting mark.")]
        public Transform redStool, blueStool;
        [Tooltip("The stools each fighter sits on between rounds (the corner props). Empty: where it stands for the walk-on.")]
        public Transform redSeat, blueSeat;
        public LeagueTable league;

        [Header("Rules")]
        public int rounds = 3;
        public float roundSeconds = 45f;
        public float introSeconds = 2.5f;
        [Tooltip("Total warm-up seconds before round one, split equally between the red and blue corners. 0 = none.")]
        public float walkOnSeconds = 10f;
        [Tooltip("Seconds per number of the referee's count.")]
        public float countInterval = 1f;
        [Tooltip("Knockdowns of one fighter in one round that stop the bout: the referee waves it off at this one (TKO, the three-knockdown rule). 0 = never: every stoppage is a count of ten (owner 2026-11-03: the third knockdown ended bouts with the loser still on his feet).")]
        public int stopAfterDowns = 0;
        [Tooltip("When a fighter hits 0 HP from a heavy clean shot (>= heavyKoImpulse N s), the referee waves off the bout immediately instead of counting to ten.")]
        public bool waveOffHeavyKo = true;
        public float heavyKoImpulse = 20f;
        [Tooltip("Seconds the referee looks a boxer over once they are back up, the other still held in its guard and the count still showing, before the fight goes on. Gives a boxer who got up the moment to settle and turn to the other (where most falls after a get-up came from). Down again in that time: the count goes on from where it stood. 0 = box on at once.")]
        public float refereeCheckSeconds = 2f;
        [Tooltip("A boxer whose pelvis is this far past the rope line (m) has gone out of the ring: a knockout at once (owner 2026-12-16), with slow-motion replays of the fall (UI/HudView).")]
        public float ringOutMargin = 0.35f;
        [Tooltip("Real seconds between rounds: boxers rest in their corners while round punch stats stay on screen.")]
        public float breakSeconds = 8f;
        [Tooltip("Real seconds the results stay up before the next bout starts on its own.")]
        public float resultsSeconds = 18f;
        [Tooltip("On: the next bout starts on its own after resultsSeconds. Off (the game, 2026-10-31): the result card waits for MENU.")]
        public bool autoAdvance;
        [Tooltip("The two fighters in the scene are who they are: a trained policy belongs to the body it was trained in, so the ladder does not hand profiles round. Off for the scripted stand-ins, which are interchangeable.")]
        public bool fixedEntrants;

        [Header("Time")]
        public float physicsStep = 0.005f;
        /// <summary>The speed as a time scale (0.5, 1, 2, 4, or headless's): <see cref="SpeedControl"/>'s, which this sets to the nearest speed.</summary>
        public float userTimeScale
        {
            get => SpeedControl.CurrentScale;
            set => SpeedControl.Set(SpeedControl.Nearest(value));
        }

        public BoutPhase Phase { get; private set; } = BoutPhase.Intro;
        public int Round { get; private set; } = 1;
        public float RoundTimeLeft { get; private set; }
        public int Count { get; private set; }
        public Fighter Downed { get; private set; }
        /// <summary>The other fighter, when both are down at once: the count is over both of them.</summary>
        public Fighter AlsoDowned { get; private set; }
        public Fighter Winner { get; private set; }
        /// <summary>The boxer who went out of the ring through the ropes, which ended the bout; null otherwise.</summary>
        public Fighter RingOut { get; private set; }
        /// <summary>"KO R2 0:31", "SPLIT DECISION", "MAJORITY DRAW".</summary>
        public string Method { get; private set; } = "";
        /// <summary>The three judges. Their cards are complete once the bout has gone the distance.</summary>
        public readonly Judges judges = new Judges();
        /// <summary>The bout went to the cards.</summary>
        public bool Decision { get; private set; }
        public float EloDelta { get; private set; }
        // This bout's rating, recorded once at its result (demo bouts too); a new one at every start.
        PoBox.League.RatedMatch _rating = new PoBox.League.RatedMatch();
        public int BoutNumber { get; private set; }
        /// <summary>
        /// Real seconds in the present phase. Counted frame by frame with no frame worth more than a tenth
        /// of a second: the first frame after a scene loads can take several seconds, and a clock read off
        /// the wall could skip the walk-on before anything had been drawn.
        /// </summary>
        public float PhaseAge => _phaseAge;
        /// <summary>
        /// Seconds of the match's own time in this phase (physics steps x step length): what the rules time a phase by,
        /// so it is the same at every speed. The break is timed by it, and what is shown in the break follows it.
        /// </summary>
        public float PhaseTime => _phaseTimer;
        public float ResultsTimeLeft => Mathf.Max(0f, resultsSeconds - PhaseAge);
        public int ActiveSeed { get; private set; } = 42;
        /// <summary>This bout's id in <see cref="MatchLifecycle"/> (0 before the first).</summary>
        public int MatchId { get; private set; }
        public bool Paused { get; private set; }
        public bool TogglePause() { Paused = !Paused; ApplyTime(); return Paused; }

        void ApplyConfiguredSeed() => SetSeed(ConfiguredSeed());

        /// <summary>The seed asked for: -seed on the command line, else POBOX_SEED, else 42.</summary>
        public static int ConfiguredSeed()
        {
            int seed = 42;
            string env = Environment.GetEnvironmentVariable("POBOX_SEED");
            if (!string.IsNullOrEmpty(env) && int.TryParse(env, out int envSeed)) seed = envSeed;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-seed" && int.TryParse(args[i + 1], out int cliSeed)) seed = cliSeed;
            return seed;
        }

        float _phaseTimer, _countTimer, _phaseAge, _checkTimer;
        readonly int[] _roundDowns = new int[2];
        bool _started, _checking;

        void Awake()
        {
            Instance = this;
            SimRunning = false;
            Clock = 0f;
            ApplyConfiguredSeed();
        }

        void OnEnable()
        {
            SimBus.Knockdown += OnKnockdown;
            SimBus.GotUp += OnGotUp;
            SimBus.Hit += OnHit;
            SimBus.PunchThrown += OnPunch;
        }

        void OnDisable()
        {
            SimBus.Knockdown -= OnKnockdown;
            SimBus.GotUp -= OnGotUp;
            SimBus.Hit -= OnHit;
            SimBus.PunchThrown -= OnPunch;
            if (Instance == this)
            {
                Instance = null;
                SimRunning = false;
                // Leaving the arena resets speed unless a headless batch or active Cup session asked to keep it.
                if (!SpeedControl.Headless && !SpeedControl.KeepAcrossScenes) SpeedControl.Set(SimSpeed.Normal);
                Time.timeScale = 1f;
            }
        }

        void Start()
        {
            Time.fixedDeltaTime = physicsStep;
            // No boxers (MatchSetup has said why): without this the bout threw at its first line, and again
            // every frame once the clock ran out, with the round never ending.
            if (red == null || blue == null) { enabled = false; return; }
            NewBout();
        }

        // ------------------------------------------------------------ flow

        /// <summary>
        /// The full-length format (Settings, VIEW, PRO; kept on the device): rounds of three minutes with a minute on the
        /// stool, as a professional bout has them. Off: the scene's broadcast rounds (45 s, a short break). Read at the
        /// start of each bout.
        /// </summary>
        public static bool FullRounds;
        public const float FullRoundSeconds = 180f, FullBreakSeconds = 60f;
        float _shortRound = -1f, _shortBreak = -1f;

        /// <summary>Puts the round and break lengths of the chosen format in place, keeping the scene's to go back to.</summary>
        void ApplyFormat()
        {
            if (FullRounds)
            {
                if (_shortRound < 0f) { _shortRound = roundSeconds; _shortBreak = breakSeconds; }
                roundSeconds = FullRoundSeconds;
                breakSeconds = FullBreakSeconds;
            }
            else if (_shortRound >= 0f)
            {
                // Only what this put in place is taken back: a length set by hand (the tests' half-second rounds) stays.
                if (roundSeconds == FullRoundSeconds) roundSeconds = _shortRound;
                if (breakSeconds == FullBreakSeconds) breakSeconds = _shortBreak;
                _shortRound = _shortBreak = -1f;
            }
        }

        public void NewBout()
        {
            if (red == null || blue == null) return;   // an empty corner: the HUD's NEXT BOUT still calls this
            ApplyFormat();
            BoutNumber++;
            Winner = null;
            RingOut = null;
            Method = "";
            EloDelta = 0f;
            _rating = new PoBox.League.RatedMatch();
            Round = 1;
            Clock = 0f;
            Count = 0;
            Downed = null;
            AlsoDowned = null;
            Decision = false;
            judges.Reset();
            Array.Clear(_roundDowns, 0, 2);

            if (league != null && !fixedEntrants && league.PickNext(out PolicyProfile a, out PolicyProfile b))
            {
                Assign(red, a);
                Assign(blue, b);
            }
            SeedMatch();

            // The walk-on finds each fighter in its own corner, across the ring from the other.
            bool walk = walkOnSeconds > 0f;
            Place(true, walk);
            _started = true;
            if (red != null) judges.impulseFloor = red.impulseFloor;
            SetPhase(walk ? BoutPhase.WalkOn : BoutPhase.Intro);
            MatchId = MatchLifecycle.Start("bout", new[] { red.displayName, blue.displayName }, rounds, ActiveSeed);
            SimBus.Say($"{red.displayName} v {blue.displayName}", 2);
        }

        /// <summary>Throws the current bout away and starts the same two again.</summary>
        public void Restart()
        {
            if (red == null || blue == null) return;
            ApplyFormat();
            BoutNumber++;
            Winner = null; RingOut = null; Method = ""; EloDelta = 0f; _rating = new PoBox.League.RatedMatch(); Round = 1; Clock = 0f; Count = 0; Downed = null; AlsoDowned = null; _checking = false;
            Array.Clear(_roundDowns, 0, 2);
            Decision = false;
            judges.Reset();
            SeedMatch();
            Place(true);
            SetPhase(BoutPhase.Intro);
            MatchId = MatchLifecycle.Start("bout", new[] { red.displayName, blue.displayName }, rounds, ActiveSeed);
        }

        /// <summary>The seed matches are drawn from: -seed on the command line, POBOX_SEED, or 42.</summary>
        public void SetSeed(int seed)
        {
            ActiveSeed = seed;
            _seeded = 0;
            UnityEngine.Random.InitState(seed);
        }

        int _seeded;

        /// <summary>
        /// Each match's randomness from the bout's seed and how many matches it has seeded: the first match after
        /// <see cref="SetSeed"/> (or the game's start) always draws the same, whatever the speed.
        /// </summary>
        void SeedMatch()
        {
            ulong match = (ulong)(uint)SimRandom.Derive((ulong)(uint)ActiveSeed, (ulong)++_seeded);
            SimRandom.Reset(match);
            Mj.SimClock.Restart();
            if (red != null && red.ring != null) red.ring.ResetForMatch(SimRandom.Derive(match, 0));
            if (red != null && red.boxer != null) red.boxer.SeedRandom(SimRandom.Derive(match, 1));
            if (blue != null && blue.boxer != null) blue.boxer.SeedRandom(SimRandom.Derive(match, 2));
            foreach (Fx.Referee r in FindObjectsByType<Fx.Referee>(FindObjectsInactive.Exclude)) r.ResetForMatch();
            foreach (Fx.RingCardWalker w in FindObjectsByType<Fx.RingCardWalker>(FindObjectsInactive.Exclude)) w.ResetForMatch();
        }

        static void Assign(Fighter f, PolicyProfile p)
        {
            if (f == null || p == null) return;
            f.profile = p;
            f.displayName = p.displayName;
        }

        void Place(bool newBout, bool inCorners = false)
        {
            Respawn(red, inCorners && redStool != null ? redStool : redCorner, redNeutral, newBout);
            Respawn(blue, inCorners && blueStool != null ? blueStool : blueCorner, blueNeutral, newBout);
        }

        void Respawn(Fighter f, Transform corner, Transform neutral, bool newBout)
        {
            if (f == null || corner == null) return;
            f.Respawn(corner.position, corner.rotation, newBout);
            // Its policy starts the round with a clear head.
            f.SendMessage("ResetBrain", SendMessageOptions.DontRequireReceiver);
        }

        public void SkipWalkOn()
        {
            if (Phase != BoutPhase.WalkOn) return;
            Place(true);
            SetPhase(BoutPhase.Intro);
        }

        void SetPhase(BoutPhase next)
        {
            BoutPhase from = Phase;
            Phase = next;
            _phaseAge = 0f;
            _phaseTimer = 0f;

            // The break and the results run too: the walk back to the corners, the winner's gloves held up and a
            // loser on the canvas trying to rise.
            bool run = next != BoutPhase.WalkOn;
            // MuJoCo steps only while this is set, which is what freezes the ring between rounds.
            SimRunning = run;
            if (red != null && red.ring != null) red.ring.running = run;

            if (next == BoutPhase.Intro || next == BoutPhase.WalkOn) RoundTimeLeft = roundSeconds;
            if (_started) SimBus.RaisePhase(from, next);
        }

        void Update()
        {
            ApplyTime();
            if (!Paused) _phaseAge += Mathf.Min(Time.unscaledDeltaTime, 0.1f);

            switch (Phase)
            {
                case BoutPhase.WalkOn:
                    // Real seconds: nothing is being simulated, so the game's speed has nothing to speed up (and with
                    // no one watching, headless, there is nothing to show).
                    if (PhaseAge >= walkOnSeconds || SpeedControl.Headless)
                        SkipWalkOn();
                    break;

                case BoutPhase.Results:
                    if (autoAdvance && (PhaseAge > resultsSeconds || SpeedControl.Headless)) NewBout();
                    break;
            }
        }

        /// <summary>
        /// The rules, on the physics step (owner's spec 2026-12-02, item 2): the clock, the count, the bell and the break
        /// move by the step's length, in step with the bodies, so a match plays out the same at 0.5x, 4x or headless
        /// as at 1x. They ran on the rendered frame before, so the clock and the bodies drifted apart with the frame rate.
        /// </summary>
        void FixedUpdate()
        {
            if (red == null || blue == null) return;
            float dt = Time.fixedDeltaTime;
            _phaseTimer += dt;

            switch (Phase)
            {
                case BoutPhase.Intro:
                    if (_phaseTimer >= introSeconds)
                    {
                        SetPhase(BoutPhase.Fight);
                        SimBus.Say($"ROUND {Round}", 2);
                    }
                    break;

                case BoutPhase.Fight:
                    Clock += dt;
                    RoundTimeLeft -= dt;
                    NoteCentre(dt);
                    if (RingOutNow()) break;
                    // Down with nobody counting (back down during the hand-over after a get-up): the count starts again.
                    if (Lying(red)) OnKnockdown(red, default);
                    else if (Lying(blue)) OnKnockdown(blue, default);
                    else if (RoundTimeLeft <= 0f) EndRound();
                    break;

                case BoutPhase.Count:
                    Clock += dt;
                    if (RingOutNow()) break;
                    // When both boxers tumble entangled on top of each other, gently part their trunks so each get-up
                    // brain has clear canvas instead of causing a fluky simultaneous Double KO.
                    SeparateEntangledDowned();
                    // The count stands still while everybody it is over is back on their feet: up is up, whoever
                    // still has the body (the get-up policy hands it over a moment later).
                    if (!Lying(Downed) && !Lying(AlsoDowned))
                    {
                        ClearDownedSeparation();
                        // Up and handed over: the referee's look, then box on.
                        if (_checking && (_checkTimer += dt) >= refereeCheckSeconds)
                        {
                            _checking = false;
                            Downed = null;
                            SetPhase(BoutPhase.Fight);
                        }
                        break;
                    }
                    _checkTimer = 0f;
                    _countTimer += dt;
                    while (_countTimer >= countInterval && Phase == BoutPhase.Count)
                    {
                        _countTimer -= countInterval;
                        Count++;
                        if (Count < 10) continue;
                        ClearDownedSeparation();
                        string at = $"R{Round} {ClockText(RoundTimeLeft)}";
                        if (Lying(Downed) && Lying(AlsoDowned))
                        {
                            // Both still fresh (>= 80 HP): entangled slip rather than a real double knockout — reset cleanly.
                            if (Downed != null && AlsoDowned != null && Downed.Health >= 80f && AlsoDowned.Health >= 80f)
                            {
                                SimBus.Say("Tangled slip — break and reset!", 2);
                                Downed = null;
                                AlsoDowned = null;
                                Count = 0;
                                _checking = false;
                                Place(false);
                                SetPhase(BoutPhase.Fight);
                                break;
                            }
                            Finish(null, $"DOUBLE KO {at}", true);
                        }
                        else Finish(Other(Lying(Downed) ? Downed : AlsoDowned), $"KO {at}", true);
                    }
                    break;

                case BoutPhase.RoundBreak:
                    if (PhaseTime > breakSeconds)
                    {
                        Round++;
                        Array.Clear(_roundDowns, 0, 2);
                        Place(false);
                        SetPhase(BoutPhase.Intro);
                    }
                    break;

            }
        }

        void ApplyTime()
        {
            // ArenaMood's share is the bullet time after a clean knockout (1 the rest of the time).
            float scale = Paused ? 0f : SpeedControl.CurrentScale * Fx.ArenaMood.TimeScaleK;
            if (!Mathf.Approximately(Time.timeScale, scale)) Time.timeScale = scale;
            // The step never changes with the speed: a trained policy was taught at one step length and one
            // control rate, and a different step is a different body.
            if (!Mathf.Approximately(Time.fixedDeltaTime, physicsStep)) Time.fixedDeltaTime = physicsStep;
        }

        void OnHit(HitEvent e)
        {
            if (Phase == BoutPhase.Fight && e.attacker != null) judges.OnHit(e.attacker == red ? 0 : 1, e);
        }

        void OnPunch(Fighter f, PunchType type, int hand)
        {
            if (Phase == BoutPhase.Fight) judges.OnThrown(f == red ? 0 : 1);
        }

        /// <summary>
        /// The pelvis past the rope line by <paramref name="margin"/> metres, on either axis: through the ropes and out of
        /// the ring (leaning on them keeps it well inside). A boxer walking out after the result is not asked.
        /// </summary>
        public static bool OutOfTheRing(Fighter f, float margin)
        {
            if (f == null || f.ring == null || f.pelvis == null) return false;
            Vector3 p = f.pelvis.transform.position;
            float h = f.ring.ringHalf + margin;
            return Mathf.Abs(p.x - f.ring.centre.x) > h || Mathf.Abs(p.z - f.ring.centre.y) > h;
        }

        /// <summary>
        /// Out of the ring through the ropes: a knockout at once (owner 2026-12-16), scored as a knockdown, and the
        /// replay kept around the fall (Mj/MjReplay; UI/HudView plays it twice, slowly).
        /// </summary>
        bool RingOutNow()
        {
            if (Mj.MjReplay.Playing) return false;
            Fighter f = OutOfTheRing(red, ringOutMargin) ? red : OutOfTheRing(blue, ringOutMargin) ? blue : null;
            if (f == null) return false;
            RingOut = f;
            judges.OnKnockdown(f == red ? 0 : 1);
            if (Mj.MjReplay.Instance != null) Mj.MjReplay.Instance.MarkRingOut();
            // The call and the result in one line: the commentary speaks the last line raised in the fight (Audio/SpeechCommentary).
            Fighter winner = Other(f);
            string method = $"KO R{Round} {ClockText(RoundTimeLeft)} · RING OUT";
            Finish(winner, method, true, $"{f.displayName} is OUT OF THE RING! {winner.displayName} wins: {method}");
            return true;
        }

        /// <summary>On the canvas and not yet back on its feet.</summary>
        static bool Lying(Fighter f) => f != null && f.IsDown && !f.OnFeet;

        bool _partingDowned;

        void SeparateEntangledDowned()
        {
            if (red == null || blue == null || red.ring == null || red.pelvis == null || blue.pelvis == null) return;
            if (!Lying(red) || !Lying(blue)) { ClearDownedSeparation(); return; }
            Vector3 delta = blue.pelvis.transform.position - red.pelvis.transform.position;
            delta.y = 0f;
            float dist = delta.magnitude;
            if (dist >= 1.05f) { ClearDownedSeparation(); return; }
            Vector3 dir = dist > 0.02f ? delta / dist : Vector3.right;
            red.ring.Part(red.boxer, -dir * 260f);
            red.ring.Part(blue.boxer, dir * 260f);
            _partingDowned = true;
        }

        void ClearDownedSeparation()
        {
            if (!_partingDowned || red == null || blue == null || red.ring == null) return;
            red.ring.Part(red.boxer, Vector3.zero);
            red.ring.Part(blue.boxer, Vector3.zero);
            _partingDowned = false;
        }

        public static bool ShouldWaveOffHeavyKo(bool enabled, bool victimIsOut, float impulse, float threshold) =>
            enabled && victimIsOut && impulse >= threshold;

        void OnKnockdown(Fighter f, HitEvent cause)
        {
            // The physics runs in the intro too: a fall there is counted as one in the round.
            bool live = Phase == BoutPhase.Fight || Phase == BoutPhase.Intro;
            if (!live && !(Phase == BoutPhase.Count && f != Downed && AlsoDowned == null)) return;
            int corner = f == red ? 0 : 1;
            judges.OnKnockdown(corner);
            if (ShouldWaveOffHeavyKo(waveOffHeavyKo, f.IsOut, cause.impulse, heavyKoImpulse))
            {
                Finish(Other(f), $"KO R{Round} {ClockText(RoundTimeLeft)} · WAVED OFF", true);
                return;
            }
            if (stopAfterDowns > 0 && ++_roundDowns[corner] >= stopAfterDowns)
            {
                Finish(Other(f), $"TKO R{Round} {ClockText(RoundTimeLeft)}", true);
                return;
            }
            // Both down: one count over the two, which goes on from where it is.
            if (Phase == BoutPhase.Count) { AlsoDowned = f; return; }
            Downed = f;
            Count = 0;
            _countTimer = 0f;
            _checking = false;
            SetPhase(BoutPhase.Count);
        }

        void OnGotUp(Fighter f)
        {
            if (Phase != BoutPhase.Count) return;
            if (f == AlsoDowned) { AlsoDowned = null; return; }
            if (f != Downed) return;
            // The other is still down: the count goes on over them. The count is left showing what it reached.
            if (AlsoDowned != null) { Downed = AlsoDowned; AlsoDowned = null; return; }
            if (refereeCheckSeconds > 0f) { _checking = true; _checkTimer = 0f; return; }
            Downed = null;
            SetPhase(BoutPhase.Fight);
        }

        void EndRound()
        {
            RoundTimeLeft = 0f;
            judges.CloseRound();
            var end = new RoundEnd { id = MatchId, kind = "bout", round = Round, last = Round >= rounds };
            end.scores[red.displayName] = Score(red);
            end.scores[blue.displayName] = Score(blue);
            MatchLifecycle.RoundEnded(end);
            if (Round >= rounds)
            {
                Decision = true;
                string verdict = judges.Verdict(out int winner);
                Finish(winner == 0 ? red : winner == 1 ? blue : null, verdict, false);
                return;
            }
            SimBus.Say($"End of round {Round}. The cards: {CardsText()}", 2);
            SetPhase(BoutPhase.RoundBreak);
            // The minute on the stools: each walks back to its own corner and sits, facing the ring.
            ToCorner(red, redSeat != null ? redSeat : redStool);
            ToCorner(blue, blueSeat != null ? blueSeat : blueStool);
        }

        static void ToCorner(Fighter f, Transform stool)
        {
            if (f != null && stool != null && f.TryGetComponent(out MjBrain brain)) brain.GoToCorner(stool.position);
        }

        void Finish(Fighter winner, string method, bool knockout, string line = null)
        {
            Winner = winner;
            Method = method;
            // Every completed bout moves the ladder, a demo's too, once (RatedMatch); a boxer against a copy of itself
            // (its twin) is not a result the ladder can hold. A draw is half a win each.
            float score = winner == null ? 0.5f : winner == red ? 1f : 0f;
            EloDelta = _rating.Report(league, red.displayName, blue.displayName, score, knockout);
            var done = new MatchComplete
            {
                id = MatchId, kind = "bout", winner = winner != null ? winner.displayName : "", method = method,
                knockout = knockout, round = Round,
            };
            done.placings.Add(winner != null ? winner.displayName : red.displayName);
            done.placings.Add(winner != null ? Other(winner).displayName : blue.displayName);
            if (EloDelta != 0f)
            {
                done.ratingChanges[PoBox.League.RatedMatch.Character(red.displayName)] = EloDelta;
                done.ratingChanges[PoBox.League.RatedMatch.Character(blue.displayName)] = -EloDelta;
            }
            MatchLifecycle.Completed(done);
            SimBus.Say(line ?? (winner != null ? $"{winner.displayName} wins: {method}" : method), 3);
            // Counted out, the loser goes on trying to get up, slowly, while the winner's gloves go up (MjBrain).
            if (knockout && winner != null) Other(winner).Beaten();
            SetPhase(BoutPhase.Results);
        }

        // ------------------------------------------------------------ helpers

        public Fighter Other(Fighter f) => f == red ? blue : red;

        /// <summary>
        /// Ring generalship for the judges: whoever stands clearly nearer the middle of the ring (by a third of a
        /// metre or more, measured to the nearer pair of ropes) is holding the centre for that time.
        /// </summary>
        void NoteCentre(float dt)
        {
            float r = FromCentre(red), b = FromCentre(blue);
            if (r < 0f || b < 0f || red.IsDown || blue.IsDown || Mathf.Abs(r - b) < 0.33f) return;
            judges.OnCentre(r < b ? 0 : 1, dt);
        }

        /// <summary>How far a fighter's pelvis is from the middle of its ring towards the nearer ropes, metres; -1 when there is no ring.</summary>
        public static float FromCentre(Fighter f)
        {
            if (f == null || f.ring == null || f.pelvis == null) return -1f;
            Vector3 p = f.pelvis.transform.position;
            Vector2 c = f.ring.centre;
            return Mathf.Max(Mathf.Abs(p.x - c.x), Mathf.Abs(p.z - c.y));
        }

        /// <summary>Damage done, with a knockdown worth a clear round: one number for a fighter's bout so far.</summary>
        public static float Score(Fighter f) => f == null ? 0f : f.stats.damageDealt + 15f * f.stats.knockdowns;

        /// <summary>The three cards as they stand, red's score first: "29-28 · 28-29 · 29-28".</summary>
        public string CardsText() => $"{judges.Card(0)} · {judges.Card(1)} · {judges.Card(2)}";

        public static string ClockText(float seconds)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(seconds - 0.001f));
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
