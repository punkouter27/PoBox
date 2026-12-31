using System;
using UnityEngine;

namespace PoBox.Audio
{
    public enum AnimalSpecies
    {
        SilverbackGorilla, // Matt: deep chest-cavity thump + biphonic pant-hoot bark
        SpottedHyena,      // Rachel (Zombie's until 2026-12-15): chaotic subharmonic cackle-snarl + turbulent hiss
        PeregrineFalcon,   // Nick: sharp dual-membrane syrinx FM chirp-screech
        BullElk,           // Alan (Trump's until 2026-12-16): high harmonic bugle whistle dropping into brassy nasal snort
        HoneyBadger,       // Grandma: 38 Hz rattling AM chitter-growl + high counter-shriek
        GrizzlyBear,       // Grandpa: infrasonic-weighted subharmonic bellow + labial flutter
        SiberianTiger,     // Kim: breathy prusten chuff erupting into broadband formant roar
        SteppeWolf,        // Maya (Sokol's until 2026-12-23): resonant gliding howl formant sweep + raptor bark
    }

    /// <summary>
    /// Advanced bio-acoustic procedural animal sound synthesizer for PoBox's 8 roster boxers.
    /// Physically models nonlinear vocal-fold subharmonics (biphonic growls/roars), dual-membrane
    /// avian syrinx FM glides, tracheal/nasal Helmholtz formants, and turbulent fricative breath
    /// noise—dynamically scaled by <see cref="Emotion5"/> and continuous intensity (1..5), with
    /// deterministic seeding and <see cref="VisemeLibrary"/> lip-sync registration.
    /// </summary>
    public static class AnimalVoiceSynth
    {
        public const int SampleRate = 22050;

        /// <summary>Global toggle: when enabled, high-intensity cues (or all procedural cues) use animal bio-acoustics.</summary>
        public static bool Enabled = true;

        /// <summary>Maps each PoBox boxer ID to its signature animal species.</summary>
        public static AnimalSpecies SpeciesFor(string boxerId)
        {
            string id = (boxerId ?? "").Trim().ToLowerInvariant();
            if (id.StartsWith("matt")) return AnimalSpecies.SilverbackGorilla;
            if (id.StartsWith("rachel")) return AnimalSpecies.SpottedHyena;
            if (id.StartsWith("nick")) return AnimalSpecies.PeregrineFalcon;
            if (id.StartsWith("alan")) return AnimalSpecies.BullElk;
            if (id.StartsWith("grandma")) return AnimalSpecies.HoneyBadger;
            if (id.StartsWith("grandpa")) return AnimalSpecies.GrizzlyBear;
            if (id.StartsWith("kim")) return AnimalSpecies.SiberianTiger;
            if (id.StartsWith("maya")) return AnimalSpecies.SteppeWolf;
            return AnimalSpecies.SilverbackGorilla;
        }

        /// <summary>Builds a deterministic, loudness-bounded Unity <see cref="AudioClip"/> for this boxer's animal cue.</summary>
        public static AudioClip MakeClip(string boxerId, Emotion5 emotion, int level, int take = 0, float fatigue01 = 0f)
        {
            AnimalSpecies species = SpeciesFor(boxerId);
            float[] pcm = RenderPcm(species, emotion, level, take, fatigue01, out VisemeTrack visemes);
            AudioClip clip = AudioClip.Create($"Animal_{species}_{emotion}_{level}_{take}", pcm.Length, 1, SampleRate, false);
            clip.SetData(pcm, 0);
            if (visemes != null) VisemeLibrary.Register(clip, visemes);
            return clip;
        }

        /// <summary>Backwards-compatible 5-argument PCM synthesis entry point.</summary>
        public static float[] RenderPcm(AnimalSpecies species, Emotion5 emotion, int level, int take, out VisemeTrack mouth)
            => RenderPcm(species, emotion, level, take, 0f, out mouth);

