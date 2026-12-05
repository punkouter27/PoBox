using System;
using UnityEngine;

namespace PoBox.Mj
{
    /// <summary>
    /// The skills events: four tests of what the brains were taught, each scored by its own measure and ranked at the end
    /// (Runner.score, higher is better), all eight boxers at once. Each one is meant to show a weakness, not to crown a
    /// winner (with WALK, BACKWARD, SIDESTEP and UP-DOWN they make the eight events of the walk race and the skills contest):
    ///   * SHOVE LADDER: standing on its footwork brain, shoved from the front, then the back, its left and its right,
    ///     each push <see cref="shoveStep"/> times the last, <see cref="shoveEvery"/> s apart, until it falls (or stands
    ///     <see cref="shoveCap"/> N s a kilogram). Score: the weakest direction's push.
    ///   * TURN TEST: the footwork exam's turn: the stand-in put 1.3 m away at eight bearings in turn (45 to 170 degrees
    ///     either way); facing it within <see cref="turnTolerance"/> degrees for 0.5 s within <see cref="turnLimit"/> s
    ///     is a turn made. Score: turns made, then mean time. Left and right are kept apart.
    ///   * PAD WORK: its boxing brain, the stand-in (in its guard, still) <see cref="padRange"/> m in front, for
    ///     <see cref="padSeconds"/> s. A hit is a glove reaching within 0.2 m of the stand-in's head or body at over 2 m/s
    ///     (it passes through: nothing is there). Score: hits, less three a fall.
    ///   * ENDURANCE: <see cref="endureSeconds"/> s of walking forward and back in its lane with stops, shoved every 3 to
    ///     6 s from a random side, each push a little harder: <see cref="endurePushStart"/> N s a kilogram at GO rising
    ///     evenly to <see cref="endurePushEnd"/> at the end (give or take a quarter). How long it stays up, and how often
    ///     it falls as the pushes grow. The reserve is not drained: the walking brains were taught
    ///     without fatigue (Training/envs/footwork.py), so a drain here tests a cost they never learned to pay (owner's
    ///     choice, 2026-12-05). Score: falls, then how late the first came; PUSH is the push that first put it down.
    /// The on-the-spot events stand the field in UP-DOWN's three rows; ENDURANCE uses the lanes.
    /// </summary>
    public unsafe partial class MjTrack
    {
        [Header("Skills events")]
        public float shoveStart = 0.3f, shoveStep = 1.35f, shoveCap = 3f, shoveEvery = 2f;
        public float turnLimit = 4f, turnTolerance = 15f;
        public float padSeconds = 30f, padRange = 1f;
        public float endureSeconds = 180f, endurePushStart = 0.2f, endurePushEnd = 2f;

        static readonly string[] Sides = { "FRONT", "BACK", "LEFT", "RIGHT" };
        static readonly double[] Bearings = { 90, -90, 135, -135, 45, -45, 170, -170 };
        readonly double[] _part = new double[3], _part2 = new double[3];

        bool OnTheSpot => race == Event.ShoveLadder || race == Event.TurnTest || race == Event.PadWork;

        void SpotOf(Runner r, out double x, out double y) { x = r.startX + DrillStagger * ((r.lane - 1) % 3); y = r.laneY; }

        /// <summary>A standing runner at a place, facing yaw, its stand-in 1.5 m in front.</summary>
        void PlaceAt(Runner r, double x, double y, double yaw)
        {
            r.boxer.ResetToGuard(x, y, yaw);
            r.boxer.ringCentre = new Vector2((float)x, (float)y);
            r.boxer.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, x + Math.Cos(yaw) * 1.5, y + Math.Sin(yaw) * 1.5);
        }

        void ResetSkill(Runner r)
        {
            r.score = 0; r.step = r.phase = r.count = r.arm = 0;
            r.t0 = r.t1 = r.level = r.mark = 0;
            Array.Clear(r.stat, 0, r.stat.Length);
            r.command = r.boxer.Config.speed;
        }

