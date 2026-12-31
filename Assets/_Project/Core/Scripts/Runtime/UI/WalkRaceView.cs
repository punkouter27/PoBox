using System.Collections.Generic;
using Mujoco;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Broadcast;
using PoBox.League;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.UI
{
    /// <summary>
    /// The walk race's screen (Assets/_Project/UI/WalkRace.uxml): the title top-left, the way back and the menu top-right,
    /// the version bottom-right (the frame rate is the Tab overlay's, DiagOverlay).
    ///   * The field as the free-for-all's board (a colour bar, the name, metres covered or the time); a tap on a runner
    ///     puts the camera on it (FOLLOW), a second tap lets it go. A name tag rides above each runner.
    ///   * The call under the board: ON YOUR MARKS, SET, GO, then the clock.
    ///   * The menu: the event (WALK, BACK, SIDE, TURN; SHOVE, PADS, UP-DOWN, ENDURE), the pace, a standing or rolling start, the hazards, the
    ///     camera's shot, the speed (1x to 8x) and the standings (the result card, with AGAIN and MENU). A change of
    ///     event, pace, start or hazards, or the event picked again, starts the race again with it.
    ///   * At the end the result: the winner, the race run, the comparison with the last race run the same way
    ///     (<see cref="WalkRaceHistory"/>, to which every finished race is added), and a line a runner with the marks
    ///     missed in the warning colour. The marks are the walk race test's: over the line, within a fifth of the pace
    ///     asked, no fall, never more than half a lane (61 cm) off its path.
    ///   * When the finish camera is on as the leader reaches the line, the picture slows to a photo finish.
    /// Everything it does to the race goes through <see cref="MjTrack"/>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class WalkRaceView : MonoBehaviour
    {
        public MjTrack track;
        public TrackCamera shots;
        [Tooltip("A colour a lane, from the inside out (the free-for-all's eight).")]
        public Color[] colours =
        {
            new Color(0.89f, 0.24f, 0.24f), new Color(0.20f, 0.49f, 0.94f), new Color(0.98f, 0.76f, 0.18f), new Color(0.22f, 0.78f, 0.45f),
            new Color(0.66f, 0.36f, 0.92f), new Color(0.98f, 0.52f, 0.16f), new Color(0.20f, 0.80f, 0.86f), new Color(0.95f, 0.45f, 0.72f),
        };
        [Tooltip("The photo finish: the picture's speed, and metres before and after the line the leader is when it starts and ends.")]
        public float photoSpeed = 0.35f;
        public float photoFrom = 0.8f;
        public float photoTo = 0.4f;

        /// <summary>The marks a runner is held to (WalkRaceTests holds the walk to the same).</summary>
        public const double PaceLow = 0.8, PaceHigh = 1.2, LaneHalf = 0.61;

        static readonly float[] Speeds = { 1f, 2f, 4f, 8f };
        static readonly float[] PaceShares = { 1f, 0.8f, 0.6f, 0.4f };
        static readonly string[] Places = { "1ST", "2ND", "3RD" };
        static readonly MjTrack.Event[] Events =
        {
            MjTrack.Event.Walk, MjTrack.Event.Backward, MjTrack.Event.Sidestep, MjTrack.Event.TurnTest,
            MjTrack.Event.ShoveLadder, MjTrack.Event.PadWork, MjTrack.Event.UpDown, MjTrack.Event.Endurance,
        };
        static readonly string[] EventButtons =
        {
            "ev-walk", "ev-back", "ev-side", "ev-turn",
            "ev-shove", "ev-pads", "ev-updown", "ev-endure",
        };
        const string Quicker = "#5FD38D", Slower = "#FF7A6B";

        readonly SafeArea _safeArea = new SafeArea();
        VisualElement _root, _safe, _sheet, _result, _pageEvents, _pageSettings, _board, _table, _tags;
        Label _call, _winner, _method, _compare;
        Button _speed, _pace, _start, _hazards, _camera, _pause, _tabEvents, _tabSettings;
        readonly Button[] _events = new Button[Events.Length];
        Glyph _menuGlyph, _pauseGlyph;
        SettingsPage _settings;
        readonly List<Label> _states = new List<Label>();
        readonly List<VisualElement> _boardRows = new List<VisualElement>();
        readonly List<Label> _tagLabels = new List<Label>();
        readonly List<MjTrack.Runner> _rows = new List<MjTrack.Runner>();
        int _speedAt;
        float _nextText;
        bool _leaving, _photo, _photoDone, _paused;
        float _beforePhoto = 1f;
        WalkRaceRun _last;
        Camera _cam;
        SkillsContest _contest;
        float _nextEventAt = -1f;
        Label _title, _againWord;
        [Tooltip("The skills contest: seconds (real) the result shows before the next event, and the speed it runs at.")]
        public float contestPause = 6f;
        public float contestSpeed = 4f;

        /// <summary>The skills contest running here, or null (a race picked by hand).</summary>
        public SkillsContest Contest => _contest;
        /// <summary>Every event of the contest run and the final scoreboard up.</summary>
        public bool ContestOver => _contest != null && _contest.Finished;

        public VisualElement Root => _root;
        public bool MenuOpen => Showing(_sheet);
        public bool ResultOpen => Showing(_result);
        public bool SettingsOpen => MenuOpen && Showing(_pageSettings);
        /// <summary>The last race run the same way as the one just finished (the comparison's), or null.</summary>
        public WalkRaceRun Last => _last;

        void OnEnable()
        {
            // Hooked once a document: the same tree enabled again keeps the buttons it already has.
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null || root == _root) return;
            _root = root;
            _safe = root.Q<VisualElement>("safe");
            _sheet = root.Q<VisualElement>("menu-sheet");
            _result = root.Q<VisualElement>("result");
            _pageEvents = root.Q<VisualElement>("page-events");
            _pageSettings = root.Q<VisualElement>("page-settings");
            _tabEvents = root.Q<Button>("tab-events");
            _tabSettings = root.Q<Button>("tab-settings");
            _board = root.Q<VisualElement>("board");
            _table = root.Q<VisualElement>("table");
            _tags = root.Q<VisualElement>("tags");
            _call = root.Q<Label>("call");
            _winner = root.Q<Label>("winner");
            _method = root.Q<Label>("method");
            _compare = root.Q<Label>("compare");
            _menuGlyph = root.Q<Glyph>("menu-glyph");
            _pause = root.Q<Button>("pause");
            _pauseGlyph = root.Q<Glyph>("pause-glyph");
            _speed = root.Q<Button>("speed");
            _pace = root.Q<Button>("pace");
            _start = root.Q<Button>("start");
            _hazards = root.Q<Button>("hazards");
            _camera = root.Q<Button>("camera");
            int v = MujocoLib.mj_version();
            Ui.Frame(root);
            Label ver = root.Q<Label>("version");
            if (ver != null && Application.platform != RuntimePlatform.WebGLPlayer)
                ver.text = $"{Application.version}  MuJoCo {v / 1000000}.{v / 1000 % 1000}.{v % 1000}";

            Button back = root.Q<Button>("back");
            if (back != null) back.clicked += Leave;
            Button menuBtn = root.Q<Button>("menu");
            if (menuBtn != null) menuBtn.clicked += ToggleMenu;
            if (_tabEvents != null) _tabEvents.clicked += () => ShowTab(settings: false);
            if (_tabSettings != null) _tabSettings.clicked += () => ShowTab(settings: true);
            if (_pause != null) _pause.clicked += TogglePause;
            RefreshPause();
            SettingsPage.Load();
            _settings = new SettingsPage(root, null, xray: false);
            root.Q<VisualElement>("picture").RegisterCallback<PointerDownEvent>(_ => CloseAll());
            _speed.clicked += NextSpeed;
            _pace.clicked += NextPace;
            _start.clicked += ToggleStart;
            _hazards.clicked += ToggleHazards;
            _camera.clicked += NextShot;
            for (int i = 0; i < Events.Length; i++)
            {
                MjTrack.Event e = Events[i];
                _events[i] = root.Q<Button>(EventButtons[i]);
                _events[i].clicked += () => PickEvent(e);
            }
            root.Q<Button>("again").clicked += Again;
            root.Q<Button>("standings").clicked += () => ShowResults(true);
            root.Q<Button>("leave").clicked += Leave;
            _title = root.Q<Label>("title");
            _againWord = root.Q<Button>("again")?.Q<Label>(className: "btn-word");
            BuildBoard();
            if (SkillsContest.Requested) StartContest();
            SyncMenu();
            if (track != null)
            {
                track.RaceOver += OnRaceOver;
                track.Restarted += OnRestarted;
            }
        }

        void OnDisable()
        {
            _paused = false;
            if (track != null)
            {
                track.RaceOver -= OnRaceOver;
                track.Restarted -= OnRestarted;
            }
            Time.timeScale = 1f;
        }

        void BuildBoard()
        {
            _board.Clear();
            _tags.Clear();
            _states.Clear();
            _boardRows.Clear();
            _tagLabels.Clear();
            _rows.Clear();
            if (track == null) return;
            foreach (MjTrack.Runner r in track.Field)
            {
                var row = new VisualElement();
                row.AddToClassList("ffa-row");
                row.style.borderTopColor = Colour(r.lane);
                var name = new Label(r.Name) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("ffa-name");
                var state = new Label($"LANE {r.lane}") { pickingMode = PickingMode.Ignore };
                state.AddToClassList("ffa-state");
                row.Add(name);
                row.Add(state);
                MjTrack.Runner who = r;
                row.RegisterCallback<ClickEvent>(_ => FollowRunner(who));
                _board.Add(row);
                _boardRows.Add(row);
                _states.Add(state);
                _rows.Add(r);

                var tag = new Label(r.Name) { pickingMode = PickingMode.Ignore };
                tag.AddToClassList("wr-tag");
                tag.style.borderBottomColor = Colour(r.lane);
                _tags.Add(tag);
                _tagLabels.Add(tag);
            }
        }

        Color Colour(int lane) => colours.Length > 0 ? colours[(lane - 1) % colours.Length] : Color.white;

        static bool Showing(VisualElement e) => e != null && !e.ClassListContains("hidden");

        /// <summary>One at a time: they are docked in the same place.</summary>
        void Open(VisualElement which, bool open)
        {
            ScreenChrome.Show(which, open, _sheet, _result);
            if (_menuGlyph != null) _menuGlyph.kind = MenuOpen || ResultOpen ? GlyphKind.Close : GlyphKind.Menu;
            if (open && which == _sheet && Showing(_pageSettings)) _settings?.Refresh();
        }

        void ShowTab(bool settings)
        {
            _pageEvents?.EnableInClassList("hidden", settings);
            _pageSettings?.EnableInClassList("hidden", !settings);
            _tabEvents?.EnableInClassList("seg-btn--on", !settings);
            _tabSettings?.EnableInClassList("seg-btn--on", settings);
            if (settings) _settings?.Refresh();
        }

        public void ToggleMenu()
        {
            if (ResultOpen) { Open(_result, false); return; }
            if (MenuOpen) { Open(_sheet, false); return; }
            ShowTab(settings: false);
            Open(_sheet, true);
        }

        public void ToggleSettings()
        {
            if (SettingsOpen) { Open(_sheet, false); return; }
            ShowTab(settings: true);
            Open(_sheet, true);
        }

        void CloseAll() { Open(_sheet, false); Open(_result, false); }

        void TogglePause()
        {
            _paused = !_paused;
            if (_paused)
            {
                EndPhoto(false);
                Time.timeScale = 0f;
            }
            else
            {
                Time.timeScale = Speeds[_speedAt];
            }
            RefreshPause();
        }

        void RefreshPause()
        {
            if (_pauseGlyph != null) _pauseGlyph.kind = _paused ? GlyphKind.Play : GlyphKind.Pause;
            _pause?.EnableInClassList("btn--on", _paused);
        }

        // ------------------------------------------------------------ the menu

        void NextSpeed()
        {
            _paused = false;
            EndPhoto(true);
            _speedAt = (_speedAt + 1) % Speeds.Length;
            Time.timeScale = Speeds[_speedAt];
            RefreshPause();
            SyncMenu();
        }

        /// <summary>An event picked by hand: the end of a contest, if one is running.</summary>
        void PickEvent(MjTrack.Event e)
        {
            _contest = null;
            _nextEventAt = -1f;
            if (_title != null) _title.text = "WALK RACE";
            SetEvent(e);
        }

        // ------------------------------------------------------------ the skills contest

        /// <summary>A skills contest from the first event: every event in turn, the clear race at full pace, from a standing start.</summary>
        public void StartContest(MjTrack.Event[] events = null)
        {
            SkillsContest.Requested = false;
            _contest = new SkillsContest(events);
            _nextEventAt = -1f;
            if (track == null) return;
            track.hazards = false;
            track.commandShare = 1f;
            track.start = MjTrack.Start.Standing;
            track.race = _contest.Current;
            float targetSpeed = Application.platform == RuntimePlatform.WebGLPlayer ? Mathf.Min(contestSpeed, 1f) : contestSpeed;
            _speedAt = Mathf.Max(0, System.Array.IndexOf(Speeds, targetSpeed));
            Time.timeScale = Speeds[_speedAt];
            CloseAll();
            Rerun();
        }

        /// <summary>The contest's next event now (NEXT, or the pause over).</summary>
        public void NextContestEvent()
        {
            _nextEventAt = -1f;
            if (_contest == null || _contest.Finished) return;
            SetEvent(_contest.Current);
        }

        void ContestTick()
        {
            if (_contest == null) return;
            if (_title != null) _title.text = _contest.Finished ? "SKILLS CONTEST" : $"SKILLS {_contest.Index + 1}/{_contest.Events.Length}";
            if (_nextEventAt < 0f || _contest.Finished) return;
            float left = _nextEventAt - Time.unscaledTime;
            if (ResultOpen) _compare.text = ContestLine(Mathf.CeilToInt(Mathf.Max(0f, left)));
            if (left <= 0f) NextContestEvent();
        }

        string ContestLine(int seconds) =>
            $"SKILLS CONTEST {_contest.Index}/{_contest.Events.Length} · NEXT {MjTrack.EventName(_contest.Current)}{(seconds > 0 ? $" IN {seconds}" : "")}";

        /// <summary>The final scoreboard: Elo won or lost in the contest, the rating now, event wins, podiums and mean place.</summary>
        void FillFinal()
        {
            List<SkillsContest.Line> table = _contest.Table();
            SkillsContest.Line top = table.Count > 0 ? table[0] : null;
            _winner.text = top != null ? $"{top.name} WINS THE SKILLS" : "SKILLS CONTEST";
            _method.text = top != null ? $"{_contest.Events.Length} events · skills Elo {top.before:0} to {top.now:0}" : "";
            _compare.text = $"FINAL SCOREBOARD · SKILLS ELO SAVED ({SkillsRatings.Contests.Count} CONTEST{(SkillsRatings.Contests.Count == 1 ? "" : "S")} RUN)";
            _table.Clear();
            _table.Add(Row(null, false, "#", "NAME", "ELO +/-", "ELO", "WINS", "TOP3", "AVG", ""));
            for (int i = 0; i < table.Count; i++)
            {
                SkillsContest.Line l = table[i];
                MjTrack.Runner r = null;
                foreach (MjTrack.Runner f in track.Field) if (f.Name == l.name) r = f;
                string delta = $"<color={(l.Delta >= 0 ? Quicker : Slower)}>{l.Delta:+0;-0;0}</color>";
                VisualElement row = Row(r, i == 0, (i + 1).ToString(), l.name, delta, $"{l.now:0}", $"{l.golds}", $"{l.podiums}", $"{l.MeanPlace:0.0}", "");
                row.Query<Label>().ForEach(c => c.RemoveFromClassList("wr-cell--out"));
                _table.Add(row);
            }
        }

        /// <summary>The event to run; the race starts again with it.</summary>
        public void SetEvent(MjTrack.Event e)
        {
            if (track == null) return;
            track.race = e;
            Rerun();
        }

        void NextPace()
        {
            if (track == null) return;
            int at = System.Array.FindIndex(PaceShares, p => Mathf.Approximately(p, track.commandShare));
            track.commandShare = PaceShares[(at + 1) % PaceShares.Length];
            Rerun();
        }

        void ToggleStart()
        {
            if (track == null) return;
            track.start = track.start == MjTrack.Start.Standing ? MjTrack.Start.Rolling : MjTrack.Start.Standing;
            Rerun();
        }

        /// <summary>Shoves and cubes on or off; the race starts again.</summary>
        public void SetHazards(bool on)
        {
            if (track == null) return;
            track.hazards = on;
            Rerun();
        }

        void ToggleHazards() { if (track != null) SetHazards(!track.hazards); }

        void NextShot()
        {
            if (shots == null) return;
            shots.NextShot();
            SyncMenu();
            SyncFollow();
        }

        /// <summary>The camera on this runner, or, if it is on it already, back to the shot before.</summary>
        public void FollowRunner(MjTrack.Runner r)
        {
            if (shots == null) return;
            shots.Follow(shots.Target == r && shots.shot == TrackCamera.Shot.Follow ? null : r);
            SyncMenu();
            SyncFollow();
        }

        void Rerun()
        {
            _paused = false;
            Time.timeScale = Speeds[_speedAt];
            RefreshPause();
            SyncMenu();
            if (track != null) track.Restart();
        }

        void SyncMenu()
        {
            if (_speed == null) return;
            _speed.text = $"SPEED {Speeds[_speedAt]:0}X";
            if (track != null)
            {
                for (int i = 0; i < _events.Length; i++) _events[i]?.EnableInClassList("btn--on", track.race == Events[i]);
                _pace.text = $"PACE {track.commandShare * 100f:0}%";
                _start.text = track.start == MjTrack.Start.Rolling ? "ROLLING START" : "STANDING START";
                _hazards.text = track.hazards ? "HAZARDS ON" : "HAZARDS OFF";
                _hazards.EnableInClassList("btn--on", track.hazards);
            }
            if (shots != null) _camera.text = "CAMERA " + TrackCamera.Name(shots.shot);
        }

        void SyncFollow()
        {
            for (int i = 0; i < _boardRows.Count; i++)
                _boardRows[i].EnableInClassList("wr-follow", shots != null && shots.shot == TrackCamera.Shot.Follow && shots.Target == _rows[i]);
        }

        void Again()
        {
            if (_contest != null)
            {
                if (_contest.Finished) StartContest();
                else NextContestEvent();
                return;
            }
            CloseAll();
            if (track != null) track.Restart();
        }

        void Leave()
        {
            if (_leaving || !MatchSelection.HasMenu) return;
            _leaving = true;
            _paused = false;
            Time.timeScale = 1f;
            SceneManager.LoadSceneAsync(MatchSelection.MenuScene);
        }

        /// <summary>The phone's back button (Escape): puts away what is open, then goes back to the menu.</summary>
        public void Back()
        {
            if (MenuOpen || ResultOpen || SettingsOpen) CloseAll();
            else Leave();
        }

        // ------------------------------------------------------------ the result

        void OnRestarted()
        {
            EndPhoto(false);
            _photoDone = false;
            _last = null;
            if (ResultOpen) Open(_result, false);
        }

        void OnRaceOver()
        {
            WalkRaceRun now = WalkRaceHistory.Of(track);
            _last = WalkRaceHistory.Last(now.key);
            WalkRaceHistory.Add(now);
            if (_contest != null && !_contest.Finished && track.race == _contest.Current)
            {
                _contest.Record(track);
                _nextEventAt = _contest.Finished ? -1f : Time.unscaledTime + contestPause;
            }
            ShowResults(true);
        }

        /// <summary>The result card: the winner, and the field in finishing order (the standings so far mid-race).</summary>
        public void ShowResults(bool open)
        {
            if (open && track != null) FillResults();
            Open(_result, open);
        }

        /// <summary>A mark missed: over the line, within a fifth of the pace, no fall, inside half a lane.</summary>
        public static bool MissedPace(MjTrack.Runner r, double distance) { double p = r.Pace(distance); return r.finished && (p < PaceLow || p > PaceHigh); }
        public static bool MissedLane(MjTrack.Runner r) => r.maxDrift >= LaneHalf;

        void FillResults()
        {
            if (_againWord != null) _againWord.text = _contest == null ? "AGAIN" : _contest.Finished ? "NEW CONTEST" : "NEXT";
            if (ContestOver) { FillFinal(); return; }
            List<MjTrack.Runner> order = track.Standings();
            MjTrack.Runner first = order.Count > 0 ? order[0] : null;
            bool over = track.Phase == MjTrack.Stage.Over;
            string race = track.Skill
                ? $"{MjTrack.EventName(track.race)}, {track.SkillBlurb()}"
                : track.Drill
                ? $"UP-DOWN x{track.upDownReps}, legs go and shoved by turns, up {track.holdSeconds:0.0} s"
                : $"{MjTrack.EventName(track.race)} {track.distance:0} m, pace {track.commandShare * 100f:0}%, {(track.start == MjTrack.Start.Rolling ? "rolling" : "standing")}{(track.hazards ? ", hazards" : "")}";
            if (first != null && first.finished)
            {
                _winner.text = over ? $"{first.Name} WINS" : $"{first.Name} LEADS";
                _method.text = track.Skill ? $"{track.SkillColumns()[0]} {track.SkillCells(first)[0]}  ·  {race}" : $"{first.finishTime:0.0} s  ·  {race}";
            }
            else
            {
                _winner.text = track.Phase == MjTrack.Stage.Racing ? "RACING" : "ON THE MARKS";
                _method.text = race;
            }
            _compare.text = !over ? "" : _contest != null ? ContestLine(Mathf.CeilToInt(Mathf.Max(0f, _nextEventAt - Time.unscaledTime))) : Compare(order);

            _table.Clear();
            if (track.Drill) { FillDrill(order, over); return; }
            if (track.Skill) { FillSkill(order, over); return; }
            _table.Add(Row(null, false, "#", "NAME", "TIME", "PACE", "REACT", "FALL", "DRIFT", "STEER"));
            for (int i = 0; i < order.Count; i++)
            {
                MjTrack.Runner r = order[i];
                WalkRaceLine before = _last?.Find(r.Name);
                string time = r.finished ? $"{r.finishTime:0.0}{Delta(r, before)}" : r.dnf ? "DNF" : $"{r.progress:0.0} m";
                string pace = r.finished ? $"{r.Pace(track.distance):0.00}" : "-";
                string react = r.react >= 0 ? $"{r.react:0.00}" : "-";
                VisualElement row = Row(r, i == 0 && r.finished, r.finished ? (i + 1).ToString() : "-", r.Name, time, pace, react,
                    r.falls.ToString(), $"{r.maxDrift * 100:0} cm", $"{r.Effort * 100:0}%");
                if (over)
                {
                    Fail(row, "time", r.dnf || !r.finished);
                    Fail(row, "pace", MissedPace(r, track.distance));
                    Fail(row, "falls", r.falls > 0);
                    Fail(row, "drift", MissedLane(r));
                }
                _table.Add(row);
            }
        }

        /// <summary>UP-DOWN's table: the reps done, the fastest, average and slowest get-up, and the shoves it took to put it down.</summary>
        void FillDrill(List<MjTrack.Runner> order, bool over)
        {
            _table.Add(Row(null, false, "#", "NAME", "TIME", "REPS", "BEST", "AVG", "WORST", "PUSH"));
            for (int i = 0; i < order.Count; i++)
            {
                MjTrack.Runner r = order[i];
                WalkRaceLine before = _last?.Find(r.Name);
                string time = r.finished ? $"{r.finishTime:0.0}{Delta(r, before)}" : r.dnf ? "DNF" : "-";
                VisualElement row = Row(r, i == 0 && r.finished, r.finished ? (i + 1).ToString() : "-", r.Name, time,
                    $"{r.reps}", r.reps > 0 ? $"{r.bestRise:0.0}" : "-", r.reps > 0 ? $"{r.MeanRise:0.0}" : "-",
                    r.reps > 0 ? $"{r.worstRise:0.0}" : "-", $"{r.shoves}");
                if (over)
                {
                    Fail(row, "time", r.dnf || !r.finished);
                    Fail(row, "pace", r.reps < track.upDownReps);
                }
                _table.Add(row);
            }
        }

        static readonly string[] ValueCells = { "time", "pace", "react", "falls", "drift", "steer" };

        /// <summary>A skills event's table: its own six columns (MjTrack.SkillColumns), the change in score on last time on the first.</summary>
        void FillSkill(List<MjTrack.Runner> order, bool over)
        {
            string[] head = track.SkillColumns();
            _table.Add(Row(null, false, "#", "NAME", head[0], head[1], head[2], head[3], head[4], head[5]));
            for (int i = 0; i < order.Count; i++)
            {
                MjTrack.Runner r = order[i];
                string[] cells = track.SkillCells(r);
                if (over && r.finished) cells[0] += SkillDelta(r, _last?.Find(r.Name));
                if (r.dnf) cells[0] = "DNF";
                VisualElement row = Row(r, over && i == 0 && r.finished, r.finished && over ? (i + 1).ToString() : "-", r.Name,
                    cells[0], cells[1], cells[2], cells[3], cells[4], cells[5]);
                if (over)
                {
                    bool[] miss = track.SkillMisses(r);
                    for (int k = 0; k < ValueCells.Length; k++) Fail(row, ValueCells[k], miss[k] || (k == 0 && r.dnf));
                }
                _table.Add(row);
            }
        }

        /// <summary>The change on last time for a skills event: + better, - worse (by its score); NEW for a new brain.</summary>
        static string SkillDelta(MjTrack.Runner r, WalkRaceLine before)
        {
            if (before == null) return "";
            if (before.brain != r.Brain) return $" <size=70%><color={Quicker}>NEW</color></size>";
            if (!before.finished) return "";
            double d = r.score - before.score;
            if (System.Math.Abs(d) < 1e-3) return " <size=70%>=</size>";
            return $" <size=70%><color={(d > 0 ? Quicker : Slower)}>{(d > 0 ? "+" : "-")}</color></size>";
        }

        static void Fail(VisualElement row, string cell, bool missed) => row.Q<Label>(className: "wr-cell--" + cell)?.EnableInClassList("wr-cell--fail", missed);

        /// <summary>The change on last time, as rich text: green quicker, red slower; NEW for a brain it has not run on here.</summary>
        static string Delta(MjTrack.Runner r, WalkRaceLine before)
        {
            if (before == null) return "";
            if (before.brain != r.Brain) return $" <size=70%><color={Quicker}>NEW</color></size>";
            if (!before.finished || before.time <= 0f) return "";
            double d = r.finishTime - before.time;
            if (System.Math.Abs(d) < 0.05) return " <size=70%>=</size>";
            return $" <size=70%><color={(d < 0 ? Quicker : Slower)}>{d:+0.0;-0.0}</color></size>";
        }

        string Compare(List<MjTrack.Runner> order)
        {
            if (_last == null) return "FIRST RACE RUN THIS WAY";
            int quicker = 0, slower = 0, brains = 0;
            bool skill = track.Skill;
            foreach (MjTrack.Runner r in order)
            {
                WalkRaceLine b = _last.Find(r.Name);
                if (b == null) continue;
                if (b.brain != r.Brain) { brains++; continue; }
                if (!r.finished || !b.finished) continue;
                if (skill)
                {
                    if (r.score > b.score + 1e-3) quicker++;
                    else if (r.score < b.score - 1e-3) slower++;
                }
                else if (r.finishTime < b.time - 0.05) quicker++;
                else if (r.finishTime > b.time + 0.05) slower++;
            }
            string when = _last.when != null && _last.when.Length >= 16 ? _last.when.Substring(5, 11) : _last.when;
            return $"VS {when}: {quicker} {(skill ? "BETTER" : "QUICKER")}, {slower} {(skill ? "WORSE" : "SLOWER")}{(brains > 0 ? $", {brains} NEW BRAIN{(brains > 1 ? "S" : "")}" : "")}";
        }

        VisualElement Row(MjTrack.Runner r, bool win, params string[] text)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("wr-row");
            if (r == null) row.AddToClassList("wr-row--head");
            else
            {
                row.style.borderLeftColor = Colour(r.lane);
                row.style.borderLeftWidth = 6;
            }
            row.EnableInClassList("wr-row--win", win);
            string[] kind = { "place", "name", "time", "pace", "react", "falls", "drift", "steer" };
            for (int i = 0; i < text.Length && i < kind.Length; i++)
            {
                var cell = new Label(text[i]) { pickingMode = PickingMode.Ignore, enableRichText = true };
                cell.AddToClassList("wr-cell");
                cell.AddToClassList("wr-cell--" + kind[i]);
                if (r != null && !r.finished) cell.AddToClassList("wr-cell--out");
                row.Add(cell);
            }
            return row;
        }

        // ------------------------------------------------------------ every frame

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape)) Back();
            if (Input.GetKeyDown(KeyCode.P) && !MenuOpen && !SettingsOpen) TogglePause();
            _safeArea.Fit(_root, _safe);
            if (track != null && track.Ready)
            {
                PhotoFinish();
                PlaceTags();
            }
            if (Time.unscaledTime < _nextText || _root == null) return;
            _nextText = Time.unscaledTime + 0.2f;       // five times a second: text made every frame is garbage every frame
            Ui.Frame(_root);
            if (SettingsOpen && _settings != null && _settings.Armed) _settings.Refresh();
            ContestTick();
            if (track == null || !track.Ready) return;
            _call.text = Call();
            if (shots != null) _camera.text = "CAMERA " + TrackCamera.Name(shots.shot);
            List<MjTrack.Runner> order = track.Standings();
            bool racing = track.Phase == MjTrack.Stage.Racing;
            for (int i = 0; i < _rows.Count; i++)
            {
                MjTrack.Runner r = _rows[i];
                int place = order.IndexOf(r);
                bool down = racing && (track.Drill ? r.drill == MjTrack.UpDownStage.Down : MjTrack.Down(r));
                _states[i].text = track.Skill && r.finished ? $"{track.SkillCells(r)[0]}  {(r.place > 0 ? PlaceName(r.place - 1) : "DONE")}"
                    : track.Skill && racing && !r.dnf ? track.SkillStatus(r)
                    : r.finished ? $"{r.finishTime:0.0} s  {PlaceName(place)}"
                    : r.dnf ? (track.Drill ? $"DNF  {r.reps}/{track.upDownReps}" : "DNF")
                    : racing && track.Drill ? $"{r.reps}/{track.upDownReps}  {(down ? "DOWN" : r.drill == MjTrack.UpDownStage.Rising ? "RISE" : "FALL")}"
                    : racing ? (down ? "DOWN" : $"{Mathf.Clamp((float)r.progress, 0f, track.distance):0.0} m")
                    : $"LANE {r.lane}";
                _states[i].EnableInClassList("ffa-state--count", down);
                Label tag = _tagLabels[i];
                tag.text = r.finished ? (r.place > 0 ? $"{r.Name} {PlaceName(r.place - 1)}" : r.Name) : track.Drill && racing ? $"{r.Name} {r.reps}/{track.upDownReps}" : down ? $"{r.Name} DOWN" : r.Name;
                tag.EnableInClassList("wr-tag--done", r.finished);
                tag.EnableInClassList("wr-tag--down", down);
            }
            // Dynamically sort leaderboard cards by live rank (1ST..8TH) while racing or finished.
            if (_board != null && order.Count == _rows.Count && track.Phase != MjTrack.Stage.Marks)
            {
                for (int rank = 0; rank < order.Count; rank++)
                {
                    int idx = _rows.IndexOf(order[rank]);
                    if (idx >= 0 && idx < _boardRows.Count) _boardRows[idx].BringToFront();
                }
            }
            SyncFollow();
        }

        static string PlaceName(int place) => place < 0 ? "" : place < Places.Length ? Places[place] : (place + 1) + "TH";

        readonly List<Rect> _placedTags = new List<Rect>(8);
        readonly Vector2[] _tagSizes = new Vector2[16];
        bool _tagSizingWired;

        void EnsureTagSizeCache()
        {
            if (_tagSizingWired || _tagLabels == null) return;
            _tagSizingWired = true;
            for (int i = 0; i < _tagLabels.Count && i < _tagSizes.Length; i++)
            {
                int idx = i;
                _tagSizes[idx] = new Vector2(110f, 34f);
                Label lbl = _tagLabels[idx];
                if (lbl == null) continue;
                lbl.style.left = 0f;
                lbl.style.top = 0f;
                lbl.RegisterCallback<GeometryChangedEvent>(evt =>
                {
                    _tagSizes[idx] = new Vector2(Mathf.Max(evt.newRect.width, 80f), Mathf.Max(evt.newRect.height, 30f));
                });
            }
        }

        /// <summary>A tag above each runner's head, positioned with GPU-composited translate (zero per-frame Yoga layout thrash).</summary>
        void PlaceTags()
        {
            if (_cam == null) _cam = shots != null ? shots.GetComponent<Camera>() : Camera.main;
            if (_cam == null || _root?.panel == null) return;
            EnsureTagSizeCache();
            _placedTags.Clear();
            Rect box = _tags.contentRect;
            for (int i = 0; i < _rows.Count; i++)
            {
                Vector3 head = _rows[i].Position + Vector3.up * 0.95f;
                Label tag = _tagLabels[i];
                bool seen = _cam.WorldToViewportPoint(head).z > 0.5f;
                Vector2 p = Vector2.zero;
                Vector2 sz = i < _tagSizes.Length ? _tagSizes[i] : new Vector2(110f, 34f);
                float w = sz.x, h = sz.y;
                if (seen)
                {
                    // Wholly inside the picture or not at all (it hangs from its middle, above the point).
                    p = _tags.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, head, _cam));
                    // Push colliding tags upward so close racers' labels stay legible.
                    for (int tries = 0; tries < 4; tries++)
                    {
                        var r = new Rect(p.x - w * 0.5f, p.y - h, w, h);
                        bool hit = false;
                        for (int k = 0; k < _placedTags.Count; k++)
                        {
                            if (r.Overlaps(_placedTags[k])) { p.y = _placedTags[k].yMin - 4f; hit = true; break; }
                        }
                        if (!hit) break;
                    }
                    seen = p.x - w * 0.5f >= box.xMin && p.x + w * 0.5f <= box.xMax && p.y - h >= box.yMin && p.y <= box.yMax;
                }
                tag.style.opacity = seen ? 1f : 0f;
                if (!seen) continue;
                _placedTags.Add(new Rect(p.x - w * 0.5f, p.y - h, w, h));
                // Exclusively GPU-composited transform (never mutates layout left/top during animation);
                // applies the -50% / -100% anchor offset directly in pixels so USS translate isn't clobbered.
                tag.style.translate = new Translate(p.x - w * 0.5f, p.y - h, 0f);
            }
        }

        /// <summary>Slow motion on the finish camera as the leader reaches the line; the speed picked comes back after it.</summary>
        void PhotoFinish()
        {
            if (_photoDone || track.Phase != MjTrack.Stage.Racing) { EndPhoto(true); return; }
            double lead = track.LeaderProgress;
            bool inWindow = lead >= track.distance - photoFrom && lead < track.distance + photoTo;
            bool onCamera = shots != null && shots.Showing == TrackCamera.Shot.Finish;
            if (!_photo && inWindow && onCamera)
            {
                _photo = true;
                _beforePhoto = Time.timeScale;
                Time.timeScale = _beforePhoto * photoSpeed;
            }
            else if (_photo && !inWindow) EndPhoto(true);
        }

        void EndPhoto(bool done)
        {
            if (!_photo) return;
            _photo = false;
            if (done) _photoDone = true;
            Time.timeScale = _beforePhoto;
        }

        string Call()
        {
            switch (track.Phase)
            {
                case MjTrack.Stage.Marks: return track.Clock < -1.0 ? "ON YOUR MARKS" : "SET";
                case MjTrack.Stage.Racing: return track.Clock < 1.0 ? "GO" : $"{track.Clock:0.0} s";
                default: return "";
            }
        }
    }
}
