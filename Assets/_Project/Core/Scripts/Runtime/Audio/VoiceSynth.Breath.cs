using System.Collections.Generic;
using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// The breath a fight forces (2026-12-09): the air a body shot drives out of a boxer, and the sharp hiss through the
    /// teeth a boxer lets go with each punch. Both at <see cref="Rate"/>, with a mouth stream like the other takes.
    /// </summary>
    public static partial class VoiceSynth
    {
        /// <summary>
        /// Winded: the diaphragm driven in by a body shot of <paramref name="force"/> 0..1. The air is forced out from
        /// the first sample (no lead-in: it starts with the contact), a little voice slammed into it ("uh"), longer and
        /// harder the heavier the shot; a heavy one leaves a strained, wheezing pull of air after it.
        /// </summary>
        public static float[] Winded(VoiceProfile v, float force, System.Random rng, out VisemeTrack mouth)
        {
            force = Mathf.Clamp01(force);
            float vary = 0.9f + 0.2f * (float)rng.NextDouble();
            var parts = new List<float[]>();
            var shapes = new List<MouthShape>();
            float seconds = Mathf.Lerp(0.14f, 0.34f, force) * vary;
            float voiced = Mathf.Lerp(0.25f, 0.7f, force);
            float[] oof = Syllable(v, rng, seconds, 1.15f, 0.78f, voiced, Uh, Hh, 0.3f + 0.3f * force, 0.9f, 0.0015f, 3.2f);
            parts.Add(oof);
            shapes.Add(MouthShape.Vowel(oof.Length, Uh, Hh, voiced));
            if (force > 0.6f)
            {
                float[] gap = Silence(Mathf.Lerp(0.18f, 0.35f, force));
                parts.Add(gap);
                shapes.Add(MouthShape.Closed(gap.Length));
                // The pull of air back in past a tight throat: a thin, high wheeze.
                float[] wheeze = Syllable(v, rng, 0.22f * vary, 0f, 0f, 0f, Eh, Hh, 0f, 1f, 0.03f, 1.8f);
                float g = 0.35f * Mathf.InverseLerp(0.6f, 1f, force) + 0.15f;
                for (int i = 0; i < wheeze.Length; i++) wheeze[i] *= g * 4f;
                parts.Add(wheeze);
                shapes.Add(MouthShape.Vowel(wheeze.Length, Eh, Hh, 0f));
            }
            return Join(parts, shapes, 0.8f, out mouth);
        }

        /// <summary>
        /// A punch's breath: "tss" let go through clenched teeth round a mouthguard. A tongue's tick, then a sibilant
        /// band (4-7 kHz) with the guard's dull resonance round 1 kHz under it; <paramref name="ragged"/> 0..1 (how
        /// spent the boxer is) makes it longer, breathier, lower and fluttering.
        /// </summary>
        public static float[] PunchHiss(VoiceProfile v, float ragged, System.Random rng, out VisemeTrack mouth)
        {
            ragged = Mathf.Clamp01(ragged);
            float R() => (float)rng.NextDouble();
            float seconds = Mathf.Lerp(0.065f, 0.13f, ragged) * (0.88f + 0.24f * R());
            int n = Mathf.Max(32, Mathf.RoundToInt(seconds * Rate));
            var o = new float[n];
            // "ts" or nearer "sh": each take its own blend; a bigger voice a touch lower.
            float sibHz = Mathf.Min(Rate * 0.44f, Mathf.Lerp(6200f, 4300f, R() * 0.6f + 0.4f * ragged) * Mathf.Clamp(v.formants, 0.85f, 1.2f));
            var sib = new Band(sibHz, 2.2f);
            var sh = new Band(3000f * Mathf.Clamp(v.formants, 0.85f, 1.2f), 1.5f);
            var guard = new Band(1000f, 3f);
            var breathy = new Band(850f, 1.2f);
            float shMix = 0.15f + 0.35f * R();
            float flutterHz = 28f + 30f * R(), flutterPhase = R() * 6.28f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, u = i / (float)n;
                float white = R() * 2f - 1f;
                float s = sib.Run(white) * (1f - shMix) + sh.Run(white) * shMix;
                float body = guard.Run(white) * 0.45f + breathy.Run(white) * 0.6f * ragged;
                float env = Mathf.Min(1f, t / 0.0025f) * Mathf.Pow(1f - u, Mathf.Lerp(1.4f, 0.8f, ragged));
                float flutter = 1f + 0.45f * ragged * Mathf.Sin(2f * Mathf.PI * flutterHz * t + flutterPhase);
                // The tongue's tick off the teeth, in the first two milliseconds.
                float tick = t < 0.002f ? white * (1f - t / 0.002f) * 0.9f : 0f;
                o[i] = (s * Mathf.Lerp(1f, 0.6f, ragged) + body) * env * flutter + tick;
            }
            float peak = 1e-4f;
            for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(o[i]));
            for (int i = 0; i < n; i++) o[i] *= 0.8f / peak;
            // Lips parted on clenched teeth: a narrow, wide-set mouth.
            mouth = VisemeTrack.Build(o, new List<MouthShape> { MouthShape.Held(n, 0.12f, 0.8f) });
            return o;
        }

        /// <summary>Takes of a breath sound as clips, registered with their mouths.</summary>
        public static AudioClip[] MakeBreath(string name, int takes, System.Func<System.Random, (float[] data, VisemeTrack mouth)> render, int seed)
        {
            var clips = new AudioClip[takes];
            for (int t = 0; t < takes; t++)
            {
                (float[] data, VisemeTrack mouth) = render(new System.Random(unchecked(seed + t * 104729)));
                AudioClip clip = AudioClip.Create($"{name} {t + 1}", data.Length, 1, Rate, false);
                clip.SetData(data, 0);
                VisemeLibrary.Register(clip, mouth);
                clips[t] = clip;
            }
            return clips;
        }

        static float[] Join(List<float[]> parts, List<MouthShape> shapes, float peakTo, out VisemeTrack mouth)
        {
            int n = 0;
            foreach (float[] p in parts) n += p.Length;
            var data = new float[n];
            int at = 0;
            foreach (float[] p in parts) { System.Array.Copy(p, 0, data, at, p.Length); at += p.Length; }
            float peak = 1e-4f;
            for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            for (int i = 0; i < n; i++) data[i] *= peakTo / peak;
            mouth = VisemeTrack.Build(data, shapes);
            return data;
        }

        /// <summary>An RBJ band-pass at a fixed centre, for the breath sounds.</summary>
        struct Band
        {
            readonly float b0, b2, a1, a2;
            float x1, x2, y1, y2;

            public Band(float hz, float q)
            {
                float w0 = 2f * Mathf.PI * Mathf.Min(hz, Rate * 0.45f) / Rate, alpha = Mathf.Sin(w0) / (2f * q), a0 = 1f + alpha;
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