        void PlaceSkill(Runner r)
        {
            if (OnTheSpot)
            {
                SpotOf(r, out double x, out double y);
                PlaceAt(r, x, y, 0.0);
                return;
            }
            Place(r, r.startX);
        }

        // ------------------------------------------------------------ GO

        void GoSkill(Runner r)
        {
            MjBoxer b = r.boxer;
            r.t0 = Clock;
            switch (race)
            {
                case Event.ShoveLadder:
                    r.level = shoveStart; r.mark = 0; r.t0 = Clock + 1.0;
                    break;
                case Event.TurnTest:
                    BeginTurn(r);
                    break;
                case Event.PadWork:
                    if (b.matchPolicy != null) b.SetPolicy(b.matchPolicy);
                    b.SetSpeedShare(1.0);
                    r.Brain = b.BrainId;
                    PadEpisode(r);
                    break;
                case Event.Endurance:
                    r.nextShove = 3.0 + 3.0 * _rng.NextDouble();
                    b.SetEpisodeAt(MjBoxer.Walk, 0, 0, 0, _pos[0] + 1.5, _pos[1]);
                    break;
            }
        }

        // ------------------------------------------------------------ before each control step

        /// <summary>What the event asks before the brain answers: the pace and the shoves.</summary>
        void ControlSkill(Runner r)
        {
            if (r.finished || r.dnf) return;
            MjBoxer b = r.boxer;
            double t = Clock - r.t0;
            switch (race)
            {
                case Event.ShoveLadder:
                    if (r.phase != 0 || Clock < r.t0) return;
                    if (r.mark > 0) r.level *= shoveStep;           // stood the last one: harder
                    if (r.level > shoveCap + 1e-9) { r.stat[r.step] = 99.0; NextSide(r, false); return; }
                    double angle = Yaw() + (r.step == 0 ? Math.PI : r.step == 1 ? 0.0 : r.step == 2 ? -0.5 * Math.PI : 0.5 * Math.PI);
                    double f = r.level * b.Mass / 0.2;
                    r.shove[0] = Math.Cos(angle) * f; r.shove[1] = Math.Sin(angle) * f; r.shove[2] = 0.0;
                    r.shoveLeft = 0.2;
                    r.shoves++;
                    r.mark = 1;
                    r.t0 = Clock + shoveEvery;
                    return;
                case Event.Endurance:
                {
                    double quick = b.Config.speed, within = t - Math.Floor(t / 16.0) * 16.0;
                    if (within < 6.0) { r.dir = 1.0; r.gate = 1.0; r.command = 0.8 * quick; }
                    else if (within < 8.0) r.gate = 0.0;
                    else if (within < 14.0) { r.dir = -1.0; r.gate = 1.0; r.command = 0.4 * quick; }
                    else r.gate = 0.0;
                    if (r.downFor == 0.0 && Clock >= r.nextShove)
                    {
                        r.nextShove = Clock + 3.0 + 3.0 * _rng.NextDouble();
                        // The push grows with the clock, a kilogram's worth each, as SHOVE LADDER's: the same test for heavy and light.
                        double share = Math.Min(1.0, Math.Max(0.0, t / Math.Max(1.0, endureSeconds)));
                        r.level = (endurePushStart + (endurePushEnd - endurePushStart) * share) * (0.75 + 0.5 * _rng.NextDouble());
                        double ns = r.level * b.Mass, a = (_rng.NextDouble() * 2 - 1) * Math.PI;
                        double secs = 0.1 + 0.1 * _rng.NextDouble(), force = ns / secs;
                        r.shove[0] = Math.Cos(a) * force; r.shove[1] = Math.Sin(a) * force; r.shove[2] = 0.0;
                        r.shoveLeft = secs;
                        r.shoves++;
                    }
                    return;
                }
            }
        }

        // ------------------------------------------------------------ after each control step

        void JudgeSkill(Runner r, ref bool moved)
        {
            if (r.finished || r.dnf) return;
            switch (race)
            {
                case Event.ShoveLadder: JudgeShove(r, ref moved); break;
                case Event.TurnTest: JudgeTurn(r, ref moved); break;
                case Event.PadWork: JudgePads(r, ref moved); break;
                case Event.Endurance: JudgeEndurance(r, ref moved); break;
            }
            if (r.finished) r.score = ScoreOf(r);
        }

