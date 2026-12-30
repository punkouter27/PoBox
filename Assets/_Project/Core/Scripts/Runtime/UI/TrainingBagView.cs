using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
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
        Label _hits, _speed, _punch;
        Button _reset, _menu, _settingsBtn, _switch, _punchL, _punchR, _guard;
        PlayerCommandInput _input;
        readonly SafeArea _safeArea = new SafeArea();
        SettingsPage _settings;
        VirtualThumbstick _stick;
        bool _guardHeld, _showTouchPad;
        int _jabs, _hooks, _uppers;
        float _punchShownUntil;
        const float PunchFlashSeconds = 1.6f;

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
            if (session != null) session.BagHit -= OnBagHit;
        }

        void Start()
        {
            if (session == null) return;
            session.BagHit -= OnBagHit;
            session.BagHit += OnBagHit;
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
            _showTouchPad = Input.touchSupported;
            if (_pad != null) _pad.EnableInClassList("hidden", !_showTouchPad);
            _hits = _root.Q<Label>("bag-hits");
            _speed = _root.Q<Label>("bag-speed");
            _punch = _root.Q<Label>("bag-punch");

            _reset = _root.Q<Button>("bag-reset");
            if (_reset != null) _reset.clicked += () => { _jabs = _hooks = _uppers = 0; _punchShownUntil = 0f; session?.ResetSession(); };

            _menu = _root.Q<Button>("bag-menu");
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

            _stick = new VirtualThumbstick(
                _root.Q<VisualElement>("ctrl-stick"),
                _root.Q<VisualElement>("ctrl-stick-knob"),
                v => _input?.SetVirtualMove(v));

            _punchL = _root.Q<Button>("ctrl-punch-l");
            if (_punchL != null) _punchL.clicked += () => _input?.TriggerLeftPunch();

            _punchR = _root.Q<Button>("ctrl-punch-r");
            if (_punchR != null) _punchR.clicked += () => _input?.TriggerRightPunch();

            _guard = _root.Q<Button>("ctrl-guard");
            if (_guard != null)
            {
                _guard.RegisterCallback<PointerDownEvent>(_ => { _guardHeld = true; _input?.SetVirtualGuard(true); });
                _guard.RegisterCallback<PointerUpEvent>(_ => { _guardHeld = false; _input?.SetVirtualGuard(false); });
                _guard.RegisterCallback<PointerLeaveEvent>(_ => { if (_guardHeld) { _guardHeld = false; _input?.SetVirtualGuard(false); } });
            }

            Frame(_root);
            _safeArea.Fit(_root, _safe);
        }

        void RefreshHeader()
        {
            if (session == null) return;
            string who = string.IsNullOrEmpty(session.ActiveFighterName) ? "MATT" : session.ActiveFighterName.ToUpperInvariant();
            string tag = session.IsHuman ? $"1P · {who}" : $"CPU · {who}";
            if (_switch != null) _switch.text = $"{tag} ⇄";
        }

        void ToggleSettings() => OpenSettings(!SettingsOpen);

        void OpenSettings(bool open)
        {
            ScreenChrome.Show(_sheet, open, _sheet);
            _gearIcon?.EnableInClassList("hidden", SettingsOpen);
            _closeIcon?.EnableInClassList("hidden", !SettingsOpen);
            if (SettingsOpen) _settings?.Refresh();
            if (_controls != null && session != null)
                _controls.EnableInClassList("hidden", !session.IsHuman || SettingsOpen);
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
            if (SettingsOpen && _settings != null && _settings.Armed) _settings.Refresh();
            if (session == null) return;

            if (session.IsHuman && _pad != null)
            {
                if (Input.touchCount > 0) _showTouchPad = true;
                else if (Input.anyKeyDown && Input.touchCount == 0 && !Input.GetMouseButtonDown(0)) _showTouchPad = false;
                _pad.EnableInClassList("hidden", !_showTouchPad);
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
            string who = !string.IsNullOrEmpty(session.ActiveFighterName)
                ? session.ActiveFighterName
                : (!string.IsNullOrEmpty(MatchSelection.LastRed) ? MatchSelection.LastRed : MatchSelection.DefaultFighterName);
            MatchSelection.ChooseTraining(who, human: !session.IsHuman);
            SceneManager.LoadSceneAsync(MatchSelection.TrainingScene);
        }

        void BackToMenu()
        {
            MatchSelection.Clear();
            if (MatchSelection.HasMenu) SceneManager.LoadSceneAsync(MatchSelection.MenuScene);
        }
    }
}
