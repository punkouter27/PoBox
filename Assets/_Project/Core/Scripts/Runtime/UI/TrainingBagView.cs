using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Fx;
using PoBox.Mj;
using PoBox.Sim;
using static PoBox.UI.Ui;

namespace PoBox.UI
{
    /// <summary>
    /// UI and 1P/CPU bridge for the Heavy Punching Bag Training scene (<see cref="MjBagTraining"/>).
    /// Runs before <see cref="MjBagTraining.Awake"/> (-100) so the chosen fighter from <see cref="MatchSelection"/>
    /// is handed off before MuJoCo compiles the scene.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(UIDocument))]
    public class TrainingBagView : MonoBehaviour
    {
        public MjBagTraining session;

        UIDocument _doc;
        VisualElement _root, _safe, _controls, _pad, _sheet, _gearIcon, _closeIcon;
        Label _hits, _speed, _punch, _hint;
        Button _reset, _menu, _settingsBtn, _switch, _fighterBtn, _pauseBtn, _punchL, _punchR, _guard;
        Glyph _pauseGlyph;
        PlayerCommandInput _input;
        readonly SafeArea _safeArea = new SafeArea();
        SettingsPage _settings;
        VirtualThumbstick _stick;
        SoftbodyBagMesh _bagSoftbody;
        bool _guardHeld, _showTouchPad, _paused, _settingsAutoPaused;
        int _jabs, _hooks, _uppers;
        float _punchShownUntil;
        const float PunchFlashSeconds = 1.6f;

        /// <summary>True while Heavy Bag Settings is open (used by PlayerCommandInput to block stray keyboard strikes).</summary>
        public static bool AnyMenuOpen { get; private set; }

        public bool SettingsOpen => _sheet != null && !_sheet.ClassListContains("hidden");

        void Awake()
        {
            if (session == null) session = FindAnyObjectByType<MjBagTraining>();
            if (!string.IsNullOrEmpty(MatchSelection.TrainingFighter))
            {
                MjBagTraining.OverrideFighter = MatchSelection.TrainingFighter;
                MjBagTraining.OverrideHuman = MatchSelection.TrainingHuman;
            }
        }

        void OnEnable()
        {
            if (session == null) session = FindAnyObjectByType<MjBagTraining>();
            _doc = GetComponent<UIDocument>();
            Build();
        }

        void OnDisable()
        {
            AnyMenuOpen = false;
            _paused = false;
            _settingsAutoPaused = false;
            Time.timeScale = 1f;
            if (session != null)
            {
                session.BagHit -= OnBagHit;
                session.BagImpactDetailed -= OnBagImpactDetailed;
            }
        }

        void Start()
        {
            if (session == null) return;
            session.BagHit -= OnBagHit;
            session.BagHit += OnBagHit;
            session.BagImpactDetailed -= OnBagImpactDetailed;
            session.BagImpactDetailed += OnBagImpactDetailed;
            EnsureBagSoftbody();
            if (session.ActiveBoxer != null)
            {
                _input = session.ActiveBoxer.GetComponent<PlayerCommandInput>();
                if (session.IsHuman && _input == null)
                    _input = session.ActiveBoxer.gameObject.AddComponent<PlayerCommandInput>();
                if (_input != null)
                {
                    _input.boxer = session.ActiveBoxer;
                    _input.playerSlot = 0;
                    _input.sharedKeyboard = false;
                    _input.humanControlled = session.IsHuman;
                    _input.enabled = session.IsHuman;
                }
            }
            if (_controls != null)
                _controls.EnableInClassList("hidden", !session.IsHuman);
            RefreshHeader();
        }

