namespace PoBox.Mj
{
    /// <summary>
    /// The match's own clock: physics steps taken since the match began, times the step length. What the rules and the
    /// bodies time things by ("0.35 s since the last punch was noted", "the grace after getting up"), instead of
    /// UnityEngine.Time.time (owner's spec 2026-12-02, item 2).
    ///
    /// Time.time is the game's clock since it started, as a float, read on a rendered frame or a physics step: its
    /// rounding depends on how long the game has been running, so "70 steps since" (0.35 s) came out a hair either side
    /// of 0.35 from one run to the next, and the same seeded bout drifted apart after its first punches. This counts
    /// whole steps from zero at each match, so every run of a match reads the same times.
    /// </summary>
    public static class SimClock
    {
        /// <summary>Physics steps taken since the match began.</summary>
        public static long Steps { get; private set; }
        /// <summary>The length of one step, seconds (the ring's model's timestep).</summary>
        public static double StepSeconds { get; private set; } = 0.005;
        /// <summary>Seconds since the match began, in whole steps.</summary>
        public static float Now => (float)(Steps * StepSeconds);

        /// <summary>
        /// Seconds since a time this clock gave (<see cref="Now"/>); a time from before the clock last started again (a
        /// match ago, so later than now) is long ago: +infinity.
        /// </summary>
        public static float Since(float stamp) => stamp > Now ? float.PositiveInfinity : Now - stamp;

        /// <summary>A new match: the clock back to zero (the bout and the free-for-all call it as each match begins).</summary>
        public static void Restart() => Steps = 0;

        /// <summary>One physics step taken (the ring calls it after each).</summary>
        public static void Advance(double stepSeconds)
        {
            if (stepSeconds > 0.0) StepSeconds = stepSeconds;
            Steps++;
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Steps = 0;
            StepSeconds = 0.005;
        }
    }
}
