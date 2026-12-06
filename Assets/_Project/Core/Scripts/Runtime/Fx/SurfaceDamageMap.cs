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
        [SerializeField] Vector3 ringCentre = Vector3.zero;
        [SerializeField] float ringHalf = 3.05f;
        [SerializeField, Range(128, 1024)] int resolution = 512;
        [SerializeField] Shader stampShader;

        [Header("Accumulation & drying")]
        [SerializeField] float sweatDryRate = 0.015f;
        [SerializeField] float indentRecoverRate = 0.18f;
        [SerializeField] float fullImpulse = 22f;
        [SerializeField] float decayInterval = 0.5f;

        static readonly int MapGlobalId = Shader.PropertyToID("_PoBoxCanvasDamageMap");
        static readonly int BoundsGlobalId = Shader.PropertyToID("_PoBoxCanvasBounds");
        static readonly int StampUvId = Shader.PropertyToID("_StampUV");
        static readonly int StampChannelId = Shader.PropertyToID("_StampChannel");
        static readonly int DecayId = Shader.PropertyToID("_Decay");

        RenderTexture _rtA;
        RenderTexture _rtB;
        Material _stampMat;
        float _decayTimer;

        /// <summary>Current accumulated canvas damage texture (null if uninitialized).</summary>
        public RenderTexture Map => _rtA;
        public int StampCount { get; private set; }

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
        }

        void OnFootStep(Vector3 point, float speed)
        {
            if (speed < 1.8f) return;
            float k = Mathf.Clamp01((speed - 1.8f) / 4f);
            Splat(point, 0.022f, new Vector4(0f, 0.14f * k, 0f, 0.12f * k), false);
        }

        /// <summary>Stamps a localized damage/sweat/indentation splat into the GPU canvas map.</summary>
        public void Splat(Vector3 worldPos, float uvRadius, Vector4 channels, bool ringMode)
        {
            if (_stampMat == null || _rtA == null || _rtB == null) return;
            Vector2 uv = WorldToCanvasUV(worldPos);
            if (uv.x < -0.1f || uv.x > 1.1f || uv.y < -0.1f || uv.y > 1.1f) return;

            _stampMat.SetVector(StampUvId, new Vector4(uv.x, uv.y, uvRadius, ringMode ? 1f : 0f));
            _stampMat.SetVector(StampChannelId, channels);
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
