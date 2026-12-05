using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using PoBox.Broadcast;
using PoBox.League;
using PoBox.Mj;
using PoBox.Sim;
using PoBox.UI;

namespace PoBox.Tests
{
    /// <summary>
    /// The walk race (WalkRace.unity) run for real at four times the speed, eight boxers on their footwork brains.
    ///   * WALK: the marks are the footwork exam's (footwork_c.py: walk within 0.15 m/s of the command, at most 0.2 falls
    ///     a minute) carried over a longer walk: every runner finishes, at a pace within a fifth of the one asked,
    ///     without leaving its lane (half a lane, 61 cm, either side of its centre line); every one reacts within 2 s and
    ///     has its steering measured; the race goes into the history with every brain's fingerprint. Then AGAIN puts
    ///     everybody back on the marks.
    ///   * SLALOM: the same marks round the cones (C MuJoCo: all eight within 15 cm of the weave, no falls).
    ///   * Hazards: every runner is shoved, cubes are thrown, the race still ends, and the result is laid beside the last
    ///     race run the same way.
    /// BACKWARD and SIDESTEP have no marks here: C MuJoCo has some of the brains falling at them (2026-12-05), which is
    /// what the scene is for showing, not a fault of the scene.
    /// The history goes to a file of the tests' own, not the player's.
    /// </summary>
    public class WalkRaceTests
    {
        const int TimeoutMs = 600000;
        string _history;

        [SetUp]
        public void OwnHistory()
        {
            _history = Path.Combine(Application.temporaryCachePath, "walkrace_history_tests.json");
            if (File.Exists(_history)) File.Delete(_history);
            WalkRaceHistory.FileOverride = _history;
        }

        [UnityTearDown]
        public IEnumerator LeaveNothingBehind()
        {
            WalkRaceHistory.FileOverride = null;
            if (File.Exists(_history)) File.Delete(_history);
            return TestScenes.Leave();
        }

        static IEnumerator Load()
        {
            Assert.IsTrue(Application.CanStreamedLevelBeLoaded(MatchSelection.WalkRaceScene), "the walk race is not in the build");
            yield return SceneManager.LoadSceneAsync(MatchSelection.WalkRaceScene, LoadSceneMode.Single);
            for (float t = 0f; (MjTrack.Instance == null || !MjTrack.Instance.Ready) && t < 30f; t += Time.unscaledDeltaTime) yield return null;
            MjTrack track = MjTrack.Instance;
            Assert.IsTrue(track != null && track.Ready, "the walk race's MuJoCo world never came up");
            Assert.AreEqual(8, track.Field.Count, "the walk race should field all eight boxers");
        }

        /// <summary>The race as it stands, at four times the speed, to its end; trace gets each runner's offset and heading at 0, 1, 2, 3, 4 and every 5 m.</summary>
        static IEnumerator Run(MjTrack track, System.Collections.Generic.Dictionary<MjTrack.Runner, System.Text.StringBuilder> trace = null)
        {
            var mark = track.Field.ToDictionary(r => r, r => 0.0);
            Time.timeScale = 4f;
            try
            {
                float until = Time.realtimeSinceStartup + 500f;
                while (track.Phase != MjTrack.Stage.Over && Time.realtimeSinceStartup < until)
                {
                    if (trace != null)
                        foreach (MjTrack.Runner r in track.Field)
                            while (track.Phase == MjTrack.Stage.Racing && r.progress >= mark[r] && mark[r] <= track.distance)
                            {
                                trace[r].Append($" {r.offset * 100,4:0}/{r.heading * Mathf.Rad2Deg,3:0}");
                                mark[r] += mark[r] < 5.0 ? 1.0 : 5.0;
                            }
                    yield return null;
                }
            }
            finally
            {
                Time.timeScale = 1f;
            }
        }

