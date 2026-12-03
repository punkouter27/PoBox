using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PoBox.League;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The bracket scheduler (owner's spec 2026-12-02, item 1): single and double elimination and free-for-all heats
    /// for any field, byes to the top seeds, and the same bracket and the same order of matches every time for the
    /// same entrants and seed. Brackets are played out with the better seed winning, or by a fixed rule.
    /// </summary>
    public class BracketTests
    {
        static List<(string, float)> Field(int n)
        {
            var f = new List<(string, float)>();
            for (int i = 1; i <= n; i++) f.Add(("B" + i.ToString("00"), 2000f - 10f * i));   // B01 best
            return f;
        }

        static int SeedOf(Bracket b, string id) => b.entrants.First(e => e.id == id).seed;

        /// <summary>Plays every match: one on one the better seed wins (or <paramref name="upset"/> picks), a heat by seed.</summary>
        static List<int> PlayOut(Bracket b, Func<BracketMatch, string> upset = null)
        {
            var order = new List<int>();
            for (int guard = 0; guard < 1000 && !b.Done; guard++)
            {
                BracketMatch m = b.Next();
                Assert.IsNotNull(m, "no match to fight, and no champion");
                order.Add(m.id);
                if (m.stage == "H") b.ReportPlacings(m.id, m.slots.OrderBy(s => SeedOf(b, s)).ToList());
                else
                {
                    string w = upset?.Invoke(m);
                    b.Report(m.id, w ?? (SeedOf(b, m.slots[0]) < SeedOf(b, m.slots[1]) ? m.slots[0] : m.slots[1]));
                }
            }
            Assert.IsTrue(b.Done, "never finished");
            return order;
        }

        // ---- seeding ----------------------------------------------------------------------------------------------

        [Test]
        public void TheStandardOrderKeepsTheTopSeedsApart()
        {
            CollectionAssert.AreEqual(new[] { 1, 2 }, Bracket.StandardOrder(2));
            CollectionAssert.AreEqual(new[] { 1, 4, 2, 3 }, Bracket.StandardOrder(4));
            CollectionAssert.AreEqual(new[] { 1, 8, 4, 5, 2, 7, 3, 6 }, Bracket.StandardOrder(8), "the cup's own order (Career)");
            int[] o = Bracket.StandardOrder(64);
            for (int i = 0; i < 64; i += 2) Assert.AreEqual(65, o[i] + o[i + 1], "every first-round pair adds up to size + 1");
            Assert.Throws<ArgumentException>(() => Bracket.StandardOrder(6));
        }

        [Test]
        public void SeedingIsByRatingThenADeterministicTieBreak()
        {
            var field = new List<(string, float)> { ("ZED", 1200), ("AMY", 1300), ("BOB", 1200), ("CAT", 1200), ("DAN", 1100) };
            List<BracketEntrant> a = Bracket.Seed(field, 42), b = Bracket.Seed(field, 42);
            Assert.AreEqual("AMY", a[0].id);
            Assert.AreEqual("DAN", a[4].id);
            CollectionAssert.AreEqual(a.Select(e => e.id), b.Select(e => e.id), "the same seed breaks ties the same way");
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, a.Select(e => e.seed));
            // The order the field arrives in changes nothing.
            var reversed = new List<(string, float)>(field);
            reversed.Reverse();
            CollectionAssert.AreEqual(a.Select(e => e.id), Bracket.Seed(reversed, 42).Select(e => e.id));
            // Some seed breaks the three-way tie another way.
            bool differs = false;
            for (ulong s = 0; s < 50 && !differs; s++)
                differs = !Bracket.Seed(field, s).Select(e => e.id).SequenceEqual(a.Select(e => e.id));
            Assert.IsTrue(differs, "the tie-break never changes with the seed");
        }

        [Test]
        public void ABadFieldIsRefused()
        {
            Assert.Throws<ArgumentException>(() => Bracket.SingleElimination(Field(1)));
            Assert.Throws<ArgumentException>(() => Bracket.SingleElimination(new[] { ("A", 1f), ("A", 2f) }));
            Assert.Throws<ArgumentException>(() => Bracket.SingleElimination(new[] { ("A", 1f), ("", 2f) }));
            Assert.Throws<ArgumentException>(() => Bracket.SingleElimination(new[] { ("A", 1f), ("B", float.NaN) }));
            Assert.Throws<ArgumentException>(() => Bracket.FreeForAll(Field(4), 0, 1));
        }

        // ---- single elimination -------------------------------------------------------------------------------------

        [Test]
        public void EightMakeTheCupsBracket()
        {
            Bracket b = Bracket.SingleElimination(Field(8));
            Assert.AreEqual(7, b.matches.Count);
            CollectionAssert.AreEqual(new[] { "B01", "B08" }, b.matches[0].slots);
            CollectionAssert.AreEqual(new[] { "B04", "B05" }, b.matches[1].slots);
            CollectionAssert.AreEqual(new[] { "B02", "B07" }, b.matches[2].slots);
            CollectionAssert.AreEqual(new[] { "B03", "B06" }, b.matches[3].slots);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 7 }, PlayOut(b));
            Assert.AreEqual("B01", b.champion);
        }

        [TestCase(2, 1), TestCase(3, 2), TestCase(5, 4), TestCase(6, 5), TestCase(7, 6), TestCase(9, 8), TestCase(13, 12), TestCase(33, 32)]
        public void AnyFieldPlaysOutWithByesToTheTopSeeds(int n, int fought)
        {
            Bracket b = Bracket.SingleElimination(Field(n));
            int size = 1;
            while (size < n) size *= 2;
            Assert.AreEqual(size - 1, b.matches.Count);
            // The byes went to seeds 1 .. size - n, and are decided before anything is fought.
            var byes = b.matches.Where(m => m.walkover).Select(m => m.winner).ToList();
            CollectionAssert.AreEquivalent(Enumerable.Range(1, size - n).Select(s => "B" + s.ToString("00")), byes);
            Assert.IsFalse(b.matches.Any(m => m.slots.All(s => s == Bracket.Bye)), "two byes met");
            Assert.AreEqual(fought, PlayOut(b).Count, "a field of n fights n - 1 matches");
            Assert.AreEqual("B01", b.champion);
        }

        [Test]
        public void AReportIsChecked()
        {
            Bracket b = Bracket.SingleElimination(Field(4));
            Assert.Throws<ArgumentException>(() => b.Report(1, "B02"), "not in match 1");
            Assert.Throws<InvalidOperationException>(() => b.Report(3, "B01"), "the final waits on the semi-finals");
            Assert.Throws<ArgumentException>(() => b.Report(99, "B01"));
            b.Report(1, "B04");
            Assert.Throws<InvalidOperationException>(() => b.Report(1, "B01"), "decided already");
            Assert.AreEqual("B04", b.Find(3).slots[0], "the winner went on");
        }

        [Test]
        public void TheSameFieldAndSeedPlayOutTheSameWay()
        {
            var field = Field(11).Select(f => (f.Item1, 1200f)).ToList();   // all level: the seed decides everything
            string Run(ulong seed)
            {
                Bracket b = Bracket.DoubleElimination(field, seed);
                PlayOut(b);
                return string.Join(";", b.matches.Select(m => $"{m.id}:{string.Join(",", m.slots)}>{m.winner}"));
            }
            Assert.AreEqual(Run(9), Run(9));
            Assert.AreNotEqual(Run(9), Run(10));
            Assert.AreEqual(UnityEngine.JsonUtility.ToJson(Bracket.FreeForAll(field, 3)), UnityEngine.JsonUtility.ToJson(Bracket.FreeForAll(field, 3)));
        }

        // ---- double elimination -------------------------------------------------------------------------------------

        [TestCase(2), TestCase(3), TestCase(4), TestCase(5), TestCase(8), TestCase(12), TestCase(16), TestCase(32)]
        public void EveryoneButTheChampionLosesTwice(int n)
        {
            Bracket b = Bracket.DoubleElimination(Field(n));
            // An upset in every losers' match and the grand final, to reach the reset.
            PlayOut(b, m => m.stage == "L" || m.stage == "GF" ? (SeedOf(b, m.slots[0]) > SeedOf(b, m.slots[1]) ? m.slots[0] : m.slots[1]) : null);
            var losses = new Dictionary<string, int>();
            foreach (BracketMatch m in b.matches.Where(m => m.done && !m.walkover))
                losses[m.loser] = losses.TryGetValue(m.loser, out int l) ? l + 1 : 1;
            foreach (BracketEntrant e in b.entrants)
            {
                losses.TryGetValue(e.id, out int l);
                if (e.id == b.champion) Assert.LessOrEqual(l, 1, "the champion lost twice");
                else Assert.AreEqual(2, l, $"{e.id} lost {l} times");
            }
        }

        [Test]
        public void TheWinnersChampionWinningTheGrandFinalEndsIt()
        {
            Bracket b = Bracket.DoubleElimination(Field(8));
            PlayOut(b);
            Assert.AreEqual("B01", b.champion);
            Assert.IsFalse(b.matches.Any(m => m.stage == "GF2"), "no reset after the unbeaten one won");
            Assert.AreEqual(2 * 8 - 2, b.matches.Count(m => !m.walkover), "eight entrants, one grand final: 14 matches");
        }

        [Test]
        public void ALossInTheGrandFinalForcesAReset()
        {
            Bracket b = Bracket.DoubleElimination(Field(4));
            PlayOut(b, m => m.stage == "GF" ? m.slots[1] : null);
            BracketMatch reset = b.matches.Single(m => m.stage == "GF2");
            Assert.AreEqual("B01", reset.slots[0]);
            Assert.AreEqual(reset.winner, b.champion);

            Bracket noReset = Bracket.DoubleElimination(Field(4), 0, grandFinalReset: false);
            PlayOut(noReset, m => m.stage == "GF" ? m.slots[1] : null);
            Assert.IsFalse(noReset.matches.Any(m => m.stage == "GF2"));
            Assert.AreEqual(noReset.matches.Single(m => m.stage == "GF").slots[1], noReset.champion);
        }

        [Test]
        public void ADropDoesNotMeetItsLastOpponentAtOnce()
        {
            Bracket b = Bracket.DoubleElimination(Field(8));
            PlayOut(b);
            // Each losers' match in round 2 meets a winners' round-2 loser and a losers' round-1 winner who had not met.
            foreach (BracketMatch m in b.matches.Where(m => m.stage == "L" && m.round == 2))
            {
                bool met = b.matches.Any(x => x.stage == "W" && x.slots.Contains(m.slots[0]) && x.slots.Contains(m.slots[1]));
                Assert.IsFalse(met, $"{m.slots[0]} and {m.slots[1]} meet again at once");
            }
        }

        // ---- free-for-all -----------------------------------------------------------------------------------------

        [Test]
        public void EightOrFewerIsOneHeat()
        {
            Bracket b = Bracket.FreeForAll(Field(8));
            Assert.AreEqual(1, b.matches.Count);
            Assert.AreEqual(8, b.matches[0].slots.Count);
            PlayOut(b);
            Assert.AreEqual("B01", b.champion);
        }

        [TestCase(9, 2), TestCase(20, 2), TestCase(64, 2), TestCase(100, 3)]
        public void ABigFieldRunsHeatsToAFinalOfOne(int n, int rounds)
        {
            Bracket b = Bracket.FreeForAll(Field(n));
            // The first round seats everybody once, in heats of at most eight, as level as the snake makes them.
            var first = b.matches.Where(m => m.round == 1).ToList();
            CollectionAssert.AreEquivalent(Field(n).Select(f => f.Item1), first.SelectMany(m => m.slots));
            Assert.LessOrEqual(first.Max(m => m.slots.Count) - first.Min(m => m.slots.Count), 1);
            Assert.IsTrue(first.All(m => m.slots.Count <= 8));
            PlayOut(b);
            Assert.AreEqual(rounds, b.matches.Max(m => m.round));
            Assert.AreEqual(1, b.matches.Count(m => m.round == rounds), "the last round is one heat");
            Assert.AreEqual("B01", b.champion);
        }

        [Test]
        public void TheSnakeSpreadsTheSeeds()
        {
            Bracket b = Bracket.FreeForAll(Field(16));
            CollectionAssert.AreEqual(new[] { "B01", "B04", "B05", "B08", "B09", "B12", "B13", "B16" }, b.matches[0].slots);
            CollectionAssert.AreEqual(new[] { "B02", "B03", "B06", "B07", "B10", "B11", "B14", "B15" }, b.matches[1].slots);
        }

        [Test]
        public void APlacingIsChecked()
        {
            Bracket b = Bracket.FreeForAll(Field(3));
            Assert.Throws<ArgumentException>(() => b.ReportPlacings(1, new[] { "B01", "B02" }), "B03 not placed");
            Assert.Throws<ArgumentException>(() => b.ReportPlacings(1, new[] { "B01", "B01", "B02" }));
            Assert.Throws<InvalidOperationException>(() => b.Report(1, "B01"), "a heat takes placings");
            b.ReportPlacings(1, new[] { "B03", "B01", "B02" });
            Assert.AreEqual("B03", b.champion);
        }
    }
}
