using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using PoBox.Mj;

namespace PoBox.Sim
{
    /// <summary>One walk race as it finished: what was run, and every runner's line (with which brain it ran on).</summary>
    [Serializable]
    public class WalkRaceRun
    {
        public string when, key, race, version;
        public float distance, pace;
        public bool hazards, rolling;
        public List<WalkRaceLine> runners = new List<WalkRaceLine>();

        public WalkRaceLine Find(string name) => runners.Find(l => l.name == name);
    }

    [Serializable]
    public class WalkRaceLine
    {
        public string name, brain;
        public int lane, place, falls, shoves, cubes, reps;
        public bool finished, dnf;
        /// <summary>Seconds; the pace as a share of the one asked; seconds to 10 cm (-1 never); metres; 0 to 1.</summary>
        public float time, pace, react, maxDrift, meanDrift, effort;
        /// <summary>UP-DOWN: the fastest, mean and slowest get-up, seconds.</summary>
        public float bestRise, meanRise, worstRise;
        /// <summary>The skills events: the score (higher is better) and the result's six values as shown.</summary>
        public float score;
        public string[] cells;
    }

    /// <summary>
    /// Every walk race run, kept between sessions as JSON (Application.persistentDataPath/walkrace_history.json, the
    /// newest <see cref="Keep"/>), so a race can be laid beside the last one run with the same settings: the same event,
    /// distance, pace, start, hazards and hazard seed. A changed brain shows as a changed fingerprint
    /// (<see cref="MjBoxer.BrainId"/>) on that runner's line.
    /// </summary>
    public static class WalkRaceHistory
    {
        public const int Keep = 200;

        [Serializable]
        class Book { public List<WalkRaceRun> runs = new List<WalkRaceRun>(); }

        /// <summary>Somewhere else to keep it (the tests' own file); null is the player's.</summary>
        public static string FileOverride;
        public static string FilePath => FileOverride ?? Path.Combine(Application.persistentDataPath, "walkrace_history.json");

        /// <summary>What makes two races the same race.</summary>
        public static string Key(MjTrack t) => t.Skill
            ? $"{MjTrack.EventName(t.race)}|seed {t.seed}"
            : t.Drill
            ? $"{MjTrack.EventName(t.race)}|x{t.upDownReps}|hold {t.holdSeconds:0.0}|seed {t.seed}"
            : $"{MjTrack.EventName(t.race)}|{t.distance:0}m|{t.commandShare:0.00}|{t.start}|{(t.hazards ? "hazards " + t.seed : "clear")}";

        public static List<WalkRaceRun> Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<WalkRaceRun>();
                Book b = JsonUtility.FromJson<Book>(File.ReadAllText(FilePath));
                return b?.runs ?? new List<WalkRaceRun>();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[WalkRaceHistory] {FilePath} could not be read ({e.Message}); starting a new one.");
                return new List<WalkRaceRun>();
            }
        }

        /// <summary>The newest race run with these settings, or null.</summary>
        public static WalkRaceRun Last(string key)
        {
            List<WalkRaceRun> runs = Load();
            for (int i = runs.Count - 1; i >= 0; i--)
                if (runs[i].key == key) return runs[i];
            return null;
        }

        /// <summary>The race just finished, as a run.</summary>
        public static WalkRaceRun Of(MjTrack t)
        {
            var run = new WalkRaceRun
            {
                when = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                key = Key(t), race = MjTrack.EventName(t.race), version = Application.version,
                distance = t.distance, pace = t.commandShare, hazards = t.hazards, rolling = t.start == MjTrack.Start.Rolling,
            };
            foreach (MjTrack.Runner r in t.Field)
                run.runners.Add(new WalkRaceLine
                {
                    name = r.Name, brain = r.Brain ?? r.boxer.BrainId, lane = r.lane, place = r.place,
                    falls = r.falls, shoves = r.shoves, cubes = r.cubes, finished = r.finished, dnf = r.dnf,
                    time = (float)r.finishTime, pace = (float)r.Pace(t.distance), react = (float)r.react,
                    maxDrift = (float)r.maxDrift, meanDrift = (float)r.MeanDrift, effort = (float)r.Effort,
                    score = (float)r.score, cells = t.Skill ? t.SkillCells(r) : null,
                    reps = r.reps, bestRise = (float)r.bestRise, meanRise = (float)r.MeanRise, worstRise = (float)r.worstRise,
                });
            return run;
        }

        /// <summary>Adds a run (the oldest go past <see cref="Keep"/>) and writes the file.</summary>
        public static void Add(WalkRaceRun run)
        {
            var book = new Book { runs = Load() };
            book.runs.Add(run);
            if (book.runs.Count > Keep) book.runs.RemoveRange(0, book.runs.Count - Keep);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, JsonUtility.ToJson(book, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[WalkRaceHistory] {FilePath} could not be written: {e.Message}");
            }
        }
    }
}
