using UnityEngine;
using UnityEngine.UIElements;

namespace PoBox.UI
{
    /// <summary>What the three screens (HudView, MeleeView, MenuView) all do to their documents.</summary>
    public static class Ui
    {
        /// <summary>Writes the text only when it changed: text made every frame is garbage every frame.</summary>
        public static void Set(TextElement e, string text)
        {
            if (e != null && e.text != text) e.text = text;
        }

        /// <summary>
        /// The frame's furniture as the settings have it: with STATS off the document's root is "plain" and every
        /// element marked "stats-only" (the numbers) is out of the layout; "landscape" or "portrait" by the panel's
        /// shape. The HUD and the first screen carry neither the game's name nor the version (the Po game standard);
        /// on the other screens the version, bottom right, is the day the build was made, YYMMDD, and in a browser
        /// the page around the canvas shows it, so the screen does not.
        /// </summary>
        public static void Frame(VisualElement root)
        {
            if (root == null) return;
            root.EnableInClassList("plain", !SettingsPage.Stats);
            float pw = root.panel != null ? root.panel.visualTree.layout.width : float.NaN;
            float ph = root.panel != null ? root.panel.visualTree.layout.height : float.NaN;
            bool landscape = pw > 1f && ph > 1f ? pw > ph * 1.15f : Screen.width > Screen.height * 1.15f;
            root.EnableInClassList("landscape", landscape);
            root.EnableInClassList("portrait", !landscape);
            Label version = root.Q<Label>("version");
            Set(version, Application.version);
            if (version != null && Application.platform == RuntimePlatform.WebGLPlayer) version.style.visibility = Visibility.Hidden;
        }
    }
}
