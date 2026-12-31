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
    /// <summary>
    /// The whole interface, in one document, on one portrait screen, with nothing that scrolls.
    ///
    /// The menu top-right never moves (the game's name and the version are the web page's, not the HUD's; the
    /// diagnostics are the Tab overlay's, DiagOverlay). Under it: a scoreboard of three
    /// rows (the names written on the health bars with the clock between them, a hit leaving a pale chunk on the bar
    /// that drains a moment later; a tug-of-war win-probability bar; the punches landed, and with STATS the hardest
    /// hit) and the picture.
    ///
    /// Over the picture: a pod in each top corner showing what that fighter has left in the tank (for a boxer
    /// trained to tire, what its muscles have left), what it is doing this moment, and ON THE ROPES or TIRED when it is (with
    /// STATS also where it has been hit and where its balance is); the commentary as a caption
    /// along the bottom that fades when it has nothing to say; during the walk-on each fighter's name across
    /// the lower third; between rounds the three cards and the round's numbers (who held the centre of the
    /// ring among them); during a count an inset of
    /// the boxer left standing; and with STATS, at a hard clean punch, the glove's speed, written where it landed. A
    /// sideways drag on the picture takes the orbit camera and turns it.
    ///
    /// Everything else opens over that rather than replacing it, docked at the bottom where a thumb is: the menu is a
    /// sheet with three tabs (the last of them the settings), and a tap anywhere outside it puts it away; the end of a
    /// bout is a single sheet carrying the result, a cup's line, the three judges' cards, both fighters' numbers, the
    /// win line, and one row of four chips: REPLAY, SHARE, NEXT (or AGAIN) and MENU. MENU, and CHANGE BOXERS in
    /// the menu, go back to the first screen, loading it in the background with the button dimmed meanwhile.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public partial class HudView : MonoBehaviour
    {
        public Bout bout;
        public LeagueTable league;
        public BroadcastDirector director;

        const int LeagueRows = 8;
        const int ResultRows = 4;

        UIDocument _doc;
        VisualElement _root, _safe;
        float _safeCachedWidth = 1080f, _safeCachedHeight = 1920f;
        readonly SafeArea _safeArea = new SafeArea();

        // frame
        Button _menu, _pause, _back, _speed;
        static readonly SimSpeed[] TopSpeedCycle = { SimSpeed.Normal, SimSpeed.Double, SimSpeed.Quad, SimSpeed.Half };
        static readonly string[] TopSpeedLabels = { "1x", "2x", "4x", "0.5x" };
        Glyph _menuGlyph, _pauseGlyph;
        Label _mNextWord;
        bool _leaving, _menuAutoPaused;
        /// <summary>True whenever the Arena menu sheet is open (used by PlayerCommandInput to block stray keyboard strikes).</summary>
        public static bool AnyMenuOpen { get; private set; }

        // board
        Label _redName, _blueName, _redBadge, _blueBadge, _round, _clock, _redHpText, _blueHpText, _momRed, _momBlue;
        VisualElement _redHp, _blueHp, _momFill, _board;
        Label _landedRed, _landedBlue;

        // picture overlays
        Label _banner, _walkCorner, _walkName, _walkDetail;
        VisualElement _walkOn;
        int _walkShown = -1;

        // pods: the tank, the action badge and the two flags
        readonly VisualElement[] _tank = new VisualElement[2], _ghost = new VisualElement[2];
        readonly Label[] _act = new Label[2], _ropes = new Label[2], _tired = new Label[2];
        // what has just changed, swollen until the next tick (Theme.uss .pop)
        readonly List<VisualElement> _popped = new List<VisualElement>(16);
        readonly PunchType[] _punch = new PunchType[2];
        readonly float[] _punchAt = { -99f, -99f };
        static readonly string[] PunchNames = { "JAB", "CROSS", "HOOK", "UPPER", "BODY" };
        /// <summary>Seconds a punch's name stays on the badge.</summary>
        const float PunchShown = 0.45f;

        // between rounds, the inset, the speed of a punch
        VisualElement _break, _pip, _picture;
        Label _breakTitle, _flash;
        readonly Label[] _breakLanded = new Label[2], _breakBlocked = new Label[2], _breakCentre = new Label[2], _breakSplit = new Label[2];
        Label _breakBest;
        // The round's clean punches landed, head and body, by corner, and the hardest of them.
        readonly int[] _roundHead = new int[2], _roundBody = new int[2];
        HitEvent _roundBestHit;
        readonly VisualElement[] _breakCards = new VisualElement[Judges.Count];
        readonly Label[] _breakScores = new Label[Judges.Count];
        readonly FighterStats[] _roundStart = new FighterStats[2];
        [Tooltip("A clean punch this many times harder than these two usually land has its glove speed written where it landed.")]
        public float flashOverUsual = 1.25f;
        [Tooltip("Without STATS the glove speed is still written for a punch this many times harder than usual: the radar gun for everyone.")]
        public float radarOverUsual = 1.6f;
        const float FlashSeconds = 0.9f;
        Vector3 _flashPoint;
        float _flashAt = -99f, _dragX;
        bool _dragging, _dragTurned;

        // the caption, and the bottom row the picture ends at
        VisualElement _frameBottom, _playerControls, _playerPad;
        Label _ticker, _playerHint;
        bool _hudGuardHeld;
        float _tickerAt = -99f;
        int _tickerPriority;

        // results
        VisualElement _results;
        Label _resWinner, _resMethod, _resElo, _resHeadRed, _resHeadBlue;
        Button _resNext;
        Label _resNextWord;
        readonly Label[] _resRed = new Label[ResultRows], _resBlue = new Label[ResultRows];
        readonly VisualElement[] _judgeCards = new VisualElement[Judges.Count];
        readonly Label[] _judgeScores = new Label[Judges.Count];

        // menu
        VisualElement _menuSheet;
        readonly Button[] _tabs = new Button[3];
        readonly VisualElement[] _pages = new VisualElement[3];
        readonly Button[] _camButtons = new Button[4], _speedButtons = new Button[4];
        static readonly string[] SpeedNames = { "spd-half", "spd-one", "spd-two", "spd-four" };
        static readonly SimSpeed[] Speeds = { SimSpeed.Half, SimSpeed.Normal, SimSpeed.Double, SimSpeed.Quad };
        SettingsPage _settings;
        readonly Label[][] _leagueCells = new Label[LeagueRows][];
        readonly VisualElement[] _leagueRows = new VisualElement[LeagueRows];
        // CHANGE BOXERS in the menu and MENU on the result card, and their words, which trail dots while the first screen loads
        readonly Button[] _boxers = new Button[2];
        readonly Label[] _boxersWords = new Label[2];
        readonly string[] _boxersBase = new string[2];
        static readonly string[] BusyDots = { " ·", " ··", " ···" };

        // the features: instant replay and SHARE
        Button _resReplay, _resShare;
        Label _resExtra;
        bool _replaying, _autoReplayed;
        [Tooltip("After a knockout the punch that did it is replayed by itself, once, this many seconds into the result (the winner's moment first).")]
        public float autoReplayAfter = 4f;
        [Tooltip("A ring-out (Sim/Bout.RingOut): the fall through the ropes is replayed this many times, each the last ringOutSeconds of the clip at ringOutSlower of the replay's speed.")]
        public int ringOutReplays = 2;
        public float ringOutSeconds = 4f, ringOutSlower = 0.5f;
        int _ringOutLeft;
        [Tooltip("Seconds the result card of an auto-running cup's bout stays up (any replay is waited out too) before the bracket comes back.")]
        public float cupBackSeconds = 10f;
        bool _cupBack;

        /// <summary>Joint effort group (0 legs, 1 torso, 2 left arm, 3 right arm) used by FightLog.</summary>
        internal static int GroupOf(string joint)
        {
            if (string.IsNullOrEmpty(joint)) return 1;
            if (joint.Contains("hip") || joint.Contains("knee") || joint.Contains("ankle")) return 0;
            if (joint.Contains("shoulder") || joint.Contains("elbow") || joint.Contains("wrist")) return joint.EndsWith("_r") ? 3 : 2;
            return 1;
        }

        // the bout's win probability, for the result card's graph (WinLine.cs)
        readonly WinLine.Record _winRecord = new WinLine.Record();
        WinLine _resWin;
        float _nextWinSample;
        int _winRound;
        const float WinSampleSeconds = 0.5f;

        float _nextFast, _nextSlow;
        int _lastBout = -1;
        BoutPhase _lastPhase = (BoutPhase)(-1);

        public bool MenuOpen => _menuSheet != null && !_menuSheet.ClassListContains("hidden");
        public bool ResultsOpen => _results != null && !_results.ClassListContains("hidden");
        public SettingsPage Settings => _settings;
        public VisualElement Root => _root;

        /// <summary>A pretend notch for the editor and the tests, in screen pixels, for every document (<see cref="SafeArea"/>). Null is the real safe area.</summary>
        public static Rect? SafeAreaOverride;

        // ------------------------------------------------------------ build

        void OnEnable()
        {
            SimBus.Line += OnLine;
            SimBus.PunchThrown += OnPunch;
            SimBus.Hit += OnHit;
            SimBus.Knockdown += OnKnockdown;
            BuildIfNew();
        }

        /// <summary>
        /// Built and hooked once a document: enabled again on the same tree, the buttons keep the handlers they have.
        /// A tree that is not there yet, or a new one, is built on the first frame it is (as MenuView and MeleeView do).
        /// </summary>
        void BuildIfNew()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            VisualElement root = _doc.rootVisualElement;
            if (root != null && root != _root) Build(root);
        }

        void Build(VisualElement root)
        {
            _root = root;
            _safe = _root.Q<VisualElement>("safe");
            if (_safe != null)
            {
                _safe.RegisterCallback<GeometryChangedEvent>(e =>
                {
                    if (e.newRect.width > 1f) _safeCachedWidth = e.newRect.width;
                    if (e.newRect.height > 1f) _safeCachedHeight = e.newRect.height;
                });
            }

            _menu = _root.Q<Button>("menu");
            _menuGlyph = _root.Q<Glyph>("menu-glyph");
            _speed = _root.Q<Button>("speed");
            _pause = _root.Q<Button>("pause");
            _pauseGlyph = _root.Q<Glyph>("pause-glyph");
            _back = _root.Q<Button>("back");
            _mNextWord = _root.Q<Label>("m-next-word");

            _board = _root.Q<VisualElement>("board");
            _redName = _root.Q<Label>("red-name"); _blueName = _root.Q<Label>("blue-name");
            _redBadge = _root.Q<Label>("red-badge"); _blueBadge = _root.Q<Label>("blue-badge");
            _round = _root.Q<Label>("round"); _clock = _root.Q<Label>("clock");
            _redHp = _root.Q<VisualElement>("red-hp"); _blueHp = _root.Q<VisualElement>("blue-hp");
            _redHpText = _root.Q<Label>("red-hp-text"); _blueHpText = _root.Q<Label>("blue-hp-text");
            _momFill = _root.Q<VisualElement>("momentum-fill");
            _momRed = _root.Q<Label>("momentum-red"); _momBlue = _root.Q<Label>("momentum-blue");
            _landedRed = _root.Q<Label>("landed-red"); _landedBlue = _root.Q<Label>("landed-blue");

            _banner = _root.Q<Label>("banner");
            _walkOn = _root.Q<VisualElement>("walkon");
            _walkCorner = _root.Q<Label>("walkon-corner");
            _walkName = _root.Q<Label>("walkon-name");
            _walkDetail = _root.Q<Label>("walkon-detail");

            string[] corners = { "red", "blue" };
            for (int i = 0; i < 2; i++)
            {
                _tank[i] = _root.Q<VisualElement>("tank-" + corners[i]);
                _ghost[i] = _root.Q<VisualElement>(corners[i] + "-ghost");
                _act[i] = _root.Q<Label>("act-" + corners[i]);
                _ropes[i] = _root.Q<Label>("ropes-" + corners[i]);
                _tired[i] = _root.Q<Label>("tired-" + corners[i]);
                _breakLanded[i] = _root.Q<Label>("break-landed-" + corners[i]);
                _breakBlocked[i] = _root.Q<Label>("break-blocked-" + corners[i]);
                _breakCentre[i] = _root.Q<Label>("break-centre-" + corners[i]);
                _breakSplit[i] = _root.Q<Label>("break-split-" + corners[i]);
            }
            _break = _root.Q<VisualElement>("break");
            _breakBest = _root.Q<Label>("break-best");
            _breakTitle = _root.Q<Label>("break-title");
            _pip = _root.Q<VisualElement>("pip");
            _flash = _root.Q<Label>("flash");
            _picture = _root.Q<VisualElement>("picture");
            _resWin = _root.Q<WinLine>("res-winline");
            if (_pip != null && director != null && director.pipCam != null && director.pipCam.targetTexture != null)
                _pip.style.backgroundImage = Background.FromRenderTexture(director.pipCam.targetTexture);

            _frameBottom = _root.Q<VisualElement>("frame-bottom");
            _ticker = _root.Q<Label>("ticker");

            _results = _root.Q<VisualElement>("results");
            _resWinner = _root.Q<Label>("res-winner"); _resMethod = _root.Q<Label>("res-method");
            _resElo = _root.Q<Label>("res-elo");
            _resNext = _root.Q<Button>("res-next");
            _resNextWord = _root.Q<Label>("res-next-word");
            _resReplay = _root.Q<Button>("res-replay");
            _resShare = _root.Q<Button>("res-share");
            _resExtra = _root.Q<Label>("res-extra");

            _menuSheet = _root.Q<VisualElement>("menu-sheet");
            string[] tabNames = { "match", "league", "settings" };
            for (int i = 0; i < 3; i++)
            {
                int tab = i;
                _tabs[i] = _root.Q<Button>("tab-" + tabNames[i]);
                _pages[i] = _root.Q<VisualElement>("page-" + tabNames[i]);
                if (_tabs[i] != null) _tabs[i].clicked += () => ShowTab(tab);
            }

            Frame(_root);

            Hook(_menu, ToggleMenu);
            Hook(_speed, CycleSpeed);
            Hook(_pause, TogglePauseButton);
            if (_back != null)
            {
                _back.EnableInClassList("hidden", !MatchSelection.HasMenu);
                _back.clicked += ToBoxers;
            }
            if (_board != null) _board.RegisterCallback<ClickEvent>(_ => CloseOverlays());

            BuildResultsTape();
            BuildJudges("res-judges", _judgeCards, _judgeScores);
            BuildJudges("break-judges", _breakCards, _breakScores);
            BuildLeagueRows();
            HookMenu();
            HookResults();
            HookPicture();
            HookPlayerControls();

            ShowTab(0);
            SettingsPage.Load();
            Frame(_root);
            RefreshMenu();
            _safeArea.Fit(_root, _safe);
        }

        void OnDisable()
        {
            AnyMenuOpen = false;
            SimBus.Line -= OnLine;
            SimBus.PunchThrown -= OnPunch;
            SimBus.Hit -= OnHit;
            SimBus.Knockdown -= OnKnockdown;
        }

        static void Hook(Button b, System.Action action)
        {
            if (b != null) b.clicked += action;
        }

        /// <summary>A knockdown: the replay keeps the seconds around it.</summary>
        void OnKnockdown(Fighter f, HitEvent cause)
        {
            if (cause.attacker != null && MjReplay.Instance != null) MjReplay.Instance.Mark();
        }

        /// <summary>A new bout: no replay of the last one, and a fresh win line.</summary>
        void OnNewBout()
        {
            if (MjReplay.Instance != null) MjReplay.Instance.Clear();
            _autoReplayed = false;
            _ringOutLeft = 0;
            _cupBack = false;
            _winRecord.Clear();
            _winRound = 0;
        }

        PlayerCommandInput ActiveHumanInput()
        {
            if (bout == null || !MatchSelection.OnePlayer) return null;
            Fighter f = MatchSelection.HumanCorner == 1 ? bout.blue : bout.red;
            return f != null ? f.GetComponent<PlayerCommandInput>() : null;
        }

        VirtualThumbstick _hudStick;
        bool _showTouchPad;

        void HookPlayerControls()
        {
            _root?.Query<Button>().ForEach(b => b.focusable = false);
            _playerControls = _root.Q<VisualElement>("ctrl-root");
            _playerPad = _root.Q<VisualElement>("ctrl-pad");
            _playerHint = _root.Q<Label>("ctrl-hint");
            _showTouchPad = Application.isMobilePlatform || Screen.width <= 720;
            _hudStick = new VirtualThumbstick(
                _root.Q<VisualElement>("ctrl-stick"),
                _root.Q<VisualElement>("ctrl-stick-knob"),
                v => ActiveHumanInput()?.SetVirtualMove(v));
            Hook(_root.Q<Button>("ctrl-punch-l"), () => ActiveHumanInput()?.TriggerLeftJab());
            Hook(_root.Q<Button>("ctrl-punch-r"), () => ActiveHumanInput()?.TriggerRightJab());
            Hook(_root.Q<Button>("ctrl-hook-l"), () => ActiveHumanInput()?.TriggerLeftHook());
            Hook(_root.Q<Button>("ctrl-hook-r"), () => ActiveHumanInput()?.TriggerRightHook());
            Hook(_root.Q<Button>("ctrl-upper-l"), () => ActiveHumanInput()?.TriggerLeftUppercut());
            Hook(_root.Q<Button>("ctrl-upper-r"), () => ActiveHumanInput()?.TriggerRightUppercut());
            Button g = _root.Q<Button>("ctrl-guard");
            if (g != null)
            {
                g.RegisterCallback<PointerDownEvent>(_ => { _hudGuardHeld = true; ActiveHumanInput()?.SetVirtualGuard(true); });
                g.RegisterCallback<PointerUpEvent>(_ => { _hudGuardHeld = false; ActiveHumanInput()?.SetVirtualGuard(false); });
                g.RegisterCallback<PointerLeaveEvent>(_ => { if (_hudGuardHeld) { _hudGuardHeld = false; ActiveHumanInput()?.SetVirtualGuard(false); } });
            }
        }

        void RefreshPlayerControls()
        {
            if (_playerControls == null) return;
            bool inActiveBout = bout != null && (bout.Phase == BoutPhase.Intro || bout.Phase == BoutPhase.Fight || bout.Phase == BoutPhase.Count);
            bool show = MatchSelection.HasHumanPlayer && inActiveBout && !MenuOpen && !ResultsOpen;
            _playerControls.EnableInClassList("hidden", !show);
            if (_root != null) _root.EnableInClassList("controls-up", show);
            if (!show)
            {
                _hudStick?.Reset();
                if (_root != null) _root.EnableInClassList("controls-touch", false);
                return;
            }
            if (Input.touchCount > 0 || Screen.width <= 720) _showTouchPad = true;
            else if (Input.anyKeyDown && Input.touchCount == 0 && !Input.GetMouseButtonDown(0)) _showTouchPad = false;
            bool showPad = !MatchSelection.TwoPlayer && _showTouchPad;
            if (_root != null) _root.EnableInClassList("controls-touch", showPad);
            if (_playerPad != null) _playerPad.EnableInClassList("hidden", !showPad);
            if (_playerHint != null) _playerHint.EnableInClassList("hidden", showPad);
            Set(_playerHint, MatchSelection.TwoPlayer
                ? "<color=#FF7A6B>P1 RED</color> <color=#FFD166>WASD · R/T Jab · F/G Hook · V/B Upper · SHIFT</color>   ·   <color=#5BA4FF>P2 BLUE</color> <color=#FFD166>ARROWS · U/I or 7/4 Jab · J/K or 8/5 Hook · N/M or 9/6 Upper · RSHIFT/0</color>"
                : "<color=#FFD166>WASD</color> Move   ·   <color=#FFD166>J / K</color> Jab   ·   <color=#FFD166>U / I</color> Hook   ·   <color=#FFD166>O / L</color> Uppercut   ·   <color=#FFD166>SPACE</color> Guard");
        }

        /// <summary>
        /// Keyboard-only development controls: STATS, the camera mode and the brain swap, pause, restart and the free
        /// camera. They ship only in the editor and in a development build; a player build keeps Escape (and Tab,
        /// which the diagnostics overlay owns).
        /// </summary>
        void DevKeys()
        {
#if UNITY_EDITOR || DEBUG
            if (Input.GetKeyDown(KeyCode.F3)) SettingsPage.ToggleStats();     // as on the first screen and the free-for-all; Tab is DiagOverlay's
            if (Input.GetKeyDown(KeyCode.F2) && director != null)
            {
                director.CycleCameraMode();
                RefreshMenu();
            }
            if (Input.GetKeyDown(KeyCode.F4) && bout != null && bout.red != null && bout.red.boxer != null)
            {
                MjBoxer b = bout.red.boxer;
                var next = b.Running == b.matchPolicy && b.policy != null ? b.policy : (b.matchPolicy != null ? b.matchPolicy : b.policy);
                if (next != null) b.SetPolicy(next);
            }
            if (!MatchSelection.HasHumanPlayer && Input.GetKeyDown(KeyCode.Space) && bout != null) bout.TogglePause();
            if (!MatchSelection.HasHumanPlayer && Input.GetKeyDown(KeyCode.R) && bout != null) { StopReplay(); bout.Restart(); }
            if (director != null && director.Mode == CameraMode.Free)
            {
                float step = 3.5f * Mathf.Max(Time.unscaledDeltaTime, 0.005f);
                Vector3 delta = Vector3.zero;
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) delta += Vector3.forward * step;
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) delta -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) delta += Vector3.right * step;
                if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) delta -= Vector3.right * step;
                if (delta != Vector3.zero) director.AddFreeOffset(delta);
            }
