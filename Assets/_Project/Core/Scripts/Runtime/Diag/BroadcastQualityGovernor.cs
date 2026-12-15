using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using PoBox.Fx;

namespace PoBox.Diag
{
    public enum ThermalLevel { Nominal = 0, Light = 1, Moderate = 2, Severe = 3, Critical = 4 }

    /// <summary>
    /// The one adaptive quality governor. Watches a rolling frame time and the phone's heat (Android's
    /// PowerManager thermal status and forecast headroom, read by <see cref="PerfTelemetry"/>) and steps the URP
    /// render scale, shadow distance and show-light density down when over budget or running hot, and back up
    /// once there is headroom and the phone has cooled. A phone heading for throttling (forecast headroom at
    /// <see cref="hotHeadroom"/>) steps down before the frame time shows it.
    ///
    /// Off in the editor unless <see cref="governInEditor"/> is set: it changes the pipeline asset, which in the
    /// editor is the one on disk (it is put back when the governor is destroyed).
    /// </summary>
    public class BroadcastQualityGovernor : MonoBehaviour
    {
        public static BroadcastQualityGovernor Instance { get; private set; }

        [Header("Frame-time targets")]
        [SerializeField] bool governorEnabled = true;
        [Tooltip("Lets the governor run in the editor, to watch it work (it changes the pipeline asset on disk until play stops).")]
        public bool governInEditor;
        [SerializeField] float targetFrameMs = 16.67f;
        [SerializeField] float stepDownThresholdMs = 19.0f;
        [SerializeField] float stepUpThresholdMs = 14.5f;
        [SerializeField] float adjustCooldownSeconds = 2.0f;

        [Header("Thermal forecast")]
        [Tooltip("Forecast thermal headroom (1 = the phone throttles) at which quality steps down whatever the frame time.")]
        [SerializeField] float hotHeadroom = 0.85f;
        [Tooltip("Forecast thermal headroom under which quality may step back up.")]
        [SerializeField] float coolHeadroom = 0.7f;

        [Header("URP scale bounds")]
        [SerializeField, Range(0.5f, 1f)] float minRenderScale = 0.65f;
        [SerializeField, Range(0.6f, 1f)] float maxRenderScale = 1.0f;
        [SerializeField] float renderScaleStep = 0.05f;
        [SerializeField] float minShadowDistance = 12f;
        [SerializeField] float maxShadowDistance = 28f;

        public float RollingFrameMs { get; private set; } = 16.67f;
        public ThermalLevel ThermalStatus { get; private set; } = ThermalLevel.Nominal;
        public float CurrentRenderScale { get; private set; } = 1f;
        public int QualityTier { get; private set; } = 3; // 3 = Full, 2 = Balanced, 1 = Cool, 0 = Thermal Saver
        /// <summary>Times quality has stepped down, and up, since play began.</summary>
        public int StepsDown { get; private set; }
        public int StepsUp { get; private set; }

        float _cooldown;
        float _authoredRenderScale = 1f;
        float _authoredShadowDistance = 24f;
        bool _capturedAuthored, _adjusted;
        float _testDownMs = -1f, _testUpMs = -1f;

        void Awake()
        {
            Instance = this;
            RollingFrameMs = targetFrameMs;
            CaptureAuthored();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            RestoreAuthored();
        }

        void CaptureAuthored()
        {
            if (_capturedAuthored) return;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                _authoredRenderScale = urp.renderScale;
                _authoredShadowDistance = urp.shadowDistance;
                CurrentRenderScale = _authoredRenderScale;
                maxRenderScale = Mathf.Min(maxRenderScale, _authoredRenderScale);
                maxShadowDistance = Mathf.Min(maxShadowDistance, _authoredShadowDistance);
                _capturedAuthored = true;
            }
        }

