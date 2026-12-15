using UnityEngine;
using PoBox.Sim;

namespace PoBox.Broadcast
{
    /// <summary>
    /// The ticker's writer. Turns what the simulation measured into one line at a time: who landed what and
    /// how hard, who is on the canvas, and, when nothing has happened for a while, a number worth knowing
    /// (accuracy, the joint working hardest, how much energy has been spent). A boxer trained to tire gets a
    /// line as its muscles' reserve (MjBoxer.Reserve) falls through half, where its drives start to weaken,
    /// and another through a fifth: once each time it goes down through one, not again until it has rested
    /// back above it. Every figure it quotes is one the telemetry holds; it makes nothing up.
    ///
    /// Between rounds, a moment after the bell, the corner of whoever had the worse of the round says one thing to
    /// its boxer, chosen by rules from the round's numbers (<see cref="TacticalCornerEngine.BuildCornerAdvice"/>).
    ///
    /// Colour commentary (<see cref="Colour"/>): at each bell between rounds, one rule-based line on the round
    /// (<see cref="TacticalCornerEngine.BuildColorLine"/>), said after the bell's line and the corner's.
    /// </summary>
    public class Commentary : MonoBehaviour
    {
        public Bout bout;
        [Tooltip("Clean impulse that gets a line of its own, N s.")]
        public float callImpulse = 8f;
        [Tooltip("Seconds without an event before a statistic is read out.")]
        public float idleSeconds = 7f;

        float _lastLine, _lastHitLine;
        int _idleIndex;
        /// <summary>The reserve a tiring boxer's line is read at, and what it has to climb back over before it is read again.</summary>
        static readonly double[] TiredAt = { 0.5, 0.2 };
        const double Rested = 0.1;
        readonly bool[,] _tiredSaid = new bool[2, 2];
        [Tooltip("Seconds into the break before the corner speaks (the bell's line first).")]
        public float cornerAfter = 1.2f;
        // What each had done when the round began, and the impulse taken on the head by then.
        readonly FighterStats[] _roundStart = new FighterStats[2];
        readonly float[] _headStart = new float[2];
        bool _cornerSaid;
        // Ringcraft (the rc brains' rope, cut-off and clinch rewards): how long each corner has been on the ropes, and the two chest to chest.
        [Tooltip("Seconds on the ropes under pressure before it is called; pelvises closer than clinchRange this long is a clinch.")]
        public float trappedAfter = 2f, clinchAfter = 1.5f, clinchRange = 0.55f;
        readonly float[] _ropes = new float[2];
        float _clinch;
        readonly bool[] _ropesSaid = new bool[2];
        bool _clinchSaid;
        BoutPhase _phase = (BoutPhase)(-1);

        // Colour commentary: rule-based lines on the round, said on top of the lines above.
        [Header("Colour commentary")]
        [Tooltip("At each bell between rounds, say a colour line on the round.")]
        [SerializeField] bool colourBetweenRounds = true;
        [Tooltip("Seconds into the break the first colour line is said (the bell's line and the corner's go first).")]
        [SerializeField] float colourAfter = 4.5f;
        [Tooltip("Seconds between the two colour lines.")]
        [SerializeField] float colourLineGap = 3f;
        float _colourSayAt;
        // The lines, said one at a time.
        readonly string[] _colourLines = new string[2];
        int _colourCount, _colourIndex;
        BoutPhase _colourPhase = (BoutPhase)(-1);

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.Knockdown += OnKnockdown;
            SimBus.GotUp += OnGotUp;
            SimBus.Line += OnLine;
            FightScienceTelemetry.OnHighlightReading += OnFightScienceHighlight;
        }

        void OnDisable()
        {
            _colourCount = 0;
            SimBus.Hit -= OnHit;
            SimBus.Knockdown -= OnKnockdown;
            SimBus.GotUp -= OnGotUp;
            SimBus.Line -= OnLine;
            FightScienceTelemetry.OnHighlightReading -= OnFightScienceHighlight;
        }

        void OnFightScienceHighlight(FightScienceReading reading)
        {
            if (bout == null || bout.Phase != BoutPhase.Fight) return;
            if (Time.unscaledTime - _lastHitLine < 3.5f) return;
            _lastHitLine = Time.unscaledTime;
            SimBus.Say(reading.SummaryLine, 1);
        }

        void OnLine(string text, int priority) => _lastLine = Time.unscaledTime;

        void OnHit(HitEvent e)
        {
            if (Time.unscaledTime - _lastHitLine < 1.4f) return;
            string hand = e.hand < 0 ? "left" : "right";
            string punch = PunchName(e.punch);

            if (e.clean && e.impulse >= callImpulse)
            {
                _lastHitLine = Time.unscaledTime;
                string where = e.zone == PartKind.Head ? "to the head" : "to the body";
                // Big is big for these two: a fifth harder than they usually land.
                Excitement ex = Excitement.Instance;
                bool big = e.impulse >= (ex != null ? ex.UsualImpulse * 1.2f : callImpulse * 2f);
                string verb = big ? "lands a big" : "lands a";
                // "A right to the body", not "a right body shot to the body".
                string what = e.punch == PunchType.Body ? hand : $"{hand} {punch}";
                SimBus.Say($"{e.attacker.displayName} {verb} {what} {where} · {e.impulse:0} N·s", 1);
            }
            else if (!e.clean && e.impulse >= callImpulse * 1.5f)
            {
                _lastHitLine = Time.unscaledTime;
                SimBus.Say($"{e.victim.displayName} takes the {punch} on the gloves · {e.impulse:0} N·s", 0);
            }
        }

