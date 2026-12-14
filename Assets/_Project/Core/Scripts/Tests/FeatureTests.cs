using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PoBox.League;

namespace PoBox.Tests
{
    /// <summary>
    /// The pieces of the 2026-10-30 features that are plain logic: the leaderboard's row as the Azure Table takes it and
    /// the addresses it will post to, and the ladder's win and loss streaks. Nothing here touches the device's saved
    /// ladder or the network.
    /// </summary>
    public class FeatureTests
    {
        /// <summary>An empty scene after every test, so nothing of this one is in the next fixture's way (TestScenes).</summary>
        [UnityEngine.TestTools.UnityTearDown]
        public System.Collections.IEnumerator LeaveNothingBehind() => TestScenes.Leave();

        [Test]
        public void StreaksCountRunsAndADrawOrALossEndsThem()
        {
            var a = new LeagueTable.Row { name = "A" };
            var b = new LeagueTable.Row { name = "B" };
            LeagueTable.Streak(a, b);
            LeagueTable.Streak(a, b);
            LeagueTable.Streak(a, b);
            Assert.AreEqual(3, a.streak);
            Assert.AreEqual(-3, b.streak);
            Assert.AreEqual("W3", LeagueTable.StreakText(a.streak));
            Assert.AreEqual("L3", LeagueTable.StreakText(b.streak));
            LeagueTable.Streak(b, a);
            Assert.AreEqual(1, b.streak);
            Assert.AreEqual(-1, a.streak);
            Assert.AreEqual("", LeagueTable.StreakText(1), "one in a row is not a streak");
        }
    }
}
