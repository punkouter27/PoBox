using UnityEngine;
using PoBox.Broadcast;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Camera-cut-aware arena acoustics controller. Tracks <see cref="Camera.main"/> distance to the
    /// ring center and active broadcast phase to smoothly adapt hall reverb decay, dry/wet balance,
    /// high-frequency air absorption, and ringside close-mic presence across shots (Wide vs. Overhead
    /// vs. Impact/Shoulder close-ups). Auto-detects hardware spatializer plugins when installed.
    /// </summary>
    public class ArenaAcoustics : MonoBehaviour
    {
        public static ArenaAcoustics Instance { get; private set; }

        public struct AcousticPreset
        {
            public float decayTime;
            public float reverbLevelMb;
            public float dryLevelMb;
            public float lowPassHz;
        }

        [Header("Ring reference")]
        [SerializeField] Vector3 ringCentre = new Vector3(0f, 1.2f, 0f);
        [SerializeField] float closeMicDistance = 3.2f;
        [SerializeField] float wideHallDistance = 10.5f;
        [SerializeField] float smoothSpeed = 6f;

        [Header("Optional filters on AudioListener / arena bus")]
        [SerializeField] AudioReverbFilter reverbFilter;
        [SerializeField] AudioLowPassFilter lowPassFilter;

        public float Proximity01 { get; private set; }
        public float CurrentDecaySeconds { get; private set; } = 1.2f;
        public float CurrentLowPassHz { get; private set; } = 18000f;
        public bool HasSpatializerPlugin { get; private set; }

        void Awake()
        {
            Instance = this;
#if UNITY_WEBGL && !UNITY_EDITOR
            HasSpatializerPlugin = false;
            // FMOD AudioReverbFilter/AudioLowPassFilter DSPs are unsupported on WebGL WebAudio.
            if (TryGetComponent(out AudioReverbFilter rf)) rf.enabled = false;
            if (TryGetComponent(out AudioLowPassFilter lpf)) lpf.enabled = false;
            reverbFilter = null;
            lowPassFilter = null;
#else
            HasSpatializerPlugin = !string.IsNullOrEmpty(AudioSettings.GetSpatializerPluginName());
            if (reverbFilter == null) reverbFilter = GetComponent<AudioReverbFilter>();
            if (lowPassFilter == null) lowPassFilter = GetComponent<AudioLowPassFilter>();
#endif
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Computes arena acoustic parameters from camera distance and bout phase.</summary>
        public static AcousticPreset Evaluate(float distanceMeters, float closeDist, float wideDist, BoutPhase phase)
        {
            float far01 = Mathf.InverseLerp(closeDist, wideDist, distanceMeters);
            if (phase == BoutPhase.WalkOn || phase == BoutPhase.Results)
                far01 = Mathf.Max(far01, 0.72f);

            return new AcousticPreset
            {
                decayTime = Mathf.Lerp(0.38f, 1.85f, far01),
                reverbLevelMb = Mathf.Lerp(-1600f, -350f, far01),
                dryLevelMb = Mathf.Lerp(0f, -220f, far01),
                lowPassHz = Mathf.Lerp(21000f, 11500f, far01),
            };
        }

        void LateUpdate()
        {
            Camera cam = BroadcastDirector.Instance != null && BroadcastDirector.Instance.mainCamera != null
                ? BroadcastDirector.Instance.mainCamera
                : Camera.main;
            if (cam == null) return;

            float dist = Vector3.Distance(cam.transform.position, ringCentre);
            Proximity01 = 1f - Mathf.InverseLerp(closeMicDistance, wideHallDistance, dist);
            BoutPhase phase = Bout.Instance != null ? Bout.Instance.Phase : BoutPhase.Fight;
            AcousticPreset target = Evaluate(dist, closeMicDistance, wideHallDistance, phase);

            float k = Mathf.Clamp01(Time.unscaledDeltaTime * smoothSpeed);
            CurrentDecaySeconds = Mathf.Lerp(CurrentDecaySeconds, target.decayTime, k);
            CurrentLowPassHz = Mathf.Lerp(CurrentLowPassHz, target.lowPassHz, k);

            if (reverbFilter != null)
            {
                reverbFilter.reverbPreset = AudioReverbPreset.User;
                reverbFilter.decayTime = CurrentDecaySeconds;
                reverbFilter.reverbLevel = Mathf.Lerp(reverbFilter.reverbLevel, target.reverbLevelMb, k);
                reverbFilter.dryLevel = Mathf.Lerp(reverbFilter.dryLevel, target.dryLevelMb, k);
            }

            if (lowPassFilter != null)
                lowPassFilter.cutoffFrequency = CurrentLowPassHz;
        }
    }
}
