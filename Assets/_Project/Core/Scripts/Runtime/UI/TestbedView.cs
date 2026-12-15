using Mujoco;
using UnityEngine;
using UnityEngine.UIElements;
using PoBox.Mj;

namespace PoBox.UI
{
    /// <summary>
    /// The testbed's screen (Assets/_Project/UI/Testbed.uxml): title top left, the menu top right (the behaviour, reset,
    /// shoves and a cube), DEBUG bottom left (the testbed's readings, with the X-ray while they are up; the frame rate
    /// is the Tab overlay's, DiagOverlay), versions bottom right, all inside the same safe area. Everything it does to the boxer goes through
    /// <see cref="MjTestbed"/>, which writes MuJoCo's data. It lives with the interface rather than with the
    /// MuJoCo code because it shares the HUD's safe area and icons.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class TestbedView : MonoBehaviour
    {
        public MjTestbed testbed;

        static readonly string[] Behaviours = { "STAND", "WALK", "TURN" };
        readonly SafeArea _safeArea = new SafeArea();
        VisualElement _root, _safe, _sheet, _debugPanel;
        Label _telemetry, _boxer;
        Button _behaviour, _shove;
        Glyph _menuGlyph;
        int _kind;
        float _nextText;

        void OnEnable()
        {
            // Hooked once a document: the same tree enabled again keeps the buttons it already has.
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null || root == _root) return;
            _root = root;
            _safe = root.Q<VisualElement>("safe");
            _sheet = root.Q<VisualElement>("menu-sheet");
            _debugPanel = root.Q<VisualElement>("debug-panel");
            _menuGlyph = root.Q<Glyph>("menu-glyph");
            _telemetry = root.Q<Label>("telemetry");
            _boxer = root.Q<Label>("boxer");
            _behaviour = root.Q<Button>("behaviour");
            _shove = root.Q<Button>("shove");
            Ui.Frame(root);
            Label ver = root.Q<Label>("version");
            if (ver != null && Application.platform != RuntimePlatform.WebGLPlayer)
                ver.text = $"{Application.version}  MuJoCo {MujocoLib.mj_version() / 1000000}.{MujocoLib.mj_version() / 1000 % 1000}.{MujocoLib.mj_version() % 1000}";

            Button menuBtn = root.Q<Button>("menu");
            if (menuBtn != null) menuBtn.clicked += () => Open(_sheet, !Showing(_sheet));
            // DEBUG: the readings and the collision shapes together (what the frame rate's long press did before the
            // frame rate moved to the Tab overlay).
            Button dbgBtn = root.Q<Button>("debug");
            if (dbgBtn != null) dbgBtn.clicked += () => { Open(_debugPanel, !Showing(_debugPanel)); PoBox.Fx.PhysicsXray.On = Showing(_debugPanel); };
            // The one overlay rule: a tap on the picture puts away whatever is open over it.
            root.Q<VisualElement>("picture").RegisterCallback<PointerDownEvent>(_ => { Open(_sheet, false); Open(_debugPanel, false); });

            root.Q<Button>("reset").clicked += () => { if (testbed.Ready) { testbed.ResetBoxer(); testbed.SetBehaviour(_kind); } };
            root.Q<Button>("cube").clicked += () => testbed.ThrowCube();
            _shove.clicked += () => { testbed.shoves = !testbed.shoves; _shove.text = testbed.shoves ? "SHOVES ON" : "SHOVES OFF"; };
            _behaviour.clicked += () =>
            {
                _kind = (_kind + 1) % Behaviours.Length;
                _behaviour.text = Behaviours[_kind];
                if (testbed.Ready) testbed.SetBehaviour(_kind);
            };
        }

        static bool Showing(VisualElement e) => e != null && !e.ClassListContains("hidden");
        public VisualElement Root => _root;

        /// <summary>One at a time: opening the menu puts the readings away, and the other way round.</summary>
        void Open(VisualElement which, bool open)
        {
            ScreenChrome.Show(which, open, _sheet, _debugPanel);
            if (_menuGlyph != null) _menuGlyph.kind = Showing(_sheet) ? GlyphKind.Close : GlyphKind.Menu;
        }

        void Update()
        {
            _safeArea.Fit(_root, _safe);
            if (Time.unscaledTime < _nextText || _root == null) return;
            _nextText = Time.unscaledTime + 0.25f;       // four times a second: text made every frame is garbage every frame
            if (testbed == null || !testbed.Ready) return;
            MjBoxer b = testbed.boxer;
            _boxer.text = b.Config.name.ToUpperInvariant() + (b.policy != null ? "  " + b.policy.name : "  no policy");
            if (Showing(_debugPanel))
                _telemetry.text = $"physics {testbed.PhysicsMs:0.00} ms   policy {testbed.PolicyMs:0.00} ms   t {testbed.Now:0.0} s\n" +
                                  $"pelvis {b.PelvisHeight:0.00} m   upright {b.Upright:0.00}   falls {testbed.Falls}   cubes {testbed.cubes.InPlay}";
        }
    }
}
