using UnityEngine;
using UnityEngine.SceneManagement;

namespace PoBox.UI
{
    /// <summary>
    /// Demo (attract) mode: after <see cref="ShowcaseSettings.idleSeconds"/> with no key, click, touch, mouse move or
    /// gamepad button (from load, or from the last input) the HUD steps aside and the game shows itself. On the boxer
    /// screen it starts a bout between two random boxers; in a bout the broadcast cuts between the showcase shots
    /// (<see cref="ShowcaseSettings.cameras"/>, <see cref="ShowcaseSettings.cameraDwellSeconds"/> each); a finished
    /// bout's result stays up <see cref="ShowcaseSettings.resultSeconds"/>, then the next random pair fights. Every
    /// boxer is its trained brains as always (inference only). Any input ends it: the HUD comes back and the player
    /// has the game where it is. Only the Tab overlay (<see cref="DiagOverlay"/>) and a one-line caption stay up.
    /// In the editor it runs only with <see cref="ShowcaseSettings.runInEditor"/>, so tests are never taken over.
    /// </summary>
    public static class DemoMode
    {
        public static bool Active { get; private set; }
        /// <summary>Idle seconds since the last input (or since the game started), counted frame by frame.</summary>
        public static float IdleSeconds => _idle;
        public static bool Allowed => !Application.isEditor || ShowcaseSettings.Current.runInEditor;

        /// <summary>A frame longer than this (a load, a stall, a tab in the background) does not count as idle time.</summary>
        public const float LongFrameSeconds = 0.25f;

        static float _idle;

        /// <summary>One frame of no input: its length joins the idle clock unless it is a long frame.</summary>
        public static void Advance(float frameSeconds)
        {
            if (frameSeconds > 0f && frameSeconds <= LongFrameSeconds) _idle += frameSeconds;
        }

        // Play mode may start without a domain reload: statics from the last session would still say "demo".
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Active = false;
            _idle = 0f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Object.FindAnyObjectByType<ShowcaseRunner>() != null) return;
            var go = new GameObject("PoBox Showcase (demo mode, Tab overlay)");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<ShowcaseRunner>();
            go.AddComponent<DiagOverlay>();
        }

        /// <summary>Resets the pre-demo idle timer without stopping an already-active demo.</summary>
        public static void ResetIdle() => _idle = 0f;

        /// <summary>Input this frame: the idle clock starts again, and a running demo ends.</summary>
        public static void Touched()
        {
            _idle = 0f;
            if (Active) Stop();
        }

        public static void Begin()
        {
            if (Active) return;
            Active = true;
            Debug.Log($"[DemoMode] on after {IdleSeconds:0} s idle ({SceneManager.GetActiveScene().name})");
        }

        public static void Stop()
        {
            if (!Active) return;
            Active = false;
            Debug.Log("[DemoMode] off (input)");
        }
    }
}
