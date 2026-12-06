using UnityEngine;
using UnityEngine.Rendering;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// "Lumen Lite"-style dynamic indirect illumination for Unity 6 URP: smoothly blends baked
    /// Adaptive Probe Volume (APV) lighting scenarios across broadcast phases (Walk-On blackout,
    /// Fight canvas bounce, Knockdown dramatic spot, Results celebration) with zero runtime
    /// raytracing cost. Falls back safely to ambient-equator tinting when APV scenarios are not baked.
    /// </summary>
    public class ArenaProbeScenarioBlender : MonoBehaviour
    {
        public static ArenaProbeScenarioBlender Instance { get; private set; }

        [Header("APV lighting scenario names (baked in Lighting window)")]
        [SerializeField] string walkOnScenario = "WalkOn";
        [SerializeField] string fightScenario = "Fight";
        [SerializeField] string knockdownScenario = "Knockdown";
        [SerializeField] string resultsScenario = "Results";
        [SerializeField, Range(0.1f, 8f)] float blendSpeed = 2.5f;
        [SerializeField, Range(1, 32)] int blendingCellsPerFrame = 8;

        [Header("Ambient fallback (when APV scenarios are unbaked)")]
        [SerializeField] bool fallbackAmbientTint = true;
        [SerializeField] Color walkOnAmbient = new Color(0.06f, 0.08f, 0.14f);
        [SerializeField] Color fightAmbient = new Color(0.24f, 0.23f, 0.22f);
        [SerializeField] Color knockdownAmbient = new Color(0.10f, 0.09f, 0.12f);
        [SerializeField] Color resultsAmbient = new Color(0.20f, 0.22f, 0.28f);

        string _activeScenario;
        string _targetScenario;
        float _blendFactor = 1f;
        Color _ambientFrom;
        Color _ambientTo;
        bool _apvAvailable;

        public string ActiveScenario => _targetScenario ?? fightScenario;
        public float BlendProgress => _blendFactor;

        void Awake()
        {
            Instance = this;
            _activeScenario = fightScenario;
            _targetScenario = fightScenario;
            _ambientFrom = RenderSettings.ambientLight;
            _ambientTo = fightAmbient;
            _apvAvailable = ProbeReferenceVolume.instance != null && ProbeReferenceVolume.instance.isInitialized;
            if (_apvAvailable)
                ProbeReferenceVolume.instance.numberOfCellsBlendedPerFrame = blendingCellsPerFrame;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable() => SimBus.PhaseChanged += OnPhaseChanged;
        void OnDisable() => SimBus.PhaseChanged -= OnPhaseChanged;

        void OnPhaseChanged(BoutPhase from, BoutPhase to) => SetTargetForPhase(to);

        /// <summary>Starts blending toward the lighting scenario mapped to <paramref name="phase"/>.</summary>
        public void SetTargetForPhase(BoutPhase phase)
        {
            string next;
            Color amb;
            switch (phase)
            {
                case BoutPhase.WalkOn:
                    next = walkOnScenario;
                    amb = walkOnAmbient;
                    break;
                case BoutPhase.Count:
                    next = knockdownScenario;
                    amb = knockdownAmbient;
                    break;
                case BoutPhase.Results:
                    next = resultsScenario;
                    amb = resultsAmbient;
                    break;
                default:
                    next = fightScenario;
                    amb = fightAmbient;
                    break;
            }
            if (next == _targetScenario) return;
            _activeScenario = _targetScenario ?? fightScenario;
            _targetScenario = next;
            _ambientFrom = RenderSettings.ambientLight;
            _ambientTo = amb;
            _blendFactor = 0f;
        }

        void Update()
        {
            if (_blendFactor >= 1f) return;
            _blendFactor = Mathf.Min(1f, _blendFactor + Time.unscaledDeltaTime * blendSpeed);
            float smooth = _blendFactor * _blendFactor * (3f - 2f * _blendFactor);

            if (_apvAvailable && ProbeReferenceVolume.instance != null && ProbeReferenceVolume.instance.isInitialized)
            {
                try
                {
                    ProbeReferenceVolume.instance.BlendLightingScenario(_targetScenario, smooth);
                }
                catch
                {
                    // Unbaked scenario name: seamlessly drop to ambient fallback without spamming errors.
                    _apvAvailable = false;
                }
            }

            if (!_apvAvailable && fallbackAmbientTint)
                RenderSettings.ambientLight = Color.Lerp(_ambientFrom, _ambientTo, smooth);
        }
    }
}
