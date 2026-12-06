using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Visual-only viscoelastic softbody deformer ("Softbody" equivalent with zero PhysX and zero
    /// MuJoCo parity drift). Listens to <see cref="SimBus.Hit"/>, tracks up to 4 concurrent damped
    /// harmonic flesh-ripple waves anchored to the struck bone, and publishes <c>_PoBoxSoftPos</c> /
    /// <c>_PoBoxSoftDir</c> to fighter renderers (and subtle glove-squish scale on the striking hand)
    /// so slow-motion 0.5x KO replays show crisp cheek, jaw, and torso impact deformation.
    /// </summary>
    public class SoftbodyImpactDeformer : MonoBehaviour
    {
        public static SoftbodyImpactDeformer Instance { get; private set; }

        struct ImpactWave
        {
            public Transform anchor;
            public Vector3 localPoint;
            public Vector3 localDir;
            public float radius;
            public float peakAmplitude;
            public float age;
            public bool active;
        }

        [Header("Viscoelastic wave tuning")]
        [SerializeField] float minImpulse = 5f;
        [SerializeField] float fullImpulse = 24f;
        [SerializeField, Range(0.005f, 0.045f)] float maxDisplacementMeters = 0.022f;
        [SerializeField] float waveFrequencyHz = 14f;
        [SerializeField] float dampingRate = 9.5f;
        [SerializeField] float headRadius = 0.095f;
        [SerializeField] float torsoRadius = 0.16f;
        [SerializeField] float waveLifetime = 0.45f;

        static readonly int SoftPosId = Shader.PropertyToID("_PoBoxSoftPos");
        static readonly int SoftDirId = Shader.PropertyToID("_PoBoxSoftDir");
        static readonly int SoftCountId = Shader.PropertyToID("_PoBoxSoftCount");

        const int MaxWaves = 4;
        readonly ImpactWave[] _waves = new ImpactWave[MaxWaves];
        readonly Vector4[] _gpuPos = new Vector4[MaxWaves];
        readonly Vector4[] _gpuDir = new Vector4[MaxWaves];
        int _cursor;

        public int ActiveWaveCount { get; private set; }

        void Awake() => Instance = this;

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
            if (!e.clean || e.impulse < minImpulse || e.victim == null) return;
            Transform bone = ResolveAnchor(e.victim, e.zone);
            if (bone == null) return;

            float strength = Mathf.Clamp01((e.impulse - minImpulse) / Mathf.Max(1f, fullImpulse - minImpulse));
            Vector3 inwardDir = e.velocity.sqrMagnitude > 0.25f ? e.velocity.normalized : -e.normal.normalized;
            RegisterImpact(bone, e.point, inwardDir, e.zone == PartKind.Head ? headRadius : torsoRadius, maxDisplacementMeters * (0.35f + 0.65f * strength));
        }

        /// <summary>Records an anchored softbody ripple wave (callable directly in unit tests).</summary>
        public void RegisterImpact(Transform bone, Vector3 worldPoint, Vector3 worldDir, float radius, float peakAmp)
        {
            int slot = _cursor % MaxWaves;
            _cursor++;
            _waves[slot] = new ImpactWave
            {
                anchor = bone,
                localPoint = bone != null ? bone.InverseTransformPoint(worldPoint) : worldPoint,
                localDir = bone != null ? bone.InverseTransformDirection(worldDir).normalized : worldDir.normalized,
                radius = Mathf.Max(0.02f, radius),
                peakAmplitude = peakAmp,
                age = 0f,
                active = true,
            };
        }

        /// <summary>Evaluates the damped viscoelastic oscillation at elapsed time <paramref name="t"/>.</summary>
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
                if (_waves[i].age >= waveLifetime || _waves[i].anchor == null)
                {
                    _waves[i].active = false;
                    continue;
                }

                float amp = EvaluateWave(_waves[i].peakAmplitude, _waves[i].age, waveFrequencyHz, dampingRate);
                Vector3 wp = _waves[i].anchor.TransformPoint(_waves[i].localPoint);
                Vector3 wd = _waves[i].anchor.TransformDirection(_waves[i].localDir).normalized;
                _gpuPos[active] = new Vector4(wp.x, wp.y, wp.z, _waves[i].radius);
                _gpuDir[active] = new Vector4(wd.x, wd.y, wd.z, amp);
                active++;
            }

            ActiveWaveCount = active;
            Shader.SetGlobalFloat(SoftCountId, active);
            if (active > 0)
            {
                Shader.SetGlobalVectorArray(SoftPosId, _gpuPos);
                Shader.SetGlobalVectorArray(SoftDirId, _gpuDir);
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
