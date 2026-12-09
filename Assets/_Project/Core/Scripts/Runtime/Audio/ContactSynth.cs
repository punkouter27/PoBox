using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// One contact, rendered from what was measured (2026-12-09). Everything in it is driven by a single force pulse,
    /// the shape of the contact itself, so the layers line up by construction rather than being laid side by side:
    ///
    ///  - the pulse: a half-sine as long as the surfaces touch. Padding crushes on a harder hit, so it stays on longer;
    ///    a faster glove meets it stiffer and comes off sooner (Hertzian, contact time ~ speed^-1/5). Past about 60% of
    ///    full force the padding bottoms out and a sharp spike rides the middle of it.
    ///  - the slap: band-passed noise shaped by how fast the force changes (|dF/dt|), so it clicks on and off with the
    ///    contact (the air squeezed out of the gap), and a crack on top that comes up with the speed.
    ///  - what was struck: each mode a two-pole resonator driven by the pulse times noise (<see cref="ModalContactSet.noiseMix"/>),
    ///    its ring cut to the set's Q (flesh soaks a ring up in a few cycles), its pitch starting high and gliding down as the
    ///    tissue lets go. Every hit's mode gains and noise differ, so no two are the same shape.
    ///  - teeth snapped shut (the jaw), cartilage or boards rattling, and sweat: spray and crackle as wet as the bout is.
    ///  - a low thump under a heavy shot on a body, felt more than heard, and the ringside microphone giving a little on it
    ///    (a soft clip that comes in with the force).
    ///  - the canvas under it: the same sound again a few milliseconds late off the floor, darker (2h/343 s for a hit h
    ///    metres up), the comb that says "close, in a room".
    ///
    /// Pure and deterministic for a seed, so it can be rendered at load into banks (<see cref="ImpactSynth.BuildModal"/>)
    /// or as each punch lands (<see cref="ImpactSynth.Live"/>), and tested without a scene.
    /// </summary>
    public static class ContactSynth
    {
        /// <summary>The speed of sound, m/s.</summary>
        public const float SoundSpeed = 343f;

        /// <summary>One contact to render.</summary>
        public struct Params
        {
            /// <summary>How hard, 0..1 across the set's force range.</summary>
            public float force;
            /// <summary>How fast the glove arrived, 0..1 across the set's speed range.</summary>
            public float speed;
            /// <summary>How sweaty the bout is, 0..1.</summary>
            public float wetness;
            /// <summary>Metres above the canvas the contact was (its floor reflection); 0 or less for none.</summary>
            public float height;

            public Params(float force, float speed, float wetness = 0f, float height = 0f)
            {
                this.force = Mathf.Clamp01(force);
                this.speed = Mathf.Clamp01(speed);
                this.wetness = Mathf.Clamp01(wetness);
                this.height = height;
            }
        }

        /// <summary>Seconds the surfaces touch: longer the harder (padding crushed), shorter the faster (stiffer on impact).</summary>
        public static float ContactSeconds(ModalContactSet set, float force, float speed)
        {
            float t = Mathf.Lerp(set.contactSeconds.x, set.contactSeconds.y, Mathf.Clamp01(force));
            return t * Mathf.Pow(Mathf.Lerp(0.6f, 1.6f, Mathf.Clamp01(speed)), -0.2f);
        }

        /// <summary>Seconds after the hit its reflection off the canvas arrives, for a hit <paramref name="height"/> metres up.</summary>
        public static float ReflectionDelay(float height) => height > 0f ? 2f * height / SoundSpeed : 0f;

        /// <summary>The force on the glove at <paramref name="t"/> s into a contact of <paramref name="seconds"/>, 0..~1.6.</summary>
        public static float Pulse(float t, float seconds, float force)
        {
            if (t < 0f || t >= seconds) return 0f;
            float u = t / seconds;
            float f = Mathf.Pow(Mathf.Sin(Mathf.PI * u), 1.5f);
            // Bottoming out: the padding has nothing left, and the knuckles are felt through it.
            float bottom = Mathf.Max(0f, force - 0.6f) * 2.5f;
            if (bottom > 0f)
            {
                float w = Mathf.Abs(u - 0.5f) / 0.14f;
                if (w < 1f) f += bottom * 0.6f * (1f - w * w);
            }
            return f;
        }

        /// <summary>The microphone's soft give on a heavy shot: none below 0.55 force, a tanh drive of up to 3.5 at full.</summary>
        public static float Drive(float force) => 1f + 2.5f * Mathf.Max(0f, force - 0.55f) / 0.45f;

        /// <summary>A soft clip at <paramref name="drive"/>, unity gain at the top: |x| &lt;= 1 in gives |y| &lt;= 1 out.</summary>
        public static float Saturate(float x, float drive) => drive <= 1.0001f ? x : (float)(System.Math.Tanh(drive * x) / System.Math.Tanh(drive));

        /// <summary>A contact rendered at <paramref name="rate"/> Hz, peak 0.9. Deterministic for <paramref name="rng"/>'s seed.</summary>
        public static float[] Render(ModalContactSet set, Params p, System.Random rng, int rate)
        {
            var o = new float[Mathf.Max(64, (int)(set.length * rate))];
            Render(set, p, rng, rate, o);
            return o;
        }

        /// <summary>Renders into <paramref name="o"/> (cleared first; as long as the caller likes), peak 0.9.</summary>
        public static void Render(ModalContactSet set, Params p, System.Random rng, int rate, float[] o)
        {
            System.Array.Clear(o, 0, o.Length);
            float hard = p.force, fast = p.speed;
            float contact = ContactSeconds(set, hard, fast) * Jitter(rng, 0.1f);
            int nContact = Mathf.Max(2, (int)(contact * rate));

            // The pulse, and how fast it changes.
            var pulse = new float[nContact + 1];
            for (int i = 0; i <= nContact; i++) pulse[i] = Pulse(i / (float)rate, contact, hard);

            // What was struck: noise-driven resonators, their ring held to the set's Q, gliding down from a crushed pitch.
            float sink = Mathf.Lerp(set.sink.x, set.sink.y, hard);
            float decayK = Mathf.Lerp(set.decayScale.x, set.decayScale.y, hard);
            float glide = set.glide * Mathf.Lerp(0.5f, 1f, hard);
            float glideTau = Mathf.Max(0.004f, contact * 3f);
            int n = set.modes != null ? set.modes.Length : 0;
            for (int m = 0; m < n; m++)
            {
                ModalMode mode = set.modes[m];
                float up = n > 1 ? m / (float)(n - 1) : 0f;
                float tilt = Mathf.Lerp(1f - 0.5f * set.brightnessTilt * up, 1f + set.brightnessTilt * up, hard);
                float hz = mode.hz * sink * Jitter(rng, set.detune);
                if (hz >= rate * 0.45f) continue;
                float decay = Mathf.Min(Mathf.Max(0.002f, mode.decay * decayK), set.maxQ / (Mathf.PI * hz));
                float gain = mode.gain * Mathf.Lerp(0.5f, 1.15f, hard) * tilt * Jitter(rng, 0.3f);
                Resonate(o, rng, pulse, rate, hz, decay, gain, glide * Jitter(rng, 0.3f), glideTau, set.noiseMix);
            }

            // The slap: the air squeezed out as the glove arrives and sucked back as it leaves, from |dF/dt|.
            float slapW = 2f * Mathf.PI * Mathf.Min(set.slapHz, rate * 0.45f) / rate;
            Biquad slap = Biquad.BandPass(slapW, set.slapQ);
            float slapGain = set.slapGain * Mathf.Lerp(0.6f, 1.2f, hard);
            float slapTail = Mathf.Max(0.0015f, contact * 0.35f);
            int slapEnd = Mathf.Min(o.Length, nContact + (int)(slapTail * 6f * rate));
            float drive = 0f;
            for (int i = 0; i < slapEnd; i++)
            {
                float d = i < nContact ? Mathf.Abs(pulse[i + 1] - pulse[i]) * nContact * 0.5f : 0f;
                drive = Mathf.Max(d, drive * Mathf.Exp(-1f / (slapTail * rate)));
                o[i] += slapGain * 2.2f * drive * slap.Run(Noise(rng));
            }

            // The crack: a glove that arrived fast, brighter and louder the faster.
            float crackSec = Mathf.Max(0.001f, set.crackSeconds) * Mathf.Lerp(1.3f, 0.7f, fast);
            float crackRel = Mathf.Lerp(set.crackVolume.x, set.crackVolume.y, fast * fast) / Mathf.Max(0.05f, Mathf.Lerp(set.bodyVolume.x, set.bodyVolume.y, hard));
            Burst(o, rng, rate, 0f, crackSec, set.crackHz * Mathf.Lerp(1f, 1.5f, fast) * Jitter(rng, 0.05f), Mathf.Lerp(1.2f, 2.2f, fast), crackRel * 0.6f, 0.0006f);

            // Teeth snapped shut, a few milliseconds after the blow lands.
            for (int k = 0; k < set.clacks; k++)
            {
                if (hard < 0.15f * k) break;
                float at = contact * 0.8f + 0.006f + k * (0.009f + 0.006f * (float)rng.NextDouble());
                Burst(o, rng, rate, at, 0.0025f, set.clackHz * Jitter(rng, 0.12f), 2.5f, set.clackGain * Mathf.Lerp(0.4f, 1f, hard), 0.0003f);
            }

            // Cartilage, or the boards under the canvas.
            int rattles = Mathf.RoundToInt(set.rattles * hard);
            for (int k = 0; k < rattles; k++)
                Burst(o, rng, rate, 0.004f + (float)rng.NextDouble() * Mathf.Min(0.12f, set.length * 0.4f), 0.012f, set.rattleHz * Jitter(rng, 0.3f), 1.4f, 0.18f * hard, 0.003f);

            // Sweat: a fine spray of hiss and a scatter of droplet ticks, as wet as the bout is.
            float wet = set.wetGain * p.wetness;
            if (wet > 0.001f)
            {
                Burst(o, rng, rate, contact * 0.5f, 0.025f, Mathf.Min(7500f, rate * 0.42f), 0.8f, 0.12f * wet * Mathf.Lerp(0.5f, 1f, hard), 0.002f);
                int drops = Mathf.RoundToInt(14f * wet * Mathf.Lerp(0.3f, 1f, hard));
                for (int k = 0; k < drops; k++)
                    Burst(o, rng, rate, contact + (float)rng.NextDouble() * 0.05f, 0.0012f, Mathf.Min(3000f + 3500f * (float)rng.NextDouble(), rate * 0.42f), 2f, 0.12f * wet, 0.0002f);
            }

            // Felt more than heard: a heavy shot's low thump, sagging as it dies.
            if (hard > set.subFrom && set.subFrom < 1f)
            {
                float sub = (hard - set.subFrom) / (1f - set.subFrom);
                float phase = (float)rng.NextDouble() * Mathf.PI, subHz = 48f * Jitter(rng, 0.1f);
                int len = Mathf.Min(o.Length, (int)(0.6f * rate));
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)rate;
                    phase += 2f * Mathf.PI * subHz * (1f - 0.2f * Mathf.Min(1f, t / 0.12f)) / rate;
                    o[i] += 0.55f * sub * Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t / 0.09f) * Mathf.Sin(phase);
                }
            }

            Normalise(o, 1f);
            // The ringside microphone giving on a heavy one.
            float dr = Drive(hard);
            if (dr > 1.0001f) for (int i = 0; i < o.Length; i++) o[i] = Saturate(o[i], dr);

            // Off the canvas, a few milliseconds behind, darker.
            int delay = (int)(ReflectionDelay(p.height) * rate);
            if (delay > 0 && delay < o.Length)
            {
                float lp = 0f, a = 1f - Mathf.Exp(-2f * Mathf.PI * 3500f / rate);
                var copy = (float[])o.Clone();
                for (int i = delay; i < o.Length; i++)
                {
                    lp += a * (copy[i - delay] - lp);
                    o[i] += 0.32f * lp;
                }
            }
            Normalise(o, 0.9f);
            // A short fade at the end, so a cut tail does not click.
            int f = Mathf.Min(o.Length, rate / 100);
            for (int i = 0; i < f; i++) o[o.Length - 1 - i] *= i / (float)f;
        }

        // ------------------------------------------------------------ parts

        /// <summary>A two-pole resonance driven by the pulse (part noise), its pitch gliding down from (1 + glide) to rest.</summary>
        static void Resonate(float[] o, System.Random rng, float[] pulse, int rate, float hz, float decay, float gain, float glide, float glideTau, float noiseMix)
        {
            float r = Mathf.Exp(-1f / (decay * rate));
            float y1 = 0f, y2 = 0f;
            int len = Mathf.Min(o.Length, pulse.Length + (int)(decay * 7f * rate));
            float lowNoise = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)rate;
                float w = 2f * Mathf.PI * Mathf.Min(hz * (1f + glide * Mathf.Exp(-t / glideTau)), rate * 0.45f) / rate;
                float x = 0f;
                if (i < pulse.Length)
                {
                    // Slightly low-passed noise: tissue does not pass a click.
                    lowNoise += 0.6f * (Noise(rng) - lowNoise);
                    x = pulse[i] * ((1f - noiseMix) + noiseMix * 2.2f * lowNoise);
                }
                // Input scaled so the peak gain is about 1 whatever the Q and the pitch.
                float norm = (1f - r) * 2f * Mathf.Max(0.05f, Mathf.Sin(w));
                float y = norm * x + 2f * r * Mathf.Cos(w) * y1 - r * r * y2;
                y2 = y1; y1 = y;
                o[i] += gain * y;
            }
        }

        /// <summary>A burst of band-passed noise from <paramref name="at"/> s, decaying over <paramref name="decay"/> s.</summary>
        static void Burst(float[] o, System.Random rng, int rate, float at, float decay, float centre, float q, float amp, float attack)
        {
            int i0 = (int)(at * rate);
            if (i0 >= o.Length || amp <= 0f) return;
            int n = Mathf.Min(o.Length - i0, (int)(decay * 6f * rate) + 1);
            Biquad bp = Biquad.BandPass(2f * Mathf.PI * Mathf.Min(centre, rate * 0.45f) / rate, q);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Min(1f, t / Mathf.Max(1e-4f, attack)) * Mathf.Exp(-t / decay);
                o[i0 + i] += amp * 3f * env * bp.Run(Noise(rng));
            }
        }

        static float Noise(System.Random rng) => (float)rng.NextDouble() * 2f - 1f;

        static float Jitter(System.Random rng, float amount) => 1f + ((float)rng.NextDouble() * 2f - 1f) * amount;

        static void Normalise(float[] o, float peak)
        {
            float m = 1e-6f;
            for (int i = 0; i < o.Length; i++) m = Mathf.Max(m, Mathf.Abs(o[i]));
            float k = peak / m;
            for (int i = 0; i < o.Length; i++) o[i] *= k;
        }

        /// <summary>RBJ band-pass, constant peak gain.</summary>
        struct Biquad
        {
            float b0, b2, a1, a2, x1, x2, y1, y2;

            public static Biquad BandPass(float w0, float q)
            {
                float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.1f, q)), a0 = 1f + alpha;
                return new Biquad { b0 = alpha / a0, b2 = -alpha / a0, a1 = -2f * Mathf.Cos(w0) / a0, a2 = (1f - alpha) / a0 };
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