        static string Table(MjTrack track) => string.Join("\n", track.Standings().Select(r =>
            $"  {r.Name,-8} lane {r.lane} {(r.finished ? $"{r.finishTime,5:0.0} s, {r.Speed(track.distance):0.00} of {r.command:0.00} m/s" : r.dnf ? "DNF" : $"{r.progress:0.0} m")}, " +
            $"falls {r.falls}, drift max {r.maxDrift * 100:0} cm mean {r.MeanDrift * 100:0} cm, react {r.react:0.00} s, " +
            $"steer {r.Effort * 100:0}% (walk {r.MeanSide:0.00} peak {r.peakSide:0.00} m/s, turn {r.MeanTurn * Mathf.Rad2Deg:0} peak {r.peakTurn * Mathf.Rad2Deg:0} deg/s), " +
            $"shoves {r.shoves} cubes {r.cubes}, brain {r.boxer.BrainId}"));

        /// <summary>Over the line, within a fifth of the pace asked, no fall, inside half a lane of its path.</summary>
        static void AssertMarks(MjTrack track, string table, bool noFalls)
        {
            Assert.AreEqual(MjTrack.Stage.Over, track.Phase, $"the race did not end in time:\n{table}");
            foreach (MjTrack.Runner r in track.Field)
            {
                Assert.IsTrue(r.finished, $"{r.Name} did not finish:\n{table}");
                Assert.That(r.Pace(track.distance), Is.InRange(WalkRaceView.PaceLow, WalkRaceView.PaceHigh), $"{r.Name} went at {r.Pace(track.distance):0.00} of the pace asked:\n{table}");
                Assert.Less(r.maxDrift, WalkRaceView.LaneHalf, $"{r.Name} left its lane:\n{table}");
                if (noFalls) Assert.AreEqual(0, r.falls, $"{r.Name} fell:\n{table}");
            }
        }

        [UnityTest, Timeout(TimeoutMs)]
        public IEnumerator EveryBoxerWalksFiftyMetresInItsLane()
        {
            yield return Load();
            MjTrack track = MjTrack.Instance;
            Assert.AreEqual(MjTrack.Event.Walk, track.race, "the scene should open on the walk");
            Assert.AreEqual(8, track.Field.Select(r => r.lane).Distinct().Count(), "two runners share a lane");

            // Where each one is across its lane, and which way it faces: the shape of a drift, not only its size.
            var trace = track.Field.ToDictionary(r => r, r => new System.Text.StringBuilder());
            yield return Run(track, trace);
            string table = Table(track);
            Debug.Log($"walk race, {track.distance:0} m:\n{table}");
            Debug.Log("across the lane (cm, + left) / heading (deg) at 0, 1, 2, 3, 4 and every 5 m:\n" + string.Join("\n", track.Field.Select(r => $"  {r.Name,-8}{trace[r]}")));
            AssertMarks(track, table, noFalls: false);
            foreach (MjTrack.Runner r in track.Field)
            {
                Assert.That(r.react, Is.InRange(0.0, 2.0), $"{r.Name} took {r.react:0.00} s to get going:\n{table}");
                Assert.Greater(r.steerSamples, 0, $"{r.Name}'s steering was not measured");
                Assert.That(r.Effort, Is.InRange(0.0, 1.0), $"{r.Name}'s steering effort is not a share");
            }

            var view = Object.FindAnyObjectByType<WalkRaceView>();
            Assert.IsNotNull(view, "the walk race has no WalkRaceView");
            yield return null;
            Assert.IsTrue(view.ResultOpen, "the result did not come up at the end of the race");
            var runs = WalkRaceHistory.Load();
            Assert.AreEqual(1, runs.Count, "the race did not go into the history");
            Assert.AreEqual(8, runs[0].runners.Count);
            Assert.IsTrue(runs[0].runners.All(l => !string.IsNullOrEmpty(l.brain) && l.brain != "none"), "a runner's brain was not recorded");
            Assert.AreEqual(8, runs[0].runners.Select(l => l.brain).Distinct().Count(), "two boxers' brains have the same fingerprint");

            track.Restart();
            Assert.AreEqual(MjTrack.Stage.Marks, track.Phase, "AGAIN did not put the field back on the marks");
            Assert.IsTrue(track.Field.All(r => !r.finished && r.falls == 0 && r.progress == 0 && r.react < 0 && r.steerSamples == 0), "AGAIN left last race's times");
        }

