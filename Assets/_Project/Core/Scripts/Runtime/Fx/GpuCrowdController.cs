using System.Runtime.InteropServices;
using UnityEngine;
using PoBox.Audio;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Compute-driven GPU-instanced stadium crowd controller. Generates tiered seating rings around the
    /// boxing ring and steps up to thousands of spectators in a single compute dispatch—reacting with
    /// radial knockdown shockwaves, corner-fan bursts, lean tracking, and walk-on phone lights.
    /// Automatically disables on WebGL/non-compute GPUs so existing <c>Crowd.shader</c> handles fallback.
    /// </summary>
    public class GpuCrowdController : MonoBehaviour
    {
        public static GpuCrowdController Instance { get; private set; }

        [StructLayout(LayoutKind.Sequential)]
        struct Spectator
        {
            public Vector3 seatPos;
            public float phase;
            public Vector4 shirtColor;
            public float excite;
            public float jump;
            public float leanAngle;
            public float phoneLight;
        }

        [Header("Resources")]
        [SerializeField] ComputeShader crowdCompute;
        [SerializeField] Shader crowdShader;

        [Header("Stadium layout")]
        [SerializeField] Vector3 ringCentre = Vector3.zero;
        [SerializeField] int tiers = 8;
        [SerializeField] int seatsPerRingBase = 128;
        [SerializeField] float firstRowRadius = 6.2f;
        [SerializeField] float tierDepth = 0.85f;
        [SerializeField] float tierRise = 0.48f;
        [SerializeField] Color redFanColor = new Color(0.84f, 0.18f, 0.18f);
        [SerializeField] Color blueFanColor = new Color(0.18f, 0.42f, 0.88f);

        static readonly int CrowdId = Shader.PropertyToID("_Crowd");
        static readonly int CountId = Shader.PropertyToID("_Count");
        static readonly int TimeId = Shader.PropertyToID("_Time");
        static readonly int DeltaTimeId = Shader.PropertyToID("_DeltaTime");
        static readonly int GlobalExciteId = Shader.PropertyToID("_GlobalExcite");
        static readonly int WaveRadiusId = Shader.PropertyToID("_WaveRadius");
        static readonly int WaveStrengthId = Shader.PropertyToID("_WaveStrength");
        static readonly int WaveOriginId = Shader.PropertyToID("_WaveOrigin");
        static readonly int PhonesWeightId = Shader.PropertyToID("_PhonesWeight");
        static readonly int CornerSideId = Shader.PropertyToID("_CornerSide");

        ComputeBuffer _buffer;
        Material _material;
        int _kernel = -1;
        int _count;
        bool _gpuActive;
        Bounds _bounds;

        float _waveRadius;
        float _waveStrength;
        Vector3 _waveOrigin;

        public int SpectatorCount => _count;
        public bool IsGpuActive => _gpuActive;
        /// <summary>Normalized radial standing-ovation energy in [0, 1] for broadcast/audio sync.</summary>
        public float StandingShare => Mathf.Clamp01(_waveStrength + (CrowdExcitement.Instance != null ? CrowdExcitement.Instance.Value * 0.5f : 0f));

        void Awake()
        {
            Instance = this;
            _bounds = new Bounds(ringCentre + Vector3.up * 3f, new Vector3(36f, 14f, 36f));
            TryBuildCrowd();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _buffer?.Release();
            _buffer = null;
            if (_material != null) Destroy(_material);
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.Knockdown += OnKnockdown;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.Knockdown -= OnKnockdown;
        }

        /// <summary>Rebuilds the parametric spectator ring count (called by venue generator).</summary>
        public void Rebuild(int tierCount, float startRadius)
        {
            tiers = Mathf.Clamp(tierCount, 2, 16);
            firstRowRadius = Mathf.Max(4.5f, startRadius);
            _buffer?.Release();
            _buffer = null;
            _gpuActive = false;
            TryBuildCrowd();
        }

        void TryBuildCrowd()
        {
            if (!SystemInfo.supportsComputeShaders || Application.platform == RuntimePlatform.WebGLPlayer) return;
            if (crowdCompute == null) return;
            if (crowdShader == null) crowdShader = Shader.Find("PoBox/CrowdInstanced");
            if (crowdShader == null) return;

            int total = 0;
            for (int t = 0; t < tiers; t++) total += seatsPerRingBase + t * 18;
            var seats = new Spectator[total];
            uint rng = 0x2468ACE1u;
            int idx = 0;
            for (int t = 0; t < tiers; t++)
            {
                int rowSeats = seatsPerRingBase + t * 18;
                float r = firstRowRadius + t * tierDepth;
                float y = 0.35f + t * tierRise;
                for (int s = 0; s < rowSeats; s++)
                {
                    float angle = (s / (float)rowSeats) * Mathf.PI * 2f + (t % 2) * 0.02f;
                    float x = Mathf.Cos(angle) * r;
                    float z = Mathf.Sin(angle) * r;
                    float pick = Next01(ref rng);
                    float side = x < 0f ? -1f : 1f;
                    Color shirt;
                    float allegiance = 0f;
                    if (pick < 0.36f)
                    {
                        shirt = side < 0f ? redFanColor : blueFanColor;
                        allegiance = side;
                    }
                    else
                    {
                        float shade = 0.16f + 0.36f * Next01(ref rng);
                        shirt = new Color(shade, shade * 0.98f, shade * 1.05f);
                    }

                    seats[idx++] = new Spectator
                    {
                        seatPos = ringCentre + new Vector3(x, y, z),
                        phase = Next01(ref rng) * Mathf.PI * 2f,
                        shirtColor = new Vector4(shirt.r, shirt.g, shirt.b, allegiance),
                        excite = 0.1f,
                        jump = 0f,
                        leanAngle = 0f,
                        phoneLight = 0f,
                    };
                }
            }

            _count = total;
            _kernel = crowdCompute.FindKernel("UpdateCrowd");
            _buffer = new ComputeBuffer(_count, Marshal.SizeOf<Spectator>());
            _buffer.SetData(seats);
            if (_material == null) _material = new Material(crowdShader) { hideFlags = HideFlags.HideAndDontSave };
            _material.SetBuffer(CrowdId, _buffer);
            _gpuActive = true;
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse < 9f) return;
            TriggerWave(e.point, Mathf.Clamp01(e.impulse / 22f) * 0.65f);
        }

        void OnKnockdown(Fighter victim, HitEvent cause)
        {
            TriggerWave(victim != null ? victim.transform.position : ringCentre, 1.0f);
        }

        /// <summary>Launches a radial crowd shockwave from <paramref name="origin"/>.</summary>
        public void TriggerWave(Vector3 origin, float strength)
        {
            _waveOrigin = origin;
            _waveRadius = 3.5f;
            _waveStrength = Mathf.Max(_waveStrength, Mathf.Clamp01(strength));
        }

        void Update()
        {
            if (!_gpuActive || _count == 0) return;
            float dt = Time.unscaledDeltaTime;
            if (_waveStrength > 0.005f)
            {
                _waveRadius += dt * 11f;
                _waveStrength = Mathf.Max(0f, _waveStrength - dt * 0.55f);
            }

            float excite = CrowdExcitement.Instance != null ? CrowdExcitement.Instance.Value : 0.15f;
            Bout bout = Bout.Instance;
            float phones = bout != null && (bout.Phase == BoutPhase.WalkOn || bout.Phase == BoutPhase.Count || bout.Phase == BoutPhase.Results)
                ? 0.28f
                : 0.02f;

            crowdCompute.SetBuffer(_kernel, CrowdId, _buffer);
            crowdCompute.SetInt(CountId, _count);
            crowdCompute.SetFloat(TimeId, Time.unscaledTime);
            crowdCompute.SetFloat(DeltaTimeId, dt);
            crowdCompute.SetFloat(GlobalExciteId, excite);
            crowdCompute.SetFloat(WaveRadiusId, _waveRadius);
            crowdCompute.SetFloat(WaveStrengthId, _waveStrength);
            crowdCompute.SetVector(WaveOriginId, _waveOrigin);
            crowdCompute.SetFloat(PhonesWeightId, phones);
            crowdCompute.SetFloat(CornerSideId, ArenaMood.Side);

            int groups = Mathf.CeilToInt(_count / 64f);
            crowdCompute.Dispatch(_kernel, groups, 1, 1);

            var rp = new RenderParams(_material) { worldBounds = _bounds };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, _count * 6);
        }

        static float Next01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777216f;
        }
    }
}
