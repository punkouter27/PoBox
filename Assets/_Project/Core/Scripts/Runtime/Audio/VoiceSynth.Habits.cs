using System.Collections.Generic;
using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// The small sounds a boxer makes that are not words (2026-12-10, <see cref="HumanVoice.Habits"/>): a sharp snort
    /// out through the nose, the tongue clicking the mouthguard back into place, a lip smack, a cough after a body
    /// shot, a spit in the corner. And the crowd chanting a boxer's name, from the same syllables as the voices.
    /// All at <see cref="Rate"/>, each with the mouth that makes it (lip-sync), deterministic for a seed.
    /// </summary>
    public static partial class VoiceSynth
    {
        /// <summary>One habit's sound in this voice.</summary>
        public static float[] Habit(VoiceProfile v, HumanVoice.Habit h, System.Random rng, out VisemeTrack mouth)
        {
            var parts = new List<float[]>();
            var shapes = new List<MouthShape>();
            void Add(float[] p, MouthShape m) { parts.Add(p); shapes.Add(m); }
            float R() => (float)rng.NextDouble();
            switch (h)
            {
                case HumanVoice.Habit.Snort:
                {
                    // Air forced out through the nose: two nasal-cavity bands, a flutter of the nostrils, quick to go.
                    int n = (int)(Mathf.Lerp(0.09f, 0.15f, R()) * Rate);
                    var o = new float[n];
                    var a = new Resonator(); var b = new Resonator();
                    float flutter = 24f + 10f * R(), lo = 480f * v.formants, hi = 1800f * v.formants;
                    for (int i = 0; i < n; i++)
                    {
                        float s = i / (float)Rate, t = i / (float)n;
                        float env = Mathf.Min(1f, s / 0.006f) * Mathf.Exp(-t * 3.5f) * (1f - 0.4f * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * flutter * s)));
                        float w = R() * 2f - 1f;
                        o[i] = (a.Run(w, lo, 260f) + 0.6f * b.Run(w, hi, 700f)) * env;
                    }
                    Add(o, MouthShape.Closed(n));
                    break;
                }
                case HumanVoice.Habit.GuardClick:
                {
                    // The tongue pressing the guard back onto the teeth: two or three short wet clicks.
                    int clicks = 2 + (R() < 0.4f ? 1 : 0);
                    for (int c = 0; c < clicks; c++)
                    {
                        Add(Click(rng, 2600f, 900f, 1100f, 0.004f, c == 0 ? 1f : 0.7f), MouthShape.Held((int)(0.012f * Rate), 0.05f, 0.5f));
                        float[] gap = Silence(0.06f + 0.05f * R());
                        Add(gap, MouthShape.Closed(gap.Length));
                    }
                    break;
                }
                case HumanVoice.Habit.LipSmack:
                {
                    // Lips parting off each other, then the tongue off the palate.
                    float[] shut = Silence(0.02f);
                    Add(shut, MouthShape.Closed(shut.Length));
                    Add(Click(rng, 1400f, 700f, 600f, 0.005f, 1f), MouthShape.Held((int)(0.012f * Rate), 0.15f, 0.6f));
                    float[] gap = Silence(0.03f + 0.02f * R());
                    Add(gap, MouthShape.Held(gap.Length, 0.1f, 0.5f));
                    Add(Click(rng, 2200f, 800f, 900f, 0.003f, 0.45f), MouthShape.Held((int)(0.012f * Rate), 0.1f, 0.5f));
                    break;
                }
                case HumanVoice.Habit.Cough:
                {
                    // The glottis bursting open, then a short rough "kh-ah"; once or twice.
                    int coughs = R() < 0.55f ? 2 : 1;
                    for (int c = 0; c < coughs; c++)
                    {
                        Add(Click(rng, 1200f, 2500f, 3000f, 0.008f, 1f), MouthShape.Held((int)(0.012f * Rate), 0.5f, 0.5f));
                        float[] ah = Syllable(v, rng, (0.12f + 0.04f * R()) * (c == 0 ? 1f : 0.8f), 1.3f, 0.85f, 0.55f, Ah, Hh, 0.5f, 0.9f, 0.002f, 4f);
                        Add(ah, MouthShape.Vowel(ah.Length, Ah, Hh, 0.55f));
                        float[] gap = Silence(c < coughs - 1 ? 0.12f + 0.06f * R() : 0.01f);
                        Add(gap, MouthShape.Closed(gap.Length));
                    }
                    break;
                }
                default:
                {
                    // A spit: lips shut, the "p" of them parting, and the spray.
                    float[] shut = Silence(0.03f);
                    Add(shut, MouthShape.Closed(shut.Length));
                    Add(Click(rng, 900f, 600f, 1500f, 0.012f, 0.9f), MouthShape.Held((int)(0.012f * Rate), 0.15f, 0.4f));
                    int n = (int)(Mathf.Lerp(0.14f, 0.22f, R()) * Rate);
                    var o = new float[n];
                    var spray = new Resonator();
                    for (int i = 0; i < n; i++)
                    {
                        float t = i / (float)n;
                        float w = R() * 2f - 1f;
                        // Droplets: sparse crackle on the hiss.
                        if (R() < 0.01f) w *= 6f;
                        o[i] = spray.Run(w, 4500f, 3000f) * 2.2f * Mathf.Min(1f, t / 0.05f) * Mathf.Pow(1f - t, 1.6f);
                    }
                    Add(o, MouthShape.Held(n, 0.12f, 0.4f));
                    break;
                }
            }
            return Join(parts, shapes, 0.8f, out mouth);
        }

        /// <summary>A click: a few milliseconds of noise through two resonances, gone in about 10 ms.</summary>
        static float[] Click(System.Random rng, float hz, float bandwidth, float second, float seconds, float amp)
        {
            int n = Mathf.Max(8, (int)(0.012f * Rate));
            var o = new float[n];
            var a = new Resonator(); var b = new Resonator();
            int burst = Mathf.Max(2, (int)(seconds * Rate));
            for (int i = 0; i < n; i++)
            {
                float w = i < burst ? ((float)rng.NextDouble() * 2f - 1f) : 0f;
                o[i] = (a.Run(w, hz, bandwidth) + 0.6f * b.Run(w, second, bandwidth)) * amp * 3f;
            }
            return o;
        }

        // ------------------------------------------------------------ the crowd's chant

        /// <summary>
        /// A section of the crowd chanting <paramref name="name"/>: <paramref name="voices"/> people (men and women,
        /// each their own pitch and a little early or late) shouting its syllables (<see cref="HumanVoice.Syllables"/>)
        /// three times over, under the hall's hiss. Mono at <see cref="Rate"/>, peak 0.85.
        /// </summary>
        public static float[] Chant(string name, int voices, int seed)
        {
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            List<(string onset, string vowel, string coda)> syl = HumanVoice.Syllables(name);
            if (syl.Count == 0) syl.Add(("h", "e", "y"));
            const int Repeats = 3;
            float sylLen = syl.Count == 1 ? 0.3f : 0.2f, beat = syl.Count == 1 ? 0.62f : 0.32f + 0.22f * syl.Count;
            float total = beat * Repeats + 0.6f;
            var mix = new float[(int)(total * Rate)];
            for (int p = 0; p < Mathf.Max(1, voices); p++)
            {
                bool woman = R() < 0.35f;
                // Shouting: higher than speech, rough and breathy.
                var v = new VoiceProfile(woman ? 215f + 50f * R() : 125f + 40f * R(), woman ? 1.12f + 0.06f * R() : 0.96f + 0.08f * R(),
                                         0.25f + 0.2f * R(), 0.2f + 0.1f * R(), 0f, 0f, 5f, 0.01f, 1f);
                float late = (R() * 2f - 1f) * 0.035f, amp = 0.55f + 0.45f * R();
                for (int r = 0; r < Repeats; r++)
                {
                    float at = 0.05f + late + r * beat;
                    for (int i = 0; i < syl.Count; i++)
                    {
                        bool last = i == syl.Count - 1;
                        var s = new Syl
                        {
                            onset = OnsetOf(syl[i].onset, out Glide glide), glide = glide, coda = CodaOf(syl[i].coda),
                            v0 = VowelOf(syl[i].vowel), v1 = VowelOf(syl[i].vowel), dur = sylLen * (last ? 1.25f : 1f),
                            p0 = (last && syl.Count > 1 ? 1.1f : 1.25f), p1 = last ? 0.95f : 1.15f, rasp = 0.3f, breath = 0.15f,
                            attack = 0.012f, decay = 1.4f,
                        };
                        var said = new Utterance();
                        Onset(said, v, s, rng);
                        said.Add(Vowel(v, s, rng), MouthShape.Closed(0));
                        Coda(said, v, s, rng);
                        int start = Mathf.Max(0, (int)((at + (R() * 2f - 1f) * 0.015f) * Rate));
                        foreach (float[] piece in said.parts)
                        {
                            for (int k = 0; k < piece.Length && start + k < mix.Length; k++) mix[start + k] += piece[k] * amp;
                            start += piece.Length;
                        }
                        at += sylLen * (last ? 1.25f : 1f) + 0.04f;
                    }
                }
            }
            // Heard across the hall: the top softened, the room's hiss under it.
            float lp = 0f, peak = 1e-4f;
            for (int i = 0; i < mix.Length; i++)
            {
                lp += 0.45f * (mix[i] - lp);
                mix[i] = lp + (R() * 2f - 1f) * 0.004f * voices;
                peak = Mathf.Max(peak, Mathf.Abs(mix[i]));
            }
            float g = 0.85f / peak;
            for (int i = 0; i < mix.Length; i++) mix[i] *= g;
            return mix;
        }

        static Cons OnsetOf(string letters, out Glide glide)
        {
            glide = Glide.None;
            if (string.IsNullOrEmpty(letters)) return Cons.None;
            if (letters.StartsWith("sh")) return Cons.Sh;
            switch (letters[0])
            {
                case 'm': case 'n': return Cons.N;
                case 'k': case 'c': case 'q': return Cons.K;
                case 'g': return Cons.G;
                case 't': case 'd': return Cons.T;
                case 'p': case 'b': return Cons.P;
                case 's': case 'z': case 'x': return Cons.S;
                case 'f': case 'v': return Cons.F;
                case 'h': return Cons.H;
                case 'w': glide = Glide.W; return Cons.None;
                case 'y': case 'j': glide = Glide.Y; return Cons.None;
                case 'r': case 'l': glide = Glide.R; return Cons.None;
            }
            return Cons.None;
        }

        static Cons CodaOf(string letters)
        {
            if (string.IsNullOrEmpty(letters)) return Cons.None;
            switch (letters[0])
            {
                case 't': case 'd': return Cons.T;
                case 'k': case 'c': case 'g': return Cons.K;
                case 'p': case 'b': return Cons.P;
                case 's': case 'z': case 'x': return Cons.S;
                case 'f': case 'v': return Cons.F;
            }
            return Cons.None;
        }

        static Vector3 VowelOf(string letters)
        {
            switch (string.IsNullOrEmpty(letters) ? 'e' : letters[0])
            {
                case 'a': return VA;
                case 'e': return VE;
                case 'i': case 'y': return VI;
                case 'o': return VO;
                default: return VSchwa;     // "u" as in TRUMP
            }
        }
    }
}
