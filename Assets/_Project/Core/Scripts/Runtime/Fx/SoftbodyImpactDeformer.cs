using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Real-time viscoelastic + viscoplastic soft-body impact deformer (zero PhysX, zero MuJoCo parity drift).
    /// Listens to <see cref="SimBus.Hit"/> (and direct heavy-bag or contact impacts), simulates up to 12 concurrent
    /// anchored concave craters with fast elastic spring-back plus slow-recovering plastic dents, and publishes
    /// <c>_PoBoxSoftPos</c> / <c>_PoBoxSoftDir</c> to both opaque <c>FighterSoftbodyLit</c> body meshes and
    /// <c>FighterOverlay</c> so cheeks, jaws, ribs, and stomachs visibly dent inward on impact like real life.
    /// </summary>
    [DefaultExecutionOrder(220)]
    public class SoftbodyImpactDeformer : MonoBehaviour
    {
        public static SoftbodyImpactDeformer Instance { get; private set; }

        struct ImpactDent
        {
            public Transform anchor;
            public Vector3 localPoint;
            public Vector3 localDir;
            public float radius;
            public float peakDepth;
            public float plasticShare;
            public float plasticDecay;
            public float freqHz;
            public float damping;
            public float lifetime;
            public float age;
            public bool active;
        }

        [Header("Viscoelastic + Viscoplastic Dent Tuning")]
        [SerializeField] float minImpulse = 2.5f;
        [SerializeField] float fullImpulse = 20f;
        [SerializeField, Range(0.01f, 0.06f)] float maxHeadDentMeters = 0.028f;
        [SerializeField, Range(0.015f, 0.07f)] float maxTorsoDentMeters = 0.044f;
        [SerializeField] float waveFrequencyHz = 13f;
        [SerializeField] float dampingRate = 9.0f;
        [SerializeField] float headRadius = 0.095f;
        [SerializeField] float torsoRadius = 0.145f;
        [SerializeField, Range(0f, 0.5f)] float fleshPlasticShare = 0.22f;
        [SerializeField] float fleshPlasticDecay = 1.6f;
        [SerializeField] float waveLifetime = 1.6f;

        static readonly int SoftPosId = Shader.PropertyToID("_PoBoxSoftPos");
        static readonly int SoftDirId = Shader.PropertyToID("_PoBoxSoftDir");
        static readonly int SoftWaveId = Shader.PropertyToID("_PoBoxSoftWave");
        static readonly int SoftCountId = Shader.PropertyToID("_PoBoxSoftCount");

        public const int MaxWaves = 12;
        readonly ImpactDent[] _waves = new ImpactDent[MaxWaves];
        readonly Vector4[] _gpuPos = new Vector4[MaxWaves];
        readonly Vector4[] _gpuDir = new Vector4[MaxWaves];
        readonly Vector4[] _gpuWave = new Vector4[MaxWaves];
        int _cursor;

        public int ActiveWaveCount { get; private set; }

        /// <summary>Ensures a scene-wide SoftbodyImpactDeformer exists so opponent dents always run.</summary>
        public static SoftbodyImpactDeformer EnsureExists()
        {
            if (Instance != null) return Instance;
            var found = FindAnyObjectByType<SoftbodyImpactDeformer>();
            if (found != null) return found;
            var go = new GameObject("Softbody Impact Deformer");
            return go.AddComponent<SoftbodyImpactDeformer>();
        }

        void Awake()
        {
            Instance = this;
            Shader.SetGlobalFloat(SoftCountId, 0f);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Shader.SetGlobalFloat(SoftCountId, 0f);
        }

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

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn) Clear();
        }

        public void Clear()
        {
            for (int i = 0; i < MaxWaves; i++) _waves[i].active = false;
            ActiveWaveCount = 0;
            Shader.SetGlobalFloat(SoftCountId, 0f);
        }

        void OnHit(HitEvent e)
        {
            if (e.victim == null || e.impulse < minImpulse) return;
            Transform bone = ResolveAnchor(e.victim, e.zone);
            if (bone == null) return;

            float strength = Mathf.Clamp01((e.impulse - minImpulse) / Mathf.Max(1f, fullImpulse - minImpulse));
            float cleanScale = e.clean ? 1.0f : 0.45f;
            Vector3 inwardDir = e.velocity.sqrMagnitude > 0.25f ? e.velocity.normalized : -e.normal.normalized;
            bool isHead = e.zone == PartKind.Head;
            float radius = isHead ? headRadius : torsoRadius;
            float maxDepth = isHead ? maxHeadDentMeters : maxTorsoDentMeters;
            float peakDepth = maxDepth * (0.42f + 0.58f * strength) * cleanScale;

            RegisterDent(
                bone,
                e.point,
                inwardDir,
                radius,
                peakDepth,
                plasticShare: fleshPlasticShare * cleanScale,
                plasticDecay: fleshPlasticDecay,
                freqHz: waveFrequencyHz,
                damping: dampingRate,
                lifetime: waveLifetime);
        }

        /// <summary>Backwards-compatible entry point for unit tests and external callers.</summary>
        public void RegisterImpact(Transform bone, Vector3 worldPoint, Vector3 worldDir, float radius, float peakAmp)
        {
            RegisterDent(bone, worldPoint, worldDir, radius, peakAmp, fleshPlasticShare, fleshPlasticDecay, waveFrequencyHz, dampingRate, waveLifetime);
        }

        /// <summary>Records an anchored viscoelastic + viscoplastic dent crater on a struck bone or bag.</summary>
        public void RegisterDent(
            Transform bone,
            Vector3 worldPoint,
            Vector3 worldDir,
            float radius,
            float peakDepth,
            float plasticShare = 0.22f,
            float plasticDecay = 1.6f,
            float freqHz = 13f,
            float damping = 9f,
            float lifetime = 1.6f)
        {
            if (worldDir.sqrMagnitude < 1e-6f) return;
            Vector3 dir = worldDir.normalized;
            int slot = _cursor % MaxWaves;
            _cursor++;
            _waves[slot] = new ImpactDent
            {
                anchor = bone,
                localPoint = bone != null ? bone.InverseTransformPoint(worldPoint) : worldPoint,
                localDir = bone != null ? bone.InverseTransformDirection(dir).normalized : dir,
                radius = Mathf.Max(0.025f, radius),
                peakDepth = Mathf.Max(0.002f, peakDepth),
                plasticShare = Mathf.Clamp(plasticShare, 0f, 0.7f),
                plasticDecay = Mathf.Max(0.15f, plasticDecay),
                freqHz = Mathf.Max(2f, freqHz),
                damping = Mathf.Max(1f, damping),
                lifetime = Mathf.Max(0.25f, lifetime),
                age = 0f,
                active = true,
            };
        }

        /// <summary>
        /// Evaluates a physically plausible viscoelastic + viscoplastic inward dent depth at elapsed time <paramref name="age"/>.
        /// Caves deeply inward on impact, rebounds with damped flesh oscillation, and holds a slow-recovering plastic dent.
        /// </summary>
        public static float EvaluateDent(float peakDepth, float age, float freqHz, float damping, float plasticShare = 0.22f, float plasticDecay = 1.6f)
        {
            if (age < 0f) return 0f;
            // Rapid inward compression rise (~15 ms to full depth).
            float attack = 1f - Mathf.Exp(-age / 0.014f);
            // Elastic cavity that rebounds cleanly with damped secondary flesh ripple (predominantly inward, subtle rebound).
            float elastic = Mathf.Exp(-damping * age) * (0.72f + 0.28f * Mathf.Cos(age * freqHz * Mathf.PI * 2f));
            // Slow-recovering viscoplastic dent (bruised tissue / compressed heavy-bag stuffing).
            float plastic = plasticShare * Mathf.Exp(-plasticDecay * age);
            return Mathf.Max(0f, peakDepth * attack * Mathf.Clamp(elastic + plastic, 0f, 1.15f));
        }

        /// <summary>Backwards-compatible damped wave evaluation helper (used by BroadcastSuiteTests).</summary>
        public static float EvaluateWave(float peakAmp, float age, float freqHz, float damping)
        {
            if (age < 0f) return 0f;
            return peakAmp * Mathf.Exp(-damping * age) * Mathf.Cos(age * freqHz * Mathf.PI * 2f);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            int active = 0;
            for (int i = 0; i < MaxWaves; i++)
            {
                if (!_waves[i].active) continue;
                _waves[i].age += dt;
                if (_waves[i].age >= _waves[i].lifetime || _waves[i].anchor == null)
                {
                    _waves[i].active = false;
                    continue;
                }

                float depth = EvaluateDent(
                    _waves[i].peakDepth,
                    _waves[i].age,
                    _waves[i].freqHz,
                    _waves[i].damping,
                    _waves[i].plasticShare,
                    _waves[i].plasticDecay);

                if (depth < 0.00025f && _waves[i].age > 0.12f)
                {
                    _waves[i].active = false;
                    continue;
                }

                Vector3 wp = _waves[i].anchor.TransformPoint(_waves[i].localPoint);
                Vector3 wd = _waves[i].anchor.TransformDirection(_waves[i].localDir).normalized;
                float age = _waves[i].age;
                float wavePhase = age * _waves[i].freqHz * Mathf.PI * 2f;
                float rippleAmp = Mathf.Exp(-_waves[i].damping * 0.75f * age);
                float bruiseHeat = Mathf.Clamp01(_waves[i].peakDepth / Mathf.Max(0.01f, maxTorsoDentMeters)) * Mathf.Exp(-_waves[i].plasticDecay * age);
                _gpuPos[active] = new Vector4(wp.x, wp.y, wp.z, _waves[i].radius);
                _gpuDir[active] = new Vector4(wd.x, wd.y, wd.z, depth);
                _gpuWave[active] = new Vector4(wavePhase, rippleAmp, bruiseHeat, age);
                active++;
            }

            ActiveWaveCount = active;
            Shader.SetGlobalFloat(SoftCountId, active);
            if (active > 0)
            {
                Shader.SetGlobalVectorArray(SoftPosId, _gpuPos);
                Shader.SetGlobalVectorArray(SoftDirId, _gpuDir);
                Shader.SetGlobalVectorArray(SoftWaveId, _gpuWave);
            }
        }

        static Transform ResolveAnchor(Fighter victim, PartKind zone)
        {
            if (zone == PartKind.Head)
            {
                if (victim.headAnchor != null) return victim.headAnchor;
                if (victim.head != null) return victim.head.transform;
            }
            return victim.torso != null ? victim.torso.transform : victim.transform;
        }
    }
}