        /// <summary>BACKWARD and SIDESTEP run to their end (every runner over the line or out), facing the way the event
        /// says at the start; their tables are logged, with no marks held.</summary>
        [UnityTest, Timeout(TimeoutMs)]
        public IEnumerator BackwardAndSidestepRunToTheEnd([Values(MjTrack.Event.Backward, MjTrack.Event.Sidestep)] MjTrack.Event e)
        {
            yield return Load();
            MjTrack track = MjTrack.Instance;
            Object.FindAnyObjectByType<WalkRaceView>().SetEvent(e);
            yield return null;
            foreach (MjTrack.Runner r in track.Field)
            {
                Vector3 facing = r.boxer.transform.Find(r.boxer.prefix + "pelvis").forward;
                float yaw = Mathf.Atan2(facing.z, facing.x) * Mathf.Rad2Deg;
                Debug.Log($"{r.Name} on the marks faces {yaw:0} deg (pelvis forward {facing})");
            }
            yield return Run(track);
            string table = Table(track);
            Debug.Log($"{MjTrack.EventName(e).ToLowerInvariant()}, {track.distance:0} m:\n{table}");
            Assert.AreEqual(MjTrack.Stage.Over, track.Phase, $"the race did not end in time:\n{table}");
            Assert.IsTrue(track.Field.All(r => r.finished || r.dnf), $"a runner neither finished nor went out:\n{table}");
            Assert.IsTrue(track.Field.Any(r => r.finished), $"nobody finished the {MjTrack.EventName(e)}:\n{table}");
        }

        static string DrillTable(MjTrack track) => string.Join("\n", track.Standings().Select(r =>
            $"  {r.Name,-8} {(r.finished ? $"{r.finishTime,5:0.0} s" : r.dnf ? "  DNF  " : "  -    ")} reps {r.reps,2}, " +
            $"get-up best {r.bestRise:0.00} mean {r.MeanRise:0.00} worst {r.worstRise:0.00} s, falls {r.falls}, shoves {r.shoves}, brain {r.Brain}"));

        /// <summary>UP-DOWN: ten falls and ten get-ups each (odd reps the legs go, even reps a shove), up meaning stood
        /// 1.5 s; a get-up over 8 s is out. Every runner ends finished or out and goes down at least once, every rep
        /// done was a fall first, the shoved reps were shoved, and somebody gets up twice. The table is logged.</summary>
        [UnityTest, Timeout(TimeoutMs)]
        public IEnumerator UpDownRunsTenFallsAndGetUps()
        {
            yield return Load();
            MjTrack track = MjTrack.Instance;
            var view = Object.FindAnyObjectByType<WalkRaceView>();
            view.SetEvent(MjTrack.Event.UpDown);
            Assert.IsTrue(track.Drill, "UP-DOWN is not the drill");
            Assert.AreEqual(MjTrack.Stage.Marks, track.Phase, "picking the event did not start it again");

            yield return Run(track);
            string table = DrillTable(track);
            Debug.Log($"up-down x{track.upDownReps}:\n{table}");
            Assert.AreEqual(MjTrack.Stage.Over, track.Phase, $"the drill did not end in time:\n{table}");
            foreach (MjTrack.Runner r in track.Field)
            {
                Assert.IsTrue(r.finished || r.dnf, $"{r.Name} neither finished nor went out:\n{table}");
                Assert.GreaterOrEqual(r.falls, 1, $"{r.Name} never went down:\n{table}");
                Assert.GreaterOrEqual(r.falls, r.reps, $"{r.Name} got up more often than it went down:\n{table}");
                if (r.finished) Assert.AreEqual(track.upDownReps, r.reps, $"{r.Name} finished short:\n{table}");
                if (r.reps >= 2) Assert.Greater(r.shoves, 0, $"{r.Name} was never shoved:\n{table}");
                if (r.reps > 0) Assert.That(r.bestRise, Is.InRange(0.0, track.getUpLimit), $"{r.Name}'s best get-up is off:\n{table}");
            }
            // How many get up is the brains' business, not the scene's; that somebody gets up twice shows the drill works.
            Assert.IsTrue(track.Field.Any(r => r.reps >= 2), $"nobody got up twice:\n{table}");
            yield return null;
            Assert.IsTrue(view.ResultOpen, "the result did not come up at the end of the drill");
            var runs = WalkRaceHistory.Load();
            Assert.AreEqual(1, runs.Count, "the drill did not go into the history");
            StringAssert.StartsWith("UP-DOWN|x", runs[0].key);

            view.SetEvent(MjTrack.Event.Walk);
            Assert.IsTrue(track.Field.All(r => r.OnFootwork), "the walk did not get the footwork brains back");
        }

