using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PoBox.Sim;
using UnityEngine;
using UnityEngine.TestTools;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The match lifecycle hooks (owner's spec 2026-12-02, item 3): numbered matches, plain data, and a listener that
    /// throws costing nobody else their call. The rules raise them (Bout, FreeForAll; the play-mode tests run those).
    /// </summary>
    public class MatchLifecycleTests
    {
        [SetUp, TearDown]
        public void Clear() => MatchLifecycle.Reset();

        [Test]
        public void MatchesAreNumberedAndCarryTheirField()
        {
            var seen = new List<MatchStart>();
            MatchLifecycle.OnMatchStart += seen.Add;
            int a = MatchLifecycle.Start("bout", new[] { "MATT", "KIM" }, 3, 42);
            int b = MatchLifecycle.Start("ffa", new[] { "MATT", "KIM", "NICK" }, 2, 7);
            Assert.AreEqual(1, a);
            Assert.AreEqual(2, b);
            Assert.AreEqual(2, MatchLifecycle.LastId);
            Assert.AreEqual(2, seen.Count);
            CollectionAssert.AreEqual(new[] { "MATT", "KIM" }, seen[0].entrants);
            Assert.AreEqual("ffa", seen[1].kind);
            Assert.AreEqual(2, seen[1].rounds);
            Assert.AreEqual(7, seen[1].seed);
        }

        [Test]
        public void EveryHookReachesEveryListenerInOrder()
        {
            var log = new List<string>();
            MatchLifecycle.OnMatchStart += e => log.Add("start " + e.id);
            MatchLifecycle.OnRoundEnd += e => log.Add($"round {e.round}{(e.last ? " last" : "")}");
            MatchLifecycle.OnMatchComplete += e => log.Add($"done {e.winner}{(e.Draw ? "draw" : "")}");
            MatchLifecycle.OnMatchComplete += e => log.Add("second listener");
            int id = MatchLifecycle.Start("bout", new[] { "A", "B" }, 2, 0);
            MatchLifecycle.RoundEnded(new RoundEnd { id = id, round = 1 });
            MatchLifecycle.RoundEnded(new RoundEnd { id = id, round = 2, last = true });
            MatchLifecycle.Completed(new MatchComplete { id = id });
            CollectionAssert.AreEqual(new[] { "start 1", "round 1", "round 2 last", "done draw", "second listener" }, log);
        }

        [Test]
        public void AListenerThatThrowsDoesNotStopTheOthers()
        {
            int reached = 0;
            MatchLifecycle.OnMatchComplete += _ => throw new InvalidOperationException("a broken listener");
            MatchLifecycle.OnMatchComplete += _ => reached++;
            LogAssert.Expect(LogType.Exception, new Regex("a broken listener"));
            Assert.DoesNotThrow(() => MatchLifecycle.Completed(new MatchComplete { winner = "A" }));
            Assert.AreEqual(1, reached);
        }

        [Test]
        public void ResetForgetsListenersAndNumbering()
        {
            int calls = 0;
            MatchLifecycle.OnMatchStart += _ => calls++;
            MatchLifecycle.Start("bout", null, 3, 0);
            MatchLifecycle.Reset();
            Assert.AreEqual(0, MatchLifecycle.LastId);
            Assert.AreEqual(1, MatchLifecycle.Start("bout", null, 3, 0), "numbering starts again");
            Assert.AreEqual(1, calls, "the old listener was dropped");
        }

        [Test]
        public void TheHooksCarryNoSceneObject()
        {
            // Plain data only: a bracket, a save or a headless run can follow matches with no scene loaded.
            foreach (Type t in new[] { typeof(MatchStart), typeof(RoundEnd), typeof(MatchComplete) })
                foreach (var f in t.GetFields())
                    Assert.IsFalse(typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType), $"{t.Name}.{f.Name} is a scene object");
        }
    }
}
