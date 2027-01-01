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
    /// The free-for-all's HUD (Assets/_Project/UI/Melee.uxml), on the anchors every screen has: the round and its time, the way
    /// back and the settings along the top, the version bottom right; every boxer
    /// in two rows of four (its colour, its name, and the count over it, SLIP, OUT or WINNER); the referee's calls
    /// (SimBus.Say) across the picture; the result, the arena's card, with REPLAY, SHARE, AGAIN and MENU when it is
    /// over. The frame and the physics and brains' costs are the Tab overlay's (DiagOverlay). It only reads <see cref="FreeForAll"/>.
    ///
    /// While they fight, with STATS on, the boxer whose own critic (MjBoxer.Value) expects the most is marked AI FAV: each critic
    /// judges its own boxer's prospects, so this is "who feels best about it", not a calibrated chance. The result
    /// turns the board into its table (each boxer's punches landed of thrown) and carries the fastest glove and the
    /// hardest punch, an instant REPLAY of the last knockdown (Mj/MjReplay.cs) and SHARE.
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
        VisualElement[] _rows = new VisualElement[0];
        Label[] _states = new Label[0];
        VisualElement _tagLayer;
        Label[] _tags = new Label[0];
        Camera _cam;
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

            VisualElement board = root.Q<VisualElement>("board");
            board.Clear();
            int n = rules.fighters.Length;
            // Sixteen (the boxers and their twins): four rows of four, each lower, so the board leaves the ring in sight.
            board.EnableInClassList("ffa-board--many", n > 8);
            // And what sits under the board (the referee's call) moves down with its four rows.
            root.EnableInClassList("melee--many", n > 8);
            _rows = new VisualElement[n];
            _states = new Label[n];
            for (int i = 0; i < n; i++)
            {
                Fighter f = rules.fighters[i];
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("ffa-row");
                row.style.borderTopColor = f != null ? f.cornerColor : Color.grey;
                var name = new Label(f != null ? f.displayName : "?") { pickingMode = PickingMode.Ignore };
                name.AddToClassList("ffa-name");
                var state = new Label("") { pickingMode = PickingMode.Ignore };
                state.AddToClassList("ffa-state");
                row.Add(name);
                row.Add(state);
                board.Add(row);
                _rows[i] = row;
                _states[i] = state;
            }

            // Floating GPU-composited boxer name tags (uses .wr-tag + style.translate, zero Yoga layout thrash).
            if (_safe != null)
            {
                _tagLayer = new VisualElement { name = "melee-tags", pickingMode = PickingMode.Ignore };
                _tagLayer.AddToClassList("wr-tags");
                _safe.Insert(1, _tagLayer);
                _tags = new Label[n];
                for (int i = 0; i < n; i++)
                {
                    Fighter f = rules.fighters[i];
                    var tag = new Label(f != null ? f.displayName.ToUpperInvariant() : "") { pickingMode = PickingMode.Ignore };
                    tag.AddToClassList("wr-tag");
                    tag.style.borderBottomColor = f != null ? f.cornerColor : Color.white;
                    tag.style.opacity = 0f;
                    _tagLayer.Add(tag);
                    _tags[i] = tag;
                }
            }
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
            PlaceMeleeTags();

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
            Fighter fav = over || !SettingsPage.Stats ? null : Favourite();
            string roundLabel = over ? $"{rules.Left} LEFT" : rules.Phase == FreeForAll.Stage.Break ? $"END R{rules.Round}" : $"R{rules.Round} {Bout.ClockText(rules.RoundTimeLeft)}";
            Set(_round, roundLabel);
            WebNavBridge.SetMatch("8-PLAYER MELEE", over && rules.Winner != null ? rules.Winner.displayName + " WINS" : $"{rules.Left} STANDING", "", roundLabel);
            for (int i = 0; i < _rows.Length; i++)
            {
                Fighter f = rules.fighters[i];
                if (f == null) continue;
                bool isOut = rules.IsOut(f), waiting = rules.IsWaiting(f), won = over && f == rules.Winner;
                int count = rules.CountOf(f);
                // Compact inline HP + status for the top-nav Melee strip so all 8 fighters stay scannable.
                string hpText = $"{Mathf.CeilToInt(Mathf.Clamp(f.Health, 0f, 100f))}";
                string text = over ? $"{(won ? "WIN " : isOut ? "KO " : "")}{f.stats.landed}/{f.stats.thrown}{Rating(rules, f)}"
                            : isOut ? "KO" : waiting ? "NEXT" : count >= 0 ? (count == 0 ? "DN" : $"{count}") : rules.Slipped(f) ? "SLIP" : f == fav ? $"★{hpText}" : hpText;
                Set(_states[i], text);
                _rows[i].EnableInClassList("ffa-row--fav", f == fav);
                _states[i].EnableInClassList("ffa-state--count", count >= 0 && !isOut && !won);
                _rows[i].EnableInClassList("ffa-row--out", isOut);
                _rows[i].EnableInClassList("ffa-row--waiting", waiting && !over);
                _rows[i].EnableInClassList("ffa-row--win", won);
            }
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

        /// <summary>The boxer still standing whose critic expects the most; none without trained critics.</summary>
        Fighter Favourite()
        {
            if (rules.Phase != FreeForAll.Stage.Fight) return null;
            Fighter best = null;
            foreach (Fighter f in rules.fighters)
            {
                if (f == null || f.boxer == null || f.boxer.Running == null || f.IsDown || !rules.InRing(f)) continue;
                if (best == null || f.boxer.Value > best.boxer.Value) best = f;
            }
            return best;
        }

        /// <summary>The fastest glove and the hardest punch (punches landed are on each boxer's row of the board).</summary>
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

        /// <summary>" · 1016 +16" for a boxer the result rated (FreeForAll.RatingChanges), else empty.</summary>
        static string Rating(FreeForAll rules, Fighter f)
        {
            string name = FreeForAll.BaseName(f.displayName);
            if (rules.RatingChanges == null || !rules.RatingChanges.TryGetValue(name, out float d)) return "";
            return $" · {League.LeagueTable.SavedElo(name):0} {d:+0;-0;+0}";
        }

        void PlaceMeleeTags()
        {
            if (_tagLayer == null || _tags.Length == 0 || _root?.panel == null) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) return;
            Rect box = _tagLayer.contentRect;
            bool showAny = rules.Phase == FreeForAll.Stage.Fight || rules.Phase == FreeForAll.Stage.Intro;
            for (int i = 0; i < _tags.Length && i < rules.fighters.Length; i++)
            {
                Label tag = _tags[i];
                Fighter f = rules.fighters[i];
                if (tag == null) continue;
                bool active = showAny && f != null && f.pelvis != null && rules.InRing(f);
                if (!active) { tag.style.opacity = 0f; continue; }
                Vector3 head = f.HeadPosition + Vector3.up * 0.32f;
                Vector3 vp = _cam.WorldToViewportPoint(head);
                if (vp.z <= 0.5f) { tag.style.opacity = 0f; continue; }
                Vector2 p = _tagLayer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, head, _cam));
                bool inBounds = p.x >= box.xMin + 40f && p.x <= box.xMax - 40f && p.y >= box.yMin + 340f && p.y <= box.yMax - 40f;
                tag.style.opacity = inBounds ? (f.IsDown ? 0.55f : 0.92f) : 0f;
                if (inBounds) tag.style.translate = new Translate(p.x - 52f, p.y - 34f, 0f);
            }
        }
    }
}
