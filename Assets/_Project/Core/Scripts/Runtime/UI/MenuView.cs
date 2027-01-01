using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.League;
using PoBox.Sim;
using static PoBox.UI.Ui;

namespace PoBox.UI
{
    /// <summary>
    /// The first screen: who is in the red corner, who is in the blue, and FIGHT.
    ///
    /// One grid, two cards to a row, a card for every trained boxer. The first tap puts a boxer in the red
    /// corner, the next in the blue, and so on, and a card in a corner says which. The two corners always hold
    /// different boxers: tapping the one already in the other corner swaps them over. (A boxer against a copy
    /// of itself was tried on 2026-10-01: two Matts settle into a perfectly matched stand-off and neither
    /// throws a punch.) One portrait screen, nothing scrolls: four rows of two share the height, room for
    /// eight. The pairing is written on FIGHT itself.
    ///
    /// The settings icon top-right opens the settings as a sheet (the readings are the Tab overlay's, DiagOverlay).
    /// The thumb row at the bottom holds CUP, FIGHT and ALL; over it SKILLS (the skills contest on the walk race's track,
    /// whose menu also runs any one event by hand) and PLAY (1P, 2P and the heavy bag). FIGHT loads the arena in the
    /// background; while it does the button is dimmed with its word trailing dots and the cards are locked.
    ///
    /// CUP opens the cup (League/Career.cs) as a sheet in the same place: its bracket, one line a match (the
    /// first round's walkovers on one line), NEW CUP (eight slots seeded by the ladder's ratings, BYEs for the
    /// rest), AUTO and FIGHT, which fights the cup's next bout. With AUTO on, the sheet counts down on FIGHT and
    /// fights the next bout by itself; the arena comes back here after each cup result (<see cref="CupReturning"/>),
    /// so the cup runs itself to its final.
    ///
    /// It runs in the editor too, so the cards are in the Game view without pressing Play; the buttons
    /// only do anything while the game is running.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(UIDocument))]
    public class MenuView : MonoBehaviour
    {
        [Serializable]
        public class Boxer
        {
            [Tooltip("The entrant's folder name, which is what the arena knows it by.")]
            public string name;
            public string displayName;
            [Tooltip("One line under the name: weight, training generation.")]
            public string detail;
            public Texture2D portrait;
        }

        public Boxer[] boxers = new Boxer[0];

        public int Red { get; private set; }
        public int Blue { get; private set; }
        public VisualElement Root => _root;
        public bool SettingsOpen => Showing(_sheet);
        public bool CupOpen => Showing(_cupSheet);
        public bool TrainingOpen => Showing(_trainingSheet);
        bool AnyOpen => SettingsOpen || CupOpen || TrainingOpen;
        public SettingsPage Settings => _settings;
        /// <summary>The corner the next tap on a card fills: 0 red, 1 blue.</summary>
        public int Turn { get; private set; }

        static readonly string[] BusyDots = { " ·", " ··", " ···" };

        UIDocument _doc;
        VisualElement _root, _safe, _picker, _sheet, _cupSheet, _cupBracket, _trainingSheet;
        Label _cupTitle, _train1pName, _trainCpuName, _pickPrompt;
        Button _cupFight, _cupAuto;
        Career _cup;
        float _cupCountdown = -1f;
        [Tooltip("Seconds the bracket is shown, counting down, before AUTO fights the cup's next bout.")]
        public float cupAutoSeconds = 6f;

        /// <summary>Set by the arena when it comes back here after a cup bout's result: the bracket opens and, with AUTO, counts down.</summary>
        public static bool CupReturning;
        Label _versus, _fightWord;
        // The word on the button that was pressed (FIGHT or ALL's MELEE), which trails dots while its scene loads
        Label _busyWord;
        string _busyBase;
        /// <summary>Primary launch mode on the start screen: 0 = AI vs AI, 1 = 1P vs AI, 2 = 2P Local.</summary>
        public int PlayMode { get; private set; }
        Button _modeAi, _mode1p, _mode2p;
        const string PlayModeKey = "pobox.menu.playmode";
        Button _fight, _melee, _cupButton;
        Button[] _cards = new Button[0];
        Label[] _tags = new Label[0];
        readonly SafeArea _safeArea = new SafeArea();
        SettingsPage _settings;
        bool _leaving;
        /// <summary>An arena or the melee is loading: the first screen is on its way out.</summary>
        public bool Leaving => _leaving;
        float _nextText;