        /// <summary>
        /// Synthesizes raw mono PCM samples in [-0.89, 0.89] (respecting PoBox's -1.0 dBTP peak ceiling)
        /// using Rosenberg glottal pulses, fatigue-scaled vocal-fold subharmonic bifurcations, dual
        /// tracheal/oral Helmholtz formant resonators, and micro-vibrato/shimmer modulation.
        /// </summary>
        public static float[] RenderPcm(AnimalSpecies species, Emotion5 emotion, int level, int take, float fatigue01, out VisemeTrack mouth)
        {
            level = Mathf.Clamp(level, 1, 5);
            fatigue01 = Mathf.Clamp01(fatigue01);
            float intensity = (level - 1) / 4f; // 0..1 continuous parameter
            uint rng = Hash($"{species}|{(int)emotion}|{level}|{take}|{Mathf.RoundToInt(fatigue01 * 100f)}");

            float baseDuration = BaseDuration(species, emotion, intensity) * Mathf.Lerp(1f, 1.18f, fatigue01);
            int totalSamples = Mathf.Max(256, Mathf.RoundToInt(baseDuration * SampleRate));
            var pcm = new float[totalSamples];

            // Three biquad formant resonators (tracheal F1, oral F2, nasal/epilaryngeal F3).
            float bp1y1 = 0f, bp1y2 = 0f, bp2y1 = 0f, bp2y2 = 0f, bp3y1 = 0f, bp3y2 = 0f;
            float phase1 = 0f, phase2 = 0f, subPhase = 0f, modPhase = 0f;
            float invSr = 1f / SampleRate;
            float shimmer = 1f;

            for (int i = 0; i < totalSamples; i++)
            {
                float t = i * invSr;
                float u = i / (float)(totalSamples - 1);
                float env = Envelope(species, emotion, u);
                float white = NextSigned(ref rng);

                // Organic cycle-to-cycle vocal-fold shimmer & breath roughness driven by fatigue.
                shimmer += ((1f + white * (0.08f + 0.18f * fatigue01)) - shimmer) * 0.04f;
                float sample = SynthesizeSample(
                    species, emotion, intensity, u, t, invSr, white,
                    ref phase1, ref phase2, ref subPhase, ref modPhase,
                    out float f1Hz, out float f2Hz, out float q1, out float q2);

                // Fatigue-driven glottal period-doubling subharmonic bifurcation + breathy turbulence.
                float glottalPulse = RosenbergPulse(phase1 - Mathf.Floor(phase1), 0.42f, 0.16f);
                float subChaos = Mathf.Sin(subPhase * Mathf.PI * 2f) * (0.22f + 0.38f * fatigue01);
                float source = (sample * 0.72f + glottalPulse * 0.28f + subChaos + white * (0.14f * fatigue01)) * shimmer;

                // Apply cascaded tracheal/oral/nasal formant resonators.
                float f3Hz = Mathf.Clamp(f2Hz * 1.48f, 950f, 4400f);
                float y1 = Bandpass(source, f1Hz, q1, SampleRate, ref bp1y1, ref bp1y2);
                float y2 = Bandpass(source, f2Hz, q2, SampleRate, ref bp2y1, ref bp2y2);
                float y3 = Bandpass(source, f3Hz, q2 * 1.15f, SampleRate, ref bp3y1, ref bp3y2);
                float shaped = (y1 * 0.66f + y2 * 0.40f + y3 * 0.22f + source * 0.14f) * env;

                // Soft nonlinear vocal-fold saturation.
                pcm[i] = (float)Math.Tanh(shaped * (1.25f + 0.9f * intensity + 0.35f * fatigue01));
            }

            // Normalize to deterministic target peak <= 0.88 (under -1.0 dBTP true-peak limit).
            float peak = 1e-4f;
            for (int i = 0; i < totalSamples; i++)
                peak = Mathf.Max(peak, Mathf.Abs(pcm[i]));
            float targetPeak = Mathf.Lerp(0.48f, 0.88f, intensity);
            float gain = targetPeak / peak;
            for (int i = 0; i < totalSamples; i++)
                pcm[i] *= gain;

            // Build lip-sync track from RMS envelope blocks via VisemeTrack.Build.
            mouth = VisemeTrack.Build(pcm, null, Mathf.Max(1, SampleRate / 100));
            return pcm;
        }

        static float BaseDuration(AnimalSpecies s, Emotion5 e, float k)
        {
            float emoScale = e == Emotion5.Celebrate ? 1.35f : e == Emotion5.Hurt ? 0.85f : e == Emotion5.Insult ? 1.15f : 0.75f;
            float baseSec;
            switch (s)
            {
                case AnimalSpecies.SteppeWolf: baseSec = 0.78f; break;
                case AnimalSpecies.BullElk: baseSec = 0.72f; break;
                case AnimalSpecies.SiberianTiger: baseSec = 0.65f; break;
                case AnimalSpecies.GrizzlyBear: baseSec = 0.62f; break;
                case AnimalSpecies.SilverbackGorilla: baseSec = 0.56f; break;
                case AnimalSpecies.SpottedHyena: baseSec = 0.54f; break;
                case AnimalSpecies.HoneyBadger: baseSec = 0.44f; break;
                default: baseSec = 0.42f; break; // PeregrineFalcon
            }
            return Mathf.Clamp(baseSec * emoScale * Mathf.Lerp(0.75f, 1.25f, k), 0.22f, 1.35f);
        }