        /// <summary>Done: it stands where it is on its footwork brain (one on the floor stays there).</summary>
        void Done(Runner r)
        {
            r.finished = true;
            r.finishTime = Clock;
            r.gate = 0.0;
            r.shoveLeft = 0.0;
            MjBoxer b = r.boxer;
            if (b.Fallen) return;
            if (b.Running != r.footwork) b.SetPolicy(r.footwork);
            b.SetSpeedShare(1.0);
            b.DriveScale = 1.0;
            double yaw = Yaw();
            b.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, _pos[0] + Math.Cos(yaw) * 1.5, _pos[1] + Math.Sin(yaw) * 1.5);
        }

        /// <summary>Places, best score first, once every runner is done or out.</summary>
        void RankSkill()
        {
            int place = 0;
            foreach (Runner r in Standings()) r.place = r.finished ? ++place : 0;
        }

        static bool Up(MjBoxer b) => b.PelvisHeight > b.Config.stand_height * 0.88 && b.Upright > 0.85;

        /// <summary>The lane events' bookkeeping: how far, how far off its path, and a fall stood up again on its path after downSeconds. True on the step it went down.</summary>
        bool LaneTrack(Runner r, ref bool moved)
        {
            MjBoxer b = r.boxer;
            r.lastProgress = r.progress;
            r.progress = _pos[0] - r.startX;
            r.offset = _pos[1] - PathY(r, _pos[0]);
            r.heading = Yaw();
            if (r.react < 0.0 && Math.Abs(_pos[0] - r.goX) >= 0.10) r.react = Clock;
            if (r.downFor == 0.0)
            {
                double off = Math.Abs(r.offset);
                r.maxDrift = Math.Max(r.maxDrift, off);
                r.driftSum += off; r.driftSamples++;
            }
            if (!b.Fallen && r.downFor == 0.0) return false;
            bool fell = r.downFor == 0.0;
            if (fell) { r.falls++; r.shoveLeft = 0.0; RunnerFell?.Invoke(r); }
            r.downFor += ControlDt;
            if (r.downFor >= downSeconds || double.IsNaN(b.PelvisHeight))
            {
                r.downFor = 0.0;
                Place(r, _pos[0]);
                b.SetEpisodeAt(MjBoxer.Walk, 0, 0, 0, _pos[0] + 1.5, _pos[1]);
                moved = true;
            }
            return fell;
        }

        /// <summary>A fall on the spot: counted once; after downSeconds it is stood up on its spot (true then).</summary>
        bool SpotFall(Runner r, ref bool moved)
        {
            MjBoxer b = r.boxer;
            if (!b.Fallen && r.downFor == 0.0) return false;
            if (r.downFor == 0.0) { r.falls++; r.shoveLeft = 0.0; RunnerFell?.Invoke(r); }
            r.downFor += ControlDt;
            if (r.downFor < downSeconds && !double.IsNaN(b.PelvisHeight)) return false;
            r.downFor = 0.0;
            SpotOf(r, out double x, out double y);
            PlaceAt(r, x, y, 0.0);
            moved = true;
            return true;
        }

        // ------------------------------------------------------------ SHOVE LADDER

        void JudgeShove(Runner r, ref bool moved)
        {
            MjBoxer b = r.boxer;
            if (r.phase == 0)
            {
                if (!b.Fallen) return;
                r.falls++; r.shoveLeft = 0.0;
                RunnerFell?.Invoke(r);
                r.stat[r.step] = r.level;               // the push that put it down, N s a kilogram
                r.phase = 1;
                r.t1 = Clock;
                return;
            }
            if (Clock - r.t1 < 1.5) return;
            NextSide(r, true);
            moved = true;
        }

        void NextSide(Runner r, bool stand)
        {
            if (stand)
            {
                SpotOf(r, out double x, out double y);
                PlaceAt(r, x, y, 0.0);
            }
            r.step++;
            r.level = shoveStart; r.mark = 0; r.phase = 0;
            r.t0 = Clock + 1.0;
            if (r.step >= 4) Done(r);
        }

        // ------------------------------------------------------------ TURN TEST

        void BeginTurn(Runner r)
        {
            double yaw = Yaw(), at = yaw + Bearings[r.step] * Mathf.Deg2Rad;
            r.level = _pos[0] + Math.Cos(at) * 1.3;
            r.mark = _pos[1] + Math.Sin(at) * 1.3;
            r.boxer.SetEpisodeAt(MjBoxer.Turn, 0, 0, 0, r.level, r.mark);
            r.phase = 0;
            r.t1 = Clock;
            r.stoodFor = 0.0;
        }

        void JudgeTurn(Runner r, ref bool moved)
        {
            MjBoxer b = r.boxer;
            if (r.phase == 0 && b.Fallen) { r.phase = 1; r.downFor = 0.0; }
            if (r.phase == 1)
            {
                if (!SpotFall(r, ref moved)) return;
                NextTurn(r, -1.0);
                return;
            }
            double err = Math.Abs(Math.IEEERemainder(Math.Atan2(r.mark - _pos[1], r.level - _pos[0]) - Yaw(), 2.0 * Math.PI));
            r.stoodFor = err < turnTolerance * Mathf.Deg2Rad ? r.stoodFor + ControlDt : 0.0;
            double since = Clock - r.t1;
            if (r.stoodFor >= 0.5 - 1e-9) NextTurn(r, since - r.stoodFor);
            else if (since > turnLimit) NextTurn(r, -1.0);
        }

        /// <summary>A turn over (seconds, or -1 not made): stats 0/1 left time and count, 2/3 right, 4 slowest.</summary>
        void NextTurn(Runner r, double seconds)
        {
            if (seconds >= 0.0)
            {
                r.count++;
                int at = Bearings[r.step] > 0 ? 0 : 2;
                r.stat[at] += seconds; r.stat[at + 1]++;
                r.stat[4] = Math.Max(r.stat[4], seconds);
            }
            r.step++;
            if (r.step >= Bearings.Length) { Done(r); return; }
            r.boxer.RootState(_pos, _quat, _lin, _ang);
            BeginTurn(r);
        }

        // ------------------------------------------------------------ PAD WORK

        void PadEpisode(Runner r)
        {
            SpotOf(r, out double x, out double y);
            r.boxer.SetEpisodeAt(MjBoxer.Match, 0, 0, 0, x + padRange, y);
            r.arm = 3;
            for (int h = 0; h < 2; h++)
            {
                Vector3 g = r.boxer.GlovePosition(h);
                r.prevGlove[3 * h] = g.x; r.prevGlove[3 * h + 1] = g.z; r.prevGlove[3 * h + 2] = g.y;
            }
        }

        /// <summary>stats: 0 hits, 1 to the head, 2 glove speed summed at the hits, 3 distance to the stand-in summed, 4 samples.</summary>
        void JudgePads(Runner r, ref bool moved)
        {
            MjBoxer b = r.boxer;
            if (b.Fallen || r.downFor > 0.0)
            {
                if (!SpotFall(r, ref moved)) return;
                if (b.matchPolicy != null) b.SetPolicy(b.matchPolicy);
                PadEpisode(r);
            }
            if (Clock - r.t0 >= padSeconds) { Done(r); return; }
            b.StandInPart(0, _part);
            b.StandInPart(1, _part2);
            for (int h = 0; h < 2; h++)
            {
                Vector3 g = b.GlovePosition(h);
                double gx = g.x, gy = g.z, gz = g.y;
                double vx = (gx - r.prevGlove[3 * h]) / ControlDt, vy = (gy - r.prevGlove[3 * h + 1]) / ControlDt, vz = (gz - r.prevGlove[3 * h + 2]) / ControlDt;
                r.prevGlove[3 * h] = gx; r.prevGlove[3 * h + 1] = gy; r.prevGlove[3 * h + 2] = gz;
                double dHead = Dist(gx, gy, gz, _part), dBody = Dist(gx, gy, gz, _part2), d = Math.Min(dHead, dBody);
                double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                int bit = 1 << h;
                if ((r.arm & bit) != 0 && d < 0.2 && speed > 2.0)
                {
                    r.stat[0]++;
                    if (dHead <= dBody) r.stat[1]++;
                    r.stat[2] += speed;
                    r.arm &= ~bit;
                }
                else if (d > 0.3) r.arm |= bit;
            }
            r.stat[3] += Math.Sqrt((_pos[0] - _part2[0]) * (_pos[0] - _part2[0]) + (_pos[1] - _part2[1]) * (_pos[1] - _part2[1]));
            r.stat[4]++;
        }

        static double Dist(double x, double y, double z, double[] p) => Math.Sqrt((x - p[0]) * (x - p[0]) + (y - p[1]) * (y - p[1]) + (z - p[2]) * (z - p[2]));

        // ------------------------------------------------------------ ENDURANCE

        /// <summary>stats: 0 falls in the first half, 1 in the second, 2 seconds to the first fall (0 never), 3 the push (N s/kg) that put it down first.</summary>
        void JudgeEndurance(Runner r, ref bool moved)
        {
            if (LaneTrack(r, ref moved))
            {
                r.stat[Clock - r.t0 < 0.5 * endureSeconds ? 0 : 1]++;
                if (r.stat[2] == 0.0) { r.stat[2] = Math.Max(ControlDt, Clock - r.t0); r.stat[3] = r.level; }
            }
            if (Clock - r.t0 >= endureSeconds) Done(r);
        }

        // ------------------------------------------------------------ scores and the result card

        static double Mean(double sum, double n) => n > 0 ? sum / n : 0.0;

        double ScoreOf(Runner r)
        {
            switch (race)
            {
                case Event.ShoveLadder:
                {
                    double low = double.MaxValue, sum = 0.0;
                    for (int i = 0; i < 4; i++) { double v = Math.Min(r.stat[i], shoveCap + 0.01); low = Math.Min(low, v); sum += v; }
                    return low * 100.0 + sum;
                }
                case Event.TurnTest: return r.count * 100.0 - Mean(r.stat[0] + r.stat[2], r.stat[1] + r.stat[3]);
                case Event.PadWork: return r.stat[0] - 3.0 * r.falls;
                case Event.Endurance: return -r.falls + (r.stat[2] > 0 ? r.stat[2] / endureSeconds : 1.0);
                default: return 0.0;
            }
        }

        static string Secs(double s) => s >= 0.0 ? s.ToString("0.0") : "NO";
        static string Cm(double m) => $"{m * 100.0:0}";
        string Push(double v) => v >= 98.0 ? $"{shoveCap:0.0}+" : v > 0.0 ? v.ToString("0.0") : "-";

        /// <summary>The headings of the six value columns of this event's result (after the place and the name).</summary>
        public string[] SkillColumns()
        {
            switch (race)
            {
                case Event.ShoveLadder: return new[] { "WEAKEST", "FRONT", "BACK", "LEFT", "RIGHT", "SIDE" };
                case Event.TurnTest: return new[] { "MEAN", "MADE", "LEFT", "FALL", "RIGHT", "WORST" };
                case Event.PadWork: return new[] { "HITS", "RATE", "SPEED", "FALL", "HEAD", "RANGE" };
                case Event.Endurance: return new[] { "FALLS", "EARLY", "LATE", "FELL", "PUSH", "DRIFT" };
                default: return new[] { "", "", "", "", "", "" };
            }
        }

        /// <summary>A runner's six values for this event's result.</summary>
        public string[] SkillCells(Runner r)
        {
            switch (race)
            {
                case Event.ShoveLadder:
                {
                    int weak = -1; double low = double.MaxValue;
                    for (int i = 0; i < Math.Min(4, r.step); i++) if (r.stat[i] < low) { low = r.stat[i]; weak = i; }
                    string Side(int i) => i < r.step ? Push(r.stat[i]) : "-";
                    return new[] { weak >= 0 ? Push(low) : "-", Side(0), Side(1), Side(2), Side(3), weak >= 0 && low < 98.0 ? Sides[weak] : "-" };
                }
                case Event.TurnTest:
                    return new[] { r.count > 0 ? Secs(Mean(r.stat[0] + r.stat[2], r.stat[1] + r.stat[3])) : "-", $"{r.count}/{Math.Max(r.step, 1)}",
                        r.stat[1] > 0 ? Secs(r.stat[0] / r.stat[1]) : "-", $"{r.falls}", r.stat[3] > 0 ? Secs(r.stat[2] / r.stat[3]) : "-", r.count > 0 ? Secs(r.stat[4]) : "-" };
                case Event.PadWork:
                {
                    double secs = Math.Max(1e-3, Math.Min(padSeconds, Clock - r.t0));
                    return new[] { $"{r.stat[0]:0}", Phase == Stage.Waiting ? "-" : (r.stat[0] / secs).ToString("0.0"), r.stat[0] > 0 ? (r.stat[2] / r.stat[0]).ToString("0.0") : "-",
                        $"{r.falls}", r.stat[0] > 0 ? $"{100.0 * r.stat[1] / r.stat[0]:0}%" : "-", r.stat[4] > 0 ? $"{r.stat[3] / r.stat[4]:0.0}" : "-" };
                }
                case Event.Endurance:
                    return new[] { $"{r.falls}", $"{r.stat[0]:0}", $"{r.stat[1]:0}", r.stat[2] > 0 ? $"{r.stat[2]:0} s" : "-", r.stat[2] > 0 ? r.stat[3].ToString("0.0") : "-", $"{Cm(r.maxDrift)} cm" };
                default: return new[] { "", "", "", "", "", "" };
            }
        }

        /// <summary>Which of a runner's six values missed the mark (shown red): a push under 1 N s/kg, a fall, a turn missed, a lane left.</summary>
        public bool[] SkillMisses(Runner r)
        {
            var miss = new bool[6];
            switch (race)
            {
                case Event.ShoveLadder:
                    for (int i = 0; i < 4; i++) miss[i + 1] = i < r.step && r.stat[i] < 1.0;
                    miss[0] = miss[1] || miss[2] || miss[3] || miss[4];
                    break;
                case Event.TurnTest: miss[1] = r.count < r.step; miss[3] = r.falls > 0; break;
                case Event.PadWork: miss[3] = r.falls > 0; break;
                case Event.Endurance: miss[0] = r.falls > 0; miss[3] = r.stat[2] > 0; miss[5] = r.maxDrift >= 0.61; break;
            }
            return miss;
        }

        /// <summary>What the event is, a line for the result card.</summary>
        public string SkillBlurb()
        {
            switch (race)
            {
                case Event.ShoveLadder: return $"shoves from 4 sides, x{shoveStep:0.00} each, N s/kg";
                case Event.TurnTest: return $"8 turns to face, {turnLimit:0} s each";
                case Event.PadWork: return $"{padSeconds:0} s on the pads, boxing brain";
                case Event.Endurance: return (endureSeconds >= 60f ? $"{endureSeconds / 60:0} min" : $"{endureSeconds:0} s") + $" walking, shoves {endurePushStart:0.0}-{endurePushEnd:0.0} N s/kg";
                default: return "";
            }
        }

        /// <summary>How a runner is doing, for the board while the event runs.</summary>
        public string SkillStatus(Runner r)
        {
            if (r.downFor > 0.0 || r.boxer.Fallen) return "DOWN";
            switch (race)
            {
                case Event.ShoveLadder: return $"{Sides[Math.Min(3, r.step)]} {r.level:0.0}";
                case Event.TurnTest: return $"TURN {Math.Min(r.step + 1, Bearings.Length)}/{Bearings.Length}";
                case Event.PadWork: return $"{r.stat[0]:0} HITS";
                case Event.Endurance: return $"{Math.Max(0.0, endureSeconds - (Clock - r.t0)):0} s LEFT";
                default: return "";
            }
        }
    }
}
