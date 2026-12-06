using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using PoBox.Fx;

namespace PoBox.Diag
{
    public enum ThermalLevel { Nominal = 0, Light = 1, Moderate = 2, Severe = 3, Critical = 4 }

    /// <summary>
    /// Automated adaptive performance and mobile thermal governor. Monitors rolling EWMA frame time
    /// plus Android's <c>PowerManager.getCurrentThermalStatus()</c> (zero external plugin required)
    /// and smoothly scales URP render scale, shadow distance, show-light density, and GPU VFX quality
    /// to keep long Career Cup and 8-boxer Melee sessions locked to the target frame rate.
    /// </summary>
    public class BroadcastQualityGovernor : MonoBehaviour
    {
        public static BroadcastQualityGovernor Instance { get; private set; }

        [Header("Frame-time targets")]
        [SerializeField] bool governorEnabled = true;
        [SerializeField] float targetFrameMs = 16.67f;
        [SerializeField] float stepDownThresholdMs = 19.0f;
        [SerializeField] float stepUpThresholdMs = 14.5f;
        [SerializeField] float adjustCooldownSeconds = 2.0f;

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

        float _cooldown;
        float _thermalPollTimer;
        float _authoredRenderScale = 1f;
        float _authoredShadowDistance = 24f;
        bool _capturedAuthored;

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject _powerManager;
#endif

        void Awake()
        {
            Instance = this;
            RollingFrameMs = targetFrameMs;
            CaptureAuthored();
            InitAndroidThermal();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            RestoreAuthored();
#if UNITY_ANDROID && !UNITY_EDITOR
            _powerManager?.Dispose();
            _powerManager = null;
#endif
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

        void RestoreAuthored()
        {
            if (!_capturedAuthored) return;
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                urp.renderScale = _authoredRenderScale;
                urp.shadowDistance = _authoredShadowDistance;
            }
        }

        void InitAndroidThermal()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    _powerManager = activity.Call<AndroidJavaObject>("getSystemService", "power");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BroadcastQualityGovernor] Thermal monitor unavailable: " + e.Message);
            }
#endif
        }

        void Update()
        {
            if (!governorEnabled) return;
            float dt = Time.unscaledDeltaTime;
            // Ignore single-frame load spikes (> 150 ms) so scene loads do not falsely degrade quality.
            if (dt > 0f && dt < 0.15f)
            {
                float ms = dt * 1000f;
                RollingFrameMs = Mathf.Lerp(RollingFrameMs, ms, 0.08f);
            }

            _thermalPollTimer += dt;
            if (_thermalPollTimer >= 3f)
            {
                _thermalPollTimer = 0f;
                PollThermalStatus();
            }

            _cooldown -= dt;
            if (_cooldown > 0f) return;

            int decision = EvaluateStep(RollingFrameMs, ThermalStatus, stepDownThresholdMs, stepUpThresholdMs);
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

        void PollThermalStatus()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_powerManager == null) return;
            try
            {
                int raw = _powerManager.Call<int>("getCurrentThermalStatus");
                ThermalStatus = (ThermalLevel)Mathf.Clamp(raw, 0, (int)ThermalLevel.Critical);
            }
            catch { /* Older API level without getCurrentThermalStatus */ }
#endif
        }

        void ApplyAdjustment(int direction)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (direction < 0)
            {
                CurrentRenderScale = Mathf.Max(minRenderScale, CurrentRenderScale - renderScaleStep);
                QualityTier = Mathf.Max(0, QualityTier - (ThermalStatus >= ThermalLevel.Severe ? 2 : 1));
            }
            else
            {
                CurrentRenderScale = Mathf.Min(maxRenderScale, CurrentRenderScale + renderScaleStep * 0.5f);
                if (CurrentRenderScale >= maxRenderScale - 0.01f)
                    QualityTier = Mathf.Min(3, QualityTier + 1);
            }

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