        static float Envelope(AnimalSpecies s, Emotion5 e, float u)
        {
            float attack = s == AnimalSpecies.PeregrineFalcon || e == Emotion5.Angry ? 0.04f : 0.12f;
            float release = 0.22f;
            float a = Mathf.Clamp01(u / attack);
            float r = Mathf.Clamp01((1f - u) / release);
            float baseEnv = a * r;

            // Multi-pulse syllable envelopes for cackles, barks, and chest beats.
            if (s == AnimalSpecies.SpottedHyena)
                return baseEnv * (0.35f + 0.65f * Mathf.Pow(Mathf.Abs(Mathf.Sin(u * Mathf.PI * 3.5f)), 0.7f));
            if (s == AnimalSpecies.SilverbackGorilla && e == Emotion5.Celebrate)
                return baseEnv * (0.4f + 0.6f * Mathf.Abs(Mathf.Sin(u * Mathf.PI * 4f)));
            return baseEnv;
        }

        static float SynthesizeSample(
            AnimalSpecies s, Emotion5 e, float k, float u, float t, float invSr, float noise,
            ref float p1, ref float p2, ref float sub, ref float mod,
            out float f1, out float f2, out float q1, out float q2)
        {
            float pitchBoost = e == Emotion5.Hurt ? 1.18f : e == Emotion5.Celebrate ? 1.1f : e == Emotion5.Angry ? 0.92f : 1f;
            switch (s)
            {
                case AnimalSpecies.SilverbackGorilla:
                {
                    // Deep chest-cavity thump + biphonic low bark.
                    float f0 = Mathf.Lerp(105f, 68f, u) * pitchBoost;
                    p1 += f0 * invSr;
                    sub += (f0 * 0.5f) * invSr;
                    mod += 18f * invSr;
                    float glottal = Saw(p1) * 0.6f + Mathf.Sin(sub * Mathf.PI * 2f) * (0.55f + 0.3f * k);
                    float chest = Mathf.Sin(t * 2f * Mathf.PI * 58f) * Mathf.Exp(-u * 6f) * 0.7f;
                    f1 = Mathf.Lerp(320f, 240f, u); f2 = 760f; q1 = 2.6f; q2 = 3.2f;
                    return glottal * (0.85f + 0.15f * Mathf.Sin(mod * Mathf.PI * 2f)) + chest + noise * 0.25f;
                }
                case AnimalSpecies.SpottedHyena:
                {
                    // Chaotic period-doubled whoop-cackle + turbulent fricative hiss.
                    float f0 = (310f + 190f * Mathf.Sin(u * Mathf.PI * 3f)) * pitchBoost;
                    p1 += f0 * invSr;
                    sub += (f0 * 0.333f) * invSr;
                    float chaos = Saw(p1) * 0.55f + Saw(sub) * (0.45f + 0.35f * k);
                    f1 = Mathf.Lerp(620f, 1180f, u); f2 = 2150f; q1 = 3.8f; q2 = 4.2f;
                    return chaos + noise * (e == Emotion5.Hurt ? 0.65f : 0.3f);
                }
                case AnimalSpecies.PeregrineFalcon:
                {
                    // Dual-membrane avian syrinx FM chirp-screech.
                    float f0 = Mathf.Lerp(2350f, 1180f, u * u) * pitchBoost;
                    float fm = Mathf.Sin(t * 2f * Mathf.PI * 46f) * 160f;
                    p1 += (f0 + fm) * invSr;
                    p2 += (f0 * 1.49f) * invSr;
                    f1 = Mathf.Lerp(2100f, 1300f, u); f2 = 3400f; q1 = 5.5f; q2 = 4.0f;
                    return Mathf.Sin(p1 * Mathf.PI * 2f) * 0.75f + Mathf.Sin(p2 * Mathf.PI * 2f) * 0.35f + noise * 0.18f;
                }
                case AnimalSpecies.BullElk:
                {
                    // High harmonic bugle whistle dropping into brassy nasal snort.
                    float f0 = u < 0.68f ? Mathf.Lerp(1450f, 1980f, u / 0.68f) : Mathf.Lerp(420f, 165f, (u - 0.68f) / 0.32f);
                    p1 += f0 * pitchBoost * invSr;
                    sub += (f0 * 0.5f) * invSr;
                    f1 = u < 0.68f ? 1750f : 520f; f2 = 2850f; q1 = 6.0f; q2 = 3.5f;
                    return (u < 0.68f ? Mathf.Sin(p1 * Mathf.PI * 2f) * 0.85f : Saw(p1) * 0.7f + Saw(sub) * 0.4f) + noise * 0.2f;
                }
                case AnimalSpecies.HoneyBadger:
                {
                    // Fierce 38 Hz AM rattling chitter-snarl + high counter shriek.
                    float f0 = Mathf.Lerp(420f, 290f, u) * pitchBoost;
                    p1 += f0 * invSr;
                    mod += (34f + 12f * k) * invSr;
                    float rattle = 0.5f + 0.5f * Mathf.Sin(mod * Mathf.PI * 2f);
                    f1 = 880f; f2 = 2450f; q1 = 3.2f; q2 = 4.5f;
                    return (Saw(p1) * 0.75f + noise * 0.55f) * rattle;
                }
                case AnimalSpecies.GrizzlyBear:
                {
                    // Infrasonic-weighted deep subharmonic bellow + labial flutter.
                    float f0 = Mathf.Lerp(92f, 62f, u) * pitchBoost;
                    p1 += f0 * invSr;
                    sub += (f0 * 0.5f) * invSr;
                    mod += 22f * invSr;
                    float flutter = 0.75f + 0.25f * Mathf.Sin(mod * Mathf.PI * 2f);
                    f1 = 260f; f2 = 640f; q1 = 2.4f; q2 = 3.0f;
                    return (Saw(p1) * 0.55f + Saw(sub) * 0.65f + noise * 0.35f) * flutter;
                }
                case AnimalSpecies.SiberianTiger:
                {
                    // Breathy chuff transitioning into broadband formant roar.
                    float f0 = Mathf.Lerp(135f, 84f, u) * pitchBoost;
                    p1 += f0 * invSr;
                    sub += (f0 * 0.48f) * invSr; // slight inharmonicity creates authentic tiger roar roughness
                    f1 = Mathf.Lerp(540f, 340f, u); f2 = Mathf.Lerp(1420f, 920f, u); q1 = 2.5f; q2 = 2.8f;
                    return Saw(p1) * 0.5f + Saw(sub) * (0.55f + 0.3f * k) + noise * (0.45f + 0.25f * k);
                }
                default: // SteppeWolf (Maya)
                {
                    // Resonant gliding wolf-howl formant sweep.
                    float arch = Mathf.Sin(u * Mathf.PI);
                    float f0 = (280f + 260f * arch) * pitchBoost;
                    p1 += f0 * invSr;
                    p2 += (f0 * 2f) * invSr;
                    f1 = 440f + 420f * arch; f2 = 1150f + 500f * arch; q1 = 5.0f; q2 = 4.2f;
                    return (Mathf.Sin(p1 * Mathf.PI * 2f) * 0.72f + Mathf.Sin(p2 * Mathf.PI * 2f) * 0.28f + noise * 0.14f);
                }
            }
        }

