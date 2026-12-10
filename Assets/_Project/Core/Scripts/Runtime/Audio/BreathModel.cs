using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// One boxer's breathing, sample by sample (2026-12-09). Not a sine: a quick in-breath, a longer out-breath and a
    /// rest, each cycle its own length and strength. Fresh, a boxer breathes through the nose (narrow, high, quiet,
    /// now and then a sharp snort out); spent, through the mouth round the guard (broad, a dull resonance near 1 kHz),
    /// faster, ragged, catching its breath in two snatches and with a little voice in the out-breath. A punch's hiss
    /// (<see cref="Exhaled"/>) ends the out-breath and starts a quick in-breath; a body shot (<see cref="Winded"/>)
    /// holds the breath, then a gasp.
    ///
    /// Its own noise and filters, pure and seeded, so a test can render it without a scene. Not thread-shared: the
    /// audio thread renders, the main thread only sets <see cref="tired"/> and calls the two events (flags it reads).
    /// </summary>
    public sealed class BreathModel
    {
        enum Phase { Inhale, Exhale, Rest, Hold }

        /// <summary>How spent, 0 fresh .. 1 done. Set from the main thread.</summary>
        public volatile float tired;
        /// <summary>Output level at its loudest (spent, mid out-breath).</summary>
        public float gain = 0.16f;
        /// <summary>The voice's pitch, Hz, for the bit of voice a spent out-breath carries.</summary>
        public float f0 = 110f;
        /// <summary>The lungs against the reference body's (<see cref="HumanVoice.Lung"/>): bigger breathes slower and deeper.</summary>
        public float lung = 1f;

        readonly int _rate;
        uint _rng;
        Phase _phase = Phase.Rest;
        int _at, _len;
        float _amp = 1f, _wander;
        bool _mouth, _snort, _catch;
        int _catchAt;
        float _voicePhase;
        volatile bool _exhaled;
        volatile float _winded = -1f, _recover = -1f;
        Bp _noseIn, _noseOut, _mouthLo, _mouthHi, _gasp;
        float _lp;

        /// <summary>Cycles begun since this was made (for tests: how regular the breathing is).</summary>
        public int Cycles { get; private set; }
        /// <summary>Length of each in-breath begun, seconds, the last 64 (for tests).</summary>
        public readonly System.Collections.Generic.List<float> InhaleSeconds = new System.Collections.Generic.List<float>();

        public BreathModel(int sampleRate, uint seed)
        {
            _rate = Mathf.Max(8000, sampleRate);
            _rng = seed == 0 ? 0x9E3779B9u : seed;
            _noseIn = new Bp(2300f, 3.2f, _rate);
            _noseOut = new Bp(1500f, 2.6f, _rate);
            _mouthLo = new Bp(1000f, 1.6f, _rate);
            _mouthHi = new Bp(2600f, 3.5f, _rate);
            _gasp = new Bp(3200f, 4f, _rate);
            _len = (int)(0.5f * _rate * (0.5f + Rand01()));
        }

        /// <summary>A punch's hiss has just been let go: the out-breath is spent, a quick in-breath follows.</summary>
        public void Exhaled() => _exhaled = true;

        /// <summary>A body shot of <paramref name="force"/> 0..1 has driven the air out: hold, then gasp.</summary>
        public void Winded(float force) => _winded = Mathf.Clamp01(force);

        /// <summary>
        /// A combo has stopped and the air it spent is owed (<see cref="HumanVoice.AirDebt"/>): one big breath in of
        /// <paramref name="size"/> 0..1, longer and louder the more was owed, ragged (in two snatches) when large.
        /// </summary>
        public void Recover(float size) => _recover = Mathf.Clamp01(size);

        /// <summary>Adds the next <c>data.Length / channels</c> frames of breath to an interleaved buffer.</summary>
        public void Render(float[] data, int channels)
        {
            if (channels <= 0) return;
            int frames = data.Length / channels;
            float k = Mathf.Clamp01(tired);
            // Through the mouth past halfway spent, back through the nose under a third (not flickering between).
            if (!_mouth && k > 0.48f) _mouth = true;
            else if (_mouth && k < 0.34f) _mouth = false;
            for (int f = 0; f < frames; f++)
            {
                Advance(k);
                float s = Sample(k);
                int i = f * channels;
                for (int c = 0; c < channels; c++) data[i + c] += s;
            }
        }

        /// <summary>Effort tier index (0 fresh, 1 working, 2 spent) for WebGL pre-rendered breath loops.</summary>
        public static int TierFor(float tired) => tired < 0.42f ? 0 : tired < 0.74f ? 1 : 2;

        /// <summary>
        /// Renders a seamless, crossfaded mono loop of procedural breathing for platforms without
        /// <c>OnAudioFilterRead</c> (WebGL). Uses the same filter and rhythm model as live streaming.
        /// </summary>
        public static float[] RenderLoopSamples(int sampleRate, uint seed, float tired, float f0, float lung, float seconds = 2.8f, float gain = 0.16f)
        {
            int rate = Mathf.Max(8000, sampleRate);
            int frames = Mathf.Max(rate / 2, Mathf.RoundToInt(seconds * rate));
            int fade = Mathf.Min(frames / 8, (int)(0.03f * rate));
            var model = new BreathModel(rate, seed) { tired = Mathf.Clamp01(tired), f0 = f0, lung = lung, gain = gain };
            // Warm past the initial rest so the loop begins mid-rhythm.
            var warm = new float[rate / 2];
            model.Render(warm, 1);
            var raw = new float[frames + fade];
            model.Render(raw, 1);
            var loop = new float[frames];
            System.Array.Copy(raw, 0, loop, 0, frames);
            for (int i = 0; i < fade; i++)
            {
                float w = (i + 1f) / (fade + 1f);
                loop[i] = loop[i] * w + raw[frames + i] * (1f - w);
            }
            return loop;
        }

        void Advance(float k)
        {
            float wind = _winded;
            if (wind >= 0f)
            {
                _winded = -1f;
                Begin(Phase.Hold, Mathf.Lerp(0.3f, 0.9f, wind), k);
                _amp = Mathf.Lerp(1.3f, 2f, wind);        // the gasp after it
                _catch = false;
                return;
            }
            float owed = _recover;
            if (owed >= 0f)
            {
                _recover = -1f;
                if (_phase != Phase.Hold)
                {
                    // Paying the combo's air back: one deep pull, in two snatches when a lot was owed.
                    Begin(Phase.Inhale, Mathf.Lerp(0.3f, 0.75f, owed) * Mathf.Sqrt(lung), k);
                    NewCycle(k);
                    _amp = Mathf.Lerp(1.15f, 1.8f, owed);
                    _catch = owed > 0.6f;
                    _catchAt = (int)(_len * (0.4f + 0.15f * Rand01()));
                    return;
                }
            }
            if (_exhaled)
            {
                _exhaled = false;
                if (_phase != Phase.Hold) { Begin(Phase.Rest, 0.06f + 0.04f * Rand01(), k); _amp = 0.8f + 0.3f * k; }
            }
            if (++_at < _len) return;
            switch (_phase)
            {
                case Phase.Hold: Begin(Phase.Inhale, 0.22f, k); _catch = false; break;
                case Phase.Rest: Begin(Phase.Inhale, Period(k) * Mathf.Lerp(0.4f, 0.36f, k), k); NewCycle(k); break;
                case Phase.Inhale: Begin(Phase.Exhale, Period(k) * Mathf.Lerp(0.45f, 0.56f, k), k); _amp = Mathf.Min(_amp, 1.2f); _snort = !_mouth && Rand01() < 0.08f; if (_snort) _len = (int)(0.12f * _rate); break;
                default: Begin(Phase.Rest, Period(k) * Mathf.Lerp(0.15f, 0.08f, k), k); break;
            }
        }

        void NewCycle(float k)
        {
            Cycles++;
            if (InhaleSeconds.Count >= 64) InhaleSeconds.RemoveAt(0);
            InhaleSeconds.Add(_len / (float)_rate);
            // Each breath its own strength; a spent boxer's swing further.
            _amp = Mathf.Clamp(1f + (Rand01() * 2f - 1f) * Mathf.Lerp(0.15f, 0.4f, k), 0.4f, 1.6f);
            // Catching its breath: the in-breath in two snatches.
            _catch = k > 0.6f && Rand01() < 0.25f;
            _catchAt = (int)(_len * (0.35f + 0.2f * Rand01()));
        }

        /// <summary>Seconds a whole breath takes: about four fresh, under one spent, each one its own.</summary>
        float Period(float k) => Mathf.Lerp(4f, 0.9f, k) * Mathf.Pow(Mathf.Clamp(lung, 0.5f, 2f), 0.3f) * (1f + (Rand01() * 2f - 1f) * Mathf.Lerp(0.12f, 0.35f, k));

        void Begin(Phase p, float seconds, float k)
        {
            _phase = p;
            _at = 0;
            _len = Mathf.Max(16, (int)(seconds * _rate));
        }

        float Sample(float k)
        {
            float white = Rand01() * 2f - 1f;
            _wander += 0.0005f * ((Rand01() * 2f - 1f) - _wander);    // a slow drift in strength: no two moments alike
            float u = _at / (float)_len;
            float level = gain * Mathf.Lerp(0.12f, 1f, k) * _amp * (1f + 6f * _wander * k);
            float y = 0f;
            switch (_phase)
            {
                case Phase.Inhale:
                {
                    float env = Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(u)), 1.2f);
                    if (_catch)
                    {
                        // Two snatches with a stop between.
                        float c = _catchAt / (float)_len;
                        env = u < c ? Mathf.Sin(Mathf.PI * u / c) : Mathf.Sin(Mathf.PI * (u - c) / (1f - c)) * 0.85f;
                        env = Mathf.Max(0f, env);
                    }
                    float air = _mouth ? _mouthHi.Run(white) * 0.8f + _mouthLo.Run(white) * 0.4f : _noseIn.Run(white);
                    if (_amp > 1.25f) air += _gasp.Run(white) * 0.5f * (_amp - 1.25f);    // a gasp after a hold whistles
                    y = air * env * 0.65f;
                    break;
                }
                case Phase.Exhale:
                {
                    float env = Mathf.Min(1f, u / 0.08f) * Mathf.Pow(1f - u, 1.5f);
                    if (_snort) env *= 2.4f;
                    float air = _mouth ? _mouthLo.Run(white) + _mouthHi.Run(white) * 0.3f : _noseOut.Run(white) * 0.8f;
                    // A spent boxer's out-breath carries a little voice ("hah").
                    if (_mouth && k > 0.7f)
                    {
                        _voicePhase += f0 * (1f - 0.1f * u) / _rate;
                        _voicePhase -= Mathf.Floor(_voicePhase);
                        float buzz = 2f * _voicePhase - 1f;
                        _lp += 0.08f * (buzz - _lp);
                        air += _lp * 0.35f * (k - 0.7f) / 0.3f;
                    }
                    y = air * env;
                    break;
                }
                default:
                    // Rest and hold: the filters ring down, nothing new goes in.
                    _noseIn.Run(0f); _noseOut.Run(0f); _mouthLo.Run(0f); _mouthHi.Run(0f);
                    break;
            }
            return Mathf.Clamp(y * level * 3f, -0.9f, 0.9f);
        }

        float Rand01()
        {
            _rng ^= _rng << 13; _rng ^= _rng >> 17; _rng ^= _rng << 5;
            return (_rng & 0x00FFFFFFu) / 16777216f;
        }

        /// <summary>RBJ band-pass, constant peak gain.</summary>
        struct Bp
        {
            readonly float b0, b2, a1, a2;
            float x1, x2, y1, y2;

            public Bp(float hz, float q, int rate)
            {
                float w0 = 2f * Mathf.PI * Mathf.Min(hz, rate * 0.45f) / rate, alpha = Mathf.Sin(w0) / (2f * q), a0 = 1f + alpha;
                b0 = alpha / a0; b2 = -alpha / a0; a1 = -2f * Mathf.Cos(w0) / a0; a2 = (1f - alpha) / a0;
                x1 = x2 = y1 = y2 = 0f;
            }

            public float Run(float x)
            {
                float y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                return y;
            }
        }
    }
}
