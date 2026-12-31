using System;
using System.Runtime.InteropServices;
using UnityEngine;
using PoBox.Fx;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Real-time spatial granular audio synthesizer ("MetaSounds Grain Player" equivalent in Unity DSP):
    /// generates non-repeating Hann-windowed grain clouds for living crowd roar textures, rope-strain
    /// friction creaks, 3D velocity-scaled glove whooshes, canvas scuffs, and time-stretched slow-motion
    /// impact swells synced to <see cref="SpeedControl"/> and <see cref="MjReplay"/>. Runs lock-free in
    /// <c>OnAudioFilterRead</c> on Android/Desktop and drives a WebAudio bridge on WebGL.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class GranularAudioEngine : MonoBehaviour
    {
        public static GranularAudioEngine Instance { get; private set; }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern void PoBoxGranular_Update(float crowdLevel, float ropeStrain, float timeStretch, float impactBurst, float whooshBurst, int muted);
#endif

        struct Grain
        {
            public bool active;
            public float pos;
            public float step;
            public float duration;
            public float age;
            public float gain;
            public float pan;
            public int sourceKind; // 0 = crowd bed, 1 = rope creak, 2 = slow-mo impact sub, 3 = glove whoosh, 4 = canvas scuff
        }

        [Header("Granular cloud tuning")]
        [SerializeField, Range(0f, 1f)] float masterGain = 0.28f;
        [SerializeField, Range(8, 48)] int maxGrains = 32;
        [SerializeField] float crowdGrainDuration = 0.085f;
        [SerializeField] float ropeGrainDuration = 0.045f;
        [SerializeField] float slowMoPitchFloor = 0.55f;

        const int SourceTableSamples = 16384;
        float[] _crowdSource;
        float[] _ropeSource;
        float[] _impactSource;
        float[] _whooshSource;
        float[] _scuffSource;
        Grain[] _grains;
        int _sampleRate = 48000;
        uint _rng = 0xC0FFEE42u;
        float _spawnAccum;
        float _ropeAccum;
        bool _ready;
        RopeFlex _cachedRope;
        float _nextRopeLookupAt;

        // Main-thread -> audio-thread volatile snapshot (lock-free single-writer).
        volatile float _crowdLevel;
        volatile float _ropeStrain;
        volatile float _timeStretch = 1f;
        volatile float _impactBurst;
        volatile float _whooshBurst;
        volatile float _whooshPan;
        volatile float _scuffBurst;
        volatile float _scuffPan;
        volatile bool _muted;

        public float ActiveTimeStretch => _timeStretch;

        void Awake()
        {
            Instance = this;
            _cachedRope = FindAnyObjectByType<RopeFlex>();
#if UNITY_WEBGL && !UNITY_EDITOR
            // On WebGL, Update() drives PoBoxGranularAudio.jslib natively via WebAudio.
            _ready = false;
            return;
#else
            _sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            BuildSourceTables();
            _grains = new Grain[maxGrains];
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
            SimBus.Hit += OnHit;
            SimBus.PunchThrown += OnPunch;
            SimBus.FootStep += OnFootStep;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.PunchThrown -= OnPunch;
            SimBus.FootStep -= OnFootStep;
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse < 10f) return;
            _impactBurst = Mathf.Clamp01(Mathf.Max(_impactBurst, e.impulse / 22f));
        }

        void OnPunch(Fighter f, PunchType type, int hand)
        {
            if (f == null) return;
            _whooshPan = WorldPan(f.transform.position);
            float power = type == PunchType.Hook || type == PunchType.Uppercut ? 0.95f : 0.65f;
            _whooshBurst = Mathf.Clamp01(Mathf.Max(_whooshBurst, power));
        }

        void OnFootStep(Vector3 point, float speed)
        {
            if (speed < 1.5f) return;
            _scuffPan = WorldPan(point);
            _scuffBurst = Mathf.Clamp01(Mathf.Max(_scuffBurst, (speed - 1.5f) / 4.0f));
        }

        static float WorldPan(Vector3 worldPos)
        {
            Camera cam = Camera.main;
            if (cam == null) return 0f;
            Vector3 toTarget = worldPos - cam.transform.position;
            float rightDot = Vector3.Dot(toTarget.normalized, cam.transform.right);
            return Mathf.Clamp(rightDot * 0.85f, -0.85f, 0.85f);
        }

        void Update()
        {
            _muted = AudioDirector.Muted;
            float excite = CrowdExcitement.Instance != null ? CrowdExcitement.Instance.Value : 0f;
            _crowdLevel = Mathf.Clamp01(excite * 0.85f + ArenaMood.Burst * 0.45f);

            // Cached RopeFlex reference (eliminates per-frame FindAnyObjectByType scene scan).
            if (_cachedRope == null && Time.unscaledTime >= _nextRopeLookupAt)
            {
                _cachedRope = FindAnyObjectByType<RopeFlex>();
                _nextRopeLookupAt = Time.unscaledTime + 2f;
            }
            float strain = _cachedRope != null ? Mathf.Clamp01(_cachedRope.Strain / Mathf.Max(0.02f, _cachedRope.maxBow)) : 0f;
            _ropeStrain = strain;

            float scale = MjReplay.Playing ? 0.5f : SpeedControl.CurrentScale;
            _timeStretch = Mathf.Clamp(scale, 0.25f, 4f);
            float dt = Time.unscaledDeltaTime;
            if (_impactBurst > 0f) _impactBurst = Mathf.Max(0f, _impactBurst - dt * 2.5f);
            if (_whooshBurst > 0f) _whooshBurst = Mathf.Max(0f, _whooshBurst - dt * 4.2f);
            if (_scuffBurst > 0f) _scuffBurst = Mathf.Max(0f, _scuffBurst - dt * 5.0f);

#if UNITY_WEBGL && !UNITY_EDITOR
            PoBoxGranular_Update(_crowdLevel, _ropeStrain, _timeStretch, _impactBurst, _whooshBurst, _muted ? 1 : 0);
#endif
        }

        void BuildSourceTables()
        {
            _crowdSource = new float[SourceTableSamples];
            _ropeSource = new float[SourceTableSamples];
            _impactSource = new float[SourceTableSamples];
            _whooshSource = new float[SourceTableSamples];
            _scuffSource = new float[SourceTableSamples];
            uint seed = 0x7A3195B3u;
            float lp1 = 0f, lp2 = 0f, hp = 0f, prevW = 0f;
            for (int i = 0; i < SourceTableSamples; i++)
            {
                float t = i / (float)_sampleRate;
                float u = i / (float)(SourceTableSamples - 1);
                float white = NextSigned(ref seed);
                // Band-limited warm crowd noise + subtle vocal formants.
                lp1 += (white - lp1) * 0.14f;
                lp2 += (lp1 - lp2) * 0.08f;
                hp = 0.86f * (hp + white - prevW);
                prevW = white;
                float formant = Mathf.Sin(2f * Mathf.PI * 340f * t) * 0.12f + Mathf.Sin(2f * Mathf.PI * 690f * t) * 0.08f;
                _crowdSource[i] = Mathf.Clamp((lp1 - lp2 * 0.5f) * 2.2f + formant * lp1, -1f, 1f);

                // Hemp/canvas rope creak: stick-slip sawtooth pulses modulated by noise.
                float stickSlip = Mathf.Sin(2f * Mathf.PI * (95f + 35f * Mathf.Sin(18f * t)) * t);
                _ropeSource[i] = Mathf.Clamp(stickSlip * (0.6f + 0.4f * lp1), -1f, 1f);

                // Low-end slow-mo punch thud table.
                float env = Mathf.Exp(-t * 9f);
                _impactSource[i] = Mathf.Sin(2f * Mathf.PI * (65f - 25f * Mathf.Min(1f, t * 4f)) * t) * env;

                // Aerodynamic glove-whoosh: bell-shaped filtered air shear sweep.
                float whooshEnv = Mathf.Sin(u * Mathf.PI);
                _whooshSource[i] = Mathf.Clamp((lp1 * 1.4f + hp * 0.35f) * whooshEnv, -1f, 1f);

                // Canvas shoe scuff: crisp high-passed gritty friction burst.
                _scuffSource[i] = Mathf.Clamp(hp * (0.7f + 0.3f * Mathf.Sin(2f * Mathf.PI * 190f * t)), -1f, 1f);
            }
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_ready || _muted || channels <= 0) return;
            RenderBlock(data, channels, _crowdLevel, _ropeStrain, _timeStretch, _impactBurst);
        }
