using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace PoBox.Sim
{
    public enum SimSpeed { Half, Normal, Double, Quad, Headless }

    /// <summary>
    /// The match speed (owner's spec 2026-12-02, item 2): 0.5x, 1x, 2x, 4x and headless.
    ///
    /// Speed changes only how many physics steps run in a second of the wall clock, never the step itself (a trained
    /// policy was taught at one step length): the bout's and the free-for-all's rules, the clock, the count and every
    /// draw from <see cref="SimRandom"/> run on the physics step, so the same match with the same seed plays out the same
    /// at every speed. Headless also stops drawing (one frame in <see cref="HeadlessRenderInterval"/>), pauses the
    /// audio and lets a frame carry up to a second of steps, so the machine goes as fast as the simulation can.
    /// </summary>
    public static class SpeedControl
    {
        public const float HeadlessScale = 20f;
        public const int HeadlessRenderInterval = 60;
        const float UsualMaxDelta = 1f / 3f;

        /// <summary>The time scale a speed runs at.</summary>
        public static float Scale(SimSpeed s)
        {
            switch (s)
            {
                case SimSpeed.Half: return 0.5f;
                case SimSpeed.Normal: return 1f;
                case SimSpeed.Double: return 2f;
                case SimSpeed.Quad: return 4f;
                case SimSpeed.Headless: return HeadlessScale;
                default: throw new ArgumentOutOfRangeException(nameof(s), s, null);
            }
        }

        /// <summary>The speed whose scale is nearest this one (a scale between two goes to the slower).</summary>
        public static SimSpeed Nearest(float scale)
        {
            SimSpeed best = SimSpeed.Normal;
            float gap = float.MaxValue;
            foreach (SimSpeed s in (SimSpeed[])Enum.GetValues(typeof(SimSpeed)))
            {
                float g = Mathf.Abs(Mathf.Log(Mathf.Max(scale, 1e-3f)) - Mathf.Log(Scale(s)));
                if (g < gap - 1e-6f) { gap = g; best = s; }
            }
            return best;
        }

        public static SimSpeed Current { get; private set; } = SimSpeed.Normal;
        /// <summary>True while cycling between bouts of an active Cup tournament so chosen 1x/2x speed persists.</summary>
        public static bool KeepAcrossScenes;
        public static bool Headless => Current == SimSpeed.Headless;
        /// <summary>The time scale the current speed asks for (before a pause or the bullet time after a knockout).</summary>
        public static float CurrentScale => Scale(Current);

        public static event Action<SimSpeed> Changed;

        /// <summary>Sets the speed. The bout applies the scale every frame; with no bout (the free-for-all) it is applied here.</summary>
        public static void Set(SimSpeed speed)
        {
            bool wasHeadless = Headless;
            Current = speed;
            if (Headless != wasHeadless) ApplyHeadless(Headless);
            if (Bout.Instance == null) Time.timeScale = CurrentScale;
            Changed?.Invoke(speed);
        }

        static void ApplyHeadless(bool on)
        {
            OnDemandRendering.renderFrameInterval = on ? HeadlessRenderInterval : 1;
            AudioListener.pause = on;
            Time.maximumDeltaTime = on ? 1f : UsualMaxDelta;
        }

        /// <summary>
        /// "-speed half|normal|double|quad|headless" (or 0.5, 1, 2, 4) on the command line, or POBOX_SPEED in the
        /// environment, as the game starts: a batch of headless matches with no one at the screen.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FromCommandLine()
        {
            string want = Environment.GetEnvironmentVariable("POBOX_SPEED");
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-speed") want = args[i + 1];
            if (!string.IsNullOrEmpty(want) && TryParse(want, out SimSpeed s)) Set(s);
        }

        public static bool TryParse(string text, out SimSpeed speed)
        {
            speed = SimSpeed.Normal;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim().ToLowerInvariant().TrimEnd('x');
            switch (text)
            {
                case "half": case "0.5": speed = SimSpeed.Half; return true;
                case "normal": case "1": speed = SimSpeed.Normal; return true;
                case "double": case "2": speed = SimSpeed.Double; return true;
                case "quad": case "4": speed = SimSpeed.Quad; return true;
                case "headless": speed = SimSpeed.Headless; return true;
                default: return false;
            }
        }

        // Statics outlive a play session when domain reload is off: start every session at 1x, drawn and heard.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            if (Headless) ApplyHeadless(false);
            Current = SimSpeed.Normal;
            KeepAcrossScenes = false;
            Changed = null;
        }
    }
}