        void OnKnockdown(Fighter f, HitEvent cause)
        {
            if (cause.attacker != null)
                SimBus.Say($"DOWN! {f.displayName} is on the canvas · {cause.impulse:0} N·s {PunchName(cause.punch)}", 3);
            else
                SimBus.Say($"{f.displayName} loses their feet", 2);
        }

        void OnGotUp(Fighter f)
        {
            int count = bout != null ? bout.Count : 0;
            SimBus.Say(count > 0 ? $"{f.displayName} is up at {count}" : $"{f.displayName} beats the count", 2);
        }

        void Update()
        {
            if (bout == null) return;
            Corner();
            Colour();
            if (bout.Phase != BoutPhase.Fight) return;
            Fighter a = bout.red, b = bout.blue;
            if (a == null || b == null) return;
            Tiring(0, a);
            Tiring(1, b);
            Ringcraft(a, b);
            if (Time.unscaledTime - _lastLine < idleSeconds) return;

            string line = null;
            for (int tries = 0; tries < 4 && line == null; tries++)
            {
                switch (_idleIndex++ % 4)
                {
                    case 0:
                    {
                        Fighter f = a.stats.thrown >= b.stats.thrown ? a : b;
                        if (f.stats.thrown >= 3)
                            line = $"{f.displayName} has thrown {f.stats.thrown}, landed {f.stats.landed} ({100f * f.stats.landed / f.stats.thrown:0}%)";
                        break;
                    }
                    case 1:
                    {
                        Fighter f = a.PeakStress >= b.PeakStress ? a : b;
                        if (f.PeakStressPart != null && f.PeakStress > 0.35f)
                            line = $"{f.displayName}'s {JointName(f.PeakStressPart)} is at {f.PeakStress * 100f:0}% of its torque limit";
                        break;
                    }
                    case 2:
                    {
                        Fighter f = a.stats.energyJ >= b.stats.energyJ ? a : b;
                        if (f.stats.energyJ > 400f)
                            line = $"{f.displayName} has spent {f.stats.energyJ / 1000f:0.0} kJ, tank at {f.Stamina * 100f:0}%";
                        break;
                    }
                    default:
                    {
                        Fighter f = a.stats.peakImpulse >= b.stats.peakImpulse ? a : b;
                        if (f.stats.peakImpulse > 3f)
                            line = $"Hardest shot so far: {f.displayName}, {f.stats.peakImpulse:0} N·s";
                        break;
                    }
                }
            }

            _lastLine = Time.unscaledTime;
            if (line != null) SimBus.Say(line, 0);
        }

        /// <summary>
        /// Trapped: on the ropes under pressure (Fighter.OnTheRopes, the HUD's flag) for <see cref="trappedAfter"/> seconds,
        /// said once until it gets off them. A clinch: the pelvises within <see cref="clinchRange"/> for <see cref="clinchAfter"/>,
        /// said once until they part.
        /// </summary>
        void Ringcraft(Fighter a, Fighter b)
        {
            float dt = Time.deltaTime;
            for (int k = 0; k < 2; k++)
            {
                Fighter f = k == 0 ? a : b;
                _ropes[k] = f.OnTheRopes ? _ropes[k] + dt : 0f;
                if (_ropes[k] <= 0f) _ropesSaid[k] = false;
                if (_ropes[k] >= trappedAfter && !_ropesSaid[k])
                {
                    _ropesSaid[k] = true;
                    SimBus.Say($"{(k == 0 ? b : a).displayName} has {f.displayName} trapped on the ropes", 1);
                }
            }
            Vector3 gap = b.pelvis.transform.position - a.pelvis.transform.position;
            gap.y = 0f;
            _clinch = gap.magnitude < clinchRange && !a.IsDown && !b.IsDown ? _clinch + dt : 0f;
            if (_clinch <= 0f) _clinchSaid = false;
            if (_clinch >= clinchAfter && !_clinchSaid)
            {
                _clinchSaid = true;
                SimBus.Say($"They're tied up! {a.displayName} and {b.displayName} in a clinch", 1);
            }
        }

