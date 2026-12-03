using System.Collections.Generic;
using NUnit.Framework;
using PoBox.Sim;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The speed controller's table and the match's own randomness (owner's spec 2026-12-02, item 2). That a match plays
    /// out the same at every speed is the play-mode test's (Tests/SpeedDeterminismTests.cs).
    /// </summary>
    public class SpeedControlTests
    {
        [Test]
        public void TheSpeedsAreHalfToFourAndHeadless()
        {
            Assert.AreEqual(0.5f, SpeedControl.Scale(SimSpeed.Half));
            Assert.AreEqual(1f, SpeedControl.Scale(SimSpeed.Normal));
            Assert.AreEqual(2f, SpeedControl.Scale(SimSpeed.Double));
            Assert.AreEqual(4f, SpeedControl.Scale(SimSpeed.Quad));
            Assert.Greater(SpeedControl.Scale(SimSpeed.Headless), 4f);
        }

        [Test]
        public void AScaleGoesToTheNearestSpeed()
        {
            Assert.AreEqual(SimSpeed.Half, SpeedControl.Nearest(0.5f));
            Assert.AreEqual(SimSpeed.Half, SpeedControl.Nearest(0.1f));
            Assert.AreEqual(SimSpeed.Normal, SpeedControl.Nearest(1.2f));
            Assert.AreEqual(SimSpeed.Normal, SpeedControl.Nearest(1.41421356f), "half way (on a log scale) goes to the slower");
            Assert.AreEqual(SimSpeed.Double, SpeedControl.Nearest(2.5f));
            Assert.AreEqual(SimSpeed.Quad, SpeedControl.Nearest(4f));
            Assert.AreEqual(SimSpeed.Headless, SpeedControl.Nearest(100f));
        }

        [Test]
        public void TheCommandLineNamesEverySpeed()
        {
            var want = new Dictionary<string, SimSpeed>
            {
                { "half", SimSpeed.Half }, { "0.5x", SimSpeed.Half }, { "1", SimSpeed.Normal }, { "NORMAL", SimSpeed.Normal },
                { "2x", SimSpeed.Double }, { "quad", SimSpeed.Quad }, { "4", SimSpeed.Quad }, { " headless ", SimSpeed.Headless },
            };
            foreach (var kv in want)
            {
                Assert.IsTrue(SpeedControl.TryParse(kv.Key, out SimSpeed s), kv.Key);
                Assert.AreEqual(kv.Value, s, kv.Key);
            }
            Assert.IsFalse(SpeedControl.TryParse("3x", out _));
            Assert.IsFalse(SpeedControl.TryParse("", out _));
        }

        [Test]
        public void TheSameSeedDrawsTheSame()
        {
            var a = new List<double>();
            SimRandom.Reset(1234);
            for (int i = 0; i < 100; i++) a.Add(SimRandom.Value());
            SimRandom.Reset(1234);
            for (int i = 0; i < 100; i++) Assert.AreEqual(a[i], SimRandom.Value());
            SimRandom.Reset(1235);
            Assert.AreNotEqual(a[0], SimRandom.Value());
        }

        [Test]
        public void TheDrawsStayInRange()
        {
            SimRandom.Reset(9);
            var seen = new HashSet<int>();
            for (int i = 0; i < 10000; i++)
            {
                double v = SimRandom.Value();
                Assert.IsTrue(v >= 0.0 && v < 1.0);
                float f = SimRandom.Range(1.5f, 3f);
                Assert.IsTrue(f >= 1.5f && f <= 3f);
                int k = SimRandom.Range(0, 5);
                Assert.IsTrue(k >= 0 && k < 5);
                seen.Add(k);
            }
            Assert.AreEqual(5, seen.Count, "every value turns up");
            Assert.AreEqual(3, SimRandom.Range(3, 3), "an empty range gives its low end");
        }

        [Test]
        public void ASeedIsDerivedTheSameEveryTime()
        {
            // Pinned: a change here changes every seeded match that was ever recorded.
            Assert.AreEqual(SimRandom.Derive(7, 1), SimRandom.Derive(7, 1));
            Assert.AreNotEqual(SimRandom.Derive(7, 1), SimRandom.Derive(7, 2));
            Assert.AreNotEqual(SimRandom.Derive(7, 1), SimRandom.Derive(8, 1));
            Assert.GreaterOrEqual(SimRandom.Derive(ulong.MaxValue, ulong.MaxValue), 0);
        }
    }
}
