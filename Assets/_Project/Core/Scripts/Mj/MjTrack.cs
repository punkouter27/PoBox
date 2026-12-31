using System;
using System.Collections.Generic;
using Mujoco;
using Unity.InferenceEngine;
using UnityEngine;

namespace PoBox.Mj
{
    /// <summary>
    /// A walk race on the MuJoCo plugin (the WalkRace scene): every boxer in a lane of its own, on its footwork brain only
    /// (policy.onnx, the one taught to stand, walk and turn on command), stepped as <see cref="MjTestbed"/> steps one:
    /// MuJoCo every 0.005 s, and every fourth step each runner observes, its brain answers and its targets are held.
    ///
    ///   * The runners are the boxers' base prefabs, authored switched off at their lane's start (where they stand is
    ///     the lane: its centre line is the runner's start z). Before MuJoCo compiles, each is given a prefix of its own
    ///     (a_, b_, ...: the prefabs all say a_), as the free-for-all does, and switched on.
    ///   * Three races, all inside what the brains were taught (Training/envs/footwork.py, _draw_cmd: -0.4 to 1 m/s
    ///     forward, 0.4 sideways, 1 rad/s of turn, times the body's speed factor): WALK forward, BACKWARD (facing back
    ///     up the track) and SIDESTEP (facing the stand); with UP-DOWN and the four skills events (MjTrack.Skills.cs)
    ///     they are the eight events. Each runner is asked for <see cref="commandShare"/> of the event's top pace. A standing start asks for it at GO; a rolling
    ///     one eases it in over <see cref="rampSeconds"/>.
    ///   * Steering keeps each one on its lane's centre line: a turn to face along it
    ///     and a sideways walk back to it. The footwork brains, asked to walk straight from a stand, swing 40-60 degrees
    ///     right in the first second (C MuJoCo shows it too); how much correcting each one needed is kept as its
    ///     steering effort, the share of the correction it was taught that steering asked for on average.
    ///   * The footwork stage's ring inputs are clamped to one ring half-width; a runner's ring centre follows it, so
    ///     fifty metres from where it started it still feels mid-ring, as in training.
    ///   * Hazards, when on: every runner is shoved every 3 to 6 s (10 to 30 N s, the walk exam's), and a cube from the
    ///     testbed's pool is thrown at somebody every 1.5 to 3 s. They come from a seeded generator, so the same race with
    ///     the same settings meets the same hazards.
    ///   * A fall is counted and, two seconds later, the runner is stood up again on its path where it fell and goes on
    ///     (the clock does not stop). Past the line it goes a few metres more and stands. One that has not finished in
    ///     twice its own expected time is out (DNF).
    /// Times are measured in simulated seconds and interpolated inside the control step the line was crossed in. The
    /// reaction is the time from GO until a runner has gone 10 cm down the track.
    ///
    /// UP-DOWN is not a race down the track but a drill on the start line: <see cref="upDownReps"/> times each boxer goes
    /// down and gets up again, as fast as it can. Odd reps its legs go (its drives slack, as a knockdown leaves them in a
    /// bout); even reps it is shoved over on its footwork brain, standing (a push on the trunk from a side the seeded
    /// generator picks, stronger each time it stays up, its legs going after the third). Down, it settles for
    /// <see cref="settleSeconds"/> and its get-up brain has it with its drives whole, as in a bout (MjBrain.BeginGetUp);
    /// up is the get-up exam's: the pelvis at 0.88 of its standing height and upright for <see cref="holdSeconds"/>. Then
    /// the footwork brain has it again and the next rep begins. Not up within <see cref="getUpLimit"/> s of the get-up
    /// starting, it is out. Its time is from GO to the end of its last hold.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public unsafe partial class MjTrack : MonoBehaviour
    {
        public enum Stage { Waiting, Marks, Racing, Over }
        public enum Event { Walk, Backward, Sidestep, UpDown, ShoveLadder, TurnTest, PadWork, Endurance }
        public enum Start { Standing, Rolling }
        public enum UpDownStage { Ready, Falling, Down, Rising, Done }

        public sealed class Runner
        {
            public MjBoxer boxer;
            public int lane;
            public double startX, laneY, command;
            public double progress, finishTime = -1, maxDrift, driftSum;
            /// <summary>Now: metres left (+) or right (-) of its path, and its heading in radians off straight down the track.</summary>
            public double offset, heading;
            /// <summary>Seconds from GO to 10 cm down the track; -1 until then.</summary>
            public double react = -1;
            /// <summary>The command steering asked for at the last control step: forward, sideways (m/s, body frame), turn (rad/s).</summary>
            public double cmdX, cmdY, cmdW;
            /// <summary>Steering's correction (what it asked beyond what the path itself needs), summed and at its largest.</summary>
            public double sideSum, turnSum, effortSum, peakSide, peakTurn;
            public int falls, driftSamples, steerSamples, shoves, cubes;
            /// <summary>1 for the winner, 2 for the next over the line, ...; 0 while it has not finished.</summary>
            public int place;
            public bool finished, dnf, standing;
            internal double downFor, lastProgress, goX, nextShove, shoveLeft;
            internal readonly double[] shove = new double[3];
            internal Transform pelvis;

            /// <summary>UP-DOWN: reps done, and the get-up times (seconds from the get-up's start to standing): fastest, slowest, all.</summary>
            public int reps;
            public double bestRise = -1, worstRise, riseSum;
            /// <summary>UP-DOWN: where it is in this rep.</summary>
            public UpDownStage drill;
            internal ModelAsset footwork;
            /// <summary>Running the footwork brain it walks on (the drill hands it the get-up brain and back).</summary>
            public bool OnFootwork => boxer.Running == footwork;
            /// <summary>The fingerprint of the brain the event tests: the footwork brain in a race, the get-up brain in UP-DOWN.</summary>
            public string Brain;
            internal double stageAt, stoodFor, nextPush, pushNs;
            /// <summary>The skills events (MjTrack.Skills.cs): which way down the track it travels (+1, -1), the share of its
            /// pace asked now, its score (higher is better), the trial it is on, a count, and the event's own measures.</summary>
            public double dir = 1.0, gate = 1.0, score;
            public int step, phase, count;
            public readonly double[] stat = new double[16];
            internal double t0, t1, level, mark;
            internal int arm;
            internal readonly double[] prevGlove = new double[6];
            internal int pushes;
            public double MeanRise => reps > 0 ? riseSum / reps : 0.0;

            public string Name => boxer != null && boxer.Config != null ? boxer.Config.name.ToUpperInvariant() : boxer != null ? boxer.name.ToUpperInvariant() : "?";
            public double MeanDrift => driftSamples > 0 ? driftSum / driftSamples : 0.0;
            /// <summary>Metres a second over the whole distance; 0 until it has finished.</summary>
            public double Speed(double distance) => finished && finishTime > 0 ? distance / finishTime : 0.0;
            /// <summary>Its speed over the distance as a share of the pace asked; 0 until it has finished.</summary>
            public double Pace(double distance) => command > 0 ? Speed(distance) / command : 0.0;
            /// <summary>Mean walk correction (m/s, how far the walk asked was from the path's own) and turn correction (rad/s) steering asked for.</summary>
            public double MeanSide => steerSamples > 0 ? sideSum / steerSamples : 0.0;
            public double MeanTurn => steerSamples > 0 ? turnSum / steerSamples : 0.0;
            /// <summary>0 to 1: on average, the share of the most correction it was taught that steering asked for.</summary>
            public double Effort => steerSamples > 0 ? effortSum / steerSamples : 0.0;
            /// <summary>Where its pelvis is (Unity).</summary>
            public Vector3 Position => pelvis != null ? pelvis.position : boxer != null ? boxer.transform.position : Vector3.zero;
        }

        [Tooltip("The boxers' base prefabs, one a lane from the inside out, switched off in the scene; each one's position is its lane's start.")]
        public MjBoxer[] runners = new MjBoxer[0];
        [Tooltip("Metres from the start line to the finish line, along +x (Unity).")]
        public float distance = 50f;
        [Tooltip("What is run: a race forward, backward or sideways, UP-DOWN, or one of the skills events.")]
        public Event race = Event.Walk;
        [Tooltip("Share of the event's top pace each runner is asked for (forward 1.0 m/s, backward and sideways 0.4, times its speed factor). Above 1 is outside training.")]
        [Range(0.3f, 1f)] public float commandShare = 1f;
        [Tooltip("Standing: the full pace asked at GO. Rolling: eased in over rampSeconds.")]
        public Start start = Start.Standing;
        public float rampSeconds = 1f;
        [Tooltip("Seconds on the marks, standing in the guard, before GO.")]
        public float marksSeconds = 3f;
        [Tooltip("Metres ahead on the path that a forward runner turns to face (longer lookahead prevents torso lean).")]
        public float lookAhead = 2.8f;
        [Tooltip("Turn command per radian of heading error, rad/s.")]
        public float steerGain = 1.6f;
        [Tooltip("Largest turn command, as a share of the 1 rad/s taught (times the runner's speed factor).")]
        [Range(0f, 1f)] public float steerLimit = 0.65f;
        [Tooltip("Sideways speed back toward the path per metre off it, m/s; gentler gain avoids curb drift & lean.")]
        public float sideGain = 0.95f;
        [Tooltip("Shoves and thrown cubes during the race.")]
        public bool hazards;
        [Tooltip("The hazards' generator starts from this every race: the same race meets the same hazards.")]
        public int seed = 1;
        [Tooltip("The testbed's cubes, thrown when hazards are on.")]
        public MjCubePool cubes;
        [Tooltip("UP-DOWN: reps; seconds standing up that count as up; seconds a get-up may take; seconds lying before the get-up starts.")]
        public int upDownReps = 10;
        public float holdSeconds = 1.5f;
        public float getUpLimit = 8f;
        public float settleSeconds = 2f;
        [Tooltip("UP-DOWN: the first shove, newton seconds a kilogram of body (1.6 is 1.6 m/s for the whole body), over pushSeconds; each next one 1.5 times as hard, three in all, a second apart.")]
        public float pushPerKg = 1.6f;
        public float pushSeconds = 0.25f;
        [Tooltip("Metres walked past the line before a runner stops and stands.")]
        public float runOut = 4f;
        [Tooltip("Seconds a fallen runner lies before it is stood up again on its path.")]
        public float downSeconds = 2f;
        [Tooltip("A runner not over the line by this many times its own expected time is out.")]
        public float dnfFactor = 2f;
        [Tooltip("MuJoCo's step, seconds: the trainer's (200 Hz).")]
        public float physicsStep = 0.005f;

        public static MjTrack Instance { get; private set; }
        public Stage Phase { get; private set; } = Stage.Waiting;
        /// <summary>Simulated seconds since GO (negative on the marks: the count to GO).</summary>
        public double Clock { get; private set; }
        public double ControlDt { get; private set; }
        public bool Ready { get; private set; }
        public IReadOnlyList<Runner> Field => _field;
        /// <summary>Everybody back on the marks.</summary>
        public event Action Restarted;
        /// <summary>GO.</summary>
        public event Action RaceStarted;
        /// <summary>Over the line (its place is set).</summary>
        public event Action<Runner> RunnerFinished;
        /// <summary>Down, once a fall.</summary>
        public event Action<Runner> RunnerFell;
        /// <summary>Raised once every runner has finished or is out.</summary>
        public event Action RaceOver;

        public static string EventName(Event e)
        {
            switch (e)
            {
                case Event.Backward: return "BACKWARD";
                case Event.Sidestep: return "SIDESTEP";
                case Event.UpDown: return "UP-DOWN";
                case Event.ShoveLadder: return "SHOVE LADDER";
                case Event.TurnTest: return "TURN TEST";
                case Event.PadWork: return "PAD WORK";
                case Event.Endurance: return "ENDURANCE";
                default: return "WALK";
            }
        }
        /// <summary>A race down the track to the line (WALK, BACKWARD, SIDESTEP).</summary>
        public bool Race => race <= Event.Sidestep;
        /// <summary>One of the skills events (MjTrack.Skills.cs): scored by its own measure, ranked at the end.</summary>
        public bool Skill => race >= Event.ShoveLadder;
        /// <summary>A drill on the spot (UP-DOWN), not a race down the track.</summary>
        public bool Drill => race == Event.UpDown;
        /// <summary>The event's top pace before the speed factor: forward 1.0 m/s, backward and sideways 0.4 (the most taught).</summary>
        public static double TopPace(Event e) => e == Event.Backward || e == Event.Sidestep ? 0.4 : 1.0;
        /// <summary>Which way a runner faces, radians off straight down the track: back up it, or toward the stand (+z).</summary>
        public static double Facing(Event e) => e == Event.Backward ? Math.PI : e == Event.Sidestep ? 0.5 * Math.PI : 0.0;

        readonly List<Runner> _field = new List<Runner>();
        MujocoLib.mjModel_* _m;
        MujocoLib.mjData_* _d;
        int _sub, _decimation = 4, _finishers;
        double _nextCube;
        System.Random _rng = new System.Random(1);
        readonly double[] _pos = new double[3], _quat = new double[4], _lin = new double[3], _ang = new double[3], _chest = new double[3];

        void Awake()
        {
            Instance = this;
            for (int i = 0; i < runners.Length; i++)
            {
                MjBoxer b = runners[i];
                if (b == null) continue;
                // A prefix of its own before MuJoCo names anything (FreeForAll.Awake does the same for the melee).
                string from = b.prefix, to = (char)('a' + _field.Count) + "_";
                if (from != to)
                    foreach (Transform t in b.GetComponentsInChildren<Transform>(true))
                        if (t.name.StartsWith(from)) t.name = to + t.name.Substring(from.Length);
                // A base prefab's exclusions carry no prefix (exclude_0): two bodies in one model may not share one
                // (MjRetrofit gives the corner prefabs theirs the same way).
                foreach (MjExclude e in b.GetComponentsInChildren<MjExclude>(true))
                    if (!e.name.StartsWith(to)) e.name = to + e.name;
                b.prefix = to;
                Vector3 at = b.transform.position;
                _field.Add(new Runner { boxer = b, lane = i + 1, startX = at.x, laneY = at.z, pelvis = b.transform.Find(to + "pelvis"), footwork = b.policy });
                b.gameObject.SetActive(true);
            }
            Time.fixedDeltaTime = physicsStep;
            var scene = MjScene.Instance;
            scene.postInitEvent += OnModel;
            scene.preUpdateEvent += BeforePhysics;
            scene.postUpdateEvent += AfterPhysics;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (!MjScene.InstanceExists) return;
            var scene = MjScene.Instance;
            scene.postInitEvent -= OnModel;
            scene.preUpdateEvent -= BeforePhysics;
            scene.postUpdateEvent -= AfterPhysics;
        }

        void OnModel(object sender, MjStepArgs a)
        {
            _m = a.model; _d = a.data;
            Ready = false;
            if (_m == null || _field.Count == 0) return;
            foreach (Runner r in _field) r.boxer.Bind(_m, _d);
            if (cubes != null) cubes.Bind(_m, _d);
            _m->opt.timestep = 1.0 / _field[0].boxer.Config.physics_hz;
            _decimation = Math.Max(1, _field[0].boxer.Config.control_decimation);
            ControlDt = _m->opt.timestep * _decimation;
            Ready = true;
            Restart();
        }

        /// <summary>Everybody back on the marks, the times cleared: the same race again (with the event, pace, start and hazards as they now are).</summary>
        public void Restart()
        {
            if (!Ready) return;
            _rng = new System.Random(seed);
            foreach (Runner r in _field)
            {
                r.command = Drill ? 0.0 : commandShare * TopPace(race) * r.boxer.Config.speed;
                r.reps = 0; r.bestRise = -1; r.worstRise = r.riseSum = 0; r.drill = UpDownStage.Ready; r.stoodFor = 0; r.pushes = 0;
                // Whatever a drill left it on: the footwork brain, its drives whole, its speed limit as a walk has it.
                if (r.boxer.Running != r.footwork) r.boxer.SetPolicy(r.footwork);
                r.boxer.SetSpeedShare(1.0);
                r.boxer.DriveScale = 1.0;
                r.boxer.Reserve = 1.0;
                r.progress = r.lastProgress = 0; r.finishTime = -1; r.maxDrift = r.driftSum = 0; r.driftSamples = 0;
                r.react = -1; r.cmdX = r.cmdY = r.cmdW = 0;
                r.sideSum = r.turnSum = r.effortSum = r.peakSide = r.peakTurn = 0; r.steerSamples = 0;
                r.falls = 0; r.shoves = 0; r.cubes = 0; r.place = 0; r.downFor = 0; r.shoveLeft = 0;
                r.nextShove = 3.0 + 3.0 * _rng.NextDouble();
                r.finished = r.dnf = r.standing = false;
                r.boxer.Push(0, 0, 0);
                r.dir = 1.0; r.gate = 1.0;
                r.Brain = r.boxer.BrainId;
                if (Skill) { ResetSkill(r); PlaceSkill(r); }
                else Place(r, r.startX + (Drill ? DrillStagger * ((r.lane - 1) % 3) : 0.0));
            }
            if (cubes != null && cubes.Count > 0) { cubes.ParkAll(); cubes.Tick(0.0); }
            _nextCube = 1.5 + 1.5 * _rng.NextDouble();
            _finishers = 0;
            _sub = 0;
            Clock = -marksSeconds;
            Phase = Stage.Marks;
            MjScene.Instance.SyncUnityToMjState();
            Restarted?.Invoke();
        }

        // ------------------------------------------------------------ the path

        /// <summary>Where a runner's path is across the track (MuJoCo y, which is Unity z): its lane's centre line.</summary>
        public double PathY(Runner r, double x) => r.laneY;

        /// <summary>A runner in its guard on its path at x (Unity), facing the event's way along it, standing.</summary>
        void Place(Runner r, double x)
        {
            double y = PathY(r, x), yaw = Facing(race);
            r.boxer.ResetToGuard(x, y, yaw);
            r.boxer.ringCentre = new Vector2((float)x, (float)y);
            r.boxer.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, x + Math.Cos(yaw) * 1.5, y + Math.Sin(yaw) * 1.5);
        }