        static float Saw(float phase) => 2f * (phase - Mathf.Floor(phase)) - 1f;

        /// <summary>Physically modeled Rosenberg glottal pulse (open phase + sharp closing return) in [-1, 1].</summary>
        static float RosenbergPulse(float p, float tp, float tn)
        {
            if (p < tp) return 0.5f * (1f - Mathf.Cos(Mathf.PI * p / Mathf.Max(0.01f, tp))) * 2f - 1f;
            if (p < tp + tn) return Mathf.Cos(0.5f * Mathf.PI * (p - tp) / Mathf.Max(0.01f, tn)) * 2f - 1f;
            return -1f;
        }

        static float Bandpass(float x, float freqHz, float q, int sr, ref float y1, ref float y2)
        {
            float f = Mathf.Clamp(freqHz, 45f, sr * 0.42f);
            float w0 = 2f * Mathf.PI * f / sr;
            float r = Mathf.Clamp(1f - (w0 / Mathf.Max(0.8f, q)) * 0.5f, 0.2f, 0.992f);
            float y = (1f - r) * x + 2f * r * Mathf.Cos(w0) * y1 - r * r * y2;
            y2 = y1;
            y1 = y;
            return y;
        }

        static uint Hash(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                foreach (char c in s) { h ^= c; h *= 16777619u; }
                return h == 0 ? 1u : h;
            }
        }

        static float NextSigned(ref uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return ((s & 0x00FFFFFFu) / 8388608f) - 1f;
        }
    }
}
