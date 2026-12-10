using System;
using System.Collections.Generic;

namespace PoBox.UI
{
    /// <summary>What a slot of the first screen's grid shows.</summary>
    public enum SlotState
    {
        /// <summary>A boxer that passed its checks: tap to pick.</summary>
        Ready,
        /// <summary>No boxer in this slot (the tournament standard's BYE).</summary>
        Unassigned,
        /// <summary>A boxer that failed its checks, or is not in the roster file: shown with why, not pickable.</summary>
        Locked,
        /// <summary>Not known yet: the roster file is being read, or this boxer's arena is loading.</summary>
        Loading,
    }

    /// <summary>One slot, as the card draws it.</summary>
    public struct SlotView
    {
        public SlotState state;
        /// <summary>The boxer's id (empty for an unassigned slot).</summary>
        public string id;
        public string title, archetype, status, elo;
        public bool Pickable => state == SlotState.Ready;
    }

    /// <summary>
    /// The first screen's grid (owner's spec 2026-12-02, items 7-9), worked out without a screen: what each slot shows
    /// (<see cref="Build"/>) and how many columns fit the space (<see cref="Fit"/>). Each slot is the same size whatever it
    /// shows, and a slot changing state changes only its text and look, never the grid: no layout shift.
    /// </summary>
    public static class RosterGrid
    {
        /// <summary>
        /// The slots: the cards' boxers in order, then <see cref="SlotState.Unassigned"/> up to <paramref name="slots"/>.
        /// <paramref name="roster"/> null is the roster file still loading: every boxer's slot is LOADING. A boxer not in
        /// it, or failing its checks, is LOCKED (status: why). <paramref name="loading"/> names boxers whose arena is
        /// loading now (status LOADING). <paramref name="elo"/> gives a boxer's badge (null: none).
        /// </summary>
        public static SlotView[] Build(IList<(string id, string title)> cards, RosterManifest roster, int slots,
                                       ICollection<string> loading = null, Func<string, string> elo = null)
        {
            int n = Math.Max(slots, cards?.Count ?? 0);
            var views = new SlotView[n];
            for (int i = 0; i < n; i++)
            {
                if (cards == null || i >= cards.Count)
                {
                    views[i] = new SlotView { state = SlotState.Unassigned, id = "", title = "BYE", archetype = "", status = "OPEN SLOT", elo = "" };
                    continue;
                }
                var (id, title) = cards[i];
                var v = new SlotView { id = id ?? "", title = string.IsNullOrEmpty(title) ? (id ?? "").ToUpperInvariant() : title, archetype = "", elo = "" };
                RosterManifest.Entry e = roster?.Find(id);
                if (roster == null) { v.state = SlotState.Loading; v.status = "LOADING"; }
                else if (e == null) { v.state = SlotState.Locked; v.status = "LOCKED · NOT IN THE ROSTER"; }
                else
                {
                    v.archetype = e.archetype ?? "";
                    if (!e.Valid) { v.state = SlotState.Locked; v.status = "LOCKED · " + (e.FirstProblem ?? "").ToUpperInvariant(); }
                    else if (loading != null && loading.Contains(id)) { v.state = SlotState.Loading; v.status = "LOADING"; }
                    else
                    {
                        v.state = SlotState.Ready;
                        v.status = e.Build + (e.getUpBrain ? "" : " · NO GET-UP");
                    }
                }
                v.elo = elo?.Invoke(v.title) ?? "";   // the ladder's, kept apart from the roster file: known while it loads
                views[i] = v;
            }
            return views;
        }

        /// <summary>
        /// Columns and rows for <paramref name="cells"/> same-size slots in a <paramref name="width"/> x
        /// <paramref name="height"/> space, a gap of <paramref name="gapShare"/> of it between, the slots as near
        /// <paramref name="aspect"/> (width over height) as can be: four by four in a portrait phone's column, six by
        /// three or eight by two in landscape. At least <paramref name="minColumns"/>, at most the cell count.
        /// </summary>
        public static (int columns, int rows) Fit(float width, float height, int cells, float aspect = 0.75f, float gapShare = 0.016f, int minColumns = 2)
        {
            if (cells <= 0) return (Math.Max(1, minColumns), 0);
            // Exact 8-player roster: always 2x4 in portrait (or before layout) and 4x2 in landscape — never a 3x3 with a BYE.
            if (cells == 8 && minColumns <= 2)
                return width > height && height > 0f ? (4, 2) : (2, 4);
            if (!(width > 0f) || !(height > 0f)) return (Math.Min(cells, 4), (cells + 3) / 4);
            int best = Math.Min(cells, Math.Max(1, minColumns));
            double bestScore = double.MaxValue;
            for (int cols = Math.Min(cells, Math.Max(1, minColumns)); cols <= cells; cols++)
            {
                int rows = (cells + cols - 1) / cols;
                if ((rows - 1) * cols >= cells) continue;   // a whole empty row: fewer columns do it better
                double w = width * (1.0 - (cols - 1) * gapShare) / cols, h = height * (1.0 - (rows - 1) * gapShare) / rows;
                if (w <= 0 || h <= 0) continue;
                // How far from the wanted shape, either way (a log, so twice too wide and twice too tall are as bad),
                // and a cost for each slot left empty in the last row: an empty card is a whole card of nothing, so the
                // grid takes one only for a clearly better shape (0.05 let eight in 1600x900 go five by two, two BYEs).
                double score = Math.Abs(Math.Log(w / h / aspect)) + 0.15 * (rows * cols - cells);
                if (score < bestScore - 1e-9) { bestScore = score; best = cols; }
            }
            return (best, (cells + best - 1) / best);
        }

        /// <summary>A slot's size as a share of the grid (percent), the gap between the slots taken out.</summary>
        public static (float widthPercent, float heightPercent) CellPercent(int columns, int rows, float gapPercent = 1.6f) =>
            ((100f - (columns - 1) * gapPercent) / Math.Max(1, columns), (100f - (Math.Max(1, rows) - 1) * gapPercent) / Math.Max(1, rows));
    }
}
