using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;
using PoBox.Fx;
using PoBox.League;
using PoBox.Sim;

namespace PoBox.Broadcast
{
    /// <summary>
    /// Parametric arena dressing & Career Cup venue escalator ("PCG" equivalent built on Unity Splines).
    /// Applies an <see cref="ArenaVenuePreset.Spec"/> across ring materials, lighting, fog, GPU crowd
    /// tier depth, and procedural perimeter banner/truss transforms laid out along a spline loop—
    /// automatically escalating from Underground Gym (Quarterfinal) to World Title Stadium (Final).
    /// </summary>
    public class ParametricArenaGenerator : MonoBehaviour
    {
        public static ParametricArenaGenerator Instance { get; private set; }

        [Header("Scene targets (optional; discovered automatically when omitted)")]
        [SerializeField] Renderer canvasRenderer;
        [SerializeField] Renderer apronRenderer;
        [SerializeField] Renderer ropeRenderer;
        [SerializeField] Light[] keySpots = new Light[0];
        [SerializeField] SplineContainer perimeterSpline;
        [SerializeField] Transform bannerRoot;
        [SerializeField] GameObject bannerPrefab;

        [Header("Default venue")]
        [SerializeField] VenueTier defaultTier = VenueTier.VegasPpvArena;
        [SerializeField] bool applyOnAwake;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        MaterialPropertyBlock _block;
        public ArenaVenuePreset.Spec ActiveVenue { get; private set; }

        void Awake()
        {
            Instance = this;
            _block = new MaterialPropertyBlock();
            ActiveVenue = ArenaVenuePreset.DefaultFor(defaultTier);
            if (applyOnAwake) ApplyVenue(ActiveVenue);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable() => SimBus.PhaseChanged += OnPhaseChanged;
        void OnDisable() => SimBus.PhaseChanged -= OnPhaseChanged;

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to != BoutPhase.WalkOn || !Career.Live) return;
            Career cup = Career.Load();
            if (cup == null) return;
            int done = 0;
            foreach (string w in cup.won)
                if (!string.IsNullOrEmpty(w)) done++;
            int roundIdx = done >= 6 ? 2 : done >= 4 ? 1 : 0;
            ApplyTier(TierForCupRound(roundIdx, done));
        }

        /// <summary>Maps an 8-slot Career Cup round (0 = QF, 1 = SF, 2 = Final) to escalating venues.</summary>
        public static VenueTier TierForCupRound(int cupRoundIndex, int boutNumber = 0)
        {
            if (cupRoundIndex >= 2) return VenueTier.WorldTitleStadium;
            if (cupRoundIndex == 1) return VenueTier.VegasPpvArena;
            return (boutNumber % 2 == 0) ? VenueTier.UndergroundGym : VenueTier.NeonStreetCage;
        }

        /// <summary>Applies a built-in tier preset immediately.</summary>
        public void ApplyTier(VenueTier tier) => ApplyVenue(ArenaVenuePreset.DefaultFor(tier));

        /// <summary>Applies a complete procedural venue spec to materials, lights, crowd, and perimeter splines.</summary>
        public void ApplyVenue(ArenaVenuePreset.Spec spec)
        {
            ActiveVenue = spec;
            if (_block == null) _block = new MaterialPropertyBlock();

            TintRenderer(canvasRenderer, spec.canvasTint);
            TintRenderer(apronRenderer, spec.apronColor);
            TintRenderer(ropeRenderer, spec.ropeColor);

            RenderSettings.ambientLight = spec.ambientColor;
            RenderSettings.fogDensity = spec.fogDensity;

            foreach (Light spot in keySpots)
            {
                if (spot == null) continue;
                spot.color = spec.keyLightTint;
            }

            if (GpuCrowdController.Instance != null)
                GpuCrowdController.Instance.Rebuild(spec.crowdTiers, spec.firstCrowdRadius);

            LayoutPerimeterBanners(spec);
        }

        void TintRenderer(Renderer r, Color c)
        {
            if (r == null) return;
            r.GetPropertyBlock(_block);
            _block.SetColor(BaseColorId, c);
            _block.SetColor(ColorId, c);
            r.SetPropertyBlock(_block);
        }

        void LayoutPerimeterBanners(ArenaVenuePreset.Spec spec)
        {
            if (bannerRoot == null || bannerPrefab == null || spec.bannerCount <= 0) return;

            for (int i = bannerRoot.childCount - 1; i >= 0; i--)
            {
                GameObject child = bannerRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }

            bool hasSpline = perimeterSpline != null && perimeterSpline.Splines.Count > 0;
            float radius = Mathf.Max(5.2f, spec.firstCrowdRadius - 0.45f);

            for (int i = 0; i < spec.bannerCount; i++)
            {
                float u = i / (float)spec.bannerCount;
                Vector3 pos;
                Vector3 forward;
                if (hasSpline)
                {
                    float3 p = perimeterSpline.EvaluatePosition(0, u);
                    float3 tan = perimeterSpline.EvaluateTangent(0, u);
                    pos = new Vector3(p.x, p.y, p.z);
                    forward = Vector3.Cross(Vector3.up, new Vector3(tan.x, 0f, tan.z).normalized);
                }
                else
                {
                    float angle = u * Mathf.PI * 2f;
                    pos = new Vector3(Mathf.Cos(angle) * radius, 1.4f, Mathf.Sin(angle) * radius);
                    forward = (-new Vector3(pos.x, 0f, pos.z)).normalized;
                }

                GameObject banner = Instantiate(bannerPrefab, pos, Quaternion.LookRotation(forward.sqrMagnitude > 1e-4f ? forward : Vector3.forward), bannerRoot);
                banner.name = $"VenueBanner_{spec.tier}_{i:00}";
            }
        }
    }
}