        void OnEnable()
        {
            if (Application.isPlaying)
            {
                Application.targetFrameRate = 60;
                // Every way back lands here, so the clock is put right here: the free-for-all's bullet time sets it
                // directly and nothing else puts it back when the scene is left in the middle of one.
                Time.timeScale = 1f;
                SettingsPage.Load();
                if (!string.IsNullOrEmpty(Application.absoluteURL) &&
                    (Application.absoluteURL.IndexOf("lab=1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     Application.absoluteURL.IndexOf("softbody", StringComparison.OrdinalIgnoreCase) >= 0) &&
                    Application.CanStreamedLevelBeLoaded("SoftbodyPokeLab"))
                {
                    SceneManager.LoadSceneAsync("SoftbodyPokeLab");
                    return;
                }
            }
            Build();
        }

        /// <summary>
        /// Fills the document in and hooks its buttons: once a document, which in the editor is every time the
        /// layout or the stylesheet is saved.
        /// </summary>
        void Build()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            VisualElement root = _doc.rootVisualElement;
            if (root == null || root == _root) return;
            _root = root;
            _safe = _root.Q<VisualElement>("safe");
            _versus = _root.Q<Label>("versus");
            _fightWord = _root.Q<Label>("fight-word");
            _sheet = _root.Q<VisualElement>("menu-sheet");

            _picker = _root.Q<VisualElement>("picker");
            BuildCards();
            _fight = _root.Q<Button>("fight");
            if (_fight != null)
            {
                _fight.clicked += LaunchSelectedMode;
                _fight.SetEnabled(boxers.Length > 0);
            }
            _modeAi = _root.Q<Button>("mode-ai");
            _mode1p = _root.Q<Button>("mode-1p");
            _mode2p = _root.Q<Button>("mode-2p");
            if (_modeAi != null) _modeAi.clicked += () => SetPlayMode(0);
            if (_mode1p != null) _mode1p.clicked += () => SetPlayMode(1);
            if (_mode2p != null)
            {
                _mode2p.SetEnabled(!IsTouchOnlyDevice);
                _mode2p.clicked += () => SetPlayMode(2);
            }
            PlayMode = Application.isPlaying ? Mathf.Clamp(PlayerPrefs.GetInt(PlayModeKey, 0), 0, IsTouchOnlyDevice ? 1 : 2) : 0;
            _melee = _root.Q<Button>("melee");
            if (_melee != null)
            {
                _melee.clicked += FreeForAll;
                _melee.SetEnabled(Application.CanStreamedLevelBeLoaded(MatchSelection.MeleeScene));
            }
            Button settings = _root.Q<Button>("menu");
            if (settings != null) settings.clicked += GearOrClose;
            _gearIcon = _root.Q<VisualElement>("menu-gear");
            _closeIcon = _root.Q<VisualElement>("menu-close");
            _cupSheet = _root.Q<VisualElement>("cup-sheet");
            _skills = _root.Q<Button>("skills");
            if (_skills != null)
            {
                _skills.clicked += StartSkills;
                _skills.SetEnabled(Application.CanStreamedLevelBeLoaded(MatchSelection.WalkRaceScene));
            }
            _trainingSheet = _root.Q<VisualElement>("training-sheet");
            _training = _root.Q<Button>("training");
            if (_training != null)
            {
                _training.clicked += ToggleTraining;
                _training.SetEnabled(Application.CanStreamedLevelBeLoaded(MatchSelection.TrainingScene) || Application.CanStreamedLevelBeLoaded(MatchSelection.ArenaScene));
            }
            Button softbodyLab = _root.Q<Button>("softbody-lab");
            if (softbodyLab != null)
            {
                softbodyLab.clicked += () =>
                {
                    if (_leaving || !Application.CanStreamedLevelBeLoaded("SoftbodyPokeLab")) return;
                    _leaving = true;
                    SceneManager.LoadSceneAsync("SoftbodyPokeLab");
                };
                softbodyLab.SetEnabled(Application.CanStreamedLevelBeLoaded("SoftbodyPokeLab"));
            }
            _pickPrompt = _root.Q<Label>("pick-prompt");
            _train1pName = _root.Q<Label>("train-1p-name");
            _trainCpuName = _root.Q<Label>("train-cpu-name");
            Button train1p = _root.Q<Button>("train-1p");
            if (train1p != null) train1p.clicked += StartTraining1P;
            Button trainCpu = _root.Q<Button>("train-cpu");
            if (trainCpu != null) trainCpu.clicked += StartTrainingCpu;
            _cupBracket = _root.Q<VisualElement>("cup-bracket");
            _cupTitle = _root.Q<Label>("cup-title");
            _cupFight = _root.Q<Button>("cup-fight");
            _cupButton = _root.Q<Button>("career");
            if (_cupButton != null) _cupButton.clicked += ToggleCup;
            Button cupNew = _root.Q<Button>("cup-new");
            if (cupNew != null) cupNew.clicked += NewCup;
            if (_cupFight != null) _cupFight.clicked += FightCup;
            _cupAuto = _root.Q<Button>("cup-auto");
            if (_cupAuto != null) _cupAuto.clicked += ToggleCupAuto;
            // A tap on what is left of the screen puts away whatever is open, as on the HUD.
            VisualElement picture = _root.Q<VisualElement>("picture");
            if (picture != null) picture.RegisterCallback<PointerDownEvent>(_ => CloseAll());
            // The first screen has no ladder to reset (that is the arena's), no brain cam and no boxers to X-ray.
            _settings = new SettingsPage(_root, null, xray: false);
            Frame(_root);

            // The pair fought last time; failing that the first boxer against the second.
            Red = Mathf.Max(0, IndexOf(MatchSelection.LastRed));
            int blue = IndexOf(MatchSelection.LastBlue);
            Blue = blue >= 0 ? blue : Mathf.Min(1, boxers.Length - 1);
            if (Blue == Red && boxers.Length > 1) Blue = (Red + 1) % boxers.Length;
            _roster = RosterManifest.Loaded;
            if (_roster != null) FirstPickable();
            Refresh();
            _safeArea.Fit(_root, _safe);
            if (Application.isPlaying && CupReturning)
            {
                CupReturning = false;
                if (!CupOpen) ToggleCup();
            }
        }

        void Update()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            VisualElement root = _doc.rootVisualElement;
            if (root == null) return;
            if (root != _root) Build();
            else if (_picker != null && _picker.childCount == 0 && boxers.Length > 0) { BuildCards(); Refresh(); }
            // The roster file is read in the background: until it is, the cards say LOADING (owner's spec 2026-12-02, item 8).
            if (_roster == null && (_roster = RosterManifest.Loaded) != null) { FirstPickable(); Refresh(); }
            if (_root == null) return;
            _safeArea.Fit(_root, _safe);
            if (!Application.isPlaying) return;

            if (Input.GetKeyDown(KeyCode.Escape)) Back();
#if UNITY_EDITOR || DEBUG
            if (Input.GetKeyDown(KeyCode.F3)) SettingsPage.ToggleStats();     // Tab is the diagnostics overlay's (DiagOverlay)
#endif
            if (_leaving) Set(_busyWord, _busyBase + BusyDots[(int)(Time.unscaledTime * 3f) % BusyDots.Length]);
            CupCountdown();
            if (Time.unscaledTime < _nextText) return;
            _nextText = Time.unscaledTime + 0.25f;      // four times a second: text made every frame is garbage every frame
            Frame(_root);
            if (_settings != null && SettingsOpen && _settings.Armed) _settings.Refresh();
            if (!_leaving)
            {
                if (CupOpen)
                {
                    if (_cup != null && _cup.Champion != null)
                        WebNavBridge.SetMatch("CUP CHAMPION", _cup.Shown(_cup.Champion), "", "");
                    else if (_cup != null && _cup.Next(out int nextIdx, out string cupRed, out string cupBlue))
                        WebNavBridge.SetMatch(Career.StageLabel(nextIdx), _cup.Shown(cupRed), _cup.Shown(cupBlue), _cupCountdown > 0f ? $"NEXT {Mathf.CeilToInt(_cupCountdown)}s" : "BRACKET");
                    else
                        WebNavBridge.SetMatch("8-PLAYER CUP", "", "", "");
                }
                else
                {
                    WebNavBridge.Clear();
                }
            }
        }

