using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PoBox.League;
using UnityEngine;
using UnityEngine.TestTools;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The ladder's arithmetic and its save (owner's spec 2026-12-02, items 4-6): Elo from 1200 with K 32, exact and
    /// zero-sum at its edges; league.json versioned, migrated from the 1000-based PlayerPrefs ladder by +200, written
    /// atomically with three backups, and read back from the newest good copy. Each test has its own scratch folder.
    /// </summary>
    public class LeagueStoreTests
    {
        string _dir;
        string _legacy;

        [SetUp]
        public void Scratch()
        {
            _dir = Path.Combine(Path.GetTempPath(), "pobox-league-tests-" + Guid.NewGuid().ToString("N"));
            _legacy = "";
            LeagueStore.Folder = _dir;
            LeagueStore.Legacy = () => _legacy;
        }

        [TearDown]
        public void PutBack()
        {
            LeagueStore.Folder = null;
            LeagueStore.Legacy = () => PlayerPrefs.GetString(LeagueStore.LegacyKey, "");
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        static LeagueTable.Row Row(string name, float elo, int wins = 0, int losses = 0) =>
            new LeagueTable.Row { name = name, elo = elo, wins = wins, losses = losses };

        static float EloOf(string name)
        {
            foreach (LeagueTable.Row r in LeagueStore.Data.rows) if (r.name == name) return r.elo;
            return float.NaN;
        }

        // ---- Elo ----------------------------------------------------------------------------------------------------

        [Test]
        public void TheBaseIs1200AndKIs32()
        {
            Assert.AreEqual(1200.0, Elo.Base);
            Assert.AreEqual(32.0, Elo.K);
            Assert.AreEqual(1200f, LeagueTable.Start);
        }

        [Test]
        public void EqualRatingsMoveByHalfOfK()
        {
            Assert.AreEqual(0.5, Elo.Expected(1200, 1200));
            Assert.AreEqual((1216.0, 1184.0), Elo.Rate(1200, 1200, 1.0));
            Assert.AreEqual((1184.0, 1216.0), Elo.Rate(1200, 1200, 0.0));
            Assert.AreEqual((1200.0, 1200.0), Elo.Rate(1200, 1200, 0.5), "a draw between equals moves nobody");
        }

        [Test]
        public void FourHundredPointsIsTenToOne()
        {
            Assert.AreEqual(10.0 / 11.0, Elo.Expected(1600, 1200), 1e-12);
            Assert.AreEqual(1.0 / 11.0, Elo.Expected(1200, 1600), 1e-12);
            // The favourite's win: 32 x (1 - 10/11) = 2.909...; rounded to three places.
            Assert.AreEqual(2.909, Elo.Change(1600, 1200, 1.0), 1e-9);
            Assert.AreEqual(-29.091, Elo.Change(1600, 1200, 0.0), 1e-9);
        }

        [Test]
        public void TheChangeIsZeroSumAndAlwaysTheSame()
        {
            var rng = new System.Random(7);
            for (int i = 0; i < 1000; i++)
            {
                double a = 600 + rng.NextDouble() * 1800, b = 600 + rng.NextDouble() * 1800;
                double s = rng.Next(3) * 0.5;
                (double na, double nb) = Elo.Rate(a, b, s);
                Assert.AreEqual(a + b, na + nb, 1e-9, "what one gains the other loses");
                Assert.AreEqual((na, nb), Elo.Rate(a, b, s), "the same result rates the same");
                // Either side's view: the same change, give or take the last rounded place.
                Assert.AreEqual(Elo.Change(a, b, s), -Elo.Change(b, a, 1.0 - s), 0.0011);
                Assert.LessOrEqual(Math.Abs(na - a), Elo.K);
            }
        }

        [Test]
        public void TheEdgesHold()
        {
            // A gap far past any real one: the expected score saturates, the change stays inside [0, K].
            Assert.AreEqual(0.0, Elo.Change(1e6, 0, 1.0), 0.0);
            Assert.AreEqual(-32.0, Elo.Change(1e6, 0, 0.0), 0.0);
            Assert.AreEqual(32.0, Elo.Change(0, 1e6, 1.0), 0.0);
            Assert.AreEqual(0.0, Elo.Change(1300, 1100, 1.0, 0.0), 0.0, "K 0 moves nobody");
            Assert.AreEqual(0.0, Elo.Change(-500, -500, 0.5), 0.0, "a rating below zero still rates");
        }

        [Test]
        public void ABadInputIsRefused()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(1200, 1200, 1.01));
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(1200, 1200, -0.01));
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(1200, 1200, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(double.NaN, 1200, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(1200, double.PositiveInfinity, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(1200, 1200, 1, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Elo.Change(1200, 1200, 1, double.NaN));
        }

        // ---- versions and migration --------------------------------------------------------------------------------

        [Test]
        public void AnEmptyProfileStartsANewLadder()
        {
            Assert.AreEqual(0, LeagueStore.Data.rows.Count);
            Assert.AreEqual("new", LeagueStore.Source);
            Assert.AreEqual(LeagueStore.Version, LeagueStore.Data.schema_version);
        }

        [Test]
        public void TheOldLadderMovesUpBy200AndKeepsEveryGap()
        {
            // As the game kept it in PlayerPrefs before 2026-12-02: no version, ratings from 1000.
            _legacy = "{\"rows\":[{\"name\":\"NICK\",\"elo\":1080.5,\"wins\":5,\"losses\":1,\"streak\":3}," +
                      "{\"name\":\"KIM\",\"elo\":1000,\"wins\":0,\"losses\":0},{\"name\":\"MATT\",\"elo\":919.5,\"losses\":5}]}";
            LeagueSave s = LeagueStore.Data;
            Assert.AreEqual("legacy", LeagueStore.Source);
            Assert.AreEqual(1, LeagueStore.LoadedVersion);
            Assert.AreEqual(2, s.schema_version);
            Assert.AreEqual(1280.5f, EloOf("NICK"));
            Assert.AreEqual(1200f, EloOf("KIM"), "a boxer on the old start is on the new one");
            Assert.AreEqual(1119.5f, EloOf("MATT"));
            Assert.AreEqual(5, s.rows[0].wins, "the records come across");
            Assert.AreEqual(3, s.rows[0].streak);
            Assert.AreEqual((float)Elo.Expected(1080.5, 919.5), (float)Elo.Expected(1280.5, 1119.5), 1e-7f, "every expected score is the same");

            // Saved, it is version 2 on disk, and the PlayerPrefs ladder is not read again.
            Assert.IsTrue(LeagueStore.Save());
            StringAssert.Contains("\"schema_version\": 2", File.ReadAllText(LeagueStore.FilePath));
            _legacy = "{\"rows\":[{\"name\":\"NICK\",\"elo\":1}]}";
            LeagueStore.Forget();
            Assert.AreEqual("file", LeagueStore.Source);
            Assert.AreEqual(1280.5f, EloOf("NICK"), "migrated once, not twice");
        }

        [Test]
        public void ACurrentFileIsReadAsItIs()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(LeagueStore.FilePath, "{\"schema_version\":2,\"rows\":[{\"name\":\"NICK\",\"elo\":1300}]}");
            Assert.AreEqual(1300f, EloOf("NICK"), "no +200 on a file already at version 2");
            Assert.AreEqual(2, LeagueStore.LoadedVersion);
        }

        [Test]
        public void AFileFromANewerGameIsNeverWrittenOver()
        {
            Directory.CreateDirectory(_dir);
            const string newer = "{\"schema_version\":9,\"rows\":[{\"name\":\"NICK\",\"elo\":1300}]}";
            File.WriteAllText(LeagueStore.FilePath, newer);
            Assert.AreEqual(1300f, EloOf("NICK"));
            Assert.IsTrue(LeagueStore.ReadOnly);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("newer game"));
            Assert.IsFalse(LeagueStore.Save());
            Assert.AreEqual(newer, File.ReadAllText(LeagueStore.FilePath));
        }

        [Test]
        public void AMigrationStepThatDoesNotExistIsAnError()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LeagueStore.Migrate(new LeagueSave(), LeagueStore.Version));
        }

        [Test]
        public void ALadderThatDoesNotCheckOutIsRefused()
        {
            Assert.IsNull(LeagueStore.Parse("", out _, out string why));
            Assert.AreEqual("empty", why);
            Assert.IsNull(LeagueStore.Parse("{not json", out _, out _));
            Assert.IsNull(LeagueStore.Parse("{\"schema_version\":2,\"rows\":[{\"name\":\"A\",\"elo\":1},{\"name\":\"A\",\"elo\":2}]}", out _, out why));
            StringAssert.Contains("twice", why);
            Assert.IsNull(LeagueStore.Parse("{\"schema_version\":2,\"rows\":[{\"name\":\"\",\"elo\":1}]}", out _, out _));
            Assert.IsNull(LeagueStore.Parse("{\"schema_version\":2,\"rows\":[{\"name\":\"A\",\"elo\":1,\"wins\":-1}]}", out _, out _));
        }

        // ---- atomic writes, backups, recovery ------------------------------------------------------------------------

        static void SaveWith(string name, float elo)
        {
            LeagueStore.Data.rows.Clear();
            LeagueStore.Data.rows.Add(Row(name, elo));
            Assert.IsTrue(LeagueStore.Save());
        }

        [Test]
        public void EverySaveKeepsTheLastThreeAsBackups()
        {
            for (int i = 1; i <= 5; i++) SaveWith("NICK", 1200 + i);
            Assert.IsFalse(File.Exists(LeagueStore.FilePath + ".tmp"), "no temporary file is left behind");
            Assert.IsFalse(File.Exists(LeagueStore.FilePath + ".bak4"));
            float[] want = { 1205, 1204, 1203, 1202 };
            string[] files = { LeagueStore.FilePath, LeagueStore.FilePath + ".bak1", LeagueStore.FilePath + ".bak2", LeagueStore.FilePath + ".bak3" };
            for (int i = 0; i < files.Length; i++)
            {
                LeagueSave s = LeagueStore.Parse(File.ReadAllText(files[i]), out _, out _);
                Assert.AreEqual(want[i], s.rows[0].elo, Path.GetFileName(files[i]));
            }
        }

        [Test]
        public void ADamagedFileIsReadBackFromTheNewestGoodBackup()
        {
            for (int i = 1; i <= 3; i++) SaveWith("NICK", 1200 + i);
            File.WriteAllText(LeagueStore.FilePath, "{\"schema_version\":2,\"rows\":[{\"na");  // cut off mid-write
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("league.json skipped"));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("back from league.json.bak1"));
            LeagueStore.Forget();
            Assert.AreEqual("bak1", LeagueStore.Source);
            Assert.AreEqual(1202f, EloOf("NICK"));

            // The next save puts a good file back, and the damaged one is kept as bak1 (nothing is thrown away).
            SaveWith("NICK", 1250);
            LeagueStore.Forget();
            Assert.AreEqual("file", LeagueStore.Source);
            Assert.AreEqual(1250f, EloOf("NICK"));
        }

        [Test]
        public void ACompleteWriteThatWasNotSwappedInIsRecovered()
        {
            SaveWith("NICK", 1201);
            // A crash after the new file was flushed but before the swap, with the old file then lost.
            File.WriteAllText(LeagueStore.FilePath + ".tmp", "{\"schema_version\":2,\"rows\":[{\"name\":\"NICK\",\"elo\":1260}]}");
            File.Delete(LeagueStore.FilePath);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("back from league.json.tmp"));
            LeagueStore.Forget();
            Assert.AreEqual("tmp", LeagueStore.Source);
            Assert.AreEqual(1260f, EloOf("NICK"));
        }

        [Test]
        public void ResettingKeepsTheOldLadderAsABackup()
        {
            SaveWith("NICK", 1290);
            LeagueStore.Reset();
            Assert.AreEqual(0, LeagueStore.Data.rows.Count);
            LeagueSave old = LeagueStore.Parse(File.ReadAllText(LeagueStore.FilePath + ".bak1"), out _, out _);
            Assert.AreEqual(1290f, old.rows[0].elo);
        }

        // ---- history ---------------------------------------------------------------------------------------------

        [Test]
        public void MatchesAreNumberedAndTheHistoryIsCapped()
        {
            for (int i = 0; i < LeagueStore.HistoryLimit + 20; i++)
                LeagueStore.Record(new MatchRecord { kind = "bout", a = "NICK", b = "KIM", scoreA = 1f });
            Assert.IsTrue(LeagueStore.Save());
            LeagueStore.Forget();
            List<MatchRecord> h = LeagueStore.Data.history;
            Assert.AreEqual(LeagueStore.HistoryLimit, h.Count);
            Assert.AreEqual(21, h[0].id, "the oldest twenty dropped off");
            Assert.AreEqual(LeagueStore.HistoryLimit + 20, h[h.Count - 1].id);
            Assert.AreEqual(LeagueStore.HistoryLimit + 20, LeagueStore.Data.lastMatchId, "numbering carries on after a reload");
        }
    }
}