        void Build()
        {
            if (_doc == null || _doc.rootVisualElement == null) return;
            _root = _doc.rootVisualElement;
            _safe = _root.Q<VisualElement>("safe");
            _controls = _root.Q<VisualElement>("ctrl-root");
            _pad = _root.Q<VisualElement>("ctrl-pad");
            _hint = _root.Q<Label>("ctrl-hint");
            _showTouchPad = Application.isMobilePlatform;
            if (_pad != null) _pad.EnableInClassList("hidden", !_showTouchPad);
            if (_hint != null) _hint.EnableInClassList("hidden", _showTouchPad);
            _root.Query<Button>().ForEach(b => b.focusable = false);
            _hits = _root.Q<Label>("bag-hits");
            _speed = _root.Q<Label>("bag-speed");
            _punch = _root.Q<Label>("bag-punch");

            _reset = _root.Q<Button>("bag-reset");
            if (_reset != null) _reset.clicked += () => { _jabs = _hooks = _uppers = 0; _punchShownUntil = 0f; _bagSoftbody?.ResetBag(); session?.ResetSession(); };

            _pauseBtn = _root.Q<Button>("pause");
            _pauseGlyph = _root.Q<Glyph>("pause-glyph");
            if (_pauseBtn != null) _pauseBtn.clicked += TogglePause;
            RefreshPause();

            _menu = _root.Q<Button>("back");
            if (_menu != null) _menu.clicked += BackToMenu;

            _sheet = _root.Q<VisualElement>("menu-sheet");
            _gearIcon = _root.Q<VisualElement>("menu-gear");
            _closeIcon = _root.Q<VisualElement>("menu-close");
            _settingsBtn = _root.Q<Button>("menu");
            if (_settingsBtn != null) _settingsBtn.clicked += ToggleSettings;
            VisualElement picture = _root.Q<VisualElement>("picture");
            if (picture != null) picture.RegisterCallback<PointerDownEvent>(_ => OpenSettings(false));
            SettingsPage.Load();
            _settings = new SettingsPage(_root, null, xray: false);

            _switch = _root.Q<Button>("bag-switch");
            if (_switch != null) _switch.clicked += SwitchMode;

            _fighterBtn = _root.Q<Button>("bag-fighter");
            if (_fighterBtn != null) _fighterBtn.clicked += NextFighter;

            _stick = new VirtualThumbstick(
                _root.Q<VisualElement>("ctrl-stick"),
                _root.Q<VisualElement>("ctrl-stick-knob"),
                v => _input?.SetVirtualMove(v));

            _punchL = _root.Q<Button>("ctrl-punch-l");
            if (_punchL != null) _punchL.clicked += () => _input?.TriggerLeftJab();

            _punchR = _root.Q<Button>("ctrl-punch-r");
            if (_punchR != null) _punchR.clicked += () => _input?.TriggerRightJab();

            Button hookL = _root.Q<Button>("ctrl-hook-l");
            if (hookL != null) hookL.clicked += () => _input?.TriggerLeftHook();

            Button hookR = _root.Q<Button>("ctrl-hook-r");
            if (hookR != null) hookR.clicked += () => _input?.TriggerRightHook();

            Button upperL = _root.Q<Button>("ctrl-upper-l");
            if (upperL != null) upperL.clicked += () => _input?.TriggerLeftUppercut();

            Button upperR = _root.Q<Button>("ctrl-upper-r");
            if (upperR != null) upperR.clicked += () => _input?.TriggerRightUppercut();

            _guard = _root.Q<Button>("ctrl-guard");
            if (_guard != null)
            {
                _guard.RegisterCallback<PointerDownEvent>(_ => { _guardHeld = true; _input?.SetVirtualGuard(true); });
                _guard.RegisterCallback<PointerUpEvent>(_ => { _guardHeld = false; _input?.SetVirtualGuard(false); });
                _guard.RegisterCallback<PointerLeaveEvent>(_ => { if (_guardHeld) { _guardHeld = false; _input?.SetVirtualGuard(false); } });
            }

            Frame(_root);
            _safeArea.Fit(_root, _safe);
            if (_controls != null && session != null)
                _controls.EnableInClassList("hidden", !session.IsHuman || SettingsOpen);
            RefreshHeader();
        }