        /// <summary>The corners on boxers that can fight: a locked one gives its corner to the first pickable boxer.</summary>
        void FirstPickable()
        {
            _views = RosterGrid.Build(Cards(), _roster, Mathf.Max(boxers.Length, Slots));
            int first = -1, second = -1;
            for (int i = 0; i < boxers.Length; i++)
                if (Pickable(i)) { if (first < 0) first = i; else if (second < 0) second = i; }
            if (first < 0) return;
            if (!Pickable(Red)) Red = Red != first && Blue != first ? first : second >= 0 && Blue != second ? second : first;
            if (!Pickable(Blue) || Blue == Red) Blue = Red != first ? first : second >= 0 ? second : Blue;
        }

        System.Collections.Generic.List<(string, string)> Cards()
        {
            var cards = new System.Collections.Generic.List<(string, string)>(boxers.Length);
            foreach (Boxer b in boxers) cards.Add((b?.name, b?.displayName));
            return cards;
        }

        int IndexOf(string name)
        {
            for (int i = 0; i < boxers.Length; i++) if (boxers[i].name == name) return i;
            return -1;
        }

        // Every slot of the grid, boxers first then the unassigned ones, and each one's parts. Built once; a change of
        // state only changes their text and classes, so nothing on the screen moves (owner's spec 2026-12-02, item 8).
        VisualElement[] _slots = new VisualElement[0];
        Label[] _titles = new Label[0], _statuses = new Label[0], _archetypes = new Label[0], _states = new Label[0], _elos = new Label[0];
        SlotView[] _views = new SlotView[0];
        RosterManifest _roster;
        readonly System.Collections.Generic.HashSet<string> _loadingIds = new System.Collections.Generic.HashSet<string>();

