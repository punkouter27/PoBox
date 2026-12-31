using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Persistent GPU RenderTexture accumulation map for the ring canvas (R = wet sweat pools,
    /// G = boot scuffs, B = persistent blood drops, A = knockdown canvas indentation). Works across
    /// Android Vulkan, Desktop, and WebGL without breaking SRP Batcher compatibility, and publishes
    /// <c>_PoBoxCanvasDamageMap</c> + <c>_PoBoxCanvasBounds</c> globally for arena shaders.
    /// </summary>
    public class SurfaceDamageMap : MonoBehaviour
    {
        public static SurfaceDamageMap Instance { get; private set; }

        [Header("Canvas mapping")]
        public Vector3 ringCentre = Vector3.zero;
        public float ringHalf = 3.05f;
        [SerializeField, Range(128, 1024)] int resolution = 512;
        public Shader stampShader;

        [Header("Accumulation & drying")]
        [SerializeField] float sweatDryRate = 0.015f;
        [SerializeField] float indentRecoverRate = 0.18f;
        [SerializeField] float fullImpulse = 22f;
        [SerializeField] float decayInterval = 0.5f;

        static readonly int MapGlobalId = Shader.PropertyToID("_PoBoxCanvasDamageMap");
        static readonly int BoundsGlobalId = Shader.PropertyToID("_PoBoxCanvasBounds");
        static readonly int RippleGlobalId = Shader.PropertyToID("_PoBoxCanvasRipple");
        static readonly int StampUvId = Shader.PropertyToID("_StampUV");
        static readonly int StampChannelId = Shader.PropertyToID("_StampChannel");
        static readonly int StampDirId = Shader.PropertyToID("_StampDir");
        static readonly int DecayId = Shader.PropertyToID("_Decay");

        const int CpuGridSize = 32;
        readonly float[] _cpuBloodGrid = new float[CpuGridSize * CpuGridSize];

        RenderTexture _rtA;
        RenderTexture _rtB;
        Material _stampMat;
        float _decayTimer;

        /// <summary>Current accumulated canvas damage texture (null if uninitialized).</summary>
        public RenderTexture Map => _rtA;
        public int StampCount { get; private set; }

        /// <summary>Ensures a scene-wide SurfaceDamageMap exists (e.g. Arena ring canvas or SoftbodyPokeLab floor).</summary>
        public static SurfaceDamageMap EnsureExists(Vector3 center = default, float halfExtent = 3.05f)
        {
            if (Instance != null) return Instance;
            var found = FindAnyObjectByType<SurfaceDamageMap>();
            if (found != null) return found;
            var go = new GameObject("Surface Damage Map");
            var map = go.AddComponent<SurfaceDamageMap>();
            map.ConfigureBounds(center, halfExtent);
            return map;
        }

        public void ConfigureBounds(Vector3 center, float halfExtent)
        {
            ringCentre = center;
            ringHalf = Mathf.Max(0.5f, halfExtent);
            Shader.SetGlobalVector(BoundsGlobalId, new Vector4(ringCentre.x, ringCentre.z, ringHalf, 1f / Mathf.Max(0.1f, ringHalf * 2f)));
        }

        /// <summary>Fast O(1) CPU query of floor blood pool density for footwork smudging & bloody shoe tracks (#20).</summary>
        public float SampleFloorBlood(Vector3 worldPos)
        {
            Vector2 uv = WorldToCanvasUV(worldPos);
            if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) return 0f;
            int gx = Mathf.Clamp(Mathf.FloorToInt(uv.x * CpuGridSize), 0, CpuGridSize - 1);
            int gy = Mathf.Clamp(Mathf.FloorToInt(uv.y * CpuGridSize), 0, CpuGridSize - 1);
            return _cpuBloodGrid[gy * CpuGridSize + gx];
        }

        void Awake()
        {
            Instance = this;
            InitializeTargets();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_rtA != null) { _rtA.Release(); Destroy(_rtA); }
            if (_rtB != null) { _rtB.Release(); Destroy(_rtB); }
            if (_stampMat != null) Destroy(_stampMat);
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.FloorImpact += OnFloorImpact;
            SimBus.FootStep += OnFootStep;
            SimBus.PhaseChanged += OnPhaseChanged;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.FloorImpact -= OnFloorImpact;
            SimBus.FootStep -= OnFootStep;
            SimBus.PhaseChanged -= OnPhaseChanged;
        }

        void InitializeTargets()
        {
            if (stampShader == null) stampShader = Shader.Find("PoBox/CanvasDamageStamp");
            if (stampShader != null) _stampMat = new Material(stampShader) { hideFlags = HideFlags.HideAndDontSave };
            _rtA = CreateTarget("PoBox_CanvasDamage_A");
            _rtB = CreateTarget("PoBox_CanvasDamage_B");
            Clear();
            Shader.SetGlobalVector(BoundsGlobalId, new Vector4(ringCentre.x, ringCentre.z, ringHalf, 1f / Mathf.Max(0.1f, ringHalf * 2f)));
        }

        RenderTexture CreateTarget(string rtName)
        {
            var rt = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.ARGB32)
            {
                name = rtName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
            };
            rt.Create();
            return rt;
        }

        /// <summary>Wipes the ring canvas clean for a fresh bout.</summary>
        public void Clear()
        {
            if (_rtA == null) return;
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = _rtA;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = _rtB;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = prev;
            System.Array.Clear(_cpuBloodGrid, 0, _cpuBloodGrid.Length);
            StampCount = 0;
            Shader.SetGlobalTexture(MapGlobalId, _rtA);
        }

        /// <summary>Converts a world ring coordinate into normalized [0, 1] canvas UV.</summary>
        public Vector2 WorldToCanvasUV(Vector3 worldPos)
        {
            float span = Mathf.Max(0.1f, ringHalf * 2f);
            float u = (worldPos.x - ringCentre.x + ringHalf) / span;
            float v = (worldPos.z - ringCentre.z + ringHalf) / span;
            return new Vector2(u, v);
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn || (to == BoutPhase.Intro && Bout.Instance != null && Bout.Instance.Round == 1))
                Clear();
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean) return;
            float strength = Mathf.Clamp01(e.impulse / Mathf.Max(1f, fullImpulse));
            // Sweat/blood lands slightly downrange along the glove's velocity.
            Vector3 landing = e.point + new Vector3(e.velocity.x, 0f, e.velocity.z) * 0.25f;
            float blood = e.zone == PartKind.Head && strength > 0.65f ? strength * 0.55f : 0f;
            Splat(landing, 0.03f + 0.04f * strength, new Vector4(0.45f * strength, 0f, blood, 0f), false);
        }

        void OnFloorImpact(Vector3 point, float impulse)
        {
            float k = Mathf.Clamp01(impulse / 110f);
            if (k < 0.1f) return;
            Splat(point, 0.06f + 0.09f * k, new Vector4(0f, 0.4f * k, 0f, 0.85f * k), true);
            Shader.SetGlobalVector(RippleGlobalId, new Vector4(point.x, Mathf.Clamp01(k * 1.15f), point.z, Time.time));
        }

        void OnFootStep(Vector3 point, float speed)
        {
            if (speed < 1.8f) return;
            float k = Mathf.Clamp01((speed - 1.8f) / 4f);
            Splat(point, 0.022f, new Vector4(0f, 0.14f * k, 0f, 0.12f * k), false);
            if (k > 0.35f)
                Shader.SetGlobalVector(RippleGlobalId, new Vector4(point.x, k * 0.45f, point.z, Time.time));
        }

        /// <summary>Stamps a localized damage/sweat/indentation splat into the GPU canvas map.</summary>
        public void Splat(Vector3 worldPos, float uvRadius, Vector4 channels, bool ringMode)
        {
            SplatInternal(worldPos, uvRadius, channels, ringMode, Vector2.right, 1f, 0f);
        }

        /// <summary>Stamps a directional elliptical splatter (world radius in metres) or footwork smudge into the canvas map (#19, #20).</summary>
        public void SplatDirectional(Vector3 worldPos, float radiusMeters, Vector4 channels, Vector2 dirXZ, float elongation = 1f, float smudge = 0f)
        {
            float uvRad = Mathf.Clamp(radiusMeters / Mathf.Max(0.2f, ringHalf * 2f), 0.004f, 0.15f);
            SplatInternal(worldPos, uvRad, channels, false, dirXZ, elongation, smudge);
        }

        void SplatInternal(Vector3 worldPos, float uvRadius, Vector4 channels, bool ringMode, Vector2 dirXZ, float elongation, float smudge)
        {
            if (_stampMat == null || _rtA == null || _rtB == null) return;
            Vector2 uv = WorldToCanvasUV(worldPos);
            if (uv.x < -0.1f || uv.x > 1.1f || uv.y < -0.1f || uv.y > 1.1f) return;

            if (channels.z > 0.01f && uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f)
            {
                int gx = Mathf.Clamp(Mathf.FloorToInt(uv.x * CpuGridSize), 0, CpuGridSize - 1);
                int gy = Mathf.Clamp(Mathf.FloorToInt(uv.y * CpuGridSize), 0, CpuGridSize - 1);
                _cpuBloodGrid[gy * CpuGridSize + gx] = Mathf.Clamp01(_cpuBloodGrid[gy * CpuGridSize + gx] + channels.z * 0.65f);
            }

            Vector2 d = dirXZ.sqrMagnitude > 1e-4f ? dirXZ.normalized : Vector2.right;
            _stampMat.SetVector(StampUvId, new Vector4(uv.x, uv.y, uvRadius, ringMode ? 1f : 0f));
            _stampMat.SetVector(StampChannelId, channels);
            _stampMat.SetVector(StampDirId, new Vector4(d.x, d.y, Mathf.Max(1f, elongation), Mathf.Clamp01(smudge)));
            _stampMat.SetVector(DecayId, Vector4.one);
            Graphics.Blit(_rtA, _rtB, _stampMat);
            SwapTargets();
            StampCount++;
        }

        void Update()
        {
            if (_stampMat == null || _rtA == null || StampCount == 0) return;
            _decayTimer += Time.unscaledDeltaTime;
            if (_decayTimer < decayInterval) return;
            float dt = _decayTimer;
            _decayTimer = 0f;

            // Sweat dries slowly, canvas indentation springs back; scuffs & blood persist for the bout.
            float sweatMul = Mathf.Clamp01(1f - sweatDryRate * dt);
            float indentMul = Mathf.Clamp01(1f - indentRecoverRate * dt);
            _stampMat.SetVector(StampUvId, new Vector4(-10f, -10f, 0.001f, 0f));
            _stampMat.SetVector(StampChannelId, Vector4.zero);
            _stampMat.SetVector(StampDirId, new Vector4(1f, 0f, 1f, 0f));
            _stampMat.SetVector(DecayId, new Vector4(sweatMul, 1f, 1f, indentMul));
            Graphics.Blit(_rtA, _rtB, _stampMat);
            SwapTargets();
        }

        void SwapTargets()
        {
            RenderTexture tmp = _rtA;
            _rtA = _rtB;
            _rtB = tmp;
            Shader.SetGlobalTexture(MapGlobalId, _rtA);
        }
    }
}