        void RefreshHeader()
        {
            if (session == null) return;
            string who = string.IsNullOrEmpty(session.ActiveFighterName) ? "MATT" : session.ActiveFighterName.ToUpperInvariant();
            if (_switch != null)
            {
                _switch.text = session.IsHuman ? "1P ACTIVE · SWAP CPU" : "CPU ACTIVE · SWAP 1P";
                _switch.EnableInClassList("bag-pill--on", session.IsHuman);
            }
            if (_fighterBtn != null) _fighterBtn.text = $"BOXER: {who} >";
        }

        void TogglePause()
        {
            _settingsAutoPaused = false;
            SetPaused(!_paused);
        }

        void SetPaused(bool paused)
        {
            _paused = paused;
            Time.timeScale = _paused ? 0f : 1f;
            if (_paused) _input?.ClearCommands();
            RefreshPause();
        }

        void RefreshPause()
        {
            if (_pauseGlyph != null) _pauseGlyph.kind = _paused ? GlyphKind.Play : GlyphKind.Pause;
            _pauseBtn?.EnableInClassList("btn--on", _paused);
        }

        void ToggleSettings() => OpenSettings(!SettingsOpen);

        void OpenSettings(bool open)
        {
            ScreenChrome.Show(_sheet, open, _sheet);
            bool isOpen = SettingsOpen;
            AnyMenuOpen = isOpen;
            _gearIcon?.EnableInClassList("hidden", isOpen);
            _closeIcon?.EnableInClassList("hidden", !isOpen);
            if (isOpen)
            {
                if (!_paused) { SetPaused(true); _settingsAutoPaused = true; }
                _settings?.Refresh();
            }
            else if (_settingsAutoPaused)
            {
                _settingsAutoPaused = false;
                SetPaused(false);
            }
            if (_controls != null && session != null)
                _controls.EnableInClassList("hidden", !session.IsHuman || isOpen);
        }

        void Update()
        {
            if (_root == null) Build();
            if (_root == null) return;
            _safeArea.Fit(_root, _safe);

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (SettingsOpen) OpenSettings(false);
                else BackToMenu();
            }
            if (Input.GetKeyDown(KeyCode.P) && !SettingsOpen) TogglePause();
            if (SettingsOpen && _settings != null && _settings.Armed) _settings.Refresh();
            if (session == null) return;
            if (_bagSoftbody == null && session.Ready) EnsureBagSoftbody();
            if (_bagSoftbody != null && _bagSoftbody.Initialized && session.Ready && !_paused)
            {
                for (int h = 0; h < 2; h++)
                    if (session.TryGetGloveWorld(h, out Vector3 gPos, out float gRad))
                        _bagSoftbody.PressGloveContact(gPos, gRad);
            }
            RefreshHeader();
            if (_controls != null)
                _controls.EnableInClassList("hidden", !session.IsHuman || SettingsOpen);

            if (session.IsHuman && _pad != null)
            {
                if (Input.touchCount > 0) _showTouchPad = true;
                else if (Input.anyKeyDown && Input.touchCount == 0 && !Input.GetMouseButtonDown(0)) _showTouchPad = false;
                _pad.EnableInClassList("hidden", !_showTouchPad);
                if (_hint != null) _hint.EnableInClassList("hidden", _showTouchPad);
            }

            if (session.Hits == 0) _jabs = _hooks = _uppers = 0;
            bool hasStrikeMix = session.IsHuman && (_jabs + _hooks + _uppers) > 0;
            Set(_hits, hasStrikeMix
                ? $"HITS {session.Hits} · {_jabs}J/{_hooks}H/{_uppers}U"
                : $"HITS {session.Hits} ({session.HeadHits}H/{session.BodyHits}B)");
            Set(_speed, $"PEAK {session.PeakHitSpeed:0.0} m/s");
            if (_punch != null)
                _punch.EnableInClassList("hidden", Time.time > _punchShownUntil);
        }

