using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// Sounds built at load from what makes them, not recorded (2026-10-31): a punch is a leather slap (a burst of noise
    /// as long as the glove is in contact) over the modes of what it hit (a skull rings high and short, a trunk is a
    /// low, longer cavity thud); a block is padding on padding, muffled; the bell is struck brass, a few inharmonic
    /// partials that beat; the ring floor is sprung boards under canvas, a low boom with a rattle. Each kind is a bank
    /// of variants, harder ones lower and longer, picked by how hard the hit was, so no two in a row are the same.
    /// Plain AudioClip.Create, so it plays on every platform (WebGL included).
    /// </summary>
    public static class ImpactSynth
    {
        public static int Rate = 44100;
        public const int Hardness = 4;          // banks run soft to hard
        public const int PerHardness = 3;       // variants a step

        public static AudioClip[] Head, Body, Block, Floor, Step;
        public static AudioClip Bell, BellEnd, CrowdOoh, CrowdBoo, CrowdRoar, DazeRing;
        /// <summary>The reactive crowd's roar layer (2026-11-25): a seamless loop of a cheering hall.</summary>
        public static AudioClip CrowdRoarLoop;
        static bool _built;

        /// <summary>
        /// Makes every bank. <paramref name="contactBanks"/> false skips the fixed punch, block and floor banks, for a
        /// director that plays the modal ones (<see cref="BuildModal"/>) instead.
        /// </summary>
        public static void Build(bool contactBanks = true)
        {
            if (_built) return;
            _built = true;
            var rng = new System.Random(20261031);
            if (contactBanks)
            {
                Head = Bank("Synth Head", rng, (h, r) => Punch(r, h, head: true));
                Body = Bank("Synth Body", rng, (h, r) => Punch(r, h, head: false));
                Block = Bank("Synth Block", rng, BlockHit);
                Floor = Bank("Synth Floor", rng, FloorHit);
            }
            Step = Bank("Synth Step", rng, StepHit);
            Bell = Clip("Synth Bell", BellStrikes(new System.Random(7), 1));
            BellEnd = Clip("Synth Bell End", BellStrikes(new System.Random(8), 3));
            // A few thousand people, as a few dozen voices on the one vowel: the "ooh" of a near miss rises and falls,
            // the boo of a stalled fight sinks and drags.
            CrowdOoh = Clip("Synth Crowd Ooh", Crowd(new System.Random(9), 48, 1.3f, rise: true));
            CrowdBoo = Clip("Synth Crowd Boo", Crowd(new System.Random(10), 40, 2.2f, rise: false));
            CrowdRoar = Clip("Synth Crowd Roar", CrowdRoarSwell(new System.Random(11), 56, 2.4f));
            DazeRing = Clip("Synth Daze Ring", DazeTinnitus(2.2f));
            CrowdRoarLoop = Clip("Synth Crowd Roar Loop", RoarLoop(new System.Random(12), 72, 4f), fadeTail: false);
            // The layer under a hit you feel more than hear (2026-12-10): its own seed, so the banks above are unchanged.
            Thump = Bank("Synth Thump", new System.Random(13), ThumpHit);
        }

        /// <summary>The sub layer of a hit (2026-12-10): a short sine under 100 Hz, sinking as it goes, lower and longer the harder.</summary>
        public static AudioClip[] Thump;

        static float[] ThumpHit(float hard, System.Random rng)
        {
            float len = Mathf.Lerp(0.14f, 0.26f, hard);
            var o = new float[(int)(len * Rate)];
            float f0 = Mathf.Lerp(88f, 58f, hard) * Jitter(rng, 0.06f), tau = Mathf.Lerp(0.045f, 0.1f, hard), phase = 0f;
            for (int i = 0; i < o.Length; i++)
            {
                float t = i / (float)Rate;
                // A chest or a belly pushed in: the pitch drops a quarter over the first 60 ms.
                float f = f0 * Mathf.Lerp(1f, 0.75f, Mathf.Clamp01(t / 0.06f));
                phase += 2f * Mathf.PI * f / Rate;
                o[i] = Mathf.Sin(phase) * Mathf.Min(1f, t / 0.003f) * Mathf.Exp(-t / tau);
            }
            return o;
        }

        // ------------------------------------------------------------ modal impacts (2026-11-25)

        static ModalBank[] _modal;
        static ImpactModalSettings _modalFrom;

        /// <summary>True once <see cref="BuildModal"/> has rendered a settings asset's banks.</summary>
        public static bool HasModal => _modal != null;

        /// <summary>
        /// Renders the modal banks of <paramref name="settings"/>, one per <see cref="ContactKind"/>: for each, the
        /// body at <c>levels</c> force steps and the crack at as many speed steps, <c>variants</c> of each. At load;
        /// the same asset again is a no-op.
        /// </summary>
        public static void BuildModal(ImpactModalSettings settings)
        {
            if (settings == null || settings == _modalFrom) return;
            _modalFrom = settings;
            int levels = Mathf.Max(1, settings.levels), variants = Mathf.Max(1, settings.variants);
            var rng = new System.Random(settings.seed);
            var kinds = (ContactKind[])System.Enum.GetValues(typeof(ContactKind));
            _modal = new ModalBank[kinds.Length];
            // Rendered at the asset's own rate (half by default): a punch carries nothing above 8 kHz, and on WebGL
            // and the phone that is half the memory and half the work at load. The other banks keep 44.1 kHz.
            int saved = Rate;
            Rate = Mathf.Clamp(settings.sampleRate, 8000, 44100);
            try
            {
                foreach (ContactKind kind in kinds)
                {
                    ModalContactSet set = settings.For(kind) ?? new ModalContactSet();
                    var bodies = new AudioClip[levels * variants];
                    for (int h = 0; h < levels; h++)
                        for (int v = 0; v < variants; v++)
                        {
                            float k = (h + 0.5f) / levels;
                            // The crack is in the body now (ContactSynth drives both from one pulse), so there are no
                            // separate crack clips: the bank is picked by force and its speed taken as the same step.
                            bodies[h * variants + v] = Clip($"Modal {kind} body {h}.{v}", ContactSynth.Render(set, new ContactSynth.Params(k, k), rng, Rate));
                        }
                    AudioClip[] cracks = null;
                    _modal[(int)kind] = new ModalBank(set, bodies, cracks, levels, variants);
                }
            }
            finally { Rate = saved; }
        }

        /// <summary>
        /// The modal sound of a contact: what it struck, its force (impulse, N s) and speed (m/s); either may be
        /// negative for not known. False before <see cref="BuildModal"/>.
        /// </summary>
        public static bool Modal(ContactKind kind, float force, float speed, out ModalHit hit)
        {
            hit = default;
            if (_modal == null || (int)kind >= _modal.Length || _modal[(int)kind] == null) return false;
            hit = _modal[(int)kind].Pick(force, speed);
            return hit.body != null;
        }

        // ------------------------------------------------------------ live contacts (2026-12-09)

        static AudioClip[][] _liveClips;
        static float[][] _liveBuffers;
        static int[] _liveNext;
        static int _liveCount;

        /// <summary>True when the modal settings ask for each contact to be rendered as it lands.</summary>
        public static bool LiveOn => _modalFrom != null && _modalFrom.liveSynthesis;

        /// <summary>
        /// The contact rendered now (2026-12-09), from its own force, speed, sweat and height, into the next of a small
        /// ring of clips for its kind (made once, re-filled each time: nothing allocated per punch but the render's scratch).
        /// <paramref name="volume"/> is the set's body volume for the force. False before <see cref="BuildModal"/>.
        /// </summary>
        public static bool Live(ContactKind kind, ContactSynth.Params p, out AudioClip clip, out float volume)
        {
            clip = null;
            volume = 0f;
            if (_modalFrom == null) return false;
            ModalContactSet set = _modalFrom.For(kind);
            if (set == null || set.modes == null || set.modes.Length == 0) return false;
            int kinds = System.Enum.GetValues(typeof(ContactKind)).Length, slots = Mathf.Max(2, _modalFrom.liveVoices);
            int rate = Mathf.Clamp(_modalFrom.sampleRate, 8000, 44100);
            if (_liveClips == null || _liveClips.Length != kinds)
            {
                _liveClips = new AudioClip[kinds][];
                _liveBuffers = new float[kinds][];
                _liveNext = new int[kinds];
            }
            int k = (int)kind;
            int samples = Mathf.Max(64, (int)(set.length * rate));
            if (_liveClips[k] == null || _liveClips[k].Length != slots || _liveBuffers[k].Length != samples)
            {
                _liveClips[k] = new AudioClip[slots];
                for (int i = 0; i < slots; i++) _liveClips[k][i] = AudioClip.Create($"Live {kind} {i}", samples, 1, rate, false);
                _liveBuffers[k] = new float[samples];
            }
            var rng = new System.Random(unchecked(_modalFrom.seed ^ (++_liveCount * 7919)));
            ContactSynth.Render(set, p, rng, rate, _liveBuffers[k]);
            clip = _liveClips[k][_liveNext[k]];
            _liveNext[k] = (_liveNext[k] + 1) % slots;
            clip.SetData(_liveBuffers[k], 0);
            volume = Mathf.Lerp(set.bodyVolume.x, set.bodyVolume.y, p.force);
            return true;
        }

        /// <summary>Force and speed of a measured contact as 0..1 across <paramref name="kind"/>'s ranges (-1: unknown, read from the other).</summary>
        public static bool Normalised(ContactKind kind, float force, float speed, out float f, out float s)
        {
            f = s = 0f;
            ModalContactSet set = _modalFrom != null ? _modalFrom.For(kind) : null;
            if (set == null) return false;
            f = force >= 0f ? Mathf.InverseLerp(set.forceRange.x, set.forceRange.y, force) : -1f;
            s = speed >= 0f ? Mathf.InverseLerp(set.speedRange.x, set.speedRange.y, speed) : -1f;
            if (f < 0f) f = Mathf.Max(0f, s);
            if (s < 0f) s = f;
            return true;
        }

        /// <summary>A variant of <paramref name="bank"/> for a hardness 0..1.</summary>
        public static AudioClip Pick(AudioClip[] bank, float hardness)
        {
            if (bank == null || bank.Length == 0) return null;
            int h = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(hardness) * Hardness), 0, Hardness - 1);
            // Never the same variant twice running (2026-12-10): the ear catches a repeat at once.
            int v = Random.Range(0, PerHardness);
            int i = h * PerHardness + v;
            if (PerHardness > 1 && LastPicked.TryGetValue(bank, out int last) && last == i) i = h * PerHardness + (v + 1 + Random.Range(0, PerHardness - 1)) % PerHardness;
            LastPicked[bank] = i;
            return bank[i];
        }

        static readonly System.Collections.Generic.Dictionary<AudioClip[], int> LastPicked = new System.Collections.Generic.Dictionary<AudioClip[], int>();

        delegate float[] Maker(float hardness, System.Random rng);

        static AudioClip[] Bank(string name, System.Random rng, Maker make)
        {
            var bank = new AudioClip[Hardness * PerHardness];
            for (int h = 0; h < Hardness; h++)
                for (int v = 0; v < PerHardness; v++)
                    bank[h * PerHardness + v] = Clip($"{name} {h}.{v}", make((h + 0.5f) / Hardness, rng));
            return bank;
        }

        static AudioClip Clip(string name, float[] data, bool fadeTail = true)
        {
            Normalise(data, 0.9f, fadeTail);
            AudioClip c = AudioClip.Create(name, data.Length, 1, Rate, false);
            c.SetData(data, 0);
            return c;
        }

        // ------------------------------------------------------------ the sounds

        // The fixed banks (no modal asset): the same renderer, with the default sets.
        static float[] Punch(System.Random rng, float hard, bool head) =>
            ContactSynth.Render(head ? ModalContactSet.Head() : ModalContactSet.Torso(), new ContactSynth.Params(hard, hard), rng, Rate);

        static float[] BlockHit(float hard, System.Random rng) =>
            ContactSynth.Render(ModalContactSet.GloveOnGlove(), new ContactSynth.Params(hard, hard), rng, Rate);

        static float[] FloorHit(float hard, System.Random rng) =>
            ContactSynth.Render(ModalContactSet.Canvas(), new ContactSynth.Params(hard, hard), rng, Rate);

        static float[] StepHit(float hard, System.Random rng)
        {
            var o = new float[(int)(0.16f * Rate)];
            Mode(o, 0f, 88f * Jitter(rng, 0.08f), 0.8f, 0.045f, 0.006f);              // the board under the step
            Noise(o, rng, 0f, 0.03f, 420f, 0.7f, 0.5f, 0.01f);                        // sole on canvas
            Noise(o, rng, 0.004f, 0.01f, 2200f, 1.2f, 0.08f * hard, 0.004f);          // a scuff
            return o;
        }

        static float[] BellStrikes(System.Random rng, int strikes)
        {
            float gap = 0.32f, ring = 2.6f;
            var o = new float[(int)((gap * (strikes - 1) + ring) * Rate)];
            // A brass ring bell: inharmonic partials, the first two in a close pair that beats.
            float f0 = 812f;
            float[] r = { 1f, 1.0045f, 2.32f, 2.92f, 4.25f, 5.71f, 7.34f };
            float[] a = { 0.6f, 0.45f, 0.5f, 0.3f, 0.22f, 0.12f, 0.08f };
            float[] d = { 1.6f, 1.5f, 0.9f, 0.7f, 0.45f, 0.3f, 0.2f };
            for (int s = 0; s < strikes; s++)
            {
                float t0 = s * gap, hit = s == strikes - 1 ? 1f : 0.85f;
                Noise(o, rng, t0, 0.006f, 3500f, 1.2f, 0.35f * hit, 0.002f);   // the hammer
                for (int i = 0; i < r.Length; i++)
                    Mode(o, t0, f0 * r[i], a[i] * hit, d[i], 0.0008f);
            }
            return o;
        }

        static float[] Crowd(System.Random rng, int voices, float len, bool rise)
        {
            var src = new float[(int)(len * Rate)];
            for (int v = 0; v < voices; v++)
            {
                bool low = rng.NextDouble() < 0.6;
                float f0 = (low ? 105f : 195f) * Jitter(rng, 0.18f) * (rise ? 1.08f : 0.95f);
                float start = (float)rng.NextDouble() * 0.18f, end = len - (float)rng.NextDouble() * 0.35f;
                float amp = 0.6f + 0.4f * (float)rng.NextDouble(), phase = (float)rng.NextDouble();
                float vib = 4.5f + (float)rng.NextDouble() * 2f;
                for (int i = (int)(start * Rate); i < (int)(end * Rate) && i < src.Length; i++)
                {
                    float t = i / (float)Rate, u = (t - start) / (end - start);
                    // The pitch contour: up then down for an ooh, down and down for a boo.
                    float contour = rise ? 1f + 0.18f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.4f)) - 0.12f * u : 1f - 0.16f * u;
                    float f = f0 * contour * (1f + 0.012f * Mathf.Sin(2f * Mathf.PI * vib * t));
                    phase += f / Rate;
                    phase -= Mathf.Floor(phase);
                    float env = Mathf.Min(1f, (t - start) / 0.12f) * Mathf.Min(1f, (end - t) / 0.3f);
                    src[i] += amp * env * (2f * phase - 1f);       // a buzzy source: the vocal folds
                }
            }
            // The vowel: "oo", formants near 320, 800 and 2400 Hz, and a breathy hiss of the room under it.
            var o = new float[src.Length];
            Formant(src, o, 320f, 4f, 1f);
            Formant(src, o, 800f, 6f, 0.45f);
            Formant(src, o, 2400f, 8f, 0.08f);
            Noise(o, rng, 0f, len * 0.4f, 1200f, 0.4f, 0.03f, len * 0.2f);
            return o;
        }

        static float[] CrowdRoarSwell(System.Random rng, int voices, float len)
        {
            var src = new float[(int)(len * Rate)];
            for (int v = 0; v < voices; v++)
            {
                bool low = rng.NextDouble() < 0.55;
                float f0 = (low ? 120f : 230f) * Jitter(rng, 0.22f);
                float start = (float)rng.NextDouble() * 0.28f, end = len - (float)rng.NextDouble() * 0.35f;
                float amp = 0.55f + 0.45f * (float)rng.NextDouble(), phase = (float)rng.NextDouble();
                for (int i = (int)(start * Rate); i < (int)(end * Rate) && i < src.Length; i++)
                {
                    float t = i / (float)Rate, u = (t - start) / Mathf.Max(0.01f, end - start);
                    float f = f0 * (1f + 0.22f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.2f)));
                    phase += f / Rate;
                    phase -= Mathf.Floor(phase);
                    float env = Mathf.Min(1f, (t - start) / 0.16f) * Mathf.Min(1f, (end - t) / 0.45f);
                    src[i] += amp * env * (2f * phase - 1f);
                }
            }
            // Open cheer vowel ("aah/yeah") + broadband arena roar swell.
            var o = new float[src.Length];
            Formant(src, o, 650f, 3.5f, 1.0f);
            Formant(src, o, 1250f, 5.0f, 0.55f);
            Formant(src, o, 2600f, 7.0f, 0.22f);
            Noise(o, rng, 0f, len * 0.55f, 1600f, 0.55f, 0.12f, 0.18f);
            return o;
        }

        /// <summary>
        /// A hall on its feet, as a loop (2026-11-25): many voices on an open "aah", each starting anywhere in the loop
        /// and wrapping round its end, through formants run twice round the loop so their state is continuous at the
        /// seam, with a steady broadband roar under it.
        /// </summary>
        static float[] RoarLoop(System.Random rng, int voices, float len)
        {
            int n = (int)(len * Rate);
            var src = new float[n];
            for (int v = 0; v < voices; v++)
            {
                bool low = rng.NextDouble() < 0.55;
                float f0 = (low ? 125f : 235f) * Jitter(rng, 0.25f);
                int start = rng.Next(n), dur = (int)((0.8f + 1.8f * (float)rng.NextDouble()) * Rate);
                float amp = 0.5f + 0.5f * (float)rng.NextDouble(), phase = (float)rng.NextDouble(), vib = 4f + 2.5f * (float)rng.NextDouble();
                for (int j = 0; j < dur; j++)
                {
                    float t = j / (float)Rate, u = j / (float)dur;
                    float f = f0 * (1f + 0.15f * Mathf.Sin(Mathf.PI * u)) * (1f + 0.015f * Mathf.Sin(2f * Mathf.PI * vib * t));
                    phase += f / Rate;
                    phase -= Mathf.Floor(phase);
                    float env = Mathf.Min(1f, u / 0.15f) * Mathf.Min(1f, (1f - u) / 0.3f);
                    src[(start + j) % n] += amp * env * (2f * phase - 1f);
                }
            }
            // The room under the voices: steady noise, the same level all the way round.
            var hiss = new float[n];
            for (int i = 0; i < n; i++) hiss[i] = ((float)rng.NextDouble() * 2f - 1f) * 0.9f * Mathf.Sqrt(voices);
            var o = new float[n];
            FormantLoop(src, o, 680f, 3.5f, 1f);
            FormantLoop(src, o, 1220f, 5f, 0.5f);
            FormantLoop(src, o, 2600f, 7f, 0.2f);
            FormantLoop(hiss, o, 1500f, 0.6f, 0.08f);
            return o;
        }

        /// <summary><see cref="Formant"/> over a loop: run once round to settle the filter, then again, written.</summary>
        static void FormantLoop(float[] x, float[] o, float centre, float q, float gain)
        {
            float w0 = 2f * Mathf.PI * centre / Rate, alpha = Mathf.Sin(w0) / (2f * q);
            float b0 = alpha, b2 = -alpha, a0 = 1f + alpha, a1 = -2f * Mathf.Cos(w0), a2 = 1f - alpha;
            float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < x.Length; i++)
                {
                    float y = (b0 * x[i] + b2 * x2 - a1 * y1 - a2 * y2) / a0;
                    x2 = x1; x1 = x[i]; y2 = y1; y1 = y;
                    if (pass == 1) o[i] += gain * y;
                }
        }

        static float[] DazeTinnitus(float len)
        {
            var o = new float[(int)(len * Rate)];
            // A delicate high-frequency ear-ring pair that beats gently and fades as daze drains.
            Mode(o, 0f, 3920f, 0.55f, len * 0.42f, 0.06f);
            Mode(o, 0f, 4180f, 0.30f, len * 0.35f, 0.08f);
            return o;
        }

        static void Formant(float[] x, float[] o, float centre, float q, float gain)
        {
            float w0 = 2f * Mathf.PI * centre / Rate, alpha = Mathf.Sin(w0) / (2f * q);
            float b0 = alpha, b2 = -alpha, a0 = 1f + alpha, a1 = -2f * Mathf.Cos(w0), a2 = 1f - alpha;
            float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                float y = (b0 * x[i] + b2 * x2 - a1 * y1 - a2 * y2) / a0;
                x2 = x1; x1 = x[i]; y2 = y1; y1 = y;
                o[i] += gain * y;
            }
        }

        // ------------------------------------------------------------ parts

        static float Jitter(System.Random rng, float amount) => 1f + ((float)rng.NextDouble() * 2f - 1f) * amount;

        /// <summary>A decaying sine from <paramref name="at"/> s: a mode of what was struck.</summary>
        static void Mode(float[] o, float at, float freq, float amp, float decay, float attack)
        {
            int i0 = (int)(at * Rate);
            float w = 2f * Mathf.PI * freq / Rate, phase = 0f;
            int n = Mathf.Min(o.Length - i0, (int)(decay * 7f * Rate));
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float env = Mathf.Min(1f, t / Mathf.Max(1e-4f, attack)) * Mathf.Exp(-t / decay);
                o[i0 + i] += amp * env * Mathf.Sin(phase);
                phase += w;
            }
        }

        /// <summary>A burst of noise through a band-pass at <paramref name="centre"/> Hz (Q <paramref name="q"/>), decaying over <paramref name="decay"/> s.</summary>
        static void Noise(float[] o, System.Random rng, float at, float decay, float centre, float q, float amp, float attack)
        {
            int i0 = (int)(at * Rate);
            int n = Mathf.Min(o.Length - i0, (int)(decay * 6f * Rate));
            // RBJ band-pass, constant peak gain.
            float w0 = 2f * Mathf.PI * Mathf.Min(centre, Rate * 0.45f) / Rate, alpha = Mathf.Sin(w0) / (2f * q);
            float b0 = alpha, b2 = -alpha, a0 = 1f + alpha, a1 = -2f * Mathf.Cos(w0), a2 = 1f - alpha;
            float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float x = (float)rng.NextDouble() * 2f - 1f;
                float y = (b0 * x + b2 * x2 - a1 * y1 - a2 * y2) / a0;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                float env = Mathf.Min(1f, t / Mathf.Max(1e-4f, attack)) * Mathf.Exp(-t / decay);
                o[i0 + i] += amp * 3f * env * y;
            }
        }

        static void Normalise(float[] o, float peak, bool fadeTail = true)
        {
            float m = 1e-6f;
            for (int i = 0; i < o.Length; i++) m = Mathf.Max(m, Mathf.Abs(o[i]));
            float k = peak / m;
            for (int i = 0; i < o.Length; i++) o[i] *= k;
            if (!fadeTail) return;    // a loop: its end runs into its start
            // A short fade at the end, so a cut tail does not click.
            int f = Mathf.Min(o.Length, Rate / 100);
            for (int i = 0; i < f; i++) o[o.Length - 1 - i] *= i / (float)f;
        }
    }
}
