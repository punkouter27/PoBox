using System.Collections.Generic;
using PoBox.Broadcast;
using PoBox.League;
using PoBox.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace PoBox.UI
{
    /// <summary>The demo's clock and hands (DontDestroyOnLoad, made by <see cref="DemoMode"/>).</summary>
    [DefaultExecutionOrder(-50)]
    public sealed class ShowcaseRunner : MonoBehaviour
    {
        Vector3 _mouse;
        bool _mouseKnown;
        float _shotAt = -1f;
        int _shot;
        bool _leaving;
        float _hideAt;
        readonly List<(UIDocument doc, DisplayStyle was)> _hidden = new List<(UIDocument, DisplayStyle)>();

        void OnEnable() => SceneManager.sceneLoaded += Loaded;

        void OnDisable()
        {
            SceneManager.sceneLoaded -= Loaded;
            ShowHud();
        }

        void Loaded(Scene scene, LoadSceneMode mode)
        {
            _hidden.Clear();
            _shotAt = -1f;
            _hideAt = 0f;
            _leaving = false;
            // Fresh 30s idle window whenever returning to a scene (prevents Demo Mode firing on frame 1 of Menu load).
            if (!DemoMode.Active) DemoMode.ResetIdle();
        }

        void Update()
        {
            ShowcaseSettings s = ShowcaseSettings.Current;
            // Never allow demo mode during an 8-person tournament (live bout, results, returning to bracket, bracket open, or AUTO cup pending).
            bool inTournament = Career.Live || MenuView.CupReturning || !string.IsNullOrEmpty(Career.ActiveStage);
            MenuView menu = FindAnyObjectByType<MenuView>();
            if (menu != null && menu.CupOpen) inTournament = true;
            if (inTournament)
            {
                DemoMode.ResetIdle();
                if (DemoMode.Active) DemoMode.Stop();
                if (_hidden.Count > 0) ShowHud();
                if (_shotAt >= 0f) { BroadcastDirector.Instance?.Pin(null); _shotAt = -1f; }
                return;
            }

            if (AnyInput()) DemoMode.Touched();
            else if (DemoMode.Active || CanStartDemoOnMainMenu(menu)) DemoMode.Advance(Time.unscaledDeltaTime);
            else DemoMode.ResetIdle();

            if (!DemoMode.Active)
            {
                if (_hidden.Count > 0) ShowHud();
                if (_shotAt >= 0f) { BroadcastDirector.Instance?.Pin(null); _shotAt = -1f; }
                // Only enter demo mode from an untouched Main Menu after idleSeconds (30s) with no overlays/tourney active.
                if (DemoMode.Allowed && CanStartDemoOnMainMenu(menu) && DemoMode.IdleSeconds >= s.idleSeconds) DemoMode.Begin();
                return;
            }
            if (Time.unscaledTime >= _hideAt) { HideHud(); _hideAt = Time.unscaledTime + 0.5f; }
            if (_leaving) return;

            if (menu != null && menu.boxers != null && menu.boxers.Length >= 2)
            {
                // A random pair of boxers that can fight (a locked one would be refused and leave the screen hidden).
                var ready = new System.Collections.Generic.List<int>();
                for (int i = 0; i < menu.boxers.Length; i++) if (menu.Pickable(i)) ready.Add(i);
                if (ready.Count < 2) return;
                int a = Random.Range(0, ready.Count), b = Random.Range(0, ready.Count - 1);
                if (b >= a) b++;
                int red = ready[a], blue = ready[b];
                Debug.Log($"[DemoMode] bout: {menu.boxers[red].name} v {menu.boxers[blue].name}");
                menu.FightPair(red, blue);
                // Leaving only once the menu has really started the bout; otherwise try again next frame.
                _leaving = menu.Leaving;
                return;
            }

            BroadcastDirector director = BroadcastDirector.Instance;
            if (director != null && s.cameras != null && s.cameras.Length > 0 && Time.unscaledTime - _shotAt >= s.cameraDwellSeconds)
            {
                director.Pin(s.cameras[_shot++ % s.cameras.Length]);
                _shotAt = Time.unscaledTime;
            }

            Bout bout = Bout.Instance;
            if (bout != null && bout.Phase == BoutPhase.Results && bout.PhaseAge >= s.resultSeconds && MatchSelection.HasMenu)
            {
                _leaving = true;
                SceneManager.LoadSceneAsync(MatchSelection.MenuScene);     // the boxer screen starts the next pair
            }
        }

        /// <summary>True only when sitting untouched on the Main Menu (no tournament, no open sheet, not leaving).</summary>
        static bool CanStartDemoOnMainMenu(MenuView menu) =>
            menu != null && !menu.Leaving && !menu.CupOpen && !menu.SettingsOpen && !menu.TrainingOpen
            && !Career.Live && !MenuView.CupReturning;

        bool AnyInput()
        {
            bool moved = false;
            Vector3 mouse = Input.mousePosition;
            if (_mouseKnown && (mouse - _mouse).sqrMagnitude > 4f) moved = true;
            _mouse = mouse;
            _mouseKnown = true;
            // anyKeyDown covers the keyboard, the mouse buttons and gamepad (joystick) buttons
            return moved || Input.anyKeyDown || Input.touchCount > 0 || Input.mouseScrollDelta.sqrMagnitude > 0f;
        }

        /// <summary>
        /// The non-essential HUD out of sight (the Po standard, C13: "hide non-essential HUD"), remembering what was done.
        /// A document with a scoreboard (the HUD's board, the melee's) keeps it, and the clock, the round's banner and the
        /// result with it: its root takes the class "demo" and Theme.uss puts the buttons, chips and panels away. Any
        /// other document (the first screen) goes altogether, as before.
        /// </summary>
        void HideHud()
        {
            foreach (UIDocument doc in FindObjectsByType<UIDocument>())
            {
                if (doc == null || doc.gameObject == gameObject || doc.rootVisualElement == null) continue;
                bool known = false;
                foreach (var h in _hidden) if (h.doc == doc) { known = true; break; }
                if (known) continue;
                VisualElement root = doc.rootVisualElement;
                _hidden.Add((doc, root.resolvedStyle.display));
                if (root.Q<VisualElement>("board") != null) root.AddToClassList(DemoClass);
                else root.style.display = DisplayStyle.None;
            }
        }

        const string DemoClass = "demo";

        void ShowHud()
        {
            foreach (var (doc, _) in _hidden)
            {
                if (doc == null || doc.rootVisualElement == null) continue;
                doc.rootVisualElement.RemoveFromClassList(DemoClass);
                doc.rootVisualElement.style.display = StyleKeyword.Null;
            }
            _hidden.Clear();
        }
    }
}