#endif
        }

        void Update()
        {
            BuildIfNew();
            if (_root == null) return;
            _safeArea.Fit(_root, _safe);
            if (Input.GetKeyDown(KeyCode.Escape)) Back();
            if (Input.GetKeyDown(KeyCode.P) && !MenuOpen) TogglePauseButton();
            DevKeys();
            float now = Time.unscaledTime;
            if (_leaving)
            {
                string dots = BusyDots[(int)(now * 3f) % BusyDots.Length];
                for (int i = 0; i < _boxersWords.Length; i++) Set(_boxersWords[i], _boxersBase[i] + dots);
            }
            if (bout == null) return;

            if (bout.BoutNumber != _lastBout || bout.Phase != _lastPhase)
            {
                if (bout.BoutNumber != _lastBout) OnNewBout();
                _lastBout = bout.BoutNumber;
                OnPhaseChanged(bout.Phase);
                _lastPhase = bout.Phase;
            }

            RefreshBars();
            RefreshOverlays(now);
            RefreshPlayerControls();
            SampleWin(now);
            // The replay over: the card back. One still playing as the result runs out is stopped first, so the
            // next bout is placed on the live state and not under the replay's.
            if (_replaying && !MjReplay.Playing)
            {
                _replaying = false;
                // A ring-out is shown again, from the next of the replay's camera angles (HighlightDirector).
                if (_ringOutLeft > 0 && bout.Phase == BoutPhase.Results) { _ringOutLeft--; PlayReplay(); }
                else ShowResults();
            }
            if (!_autoReplayed && !_replaying && bout.Phase == BoutPhase.Results && bout.PhaseAge > autoReplayAfter
                && (bout.Method.StartsWith("KO") || bout.Method.StartsWith("TKO") || bout.Method.StartsWith("DOUBLE KO")))
            {
                _autoReplayed = true;
                _ringOutLeft = bout.RingOut != null ? Mathf.Max(0, ringOutReplays - 1) : 0;
                PlayReplay();
            }
            if (MjReplay.Playing && (bout.Phase != BoutPhase.Results || (bout.autoAdvance && bout.ResultsTimeLeft < 0.5f))) StopReplay();
            // An auto-running cup (League/Career.cs): the bracket again once the card has been up a while and any replay is over.
            if (_cupBack && !_leaving && bout.Phase == BoutPhase.Results && bout.PhaseAge > cupBackSeconds && !MjReplay.Playing && !_replaying)
            {
                _cupBack = false;
                MenuView.CupReturning = true;
                ToBoxers();
            }
            if (now >= _nextFast)
            {
                _nextFast = now + 0.1f;
                Unpop();
                RefreshClock();
                RefreshTape();
                RefreshPods();
                if (ResultsOpen) RefreshNext();
            }

            if (now >= _nextSlow)
            {
                _nextSlow = now + 0.25f;
                Frame(_root);
                if (bout.Phase == BoutPhase.RoundBreak) RefreshBreakCountdown();
                ReportPictureBand();
                if (MenuOpen && _settings != null && _settings.Armed) _settings.Refresh();
            }

            // The caption is there while it is news, and gone after: five seconds, then a second of fading. Never
            // under anything open over the picture.
            if (_ticker != null)
            {
                float opacity = ResultsOpen || MenuOpen || string.IsNullOrEmpty(_ticker.text) ? 0f : Mathf.Clamp01(6f - (now - _tickerAt));
                if (!Mathf.Approximately(opacity, _tickerOpacity)) { _tickerOpacity = opacity; _ticker.style.opacity = opacity; }
            }
        }

        float _tickerOpacity = -1f;

        /// <summary>
        /// Tells the cameras which part of the screen is not under interface: from the bottom of the
        /// scoreboard to the bottom row, or to the top of the results card or the menu when one is up.
        /// </summary>
        void ReportPictureBand()
        {
            if (director == null || _board == null || _root.panel == null) return;
            float height = _root.panel.visualTree.layout.height;
            if (!(height > 1f)) return;
            VisualElement below = ResultsOpen ? _results
                : MenuOpen ? _menuSheet
                : (_playerControls != null && !_playerControls.ClassListContains("hidden")) ? _playerControls
                : _frameBottom;
            if (below == null) return;
            float top = _board.worldBound.yMax / height, bottom = below.worldBound.yMin / height;
            if (bottom > top + 0.1f) director.SetPictureBand(top, bottom);
        }

        void OnPhaseChanged(BoutPhase phase)
        {
            Fighter red = bout.red, blue = bout.blue;
            if (red != null && _redName != null)
            {
                _redName.text = red.displayName;
                if (_redBadge != null) _redBadge.text = Badge(red);
            }
            if (blue != null && _blueName != null)
            {
                _blueName.text = blue.displayName;
                if (_blueBadge != null) _blueBadge.text = Badge(blue);
            }

            bool results = phase == BoutPhase.Results;
            bool hidePods = results || phase == BoutPhase.RoundBreak;
            ShowResults();
            // The pods give way to the card and the round-break breakdown.
            _root.Q<VisualElement>("pod-red")?.EnableInClassList("hidden", hidePods);
            _root.Q<VisualElement>("pod-blue")?.EnableInClassList("hidden", hidePods);

            // A round starts: what each has done so far, so the break can show the round alone.
            if (phase == BoutPhase.Intro)
            {
                if (red != null) _roundStart[0] = red.stats;
                if (blue != null) _roundStart[1] = blue.stats;
                _roundHead[0] = _roundHead[1] = _roundBody[0] = _roundBody[1] = 0;
                _roundBestHit = default;
            }
            if (_break != null) _break.EnableInClassList("hidden", phase != BoutPhase.RoundBreak);
            if (phase == BoutPhase.RoundBreak) FillBreak();
            if (_pip != null)
            {
                _pip.EnableInClassList("hidden", phase != BoutPhase.Count || director == null || director.pipCam == null);
                // The frame is the colour of the corner of the boxer in it: the one left standing.
                _pip.EnableInClassList("pip--blue", bout.Downed == red);
            }

            if (results) { FillResults(); SettleExtras(); }
            if (_resReplay != null) _resReplay.EnableInClassList("hidden", MjReplay.Instance == null);
            if (MenuOpen && _pages[1] != null && !_pages[1].ClassListContains("hidden")) RefreshLeague();
        }
    }
}