        // ------------------------------------------------------------ the step

        void BeforePhysics(object sender, MjStepArgs a)
        {
            if (!Ready) return;
            // The plugin copies each actuator's own Control over mjData.ctrl after every step: targets are written again before each.
            if (_sub != 0) { foreach (Runner r in _field) r.boxer.HoldTargets(); return; }
            if (Phase == Stage.Marks && Clock >= 0.0) Go();
            bool racing = Phase == Stage.Racing;
            bool hazardous = racing && hazards && Race;
            if (hazardous) ThrowCubes();
            foreach (Runner r in _field)
            {
                MjBoxer b = r.boxer;
                b.RootState(_pos, _quat, _lin, _ang);
                // Mid-ring as the brain feels it, wherever on the track it is.
                b.ringCentre = new Vector2((float)_pos[0], (float)_pos[1]);
                if (racing && Skill) ControlSkill(r);
                if (b.Kind == MjBoxer.Walk) Steer(r);
                b.Observe();
                b.Infer();
                b.Drive();
                if (hazardous && !r.finished && !r.dnf && r.downFor == 0.0 && Clock >= r.nextShove)
                {
                    r.nextShove = Clock + 3.0 + 3.0 * _rng.NextDouble();
                    double ns = (10.0 + 20.0 * _rng.NextDouble()) * Math.Min(1.0, b.Config.strength), angle = (_rng.NextDouble() * 2 - 1) * Math.PI;
                    double secs = 0.1 + 0.1 * _rng.NextDouble(), f = ns / secs;
                    r.shove[0] = Math.Cos(angle) * f; r.shove[1] = Math.Sin(angle) * f; r.shove[2] = 0.0;
                    r.shoveLeft = secs;
                    r.shoves++;
                }
                if (r.shoveLeft > 1e-6) b.Push(r.shove[0], r.shove[1], r.shove[2]); else b.Push(0, 0, 0);
                r.shoveLeft = Math.Max(0.0, r.shoveLeft - ControlDt);
            }
            if (cubes != null && cubes.Count > 0) cubes.Tick(ControlDt);
        }

