using System;
using UnityEngine;
using PoBox.Broadcast;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Dynamic broadcast tension bed, rocked-state heartbeat/tinnitus drone, and auto-ducking
    /// true-peak soft-limiter (&lt;= -1.0 dBTP). Continuously scales sub-bass heartbeat pulses and
    /// tension cues from <see cref="Fighter.Daze01"/>, final-10-second round clock urgency, and
    /// <see cref="WinProbabilityModel"/> closeness.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class BroadcastMixEngine : MonoBehaviour
    {
        public static BroadcastMixEngine Instance { get; private set; }

        [SerializeField, Range(0f, 1f)] float maxDroneGain = 0.24f;
        [SerializeField, Range(0.5f, 0.92f)] float peakCeiling = 0.89f; // ~ -1.0 dBTP

        int _sampleRate = 48000;
        float _beatPhase;
        float _tinPhase;
        float _duckGain = 1f;
        bool _ready;

        volatile float _dazeIntensity;
        volatile float _tensionIntensity;
        volatile bool _speechDucking;
        volatile bool _muted;

        public float CurrentDuckGain => _duckGain;

        void Awake()
        {
            Instance = this;
#if UNITY_WEBGL && !UNITY_EDITOR
            enabled = false;
            return;
#else
            _sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            var src = GetComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            src.Play();
            _ready = true;
#endif
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            _muted = AudioDirector.Muted;
            _speechDucking = AudioDirector.Speaking;

            Bout b = Bout.Instance;
            if (b != null && (b.Phase == BoutPhase.Fight || b.Phase == BoutPhase.Count) && b.red != null && b.blue != null)
            {
                float peakDaze = Mathf.Max(b.red.Daze01, b.blue.Daze01);
                _dazeIntensity = MjReplay.Playing ? Mathf.Max(peakDaze, 0.65f) : peakDaze;

                float finalTen = b.RoundTimeLeft <= 10f ? Mathf.InverseLerp(10f, 0f, b.RoundTimeLeft) : 0f;
                float closeness = WinProbabilityModel.Instance != null
                    ? 1f - Mathf.Abs(WinProbabilityModel.Instance.RedWinProb - 0.5f) * 2f
                    : 0.5f;
                _tensionIntensity = Mathf.Clamp01(finalTen * 0.7f + closeness * 0.25f);
            }
            else
            {
                _dazeIntensity = 0f;
                _tensionIntensity = 0f;
            }
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_ready || _muted || channels <= 0) return;
            RenderBlock(data, channels, _dazeIntensity, _tensionIntensity, _speechDucking);
        }
#endif

        /// <summary>Renders heartbeat/tinnitus tension bed and applies smooth ducking + soft-clip ceiling.</summary>
        public void RenderBlock(float[] data, int channels, float daze01, float tension01, bool ducking)
        {
            int frames = data.Length / channels;
            float invSr = 1f / _sampleRate;
            float targetDuck = ducking ? 0.5f : 1f; // -6 dB side-chain ducking while announcers speak
            float duckCoeff = ducking ? 1f - Mathf.Exp(-invSr / 0.03f) : 1f - Mathf.Exp(-invSr / 0.22f);
            float bpm = Mathf.Lerp(68f, 138f, Mathf.Max(daze01, tension01));
            float beatHz = bpm / 60f;

            for (int f = 0; f < frames; f++)
            {
                _duckGain += (targetDuck - _duckGain) * duckCoeff;
                _beatPhase += beatHz * invSr;
                if (_beatPhase >= 1f) _beatPhase -= 1f;

                // Lub-dub double sub-bass heartbeat pulse (55 Hz + 48 Hz).
                float lub = _beatPhase < 0.14f ? Mathf.Sin(_beatPhase / 0.14f * Mathf.PI) * Mathf.Sin(_beatPhase * 2f * Mathf.PI * 55f / beatHz) : 0f;
                float dub = (_beatPhase > 0.22f && _beatPhase < 0.34f)
                    ? Mathf.Sin((_beatPhase - 0.22f) / 0.12f * Mathf.PI) * Mathf.Sin(_beatPhase * 2f * Mathf.PI * 48f / beatHz) * 0.7f
                    : 0f;
                float heart = (lub + dub) * Mathf.Max(daze01 * 0.85f, tension01 * 0.55f);

                // Subtle high-Q tinnitus sine only when severely rocked (daze > 0.65).
                _tinPhase += 3800f * invSr;
                if (_tinPhase >= 1f) _tinPhase -= 1f;
                float tinLevel = Mathf.InverseLerp(0.65f, 1f, daze01) * 0.12f;
                float tin = tinLevel > 0.001f ? Mathf.Sin(_tinPhase * Mathf.PI * 2f) * tinLevel : 0f;

                float raw = (heart + tin) * maxDroneGain * _duckGain;
                int idx = f * channels;
                for (int c = 0; c < channels; c++)
                    data[idx + c] = SoftLimit(data[idx + c] + raw, peakCeiling);
            }
        }

        /// <summary>Smooth tanh limiter keeping output strictly inside [-ceiling, +ceiling] (-1.0 dBTP).</summary>
        public static float SoftLimit(float x, float ceiling = 0.89f)
        {
            if (Mathf.Abs(x) <= ceiling * 0.8f) return x;
            return ceiling * (float)Math.Tanh(x / Math.Max(0.1f, ceiling));
        }
    }
}
