using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// The human-realism pass (2026-12-10): the rules that make a boxer sound like a person in a fight, kept pure so
    /// the tests can hold them without a scene. <see cref="AudioDirector"/> (AudioDirector.Human.cs) applies them.
    ///
    ///   1. A voice from its body: formants from the vocal tract (about height), the pitch from the larynx (about mass).
    ///   2. A reaction lags the contact (60-150 ms, later the harder and the more dazed; out on its feet, silent).
    ///   3. Breath locked to punching: each punch's breath out is owed back, paid with a big ragged breath in once the
    ///      combo stops (<see cref="AirDebt"/>).
    ///   4. Wear: a voice gets duller, breathier, creakier and (after face damage) nasal as the bout goes on.
    ///   5. Lombard: louder, higher and harder against a loud hall.
    ///   6. Habits: each boxer's own rate of snorts, guard clicks, smacks, coughs and spits (<see cref="Habits"/>).
    ///   7-10. Impact tone, the mix's pump, the crowd's lag and the home fighter (see the director).
    /// </summary>
    public static class HumanVoice
    {
        /// <summary>
        /// The reference body the hand-tuned voices were made for: the default boxer's (pelvis at 0.97 m, so 1.83 m) and
        /// the 80 kg <see cref="VoiceProfile.For"/> scales from. A body like it keeps its voice exactly.
        /// </summary>
        public const float RefHeight = 0.97f / 0.53f, RefMass = 80f;

        /// <summary>
        /// How far a body moves a voice off the one tuned for the reference body. Formants scale with 1 / vocal-tract
        /// length, which follows height (a taller head and neck is a longer tube): +-8% at most. The pitch with the
        /// larynx, which follows mass more weakly (a fourth root): +-10% at most.
        /// </summary>
        public static void BodyScale(float heightM, float massKg, out float formantK, out float f0K)
        {
            float h = heightM > 0.5f ? heightM : RefHeight;
            float m = massKg > 20f ? massKg : RefMass;
            formantK = Mathf.Clamp(Mathf.Pow(RefHeight / h, 0.9f), 0.92f, 1.08f);
            f0K = Mathf.Clamp(Mathf.Pow(RefMass / m, 0.25f), 0.9f, 1.1f);
        }

        /// <summary>A body's height from where its pelvis stands (the pelvis is about 53% of the way up).</summary>
        public static float HeightFromPelvis(float standingPelvisHeight) => standingPelvisHeight > 0.3f ? standingPelvisHeight / 0.53f : RefHeight;

        /// <summary>Lungs, as a share of the reference body's: a bigger chest breathes slower and louder.</summary>
        public static float Lung(float heightM, float massKg)
        {
            float h = heightM > 0.5f ? heightM : RefHeight, m = massKg > 20f ? massKg : RefMass;
            return Mathf.Clamp(Mathf.Pow(h / RefHeight, 1.5f) * Mathf.Pow(m / RefMass, 0.5f), 0.7f, 1.4f);
        }

        /// <summary>A body moved onto its own voice: the hand-tuned one, nudged for an unusual height or mass.</summary>
        public static VoiceProfile FromBody(VoiceProfile v, float heightM, float massKg)
        {
            BodyScale(heightM, massKg, out float fk, out float pk);
            v.formants *= fk;
            v.f0 *= pk;
            return v;
        }

        // ------------------------------------------------------------ 2. the reaction lags the contact

        /// <summary>
        /// Seconds between a contact and the sound it knocks out of a boxer: a person reacts 60-150 ms later, later
        /// the harder it landed and the more dazed it already was. <paramref name="spread01"/> is this hit's own share.
        /// </summary>
        public static float ReactionDelay(float force01, float daze01, float spread01)
        {
            float d = Mathf.Lerp(0.06f, 0.11f, Mathf.Clamp01(force01)) + 0.05f * Mathf.Clamp01(daze01);
            return d + 0.03f * (Mathf.Clamp01(spread01) - 0.5f);
        }

        /// <summary>Out on its feet a boxer makes no sound at all: past 85% dazed, the share of hits it stays silent for.</summary>
        public static float SilentShare(float daze01) => Mathf.Clamp01((daze01 - 0.85f) / 0.15f) * 0.6f;

        // ------------------------------------------------------------ 3. air debt

        /// <summary>
        /// The breath a boxer owes: each punch's breath out adds to it, and once the combo stops (nothing thrown for
        /// <see cref="PauseSeconds"/>) it is paid back with one breath in, bigger the more was owed. Between punches it
        /// also seeps away (an ordinary breath pays a little).
        /// </summary>
        public struct AirDebt
        {
            public const float PerPunch = 0.22f, PauseSeconds = 0.38f, Owed = 0.3f;
            public float debt, since;

            /// <summary>A punch thrown, its breath let out.</summary>
            public void Punch()
            {
                debt = Mathf.Min(1.5f, debt + PerPunch);
                since = 0f;
            }

            /// <summary>Time passes; returns the size (0..1) of the breath in it is paid with now, or 0.</summary>
            public float Step(float dt)
            {
                since += dt;
                if (debt >= Owed && since >= PauseSeconds)
                {
                    float size = Mathf.Clamp01(debt / 1.1f);
                    debt = 0f;
                    return size;
                }
                if (since >= PauseSeconds) debt = Mathf.Max(0f, debt - dt * 0.15f);
                return 0f;
            }
        }

        /// <summary>How spent a boxer still is <paramref name="seconds"/> into the break, from <paramref name="atBell"/>: about two-thirds back in 20 s.</summary>
        public static float Recovered(float atBell, float seconds) => Mathf.Clamp01(atBell) * Mathf.Exp(-Mathf.Max(0f, seconds) / 20f);

        // ------------------------------------------------------------ 4. wear

        /// <summary>
        /// How worn a voice is, 0..1: the hurt it carries (counts most), how far through the bout it is, and how spent
        /// it is now.
        /// </summary>
        public static float Wear(float hurt01, float through01, float tired01) =>
            Mathf.Clamp01(0.5f * Mathf.Clamp01(hurt01) + 0.35f * Mathf.Clamp01(through01) + 0.25f * Mathf.Clamp01(tired01));

        /// <summary>The tier a wear rendered at: 0 fresh, 1 worn, 2 battered.</summary>
        public static int Tier(float wear01) => wear01 >= 0.62f ? 2 : wear01 >= 0.3f ? 1 : 0;

        /// <summary>
        /// A voice at a wear tier: duller (the spectral tilt), breathier, rougher, a little lower, with a creak (fry) at
        /// the ends of its sounds, and nasal by <paramref name="faceShare"/> (0..1, how much of its damage was to the face:
        /// a swollen nose).
        /// </summary>
        public static VoiceProfile Worn(VoiceProfile v, int tier, float faceShare)
        {
            if (tier <= 0) return v;
            float t = Mathf.Clamp(tier, 0, 2) / 2f;
            v.tilt = Mathf.Clamp01(v.tilt + 0.55f * t);
            v.fry = Mathf.Clamp01(v.fry + 0.7f * t);
            v.breath = Mathf.Clamp01(v.breath + 0.16f * t);
            v.rasp = Mathf.Clamp01(v.rasp + 0.15f * t);
            v.f0 *= 1f - 0.05f * t;
            v.nasal = Mathf.Clamp01(v.nasal + Mathf.Lerp(0.15f, 0.7f, Mathf.Clamp01(faceShare)) * t);
            return v;
        }

        // ------------------------------------------------------------ 5. Lombard

        /// <summary>
        /// The Lombard effect: against a hall at <paramref name="crowd01"/>, a voice is up to 4 dB louder and 9% higher
        /// (and its first formant with it), and said with more effort (a level up past 65%). Nothing under 25%.
        /// </summary>
        public static void Lombard(float crowd01, out float pitchK, out float gainK, out int levelUp)
        {
            float l = Mathf.Clamp01((crowd01 - 0.25f) / 0.75f);
            pitchK = 1f + 0.09f * l;
            gainK = Mathf.Pow(10f, 4f * l / 20f);
            levelUp = l >= 0.55f ? 1 : 0;
        }

        // ------------------------------------------------------------ 6. habits

        public enum Habit { Snort, GuardClick, LipSmack, Cough, Spit }

        /// <summary>
        /// One boxer's habits, from its name (the same every run): how often a minute, in the lulls, it snorts, clicks
        /// its guard, smacks its lips; the chance a body shot makes it cough and the break makes it spit; and how talkative
        /// it is (a share on the taunts' chance).
        /// </summary>
        public struct Habits
        {
            public float snort, guardClick, lipSmack, cough, spit, chatty;

            public static Habits For(string name)
            {
                uint h = (uint)VoiceSynth.Seed(name ?? "", Emotion5.Insult, 9, 9);
                float U(int shift) => ((h >> shift) & 0xff) / 255f;
                switch ((name ?? "").ToUpperInvariant())
                {
                    case "ZOMBIE": return new Habits { snort = 1f, guardClick = 0.5f, lipSmack = 3f, cough = 0.6f, spit = 0.9f, chatty = 0.3f };
                    case "GRANDPA": return new Habits { snort = 3f, guardClick = 2f, lipSmack = 1.5f, cough = 0.7f, spit = 0.6f, chatty = 1.2f };
                    case "TRUMP": return new Habits { snort = 4f, guardClick = 1f, lipSmack = 1.5f, cough = 0.25f, spit = 0.3f, chatty = 1.6f };
                }
                return new Habits
                {
                    snort = Mathf.Lerp(0.5f, 4f, U(0)),
                    guardClick = Mathf.Lerp(0.3f, 2.5f, U(8)),
                    lipSmack = Mathf.Lerp(0.2f, 1.5f, U(16)),
                    cough = Mathf.Lerp(0.15f, 0.5f, U(24)),
                    spit = Mathf.Lerp(0.2f, 0.8f, U(4)),
                    chatty = Mathf.Lerp(0.6f, 1.4f, U(12)),
                };
            }

            /// <summary>The per-minute rate of a lull habit (cough and spit are chances, not rates: 0 here).</summary>
            public float PerMinute(Habit h) => h == Habit.Snort ? snort : h == Habit.GuardClick ? guardClick : h == Habit.LipSmack ? lipSmack : 0f;
        }

        // ------------------------------------------------------------ 9-10. mix and crowd

        /// <summary>How much of a voice a camera hears: on a close shot (1) a ringside microphone, out wide (-1) the room's.</summary>
        public static float VoicePerspective(float close) => Mathf.Lerp(0.55f, 1.15f, Mathf.InverseLerp(-1f, 1f, close));

        /// <summary>How far a landed punch pumps the crowd bus down (0..1): every one a little, the hard ones more.</summary>
        public static float Pump(float force01) => Mathf.Lerp(0.12f, 0.45f, Mathf.Clamp01(force01));

        /// <summary>A crowd hears a punch and reacts 0.2-0.4 s later (it has to see it first).</summary>
        public static float CrowdLag(float spread01) => Mathf.Lerp(0.2f, 0.4f, Mathf.Clamp01(spread01));

        /// <summary>
        /// The home crowd's bias: a big moment by the home fighter is cheered harder (1.3), by the visitor less (0.7).
        /// <paramref name="home"/> -1 is a neutral hall (1).
        /// </summary>
        public static float HomeBias(int attackerCorner, int home) => home < 0 ? 1f : attackerCorner == home ? 1.3f : 0.7f;

        /// <summary>
        /// The syllables a crowd chants of a name: each vowel group a syllable (up to three), with the consonants before
        /// it as its onset and any after the last as its coda. "MATT" is one ("m-a-tt"), "SOKOL" two, "ZOMBIE" two.
        /// </summary>
        public static System.Collections.Generic.List<(string onset, string vowel, string coda)> Syllables(string name)
        {
            var o = new System.Collections.Generic.List<(string, string, string)>();
            string s = (name ?? "").ToLowerInvariant();
            int i = 0;
            string onset = "";
            while (i < s.Length && o.Count < 3)
            {
                char c = s[i];
                if (!char.IsLetter(c)) { i++; continue; }
                if (!IsVowel(c, i, s)) { onset += c; i++; continue; }
                int start = i;
                while (i < s.Length && IsVowel(s[i], i, s)) i++;
                o.Add((onset, s.Substring(start, i - start), ""));
                onset = "";
            }
            if (o.Count > 0 && onset.Length > 0)
            {
                var last = o[o.Count - 1];
                o[o.Count - 1] = (last.Item1, last.Item2, onset);
            }
            // A final silent e ("MIKE") is not a syllable of its own.
            if (o.Count > 1 && o[o.Count - 1].Item2 == "e" && o[o.Count - 1].Item3 == "")
            {
                var prev = o[o.Count - 2];
                o[o.Count - 2] = (prev.Item1, prev.Item2, o[o.Count - 1].Item1);
                o.RemoveAt(o.Count - 1);
            }
            return o;
        }

        static bool IsVowel(char c, int i, string s) => "aeiou".IndexOf(c) >= 0 || (c == 'y' && i > 0);
    }
}
