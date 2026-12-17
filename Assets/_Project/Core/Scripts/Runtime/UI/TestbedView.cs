using Mujoco;
using UnityEngine;
using UnityEngine.UIElements;
using PoBox.Mj;

namespace PoBox.UI
{
    /// <summary>
    /// Streamlined MuJoCo testbed HUD (Assets/_Project/UI/Testbed.uxml).
    /// Diagnostics and Physics X-Ray live in <see cref="DiagOverlay"/> (Tab).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class TestbedView : MonoBehaviour
    {
        public MjTestbed testbed;

        static readonly string[] Behaviours = { "STAND", "WALK", "TURN" };
        readonly SafeArea _safeArea = new SafeArea();
        VisualElement _root, _safe, _sheet;
        Label _boxer;
        Button _behaviour, _shove;
        Glyph _menuGlyph;
        int _kind;
        float _nextText;

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null || root == _root) return;
            _root = root;
            _safe = root.Q<VisualElement>("safe");
            _sheet = root.Q<VisualElement>("menu-sheet");
            _menuGlyph = root.Q<Glyph>("menu-glyph");
            _boxer = root.Q<Label>("boxer");
            _behaviour = root.Q<Button>("behaviour");
            _shove = root.Q<Button>("shove");
            Ui.Frame(root);
            Label ver = root.Q<Label>("version");
            if (ver != null && Application.platform != RuntimePlatform.WebGLPlayer)
                ver.text = $"{Application.version}  MuJoCo {MujocoLib.mj_version() / 1000000}.{MujocoLib.mj_version() / 1000 % 1000}.{MujocoLib.mj_version() % 1000}";

            Button menuBtn = root.Q<Button>("menu");
            if (menuBtn != null) menuBtn.clicked += () => Open(_sheet, !Showing(_sheet));
            root.Q<VisualElement>("picture").RegisterCallback<PointerDownEvent>(_ => Open(_sheet, false));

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

        void Open(VisualElement which, bool open)
        {
            ScreenChrome.Show(which, open, _sheet);
            if (_menuGlyph != null) _menuGlyph.kind = Showing(_sheet) ? GlyphKind.Close : GlyphKind.Menu;
        }

        void Update()
        {
            _safeArea.Fit(_root, _safe);
            if (Time.unscaledTime < _nextText || _root == null) return;
            _nextText = Time.unscaledTime + 0.25f;
            if (testbed == null || !testbed.Ready) return;
            MjBoxer b = testbed.boxer;
            _boxer.text = b.Config.name.ToUpperInvariant() + (b.policy != null ? "  " + b.policy.name : "  no policy");
        }
    }
}