        /// <summary>Puts the pipeline's render scale and shadow distance back as authored (only if it ever changed them).</summary>
        public void RestoreAuthored()
        {
            if (!_capturedAuthored || !_adjusted) return;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                urp.renderScale = _authoredRenderScale;
                urp.shadowDistance = _authoredShadowDistance;
            }
            CurrentRenderScale = _authoredRenderScale;
            QualityTier = 3;
            if (ArenaShowLights.Instance != null) ArenaShowLights.Instance.QualityScale = 1f;
            _adjusted = false;
        }

        /// <summary>
        /// Dev hook (DevTools `governor on|off`): runs the governor in the editor against thresholds for a frame rate
        /// the editor cannot reach, so it has to act; off puts everything back.
        /// </summary>
        public void EditorStressTest(bool on, int fps = 240)
        {
            governInEditor = on;
            float budget = 1000f / Mathf.Max(15, fps);
            _testDownMs = on ? budget * 1.15f : -1f;
            _testUpMs = on ? budget * 0.8f : -1f;
            if (!on) RestoreAuthored();
        }

        void Update()
        {
            if (!governorEnabled || (Application.isEditor && !governInEditor)) return;
            float dt = Time.unscaledDeltaTime;
            // Ignore single-frame load spikes (> 150 ms) so scene loads do not falsely degrade quality.
            if (dt > 0f && dt < 0.15f)
            {
                float ms = dt * 1000f;
                RollingFrameMs = Mathf.Lerp(RollingFrameMs, ms, 0.08f);
            }

            ReadThermal(out float headroom);

            _cooldown -= dt;
            if (_cooldown > 0f) return;

            float downMs = _testDownMs > 0f ? _testDownMs : stepDownThresholdMs;
            float upMs = _testUpMs > 0f ? _testUpMs : stepUpThresholdMs;
            int decision = EvaluateStep(RollingFrameMs, ThermalStatus, downMs, upMs);
            // Still warm on the forecast: hold rather than step back up.
            if (decision > 0 && headroom >= coolHeadroom) decision = 0;
            if (decision != 0)
            {
                ApplyAdjustment(decision);
                _cooldown = adjustCooldownSeconds;
            }
        }

        /// <summary>Pure decision function (-1 step down, 0 hold, +1 step up) for deterministic testing.</summary>
        public static int EvaluateStep(float frameMs, ThermalLevel thermal, float downThresholdMs, float upThresholdMs)
        {
            if (thermal >= ThermalLevel.Moderate || frameMs > downThresholdMs) return -1;
            if (thermal <= ThermalLevel.Light && frameMs < upThresholdMs) return 1;
            return 0;
        }

        /// <summary>
        /// The phone's heat from <see cref="PerfTelemetry"/> (Android PowerManager status, clamped to
        /// <see cref="ThermalLevel"/>); a forecast headroom at <see cref="hotHeadroom"/> counts as at least Moderate.
        /// Not known (editor, desktop, no telemetry): Nominal, headroom -1.
        /// </summary>
        void ReadThermal(out float headroom)
        {
            PerfTelemetry perf = PerfTelemetry.Instance;
            headroom = perf != null ? perf.ThermalHeadroom : -1f;
            int status = perf != null ? perf.ThermalStatus : -1;
            ThermalLevel level = (ThermalLevel)Mathf.Clamp(status, 0, (int)ThermalLevel.Critical);
            if (headroom >= hotHeadroom && level < ThermalLevel.Moderate) level = ThermalLevel.Moderate;
            ThermalStatus = level;
        }

        void ApplyAdjustment(int direction)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (direction < 0)
            {
                if (CurrentRenderScale <= minRenderScale && QualityTier == 0) return;
                CurrentRenderScale = Mathf.Max(minRenderScale, CurrentRenderScale - renderScaleStep);
                QualityTier = Mathf.Max(0, QualityTier - (ThermalStatus >= ThermalLevel.Severe ? 2 : 1));
                StepsDown++;
            }
            else
            {
                if (CurrentRenderScale >= maxRenderScale && QualityTier == 3) return;
                CurrentRenderScale = Mathf.Min(maxRenderScale, CurrentRenderScale + renderScaleStep * 0.5f);
                if (CurrentRenderScale >= maxRenderScale - 0.01f)
                    QualityTier = Mathf.Min(3, QualityTier + 1);
                StepsUp++;
            }

            _adjusted = true;
            if (urp != null)
            {
                urp.renderScale = CurrentRenderScale;
                float t = QualityTier / 3f;
                urp.shadowDistance = Mathf.Lerp(minShadowDistance, maxShadowDistance, t);
            }

            if (ArenaShowLights.Instance != null)
                ArenaShowLights.Instance.QualityScale = QualityTier / 3f;
        }
    }
}
