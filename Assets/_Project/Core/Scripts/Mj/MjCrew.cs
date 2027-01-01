using System.Collections.Generic;
using Mujoco;
using UnityEngine;

namespace PoBox.Mj
{
    /// <summary>
    /// One of the ring's people who are not boxers (the referee, the card walker) on the MuJoCo plugin: a body of its
    /// own (Training/models/crew, tools/build_crew.py) with a footwork brain trained like a boxer's (train_box.py --stage
    /// footwork: stand, walk and turn on command), stepped here as <see cref="MjRing"/> steps a boxer: observe, infer and
    /// drive once a control step (four physics steps), its targets held in between, its stand-in brought up to date
    /// after. It is not in the fight: no punches are measured on it and it tires of nothing, but it is a body like any
    /// other: solid to the boxers, the floor, the posts and the ropes, always (2026-12-16, the owner: "no ghost"). What it is asked to do comes from the
    /// game (Fx/Referee, Fx/RingCardWalker): stand facing a point, turn to one, or walk ahead; and a joint or two set
    /// from outside the policy for a gesture (the referee's count).
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public unsafe class MjCrew : MonoBehaviour
    {
        public MjBoxer body;
        [Tooltip("Kept for old scenes: every crew body collides with the boxers now (2026-12-16, no ghosts).")]
        public bool collideWithBoxers;
        /// <summary>The crew's collision bit (MjRing's layers: boxers 1, the world 2, a boxer walking out 16).</summary>
        public const int Layer = 8;
        /// <summary>What a crew body meets: everything, the ropes included (the ropes meet crew by their own affinity).</summary>
        const int Meets = Layer | MjRing.LayerBoxer | MjRing.LayerWorld | MjRing.LayerLeaving;

        MujocoLib.mjModel_* _m;
        MujocoLib.mjData_* _d;
        int _sub, _decimation = 4;
        double _dt;
        bool _bound, _layered;
        int[] _geoms;
        readonly Dictionary<int, double> _override = new Dictionary<int, double>();

        public bool Ready => _bound;
        public int[] GeomIds => _geoms;

        /// <summary>Whether a boxer touches this body now, by the collision bits (always, since 2026-12-16; a test holds it).</summary>
        public bool TouchesBoxers
        {
            get
            {
                if (!_layered || _geoms == null || _m == null || _geoms.Length == 0) return false;
                foreach (int g in _geoms)
                    if ((_m->geom_conaffinity[g] & MjRing.LayerBoxer) == 0 && (_m->geom_contype[g] & MjRing.LayerBoxer) == 0) return false;
                return true;
            }
        }

        void Awake()
        {
            var scene = MjScene.Instance;
            scene.postInitEvent += OnModel;
            scene.preUpdateEvent += BeforePhysics;
            scene.postUpdateEvent += AfterPhysics;
        }

        void OnDestroy()
        {
            if (!MjScene.InstanceExists) return;
            var scene = MjScene.Instance;
            scene.postInitEvent -= OnModel;
            scene.preUpdateEvent -= BeforePhysics;
            scene.postUpdateEvent -= AfterPhysics;
        }

        void OnModel(object sender, MjStepArgs a)
        {
            _m = a.model; _d = a.data;
            _bound = false;
            if (_m == null || body == null || !body.isActiveAndEnabled) return;
            MjRing ring = FindAnyObjectByType<MjRing>();
            if (ring != null) body.ringCentre = ring.centre;
            body.Bind(_m, _d);
            _decimation = System.Math.Max(1, body.Config.control_decimation);
            _dt = _m->opt.timestep * _decimation;
            _sub = 0;
            _layered = false;
            var geoms = new List<int>();
            foreach (MjGeom g in body.GetComponentsInChildren<MjGeom>()) if (g.MujocoId >= 0) geoms.Add(g.MujocoId);
            _geoms = geoms.ToArray();
            body.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, body.transform.position.x, body.transform.position.z + 1.3);
            _bound = true;
        }

        /// <summary>
        /// Crew layers: every crew geom on its own bit (8), meeting every other bit; and in a scene without MjRing's layers
        /// (the floor still on the file's 1/1), the world geoms accept bit 8 as well.
        /// </summary>
        void SetLayers()
        {
            var mine = new HashSet<int>();
            if (_geoms != null) foreach (int g in _geoms) mine.Add(g);
            else foreach (MjGeom g in body.GetComponentsInChildren<MjGeom>()) if (g.MujocoId >= 0) mine.Add(g.MujocoId);
            for (int g = 0; g < (int)_m->ngeom; g++)
            {
                if (mine.Contains(g)) { _m->geom_contype[g] = Layer; _m->geom_conaffinity[g] = Meets; }
                else if ((_m->geom_contype[g] & 3) == 3) _m->geom_conaffinity[g] |= Layer;
            }
            MjLayers.SyncBodies(_m);
            _layered = true;
        }

