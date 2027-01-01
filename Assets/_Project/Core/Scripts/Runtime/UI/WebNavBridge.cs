using System.Runtime.InteropServices;

namespace PoBox.UI
{
    /// <summary>
    /// Updates the WebGL HTML page top nav bar (<c>Assets/WebGLTemplates/Po/index.html</c>) with the active
    /// tournament round (e.g. QUARTER 1/4, SEMI 1/2, FINAL), matchup (Red vs Blue), and bout clock.
    /// Dirty-checked so browser DOM writes only occur when displayed text actually changes.
    /// </summary>
    public static class WebNavBridge
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern void PoBoxWebNav_SetMatch(string stage, string red, string blue, string clock);
#endif

        static string _lastStage, _lastRed, _lastBlue, _lastClock;

        public static void SetMatch(string stage, string red, string blue, string clock)
        {
            stage ??= "";
            red ??= "";
            blue ??= "";
            clock ??= "";
            if (stage == _lastStage && red == _lastRed && blue == _lastBlue && clock == _lastClock) return;
            _lastStage = stage;
            _lastRed = red;
            _lastBlue = blue;
            _lastClock = clock;
#if UNITY_WEBGL && !UNITY_EDITOR
            PoBoxWebNav_SetMatch(stage, red, blue, clock);
#endif
        }

        public static void Clear() => SetMatch("", "", "", "");
    }
}
