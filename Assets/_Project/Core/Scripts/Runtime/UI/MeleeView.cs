using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Broadcast;
using PoBox.Fx;
using PoBox.Mj;
using PoBox.Sim;
using static PoBox.UI.Ui;

namespace PoBox.UI
{
    /// <summary>
    /// The free-for-all's HUD (Assets/_Project/UI/Melee.uxml), on the anchors every screen has: the round and its time,
    /// speed/pause/home/settings along the top, the version bottom right; the referee's calls (SimBus.Say) across the
    /// picture; and the result card with REPLAY, SHARE, AGAIN and MENU when it is over. Live standing count and clock
    /// also mirror to the WebGL top nav bar via <see cref="WebNavBridge"/>. It only reads <see cref="FreeForAll"/>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MeleeView : MonoBehaviour
    {
        public FreeForAll rules;
        [Tooltip("Seconds a call of the referee's stays up.")]
        public float callSeconds = 2.5f;

        UIDocument _doc;
        VisualElement _root, _safe, _result, _sheet, _gearIcon, _closeIcon;
        Label _round, _winner, _method, _call, _stats;
        Button _replay, _speed, _pause;
        Glyph _pauseGlyph;
        static readonly SimSpeed[] SpeedCycle = { SimSpeed.Normal, SimSpeed.Double, SimSpeed.Quad, SimSpeed.Half };
        static readonly string[] SpeedLabels = { "1x", "2x", "4x", "0.5x" };
        bool _wasOver, _replaying, _paused;
        readonly SafeArea _safeArea = new SafeArea();
        SettingsPage _settings;
        bool _leaving;
        float _nextText, _callUntil;
        int _callPriority;

        public bool SettingsOpen => _sheet != null && !_sheet.ClassListContains("hidden");
        public bool ResultOpen => _result != null && !_result.ClassListContains("hidden");
        public SettingsPage Settings => _settings;
        public VisualElement Root => _root;

        void OnEnable()
        {
            _doc = GetComponent<UIDocument>();
            // _root is kept: enabled again on the same tree, the buttons keep the handlers they have (clearing it hooked
            // them twice, and the gear opened and closed the settings in one tap); a new tree is built by Build.
            SimBus.Line += OnLine;
            SimBus.Knockdown += OnKnockdown;
        }

        void OnDisable()
        {
            _paused = false;
            SimBus.Line -= OnLine;
            SimBus.Knockdown -= OnKnockdown;
            if (!SpeedControl.Headless) SpeedControl.Set(SimSpeed.Normal);
        }

        /// <summary>A punch put someone down: the replay keeps the seconds around it.</summary>
        void OnKnockdown(Fighter f, HitEvent cause)
        {
            if (cause.attacker != null && MjReplay.Instance != null) MjReplay.Instance.Mark();
        }

        void OnLine(string text, int priority)
        {
            // A call does not cut off a more important one still up.
            if (Time.unscaledTime < _callUntil && priority < _callPriority) return;
            _callPriority = priority;
            _callUntil = Time.unscaledTime + callSeconds;
            if (_call != null) _call.text = text;
        }

        void Build()
        {
            VisualElement root = _doc.rootVisualElement;
            if (root == null || root == _root) return;
            _root = root;
            _safe = root.Q<VisualElement>("safe");
            _round = root.Q<Label>("title");
            _call = root.Q<Label>("call");
            _result = root.Q<VisualElement>("result");
            _winner = root.Q<Label>("winner");
            _method = root.Q<Label>("method");
            _stats = root.Q<Label>("stats");
            _sheet = root.Q<VisualElement>("menu-sheet");
            root.Q<Button>("back").clicked += ToMenu;
            root.Q<Button>("leave").clicked += ToMenu;
            _speed = root.Q<Button>("speed");
            if (_speed != null)
            {
                _speed.clicked += CycleSpeed;
                RefreshSpeed();
            }
            _pause = root.Q<Button>("pause");
            _pauseGlyph = root.Q<Glyph>("pause-glyph");
            if (_pause != null) _pause.clicked += TogglePause;
            RefreshPause();
            // The result goes the moment AGAIN is pressed, not at the next refresh: until then a stale card was still up
            // over the new match, and its buttons pressable.
            root.Q<Button>("again").clicked += () => { _paused = false; SpeedControl.Set(SpeedControl.Current); RefreshPause(); StopReplay(); rules.Restart(); ShowResult(); };
            _replay = root.Q<Button>("replay");
            if (_replay != null) _replay.clicked += PlayReplay;
            Button share = root.Q<Button>("share");
            if (share != null) share.clicked += () => StartCoroutine(Share.Shot(rules.Winner != null ? $"{rules.Winner.displayName} is the last one standing: {rules.Method} · PoBox" : $"{rules.Method} · PoBox"));
            root.Q<Button>("menu").clicked += GearOrClose;
            _gearIcon = root.Q<VisualElement>("menu-gear");
            _closeIcon = root.Q<VisualElement>("menu-close");
            // The one overlay rule: a tap on the picture puts away whatever is open over it.
            root.Q<VisualElement>("picture").RegisterCallback<PointerDownEvent>(_ => Open(_sheet, false));
            SettingsPage.Load();
            _settings = new SettingsPage(root, null);
            Frame(root);
        }

        public void ToggleSettings() => Open(_sheet, !SettingsOpen);
        /// <summary>The top-right button: opens the settings, or closes them when they are open (matches Menu &amp; Arena).</summary>
        public void GearOrClose() => Open(_sheet, !SettingsOpen);
        /// <summary>The settings, open on one of their tabs (0 AUDIO, 1 PLAY, 2 DEV).</summary>
        public void OpenSettings(int tab) { Open(_sheet, true); _settings?.ShowTab(tab); }

        /// <summary>The settings, with the result put away while they are up: both are docked in the same place.</summary>
        void Open(VisualElement which, bool open)
        {
            ScreenChrome.Show(which, open, _sheet);
            _gearIcon?.EnableInClassList("hidden", SettingsOpen);
            _closeIcon?.EnableInClassList("hidden", !SettingsOpen);
            if (open && which == _sheet) _settings?.Refresh();
            ShowResult();
        }

        void ShowResult()
        {
            _result?.EnableInClassList("hidden", rules == null || rules.Phase != FreeForAll.Stage.Over || MjReplay.Playing || SettingsOpen);
        }

        void Update()
        {
            if (_doc == null || rules == null) return;
            Build();
            if (_root == null) return;
            _safeArea.Fit(_root, _safe);
            if (Input.GetKeyDown(KeyCode.Escape)) Back();
            if (Input.GetKeyDown(KeyCode.P) && !SettingsOpen) TogglePause();
#if UNITY_EDITOR || DEBUG
            if (Input.GetKeyDown(KeyCode.F3)) SettingsPage.ToggleStats();     // Tab is the diagnostics overlay's (DiagOverlay)
#endif
            _call.EnableInClassList("hidden", Time.unscaledTime >= _callUntil);

            if (Time.unscaledTime < _nextText) return;
            _nextText = Time.unscaledTime + 0.25f;      // four times a second: text made every frame is garbage every frame
            Frame(_root);
            if (SettingsOpen && _settings.Armed) _settings.Refresh();

            bool over = rules.Phase == FreeForAll.Stage.Over;
            // Out of a result into the same bout again: nothing recorded is of it.
            if (_wasOver && !over && MjReplay.Instance != null) MjReplay.Instance.Clear();
            if (_replaying && !MjReplay.Playing) _replaying = false;
            if (!over) StopReplay();
            _wasOver = over;
            string roundLabel = over ? $"{rules.Left} LEFT" : rules.Phase == FreeForAll.Stage.Break ? $"END R{rules.Round}" : $"R{rules.Round} {Bout.ClockText(rules.RoundTimeLeft)}";
            Set(_round, roundLabel);
            WebNavBridge.SetMatch("8-PLAYER MELEE", over && rules.Winner != null ? rules.Winner.displayName + " WINS" : $"{rules.Left} STANDING", "", roundLabel);
            ShowResult();
            if (over)
            {
                Set(_winner, rules.Winner != null ? rules.Winner.displayName + " WINS" : "NO WINNER");
                Set(_method, rules.Method);
                Set(_stats, Leaders());
                // Offered once the last fall has finished and the ring has stopped (FreeForAll's settle).
                _replay?.EnableInClassList("hidden", MjReplay.Instance == null || !MjReplay.Instance.HasClip || Bout.SimRunning);
            }
        }

        /// <summary>The fastest glove and the hardest punch.</summary>
        string Leaders()
        {
            Fighter fast = null, hard = null;
            foreach (Fighter f in rules.fighters)
            {
                if (f == null) continue;
                if (fast == null || PunchStats.FastestKmh(f) > PunchStats.FastestKmh(fast)) fast = f;
                if (hard == null || f.stats.peakImpulse > hard.stats.peakImpulse) hard = f;
            }
            if (fast == null) return "";
            return $"FASTEST {fast.displayName} {PunchStats.FastestKmh(fast):0} km/h · HARDEST {hard.displayName} {hard.stats.peakImpulse:0} N·s";
        }

        void PlayReplay()
        {
            MjReplay replay = MjReplay.Instance;
            if (replay == null || Bout.SimRunning) return;
            if (replay.LastMarkRingOut)
            {
                // The last one out went through the ropes (owner 2026-12-16): the fall itself, in slow motion.
                replay.NextSlower = 0.5f;
                replay.NextLastSeconds = 4f;
            }
            if (!replay.Play()) return;
            _replaying = true;
            _result.AddToClassList("hidden");
            SimBus.Say("REPLAY", 3);
        }

        static void StopReplay()
        {
            if (MjReplay.Playing) MjReplay.Instance.Stop();
        }

        /// <summary>The phone's back button (Escape): puts away what is open, then the replay, then goes back to the menu.</summary>
        public void Back()
        {
            if (SettingsOpen) { Open(_sheet, false); return; }
            if (MjReplay.Playing) { StopReplay(); return; }
            ToMenu();
        }

        void TogglePause()
        {
            if (rules == null || rules.Phase == FreeForAll.Stage.Over) return;
            _paused = !_paused;
            if (_paused) Time.timeScale = 0f;
            else SpeedControl.Set(SpeedControl.Current);
            RefreshPause();
            if (_paused) SimBus.Say("PAUSED", 3);
        }

        void RefreshPause()
        {
            if (_pauseGlyph != null) _pauseGlyph.kind = _paused ? GlyphKind.Play : GlyphKind.Pause;
            _pause?.EnableInClassList("btn--on", _paused);
        }

        void CycleSpeed()
        {
            _paused = false;
            int idx = System.Array.IndexOf(SpeedCycle, SpeedControl.Current);
            SpeedControl.Set(SpeedCycle[(idx + 1) % SpeedCycle.Length]);
            RefreshSpeed();
            RefreshPause();
        }

        void RefreshSpeed()
        {
            if (_speed == null) return;
            int idx = System.Array.IndexOf(SpeedCycle, SpeedControl.Current);
            _speed.text = idx >= 0 ? SpeedLabels[idx] : "1x";
        }

        void ToMenu()
        {
            if (_leaving || !MatchSelection.HasMenu) return;
            _leaving = true;
            _paused = false;
            if (!SpeedControl.Headless) SpeedControl.Set(SimSpeed.Normal);
            SceneManager.LoadSceneAsync(MatchSelection.MenuScene);
        }
    }
}