        /// <summary>What each slot shows now (for the tests).</summary>
        public SlotView[] Views => _views;

        static Label Part(VisualElement parent, string cls, string text = "")
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            parent.Add(l);
            return l;
        }

        void BuildCards()
        {
            _cards = new Button[boxers.Length];
            _tags = new Label[boxers.Length];
            if (_picker == null) return;
            _picker.Clear();
            int n = Mathf.Max(boxers.Length, Slots);
            _slots = new VisualElement[n];
            _titles = new Label[n];
            _statuses = new Label[n];
            _archetypes = new Label[n];
            _states = new Label[n];
            _elos = new Label[n];
            for (int i = 0; i < n; i++)
            {
                int index = i;
                Boxer b = i < boxers.Length ? boxers[i] : null;
                // A boxer's slot is a button; an unassigned one is not, but has the same parts, so a boxer added to it
                // later, or a state changing, never changes the card's shape.
                VisualElement card = b != null ? new Button(() => Tap(index)) { name = "pick-" + b.name, tooltip = "Tap to assign RED or BLUE corner" } : new VisualElement { name = "pick-empty-" + i, pickingMode = PickingMode.Ignore };
                card.AddToClassList("pick");

                var portrait = new VisualElement { pickingMode = PickingMode.Ignore };
                portrait.AddToClassList("pick-portrait");
                if (b != null && b.portrait != null) portrait.style.backgroundImage = new StyleBackground(b.portrait);
                card.Add(portrait);

                var foot = new VisualElement { pickingMode = PickingMode.Ignore };
                foot.AddToClassList("pick-foot");
                _titles[i] = Part(foot, "pick-name", b != null ? b.displayName : "BYE");
                _statuses[i] = Part(foot, "pick-detail", b != null ? b.detail : "OPEN SLOT");
                card.Add(foot);

                // Over the portrait: the archetype (bottom-left), LOCKED / LOADING (the middle), RED or BLUE (top-left),
                // the ladder's rating and streak (top-right). Each always there, shown or not by the stylesheet.
                _archetypes[i] = Part(card, "pick-arch");
                _states[i] = Part(card, "pick-state");
                var tag = Part(card, "pick-tag");
                _elos[i] = Part(card, "pick-elo");
                if (b != null)
                {
                    _elos[i].name = "pick-elo-" + b.name;
                    _cards[i] = (Button)card;
                    _tags[i] = tag;
                }
                _picker.Add(card);
                _slots[i] = card;
            }
            _picker.UnregisterCallback<GeometryChangedEvent>(OnPickerResized);
            _picker.RegisterCallback<GeometryChangedEvent>(OnPickerResized);
            Grid();
        }

        /// <summary>
        /// Slots built on the first screen: the cup's sixteen, a slot nobody fills saying BYE (the tournament standard).
        /// Only as many are shown as the grid needs for the roster (<see cref="Grid"/>): the roster is eight (owner,
        /// 2026-12-02), and eight empty cards under it were half the screen.
        /// </summary>
        public const int Slots = 16;

        /// <summary>The slots the grid shows now: the roster, and BYEs only to finish its last row.</summary>
        public int Shown { get; private set; }

        void OnPickerResized(GeometryChangedEvent e)
        {
            if (Mathf.Abs(e.oldRect.width - e.newRect.width) > 0.5f || Mathf.Abs(e.oldRect.height - e.newRect.height) > 0.5f) Grid();
        }

