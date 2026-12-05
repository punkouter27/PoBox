using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using PoBox.Mj;

namespace PoBox.League
{
    /// <summary>
    /// The skills contest (main menu SKILLS CONTEST): all eight boxers through every walk race event, one after another,
    /// and a skills Elo of their own, apart from the boxing ladder's.
    ///
    /// Each event is rated as a game between every pair of boxers by where they finished: the one placed higher wins, two
    /// out (DNF) or level on the event's measure draw. Every pair's change is worked from the ratings as they stood
    /// before the event and all are applied together, each with K / (field - 1) (<see cref="Elo.K"/> shared across the
    /// seven others), so one event moves a boxer at most about as far as one bout moves a fighter. Zero-sum: the field's
    /// total never changes. The ratings are saved after every event (<see cref="SkillsRatings"/>), so a contest left
    /// half way still counts the events run.
    ///
    /// The final scoreboard ranks the contest by Elo won or lost in it, then by event wins, then by mean place.
    /// </summary>
    public class SkillsContest
    {
        /// <summary>Set by the menu before the walk race loads: the scene starts a contest instead of a race.</summary>
        public static bool Requested;

        public static readonly MjTrack.Event[] Order =
        {
            MjTrack.Event.Walk, MjTrack.Event.Backward, MjTrack.Event.Sidestep, MjTrack.Event.TurnTest,
            MjTrack.Event.ShoveLadder, MjTrack.Event.PadWork, MjTrack.Event.UpDown, MjTrack.Event.Endurance,
        };

        public sealed class Line
        {
            public string name;
            public double before, now;
            public int golds, podiums, placeSum, events;
            public double Delta => now - before;
            public double MeanPlace => events > 0 ? (double)placeSum / events : 0.0;
        }

        /// <summary>One event as it went into the ratings: who placed where and what each won or lost.</summary>
        public sealed class EventResult
        {
            public MjTrack.Event race;
            public List<string> order = new List<string>();
            public Dictionary<string, double> change = new Dictionary<string, double>();
        }

        readonly Dictionary<string, Line> _lines = new Dictionary<string, Line>();
        public readonly List<EventResult> Results = new List<EventResult>();
        public readonly MjTrack.Event[] Events;
        public int Index { get; private set; }
        public bool Finished => Index >= Events.Length;
        public MjTrack.Event Current => Events[Math.Min(Index, Events.Length - 1)];
        public string Started { get; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        public SkillsContest(MjTrack.Event[] events = null) => Events = events ?? Order;

        public Line Of(string name)
        {
            if (!_lines.TryGetValue(name, out Line l))
            {
                double r = SkillsRatings.Rating(name);
                _lines[name] = l = new Line { name = name, before = r, now = r };
            }
            return l;
        }

        /// <summary>The event just over, into the ratings (and saved); the contest moves on to the next.</summary>
        public EventResult Record(MjTrack track)
        {
            List<MjTrack.Runner> order = track.Standings();
            var result = new EventResult { race = track.race };
            int n = order.Count;
            double k = n > 1 ? Elo.K / (n - 1) : Elo.K;
            var start = order.ToDictionary(r => r.Name, r => Of(r.Name).now);
            foreach (MjTrack.Runner r in order) result.change[r.Name] = 0.0;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    MjTrack.Runner a = order[i], b = order[j];
                    double score = Level(track, a, b) ? 0.5 : 1.0;
                    double d = Elo.Change(start[a.Name], start[b.Name], score, k);
                    result.change[a.Name] += d;
                    result.change[b.Name] -= d;
                }
            for (int i = 0; i < n; i++)
            {
                MjTrack.Runner r = order[i];
                Line l = Of(r.Name);
                l.now = Math.Round(l.now + result.change[r.Name], Elo.Decimals, MidpointRounding.ToEven);
                l.events++;
                int place = r.dnf ? n : i + 1;
                l.placeSum += place;
                if (place == 1) l.golds++;
                if (place <= 3) l.podiums++;
                result.order.Add(r.Name);
                SkillsRatings.Set(r.Name, l.now, place == 1);
            }
            Results.Add(result);
            Index++;
            if (Finished) SkillsRatings.AddContest(Started, Table());
            SkillsRatings.Save();
            return result;
        }

