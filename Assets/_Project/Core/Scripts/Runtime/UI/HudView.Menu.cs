using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Audio;
using PoBox.Broadcast;
using PoBox.Diag;
using PoBox.Fx;
using PoBox.League;
using PoBox.Mj;
using PoBox.Sim;
using static PoBox.UI.Ui;

namespace PoBox.UI
{
    /// <summary>The menu sheet, the ladder page, the drag on the picture, and the way back to the first screen.</summary>
    public partial class HudView
    {
        void BuildLeagueRows()
        {
            VisualElement host = _pages[1];
            if (host == null) return;
            host.Clear();
            string[] classes = { "lg-rank", "lg-name", "lg-badge", "lg-elo", "lg-record" };
            // What the columns are: the rating and the record were two unlabelled numbers side by side.
            string[] heads = { "#", "BOXER", "", "RATING", "W-L-D" };
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("lg-row");
            head.AddToClassList("lg-head");
            for (int c = 0; c < classes.Length; c++)
            {
                var l = new Label(heads[c]) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("lg-cell");
                l.AddToClassList(classes[c]);
                head.Add(l);
            }
            host.Add(head);
            for (int r = 0; r < LeagueRows; r++)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("lg-row");
                _leagueCells[r] = new Label[classes.Length];
                for (int c = 0; c < classes.Length; c++)
                {
                    var l = new Label("") { pickingMode = PickingMode.Ignore };
                    l.AddToClassList("lg-cell");
                    l.AddToClassList(classes[c]);
                    row.Add(l);
                    _leagueCells[r][c] = l;
                }
                host.Add(row);
                _leagueRows[r] = row;
            }
        }

        void HookMenu()
        {
            Hook(_root.Q<Button>("m-restart"), () => { StopReplay(); if (bout != null) bout.Restart(); CloseMenu(); });
            Hook(_root.Q<Button>("m-next"), () => { StopReplay(); if (bout != null) bout.NewBout(); CloseMenu(); });
            Hook(_root.Q<Button>("m-replay"), () => { CloseMenu(); PlayReplay(); });

            string[] cams = { "cam-auto", "cam-wide", "cam-orbit", "cam-follow" };
            Shot?[] shots = { null, Shot.Wide, Shot.Orbit, Shot.ShoulderRed };
            for (int i = 0; i < cams.Length; i++)
            {
                int index = i;
                _camButtons[i] = _root.Q<Button>(cams[i]);
                Hook(_camButtons[i], () => { if (director != null) director.Pin(shots[index]); RefreshMenu(); });
            }

            // 0.5x to 4x (SpeedControl; headless is for batches, -speed headless, not a button).
            for (int i = 0; i < SpeedNames.Length; i++)
            {
                int index = i;
                _speedButtons[i] = _root.Q<Button>(SpeedNames[i]);
                Hook(_speedButtons[i], () => { SpeedControl.Set(Speeds[index]); RefreshMenu(); });
            }

            // The settings the first screen has too, with the ladder to reset and the brain cam.
            _settings = new SettingsPage(_root, league, brain: true);
        }

