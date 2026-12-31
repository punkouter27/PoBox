using System;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Real-time Verlet hair strand renderer and head-jolt inertial flow driver for PoBox fighters
    /// (zero PhysX, WebGL2 / Android / Desktop safe).
    ///
    /// Runs at <c>DefaultExecutionOrder(215)</c>—immediately after <see cref="FighterSkin"/> applies its
    /// punch head-snap rotation to the neck bone—so hair inherits both MuJoCo head acceleration and
    /// visual head-snap whiplash. Renders all strands in a single dynamic batched mesh using the
    /// anisotropic Kajiya-Kay <c>PoBox/URP/BoxerHair</c> shader, and also upgrades any existing sculpted
    /// hair submesh (e.g. <c>avaturn_hair_0</c>) with matching head-jolt vertex inertia.
    /// </summary>
    [DefaultExecutionOrder(215)]
    public class BoxerHairRenderer : MonoBehaviour
    {
        public struct HairProfile
        {
            public bool hasHair;
            public int strandCount;
            public float lengthMeters;
            public float ribbonWidth;
            public float stiffness;
            public float inertiaGain;
            public float drag;
            public float crownBiasBack; // 0 = full crown, >0 focuses strands toward back/ponytail
            public Color rootColor;
            public Color tipColor;
            public Color sheenColor;
        }

        const int NodesPerStrand = 6;
        const int ConstraintIterations = 3;

        static readonly int HairRootWsId = Shader.PropertyToID("_HairRootWS");
        static readonly int HairLagWsId = Shader.PropertyToID("_HairLagWS");
        static readonly int HairWindWsId = Shader.PropertyToID("_HairWindWS");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int TipColorId = Shader.PropertyToID("_TipColor");
        static readonly int SpecColor2Id = Shader.PropertyToID("_SpecColor2");
        static readonly int IsDynamicRibbonId = Shader.PropertyToID("_IsDynamicRibbon");

        public Fighter fighter;
        public FighterSkin skin;

        HairProfile _profile;
        Transform _headBone;
        GameObject _ribbonHost;
        Mesh _mesh;
        MeshFilter _meshFilter;
        MeshRenderer _meshRenderer;
        Material _ribbonMat;
        MaterialPropertyBlock _mpb;

        // Existing sculpted hair renderers upgraded to PoBox/URP/BoxerHair for vertex head-jolt flow.
        Renderer[] _sculptedHairRenderers = Array.Empty<Renderer>();

        // Pre-allocated strand simulation buffers (zero per-frame GC).
        Vector3[] _localAnchors;
        Vector3[] _localRestDirs;
        float[] _strandSeeds;
        float[] _strandSegLen;
        Vector3[] _pos;
        Vector3[] _prev;

        // Pre-allocated mesh geometry buffers (1 draw call for all strands).
        Vector3[] _verts;
        Vector3[] _norms;
        Vector4[] _tangs;
        Vector2[] _uvs;
        Color[] _cols;
        int[] _tris;

        // Head kinematics & damped whip spring for dramatic punch jolt follow-through.
        Quaternion _canonicalToHead = Quaternion.identity;
        Vector3 _prevHeadPos;
        Vector3 _prevHeadVel;
        Quaternion _prevHeadRot = Quaternion.identity;
        Vector3 _joltImpulseVel;
        Vector3 _sculptLagPos;
        Vector3 _sculptLagVel;
        bool _initialized;
        bool _kinematicsPrimed;

        public bool HasHair => _profile.hasHair;
        public int StrandCount => _profile.hasHair ? _profile.strandCount : 0;

        /// <summary>Per-boxer hair styling and physical flow profile. Bald/shaved ids cleanly disable hair.</summary>
        public static HairProfile ProfileFor(string boxerName)
        {
            string id = (boxerName ?? "").Trim().ToLowerInvariant();
            if (id.Contains("bald") || id.Contains("shaved"))
                return new HairProfile { hasHair = false };

            if (id.StartsWith("rachel"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 26,
                    lengthMeters = 0.34f,
                    ribbonWidth = 0.036f,
                    stiffness = 0.14f,
                    inertiaGain = 1.45f,
                    drag = 2.6f,
                    crownBiasBack = 0.35f,
                    rootColor = new Color(0.16f, 0.09f, 0.06f, 1f),
                    tipColor = new Color(0.32f, 0.19f, 0.12f, 1f),
                    sheenColor = new Color(0.55f, 0.35f, 0.22f, 1f),
                };

            if (id.StartsWith("maya"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 22,
                    lengthMeters = 0.26f,
                    ribbonWidth = 0.034f,
                    stiffness = 0.18f,
                    inertiaGain = 1.35f,
                    drag = 2.9f,
                    crownBiasBack = 0.28f,
                    rootColor = new Color(0.09f, 0.06f, 0.05f, 1f),
                    tipColor = new Color(0.20f, 0.13f, 0.10f, 1f),
                    sheenColor = new Color(0.38f, 0.26f, 0.20f, 1f),
                };

            if (id.StartsWith("kim"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 22,
                    lengthMeters = 0.23f,
                    ribbonWidth = 0.032f,
                    stiffness = 0.20f,
                    inertiaGain = 1.30f,
                    drag = 3.0f,
                    crownBiasBack = 0.20f,
                    rootColor = new Color(0.05f, 0.05f, 0.07f, 1f),
                    tipColor = new Color(0.12f, 0.12f, 0.16f, 1f),
                    sheenColor = new Color(0.30f, 0.34f, 0.44f, 1f),
                };

            if (id.StartsWith("grandma"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 20,
                    lengthMeters = 0.18f,
                    ribbonWidth = 0.034f,
                    stiffness = 0.24f,
                    inertiaGain = 1.20f,
                    drag = 3.4f,
                    crownBiasBack = 0.15f,
                    rootColor = new Color(0.68f, 0.69f, 0.72f, 1f),
                    tipColor = new Color(0.86f, 0.87f, 0.90f, 1f),
                    sheenColor = new Color(0.92f, 0.94f, 0.98f, 1f),
                };

            if (id.StartsWith("matt"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 14,
                    lengthMeters = 0.095f,
                    ribbonWidth = 0.026f,
                    stiffness = 0.36f,
                    inertiaGain = 1.10f,
                    drag = 4.2f,
                    crownBiasBack = 0.05f,
                    rootColor = new Color(0.15f, 0.10f, 0.07f, 1f),
                    tipColor = new Color(0.24f, 0.17f, 0.12f, 1f),
                    sheenColor = new Color(0.42f, 0.30f, 0.20f, 1f),
                };

            if (id.StartsWith("nick"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 14,
                    lengthMeters = 0.10f,
                    ribbonWidth = 0.026f,
                    stiffness = 0.34f,
                    inertiaGain = 1.15f,
                    drag = 4.0f,
                    crownBiasBack = 0.08f,
                    rootColor = new Color(0.12f, 0.08f, 0.06f, 1f),
                    tipColor = new Color(0.22f, 0.15f, 0.10f, 1f),
                    sheenColor = new Color(0.40f, 0.28f, 0.20f, 1f),
                };

            if (id.StartsWith("alan"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 14,
                    lengthMeters = 0.105f,
                    ribbonWidth = 0.026f,
                    stiffness = 0.34f,
                    inertiaGain = 1.15f,
                    drag = 4.0f,
                    crownBiasBack = 0.10f,
                    rootColor = new Color(0.26f, 0.19f, 0.12f, 1f),
                    tipColor = new Color(0.40f, 0.31f, 0.20f, 1f),
                    sheenColor = new Color(0.55f, 0.44f, 0.30f, 1f),
                };

            if (id.StartsWith("grandpa"))
                return new HairProfile
                {
                    hasHair = true,
                    strandCount = 12,
                    lengthMeters = 0.085f,
                    ribbonWidth = 0.024f,
                    stiffness = 0.38f,
                    inertiaGain = 1.05f,
                    drag = 4.4f,
                    crownBiasBack = 0.45f,
                    rootColor = new Color(0.62f, 0.63f, 0.66f, 1f),
                    tipColor = new Color(0.80f, 0.81f, 0.84f, 1f),
                    sheenColor = new Color(0.88f, 0.90f, 0.94f, 1f),
                };

            return new HairProfile { hasHair = false };
        }

        void Awake()
        {
            if (skin == null) skin = GetComponent<FighterSkin>();
            if (fighter == null) fighter = skin != null && skin.fighter != null ? skin.fighter : GetComponentInParent<Fighter>();
            _mpb = new MaterialPropertyBlock();
        }

        void Start() => Initialize();

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.PhaseChanged += OnPhaseChanged;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.PhaseChanged -= OnPhaseChanged;
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
            if (_ribbonMat != null) Destroy(_ribbonMat);
            if (_ribbonHost != null) Destroy(_ribbonHost);
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn || to == BoutPhase.Intro)
                ResetStrandsToHead();
        }

        void OnHit(HitEvent e)
        {
            if (!_initialized || fighter == null || e.victim != fighter) return;
            // Head shots deliver a sharp inertial whip impulse in the punch's travel direction; body shots a subtle jolt.
            float scale = e.zone == PartKind.Head ? (e.clean ? 1.0f : 0.45f) : 0.28f;
            Vector3 dir = e.velocity.sqrMagnitude > 0.2f ? e.velocity.normalized : -e.normal.normalized;
            float kick = Mathf.Clamp(e.impulse * 0.26f, 1.2f, 7.5f) * scale * _profile.inertiaGain;
            // Hair lags opposite to the sudden head acceleration first, then whips through along the punch vector.
            _joltImpulseVel += dir * kick + Vector3.up * (kick * 0.18f);
            _sculptLagVel += dir * (kick * 0.045f);
        }

        public void Initialize()
        {
            if (_initialized) return;
            string fighterId = ResolveFighterName();
            _profile = ProfileFor(fighterId);
            if (!_profile.hasHair) return;

            Shader hairShader = Shader.Find("PoBox/URP/BoxerHair");
            if (hairShader == null) return;

            _headBone = ResolveHeadBone();
            if (_headBone == null) return;

            // Compute a rig-agnostic canonical head basis (+Z = face forward, +Y = crown up) in _headBone local space
            // so Avaturn, AccuRig, Mixamo, and Blender rigs all anchor hair on crown/temples/nape—never over the face.
            Vector3 fwd = fighter != null && fighter.boxer != null && fighter.boxer.Bound
                ? fighter.boxer.Forward
                : (skin != null ? skin.transform.forward : transform.forward);
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            Quaternion worldCanonical = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            _canonicalToHead = Quaternion.Inverse(_headBone.rotation) * worldCanonical;

            UpgradeSculptedHairSubmeshes(hairShader);
            BuildStrandMesh(hairShader);
            ResetStrandsToHead();
            _initialized = true;
        }

        string ResolveFighterName()
        {
            if (fighter != null && !string.IsNullOrEmpty(fighter.displayName)) return fighter.displayName;
            if (fighter != null && fighter.profile != null && !string.IsNullOrEmpty(fighter.profile.displayName))
                return fighter.profile.displayName;
            return name;
        }

        Transform ResolveHeadBone()
        {
            if (skin != null && skin.NeckTransform != null) return skin.NeckTransform;
            if (skin != null && skin.extraRenderers != null)
            {
                foreach (Renderer r in skin.extraRenderers)
                {
                    if (r is SkinnedMeshRenderer smr && smr.rootBone != null)
                    {
                        foreach (string tok in new[] { "head", "neck" })
                            foreach (Transform t in smr.rootBone.GetComponentsInChildren<Transform>(true))
                                if (t.name.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0)
                                    return t;
                    }
                }
            }
            if (fighter != null && fighter.headAnchor != null) return fighter.headAnchor;
            if (skin != null && skin.parts != null && skin.parts.Length > FighterSkin.Head && skin.parts[FighterSkin.Head].bone != null)
                return skin.parts[FighterSkin.Head].bone;
            return transform;
        }

        void UpgradeSculptedHairSubmeshes(Shader hairShader)
        {
            if (skin == null || skin.extraRenderers == null) return;
            var list = new System.Collections.Generic.List<Renderer>(2);
            for (int i = 0; i < skin.extraRenderers.Length; i++)
            {
                Renderer r = skin.extraRenderers[i];
                if (r == null) continue;
                bool nameIsHair = r.name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0;
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;
                bool modified = false;
                var next = new Material[mats.Length];
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    bool matIsHair = src != null && src.name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (src != null && (nameIsHair || matIsHair))
                    {
                        var dst = new Material(hairShader) { name = src.name + " (BoxerHair)" };
                        Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap")
                            : src.HasProperty("baseColorTexture") ? src.GetTexture("baseColorTexture")
                            : src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
                        if (tex != null) dst.SetTexture("_BaseMap", tex);
                        dst.SetColor(BaseColorId, _profile.rootColor);
                        dst.SetColor(TipColorId, _profile.tipColor);
                        dst.SetColor(SpecColor2Id, _profile.sheenColor);
                        dst.SetFloat(IsDynamicRibbonId, 0f);
                        dst.SetFloat("_Cutoff", 0.0f);
                        next[m] = dst;
                        modified = true;
                    }
                    else
                    {
                        next[m] = src;
                    }
                }
                if (modified)
                {
                    r.sharedMaterials = next;
                    list.Add(r);
                }
            }
            _sculptedHairRenderers = list.ToArray();
        }

        void BuildStrandMesh(Shader hairShader)
        {
            int count = Mathf.Clamp(_profile.strandCount, 6, 36);
            int totalNodes = count * NodesPerStrand;
            _localAnchors = new Vector3[count];
            _localRestDirs = new Vector3[count];
            _strandSeeds = new float[count];
            _strandSegLen = new float[count];
            _pos = new Vector3[totalNodes];
            _prev = new Vector3[totalNodes];

            uint rng = Hash(ResolveFighterName());
            float skullR = 0.098f;
            Vector3 crownCenter = new Vector3(0f, 0.11f, 0f);

            for (int s = 0; s < count; s++)
            {
                float u = (s + 0.5f) / count;
                // Distribute hair across crown, temples, and back nape (leaving the face front clear).
                float azimuth = Mathf.Lerp(-2.35f, 2.35f, u) + Mathf.PI; // centered behind head (-Z in head local or +back)
                azimuth += (Next01(ref rng) - 0.5f) * 0.22f;
                float elev = Mathf.Lerp(0.12f, 0.78f, Next01(ref rng));
                if (_profile.crownBiasBack > 0.2f && s % 2 == 0)
                    azimuth = Mathf.Lerp(Mathf.PI - 1.1f, Mathf.PI + 1.1f, Next01(ref rng));

                float ce = Mathf.Cos(elev);
                Vector3 dir = new Vector3(Mathf.Sin(azimuth) * ce, Mathf.Sin(elev), Mathf.Cos(azimuth) * ce).normalized;
                _localAnchors[s] = crownCenter + dir * (skullR * 0.96f);
                // Bias rest drape cleanly downward/backward so top-crown strands never poke upward as tufts.
                Vector3 drape = (new Vector3(dir.x * 0.35f, -0.92f, Mathf.Min(dir.z * 0.45f, -0.18f))).normalized;
                _localRestDirs[s] = drape;
                _strandSeeds[s] = Next01(ref rng);
                float len = _profile.lengthMeters * Mathf.Lerp(0.82f, 1.18f, Next01(ref rng));
                _strandSegLen[s] = len / (NodesPerStrand - 1);
            }

            int vertsPerStrand = NodesPerStrand * 2;
            int trisPerStrand = (NodesPerStrand - 1) * 6;
            _verts = new Vector3[count * vertsPerStrand];
            _norms = new Vector3[count * vertsPerStrand];
            _tangs = new Vector4[count * vertsPerStrand];
            _uvs = new Vector2[count * vertsPerStrand];
            _cols = new Color[count * vertsPerStrand];
            _tris = new int[count * trisPerStrand];

            for (int s = 0; s < count; s++)
            {
                int vBase = s * vertsPerStrand;
                int tBase = s * trisPerStrand;
                float seed = _strandSeeds[s];
                for (int n = 0; n < NodesPerStrand; n++)
                {
                    float vCoord = n / (float)(NodesPerStrand - 1);
                    _uvs[vBase + n * 2 + 0] = new Vector2(0f, vCoord);
                    _uvs[vBase + n * 2 + 1] = new Vector2(1f, vCoord);
                    Color c = new Color(seed, vCoord, 1f, 1f);
                    _cols[vBase + n * 2 + 0] = c;
                    _cols[vBase + n * 2 + 1] = c;
                }
                for (int n = 0; n < NodesPerStrand - 1; n++)
                {
                    int a = vBase + n * 2;
                    int b = a + 1;
                    int c = a + 2;
                    int d = a + 3;
                    int ti = tBase + n * 6;
                    _tris[ti + 0] = a; _tris[ti + 1] = c; _tris[ti + 2] = b;
                    _tris[ti + 3] = b; _tris[ti + 4] = c; _tris[ti + 5] = d;
                }
            }

            _mesh = new Mesh { name = $"BoxerHairMesh_{ResolveFighterName()}" };
            _mesh.MarkDynamic();
            _mesh.vertices = _verts;
            _mesh.normals = _norms;
            _mesh.tangents = _tangs;
            _mesh.uv = _uvs;
            _mesh.colors = _cols;
            _mesh.triangles = _tris;
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);

            _ribbonMat = new Material(hairShader) { name = $"M_BoxerHair_{ResolveFighterName()}" };
            _ribbonMat.SetColor(BaseColorId, _profile.rootColor);
            _ribbonMat.SetColor(TipColorId, _profile.tipColor);
            _ribbonMat.SetColor(SpecColor2Id, _profile.sheenColor);
            _ribbonMat.SetFloat(IsDynamicRibbonId, 1f);

            // Hosted in world space so dynamic vertices move smoothly without double-transform jitter.
            _ribbonHost = new GameObject($"HairRenderer_{ResolveFighterName()}");
            _ribbonHost.transform.SetParent(null, false);
            _meshFilter = _ribbonHost.AddComponent<MeshFilter>();
            _meshFilter.sharedMesh = _mesh;
            _meshRenderer = _ribbonHost.AddComponent<MeshRenderer>();
            _meshRenderer.sharedMaterial = _ribbonMat;
            _meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            _meshRenderer.receiveShadows = true;
        }

        void ResetStrandsToHead()
        {
            if (_headBone == null || _pos == null) return;
            Vector3 headCenter = HeadCenterWS();
            Quaternion headRot = _headBone.rotation * _canonicalToHead;
            int count = _localAnchors.Length;
            for (int s = 0; s < count; s++)
            {
                Vector3 root = headCenter + headRot * _localAnchors[s];
                Vector3 restDir = headRot * _localRestDirs[s];
                float seg = _strandSegLen[s];
                int baseIdx = s * NodesPerStrand;
                for (int n = 0; n < NodesPerStrand; n++)
                {
                    Vector3 p = root + restDir * (seg * n);
                    _pos[baseIdx + n] = p;
                    _prev[baseIdx + n] = p;
                }
            }
            _prevHeadPos = headCenter;
            _prevHeadVel = Vector3.zero;
            _prevHeadRot = headRot;
            _joltImpulseVel = Vector3.zero;
            _sculptLagPos = Vector3.zero;
            _sculptLagVel = Vector3.zero;
            _kinematicsPrimed = true;
        }

        Vector3 HeadCenterWS()
        {
            if (skin != null && skin.parts != null && skin.parts.Length > FighterSkin.Head && skin.parts[FighterSkin.Head].bone != null)
                return skin.HeadPoint;
            return _headBone != null ? _headBone.position + Vector3.up * 0.08f : transform.position + Vector3.up * 1.55f;
        }

        void LateUpdate()
        {
            if (!_initialized) return;
            bool visible = skin == null || skin.Visible;
            if (_meshRenderer != null && _meshRenderer.enabled != visible) _meshRenderer.enabled = visible;
            if (!visible || _headBone == null) return;

            float dt = Mathf.Clamp(Time.deltaTime, 0.001f, 0.033f);
            Vector3 headCenter = HeadCenterWS();
            Quaternion headRot = _headBone.rotation * _canonicalToHead;

            if (!_kinematicsPrimed || (headCenter - _prevHeadPos).sqrMagnitude > 1.44f)
            {
                ResetStrandsToHead();
                RebuildRibbonGeometry(headCenter, headRot);
                return;
            }

            // Compute linear head velocity & acceleration + angular whip from head-snap jolts.
            Vector3 headVel = (headCenter - _prevHeadPos) / dt;
            Vector3 headAccel = Vector3.ClampMagnitude((headVel - _prevHeadVel) / dt, 45f);
            Quaternion dq = headRot * Quaternion.Inverse(_prevHeadRot);
            dq.ToAngleAxis(out float angDeg, out Vector3 angAxis);
            if (angDeg > 180f) angDeg -= 360f;
            Vector3 angVel = angAxis.sqrMagnitude > 1e-4f ? angAxis.normalized * (angDeg * Mathf.Deg2Rad / dt) : Vector3.zero;

            _prevHeadPos = headCenter;
            _prevHeadVel = headVel;
            _prevHeadRot = headRot;

            // Decay direct punch jolt whip impulse smoothly.
            Vector3 whipForce = _joltImpulseVel * 14f;
            _joltImpulseVel = Vector3.Lerp(_joltImpulseVel, Vector3.zero, Mathf.Clamp01(dt * 8.5f));

            // Step Verlet strands with gravity, inertial lag (-headAccel), angular whip, and skull collision.
            float damping = Mathf.Clamp01(1f - _profile.drag * dt);
            float dt2 = dt * dt;
            float skullRadius = 0.102f;
            Vector3 skullCenter = headCenter + headRot * new Vector3(0f, 0.06f, 0f);
            Vector3 neckCenter = headCenter + Vector3.down * 0.14f;
            float time = Time.time;

            int count = _localAnchors.Length;
            for (int s = 0; s < count; s++)
            {
                int baseIdx = s * NodesPerStrand;
                Vector3 root = headCenter + headRot * _localAnchors[s];
                Vector3 restDir = headRot * _localRestDirs[s];
                float seg = _strandSegLen[s];
                float seed = _strandSeeds[s];

                _pos[baseIdx] = root;
                _prev[baseIdx] = root;

                for (int n = 1; n < NodesPerStrand; n++)
                {
                    int idx = baseIdx + n;
                    float frac = n / (float)(NodesPerStrand - 1);
                    Vector3 cur = _pos[idx];
                    Vector3 vel = (cur - _prev[idx]) * damping;
                    _prev[idx] = cur;

                    // Tangential inertial counter-whip from sudden head rotation (head jolted back -> hair trails & flips).
                    Vector3 rArm = cur - skullCenter;
                    Vector3 rotWhip = -Vector3.Cross(angVel, rArm) * (0.45f * _profile.inertiaGain * frac);
                    Vector3 breeze = new Vector3(Mathf.Sin(time * 2.1f + seed * 12f), 0f, Mathf.Cos(time * 1.7f + seed * 9f)) * 0.35f;
                    Vector3 restTarget = root + restDir * (seg * n);
                    Vector3 springBack = (restTarget - cur) * (_profile.stiffness * 55f * (1.15f - 0.65f * frac));

                    Vector3 accel = new Vector3(0f, -9.81f, 0f)
                                  - headAccel * (0.55f * _profile.inertiaGain * frac)
                                  + rotWhip * 8f
                                  + whipForce * frac
                                  + springBack
                                  + breeze;
                    _pos[idx] = cur + vel + accel * dt2;
                }

                // Distance constraints + skull/neck collision projection (zero PhysX).
                for (int it = 0; it < ConstraintIterations; it++)
                {
                    _pos[baseIdx] = root;
                    for (int n = 1; n < NodesPerStrand; n++)
                    {
                        int a = baseIdx + n - 1;
                        int b = baseIdx + n;
                        Vector3 d = _pos[b] - _pos[a];
                        float len = d.magnitude;
                        if (len > 1e-5f)
                        {
                            float err = (len - seg) / len;
                            if (n == 1) _pos[b] -= d * err;
                            else
                            {
                                _pos[a] += d * (err * 0.35f);
                                _pos[b] -= d * (err * 0.65f);
                            }
                        }

                        // Keep hair flowing outside the skull & upper torso spheres.
                        Vector3 toSkull = _pos[b] - skullCenter;
                        float ds = toSkull.magnitude;
                        if (ds < skullRadius && ds > 1e-4f)
                            _pos[b] = skullCenter + toSkull * (skullRadius / ds);

                        Vector3 toNeck = _pos[b] - neckCenter;
                        float dn = toNeck.magnitude;
                        if (dn < 0.088f && dn > 1e-4f)
                            _pos[b] = neckCenter + toNeck * (0.088f / dn);
                    }
                }
            }

            RebuildRibbonGeometry(headCenter, headRot);
            UpdateSculptedHairUniforms(dt, headCenter, headAccel);
        }

        void RebuildRibbonGeometry(Vector3 headCenter, Quaternion headRot)
        {
            int count = _localAnchors.Length;
            int vertsPerStrand = NodesPerStrand * 2;
            Vector3 skullCenter = headCenter + headRot * new Vector3(0f, 0.06f, 0f);

            for (int s = 0; s < count; s++)
            {
                int baseIdx = s * NodesPerStrand;
                int vBase = s * vertsPerStrand;

                for (int n = 0; n < NodesPerStrand; n++)
                {
                    Vector3 p = _pos[baseIdx + n];
                    Vector3 tangent = n < NodesPerStrand - 1
                        ? (_pos[baseIdx + n + 1] - p)
                        : (p - _pos[baseIdx + n - 1]);
                    if (tangent.sqrMagnitude < 1e-6f) tangent = Vector3.down;
                    else tangent.Normalize();

                    Vector3 outward = p - skullCenter;
                    if (outward.sqrMagnitude < 1e-5f) outward = Vector3.back;
                    else outward.Normalize();

                    Vector3 side = Vector3.Cross(tangent, outward);
                    if (side.sqrMagnitude < 1e-5f) side = Vector3.right;
                    else side.Normalize();

                    Vector3 normal = Vector3.Cross(side, tangent).normalized;
                    float t01 = n / (float)(NodesPerStrand - 1);
                    float halfW = _profile.ribbonWidth * 0.5f * Mathf.Lerp(1.0f, 0.25f, t01 * t01);

                    int vi = vBase + n * 2;
                    _verts[vi + 0] = p - side * halfW;
                    _verts[vi + 1] = p + side * halfW;
                    _norms[vi + 0] = normal;
                    _norms[vi + 1] = normal;
                    // Store strand flow tangent in vertex tangent for Kajiya-Kay anisotropic sheen.
                    var tang4 = new Vector4(tangent.x, tangent.y, tangent.z, 1f);
                    _tangs[vi + 0] = tang4;
                    _tangs[vi + 1] = tang4;
                }
            }

            _mesh.vertices = _verts;
            _mesh.normals = _norms;
            _mesh.tangents = _tangs;
            _mesh.bounds = new Bounds(headCenter, Vector3.one * 2.5f);
        }

        void UpdateSculptedHairUniforms(float dt, Vector3 headCenter, Vector3 headAccel)
        {
            if (_sculptedHairRenderers == null || _sculptedHairRenderers.Length == 0) return;

            // Spring-mass-damper for sculpted hair submesh vertex whip-back.
            Vector3 accel = -headAccel * (0.012f * _profile.inertiaGain) - _sculptLagPos * 42f - _sculptLagVel * 7.5f;
            _sculptLagVel += accel * dt;
            _sculptLagPos = Vector3.ClampMagnitude(_sculptLagPos + _sculptLagVel * dt, 0.065f);
            float whip01 = Mathf.Clamp01(_sculptLagPos.magnitude / 0.045f);

            _mpb.Clear();
            _mpb.SetVector(HairRootWsId, new Vector4(headCenter.x, headCenter.y + 0.07f, headCenter.z, Mathf.Max(0.14f, _profile.lengthMeters)));
            _mpb.SetVector(HairLagWsId, new Vector4(_sculptLagPos.x, _sculptLagPos.y, _sculptLagPos.z, whip01));
            _mpb.SetVector(HairWindWsId, new Vector4(0.2f, 0f, 0.1f, Time.time));

            for (int i = 0; i < _sculptedHairRenderers.Length; i++)
                if (_sculptedHairRenderers[i] != null)
                    _sculptedHairRenderers[i].SetPropertyBlock(_mpb);
        }

        static uint Hash(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                foreach (char c in s ?? "") { h ^= c; h *= 16777619u; }
                return h == 0 ? 1u : h;
            }
        }

        static float Next01(ref uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return (s & 0x00FFFFFFu) / 16777216f;
        }
    }
}
