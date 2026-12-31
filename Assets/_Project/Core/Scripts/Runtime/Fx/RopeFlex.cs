using System;
using UnityEngine;
using UnityEngine.Splines;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// The ropes, drawn as ropes: every one a tube that bows out where a body is against it, and shivers
    /// when it is let go.
    ///
    /// Since 2026-12-16 the simulation's ropes are bodies (Training/rig_to_mjcf.ring_xml): each a straight capsule on two
    /// springs, out of the ring and up or down, so they give, and part under a falling body. Where a rope body has gone
    /// the drawn rope goes too, all along it but at the posts it is tied to (<see cref="BodyGive"/>). The older drawing,
    /// for a ring whose ropes are fixed capsules (no rope bodies in the scene), follows: a body leaning on one sinks in
    /// by a few centimetres, more when it arrives at speed, and that sinking in is drawn as the rope giving. Each rope is a row of points between
    /// its two posts. Wherever MuJoCo has a boxer pressed into the ropes (<see cref="MjRing.RopeLoad"/>, every
    /// boxer in the ring), the ropes at that height are carried out round the place, further the harder it
    /// presses, so they wrap round whatever is leaning on them. The points are
    /// joined to their neighbours by tension and to their rest places by a spring, so the bow spreads along
    /// the rope, and when the body comes away the rope swings back through its line and settles. A body
    /// landing on the canvas gives every rope a kick.
    ///
    /// All sixteen ropes are one mesh and one draw call. A rope nobody is near and that has stopped moving
    /// costs nothing. <see cref="Strain"/> and <see cref="StrainAt"/> are how far out the most bowed rope is
    /// and where: the creak in <see cref="Audio.AudioDirector"/> follows them.
    ///
    /// Where a rope rests is its line between the posts with a little sag (<see cref="sag"/>, metres at the
    /// middle), or, given <see cref="restShape"/>, the spline of the same index in that container (Unity
    /// Splines: knots placed in the scene, so the droop and any kink at a post are authored there). The tube
    /// has UVs (round the rope, and along it in rope widths) and tangents, so a braided rope material with a
    /// normal map (M_Rope_Braided) lies on it.
    /// </summary>
    [DefaultExecutionOrder(250)]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class RopeFlex : MonoBehaviour
    {
        [Serializable]
        public struct Rope
        {
            public Vector3 a, b;        // the two ends, at the posts
            public Vector3 outward;     // unit, horizontal, away from the middle of the ring
        }

        public Rope[] ropes = new Rope[0];
        [Tooltip("Points along each rope, ends included.")]
        public int points = 15;
        public float radius = 0.022f;
        [Tooltip("How hard a rope pulls back to its line, and how hard each point pulls on its neighbours (1/s^2).")]
        public float stiffness = 260f, tension = 900f;
        [Tooltip("How quickly the swing dies down (1/s).")]
        public float damping = 5f;
        [Tooltip("Rope load (MjRing.RopeLoad, N) that bows the ropes furthest, and how far that is, metres.")]
        public float fullLoad = 1500f, maxBow = 0.12f;
        [Tooltip("Load under which nothing shows, N.")]
        public float minLoad = 25f;
        [Tooltip("How far along a rope, and above or below it, a body pressing on the ropes reaches, metres.")]
        public float reach = 0.3f, band = 0.32f;
        [Header("Mesh clearance")]
        [Tooltip("Extra clearance outside each boxer body part + rope radius so clothed meshes never clip the ropes, metres.")]
        public float bodyClearanceMargin = 0.03f;
        [Tooltip("Maximum outward wrap distance for mesh clearance, metres.")]
        public float maxClearanceBow = 0.55f;
        [Header("Rest shape")]
        [Tooltip("How far the middle of a rope hangs below its line between the posts, metres. Not used for a rope that has a spline.")]
        [SerializeField] float sag = 0.015f;
        [Tooltip("Optional: one spline per rope, same order as Ropes, giving where each rope rests (world space). Ropes past its count sag.")]
        [SerializeField] SplineContainer restShape;
        [Tooltip("How many times the braid repeats per half-circumference of rope length. 1 keeps the texels square.")]
        [SerializeField] float uvAlong = 1f;

        const int Sides = 12;        // round in a close-up (6 read as hexagons, 2026-10-31)
        const int Ring = Sides + 1;  // one more vertex a ring: the seam, where the texture wraps
        Mesh _mesh;
        Vector3[] _vertices, _normals, _rest;
        float[] _x, _v, _push;         // per point: how far out it is, how fast, how far out a body holds it
        bool[] _awake;
        bool _dirty = true;
        MjRing _ring;
        readonly MjBoxer[] _pair = new MjBoxer[2];
        // The rope bodies (2026-12-16), one per drawn rope (the nearest), where each rests, and how far it is from there now (local).
        Transform[] _body;
        Vector3[] _bodyRest, _give;
        bool _bodies;
        FighterSkin[] _skins;
        float _nextSkinScan;

        /// <summary>How far a drawn rope follows its rope body at a point u (0 to 1) along it: all of the way but near the posts.</summary>
        public static float BodyGive(float u) => Mathf.Min(1f, 4f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u)));

        /// <summary>How far out the most bowed rope is now, metres, and where that is.</summary>
        public float Strain { get; private set; }
        public Vector3 StrainAt { get; private set; }

        void Awake()
        {
            points = Mathf.Max(points, 33);
            int n = ropes.Length * points;
            _x = new float[n]; _v = new float[n]; _push = new float[n];
            _awake = new bool[ropes.Length];
            _rest = new Vector3[n];
            Rest();
            Build();
        }

        void Start() => FindBodies();

        /// <summary>The rope bodies as the scene has them before the physics moves anything: each drawn rope's nearest.</summary>
        void FindBodies()
        {
            _give = new Vector3[ropes.Length];
            var found = new System.Collections.Generic.List<Transform>();
            foreach (Mujoco.MjBody b in FindObjectsByType<Mujoco.MjBody>(FindObjectsInactive.Exclude))
            {
                if (!b.name.StartsWith("rope_")) continue;
                found.Add(b.transform);
                // Hide the rigid white MuJoCo collider capsules so only this unified dynamic RopeFlex mesh draws.
                foreach (Renderer mr in b.GetComponentsInChildren<Renderer>(true)) mr.enabled = false;
            }
            foreach (Mujoco.MjGeom g in FindObjectsByType<Mujoco.MjGeom>(FindObjectsInactive.Exclude))
            {
                if (!g.name.StartsWith("rope_")) continue;
                if (g.TryGetComponent<Renderer>(out Renderer mr)) mr.enabled = false;
            }
            if (found.Count == 0) return;
            _body = new Transform[ropes.Length];
            _bodyRest = new Vector3[ropes.Length];
            for (int r = 0; r < ropes.Length; r++)
            {
                Vector3 middle = transform.TransformPoint((ropes[r].a + ropes[r].b) * 0.5f);
                float best = 0.5f * 0.5f;
                foreach (Transform t in found)
                {
                    float d = (t.position - middle).sqrMagnitude;
                    if (d < best) { best = d; _body[r] = t; _bodyRest[r] = t.position; }
                }
                _bodies |= _body[r] != null;
            }
        }

        /// <summary>Where each rope body has gone since it rested, in this transform's space; true if any drawn rope must move.</summary>
        bool FollowBodies()
        {
            if (!_bodies) return false;
            bool moved = false;
            for (int r = 0; r < ropes.Length; r++)
            {
                if (_body[r] == null) continue;
                Vector3 give = transform.InverseTransformVector(_body[r].position - _bodyRest[r]);
                // Clamp physical rope body visual displacement so corner collisions never tear cables apart.
                give = Vector3.ClampMagnitude(give, 0.36f);
                if ((give - _give[r]).sqrMagnitude > 1e-8f) moved = true;
                _give[r] = give;
            }
            return moved;
        }

        void OnEnable()
        {
            SimBus.FloorImpact += OnFloor;
            SimBus.PhaseChanged += OnPhase;
        }

        void OnDisable()
        {
            SimBus.FloorImpact -= OnFloor;
            SimBus.PhaseChanged -= OnPhase;
        }

        void OnPhase(BoutPhase from, BoutPhase to)
        {
            if (to != BoutPhase.WalkOn && to != BoutPhase.Intro) return;
            ResetSprings();
        }

        public void ResetSprings()
        {
            if (_x != null) Array.Clear(_x, 0, _x.Length);
            if (_v != null) Array.Clear(_v, 0, _v.Length);
            if (_push != null) Array.Clear(_push, 0, _push.Length);
            if (_awake != null) Array.Clear(_awake, 0, _awake.Length);
            if (_give != null) Array.Clear(_give, 0, _give.Length);
            Strain = 0f;
            _dirty = true;
        }

        void OnFloor(Vector3 point, float impulse)
        {
            // The canvas is tied to the same posts: a body landing on it shakes every rope a little.
            float kick = Mathf.Clamp01(impulse / 120f) * 0.9f;
            for (int r = 0; r < ropes.Length; r++)
            {
                for (int i = 1; i < points - 1; i++)
                    _v[r * points + i] += kick * Mathf.Sin(Mathf.PI * i / (points - 1)) * (r % 2 == 0 ? 1f : -1f);
                _awake[r] = true;
            }
        }

        /// <summary>Where every point of every rope rests: its spline, or its line with the sag.</summary>
        void Rest()
        {
            int splines = restShape != null ? restShape.Splines.Count : 0;
            for (int r = 0; r < ropes.Length; r++)
                for (int i = 0; i < points; i++)
                {
                    float u = i / (float)(points - 1);
                    Vector3 at;
                    if (r < splines) at = transform.InverseTransformPoint(restShape.EvaluatePosition(r, u));
                    else at = Vector3.Lerp(ropes[r].a, ropes[r].b, u) + Vector3.down * (sag * 4f * u * (1f - u));
                    _rest[r * points + i] = at;
                }
        }

        void Build()
        {
            int rings = ropes.Length * points;
            _vertices = new Vector3[rings * Ring];
            _normals = new Vector3[rings * Ring];
            var uvs = new Vector2[rings * Ring];
            var tangents = new Vector4[rings * Ring];
            var triangles = new int[ropes.Length * (points - 1) * Sides * 6];
            int t = 0;
            for (int r = 0; r < ropes.Length; r++)
                for (int i = 0; i < points - 1; i++)
                    for (int s = 0; s < Sides; s++)
                    {
                        int a = (r * points + i) * Ring + s, b = a + 1;
                        int c = a + Ring, d = b + Ring;
                        triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                        triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
                    }
            // UVs and tangents are set once: u round the rope, v along it in half-circumferences (the braid
            // texture is twice as wide as it is tall), the tangent along the line between the posts.
            float half = Mathf.PI * Mathf.Max(1e-4f, radius);
            for (int r = 0; r < ropes.Length; r++)
            {
                Vector3 line = ropes[r].b - ropes[r].a;
                Vector3 along = line.normalized;
                float length = line.magnitude;
                for (int i = 0; i < points; i++)
                    for (int s = 0; s < Ring; s++)
                    {
                        int k = (r * points + i) * Ring + s;
                        uvs[k] = new Vector2(s / (float)Sides, length * i / (points - 1) / half * uvAlong);
                        tangents[k] = new Vector4(along.x, along.y, along.z, 1f);
                    }
            }
            _mesh = new Mesh { name = "Ropes" };
            _mesh.MarkDynamic();
            Shape();
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.uv = uvs;
            _mesh.tangents = tangents;
            _mesh.triangles = triangles;
            // Big enough for any bow a rope can take: the bounds are never recomputed.
            var bounds = new Bounds(ropes.Length > 0 ? ropes[0].a : Vector3.zero, Vector3.zero);
            foreach (Rope rope in ropes) { bounds.Encapsulate(rope.a); bounds.Encapsulate(rope.b); }
            bounds.Expand(2f);
            _mesh.bounds = bounds;
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        /// <summary>The tube's vertices from where the points are now.</summary>
        void Shape()
        {
            for (int r = 0; r < ropes.Length; r++)
            {
                Rope rope = ropes[r];
                Vector3 up = Vector3.up, side = rope.outward;
                for (int i = 0; i < points; i++)
                {
                    int p = r * points + i;
                    Vector3 centre = _rest[p] + rope.outward * _x[p];
                    if (_give != null && r < _give.Length) centre += _give[r] * BodyGive(i / (float)(points - 1));
                    for (int s = 0; s < Ring; s++)
                    {
                        float a = s * Mathf.PI * 2f / Sides;
                        Vector3 n = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                        _vertices[p * Ring + s] = centre + n * radius;
                        _normals[p * Ring + s] = n;
                    }
                }
            }
        }

        void LateUpdate()
        {
            if (ropes.Length == 0) return;
            if (_ring == null) _ring = FindAnyObjectByType<MjRing>();

            float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
            bool moved = _dirty;
            _dirty = false;
            moved |= FollowBodies();
            if (dt > 0f) moved |= Step(dt);
            if (!moved) return;
            Shape();
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
        }

        bool Step(float dt)
        {
            bool any = false;
            for (int i = 0; i < _push.Length; i++) _push[i] = 0f;
            float strain = 0f;
            // Every boxer the ring knows: the pair of a bout, or the eight of a free-for-all.
            MjBoxer[] boxers = null;
            // Rope bodies give for themselves (FollowBodies): no bow drawn from the load as well, or the rope would stand
            // off whatever is against it.
            if (_ring != null && _ring.Ready && !_bodies)
            {
                boxers = _ring.boxers;
                if (boxers == null || boxers.Length == 0) { _pair[0] = _ring.red; _pair[1] = _ring.blue; boxers = _pair; }
            }
            for (int r = 0; r < ropes.Length; r++)
            {
                Rope rope = ropes[r];
                Vector3 line = rope.b - rope.a;
                float length = line.magnitude;
                Vector3 along = line / Mathf.Max(1e-4f, length);
                int first = r * points;
                bool touched = false;

                // How far out each boxer against the ropes carries this one, at each point it covers.
                for (int k = 0; boxers != null && k < boxers.Length; k++)
                {
                    if (boxers[k] == null) continue;
                    float load = _ring.RopeLoad(boxers[k], out Vector3 at);
                    if (load < minLoad) continue;
                    Vector3 rel = at - rope.a;
                    float dy = rel.y, alongAt = Vector3.Dot(rel, along);
                    if (Mathf.Abs(dy) >= band || alongAt < -reach || alongAt > length + reach) continue;
                    if (Mathf.Abs(Vector3.Dot(rel, rope.outward)) > band) continue;      // another side of the ring
                    touched = true;
                    float depth = maxBow * Mathf.Sqrt(Mathf.Clamp01(load / fullLoad)) * (1f - (dy * dy) / (band * band));
                    for (int i = 1; i < points - 1; i++)
                    {
                        float d = alongAt - length * i / (points - 1);
                        if (Mathf.Abs(d) > reach) continue;
                        // Round, not flat: furthest out at the middle of what is pressing.
                        float push = depth * Mathf.Sqrt(1f - (d * d) / (reach * reach));
                        if (push > _push[first + i]) _push[first + i] = push;
                    }
                }

                if (ClearFighterBodies(r, first, along, rope.outward)) touched = true;

                if (!touched && !_awake[r]) continue;
                int subSteps = points > 20 ? 4 : 2;
                float h = dt / subSteps, energy = 0f;
                for (int sub = 0; sub < subSteps; sub++)
                    for (int i = 1; i < points - 1; i++)
                    {
                        int p = first + i;
                        float pull = -stiffness * _x[p] + tension * (_x[p - 1] + _x[p + 1] - 2f * _x[p]) - damping * _v[p];
                        _v[p] += pull * h;
                        _x[p] += _v[p] * h;
                        // Held out by whatever is against it.
                        if (_x[p] < _push[p]) { _x[p] = _push[p]; if (_v[p] < 0f) _v[p] = 0f; }
                        energy += Mathf.Abs(_x[p]) + Mathf.Abs(_v[p]) * 0.05f;
                        if (sub == subSteps - 1 && Mathf.Abs(_x[p]) > strain)
                        {
                            strain = Mathf.Abs(_x[p]);
                            StrainAt = _rest[p] + rope.outward * _x[p];
                        }
                    }
                _awake[r] = touched || energy > 0.002f;
                if (!_awake[r])
                    for (int i = 0; i < points; i++) { _x[first + i] = 0f; _v[first + i] = 0f; }
                any = true;
            }
            if (_bodies)
                for (int r = 0; r < ropes.Length; r++)
                    if (_give != null && r < _give.Length && _give[r].magnitude > strain)
                    {
                        strain = _give[r].magnitude;
                        StrainAt = (ropes[r].a + ropes[r].b) * 0.5f + _give[r];     // this transform's space, as Step has it
                    }
            Strain = strain;
            return any;
        }

        bool ClearFighterBodies(int r, int first, Vector3 alongLocal, Vector3 outLocal)
        {
            if (_skins == null || _skins.Length == 0 || Time.unscaledTime >= _nextSkinScan)
            {
                _skins = FindObjectsByType<FighterSkin>(FindObjectsInactive.Exclude);
                _nextSkinScan = Time.unscaledTime + 1f;
            }
            if (_skins == null || _skins.Length == 0) return false;

            Vector3 alongW = transform.TransformDirection(alongLocal).normalized;
            Vector3 outW = transform.TransformDirection(outLocal).normalized;
            Vector3 give = _give != null && r < _give.Length ? _give[r] : Vector3.zero;
            bool touched = false;

            for (int k = 0; k < _skins.Length; k++)
            {
                FighterSkin skin = _skins[k];
                if (skin == null || !skin.isActiveAndEnabled) continue;

                Vector3 pelvis = skin.PelvisPoint;
                Vector3 chest = skin.ChestPoint;
                Vector3 head = skin.HeadPoint;
                Vector3 upperChest = Vector3.Lerp(chest, head, 0.25f);

                for (int i = 1; i < points - 1; i++)
                {
                    int p = first + i;
                    Vector3 baseLocal = _rest[p] + give * BodyGive(i / (float)(points - 1));
                    Vector3 baseW = transform.TransformPoint(baseLocal);

                    float need = 0f;
                    need = Mathf.Max(need, PushOutCapsule(baseW, alongW, outW, pelvis, chest, 0.24f));
                    need = Mathf.Max(need, PushOutSphere(baseW, alongW, outW, upperChest, 0.25f));
                    need = Mathf.Max(need, PushOutSphere(baseW, alongW, outW, pelvis, 0.22f));
                    need = Mathf.Max(need, PushOutSphere(baseW, alongW, outW, head, 0.15f));

                    if (skin.parts != null)
                    {
                        for (int j = 3; j < skin.parts.Length; j++)
                        {
                            Transform bone = skin.parts[j].bone;
                            if (bone != null)
                                need = Mathf.Max(need, PushOutSphere(baseW, alongW, outW, bone.position, 0.13f));
                        }
                    }

                    if (need > _push[p])
                    {
                        _push[p] = need;
                        touched = true;
                    }
                }
            }
            return touched;
        }

        float PushOutCapsule(Vector3 baseW, Vector3 alongW, Vector3 outW, Vector3 a, Vector3 b, float partRadius)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 > 1e-6f ? Mathf.Clamp01(Vector3.Dot(baseW - a, ab) / len2) : 0f;
            return PushOutSphere(baseW, alongW, outW, a + ab * t, partRadius);
        }

        float PushOutSphere(Vector3 baseW, Vector3 alongW, Vector3 outW, Vector3 center, float partRadius)
        {
            Vector3 v = baseW - center;
            float dAlong = Vector3.Dot(v, alongW);
            float clearR = partRadius + radius + bodyClearanceMargin;
            if (Mathf.Abs(dAlong) >= clearR) return 0f;
            float dy = v.y;
            if (Mathf.Abs(dy) >= clearR) return 0f;
            float dPerp2 = dAlong * dAlong + dy * dy;
            if (dPerp2 >= clearR * clearR) return 0f;
            float dOut = Vector3.Dot(v, outW);
            if (dOut <= -0.45f) return 0f;
            float need = Mathf.Sqrt(clearR * clearR - dPerp2) - dOut;
            return need > 0f ? Mathf.Min(need, maxClearanceBow) : 0f;
        }

        /// <summary>How far out the middle of a rope is, metres. For tests and the debug readout.</summary>
        public float MaxBow
        {
            get
            {
                float most = 0f;
                for (int i = 0; i < _x.Length; i++) if (Mathf.Abs(_x[i]) > most) most = Mathf.Abs(_x[i]);
                return most;
            }
        }
    }
}