        // Pinned (PinPose): put back in a pose on a spot every step, its brain not run, as the ring holds a boxer.
        bool _pinned;
        double _pinX, _pinY, _pinYaw;
        double[] _pinJoints;

        /// <summary>
        /// Held in a pose (MjBoxer.Pose) on a spot (Unity floor point), facing a way, every step until <see cref="Unpin"/>,
        /// or Place: the referee raising the winner's hand, which his walking brain cannot balance (2026-11-16).
        /// </summary>
        public void PinPose(Vector3 floorPoint, Vector3 facing, double[] joints)
        {
            if (!_bound) return;
            _pinned = true;
            _pinX = floorPoint.x; _pinY = floorPoint.z; _pinYaw = System.Math.Atan2(facing.z, facing.x); _pinJoints = joints;
            body.ResetToPose(_pinX, _pinY, _pinYaw, _pinJoints);
            MjScene.Instance.SyncUnityToMjState();
        }

        public void Unpin() => _pinned = false;
        public bool Pinned => _pinned;

        void BeforePhysics(object sender, MjStepArgs a)
        {
            if (!_bound) return;
            if (!_layered) SetLayers();
            if (_pinned) { body.ResetToPose(_pinX, _pinY, _pinYaw, _pinJoints); return; }
            if (_sub == 0)
            {
                body.Observe();
                body.Infer();
                body.Drive();
            }
            else body.HoldTargets();
            foreach (var kv in _override) body.SetTarget(kv.Key, kv.Value);
        }

        void AfterPhysics(object sender, MjStepArgs a)
        {
            if (!_bound) return;
            _sub = (_sub + 1) % _decimation;
            if (_sub == 0) body.AfterStep(_dt);
        }

        // ---------------------------------------------------------------- getting up

        Unity.InferenceEngine.ModelAsset _walking;
        float _upFor;
        /// <summary>On the get-up brain: knocked down (solid among the boxers since 2026-12-16) and standing himself up.</summary>
        public bool Rising { get; private set; }
        /// <summary>His body is down: the pelvis under 60% of standing height, or the trunk tipped past 66 degrees (MjBoxer.Fallen).</summary>
        public bool Down => _bound && body.Fallen;

