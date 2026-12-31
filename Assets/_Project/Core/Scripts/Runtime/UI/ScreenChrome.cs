using UnityEngine.UIElements;

namespace PoBox.UI
{
    /// <summary>
    /// The part of a screen every view was writing out for itself: the docked panels (the settings sheet, the debug
    /// grid, the cup) sit in the same place, so one is open at a time, and opening one hides the others. The
    /// copies had drifted: the menu hid all three, the melee and testbed only the one opposite, so a screen could
    /// leave two panels docked in the same corner.
    /// </summary>
    public static class ScreenChrome
    {
        /// <summary>Opens or closes one docked panel, hiding every other one in <paramref name="others"/> when it opens, and dimming the backdrop.</summary>
        public static void Show(VisualElement which, bool open, params VisualElement[] others)
        {
            if (which == null) return;
            if (open)
                foreach (VisualElement other in others)
                    if (other != null && other != which) other.AddToClassList("hidden");
            which.EnableInClassList("hidden", !open);
            bool anyOpen = open;
            if (!anyOpen)
                foreach (VisualElement other in others)
                    if (other != null && !other.ClassListContains("hidden")) { anyOpen = true; break; }
            SyncScrim(which, anyOpen);
        }

        /// <summary>The phone's back button on a screen with no history: puts every open panel away; true if anything was open.</summary>
        public static bool HideAll(params VisualElement[] which)
        {
            bool any = false;
            VisualElement anchor = null;
            foreach (VisualElement panel in which)
            {
                if (panel == null) continue;
                if (anchor == null) anchor = panel;
                if (panel.ClassListContains("hidden")) continue;
                panel.AddToClassList("hidden");
                any = true;
            }
            if (anchor != null) SyncScrim(anchor, false);
            return any;
        }

        static void SyncScrim(VisualElement from, bool dim)
        {
            VisualElement host = from?.parent;
            if (host == null) return;
            VisualElement scrim = host.Q<VisualElement>("sheet-scrim");
            if (dim)
            {
                if (scrim == null)
                {
                    scrim = new VisualElement { name = "sheet-scrim", pickingMode = PickingMode.Ignore };
                    scrim.AddToClassList("sheet-scrim");
                    int insertAt = host.IndexOf(from);
                    if (insertAt >= 0) host.Insert(insertAt, scrim);
                    else host.Add(scrim);
                }
                else
                {
                    // Keep the scrim positioned right beneath the active sheet so it dims background cards/buttons cleanly.
                    int sheetIdx = host.IndexOf(from);
                    if (sheetIdx > 0 && host.IndexOf(scrim) > sheetIdx)
                        scrim.PlaceBehind(from);
                }
                scrim.RemoveFromClassList("hidden");
            }
            else if (scrim != null)
            {
                scrim.AddToClassList("hidden");
            }
        }
    }
}