        void EnsureBagSoftbody()
        {
            if (_bagSoftbody != null || session == null) return;
            GameObject bagRoot = GameObject.Find("bag");
            if (bagRoot == null) return;
            MeshFilter bagFilter = null;
            foreach (MeshFilter mf in bagRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null) continue;
                string n = mf.gameObject.name;
                if (string.Equals(n, "bag_geom", System.StringComparison.OrdinalIgnoreCase))
                {
                    bagFilter = mf;
                    break;
                }
                if (n.IndexOf("Chain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Cap", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (bagFilter == null) bagFilter = mf;
            }
            if (bagFilter == null) return;
            _bagSoftbody = bagFilter.GetComponent<SoftbodyBagMesh>() ?? bagFilter.gameObject.AddComponent<SoftbodyBagMesh>();
            _bagSoftbody.InitializeCapsule(bagFilter, session.BagRadius, session.BagHalfLength);
        }

        void OnBagImpactDetailed(int hand, bool upper, float speed, Vector3 worldPos, Vector3 inwardDir)
        {
            if (_bagSoftbody == null) EnsureBagSoftbody();
            _bagSoftbody?.ApplyPunchImpact(worldPos, inwardDir, speed, 0.145f);
        }

        void OnBagHit(int hand, bool upper, float speed)
        {
            string side = hand == 0 ? "LEFT" : "RIGHT";
            string kind;
            if (session != null && session.IsHuman && _input != null && _input.TryGetCommandedPunchType(hand, out PunchType pt))
            {
                switch (pt)
                {
                    case PunchType.Jab: kind = "JAB"; _jabs++; break;
                    case PunchType.Cross: kind = "CROSS"; _jabs++; break;
                    case PunchType.Hook: kind = "HOOK"; _hooks++; break;
                    case PunchType.Uppercut: kind = "UPPER"; _uppers++; break;
                    default: kind = upper ? "HEAD" : "BODY"; break;
                }
                _input.NotifyHandLanded(hand);
            }
            else
            {
                kind = upper ? (hand == 0 ? "JAB" : "CROSS") : "BODY";
            }
            Set(_punch, $"{side} {kind} · {speed:0.0} m/s");
            _punchShownUntil = Time.time + PunchFlashSeconds;
            if (_punch != null) _punch.RemoveFromClassList("hidden");
        }

        void SwitchMode()
        {
            if (session == null) return;
            AnyMenuOpen = false;
            Time.timeScale = 1f;
            string who = !string.IsNullOrEmpty(session.ActiveFighterName)
                ? session.ActiveFighterName
                : (!string.IsNullOrEmpty(MatchSelection.LastRed) ? MatchSelection.LastRed : MatchSelection.DefaultFighterName);
            MatchSelection.ChooseTraining(who, human: !session.IsHuman);
            SceneManager.LoadSceneAsync(MatchSelection.TrainingScene);
        }

        void NextFighter()
        {
            if (session == null || session.cpuBoxers == null || session.cpuBoxers.Length < 2) return;
            AnyMenuOpen = false;
            Time.timeScale = 1f;
            int idx = -1;
            for (int i = 0; i < session.cpuBoxers.Length; i++)
            {
                if (session.cpuBoxers[i] != null && string.Equals(session.cpuBoxers[i].name, session.ActiveFighterName, System.StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            string next = MatchSelection.DefaultFighterName;
            for (int step = 1; step <= session.cpuBoxers.Length; step++)
            {
                MjBoxer candidate = session.cpuBoxers[(idx + step) % session.cpuBoxers.Length];
                if (candidate != null && !string.IsNullOrEmpty(candidate.name))
                {
                    next = candidate.name.ToLowerInvariant();
                    break;
                }
            }
            MatchSelection.ChooseTraining(next, human: session.IsHuman);
            SceneManager.LoadSceneAsync(MatchSelection.TrainingScene);
        }

        void BackToMenu()
        {
            AnyMenuOpen = false;
            Time.timeScale = 1f;
            MatchSelection.Clear();
            if (MatchSelection.HasMenu) SceneManager.LoadSceneAsync(MatchSelection.MenuScene);
        }
    }
}
