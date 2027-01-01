using UnityEngine;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// The third man in the ring: a body on the MuJoCo plugin with a footwork brain of his own (<see cref="MjCrew"/>,
    /// Training/models/crew/referee, trained to stand, walk and turn on command as the boxers' footwork was). This part
    /// decides where he goes; his brain walks him there. He physically collides with active boxers and actively keeps
    /// clear of the boxing action in open ring space without crossing between the fighters or trapping himself on the
    /// ropes. Over a boxer on the canvas he steps clear to count, his right arm coming down with every number. At the
    /// result he goes to the winner's left, shoulder to shoulder, both facing the camera the result came up on, and raises
    /// his right arm with the winner's left (MjBrain.HandRaisedByReferee): the winner's hand raised.
    /// Clinches (2026-12-09): two boxers chest to chest for clinchAfter seconds, he steps in beside them, calls the break
    /// and parts them with a steady push on both trunks (MjRing.Part) until they stand apart. He is solid to them always
    /// (2026-12-16, the owner: "no ghost") and NEVER teleports mid-bout: if knocked down, he stays on the canvas trying
    /// to get back up physically until he stands up on his own or falls out of the ring.
    /// </summary>
    public class Referee : MonoBehaviour
    {
        public MjCrew crew;
        [Tooltip("Preferred metres off the line between the boxers while they box.")]
        public float offLine = 2.45f;
        [Tooltip("Target minimum clearance from either boxer, metres; inside this he actively backs away.")]
        public float keepClear = 2.65f;
        [Tooltip("Walking speed, m/s (slower pace stays balanced without tripping during tight turns).")]
        public float speed = 0.42f;
        [Tooltip("His spot is moved only when the fight has moved it this far, metres: a brain asked somewhere new every frame never settles.")]
        public float settle = 0.95f;
        [Tooltip("At the result: metres from the winner's pelvis to his, at the winner's left, shoulder to shoulder.")]
        public float besideWinner = 0.62f;
        [Tooltip("At the result: this near his spot, metres, he has arrived and raises the winner's hand.")]
        public float arrived = 0.45f;
        [Tooltip("Deprecated: kept for serialized prefab compatibility; referee never pins or teleports.")]
        public float pinWithin = 1.0f;
        [Tooltip("Deprecated: kept for serialized prefab compatibility; referee walks physically to the winner.")]
        public float raiseAfter = 6f;
        bool _raising;

        [Header("Clinches and clearance (2026-12-09)")]
        [Tooltip("Pelvises closer than this, metres, is a clinch (as Commentary.clinchRange).")]
        public float clinchRange = 0.55f;
        [Tooltip("Seconds of clinch before he steps in to break it.")]
        public float clinchAfter = 2.0f;
        [Tooltip("Longest he takes to step in, seconds; then he breaks them from where he is.")]
        public float stepInFor = 1.6f;
        [Tooltip("Push on each boxer's trunk while parting them, newtons.")]
        public float breakForce = 260f;
        [Tooltip("Longest the push lasts, seconds; it stops sooner once they stand breakApart metres apart.")]
        public float breakSeconds = 1.0f;
        [Tooltip("Pelvises this far apart, metres, and the break is done.")]
        public float breakApart = 0.95f;
        float _clinchFor, _stepInAt = -1f, _breakUntil = -1f, _lastTick = -1f;

        /// <summary>True from stepping in until the boxers stand apart.</summary>
        public bool Breaking => _stepInAt >= 0f || _breakUntil >= 0f;
        /// <summary>Clinches he has broken this bout.</summary>
        public int ClinchesBroken { get; private set; }

        int _lastCount = -1;
        float _countAt;
        bool _placed;
        bool _announcedRingOut;
        Vector3 _goal;
        bool _hasVel;
        Vector3 _prevR, _prevB, _velR, _velB;
        readonly Vector3[] _candidates = new Vector3[20];

        void Awake()
        {
            if (crew != null) crew.collideWithBoxers = true;
        }

        /// <summary>Clears cached movement/placement state so a restarted seeded bout places the referee identically.</summary>
        public void ResetForMatch()
        {
            _placed = false;
            _announcedRingOut = false;
            _hasVel = false;
            _velR = Vector3.zero;
            _velB = Vector3.zero;
            _lastCount = -1;
            _countAt = 0f;
            _raising = false;
            StopClinchBreak(Bout.Instance);
            ClinchesBroken = 0;
            if (crew != null) { crew.Unpin(); crew.ReleaseAll(); }
        }

        void OnDisable()
        {
            StopParting(Bout.Instance);
        }

        void FixedUpdate()
        {
            Bout bout = Bout.Instance;
            if (crew == null) return;
            crew.collideWithBoxers = true;
            if (!crew.Ready || bout == null || bout.red == null || bout.blue == null || bout.red.ring == null) return;
            Vector2 c = bout.red.ring.centre;
            // Well inside the ropes: his brain learned to walk on an open floor.
            float half = Mathf.Max(1.0f, bout.red.ring.ringHalf - 0.70f);
            Vector3 centre = new Vector3(c.x, 0f, c.y);
            Vector3 r = Flat(bout.red.pelvis.transform.position), b = Flat(bout.blue.pelvis.transform.position);
            TrackBoxerVelocities(r, b);
            Vector3 neutral = SafestNeutral(centre, half, r, b);
            if (!_placed) { crew.Place(neutral, centre - neutral); _placed = true; _goal = neutral; }

            Vector3 me = Flat(crew.Position);
            Transform refPelvis = crew.body != null ? crew.body.transform.Find(crew.body.prefix + "pelvis") : null;
            float ringLimit = bout.red.ring.ringHalf + bout.ringOutMargin;
            bool outOfRing = Mathf.Abs(me.x - centre.x) > ringLimit || Mathf.Abs(me.z - centre.z) > ringLimit
                || (refPelvis != null && refPelvis.position.y < -0.25f);
            if (outOfRing)
            {
                // Fell out of the ring: never teleport him back in; leave him where physics put him.
                StopClinchBreak(bout);
                _raising = false;
                if (crew.Pinned) crew.Unpin();
                crew.ReleaseAll();
                if (!_announcedRingOut)
                {
                    _announcedRingOut = true;
                    SimBus.Say("The referee has fallen out of the ring!", 2);
                }
                if (crew.Rising || crew.Down) crew.GetUp(centre);
                else crew.Stand(centre);
                return;
            }

            // Knocked down (solid among the boxers): NEVER teleport. Stay on the canvas while his get-up or standing
            // policy works physically until he stands up on his own or falls out of the ring.
            bool fallen = crew.Rising || crew.Down || (refPelvis != null && refPelvis.position.y < 0.62f);
            if (fallen)
            {
                StopClinchBreak(bout);
                _raising = false;
                if (crew.Pinned) crew.Unpin();
                crew.ReleaseAll();
                if (!crew.GetUp(centre)) crew.Stand(centre);
                return;
            }

            Vector3 pr = ClampRing(r + _velR * 0.45f, centre, half + 0.35f);
            Vector3 pb = ClampRing(b + _velB * 0.45f, centre, half + 0.35f);
            Vector3 target, look;
            switch (bout.Phase)
            {
                case BoutPhase.Count when bout.Downed != null:
                {
                    // Close enough to count while keeping clear of both the standing boxer and the downed boxer's un-ghost space.
                    Vector3 down = Flat(bout.Downed.pelvis.transform.position);
                    Vector3 standing = bout.Downed == bout.red ? b : r;
                    target = PickCountSpot(down, standing, centre, half);
                    look = down;
                    break;
                }
                case BoutPhase.RoundBreak:
                case BoutPhase.WalkOn:
                    target = neutral;
                    look = centre;
                    break;
                case BoutPhase.Results when bout.Winner != null && bout.Winner.TryGetComponent(out MjBrain leaving) && leaving.LeftRing:
                    // The boxers are walking back to the dressing room: the hand is let go and he steps back to a neutral spot.
                    _raising = false;
                    if (crew.Pinned) crew.Unpin();
                    target = neutral;
                    look = centre;
                    break;
                case BoutPhase.Results when bout.Winner != null:
                {
                    // At the winner's left (Cross(forward, up) is its left), facing the way it faces.
                    Vector3 win = Flat(bout.Winner.pelvis.transform.position);
                    MjBrain wb = bout.Winner.GetComponent<MjBrain>();
                    Vector3 face = wb != null ? wb.ResultFacing : Vector3.zero;
                    if (face.sqrMagnitude < 0.01f) face = Camera.main != null ? Flat(Camera.main.transform.position) - win : centre - win;
                    face.y = 0f;
                    face = face.sqrMagnitude > 0.01f ? face.normalized : Vector3.forward;
                    Vector3 left = Vector3.Cross(face, Vector3.up);
                    target = ClampRing(win + left * besideWinner, centre, half + 0.3f);
                    look = me + face * 3f;
                    // Shoulder to shoulder: walk physically beside the winner and raise his hand (never teleport/PinPose).
                    float away = FlatDist(me, target);
                    _raising = _raising || away < arrived;
                    if (_raising && wb != null) wb.HandRaisedByReferee();
                    break;
                }
                default:
                {
                    if (bout.Phase == BoutPhase.Fight && Clinch(bout, r, b, me, centre, half, out target)) { look = (r + b) * 0.5f; break; }
                    target = PickOpenSpot(me, r, b, pr, pb, centre, half);
                    look = (r + b) * 0.5f;
                    break;
                }
            }
            if (bout.Phase != BoutPhase.Fight && (_breakUntil >= 0f || _stepInAt >= 0f)) StopClinchBreak(bout);
            float nearestNow = Mathf.Min(FlatDist(me, r), FlatDist(me, b));
            bool crowded = bout.Phase == BoutPhase.Fight && nearestNow < 1.85f && !Breaking;
            // Debounce goal updates and keep calm settle delays so the referee never spins out of mid-stride and trips.
            float goalThreshold = crowded ? Mathf.Min(settle, 0.55f) : settle;
            if (Breaking || bout.Phase == BoutPhase.Results || FlatDist(target, _goal) > goalThreshold) _goal = target;
            double moveSpeed = System.Math.Min(crowded ? System.Math.Max(speed, 0.52) : speed, 0.58);
            crew.GoTo(_goal, look, moveSpeed, crowded ? 0.35f : 0.42f, crowded ? 0.45f : 0.70f, 0.75f);
            Gesture(bout);
        }

        /// <summary>
        /// A clinch: timed while the pelvises stay within clinchRange; past clinchAfter he steps in beside the pair, then
        /// parts them (MjRing.Part) until they stand breakApart apart or breakSeconds pass. True while he is busy with it,
        /// with where he should stand.
        /// </summary>
        bool Clinch(Bout bout, Vector3 r, Vector3 b, Vector3 me, Vector3 centre, float half, out Vector3 target)
        {
            float now = Mj.SimClock.Now, dt = _lastTick < 0f ? 0f : Mathf.Max(0f, now - _lastTick);
            _lastTick = now;
            float gap = FlatDist(r, b);
            Vector3 line = b - r;
            line.y = 0f;
            Vector3 dir = line.sqrMagnitude > 1e-4f ? line.normalized : Vector3.right;
            Vector3 perp = Vector3.Cross(Vector3.up, dir), mid = (r + b) * 0.5f;
            Vector3 sideA = ClampRing(mid + perp * 0.9f, centre, half + 0.3f), sideB = ClampRing(mid - perp * 0.9f, centre, half + 0.3f);
            target = FlatDist(me, sideA) <= FlatDist(me, sideB) ? sideA : sideB;
            if (_breakUntil >= 0f)
            {
                bool done = now >= _breakUntil || gap >= breakApart || bout.red.IsDown || bout.blue.IsDown;
                if (!done)
                {
                    bout.red.ring.Part(bout.red.boxer, -dir * breakForce);
                    bout.red.ring.Part(bout.blue.boxer, dir * breakForce);
                    return true;
                }
                StopParting(bout);
                _breakUntil = -1f;
                _clinchFor = 0f;
                return false;
            }
            bool close = gap < clinchRange && !bout.red.IsDown && !bout.blue.IsDown;
            _clinchFor = close ? _clinchFor + dt : Mathf.Max(0f, _clinchFor - 3f * dt);
            if (_clinchFor < clinchAfter) { _stepInAt = -1f; return false; }
            if (_stepInAt < 0f) { _stepInAt = now; SimBus.Say("The referee steps in to break the clinch", 1); }
            if (FlatDist(me, target) < 0.5f || now - _stepInAt > stepInFor)
            {
                _stepInAt = -1f;
                _breakUntil = now + breakSeconds;
                ClinchesBroken++;
                SimBus.Say("Break!", 1);
            }
            return true;
        }

        void StopClinchBreak(Bout bout)
        {
            StopParting(bout);
            _stepInAt = -1f;
            _breakUntil = -1f;
            _clinchFor = 0f;
            _lastTick = -1f;
        }

        void StopParting(Bout bout)
        {
            if (bout == null || bout.red == null || bout.blue == null || bout.red.ring == null) return;
            bout.red.ring.Part(bout.red.boxer, Vector3.zero);
            bout.red.ring.Part(bout.blue.boxer, Vector3.zero);
        }

        /// <summary>The right arm, over the brain: the count's stroke, the winner's arm up, or given back.</summary>
        void Gesture(Bout bout)
        {
            if (bout.Phase == BoutPhase.Count && bout.Downed != null)
            {
                // Swung forward and up between numbers, down hard on each.
                if (bout.Count != _lastCount) { _lastCount = bout.Count; _countAt = Mj.SimClock.Now; }
                float since = Mj.SimClock.Since(_countAt);
                float up = since < 0.18f ? Mathf.Lerp(1.7f, 0.5f, since / 0.18f) : Mathf.Lerp(0.5f, 1.7f, Mathf.Clamp01((since - 0.18f) / 0.5f));
                crew.Hold("shoulder_z_r", up);
                crew.Hold("elbow_r", 0.3);
                return;
            }
            _lastCount = -1;
            if (bout.Phase != BoutPhase.Results) { _raising = false; if (crew.Pinned) crew.Unpin(); }
            if (bout.Phase == BoutPhase.Results && bout.Winner != null && _raising)
            {
                // Up beside the winner, holding the winner's raised hand: overhead and in towards it. Found on the
                // referee's body in MuJoCo (2026-11-16): the glove 1.74 m up, 0.35 m to his right (the winner's side),
                // 0.15 m forward; the drives hold it there (1.80 m with the boxers' victory angles, but straight up).
                crew.Hold("shoulder_x_r", 1.98);
                crew.Hold("shoulder_z_r", 1.92);
                crew.Hold("elbow_r", 1.61);
                return;
            }
            crew.ReleaseAll();
        }

        static Vector3 Flat(Vector3 p) => new Vector3(p.x, 0f, p.z);
        static float FlatDist(Vector3 a, Vector3 b) { float dx = a.x - b.x, dz = a.z - b.z; return Mathf.Sqrt(dx * dx + dz * dz); }

        static Vector3 ClampRing(Vector3 p, Vector3 centre, float half) =>
            new Vector3(Mathf.Clamp(p.x, centre.x - half, centre.x + half), 0f, Mathf.Clamp(p.z, centre.z - half, centre.z + half));

        void TrackBoxerVelocities(Vector3 r, Vector3 b)
        {
            float dt = Time.fixedDeltaTime;
            if (_hasVel && dt > 1e-4f)
            {
                Vector3 rawR = Vector3.ClampMagnitude((r - _prevR) / dt, 2.5f);
                Vector3 rawB = Vector3.ClampMagnitude((b - _prevB) / dt, 2.5f);
                _velR = Vector3.Lerp(_velR, rawR, 0.25f);
                _velB = Vector3.Lerp(_velB, rawB, 0.25f);
            }
            _prevR = r;
            _prevB = b;
            _hasVel = true;
        }

        /// <summary>Picks whichever neutral corner keeps him farthest from both boxers, breaking ties by proximity.</summary>
        Vector3 SafestNeutral(Vector3 centre, float half, Vector3 r, Vector3 b)
        {
            Vector3 c0 = centre + new Vector3(half, 0f, -half) * 0.92f;
            Vector3 c1 = centre + new Vector3(-half, 0f, half) * 0.92f;
            float d0 = Mathf.Min(FlatDist(c0, r), FlatDist(c0, b));
            float d1 = Mathf.Min(FlatDist(c1, r), FlatDist(c1, b));
            if (Mathf.Abs(d0 - d1) > 0.35f) return d0 > d1 ? c0 : c1;
            Vector3 at = Flat(crew.Position);
            return FlatDist(at, c0) <= FlatDist(at, c1) ? c0 : c1;
        }

        Vector3 PickCountSpot(Vector3 down, Vector3 standing, Vector3 centre, float half)
        {
            Vector3 dir = standing - down;
            Vector3 perp = Vector3.Cross(Vector3.up, dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.right);
            Vector3 a = ClampRing(down + perp * 1.45f, centre, half);
            Vector3 bSpot = ClampRing(down - perp * 1.45f, centre, half);
            return FlatDist(a, standing) >= FlatDist(bSpot, standing) ? a : bSpot;
        }

        /// <summary>
        /// Evaluates open spots around the ring and selects one well outside punch range while never cutting between
        /// the boxers to switch sides.
        /// </summary>
        Vector3 PickOpenSpot(Vector3 me, Vector3 r, Vector3 b, Vector3 pr, Vector3 pb, Vector3 centre, float half)
        {
            Vector3 mid = (r + b) * 0.5f, line = b - r;
            Vector3 perp = Vector3.Cross(Vector3.up, line.sqrMagnitude > 0.01f ? line.normalized : Vector3.right);
            Vector3 nearBoxer = FlatDist(me, r) <= FlatDist(me, b) ? r : b;
            Vector3 away = me - nearBoxer;
            away = away.sqrMagnitude > 0.01f ? away.normalized : perp;

            int k = 0;
            _candidates[k++] = mid + perp * offLine;
            _candidates[k++] = mid - perp * offLine;
            _candidates[k++] = mid + perp * (offLine + 0.65f);
            _candidates[k++] = mid - perp * (offLine + 0.65f);
            _candidates[k++] = me + away * 1.45f;
            _candidates[k++] = me + Quaternion.Euler(0f, 42f, 0f) * away * 1.45f;
            _candidates[k++] = me + Quaternion.Euler(0f, -42f, 0f) * away * 1.45f;
            float corner = half * 0.92f, quad = half * 0.55f, side = half * 0.90f;
            _candidates[k++] = centre + new Vector3(corner, 0f, corner);
            _candidates[k++] = centre + new Vector3(corner, 0f, -corner);
            _candidates[k++] = centre + new Vector3(-corner, 0f, corner);
            _candidates[k++] = centre + new Vector3(-corner, 0f, -corner);
            _candidates[k++] = centre + new Vector3(side, 0f, 0f);
            _candidates[k++] = centre + new Vector3(-side, 0f, 0f);
            _candidates[k++] = centre + new Vector3(0f, 0f, side);
            _candidates[k++] = centre + new Vector3(0f, 0f, -side);
            _candidates[k++] = centre + new Vector3(quad, 0f, quad);
            _candidates[k++] = centre + new Vector3(-quad, 0f, -quad);
            _candidates[k++] = me;
            _candidates[k++] = _goal;

            Vector3 camFlat = Camera.main != null ? Flat(Camera.main.transform.position) : mid + Vector3.back * 6f;
            Vector3 camDelta = camFlat - mid;
            Vector3 camDir = camDelta.sqrMagnitude > 0.01f ? camDelta.normalized : Vector3.back;
            Vector3 best = ClampRing(_candidates[0], centre, half);
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < k; i++)
            {
                Vector3 c = ClampRing(_candidates[i], centre, half);
                float dNow = Mathf.Min(FlatDist(c, r), FlatDist(c, b));
                float dPred = Mathf.Min(FlatDist(c, pr), FlatDist(c, pb));
                float score = dNow < keepClear ? -(keepClear - dNow) * 14f : Mathf.Min(dNow, 3.0f) * 2.0f;
                score += dPred < keepClear ? -(keepClear - dPred) * 8f : Mathf.Min(dPred, 3.0f) * 0.9f;

                float segDist = Mathf.Sqrt(PointSegDistSqXZ(c, r, b));
                score += Mathf.Min(segDist, 2.2f) * 1.1f;
                if (segDist < 1.1f) score -= (1.1f - segDist) * 5.0f;

                float pathClear = Mathf.Min(Mathf.Sqrt(PointSegDistSqXZ(r, me, c)), Mathf.Sqrt(PointSegDistSqXZ(b, me, c)));
                if (pathClear < 1.35f) score -= (1.35f - pathClear) * 8.0f;
                if (SegmentsCrossXZ(me, c, r, b)) score -= 12.0f;

                Vector3 fromMid = c - mid;
                if (fromMid.sqrMagnitude > 0.01f) score += 1.15f * Vector3.Dot(fromMid.normalized, -camDir);
                if (Vector3.Dot(fromMid, camDir) > 0f)
                {
                    float camSeg = Mathf.Sqrt(PointSegDistSqXZ(c, camFlat, mid));
                    if (camSeg < 1.6f) score -= (1.6f - camSeg) * 7.5f;
                }
                if (SegmentsCrossXZ(me, c, camFlat, mid)) score -= 3.5f;
                score -= 0.35f * FlatDist(me, c);
                if (FlatDist(c, _goal) < 0.35f) score += 0.70f;

                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        static float PointSegDistSqXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            float abx = b.x - a.x, abz = b.z - a.z;
            float lenSq = abx * abx + abz * abz;
            if (lenSq < 1e-6f) { float dx = p.x - a.x, dz = p.z - a.z; return dx * dx + dz * dz; }
            float t = Mathf.Clamp01(((p.x - a.x) * abx + (p.z - a.z) * abz) / lenSq);
            float cx = a.x + abx * t - p.x, cz = a.z + abz * t - p.z;
            return cx * cx + cz * cz;
        }

        static bool SegmentsCrossXZ(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            float d1 = CrossXZ(c, d, a), d2 = CrossXZ(c, d, b);
            float d3 = CrossXZ(a, b, c), d4 = CrossXZ(a, b, d);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        static float CrossXZ(Vector3 o, Vector3 p, Vector3 q) => (p.x - o.x) * (q.z - o.z) - (p.z - o.z) * (q.x - o.x);
    }
}