        /// <summary>A cube at somebody still racing: at the chest at 5 m/s from somewhere round it, or, one time in three, dropped on it (the testbed's throw).</summary>
        void ThrowCubes()
        {
            if (cubes == null || cubes.Count == 0 || Clock < _nextCube) return;
            _nextCube = Clock + 1.5 + 1.5 * _rng.NextDouble();
            int open = 0;
            foreach (Runner r in _field) if (!r.finished && !r.dnf) open++;
            if (open == 0) return;
            int pick = _rng.Next(open);
            foreach (Runner r in _field)
            {
                if (r.finished || r.dnf || pick-- != 0) continue;
                r.boxer.Chest(_chest);
                bool thrown = _rng.NextDouble() < 0.3
                    ? cubes.Throw(_chest, 0, 0, 0, 0, dropFrom: 1.2 + 0.8 * _rng.NextDouble())
                    : cubes.Throw(_chest, 5.0, (_rng.NextDouble() * 2 - 1) * Math.PI, 2.0 + _rng.NextDouble(), -0.2 + 0.6 * _rng.NextDouble());
                if (thrown) r.cubes++;
                return;
            }
        }

        void Go()
        {
            Phase = Stage.Racing;
            foreach (Runner r in _field)
            {
                r.boxer.RootState(_pos, _quat, _lin, _ang);
                r.goX = _pos[0];
                if (Drill) BeginFall(r);
                else if (Skill) GoSkill(r);
                else r.boxer.SetEpisodeAt(MjBoxer.Walk, 0, 0, 0, _pos[0] + 1.5, _pos[1]);
            }
            RaceStarted?.Invoke();
        }