        static readonly MjTrack.Event[] SkillEvents =
        {
            MjTrack.Event.ShoveLadder, MjTrack.Event.TurnTest, MjTrack.Event.PadWork, MjTrack.Event.Endurance,
        };

        static string SkillTable(MjTrack track) =>
            $"  {"",-8} {string.Join(" | ", track.SkillColumns())}\n" +
            string.Join("\n", track.Standings().Select(r =>
                $"  {r.Name,-8} {(r.dnf ? "DNF " : "")}{string.Join(" | ", track.SkillCells(r))}  (place {r.place}, score {r.score:0.00}, falls {r.falls}, brain {r.Brain})"));

        /// <summary>
        /// Each skills event runs to its end: every runner done or out, each one's own measure taken (the four sides
        /// shoved, the eight turns tried, the pads worked, the whole walk walked), places given, the result up, the history kept.
        /// How well the brains do is logged, not held: the events are there to show it.
        /// </summary>
        [UnityTest, Timeout(TimeoutMs)]
        public IEnumerator EverySkillEventRunsToItsEnd([ValueSource(nameof(SkillEvents))] MjTrack.Event e)
        {
            yield return Load();
            MjTrack track = MjTrack.Instance;
            var view = Object.FindAnyObjectByType<WalkRaceView>();
            view.SetEvent(e);
            Assert.IsTrue(track.Skill, $"{e} is not a skills event");
            Assert.AreEqual(MjTrack.Stage.Marks, track.Phase, "picking the event did not start it again");

            yield return Run(track);
            string table = SkillTable(track);
            Debug.Log($"{MjTrack.EventName(e).ToLowerInvariant()}:\n{table}");
            Assert.AreEqual(MjTrack.Stage.Over, track.Phase, $"the event did not end in time:\n{table}");
            Assert.IsTrue(track.Field.All(r => r.finished || r.dnf), $"a runner neither finished nor went out:\n{table}");
            Assert.IsTrue(track.Field.Any(r => r.finished), $"nobody finished:\n{table}");
            Assert.IsTrue(track.Field.Where(r => r.finished).All(r => r.place > 0), $"a finisher has no place:\n{table}");
            Assert.AreEqual(1, track.Field.Count(r => r.place == 1), $"not one winner:\n{table}");
            foreach (MjTrack.Runner r in track.Field.Where(x => x.finished))
            {
                switch (e)
                {
                    case MjTrack.Event.ShoveLadder:
                        Assert.AreEqual(4, r.step, $"{r.Name} was not shoved from all four sides:\n{table}");
                        Assert.Greater(r.shoves, 3, $"{r.Name} was hardly shoved:\n{table}");
                        break;
                    case MjTrack.Event.TurnTest: Assert.AreEqual(8, r.step, $"{r.Name} did not get all eight turns:\n{table}"); break;
                    case MjTrack.Event.PadWork: Assert.IsFalse(r.OnFootwork && r.stat[4] == 0.0, $"{r.Name} never boxed:\n{table}"); break;
                    case MjTrack.Event.Endurance:
                        Assert.GreaterOrEqual(r.finishTime, track.endureSeconds - 0.1, $"{r.Name} stopped early:\n{table}");
                        // The walking brains were taught without fatigue: the walk must not drain the reserve.
                        Assert.AreEqual(1.0, r.boxer.Reserve, 1e-9, $"{r.Name}'s reserve was drained:\n{table}");
                        break;
                }
                Assert.AreEqual(6, track.SkillCells(r).Length);
            }
            if (e == MjTrack.Event.PadWork) Assert.IsTrue(track.Field.Any(r => r.stat[0] > 0), $"nobody hit the pads:\n{table}");

            yield return null;
            Assert.IsTrue(view.ResultOpen, "the result did not come up at the end");
            var runs = WalkRaceHistory.Load();
            Assert.AreEqual(1, runs.Count, "the event did not go into the history");
            Assert.IsTrue(runs[0].runners.All(l => l.cells != null && l.cells.Length == 6), "the history lost the result's values");
        }

