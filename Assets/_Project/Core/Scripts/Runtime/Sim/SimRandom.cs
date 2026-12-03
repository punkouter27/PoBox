using System;

namespace PoBox.Sim
{
    /// <summary>
    /// The match's own randomness (owner's spec 2026-12-02, item 2): every draw that can change what happens in the
    /// ring (how long a dazed boxer stays down, a beaten one's last try, the walk-on move picked) comes from here, seeded
    /// at the start of each match from the bout's seed. UnityEngine.Random is shared with the cameras, the effects
    /// and the sound, which draw from it once a rendered frame, so the same match drew differently at 1x and 4x.
    ///
    /// SplitMix64: the same sequence for the same seed on every machine, runtime and build.
    /// </summary>
    public static class SimRandom
    {
        static ulong _state = 42;

        /// <summary>The seed the current match was started from.</summary>
        public static ulong Seed { get; private set; } = 42;

        public static void Reset(ulong seed)
        {
            Seed = seed;
            _state = seed;
        }

        /// <summary>A seed for one part of a match (a boxer's observation lag, say) from the match's seed and a salt.</summary>
        public static int Derive(ulong seed, ulong salt)
        {
            ulong s = seed ^ (salt * 0x9E3779B97F4A7C15UL);
            return (int)(Mix(ref s) & 0x7FFFFFFF);
        }

        public static ulong NextUInt64() => Mix(ref _state);

        /// <summary>A number in [0, 1).</summary>
        public static double Value() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

        /// <summary>A float in [min, max) (max when they are equal).</summary>
        public static float Range(float min, float max) => min + (float)Value() * (max - min);

        /// <summary>An int in [min, max); min when the range is empty.</summary>
        public static int Range(int min, int max)
        {
            if (max <= min) return min;
            return min + (int)(NextUInt64() % (ulong)(max - min));
        }

        static ulong Mix(ref ulong s)
        {
            ulong z = s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnLoad() => Reset(42);
    }
}