        /// <summary>
        /// The cards' grid (owner's spec 2026-12-02, item 7): as many columns as suit the space the picker has
        /// (<see cref="RosterGrid.Fit"/>: for eight, two by four in a portrait phone, four by two in landscape), every slot the same size,
        /// a gap of 1.6% between. Sized from the space alone, never from what a card shows, so a card changing state moves
        /// nothing. Four or more across get the shorter foot and smaller name (picker--dense).
        /// </summary>
        void Grid()
        {
            if (_picker == null || _slots.Length == 0) return;
            float w = _picker.resolvedStyle.width, h = _picker.resolvedStyle.height;
            // The grid is laid out for the roster, not for every slot built: a slot past the grid is out of the layout,
            // and an empty one shows (BYE) only where it finishes the last row. Still from the space alone.
            int cells = Mathf.Clamp(boxers.Length, 1, _slots.Length);
            var (cols, rows) = RosterGrid.Fit(float.IsNaN(w) ? 0f : w, float.IsNaN(h) ? 0f : h, cells);
            Shown = Mathf.Min(cols * rows, _slots.Length);
            for (int i = 0; i < _slots.Length; i++) _slots[i].style.display = i < Shown ? DisplayStyle.Flex : DisplayStyle.None;
            _picker.EnableInClassList("picker--dense", cols >= 4);
            var (cw, ch) = RosterGrid.CellPercent(cols, rows);
            // The archetype chip's limit, in pixels (a percentage did not resolve against the card): the card's width
            // less its border and the chip's inset on both sides.
            float chip = float.IsNaN(w) || w <= 0f ? -1f : w * cw / 100f - 2f * (6f + 8f);     // border 6, inset --gap-2 (8)
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].style.width = Length.Percent(cw);
                _slots[i].style.height = Length.Percent(ch);
                if (_archetypes[i] != null) _archetypes[i].style.maxWidth = chip > 0f ? new StyleLength(chip) : new StyleLength(StyleKeyword.None);
            }
        }

        static string EloBadge(string name)
        {
            League.LeagueTable.Row row = League.LeagueTable.SavedRow(name);
            float elo = row != null ? row.elo : League.LeagueTable.SavedElo(name);
            string streak = row != null ? League.LeagueTable.StreakText(row.streak) : "";
            return streak.Length > 0 ? $"{elo:0} ELO · {streak}" : $"{elo:0} ELO";
        }

        /// <summary>Each slot's state and text from the roster file (null while it loads), the arena loading, and the ladder.</summary>
        void RefreshSlots()
        {
            _views = RosterGrid.Build(Cards(), _roster, _slots.Length, _loadingIds, EloBadge);
            for (int i = 0; i < _slots.Length && i < _views.Length; i++)
            {
                SlotView v = _views[i];
                VisualElement card = _slots[i];
                card.EnableInClassList("pick--empty", v.state == SlotState.Unassigned);
                card.EnableInClassList("pick--locked", v.state == SlotState.Locked);
                card.EnableInClassList("pick--loading", v.state == SlotState.Loading);
                Set(_titles[i], v.title);
                Set(_statuses[i], v.status);
                Set(_archetypes[i], v.archetype);
                _archetypes[i].EnableInClassList("hidden-soft", string.IsNullOrEmpty(v.archetype));
                Set(_states[i], v.state == SlotState.Locked ? "LOCKED" : v.state == SlotState.Loading ? "LOADING" : "");
                Set(_elos[i], v.elo);
                _elos[i].EnableInClassList("hidden-soft", string.IsNullOrEmpty(v.elo));
            }
        }

        /// <summary>Can this card be picked now (a boxer that passed its checks, the roster read)?</summary>
        public bool Pickable(int index) => index >= 0 && index < _views.Length && _views[index].Pickable;

        static bool IsTouchOnlyDevice => !Application.isEditor && (Application.isMobilePlatform || (Screen.width < 600 && Screen.height > Screen.width));

        static bool Showing(VisualElement e) => e != null && !e.ClassListContains("hidden");

        public void ToggleSettings() => Open(_sheet, !SettingsOpen);

        VisualElement _gearIcon, _closeIcon;

        /// <summary>The top-right button: the settings when nothing is open, a cross that puts away whatever is.</summary>
        public void GearOrClose()
        {
            if (AnyOpen) CloseAll();
            else Open(_sheet, true);
        }

        void SyncGear()
        {
            bool any = AnyOpen;
            _gearIcon?.EnableInClassList("hidden", any);
            _closeIcon?.EnableInClassList("hidden", !any);
        }
        /// <summary>The settings, open on one of their tabs (0 AUDIO, 1 PLAY, 2 DEV).</summary>
        public void OpenSettings(int tab) { Open(_sheet, true); _settings?.ShowTab(tab); }
        void CloseAll() { Open(_sheet, false); Open(_cupSheet, false); Open(_trainingSheet, false); SyncGear(); }

        /// <summary>The phone's back button (Escape): puts away what is open, and on the bare first screen leaves the app.</summary>
        public void Back()
        {
            if (AnyOpen) CloseAll();
            else if (!_leaving) Application.Quit();
        }

        /// <summary>One at a time: they are docked in the same place.</summary>
        void Open(VisualElement which, bool open)
        {
            ScreenChrome.Show(which, open, _sheet, _cupSheet, _trainingSheet);
            SyncGear();
            if (!open && which == _cupSheet && !_leaving)
            {
                SpeedControl.KeepAcrossScenes = false;
                if (!SpeedControl.Headless) SpeedControl.Set(SimSpeed.Normal);
            }
            if (!open) return;
            if (which == _sheet && _settings != null) _settings.Refresh();
        }

        /// <summary>A tap on a card: it goes in the corner whose turn it is, and the turn passes to the other.</summary>
        public void Tap(int index)
        {
            // A sheet open: a tap on a card behind it puts it away (a tap outside a sheet closes it, as on the HUD)
            // and picks nobody; the next tap picks.
            if (AnyOpen) { CloseAll(); return; }
            if (_leaving || index < 0 || index >= boxers.Length || !Pickable(index)) return;
            Pick(Turn, index);
            Turn = 1 - Turn;
        }

        /// <summary>Corner 0 is red, 1 is blue.</summary>
        public void Pick(int corner, int index)
        {
            if (_leaving || index < 0 || index >= boxers.Length || !Pickable(index)) return;
            int was = corner == 0 ? Red : Blue, other = corner == 0 ? Blue : Red;
            // Already in the other corner: the two change places.
            if (index == other && boxers.Length > 1) other = was;
            Red = corner == 0 ? index : other;
            Blue = corner == 0 ? other : index;
            Refresh();
        }

        public void SetPlayMode(int mode)
        {
            int maxMode = IsTouchOnlyDevice ? 1 : 2;
            PlayMode = Mathf.Clamp(mode, 0, maxMode);
            if (Application.isPlaying)
            {
                PlayerPrefs.SetInt(PlayModeKey, PlayMode);
                PlayerPrefs.Save();
            }
            Refresh();
        }

        void LaunchSelectedMode()
        {
            if (PlayMode == 1) StartOnePlayer();
            else if (PlayMode == 2 && !IsTouchOnlyDevice) StartTwoPlayer();
            else Fight();
        }

        void Refresh()
        {
            RefreshSlots();
            for (int i = 0; i < _cards.Length; i++)
            {
                if (_cards[i] == null) continue;
                _cards[i].EnableInClassList("pick--red", i == Red);
                _cards[i].EnableInClassList("pick--blue", i == Blue);
                Set(_tags[i], i == Red ? "RED" : i == Blue ? "BLUE" : "");
            }
            if (_pickPrompt != null)
            {
                Set(_pickPrompt, Turn == 0 ? "1/2 PICK RED" : "2/2 PICK BLUE");
                _pickPrompt.EnableInClassList("pick-prompt--red", Turn == 0);
                _pickPrompt.EnableInClassList("pick-prompt--blue", Turn == 1);
            }
            _modeAi?.EnableInClassList("mode-btn--on", PlayMode == 0);
            _mode1p?.EnableInClassList("mode-btn--on", PlayMode == 1);
            _mode2p?.EnableInClassList("mode-btn--on", PlayMode == 2);
            if (boxers.Length > 0)
            {
                if (_fightWord != null && !_leaving)
                    Set(_fightWord, PlayMode == 1 ? "PLAY 1P" : PlayMode == 2 ? "PLAY 2P" : "FIGHT");
                if (_versus != null)
                {
                    string rName = boxers[Red].displayName, bName = boxers[Blue].displayName;
                    _versus.text = PlayMode == 1
                        ? $"YOU ({rName}) v AI {bName}"
                        : PlayMode == 2
                        ? $"P1 {rName} v P2 {bName}"
                        : $"AI · {rName} v {bName}";
                }
            }
            if (_train1pName != null && boxers.Length > 0)
                Set(_train1pName, $"HEAVY BAG · 1P {boxers[Red].displayName}");
            if (_trainCpuName != null && boxers.Length > 0)
                Set(_trainCpuName, $"HEAVY BAG · CPU {boxers[Red].displayName}");
        }

        /// <summary>FIGHT with this pair in the corners (demo mode's random bouts).</summary>
        public void FightPair(int red, int blue)
        {
            if (red < 0 || blue < 0 || red >= boxers.Length || blue >= boxers.Length || red == blue || !Pickable(red) || !Pickable(blue)) return;
            Red = red;
            Blue = blue;
            Refresh();
            Fight();
        }

        public void Fight()
        {
            // Once: the arena takes seconds to load, and a second tap in that time would load it twice.
            if (boxers.Length == 0 || !Application.isPlaying || _leaving) return;
            // A locked boxer (failed its checks) or a roster still being read: nothing to fight with yet.
            if (!Pickable(Red) || !Pickable(Blue)) return;
            Career.Live = false;
            Career.ActiveStage = null;
            SpeedControl.KeepAcrossScenes = false;
            _leaving = true;
            // The two cards say LOADING while their arena loads; the rest are dimmed as before.
            _loadingIds.Add(boxers[Red].name);
            _loadingIds.Add(boxers[Blue].name);
            Refresh();
            CloseAll();
            if (_fight != null) _fight.AddToClassList("btn--busy");
            _busyWord = _fightWord;
            _busyBase = "FIGHT";
            foreach (Button card in _cards) card?.SetEnabled(false);
            _melee?.SetEnabled(false);
            _cupButton?.SetEnabled(false);
            MatchSelection.Choose(boxers[Red].name, boxers[Blue].name);
            SceneManager.LoadSceneAsync(MatchSelection.ArenaScene);
        }

        /// <summary>Every boxer in the ring at once (the Melee scene): the picks above do not come into it.</summary>
        public void FreeForAll()
        {
            if (!Application.isPlaying || _leaving) return;
            _leaving = true;
            CloseAll();
            if (_melee != null) _melee.AddToClassList("btn--busy");
            _busyWord = _melee?.Q<Label>(className: "thumb-sub");
            _busyBase = "MELEE";
            foreach (Button card in _cards) card?.SetEnabled(false);
            _fight?.SetEnabled(false);
            _cupButton?.SetEnabled(false);
            SceneManager.LoadSceneAsync(MatchSelection.MeleeScene);
        }

        // ------------------------------------------------------------ the other modes

        Button _skills, _training;

        /// <summary>PLAY: docked sheet to launch 1P vs AI, 2P Local (Red vs Blue), or Heavy Bag training using the selected boxers.</summary>
        public void ToggleTraining() => Open(_trainingSheet, !TrainingOpen);

        public void StartOnePlayer()
        {
            if (!Application.isPlaying || _leaving || !Application.CanStreamedLevelBeLoaded(MatchSelection.ArenaScene)) return;
            if (boxers.Length > 0 && (!Pickable(Red) || !Pickable(Blue))) return;
            Career.Live = false;
            Career.ActiveStage = null;
            _leaving = true;
            CloseAll();
            LockMenuButtons();
            string human = boxers.Length > 0 ? boxers[Red].name : MatchSelection.DefaultFighterName;
            string foe = boxers.Length > 0 ? boxers[Blue].name : "nick";
            MatchSelection.ChooseOnePlayer(human, foe, humanCorner: 0);
            SceneManager.LoadSceneAsync(MatchSelection.ArenaScene);
        }

        public void StartTwoPlayer()
        {
            if (!Application.isPlaying || _leaving || !Application.CanStreamedLevelBeLoaded(MatchSelection.ArenaScene)) return;
            if (boxers.Length > 0 && (!Pickable(Red) || !Pickable(Blue))) return;
            Career.Live = false;
            Career.ActiveStage = null;
            _leaving = true;
            CloseAll();
            LockMenuButtons();
            string red = boxers.Length > 0 ? boxers[Red].name : MatchSelection.DefaultFighterName;
            string blue = boxers.Length > 0 ? boxers[Blue].name : "nick";
            MatchSelection.ChooseTwoPlayer(red, blue);
            SceneManager.LoadSceneAsync(MatchSelection.ArenaScene);
        }

        public void StartTraining1P()
        {
            string human = boxers.Length > 0 ? boxers[Red].name : MatchSelection.DefaultFighterName;
            LoadTraining(human, human: true);
        }

        public void StartTrainingCpu()
        {
            string cpu = boxers.Length > 0 ? boxers[Red].name : MatchSelection.DefaultFighterName;
            LoadTraining(cpu, human: false);
        }

        void LockMenuButtons()
        {
            foreach (Button card in _cards) card?.SetEnabled(false);
            _fight?.SetEnabled(false);
            _melee?.SetEnabled(false);
            _cupButton?.SetEnabled(false);
            _skills?.SetEnabled(false);
            _training?.SetEnabled(false);
        }

        void LoadTraining(string fighter, bool human)
        {
            if (!Application.isPlaying || _leaving || !Application.CanStreamedLevelBeLoaded(MatchSelection.TrainingScene)) return;
            _leaving = true;
            CloseAll();
            LockMenuButtons();
            MatchSelection.ChooseTraining(fighter, human);
            SceneManager.LoadSceneAsync(MatchSelection.TrainingScene);
        }

        /// <summary>
        /// SKILLS: the walk race scene, running every event in turn for the skills Elo (League/SkillsContest.cs); its
        /// menu also runs any one of the eight events by hand.
        /// </summary>
        public void StartSkills()
        {
            if (!Application.isPlaying || _leaving || !Application.CanStreamedLevelBeLoaded(MatchSelection.WalkRaceScene)) return;
            PoBox.League.SkillsContest.Requested = true;
            _skills?.SetEnabled(false);
            WalkRace();
        }

        /// <summary>The walk race (WalkRace.unity): every boxer 50 m down a lane of a track on its walking brain.</summary>
        void WalkRace()
        {
            if (!Application.isPlaying || _leaving || !Application.CanStreamedLevelBeLoaded(MatchSelection.WalkRaceScene)) return;
            _leaving = true;
            CloseAll();
            foreach (Button card in _cards) card?.SetEnabled(false);
            _fight?.SetEnabled(false);
            _melee?.SetEnabled(false);
            _cupButton?.SetEnabled(false);
            SceneManager.LoadSceneAsync(MatchSelection.WalkRaceScene);
        }

        // ------------------------------------------------------------ the cup

        System.Collections.Generic.List<(string, string)> Entrants()
        {
            var entrants = new System.Collections.Generic.List<(string, string)>();
            // Only boxers that can fight: a locked one drawn into the bracket would stall the cup at its bout for good.
            for (int i = 0; i < boxers.Length; i++)
                if (boxers[i] != null && !string.IsNullOrEmpty(boxers[i].name) && Pickable(i)) entrants.Add((boxers[i].name, boxers[i].displayName));
            return entrants;
        }

        public void ToggleCup()
        {
            bool open = !CupOpen;
            if (open)
            {
                if (_cup == null) _cup = Career.Load();
                // A cup drawn with a boxer since taken out of the game is drawn again from the boxers on this screen.
                if (Application.isPlaying && _cup != null && !_cup.OnlyFrom(Entrants())) _cup = Career.New(Entrants());
                // A boxer added since the draw takes a BYE whose walkover has not been used yet.
                if (Application.isPlaying && _cup != null) _cup.Fill(Entrants());
                RefreshCup();
            }
            Open(_cupSheet, open);
            _cupCountdown = open && _cup != null && _cup.auto && _cup.Next(out _, out _, out _) ? cupAutoSeconds : -1f;
        }

        /// <summary>A new cup from the highest-rated boxers on this screen: eight slots, BYEs for the ones nobody fills.</summary>
        public void NewCup()
        {
            if (!Application.isPlaying || _leaving) return;
            _cup = Career.New(Entrants());
            _cupCountdown = -1f;        // a fresh draw is looked at first; AUTO or FIGHT starts it
            RefreshCup();
        }

        /// <summary>AUTO: the cup runs itself (on) or waits for FIGHT (off). Kept with the cup.</summary>
        public void ToggleCupAuto()
        {
            if (_cup == null) return;
            _cup.auto = !_cup.auto;
            _cup.Save();
            _cupCountdown = _cup.auto && _cup.Next(out _, out _, out _) ? cupAutoSeconds : -1f;
            RefreshCup();
        }

        void CupCountdown()
        {
            if (_cupCountdown < 0f || _leaving) return;
            if (!CupOpen || _cup == null || !_cup.auto) { _cupCountdown = -1f; SetFightWord(); return; }
            int before = Mathf.CeilToInt(_cupCountdown);
            _cupCountdown -= Time.unscaledDeltaTime;
            if (_cupCountdown <= 0f) { _cupCountdown = -1f; FightCup(); return; }
            if (Mathf.CeilToInt(_cupCountdown) != before) SetFightWord();
        }

        void SetFightWord()
        {
            if (_cupFight != null) _cupFight.text = _cupCountdown > 0f ? $"FIGHT {Mathf.CeilToInt(_cupCountdown)}" : "FIGHT";
        }

        /// <summary>The cup's next bout, in the corners the bracket gives, fought as FIGHT fights; its result goes back to the cup.</summary>
        public void FightCup()
        {
            _cupCountdown = -1f;
            if (_cup == null || !_cup.Next(out int matchIndex, out string red, out string blue)) return;
            int r = IndexOf(red), b = IndexOf(blue);
            if (r < 0 || b < 0) return;
            Red = r;
            Blue = b;
            Refresh();
            Fight();
            if (_leaving)
            {
                Career.Live = true;
                Career.ActiveStage = Career.StageLabel(matchIndex);
                SpeedControl.KeepAcrossScenes = true;
            }
        }

        void RefreshCup()
        {
            if (_cupBracket == null) return;
            _cupBracket.Clear();
            int next = -1;
            bool more = _cup != null && _cup.Next(out next, out _, out _);
            if (_cup == null) Set(_cupTitle, "NO CUP YET · NEW CUP SEEDS 8 BY RATING");
            else if (_cup.Champion != null)
            {
                int titles = Career.Titles(_cup.Shown(_cup.Champion));
                Set(_cupTitle, "CUP WON BY " + _cup.Shown(_cup.Champion) + (titles > 1 ? $" · {titles} CUPS" : ""));
            }
            else Set(_cupTitle, next >= 0 ? "THE CUP · " + Career.RoundName(next) : "THE CUP");
            if (_cupFight != null) _cupFight.SetEnabled(more);
            if (_cupAuto != null)
            {
                _cupAuto.SetEnabled(_cup != null && more);
                // Its state while there is a cup to run; with none it is off and says only what it is.
                _cupAuto.text = _cup == null || !more ? "AUTO" : _cup.auto ? "AUTO ON" : "AUTO OFF";
                _cupAuto.EnableInClassList("btn--on", _cup != null && more && _cup.auto);
            }
            SetFightWord();
            if (_cup == null) return;
            // First-round walkovers on one line.
            string byes = _cup.ByesLine();
            if (byes.Length > 0) AddCupLine(byes, false);
            for (int m = 0; m < Career.Matches; m++)
            {
                if (_cup.IsWalkover(m)) continue;
                AddCupLine(_cup.Line(m), m == next);
            }
        }

        void AddCupLine(string text, bool next)
        {
            var line = new Label(text) { pickingMode = PickingMode.Ignore };
            line.AddToClassList("cup-line");
            line.EnableInClassList("cup-line--next", next);
            _cupBracket.Add(line);
        }
    }
}
