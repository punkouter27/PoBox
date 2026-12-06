using System;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Low-latency continuous procedural glove air-whoosh and fatigue-scaled respiration synthesizer.
    /// Sweeps dual resonant bandpass noise continuously on punch throws (Doppler air-whip) and scales
    /// inhalation/exhalation cadence and airway turbulence smoothly with <see cref="Fighter.Stamina"/>.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class BreathAndWhooshSynth : MonoBehaviour
    {
        public static BreathAndWhooshSynth Instance { get; private set; }

        [SerializeField, Range(0f, 1f)] float whooshGain = 0.34f;
        [SerializeField, Range(0f, 1f)] float breathGain = 0.16f;

        int _sampleRate = 48000;
        uint _rng = 0x91827364u;
        float _wY1, _wY2, _bY1, _bY2;
        float _breathPhase;
        bool _ready;

        volatile float _whooshEnv;
        volatile float _whooshSpeed; // 0..1 normalized glove speed
        volatile float _fatigue;     // 0 fresh .. 1 exhausted
        volatile bool _muted;

        void Awake()
        {
            Instance = this;
            _sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            var src = GetComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            if (Application.platform != RuntimePlatform.WebGLPlayer) src.Play();
            _ready = true;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable() => SimBus.PunchThrown += OnPunchThrown;
        void OnDisable() => SimBus.PunchThrown -= OnPunchThrown;

        void OnPunchThrown(Fighter f, PunchType type, int hand)
        {
            float weight = type == PunchType.Hook || type == PunchType.Uppercut ? 1f : type == PunchType.Cross ? 0.85f : 0.6f;
            _whooshEnv = Mathf.Max(_whooshEnv, weight);
            _whooshSpeed = weight;
        }

        void Update()
        {
            _muted = AudioDirector.Muted;
            float dt = Time.unscaledDeltaTime;
            if (_whooshEnv > 0f) _whooshEnv = Mathf.Max(0f, _whooshEnv - dt * 5.2f);

            Bout b = Bout.Instance;
            if (b != null && b.Phase == BoutPhase.Fight && b.red != null && b.blue != null)
            {
                float fRed = 1f - Mathf.Clamp01(b.red.Stamina);
                float fBlue = 1f - Mathf.Clamp01(b.blue.Stamina);
                _fatigue = Mathf.Max(fRed, fBlue);
            }
            else
            {
                _fatigue = 0f;
            }
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_ready || _muted || channels <= 0) return;
            RenderBlock(data, channels, _whooshEnv, _whooshSpeed, _fatigue);
        }

        /// <summary>Renders one interleaved stereo/mono buffer of continuous whoosh + breath Foley.</summary>
        public void RenderBlock(float[] data, int channels, float whooshEnv, float whooshSpeed, float fatigue)
        {
            int frames = data.Length / channels;
            float invSr = 1f / _sampleRate;
            float breathHz = Mathf.Lerp(0.35f, 1.15f, Mathf.Clamp01(fatigue));
            float whooshFreq = Mathf.Lerp(380f, 1850f, Mathf.Clamp01(whooshSpeed * whooshEnv));
            float breathFreq = Mathf.Lerp(620f, 1180f, Mathf.Clamp01(fatigue));

            for (int f = 0; f < frames; f++)
            {
                float white = NextSigned(ref _rng);
                float whoosh = whooshEnv > 0.01f
                    ? Bandpass(white, whooshFreq, 2.2f, _sampleRate, ref _wY1, ref _wY2) * whooshEnv * whooshGain
                    : 0f;

                _breathPhase += breathHz * invSr;
                if (_breathPhase >= 1f) _breathPhase -= 1f;
                float breathCycle = Mathf.Pow(Mathf.Sin(_breathPhase * Mathf.PI), 2f);
                float breath = fatigue > 0.12f
                    ? Bandpass(white, breathFreq, 3.6f, _sampleRate, ref _bY1, ref _bY2) * breathCycle * fatigue * breathGain
                    : 0f;

                float sample = Mathf.Clamp(whoosh + breath, -0.88f, 0.88f);
                int idx = f * channels;
                for (int c = 0; c < channels; c++)
                    data[idx + c] = Mathf.Clamp(data[idx + c] + sample, -0.95f, 0.95f);
            }
        }

        static float Bandpass(float x, float freqHz, float q, int sr, ref float y1, ref float y2)
        {
            float f = Mathf.Clamp(freqHz, 60f, sr * 0.4f);
            float w0 = 2f * Mathf.PI * f / sr;
            float r = Mathf.Clamp(1f - (w0 / Mathf.Max(0.8f, q)) * 0.5f, 0.25f, 0.99f);
            float y = (1f - r) * x + 2f * r * Mathf.Cos(w0) * y1 - r * r * y2;
            y2 = y1; y1 = y;
            return y;
        }

        static float NextSigned(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return ((s & 0x00FFFFFFu) / 8388608f) - 1f;
        }
    }
}
