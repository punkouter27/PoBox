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
        [SerializeField] Transform trussRoot;
        [SerializeField] GameObject trussPodPrefab;
        [SerializeField] float trussHeight = 6.2f;

        [Header("Default venue")]
        [SerializeField] VenueTier defaultTier = VenueTier.VegasPpvArena;
        [SerializeField] bool applyOnAwake;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        MaterialPropertyBlock _block;
        float[] _baseKeyIntensities;
        public ArenaVenuePreset.Spec ActiveVenue { get; private set; }

        void Awake()
        {
            Instance = this;
            _block = new MaterialPropertyBlock();
            CacheKeyIntensities();
            ActiveVenue = ArenaVenuePreset.DefaultFor(defaultTier);
            if (applyOnAwake) ApplyVenue(ActiveVenue);
        }

        void CacheKeyIntensities()
        {
            if (keySpots == null || keySpots.Length == 0) return;
            _baseKeyIntensities = new float[keySpots.Length];
            for (int i = 0; i < keySpots.Length; i++)
                _baseKeyIntensities[i] = keySpots[i] != null ? keySpots[i].intensity : 1f;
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
            int done = cup.Decided;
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
            RenderSettings.fogColor = Color.Lerp(spec.ambientColor, spec.apronColor, 0.5f);
            RenderSettings.fogDensity = spec.fogDensity;

            if (_baseKeyIntensities == null || _baseKeyIntensities.Length != keySpots.Length)
                CacheKeyIntensities();

            for (int i = 0; i < keySpots.Length; i++)
            {
                Light spot = keySpots[i];
                if (spot == null) continue;
                spot.color = spec.keyLightTint;
                if (_baseKeyIntensities != null && i < _baseKeyIntensities.Length && spec.keyLightMultiplier > 0.05f)
                    spot.intensity = _baseKeyIntensities[i] * spec.keyLightMultiplier;
            }

            if (GpuCrowdController.Instance != null)
                GpuCrowdController.Instance.Rebuild(spec.crowdTiers, spec.firstCrowdRadius);

            LayoutPerimeterBanners(spec);
            LayoutOverheadTruss(spec);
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

        /// <summary>Distributes procedural overhead lighting truss pods along the spline loop above the camera ceiling.</summary>
        void LayoutOverheadTruss(ArenaVenuePreset.Spec spec)
        {
            if (trussRoot == null || trussPodPrefab == null || spec.bannerCount <= 0) return;

            for (int i = trussRoot.childCount - 1; i >= 0; i--)
            {
                GameObject child = trussRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }

            bool hasSpline = perimeterSpline != null && perimeterSpline.Splines.Count > 0;
            int podCount = Mathf.Clamp(spec.bannerCount, 4, 16);
            float radius = Mathf.Max(4.2f, spec.firstCrowdRadius - 1.1f);
            float y = Mathf.Max(5.6f, trussHeight); // stays above MeleeCamera maxHeight (5.4 m)

            for (int i = 0; i < podCount; i++)
            {
                float u = i / (float)podCount;
                Vector3 pos;
                if (hasSpline)
                {
                    float3 p = perimeterSpline.EvaluatePosition(0, u);
                    pos = new Vector3(p.x, y, p.z);
                }
                else
                {
                    float angle = u * Mathf.PI * 2f;
                    pos = new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
                }

                Vector3 aim = (new Vector3(0f, 1.0f, 0f) - pos).normalized;
                GameObject pod = Instantiate(trussPodPrefab, pos, Quaternion.LookRotation(aim, Vector3.up), trussRoot);
                pod.name = $"TrussPod_{spec.tier}_{i:00}";
            }
        }
    }
}