#endif

        /// <summary>Synthesizes one interleaved PCM buffer of granular output (callable in unit tests).</summary>
        public void RenderBlock(float[] data, int channels, float crowdLevel, float ropeStrain, float timeStretch, float impactBurst)
        {
            if (_crowdSource == null) BuildSourceTables();
            if (_grains == null || _grains.Length == 0) _grains = new Grain[Mathf.Max(8, maxGrains)];

            int frames = data.Length / channels;
            float invSr = 1f / _sampleRate;
            float crowdRate = 18f + crowdLevel * 55f;
            float pitchMul = timeStretch < 0.99f
                ? Mathf.Lerp(slowMoPitchFloor, 1f, Mathf.InverseLerp(0.25f, 1f, timeStretch))
                : Mathf.Lerp(1f, 1.2f, Mathf.InverseLerp(1f, 4f, timeStretch));

            for (int f = 0; f < frames; f++)
            {
                if (crowdLevel > 0.03f)
                {
                    _spawnAccum += crowdRate * invSr;
                    if (_spawnAccum >= 1f)
                    {
                        _spawnAccum -= 1f;
                        SpawnGrain(0, crowdGrainDuration / Mathf.Max(0.4f, timeStretch), pitchMul * (0.92f + 0.16f * Next01(ref _rng)), crowdLevel * 0.45f, (Next01(ref _rng) * 2f - 1f) * 0.7f);
                    }
                }

                if (ropeStrain > 0.08f)
                {
                    _ropeAccum += (8f + ropeStrain * 32f) * invSr;
                    if (_ropeAccum >= 1f)
                    {
                        _ropeAccum -= 1f;
                        SpawnGrain(1, ropeGrainDuration, (0.8f + 0.5f * ropeStrain) * pitchMul, ropeStrain * 0.35f, (Next01(ref _rng) * 2f - 1f) * 0.55f);
                    }
                }

                if (f == 0)
                {
                    if (impactBurst > 0.35f)
                        SpawnGrain(2, 0.18f / Mathf.Max(0.35f, timeStretch), pitchMul * 0.75f, impactBurst * 0.6f, 0f);
                    if (_whooshBurst > 0.35f)
                        SpawnGrain(3, 0.09f / Mathf.Max(0.45f, timeStretch), pitchMul * (1.0f + 0.35f * _whooshBurst), _whooshBurst * 0.42f, _whooshPan);
                    if (_scuffBurst > 0.25f)
                        SpawnGrain(4, 0.055f / Mathf.Max(0.5f, timeStretch), pitchMul * (0.9f + 0.3f * _scuffBurst), _scuffBurst * 0.32f, _scuffPan);
                }

                float outL = 0f, outR = 0f;
                for (int g = 0; g < _grains.Length; g++)
                {
                    if (!_grains[g].active) continue;
                    ref Grain gr = ref _grains[g];
                    gr.age += invSr;
                    if (gr.age >= gr.duration)
                    {
                        gr.active = false;
                        continue;
                    }

                    float u = gr.age / gr.duration;
                    // Smooth Hann window prevents clicks on grain start/end.
                    float win = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * u));
                    float[] table = gr.sourceKind switch
                    {
                        0 => _crowdSource,
                        1 => _ropeSource,
                        2 => _impactSource,
                        3 => _whooshSource,
                        _ => _scuffSource,
                    };
                    int idx = ((int)gr.pos) & (SourceTableSamples - 1);
                    float sample = table[idx] * win * gr.gain;
                    gr.pos += gr.step;
                    if (gr.pos >= SourceTableSamples) gr.pos -= SourceTableSamples;

                    float lGain = 0.5f * (1f - gr.pan);
                    float rGain = 0.5f * (1f + gr.pan);
                    outL += sample * lGain;
                    outR += sample * rGain;
                }

                outL = Mathf.Clamp(outL * masterGain, -0.95f, 0.95f);
                outR = Mathf.Clamp(outR * masterGain, -0.95f, 0.95f);

                int baseIdx = f * channels;
                if (channels == 1)
                {
                    data[baseIdx] = Mathf.Clamp(data[baseIdx] + (outL + outR) * 0.5f, -1f, 1f);
                }
                else
                {
                    data[baseIdx] = Mathf.Clamp(data[baseIdx] + outL, -1f, 1f);
                    data[baseIdx + 1] = Mathf.Clamp(data[baseIdx + 1] + outR, -1f, 1f);
                }
            }
        }

        void SpawnGrain(int kind, float duration, float step, float gain, float pan)
        {
            for (int i = 0; i < _grains.Length; i++)
            {
                if (_grains[i].active) continue;
                _grains[i] = new Grain
                {
                    active = true,
                    pos = (kind == 2 || kind == 3) ? 0f : Next01(ref _rng) * (SourceTableSamples - 1),
                    step = Mathf.Clamp(step, 0.2f, 3f),
                    duration = Mathf.Clamp(duration, 0.015f, 0.45f),
                    age = 0f,
                    gain = gain,
                    pan = Mathf.Clamp(pan, -0.9f, 0.9f),
                    sourceKind = kind,
                };
                return;
            }
        }

        static float Next01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777216f;
        }

        static float NextSigned(ref uint state) => Next01(ref state) * 2f - 1f;
    }
}
