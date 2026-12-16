using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace PoBox.UI
{
    /// <summary>
    /// What the first screen's grid is built from (owner's spec 2026-12-02, items 7-9): every boxer the game ships,
    /// Assets/_Project/Data/Resources/Roster/roster.json (schema po-roster/1), written by the editor's PoBox/Roster/Rebuild
    /// roster.json from Assets/_Project/Agents/Boxers (each folder with a config.json): its id, name, build, fighting
    /// archetype, and what the editor found when it loaded the boxer (its corner prefabs, a match brain, a get-up brain,
    /// a voice). The game checks each entry again when it reads the file (<see cref="Validate"/>); one that fails is
    /// shown on the grid as LOCKED, with why, and cannot be picked, rather than loading an arena that cannot fight.
    /// </summary>
    [Serializable]
    public class RosterManifest
    {
        public const string Schema = "po-roster/1";
        public const string ResourcePath = "Roster/roster";
        public const string Root = "Assets/_Project/Data/Resources/Roster";

        [Serializable]
        public class Entry
        {
            /// <summary>Lower case, the boxer's folder and what the arena knows it by ("matt").</summary>
            public string id;
            /// <summary>The name on the scoreboard ("MATT").</summary>
            public string name;
            public float heightM, massKg;
            /// <summary>One of <see cref="Archetypes.All"/>, from the boxer's trained style.</summary>
            public string archetype;
            /// <summary>What the editor found: Red and Blue prefabs, the match and get-up brains, a voices.json entry.</summary>
            public bool corners, matchBrain, getUpBrain, voice;
            /// <summary>What the editor found wrong, in words ("no match brain on Matt Red.prefab").</summary>
            public string[] problems = new string[0];

            [NonSerialized] public List<string> checkedProblems;
            /// <summary>Fit to fight: no problem found by the editor or by <see cref="Validate"/>.</summary>
            public bool Valid => checkedProblems != null ? checkedProblems.Count == 0 : problems == null || problems.Length == 0;
            /// <summary>The first problem, for the card ("NO MATCH BRAIN"); null when valid.</summary>
            public string FirstProblem => checkedProblems != null && checkedProblems.Count > 0 ? checkedProblems[0]
                                        : problems != null && problems.Length > 0 ? problems[0] : null;
            /// <summary>"1.86 m · 85 kg".</summary>
            public string Build => $"{heightM:0.00} m · {massKg:0} kg";
        }

        public string schema = Schema;
        public string generated = "";
        public List<Entry> boxers = new List<Entry>();

        [NonSerialized] Dictionary<string, Entry> _byId;

        static readonly Regex IdRule = new Regex(@"^[a-z][a-z0-9]*\z");

        /// <summary>
        /// Checks every entry and builds the lookup by id: an id lower-case letters and digits, not used twice; a name;
        /// a build a person could have (1 to 2.5 m, 30 to 250 kg); a known archetype; both corners and a match brain.
        /// A second entry with an id already used is the one marked, the first stays.
        /// </summary>
        public void Validate()
        {
            _byId = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            if (boxers == null) boxers = new List<Entry>();
            foreach (Entry e in boxers)
            {
                if (e == null) continue;
                var p = new List<string>();
                if (e.problems != null) foreach (string s in e.problems) if (!string.IsNullOrEmpty(s)) p.Add(s);
                if (string.IsNullOrEmpty(e.id) || !IdRule.IsMatch(e.id)) p.Add($"id \"{e.id}\" is not lower-case letters and digits");
                else if (_byId.ContainsKey(e.id)) p.Add($"id \"{e.id}\" is used twice");
                else _byId[e.id] = e;
                if (string.IsNullOrWhiteSpace(e.name)) p.Add("no name");
                if (!(e.heightM >= 1f && e.heightM <= 2.5f)) p.Add($"height {e.heightM} m");
                if (!(e.massKg >= 30f && e.massKg <= 250f)) p.Add($"mass {e.massKg} kg");
                if (Array.IndexOf(Archetypes.All, e.archetype) < 0) p.Add($"archetype \"{e.archetype}\" unknown");
                if (!e.corners) p.Add("no corner prefabs");
                if (!e.matchBrain) p.Add("no match brain");
                e.checkedProblems = p;
            }
        }

        /// <summary>The entry for an id (or a scoreboard name), case not minded; null if none. Validates first if not yet.</summary>
        public Entry Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_byId == null) Validate();
            if (_byId.TryGetValue(id, out Entry e)) return e;
            foreach (Entry x in boxers) if (x != null && string.Equals(x.name, id, StringComparison.OrdinalIgnoreCase)) return x;
            return null;
        }

        public static RosterManifest Parse(string json)
        {
            try
            {
                var m = new RosterManifest { schema = null };
                JsonUtility.FromJsonOverwrite(json, m);
                if (m.schema != Schema || m.boxers == null) return null;
                m.Validate();
                return m;
            }
            catch (Exception) { return null; }
        }

        static RosterManifest _loaded;
        static ResourceRequest _request;

        /// <summary>
        /// The game's roster file, read in the background: null while it loads (the grid shows its cards LOADING), then
        /// the manifest, or an empty one if the file is missing or unreadable (every card LOCKED, one warning).
        /// </summary>
        public static RosterManifest Loaded
        {
            get
            {
                if (_loaded != null) return _loaded;
                if (!Application.isPlaying)
                {
                    var text = Resources.Load<TextAsset>(ResourcePath);
                    return _loaded = Read(text);
                }
                if (_request == null) _request = Resources.LoadAsync<TextAsset>(ResourcePath);
                if (!_request.isDone) return null;
                _loaded = Read(_request.asset as TextAsset);
                _request = null;
                return _loaded;
            }
        }

        static RosterManifest Read(TextAsset text)
        {
            RosterManifest m = text != null ? Parse(text.text) : null;
            if (m != null) return m;
            Debug.LogWarning("[Roster] Resources/Roster/roster.json is missing or not a " + Schema + ": run PoBox/Roster/Rebuild roster.json. Every boxer is locked.");
            m = new RosterManifest();
            m.Validate();
            return m;
        }

        /// <summary>Read the file again (the editor's generator, after writing it; a test).</summary>
        public static void Reload() { _loaded = null; _request = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Reload();
    }

    /// <summary>
    /// A boxer's fighting archetype, from the style it was trained to (config.json's "style": the weights of its
    /// reward), the first rule that fits: a blitz cycle (rest, then a burst of punches until tired, envs/boxing.py's
    /// blitz_hi) is HIT-AND-RUN, a big punch a SLUGGER, a counter a COUNTER-PUNCHER, pressing a PRESSURE
    /// FIGHTER, a lead hand far favoured a JABBER, the body a BODY PUNCHER, a long range an OUT-BOXER, a quick pace a
    /// SWARMER; no style at all, or none of those, an ALL-ROUNDER.
    /// </summary>
    public static class Archetypes
    {
        public const string Slugger = "SLUGGER", Counter = "COUNTER-PUNCHER", Pressure = "PRESSURE FIGHTER", Jabber = "JABBER",
                            Body = "BODY PUNCHER", OutBoxer = "OUT-BOXER", Swarmer = "SWARMER", AllRounder = "ALL-ROUNDER",
                            HitAndRun = "HIT-AND-RUN";
        public static readonly string[] All = { HitAndRun, Slugger, Counter, Pressure, Jabber, Body, OutBoxer, Swarmer, AllRounder };

        /// <summary>config.json's style; a weight not given is -1 (the trainer's default, neutral, applies).</summary>
        [Serializable]
        public class Style
        {
            public float head = -1, body = -1, power = -1, pace_s = -1, taken = -1, block_w = -1, counter = -1, range_m = -1,
                         press = -1, energy = -1, hand_l = -1, hand_r = -1, crowd = -1, blitz_hi = -1;
        }

        static float Or(float v, float neutral) => v < 0f ? neutral : v;

        public static string Of(Style s)
        {
            if (s == null) return AllRounder;
            if (Or(s.blitz_hi, 0f) > 0f) return HitAndRun;
            if (Or(s.power, 1f) >= 1.5f) return Slugger;
            if (Or(s.counter, 0f) >= 1.4f) return Counter;
            if (Or(s.press, 0f) >= 1.0f) return Pressure;
            if (Or(s.hand_l, 1f) >= 1.5f * Or(s.hand_r, 1f)) return Jabber;
            if (Or(s.body, 1f) >= 1.4f) return Body;
            if (Or(s.range_m, 0.7f) >= 0.8f) return OutBoxer;
            if (Or(s.pace_s, 0.5f) <= 0.3f) return Swarmer;
            return AllRounder;
        }
    }
}
