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
        VisualElement _root, _safe, _controls;
        Label _mode, _hits, _speed;
        Button _reset, _menu, _switch, _punchL, _punchR, _guard;
        PlayerCommandInput _input;
        readonly SafeArea _safeArea = new SafeArea();
        VirtualThumbstick _stick;
        bool _guardHeld;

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

        void Start()
        {
            if (session == null) return;
            if (session.ActiveBoxer != null)
            {
                _input = session.ActiveBoxer.GetComponent<PlayerCommandInput>();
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
            _controls = _root.Q<VisualElement>("bag-controls");
            _mode = _root.Q<Label>("bag-mode");
            _hits = _root.Q<Label>("bag-hits");
            _speed = _root.Q<Label>("bag-speed");

            _reset = _root.Q<Button>("bag-reset");
            if (_reset != null) _reset.clicked += () => session?.ResetSession();

            _menu = _root.Q<Button>("bag-menu");
            if (_menu != null) _menu.clicked += BackToMenu;

            _switch = _root.Q<Button>("bag-switch");
            if (_switch != null) _switch.clicked += SwitchMode;

            _stick = new VirtualThumbstick(
                _root.Q<VisualElement>("bag-stick"),
                _root.Q<VisualElement>("bag-stick-knob"),
                v => _input?.SetVirtualMove(v));

            _punchL = _root.Q<Button>("btn-punch-l");
            if (_punchL != null) _punchL.clicked += () => _input?.TriggerLeftPunch();

            _punchR = _root.Q<Button>("btn-punch-r");
            if (_punchR != null) _punchR.clicked += () => _input?.TriggerRightPunch();

            _guard = _root.Q<Button>("btn-guard");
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
            string who = string.IsNullOrEmpty(session.ActiveFighterName) ? "BOB" : session.ActiveFighterName.ToUpperInvariant();
            Set(_mode, session.IsHuman ? $"1P · {who}" : $"CPU · {who}");
            if (_switch != null)
                _switch.text = session.IsHuman ? "SWITCH TO CPU" : "SWITCH TO 1P BOB";
        }

        void Update()
        {
            if (_root == null) Build();
            if (_root == null) return;
            _safeArea.Fit(_root, _safe);

            if (Input.GetKeyDown(KeyCode.Escape)) BackToMenu();
            if (session == null) return;

            Set(_hits, $"HITS {session.Hits}  (H {session.HeadHits} · B {session.BodyHits})");
            Set(_speed, $"LAST {session.LastHitSpeed:0.0} · PEAK {session.PeakHitSpeed:0.0} m/s");
        }

        void SwitchMode()
        {
            if (session == null) return;
            if (session.IsHuman)
            {
                string cpu = !string.IsNullOrEmpty(MatchSelection.LastRed) ? MatchSelection.LastRed : "matt";
                MatchSelection.ChooseTraining(cpu, human: false);
            }
            else
            {
                MatchSelection.ChooseTraining(MatchSelection.PlayerFighterName, human: true);
            }
            SceneManager.LoadSceneAsync(MatchSelection.TrainingScene);
        }

        void BackToMenu()
        {
            MatchSelection.Clear();
            if (MatchSelection.HasMenu) SceneManager.LoadSceneAsync(MatchSelection.MenuScene);
        }
    }
}
