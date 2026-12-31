using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace PoBox.League
{
    /// <summary>
    /// The cup: eight slots, single elimination, seeded by the ladder's ratings (1 v 8, 4 v 5, 2 v 7, 3 v 6).
    /// Slots with nobody in them are BYEs. The draw and the results are the shared tournament engine's
    /// (<see cref="Bracket"/>, the owner's spec 2026-12-02 item 1): seeding by rating with ties broken by the bracket's
    /// hash, the standard order, byes to the top seeds. The cup is kept in Application.persistentDataPath/career8.json
    /// and carried on from bout to bout, across sessions. A save from before the cup ran on the engine (no bracket in
    /// it) is not resumed: the menu draws a new cup.
    ///
    /// Slots fill themselves (<see cref="Fill"/>, <see cref="Bracket.EnterLate"/>): a boxer added to the game after the
    /// cup was drawn takes a BYE slot whose walkover has not yet been used, so the seed it faces fights it instead.
    ///
    /// The first screen starts or continues it and fights its next bout (setting <see cref="Live"/>); the arena,
    /// at the result of that bout, reports it (<see cref="Report"/>). With <see cref="auto"/> on (a new cup's
    /// default) the arena goes back to the bracket on its own after the result, and the bracket fights the next
    /// bout on its own after a countdown, until there is a champion. A draw goes to the higher seed (the
    /// tournament standard, 2026-11-22). Damage and fatigue are not carried from one bout to the next. Cups won are kept per boxer
    /// (<see cref="Titles"/>); the ratings are the ladder's (<see cref="LeagueTable"/>), which every bout moves.
    /// </summary>
    [Serializable]
    public class Career
    {
        public const int Size = 8, Matches = Size - 1, FirstRound = Size / 2;
        // The bracket's matches in order: QF 0-3, SF 4-5, FINAL 6.
        static readonly int[] RoundStart = { 0, 4, 6, 7 };
        static readonly string[] RoundNames = { "QF", "SF", "FINAL" };
        // The seed drawn into slot k: 1, 8, 4, 5, 2, 7, 3, 6.
        static readonly int[] SlotSeed = Bracket.StandardOrder(Size);
        const ulong DrawSeed = 0;

        /// <summary>The bracket's first round, by slot: a boxer's folder name, or empty for a bye.</summary>
        public string[] slots = new string[Size];
        /// <summary>What each name is shown as.</summary>
        public string[] shown = new string[Size];
        /// <summary>The draw and every result: single elimination of <see cref="Size"/> places, ids are folder names.</summary>
        public Bracket bracket;
        /// <summary>Runs itself: the arena returns to the bracket after each result, the bracket fights the next bout after a countdown.</summary>
        public bool auto = true;

        /// <summary>A bout of the cup's is being fought: the arena reports its result.</summary>
        public static bool Live;
        /// <summary>Human-readable tournament stage label shown on the Arena top nav bar during a cup bout (e.g. "QUARTER 1/4", "SEMI 1/2", "FINAL").</summary>
        public static string ActiveStage;

        static string FilePath => Path.Combine(Application.persistentDataPath, "career8.json");
        const string TitlesKey = "pobox.cup.titles";

        public static Career Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var c = JsonUtility.FromJson<Career>(File.ReadAllText(FilePath));
                return c != null && c.slots != null && c.slots.Length == Size && c.shown != null && c.shown.Length == Size
                       && c.bracket != null && c.bracket.format == BracketFormat.SingleElimination
                       && c.bracket.matches != null && c.bracket.matches.Count == Matches ? c : null;
            }
            catch (Exception) { return null; }
        }

        public void Save()
        {
            try { File.WriteAllText(FilePath, JsonUtility.ToJson(this)); }
            catch (Exception e) { Debug.LogWarning("[Career] not saved: " + e.Message); }
        }

        public static void Delete()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            catch (Exception) { }
        }

        /// <summary>A new cup from these boxers (folder name, shown name); the best eight by rating are in it. Needs two.</summary>
        public static Career New(IList<(string name, string shown)> boxers)
        {
            List<BracketEntrant> seeded = Bracket.Seed(Rated(boxers), DrawSeed);
            var field = new List<(string id, float rating)>();
            for (int i = 0; i < Math.Min(Size, seeded.Count); i++) field.Add((seeded[i].id, seeded[i].rating));
            var c = new Career { bracket = Bracket.SingleElimination(field, DrawSeed, Size) };
            c.Sync(boxers);
            c.Save();
            return c;
        }

        static List<(string id, float rating)> Rated(IEnumerable<(string name, string shown)> boxers)
        {
            var list = new List<(string id, float rating)>();
            foreach (var b in boxers) list.Add((b.name, LeagueTable.SavedElo(b.shown)));
            return list;
        }

        /// <summary>The first round's slots and shown names, from the bracket.</summary>
        void Sync(IList<(string name, string shown)> boxers)
        {
            for (int k = 0; k < Size; k++)
            {
                string id = bracket.matches[k / 2].slots[k % 2];
                string name = id == Bracket.Bye ? "" : id ?? "";
                if (slots[k] == name) continue;
                slots[k] = name;
                shown[k] = "";
                if (name.Length == 0) continue;
                shown[k] = name.ToUpperInvariant();
                foreach (var b in boxers) if (b.name == name) { shown[k] = b.shown; break; }
            }
        }

        /// <summary>
        /// True if every boxer in the bracket is still one of these. A cup drawn with a boxer since taken out of the game
        /// (Timmy and Soldat, 2026-12-02) cannot be fought on: the menu draws a new one.
        /// </summary>
        public bool OnlyFrom(IList<(string name, string shown)> boxers)
        {
            foreach (string s in slots)
            {
                if (string.IsNullOrEmpty(s)) continue;
                bool here = false;
                foreach (var b in boxers) if (b.name == s) { here = true; break; }
                if (!here) return false;
            }
            return true;
        }

        /// <summary>
        /// Boxers not in the cup yet take BYE slots whose walkover has not been used (the seed through on it has not
        /// fought its next bout). Best rated first, against the best seed still waiting. True if any came in.
        /// </summary>
        public bool Fill(IList<(string name, string shown)> boxers)
        {
            var fresh = new List<(string name, string shown)>();
            foreach (var b in boxers) if (Array.IndexOf(slots, b.name) < 0) fresh.Add(b);
            if (fresh.Count == 0) return false;
            bool any = false;
            foreach (BracketEntrant e in Bracket.Seed(Rated(fresh), DrawSeed))
            {
                if (!bracket.EnterLate(e.id, e.rating)) break;
                any = true;
            }
            if (!any) return false;
            Sync(boxers);
            Save();
            return true;
        }

        static int RoundOf(int match)
        {
            for (int r = 0; r < RoundNames.Length; r++) if (match < RoundStart[r + 1]) return r;
            return RoundNames.Length - 1;
        }

        /// <summary>A bracket slot as the cup shows it: a name, empty for a bye, null while not yet known.</summary>
        static string Side(string id) => string.IsNullOrEmpty(id) ? null : id == Bracket.Bye ? "" : id;

        /// <summary>The two sides of a match: names, or empty for a bye, or null while not yet known.</summary>
        public void Sides(int match, out string a, out string b)
        {
            List<string> s = bracket.matches[match].slots;
            a = Side(s[0]);
            b = Side(s[1]);
        }

        /// <summary>A match's winner: a name, empty when two byes met, null until decided.</summary>
        public string Winner(int match)
        {
            BracketMatch m = bracket.matches[match];
            return m.done ? Side(m.winner) ?? "" : null;
        }

        /// <summary>Matches decided so far, walkovers included.</summary>
        public int Decided => bracket.matches.FindAll(m => m.done).Count;

        /// <summary>A walkover: a match with a BYE on one side (or both).</summary>
        public bool IsWalkover(int match)
        {
            Sides(match, out string a, out string b);
            return a != null && b != null && (a.Length == 0 || b.Length == 0);
        }

        /// <summary>The next bout to fight, red and blue (folder names). False when the cup is won.</summary>
        public bool Next(out int match, out string red, out string blue)
        {
            BracketMatch m = bracket.Next();
            if (m == null) { match = Matches; red = blue = null; return false; }
            match = m.id - 1;
            red = m.slots[0];
            blue = m.slots[1];
            return true;
        }

        /// <summary>The cup's winner (folder name), or null while it runs.</summary>
        public string Champion => bracket.Done ? Side(bracket.champion) ?? "" : null;

        /// <summary>
        /// A boxer's seed in this cup, 1 (best) to 8, from the slot it was drawn in; int.MaxValue if it is not in it.
        /// </summary>
        public int SeedOf(string name)
        {
            int k = string.IsNullOrEmpty(name) ? -1 : Array.IndexOf(slots, name);
            return k < 0 ? int.MaxValue : SlotSeed[k];
        }

        /// <summary>The better seed of two (the one through on a draw).</summary>
        public string HigherSeed(string a, string b) => SeedOf(b) < SeedOf(a) ? b : a;

        /// <summary>
        /// A bout's result: counted if it is the cup's next bout. Winner 0 red, 1 blue, anything else a draw, which
        /// goes to the higher seed (the tournament standard).
        /// </summary>
        public bool Report(string red, string blue, int winner)
        {
            if (!Next(out int m, out string r, out string b) || r != red || b != blue) return false;
            bracket.Report(m + 1, winner == 0 ? red : winner == 1 ? blue : HigherSeed(red, blue));
            if (!string.IsNullOrEmpty(Champion)) { AddTitle(Shown(Champion)); auto = false; }
            Save();
            return true;
        }

        public string Shown(string name)
        {
            if (string.IsNullOrEmpty(name)) return "BYE";
            for (int k = 0; k < Size; k++) if (slots[k] == name) return shown[k];
            return name.ToUpperInvariant();
        }

        public static string RoundName(int match) => RoundNames[RoundOf(match)];

        /// <summary>Readable tournament round label for the Arena top nav bar (e.g. "QUARTER 1/4", "SEMI 1/2", "FINAL").</summary>
        public static string StageLabel(int match)
        {
            if (match < 0 || match >= Matches) return "";
            int r = RoundOf(match);
            if (r == 0) return $"QUARTER {match - RoundStart[0] + 1}/4";
            if (r == 1) return $"SEMI {match - RoundStart[1] + 1}/2";
            return "FINAL";
        }

        /// <summary>The bracket, one line a match: "QF  MATT v ZOMBIE  > MATT".</summary>
        public string Line(int match)
        {
            Sides(match, out string a, out string b);
            var s = new StringBuilder(RoundName(match)).Append("  ");
            s.Append(a == null ? "?" : Shown(a)).Append(" v ").Append(b == null ? "?" : Shown(b));
            string w = Winner(match);
            if (!string.IsNullOrEmpty(w)) s.Append("  > ").Append(Shown(w));
            return s.ToString();
        }

        /// <summary>The first round's walkovers in one line; empty when there are none.</summary>
        public string ByesLine()
        {
            int through = 0, real = 0;
            for (int m = 0; m < FirstRound; m++)
            {
                if (IsWalkover(m)) { if (!string.IsNullOrEmpty(Winner(m))) through++; }
                else real++;
            }
            if (through == 0) return "";
            return $"QF  {through} BYE{(through == 1 ? "" : "S")}" + (real == 0 ? " · ALL THROUGH" : "");
        }

        // ------------------------------------------------------------ titles

        [Serializable] class Titles_ { public List<string> names = new List<string>(); public List<int> cups = new List<int>(); }

        /// <summary>Cups won by a boxer (its shown name), on this device.</summary>
        public static int Titles(string shownName)
        {
            Titles_ t = LoadTitles();
            int i = t.names.IndexOf(shownName);
            return i >= 0 ? t.cups[i] : 0;
        }

        static void AddTitle(string shownName)
        {
            Titles_ t = LoadTitles();
            int i = t.names.IndexOf(shownName);
            if (i < 0) { t.names.Add(shownName); t.cups.Add(1); }
            else t.cups[i]++;
            PlayerPrefs.SetString(TitlesKey, JsonUtility.ToJson(t));
            PlayerPrefs.Save();
        }

        static Titles_ LoadTitles()
        {
            try
            {
                var t = JsonUtility.FromJson<Titles_>(PlayerPrefs.GetString(TitlesKey, ""));
                if (t != null && t.names != null && t.cups != null && t.names.Count == t.cups.Count) return t;
            }
            catch (Exception) { }
            return new Titles_();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ClearLive() { Live = false; ActiveStage = null; }
    }
}