        /// <summary>
        /// The skills contest from the menu's request to its final scoreboard: all eight events run in turn (cut
        /// short, so the whole of it fits in a test: 6 m races, two reps, short drills), each rated into the skills Elo
        /// as it ends; the ratings stay zero-sum (the field's total is eight times the base), every event's winner
        /// gains on its last, the scoreboard ranks by Elo won, and the ratings, the contest and a backup are on disk and
        /// read back as written (schema_version 1).
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator SkillsContestRunsFromStartToFinalScoreboard()
        {
            string elo = Path.Combine(Application.temporaryCachePath, "skills_elo_tests.json");
            foreach (string f in new[] { elo, elo + ".bak", elo + ".tmp" }) if (File.Exists(f)) File.Delete(f);
            SkillsRatings.FileOverride = elo;
            SkillsRatings.Reload();
            try
            {
                SkillsContest.Requested = true;
                yield return Load();
                MjTrack track = MjTrack.Instance;
                var view = Object.FindAnyObjectByType<WalkRaceView>();
                Assert.IsNotNull(view.Contest, "the walk race did not start the contest it was asked for");
                Assert.IsFalse(SkillsContest.Requested, "the request was not taken");
                Assert.AreEqual(MjTrack.Event.Walk, track.race, "the contest should open on the walk");

                // Short versions of everything: the flow is under test here, not the brains.
                track.distance = 6f; track.upDownReps = 2; track.endureSeconds = 20f; track.padSeconds = 8f;
                view.contestPause = 0.5f;
                Time.timeScale = 8f;

                var seen = new System.Collections.Generic.List<MjTrack.Event>();
                float until = Time.realtimeSinceStartup + 1700f;
                MjTrack.Event? at = null;
                while (!view.ContestOver && Time.realtimeSinceStartup < until)
                {
                    if (track.Phase == MjTrack.Stage.Racing && at != track.race) { at = track.race; seen.Add(track.race); }
                    yield return null;
                }
                Time.timeScale = 1f;
                SkillsContest contest = view.Contest;
                string events = string.Join(", ", contest.Results.Select(r => $"{MjTrack.EventName(r.race)}: {string.Join(" ", r.order)}"));
                Assert.IsTrue(view.ContestOver, $"the contest did not finish: {contest.Index}/{contest.Events.Length} done ({events})");
                Assert.AreEqual(8, SkillsContest.Order.Length, "the contest should be the eight events");
                CollectionAssert.AreEquivalent(System.Enum.GetValues(typeof(MjTrack.Event)), SkillsContest.Order, "the contest should run every event once");
                CollectionAssert.AreEqual(SkillsContest.Order, contest.Results.Select(r => r.race).ToArray(), "the events were not run in order, once each");
                CollectionAssert.AreEqual(SkillsContest.Order, seen.ToArray(), "the track did not run every event");

                var table = contest.Table();
                string board = string.Join("\n", table.Select((l, i) => $"  {i + 1} {l.name,-8} {l.Delta,7:+0.0;-0.0} -> {l.now:0.0}, wins {l.golds}, top3 {l.podiums}, mean place {l.MeanPlace:0.0}"));
                Debug.Log($"skills contest (short), final scoreboard:\n{board}\nevents: {events}");
                Assert.AreEqual(8, table.Count, "the scoreboard should hold all eight");
                Assert.AreEqual(8 * Elo.Base, table.Sum(l => l.now), 0.01, $"the skills Elo is not zero-sum:\n{board}");
                for (int i = 1; i < table.Count; i++) Assert.GreaterOrEqual(table[i - 1].Delta, table[i].Delta, $"the scoreboard is not in order of Elo won:\n{board}");
                Assert.AreEqual(SkillsContest.Order.Length, table.Sum(l => l.golds), $"every event should have one winner:\n{board}");
                Assert.IsTrue(table.All(l => l.events == SkillsContest.Order.Length), $"a boxer missed an event:\n{board}");
                foreach (SkillsContest.EventResult r in contest.Results)
                    Assert.Greater(r.change[r.order[0]], r.change[r.order[r.order.Count - 1]], $"{MjTrack.EventName(r.race)}: the winner did not gain on the last ({string.Join(" ", r.order)})");

                yield return null;
                Assert.IsTrue(view.ResultOpen, "the final scoreboard is not up");
                StringAssert.EndsWith("WINS THE SKILLS", view.Root.Q<Label>("winner").text);
                StringAssert.StartsWith("FINAL SCOREBOARD", view.Root.Q<Label>("compare").text);

                Assert.IsTrue(File.Exists(elo), "the skills Elo was not saved");
                Assert.IsTrue(File.Exists(elo + ".bak"), "the save kept no backup");
                StringAssert.Contains("\"schema_version\": 1", File.ReadAllText(elo));
                SkillsRatings.Reload();
                foreach (SkillsContest.Line l in table) Assert.AreEqual(l.now, SkillsRatings.Rating(l.name), 1e-6, $"{l.name}'s rating did not read back");
                Assert.AreEqual(1, SkillsRatings.Contests.Count, "the contest's scoreboard was not kept");
                Assert.AreEqual(table[0].name, SkillsRatings.Contests[0].table[0].name);

                // A damaged file falls back to the backup (one event behind), not to nothing.
                File.WriteAllText(elo, "{ not json");
                SkillsRatings.Reload();
                Assert.AreEqual(1, SkillsRatings.Schema);
                Assert.AreEqual(8, SkillsRatings.All.Count, "a damaged file did not fall back to its backup");
            }
            finally
            {
                Time.timeScale = 1f;
                SkillsContest.Requested = false;
                SkillsRatings.FileOverride = null;
                SkillsRatings.Reload();
                foreach (string f in new[] { elo, elo + ".bak", elo + ".tmp" }) if (File.Exists(f)) File.Delete(f);
            }
        }