        /// <summary>Two runners nothing separates: both out, or level on the event's measure.</summary>
        static bool Level(MjTrack track, MjTrack.Runner a, MjTrack.Runner b)
        {
            if (a.dnf && b.dnf) return true;
            if (a.dnf || b.dnf) return false;
            if (track.Skill) return Math.Abs(a.score - b.score) < 1e-9;
            if (track.Drill || track.Race)
                return a.finished && b.finished ? Math.Abs(a.finishTime - b.finishTime) < 1e-9 : !a.finished && !b.finished && Math.Abs(a.progress - b.progress) < 1e-9;
            return false;
        }

        /// <summary>The scoreboard: Elo won in the contest, then event wins, then mean place.</summary>
        public List<Line> Table()
        {
            var list = _lines.Values.ToList();
            list.Sort((x, y) =>
            {
                int by = y.Delta.CompareTo(x.Delta);
                if (by != 0) return by;
                by = y.golds.CompareTo(x.golds);
                return by != 0 ? by : x.MeanPlace.CompareTo(y.MeanPlace);
            });
            return list;
        }

        public void Skip() => Index++;
    }

    /// <summary>
    /// The skills Elo, kept between sessions in Application.persistentDataPath/skills_elo.json (schema_version 1): each
    /// boxer's rating (base <see cref="Elo.Base"/>), its contests and event wins, and the newest contests' scoreboards.
    /// Written to a temporary file and swapped in, the last good file kept as .bak; a file that will not read falls
    /// back to the .bak, and with neither every boxer starts at the base.
    /// </summary>
    public static class SkillsRatings
    {
        public const int SchemaVersion = 1;
        public const int KeepContests = 50;

        [Serializable] public class Rated { public string name; public double elo = Elo.Base; public int events, golds; }
        [Serializable] public class ContestLine { public string name; public double before, after; public int golds; public float meanPlace; }
        [Serializable] public class Contest { public string when; public List<ContestLine> table = new List<ContestLine>(); }
        [Serializable] class Book { public int schema_version = SchemaVersion; public List<Rated> ratings = new List<Rated>(); public List<Contest> contests = new List<Contest>(); }

        /// <summary>Somewhere else to keep it (the tests' own file); null is the player's.</summary>
        public static string FileOverride;
        public static string FilePath => FileOverride ?? Path.Combine(Application.persistentDataPath, "skills_elo.json");

        static Book _book;
        static string _loadedFrom;

        static Book Data
        {
            get
            {
                if (_book != null && _loadedFrom == FilePath) return _book;
                _loadedFrom = FilePath;
                _book = Read(FilePath) ?? Read(FilePath + ".bak") ?? new Book();
                return _book;
            }
        }

        static Book Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                Book b = JsonUtility.FromJson<Book>(File.ReadAllText(path));
                if (b == null || b.schema_version < 1 || b.schema_version > SchemaVersion) return null;
                b.ratings ??= new List<Rated>();
                b.contests ??= new List<Contest>();
                return b;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SkillsRatings] {path} could not be read ({e.Message}).");
                return null;
            }
        }

        /// <summary>Forget what is in memory: the next use reads the file again.</summary>
        public static void Reload() { _book = null; _loadedFrom = null; }

        public static IReadOnlyList<Rated> All => Data.ratings;
        public static IReadOnlyList<Contest> Contests => Data.contests;
        public static int Schema => Data.schema_version;

        public static double Rating(string name) => Data.ratings.Find(r => r.name == name)?.elo ?? Elo.Base;

        public static void Set(string name, double elo, bool won)
        {
            Rated r = Data.ratings.Find(x => x.name == name);
            if (r == null) Data.ratings.Add(r = new Rated { name = name });
            r.elo = elo;
            r.events++;
            if (won) r.golds++;
        }

        public static void AddContest(string when, List<SkillsContest.Line> table)
        {
            var c = new Contest { when = when };
            foreach (SkillsContest.Line l in table)
                c.table.Add(new ContestLine { name = l.name, before = l.before, after = l.now, golds = l.golds, meanPlace = (float)l.MeanPlace });
            Data.contests.Add(c);
            if (Data.contests.Count > KeepContests) Data.contests.RemoveRange(0, Data.contests.Count - KeepContests);
        }

        /// <summary>Written whole to a temporary file, then swapped in; the file it replaces becomes the .bak.</summary>
        public static void Save()
        {
            string path = FilePath, tmp = path + ".tmp", bak = path + ".bak";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(tmp, JsonUtility.ToJson(Data, true));
                if (File.Exists(path)) File.Replace(tmp, path, bak);
                else File.Move(tmp, path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SkillsRatings] {path} could not be written: {e.Message}");
            }
        }
    }
}