        /// <summary>The reserve falling through a line is said once; climbing back over it (with some rest to spare) lets it be said again.</summary>
        void Tiring(int corner, Fighter f)
        {
            Mj.MjBoxer body = f.boxer;
            if (body == null || !body.Bound || body.Config.fatigue_j <= 0.0) return;
            for (int t = 0; t < TiredAt.Length; t++)
            {
                if (_tiredSaid[corner, t]) { if (body.Reserve > TiredAt[t] + Rested) _tiredSaid[corner, t] = false; continue; }
                if (body.Reserve >= TiredAt[t]) continue;
                _tiredSaid[corner, t] = true;
                SimBus.Say(t == 0 ? $"{f.displayName}'s arms are getting heavy" : $"{f.displayName} is running on empty", 1);
            }
        }

        /// <summary>The round starts: its numbers are counted from here. The break: the corner speaks once.</summary>
        void Corner()
        {
            Fighter a = bout.red, b = bout.blue;
            if (a == null || b == null) return;
            if (bout.Phase != _phase)
            {
                _phase = bout.Phase;
                if (_phase == BoutPhase.Intro)
                {
                    _roundStart[0] = a.stats; _roundStart[1] = b.stats;
                    _headStart[0] = a.taken[Fighter.ZoneHead]; _headStart[1] = b.taken[Fighter.ZoneHead];
                }
                _cornerSaid = false;
            }
            if (_phase != BoutPhase.RoundBreak || _cornerSaid || bout.PhaseTime < cornerAfter) return;
            _cornerSaid = true;
            int worse = Worse(a, b);
            Fighter w = worse == 0 ? a : b;
            Fighter opp = worse == 0 ? b : a;
            string line = TacticalCornerEngine.BuildCornerAdvice(BuildRoundSnapshot(w, opp, bout.Round), bout.BoutNumber + bout.Round);
            SimBus.Say(line.StartsWith("CORNER:", System.StringComparison.OrdinalIgnoreCase) ? line : $"{w.displayName}'s corner: {line}", 2);
        }

        /// <summary>Rule-based colour commentary between rounds via <see cref="TacticalCornerEngine"/>.</summary>
        void Colour()
        {
            Fighter a = bout.red, b = bout.blue;
            if (a == null || b == null) return;
            BoutPhase phase = bout.Phase;
            float now = Time.unscaledTime;
            if (phase != _colourPhase)
            {
                _colourPhase = phase;
                _colourCount = _colourIndex = 0;
                if (phase == BoutPhase.RoundBreak && colourBetweenRounds)
                {
                    _colourSayAt = now;
                    _colourLines[0] = TacticalCornerEngine.BuildColorLine(BuildRoundSnapshot(a, b, bout.Round), BuildRoundSnapshot(b, a, bout.Round));
                    _colourCount = 1;
                }
            }
            if (_colourIndex >= _colourCount) return;
            bool stale = phase != BoutPhase.RoundBreak || bout.PhaseTime > bout.breakSeconds - 1f;
            if (stale) { _colourCount = 0; return; }
            if (bout.PhaseAge < colourAfter || now < _colourSayAt) return;
            SimBus.Say(_colourLines[_colourIndex++], 1);
            _colourSayAt = now + colourLineGap;
        }

        static TacticalCornerEngine.RoundSnapshot BuildRoundSnapshot(Fighter f, Fighter opp, int round) => new TacticalCornerEngine.RoundSnapshot
        {
            fighterName = f.displayName,
            opponentName = opp.displayName,
            round = round,
            landed = f.stats.landed,
            thrown = f.stats.thrown,
            clean = f.stats.clean,
            opponentLanded = opp.stats.landed,
            knockdownsScored = f.stats.knockdowns,
            knockdownsTaken = f.stats.downs,
            health01 = Mathf.Clamp01(f.Health / 100f),
            stamina01 = Mathf.Clamp01(f.Stamina),
            peakImpulse = f.stats.peakImpulse,
            fastestKmh = PunchStats.FastestKmh(f),
        };

        /// <summary>The one who had the worse of the round: landed fewer, or on a tie took more to the head.</summary>
        int Worse(Fighter a, Fighter b) => Landed(1, b) > Landed(0, a) || (Landed(1, b) == Landed(0, a) && Head(0, a) > Head(1, b)) ? 0 : 1;

        int Landed(int corner, Fighter f) => f.stats.landed - _roundStart[corner].landed;
        float Head(int corner, Fighter f) => f.taken[Fighter.ZoneHead] - _headStart[corner];

        static string PunchName(PunchType t)
        {
            switch (t)
            {
                case PunchType.Jab: return "jab";
                case PunchType.Cross: return "cross";
                case PunchType.Hook: return "hook";
                case PunchType.Uppercut: return "uppercut";
                default: return "body shot";
            }
        }

        public static string JointName(BodyPart part)
        {
            string side = part.side < 0 ? "left " : part.side > 0 ? "right " : "";
            switch (part.kind)
            {
                case PartKind.UpperArm: return side + "shoulder";
                case PartKind.Forearm: return side + "elbow";
                case PartKind.Thigh: return side + "hip";
                case PartKind.Shin: return side + "knee";
                case PartKind.Foot: return side + "ankle";
                case PartKind.Torso: return "waist";
                case PartKind.Head: return "neck";
                default: return "pelvis";
            }
        }
    }
}