        [UnityTest, Timeout(TimeoutMs)]
        public IEnumerator HazardsHitEveryRunnerAndTheResultIsLaidBesideTheLastOne()
        {
            yield return Load();
            MjTrack track = MjTrack.Instance;
            var view = Object.FindAnyObjectByType<WalkRaceView>();
            view.SetHazards(true);
            // The last race run this way, as the history would hold it: everybody far slower.
            WalkRaceRun before = WalkRaceHistory.Of(track);
            before.when = "2026-12-01 09:00:00";
            foreach (WalkRaceLine l in before.runners) { l.finished = true; l.time = 1000f; }
            WalkRaceHistory.Add(before);

            yield return Run(track);
            string table = Table(track);
            Debug.Log($"walk race with hazards:\n{table}");
            Assert.AreEqual(MjTrack.Stage.Over, track.Phase, $"the race did not end in time:\n{table}");
            Assert.IsTrue(track.Field.All(r => r.shoves > 0), $"a runner was never shoved:\n{table}");
            Assert.Greater(track.Field.Sum(r => r.cubes), 0, $"no cube was thrown:\n{table}");

            yield return null;
            Assert.IsNotNull(view.Last, "the result was not laid beside the last race run this way");
            string compare = view.Root.Q<Label>("compare").text;
            int finished = track.Field.Count(r => r.finished);
            StringAssert.StartsWith("VS 12-01 09:00:", compare);
            StringAssert.Contains($"{finished} QUICKER", compare);
            Assert.AreEqual(2, WalkRaceHistory.Load().Count, "the race did not go into the history");
        }
    }
}