        /// <summary>A sideways drag on the picture turns the orbit camera, taking it on air first. AUTO in the menu gives the cameras back.</summary>
        void HookPicture()
        {
            if (_picture == null) return;
            _picture.RegisterCallback<PointerDownEvent>(e =>
            {
                // The menu lies over the picture: a tap on what is left of it puts it away.
                if (CloseOverlays()) return;
                _dragX = e.position.x;
                _dragging = true;
                _dragTurned = false;
                _picture.CapturePointer(e.pointerId);
            });
            _picture.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_dragging || director == null) return;
                float dx = e.position.x - _dragX;
                // A tap, or a finger resting, is not a drag: the cameras are only taken by a real one.
                if (director.Pinned != Shot.Orbit && Mathf.Abs(dx) < 24f) return;
                _dragX = e.position.x;
                _dragTurned = true;
                director.TurnOrbit(-dx * 0.25f);
            });
            _picture.RegisterCallback<PointerUpEvent>(e =>
            {
                // A tap (not a drag) during the replay after a knockout skips it: the result card comes back (the
                // replay hides it, and only Escape could stop it, which a phone may not have).
                bool tap = _dragging && !_dragTurned;
                EndDrag(e.pointerId);
                if (tap && _replaying) StopReplay();
                else if (tap && bout != null && bout.Phase == BoutPhase.WalkOn && !MenuOpen && !ResultsOpen) bout.SkipWalkOn();
            });
            // A touch the system cancels, or a capture lost to anything else, ends the drag: otherwise the next
            // touch anywhere would turn the camera.
            _picture.RegisterCallback<PointerCancelEvent>(e => EndDrag(e.pointerId));
            _picture.RegisterCallback<PointerCaptureOutEvent>(_ => _dragging = false);
        }

        void EndDrag(int pointerId)
        {
            if (!_dragging) return;
            _dragging = false;
            if (_picture.HasPointerCapture(pointerId)) _picture.ReleasePointer(pointerId);
            RefreshMenu();
        }

        /// <summary>Back to the first screen to choose another pair. Not offered when the build has no such screen.</summary>
        void HookBoxers(int slot, Button b, Label word)
        {
            _boxers[slot] = b;
            _boxersWords[slot] = word;
            _boxersBase[slot] = word != null ? word.text : "";
            if (b == null) return;
            b.EnableInClassList("hidden", !MatchSelection.HasMenu);
            b.clicked += ToBoxers;
        }

        /// <summary>
        /// Leaves for the first screen, once: a second tap while the scene is loading would load it twice. It
        /// loads in the background; meanwhile both BOXERS buttons are dimmed and their word trails dots.
        /// </summary>
        /// <summary>Shows the active 8-person tournament round badge (Quarter / Semi / Final) on the Arena top nav bar.</summary>
        void RefreshCupStage()
        {
            if (_cupStage == null) return;
            string stage = Career.ActiveStage;
            if (string.IsNullOrEmpty(stage) && Career.Live)
            {
                Career c = Career.Load();
                if (c != null && c.Next(out int matchIndex, out _, out _))
                {
                    stage = Career.StageLabel(matchIndex);
                    Career.ActiveStage = stage;
                }
            }
            bool show = !string.IsNullOrEmpty(stage);
            Set(_cupStage, stage ?? "");
            _cupStage.EnableInClassList("hidden", !show);
            _root?.EnableInClassList("cup-live", show);
        }

        public void ToBoxers()
        {
            if (_leaving || !MatchSelection.HasMenu) return;
            _leaving = true;
            AnyMenuOpen = false;
            if (bout != null && bout.Paused) bout.TogglePause();
            // Returning from a finished Cup bout (including clicking MENU after FINAL): re-open the bracket and keep chosen speed while auto-running.
            if (!string.IsNullOrEmpty(Career.ActiveStage) && bout != null && bout.Phase == BoutPhase.Results)
                MenuView.CupReturning = true;
            SpeedControl.KeepAcrossScenes = MenuView.CupReturning;
            Career.Live = false;
            Career.ActiveStage = null;
            MatchSelection.Clear();
            foreach (Button b in _boxers) if (b != null) b.AddToClassList("btn--busy");
            SceneManager.LoadSceneAsync(MatchSelection.MenuScene);
        }

        void TogglePauseButton()
        {
            if (bout == null || bout.Phase == BoutPhase.Results) return;
            _menuAutoPaused = false;
            bool paused = bout.TogglePause();
            RefreshPauseIcon();
            if (paused) SimBus.Say("PAUSED", 3);
        }

        void CycleSpeed()
        {
            int cur = System.Array.IndexOf(TopSpeedCycle, SpeedControl.Current);
            SimSpeed next = TopSpeedCycle[(cur + 1) % TopSpeedCycle.Length];
            SpeedControl.Set(next);
            RefreshMenu();
        }

        void RefreshSpeedChip()
        {
            if (_speed == null) return;
            int idx = System.Array.IndexOf(TopSpeedCycle, SpeedControl.Current);
            if (idx < 0) idx = 0;
            _speed.text = TopSpeedLabels[idx];
            _speed.EnableInClassList("btn--on", SpeedControl.Current != SimSpeed.Normal);
        }

        void RefreshPauseIcon()
        {
            bool paused = bout != null && bout.Paused;
            if (_pauseGlyph != null) _pauseGlyph.kind = paused ? GlyphKind.Play : GlyphKind.Pause;
            _pause?.EnableInClassList("btn--on", paused);
        }

        /// <summary>The phone's back button (Escape): puts away what is open, then the replay, then goes back to the first screen.</summary>
        public void Back()
        {
            if (CloseOverlays()) return;
            if (MjReplay.Playing) { StopReplay(); return; }
            ToBoxers();
        }

        /// <summary>The one overlay rule: a tap outside the menu puts it away. True when there was one to put away.</summary>
        bool CloseOverlays()
        {
            if (MenuOpen) { CloseMenu(); return true; }
            return false;
        }

        public void ToggleMenu()
        {
            if (MenuOpen) CloseMenu(); else OpenMenu(0);
        }

        public void OpenMenu(int tab)
        {
            if (_menuSheet == null) return;
            _menuSheet.RemoveFromClassList("hidden");
            AnyMenuOpen = true;
            if (MatchSelection.HasHumanPlayer && bout != null && !bout.Paused && bout.Phase != BoutPhase.Results)
            {
                bout.TogglePause();
                _menuAutoPaused = true;
            }
            if (_menuGlyph != null) _menuGlyph.kind = GlyphKind.Close;
            RefreshPauseIcon();
            ShowResults();
            ShowTab(tab);
        }

        /// <summary>The results card is up when the bout is over and the menu is not in its place.</summary>
        void ShowResults()
        {
            if (_results != null) _results.EnableInClassList("hidden", bout == null || bout.Phase != BoutPhase.Results || MenuOpen || MjReplay.Playing);
        }

        /// <summary>The menu's SETTINGS tab, open on one of the settings' own tabs (0 AUDIO, 1 PLAY, 2 DEV).</summary>
        public void OpenSettings(int tab)
        {
            OpenMenu(2);
            _settings?.ShowTab(tab);
        }

        public void CloseMenu()
        {
            if (_menuSheet == null) return;
            _menuSheet.AddToClassList("hidden");
            AnyMenuOpen = false;
            if (_menuAutoPaused && bout != null && bout.Paused) bout.TogglePause();
            _menuAutoPaused = false;
            if (_menuGlyph != null) _menuGlyph.kind = GlyphKind.Menu;
            RefreshPauseIcon();
            ShowResults();
        }

        public void ShowTab(int tab)
        {
            for (int i = 0; i < 3; i++)
            {
                if (_tabs[i] != null) _tabs[i].EnableInClassList("seg-btn--on", i == tab);
                if (_pages[i] != null) _pages[i].EnableInClassList("hidden", i != tab);
            }
            if (tab == 1) RefreshLeague();
            RefreshMenu();
        }

        void RefreshMenu()
        {
            if (_root == null) return;
            Shot? pinned = director != null ? director.Pinned : null;
            Shot?[] shots = { null, Shot.Wide, Shot.Orbit, Shot.ShoulderRed };
            for (int i = 0; i < _camButtons.Length; i++)
                if (_camButtons[i] != null) _camButtons[i].EnableInClassList("btn--on", pinned == shots[i]);

            for (int i = 0; i < _speedButtons.Length; i++)
                if (_speedButtons[i] != null) _speedButtons[i].EnableInClassList("btn--on", SpeedControl.Current == Speeds[i]);
            RefreshSpeedChip();

            if (_mNextWord != null && bout != null)
                Set(_mNextWord, bout.fixedEntrants ? "REMATCH" : "NEXT");
            Label ctrlLegend = _root.Q<Label>("m-controls-hint");
            if (ctrlLegend != null)
            {
                bool human = MatchSelection.HasHumanPlayer;
                ctrlLegend.EnableInClassList("hidden", !human);
                if (human)
                {
                    Set(ctrlLegend, MatchSelection.TwoPlayer
                        ? "P1 RED: WASD + R/T Jab, F/G Hook, V/B Upper, LShift Guard  ·  P2 BLUE: Arrows + U/I (7/4) Jab, J/K (8/5) Hook, N/M (9/6) Upper, RShift/0 Guard"
                        : "1P: WASD Move · R/T Jab · F/G Hook · V/B Uppercut · Space/Shift Guard · P Pause");
                }
            }
            RefreshPauseIcon();

            if (_settings != null) _settings.Refresh();
        }

        void RefreshLeague()
        {
            if (league == null) return;
            List<LeagueTable.Row> rows = league.Sorted();
            for (int r = 0; r < LeagueRows; r++)
            {
                bool has = r < rows.Count;
                if (_leagueRows[r] != null) _leagueRows[r].style.visibility = has ? Visibility.Visible : Visibility.Hidden;
                if (!has || _leagueCells[r] == null) continue;
                LeagueTable.Row row = rows[r];
                PolicyProfile p = league.ProfileFor(row.name);
                _leagueCells[r][0].text = (r + 1).ToString();
                _leagueCells[r][1].text = row.name;
                // The boxer's record in the CPU league's bouts (tools/elo.py), for reference: ratings start at 1200.
                string cpu = LeagueTable.CpuRecord(row.name);
                _leagueCells[r][2].text = cpu.Length > 0 ? "CPU " + cpu : p != null ? p.Badge : "";
                _leagueCells[r][3].text = row.elo.ToString("0");
                _leagueCells[r][4].text = $"{row.wins}-{row.losses}-{row.draws}";
                bool live = bout != null && ((bout.red != null && bout.red.displayName == row.name) || (bout.blue != null && bout.blue.displayName == row.name));
                _leagueRows[r].EnableInClassList("lg-row--live", live);
            }
        }
    }
}