        /// <summary>
        /// Down, he gets up on his get-up brain (MjBoxer.getUpPolicy, trained as the boxers' are: Training/train_getup.py,
        /// beside a solid boxer and against real ropes), facing a point (Unity) the while; once he has stood steady for
        /// a second and a half his walking brain has him again, standing. False if he has no get-up brain, or is up.
        /// Call it every frame while he is down or <see cref="Rising"/>.
        /// </summary>
        public bool GetUp(Vector3 face)
        {
            if (!_bound || body.getUpPolicy == null) return false;
            if (!Rising)
            {
                if (!body.Fallen) return false;
                _walking = body.policy;
                _upFor = 0f;
                Rising = true;
                _pinned = false;
                body.SetPolicy(body.getUpPolicy);
                body.SetSpeedShare(body.Config.getup_speed_share);
                body.SetEpisodeAt(MjBoxer.GetUp, 0, 0, 0, face.x, face.z);
                return true;
            }
            body.Opp[0] = face.x;
            body.Opp[1] = face.z;
            bool standing = body.PelvisHeight > body.Config.stand_height * 0.88 && body.Upright > 0.85;
            _upFor = standing ? _upFor + Time.fixedDeltaTime : 0f;
            if (_upFor < 1.5f) return true;
            Rising = false;
            if (_walking != null) body.SetPolicy(_walking);
            body.SetSpeedShare(1.0);
            body.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, face.x, face.z);
            return false;
        }

        // ---------------------------------------------------------------- what the game asks

        /// <summary>Standing, facing a point on the floor (Unity): the footwork brain's stand episode, the point its stand-in.</summary>
        public void Stand(Vector3 face) => Ask(MjBoxer.Stand, 0, face);
        /// <summary>Turning on the spot to face a point (Unity).</summary>
        public void Turn(Vector3 face) => Ask(MjBoxer.Turn, 0, face);
        /// <summary>Walking straight ahead at this speed, m/s (0.3 to 1.0, what it was taught).</summary>
        public void Walk(double speed) => Ask(MjBoxer.Walk, speed, Vector3.zero);

        public int Kind => body != null ? body.Kind : MjBoxer.Stand;

        void Ask(int kind, double speed, Vector3 face)
        {
            if (!_bound) return;
            if (kind == body.Kind && kind != MjBoxer.Walk)
            {
                // The same episode: only its stand-in moves, without a jump in its speed.
                body.Opp[0] = face.x;
                body.Opp[1] = face.z;
                return;
            }
            if (kind == body.Kind && kind == MjBoxer.Walk && body.Cmd[0] == speed) return;
            body.SetEpisodeAt(kind, speed, 0, 0, face.x, face.z);
        }

        /// <summary>
        /// Goes to a spot on the floor (Unity) and stands there facing a point. Each change of episode is one the brain met in
        /// training, from standing: it turns to the spot, walks while the spot stays ahead, and stops (stands) before it turns
        /// again; a walk is never turned out of mid-stride (seen 2026-11-03: the referee fell every time it was). True once there.
        /// </summary>
        public bool GoTo(Vector3 spot, Vector3 face, double speed, float near = 0.35f, float settleDelay = 0.9f, float stopAngle = 0.85f)
        {
            Vector3 to = spot - Position;
            to.y = 0f;
            float dist = to.magnitude;
            float off = Mathf.Abs(Vector3.SignedAngle(Forward, to, Vector3.up)) * Mathf.Deg2Rad;
            bool balanced = body == null || (body.Upright > 0.90 && body.PelvisHeight > body.Config.stand_height * 0.86);
            switch (Kind)
            {
                case MjBoxer.Walk:
                    // Arrived, target drifted aside, or balance wobbled: plant feet cleanly before any new turn.
                    if (!balanced || dist < near || off > stopAngle) { Stand(Ahead(face)); _stoppedAt = SimClock.Now; }
                    return false;
                case MjBoxer.Turn:
                    if (!balanced) { Stand(Ahead(face)); _stoppedAt = SimClock.Now; return false; }
                    if (dist < near * 2f) { Stand(Ahead(face)); return true; }
                    if (off < 0.25f) Walk(speed);
                    else Turn(spot);
                    return false;
                default:
                    // Standing: wait until upright and settled from any prior walk before turning.
                    if (dist < near * 2f) { Stand(Ahead(face)); return true; }
                    if (balanced && SimClock.Since(_stoppedAt) > settleDelay) Turn(spot);
                    return false;
            }
        }

        float _stoppedAt = -9f;

        /// <summary>A point to face put a step and a half off, as the stand-in stood in training (one too close turns it on itself).</summary>
        Vector3 Ahead(Vector3 face)
        {
            Vector3 d = face - Position;
            d.y = 0f;
            return Position + (d.sqrMagnitude > 1e-4f ? d.normalized : Forward) * 1.5f;
        }

        /// <summary>Stood on a spot (Unity), facing a way, nothing moving: as the bout places a boxer.</summary>
        public void Place(Vector3 floorPoint, Vector3 facing)
        {
            if (!_bound) return;
            _pinned = false;
            body.ResetToGuard(floorPoint.x, floorPoint.z, System.Math.Atan2(facing.z, facing.x));
            body.SetEpisodeAt(MjBoxer.Stand, 0, 0, 0, floorPoint.x + facing.x, floorPoint.z + facing.z);
            MjScene.Instance.SyncUnityToMjState();
        }

        /// <summary>A joint (by the trainer's name, "shoulder_x_r") held at a target from outside the brain; NaN gives it back.</summary>
        public void Hold(string joint, double target)
        {
            if (body == null || body.Config == null) return;
            int i = System.Array.IndexOf(body.Config.joint_order, joint);
            if (i < 0) return;
            if (double.IsNaN(target)) _override.Remove(i);
            else _override[i] = target;
        }

        public void ReleaseAll() => _override.Clear();

        /// <summary>Resets stepping phase, gesture overrides, and observation-lag RNG for a deterministic match start.</summary>
        public void ResetForMatch(int seed)
        {
            _sub = 0;
            _stoppedAt = -9f;
            _pinned = false;
            _override.Clear();
            if (body != null) body.SeedRandom(seed);
        }

        /// <summary>Where it stands (its pelvis on the floor, Unity) and which way it faces.</summary>
        public Vector3 Position
        {
            get
            {
                Transform p = body != null ? body.transform.Find(body.prefix + "pelvis") : null;
                Vector3 at = p != null ? p.position : transform.position;
                at.y = 0f;
                return at;
            }
        }

        public Vector3 Forward => body != null && _bound ? body.Forward : transform.forward;
    }
}
