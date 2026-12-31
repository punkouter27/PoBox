using UnityEngine;
using PoBox.Fx;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Continuous modal ring-surface micro-acoustics synthesizer: models 4 hollow wooden ring-board
    /// resonant modes (58, 112, 184, 310 Hz), friction boot-scuff squeaks scaled by foot slip speed
    /// (<see cref="SimBus.FootStep"/>), and pitch-bending taut rope-cable twangs driven by
    /// <see cref="RopeFlex.Strain"/>.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class RingSurfaceAudio : MonoBehaviour
    {
        public static RingSurfaceAudio Instance { get; private set; }

        [SerializeField, Range(0f, 1f)] float masterGain = 0.26f;

        static readonly float[] BoardModesHz = { 58f, 112f, 184f, 310f };
        static readonly float[] BoardDecays = { 0.9993f, 0.9990f, 0.9985f, 0.9978f };

        int _sampleRate = 48000;
        uint _rng = 0x55AA33CCu;
        readonly float[] _mY1 = new float[4];
        readonly float[] _mY2 = new float[4];
        float _ropePhase;
        float _scuffY1, _scuffY2;
        bool _ready;

        volatile float _boardImpulse;
        volatile float _scuffEnv;
        volatile float _scuffSpeed;
        volatile float _ropeStrain;
        volatile bool _muted;

        void Awake()
        {
            Instance = this;
#if UNITY_WEBGL && !UNITY_EDITOR
            // WebAudio on WebGL does not support OnAudioFilterRead FMOD DSP callbacks.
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

        void OnEnable()
        {
            SimBus.FloorImpact += OnFloorImpact;
            SimBus.FootStep += OnFootStep;
        }

        void OnDisable()
        {
            SimBus.FloorImpact -= OnFloorImpact;
            SimBus.FootStep -= OnFootStep;
        }

        void OnFloorImpact(Vector3 point, float impulse)
        {
            _boardImpulse = Mathf.Clamp01(Mathf.Max(_boardImpulse, impulse / 95f));
        }

        void OnFootStep(Vector3 point, float speed)
        {
            if (speed < 1.2f) return;
            float k = Mathf.Clamp01((speed - 1.2f) / 4.5f);
            _scuffEnv = Mathf.Max(_scuffEnv, k);
            _scuffSpeed = k;
        }

        void Update()
        {
            _muted = AudioDirector.Muted;
            float dt = Time.unscaledDeltaTime;
            if (_scuffEnv > 0f) _scuffEnv = Mathf.Max(0f, _scuffEnv - dt * 8f);
            RopeFlex rope = FindAnyObjectByType<RopeFlex>();
            _ropeStrain = rope != null ? Mathf.Clamp01(rope.Strain / Mathf.Max(0.02f, rope.maxBow)) : 0f;
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_ready || _muted || channels <= 0) return;
            float imp = _boardImpulse;
            _boardImpulse = 0f;
            RenderBlock(data, channels, imp, _scuffEnv, _scuffSpeed, _ropeStrain);
        }
#endif

        /// <summary>Synthesizes one buffer of modal ring-board resonance, boot scuff, and rope twang.</summary>
        public void RenderBlock(float[] data, int channels, float floorImpulse, float scuffEnv, float scuffSpeed, float ropeStrain)
        {
            int frames = data.Length / channels;
            float invSr = 1f / _sampleRate;
            float ropeHz = Mathf.Lerp(78f, 162f, Mathf.Clamp01(ropeStrain));
            float scuffHz = Mathf.Lerp(1400f, 3400f, Mathf.Clamp01(scuffSpeed));

            for (int f = 0; f < frames; f++)
            {
                float exc = f == 0 ? floorImpulse * 1.4f : 0f;
                float board = 0f;
                for (int m = 0; m < 4; m++)
                {
                    float w0 = 2f * Mathf.PI * BoardModesHz[m] * invSr;
                    float r = BoardDecays[m];
                    float y = exc * (1f / (m + 1f)) + 2f * r * Mathf.Cos(w0) * _mY1[m] - r * r * _mY2[m];
                    _mY2[m] = _mY1[m];
                    _mY1[m] = y;
                    board += y * 0.45f;
                }

                float white = NextSigned(ref _rng);
                float scuff = scuffEnv > 0.02f
                    ? Bandpass(white, scuffHz, 4.5f, _sampleRate, ref _scuffY1, ref _scuffY2) * scuffEnv * 0.42f
                    : 0f;

                _ropePhase += ropeHz * invSr;
                if (_ropePhase >= 1f) _ropePhase -= 1f;
                float rope = ropeStrain > 0.12f
                    ? (Mathf.Sin(_ropePhase * Mathf.PI * 2f) + 0.35f * Mathf.Sin(_ropePhase * Mathf.PI * 4f)) * ropeStrain * 0.25f
                    : 0f;

                float sample = Mathf.Clamp((board + scuff + rope) * masterGain, -0.88f, 0.88f);
                int idx = f * channels;
                for (int c = 0; c < channels; c++)
                    data[idx + c] = Mathf.Clamp(data[idx + c] + sample, -0.95f, 0.95f);
            }
        }

        static float Bandpass(float x, float freqHz, float q, int sr, ref float y1, ref float y2)
        {
            float f = Mathf.Clamp(freqHz, 80f, sr * 0.4f);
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