        // ------------------------------------------------------------ UP-DOWN

        /// <summary>UP-DOWN: metres down the track between the three rows the field stands in, so a boxer on the canvas
        /// (or shoved sideways) is clear of the lanes beside it: lanes 1, 4, 7 on the line, 2, 5, 8 three metres on, 3, 6 six.</summary>
        public const double DrillStagger = 3.0;

        bool ShovedRep(Runner r) => r.reps % 2 == 1;           // reps 2, 4, ... (r.reps counts the ones done)

        /// <summary>The next rep's fall: its legs go, or, standing on its footwork brain, it is shoved.</summary>
        void BeginFall(Runner r)
        {
            MjBoxer b = r.boxer;
            r.drill = UpDownStage.Falling;
            r.stageAt = Clock;
            r.pushes = 0;
            if (b.Running != r.footwork) b.SetPolicy(r.footwork);
            b.SetSpeedShare(1.0);
            b.RootState(_pos, _quat, _lin, _ang);
            double yaw = Yaw();
            b.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, _pos[0] + Math.Cos(yaw) * 1.5, _pos[1] + Math.Sin(yaw) * 1.5);
            if (ShovedRep(r))
            {
                b.DriveScale = 1.0;
                r.pushNs = pushPerKg * Math.Max(20.0, b.Config.total_mass_kg);
                r.nextPush = Clock;
            }
            else b.DriveScale = 0.04;
        }

        /// <summary>A control step of a rep: down, settled, up, held.</summary>
        void JudgeDrill(Runner r)
        {
            MjBoxer b = r.boxer;
            if (r.finished || r.dnf) return;
            double since = Clock - r.stageAt;
            switch (r.drill)
            {
                case UpDownStage.Falling:
                    // Down by the bout's measure, or slack for long enough that it is as down as it will go (on a knee).
                    if (b.Fallen || since > 6.0)
                    {
                        r.falls++;
                        RunnerFell?.Invoke(r);
                        r.drill = UpDownStage.Down;
                        r.stageAt = Clock;
                        b.DriveScale = 0.04;
                        r.shoveLeft = 0.0;
                        return;
                    }
                    if (!ShovedRep(r)) { b.DriveScale = 0.04; return; }
                    if (r.pushes >= 3) { if (Clock >= r.nextPush) b.DriveScale = 0.04; return; }       // stood three: its legs go
                    if (Clock < r.nextPush) return;
                    double angle = (_rng.NextDouble() * 2 - 1) * Math.PI, f = r.pushNs / pushSeconds;
                    r.shove[0] = Math.Cos(angle) * f; r.shove[1] = Math.Sin(angle) * f; r.shove[2] = 0.0;
                    r.shoveLeft = pushSeconds;
                    r.pushes++; r.shoves++;
                    r.pushNs *= 1.5;
                    r.nextPush = Clock + 1.0;
                    return;
                case UpDownStage.Down:
                    b.DriveScale = 0.04;
                    if (since < settleSeconds) return;
                    // The get-up, as a bout hands it over: its breath back, its drives whole, its get-up brain, the stand-in in front.
                    b.RootState(_pos, _quat, _lin, _ang);
                    double yaw = Yaw();
                    b.Reserve = Math.Max(b.Reserve, 0.5);
                    b.DriveScale = 1.0;
                    if (b.getUpPolicy != null) b.SetPolicy(b.getUpPolicy);
                    r.Brain = b.BrainId;
                    b.SetSpeedShare(b.Config.getup_speed_share);
                    b.SetEpisodeAt(MjBoxer.GetUp, 0, 0, 0, _pos[0] + Math.Cos(yaw) * 1.3, _pos[1] + Math.Sin(yaw) * 1.3);
                    r.drill = UpDownStage.Rising;
                    r.stageAt = Clock;
                    r.stoodFor = 0.0;
                    return;
                case UpDownStage.Rising:
                    bool standing = b.PelvisHeight > b.Config.stand_height * 0.88 && b.Upright > 0.85;
                    r.stoodFor = standing ? r.stoodFor + ControlDt : 0.0;
                    if (r.stoodFor >= holdSeconds - 1e-9)
                    {
                        double rise = since - r.stoodFor;
                        r.reps++;
                        r.riseSum += rise;
                        r.bestRise = r.bestRise < 0 ? rise : Math.Min(r.bestRise, rise);
                        r.worstRise = Math.Max(r.worstRise, rise);
                        r.progress = r.reps;
                        if (r.reps >= upDownReps)
                        {
                            r.finishTime = Clock;
                            r.finished = true;
                            r.place = ++_finishers;
                            r.drill = UpDownStage.Done;
                            if (b.Running != r.footwork) b.SetPolicy(r.footwork);
                            b.SetSpeedShare(1.0);
                            b.RootState(_pos, _quat, _lin, _ang);
                            double y2 = Yaw();
                            b.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, _pos[0] + Math.Cos(y2) * 1.5, _pos[1] + Math.Sin(y2) * 1.5);
                            RunnerFinished?.Invoke(r);
                        }
                        else BeginFall(r);
                        return;
                    }
                    if (since - r.stoodFor > getUpLimit) { r.dnf = true; r.drill = UpDownStage.Done; }     // not up (the hold aside) in time
                    return;
            }
        }

        /// <summary>The pace asked now: all of it from GO, or eased in over the first rampSeconds.</summary>
        double Ramp() => start == Start.Rolling && rampSeconds > 0f ? Math.Max(0.0, Math.Min(1.0, Clock / rampSeconds)) : 1.0;

        /// <summary>
        /// The command that keeps it on its path: a turn to face along it (and, going forward, toward a point on it ahead)
        /// and a walk back to it, at the pace asked along the track; all in the body's own frame and inside what it was
        /// taught. What it asks beyond what the path itself needs is the steering's correction.
        /// </summary>
        void Steer(Runner r)
        {
            double yaw = Yaw(), x = _pos[0];
            double quick = r.boxer.Config.speed, v = r.command * Ramp() * r.gate;
            double off = _pos[1] - PathY(r, x), face = Facing(race);
            // Facing the way it travels (forward): it turns toward a point on its lane ahead.
            double travel = r.dir > 0.0 ? 0.0 : Math.PI, rel = Math.IEEERemainder(face - travel, 2.0 * Math.PI);
            bool ahead = Math.Abs(rel) < 1e-6;
            double want = face + (ahead ? Math.Atan2(-r.dir * off, Math.Max(0.5, lookAhead)) : 0.0);
            double wz = Clamp(steerGain * Math.IEEERemainder(want - yaw, 2.0 * Math.PI), steerLimit * quick);
            // Down the track at the pace asked and back toward the lane, in the world; then in the body's frame.
            double wx = r.dir * v, wy = -sideGain * off, c = Math.Cos(yaw), s = Math.Sin(yaw);
            double vx = Math.Max(-0.4 * quick, Math.Min(quick, c * wx + s * wy));
            double vy = Clamp(-s * wx + c * wy, 0.4 * quick);
            r.boxer.Cmd[0] = r.cmdX = vx; r.boxer.Cmd[1] = r.cmdY = vy; r.boxer.Cmd[2] = r.cmdW = wz;

            // The correction: against what a runner exactly on its path, facing exactly along it, would be asked.
            if (Phase != Stage.Racing || r.finished || r.dnf || r.downFor > 0.0) return;
            double vx0 = v * Math.Cos(rel), vy0 = -v * Math.Sin(rel);
            double side = Math.Sqrt((vx - vx0) * (vx - vx0) + (vy - vy0) * (vy - vy0)), turn = Math.Abs(wz);
            r.sideSum += side; r.turnSum += turn; r.steerSamples++;
            r.peakSide = Math.Max(r.peakSide, side); r.peakTurn = Math.Max(r.peakTurn, turn);
            r.effortSum += Math.Min(1.0, Math.Max(side / (0.4 * quick), turn / quick));
        }

        static double Clamp(double v, double limit) => Math.Max(-limit, Math.Min(limit, v));

        /// <summary>The root's yaw from the quaternion RootState last read (MuJoCo's w, x, y, z), 0 straight down the track.</summary>
        double Yaw() => Math.Atan2(2.0 * (_quat[0] * _quat[3] + _quat[1] * _quat[2]), 1.0 - 2.0 * (_quat[2] * _quat[2] + _quat[3] * _quat[3]));

        void AfterPhysics(object sender, MjStepArgs a)
        {
            if (!Ready) return;
            _sub = (_sub + 1) % _decimation;
            if (_sub != 0) return;
            if (Phase == Stage.Marks || Phase == Stage.Racing) Clock += ControlDt;
            // mj_step leaves xpos one step behind qpos: brought up to date after the stand-in's speed is measured (as the trainer does).
            foreach (Runner r in _field) r.boxer.AfterStep(ControlDt);
            MujocoLib.mj_kinematics(_m, _d);
            if (Phase != Stage.Racing) return;
            bool moved = false, open = false;
            foreach (Runner r in _field)
            {
                Judge(r, ref moved);
                if (!r.finished && !r.dnf) open = true;
            }
            if (moved) MjScene.Instance.SyncUnityToMjState();
            if (!open)
            {
                if (Skill) RankSkill();
                Phase = Stage.Over;
                RaceOver?.Invoke();
            }
        }

        void Judge(Runner r, ref bool moved)
        {
            MjBoxer b = r.boxer;
            b.RootState(_pos, _quat, _lin, _ang);
            if (Drill) { JudgeDrill(r); return; }
            if (Skill) { JudgeSkill(r, ref moved); return; }
            r.lastProgress = r.progress;
            r.progress = _pos[0] - r.startX;
            r.offset = _pos[1] - PathY(r, _pos[0]);
            r.heading = Yaw();
            if (r.react < 0.0 && _pos[0] - r.goX >= 0.10) r.react = Clock;
            if (!r.finished)
            {
                double off = Math.Abs(r.offset);
                r.maxDrift = Math.Max(r.maxDrift, off);
                r.driftSum += off; r.driftSamples++;
            }
            if (!r.finished && !r.dnf && r.progress >= distance)
            {
                double step = r.progress - r.lastProgress;
                double back = step > 1e-6 ? (r.progress - distance) / step * ControlDt : 0.0;
                r.finishTime = Clock - back;
                r.finished = true;
                r.place = ++_finishers;
                RunnerFinished?.Invoke(r);
            }
            if (!r.finished && !r.dnf && Clock > dnfFactor * distance / Math.Max(0.1, r.command)) r.dnf = true;
            // Down: counted once, stood up again on its path where it fell after downSeconds.
            if (b.Fallen || r.downFor > 0.0)
            {
                if (r.downFor == 0.0)
                {
                    r.falls++;
                    r.shoveLeft = 0.0;
                    RunnerFell?.Invoke(r);
                }
                r.downFor += ControlDt;
                if (r.downFor >= downSeconds || double.IsNaN(b.PelvisHeight))
                {
                    r.downFor = 0.0;
                    Place(r, Math.Max(r.startX, _pos[0]));
                    if (!r.finished && !r.dnf) b.SetEpisodeAt(MjBoxer.Walk, 0, 0, 0, _pos[0] + 1.5, _pos[1]);
                    moved = true;
                }
                return;
            }
            // Past the line and the run-out: it stops and stands; out of the race: it stands where it is.
            if (!r.standing && ((r.finished && r.progress >= distance + runOut) || r.dnf))
            {
                r.standing = true;
                double yaw = Yaw();
                b.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, _pos[0] + Math.Cos(yaw) * 1.5, _pos[1] + Math.Sin(yaw) * 1.5);
            }
        }

        /// <summary>True while a runner is on the canvas (between the fall and being stood up again).</summary>
        public static bool Down(Runner r) => r.downFor > 0.0;

        /// <summary>The field in finishing order: finishers by time, then the rest by how far they got.</summary>
        public List<Runner> Standings()
        {
            var list = new List<Runner>(_field);
            if (Skill)
            {
                list.Sort((x, y) =>
                {
                    if (x.dnf != y.dnf) return x.dnf ? 1 : -1;
                    int by = y.score.CompareTo(x.score);
                    return by != 0 ? by : x.lane.CompareTo(y.lane);
                });
                return list;
            }
            list.Sort((x, y) =>
            {
                if (x.finished != y.finished) return x.finished ? -1 : 1;
                if (x.finished) return x.finishTime.CompareTo(y.finishTime);
                return y.progress.CompareTo(x.progress);
            });
            return list;
        }

        /// <summary>Where the pack is (Unity): the mean of the runners' pelvises, and the leader's x.</summary>
        public Vector3 PackCentre(out float leaderX)
        {
            leaderX = float.MinValue;
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (Runner r in _field)
            {
                Vector3 at = r.Position;
                sum += at; n++;
                leaderX = Mathf.Max(leaderX, at.x);
            }
            return n > 0 ? sum / n : transform.position;
        }

        /// <summary>How far the one in front has come, metres (0 on the marks).</summary>
        public double LeaderProgress
        {
            get
            {
                double best = 0.0;
                foreach (Runner r in _field) best = Math.Max(best, r.progress);
                return best;
            }
        }
    }
}
