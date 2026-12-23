using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using PoBox.Audio;
using PoBox.League;
using PoBox.Sim;

namespace PoBox.Tests
{
    /// <summary>
    /// The eight-slot cup (League/Career.cs): BYEs in the empty slots, the draw keeping the top two apart, a cup
    /// played out to its champion, a boxer added later taking a BYE; the free-for-all's placings on the ladder; and
    /// the voice matrix's procedural tier and its clip names. No scene: the owner's cup, ladder and titles are kept
    /// aside and put back.
    /// </summary>
    public class CupTests
    {
        const string LadderKey = "pobox.league.v1", TitlesKey = "pobox.cup.titles";
        string _cupFile, _cupSaved, _ladder, _titles, _ladderFolder;

        static readonly string[] Roster = { "Matt", "Rachel", "Nick", "Alan", "Grandma", "Grandpa", "Kim", "Maya" };

        [SetUp]
        public void KeepAside()
        {
            _cupFile = Path.Combine(Application.persistentDataPath, "career8.json");
            _cupSaved = File.Exists(_cupFile) ? File.ReadAllText(_cupFile) : null;
            _ladder = PlayerPrefs.GetString(LadderKey, null);
            _titles = PlayerPrefs.GetString(TitlesKey, null);
            PlayerPrefs.DeleteKey(LadderKey);
            PlayerPrefs.DeleteKey(TitlesKey);
            _ladderFolder = Path.Combine(Path.GetTempPath(), "pobox-cup-tests-" + System.Guid.NewGuid().ToString("N"));
            LeagueStore.Folder = _ladderFolder;
            LeagueStore.Legacy = () => "";
        }

        [TearDown]
        public void PutBack()
        {
            if (_cupSaved != null) File.WriteAllText(_cupFile, _cupSaved);
            else if (File.Exists(_cupFile)) File.Delete(_cupFile);
            if (_ladder != null) PlayerPrefs.SetString(LadderKey, _ladder); else PlayerPrefs.DeleteKey(LadderKey);
            if (_titles != null) PlayerPrefs.SetString(TitlesKey, _titles); else PlayerPrefs.DeleteKey(TitlesKey);
            PlayerPrefs.Save();
            Career.Live = false;
            LeagueStore.Folder = null;
            LeagueStore.Legacy = () => PlayerPrefs.GetString(LeagueStore.LegacyKey, "");
            if (Directory.Exists(_ladderFolder)) Directory.Delete(_ladderFolder, true);
        }

        void ResetScratch()
        {
            PutBack();
            KeepAside();
        }

        static List<(string, string)> Entrants(int n)
        {
            var list = new List<(string, string)>();
            for (int i = 0; i < n; i++)
            {
                string name = i < Roster.Length ? Roster[i] : "Extra" + i;
                list.Add((name, name.ToUpperInvariant()));
            }
            return list;
        }

        static int PlayOut(Career c)
        {
            int bouts = 0;
            while (c.Next(out _, out string red, out string blue))
            {
                Assert.IsTrue(c.Report(red, blue, 0), $"{red} v {blue} was not taken");
                Assert.Less(++bouts, Career.Matches + 1, "the cup never ended");
            }
            return bouts;
        }

        [Test]
        public void CupQuarterFinalsSeedingOrderAndLargerRoster()
        {
            Career c = Career.New(Entrants(8));
            Assert.AreEqual(8, c.slots.Length);
            int byes = 0;
            foreach (string s in c.slots) if (string.IsNullOrEmpty(s)) byes++;
            Assert.AreEqual(0, byes);
            for (int m = 0; m < Career.FirstRound; m++) Assert.IsFalse(c.IsWalkover(m));
            Assert.IsTrue(c.Next(out int first, out _, out _));
            Assert.AreEqual("QF", Career.RoundName(first), "the first bout fought should be a quarter-final");
            Assert.AreEqual("", c.ByesLine());
            Assert.AreEqual(7, PlayOut(c), "eight boxers is seven bouts");
            Assert.IsNotNull(c.Champion);
            Assert.AreEqual(1, Career.Titles(c.Shown(c.Champion)), "the champion's cup was not counted");
            Assert.IsFalse(c.auto, "a won cup should stop running itself");

            ResetScratch();
            Career c16 = Career.New(Entrants(16));
            Assert.AreEqual("", c16.ByesLine(), "a full cup has no byes");
            float s1 = LeagueTable.SavedElo(c16.shown[0]), s2 = LeagueTable.SavedElo(c16.shown[4]);
            for (int k = 0; k < Career.Size; k++)
            {
                float r = LeagueTable.SavedElo(c16.shown[k]);
                Assert.GreaterOrEqual(s1, r, $"slot {k} ({c16.shown[k]}) is rated above the top seed");
                if (k != 0) Assert.GreaterOrEqual(s2, r, $"slot {k} ({c16.shown[k]}) is rated above the second seed");
            }
            int[,] pairs = { { 1, 8 }, { 4, 5 }, { 2, 7 }, { 3, 6 } };
            for (int m = 0; m < Career.FirstRound; m++)
            {
                Assert.AreEqual(pairs[m, 0], c16.SeedOf(c16.slots[2 * m]), $"QF match {m}'s red seed");
                Assert.AreEqual(pairs[m, 1], c16.SeedOf(c16.slots[2 * m + 1]), $"QF match {m}'s blue seed");
            }
            Assert.AreEqual(7, PlayOut(c16));

            // CupDrawsByesNewcomersRosterChangesAndInvalidShape
            ResetScratch();
            Career cDraw = Career.New(Entrants(16));
            Assert.IsTrue(cDraw.Next(out _, out string red, out string blue));
            Assert.IsTrue(cDraw.Report(red, blue, 1));
            Assert.IsTrue(cDraw.Next(out _, out red, out blue));
            Assert.AreEqual(4, cDraw.SeedOf(red));
            Assert.IsTrue(cDraw.Report(red, blue, -1), "a drawn cup bout was not taken");
            Assert.AreEqual(red, cDraw.Winner(1), "the draw did not go to seed 4");
            while (cDraw.Next(out int m, out red, out blue) && m < Career.FirstRound) Assert.IsTrue(cDraw.Report(red, blue, 0));
            Assert.IsTrue(cDraw.Next(out int sf, out red, out blue));
            Assert.AreEqual("SF", Career.RoundName(sf));
            Assert.AreEqual(8, cDraw.SeedOf(red));
            Assert.AreEqual(4, cDraw.SeedOf(blue));
            Assert.IsTrue(cDraw.Report(red, blue, -1));
            Assert.AreEqual(blue, cDraw.Winner(sf), "the semifinal's draw did not go to the higher seed");

            ResetScratch();
            Career c2 = Career.New(Entrants(2));
            Assert.AreEqual("BYE", c2.Shown(c2.slots[1]), "an empty slot is not shown as BYE");
            Assert.IsTrue(c2.Next(out int fm, out red, out blue));
            Assert.AreEqual("FINAL", Career.RoundName(fm));
            Assert.AreEqual(1, c2.SeedOf(red));
            Assert.AreEqual(2, c2.SeedOf(blue));

            ResetScratch();
            Career c7 = Career.New(Entrants(7));
            string topSeed = c7.slots[0];
            Assert.IsTrue(c7.Fill(Entrants(8)), "the eighth boxer did not come in");
            Assert.AreEqual("Maya", c7.slots[1], "the newcomer should face the top seed");
            Assert.IsTrue(c7.Next(out int m0, out red, out blue));
            Assert.AreEqual(0, m0, "the newcomer's bout comes first");
            Assert.AreEqual(topSeed, red);
            Assert.IsFalse(c7.Fill(Entrants(8)), "nobody new: nothing should change");
            PlayOut(c7);
            Assert.IsFalse(c7.Fill(Entrants(9)), "a played cup took a newcomer");
            Career back = Career.Load();
            Assert.IsNotNull(back);
            Assert.AreEqual(c7.Champion, back.Champion);

            ResetScratch();
            Career c8 = Career.New(Entrants(8));
            Assert.IsTrue(c8.OnlyFrom(Entrants(8)));
            Assert.IsTrue(c8.OnlyFrom(Entrants(9)), "a boxer added since the draw does not end the cup");
            Assert.IsFalse(c8.OnlyFrom(Entrants(7)), "the eighth boxer is gone: the cup should be drawn again");
            Career redrawn = Career.New(Entrants(7));
            Assert.IsTrue(redrawn.OnlyFrom(Entrants(7)));

            string sixteen = "[" + string.Join(",", System.Linq.Enumerable.Repeat("\"\"", 16)) + "]";
            string fifteen = "[" + string.Join(",", System.Linq.Enumerable.Repeat("\"\"", 15)) + "]";
            File.WriteAllText(_cupFile, "{\"slots\":" + sixteen + ",\"shown\":" + sixteen + ",\"won\":" + fifteen + "}");
            Assert.IsNull(Career.Load());

            // EveryBoxerStartsAtTwelveHundred
            {
                ResetScratch();
                foreach (string name in new[] { "NICK", "KIM", "MAYA", "MATT", "RACHEL", "NEWCOMER" })
                    Assert.AreEqual(LeagueTable.Start, LeagueTable.SavedElo(name), $"{name} does not start at 1200");
                Assert.AreEqual(1200f, LeagueTable.Start);
                Dictionary<string, float> d = LeagueTable.ReportPlacings(new List<string> { "NICK", "KIM" }, 32f);
                Assert.AreEqual(16f, d["NICK"], 1e-3f);
                Assert.AreEqual(1216f, LeagueTable.SavedElo("NICK"), 1e-3f, "the saved rating did not start from 1200");
                Assert.AreEqual(1184f, LeagueTable.SavedElo("KIM"), 1e-3f);
                LeagueStore.Forget();
                Assert.AreEqual(1216f, LeagueTable.SavedElo("NICK"), 1e-3f, "the result was not saved");
                Assert.AreEqual("file", LeagueStore.Source);
                Assert.AreEqual(1, LeagueStore.Data.history.Count);
                Assert.AreEqual("ffa", LeagueStore.Data.history[0].kind);
            }

            // DemoBoutsAndFreeForAllRatingsWithTwins
            {
                ResetScratch();
                var go = new GameObject("league (test)");
                go.SetActive(false);
                var league = go.AddComponent<LeagueTable>();
                var profiles = new List<PolicyProfile>();
                foreach (string n in new[] { "MATT", "KIM" })
                {
                    var p = ScriptableObject.CreateInstance<PolicyProfile>();
                    p.displayName = n;
                    profiles.Add(p);
                }
                league.roster = profiles.ToArray();
                go.SetActive(true);
                try
                {
                    var abandoned = new RatedMatch();
                    Assert.IsFalse(abandoned.Recorded);
                    Assert.AreEqual(1200f, LeagueTable.SavedElo("MATT"));

                    var bout = new RatedMatch();
                    Assert.AreEqual(16f, bout.Report(league, "MATT", "KIM", 1f, false), 1e-3f);
                    Assert.AreEqual(1216f, LeagueTable.SavedElo("MATT"), 1e-3f, "the result was not saved");
                    Assert.AreEqual(1184f, LeagueTable.SavedElo("KIM"), 1e-3f);
                    Assert.AreEqual(0f, bout.Report(league, "MATT", "KIM", 1f, false));
                    Assert.AreEqual(1216f, LeagueTable.SavedElo("MATT"), 1e-3f, "a bout was counted twice");
                    Assert.AreEqual(0f, new RatedMatch().Report(league, "MATT", "MATT II", 1f, true));
                    Assert.AreEqual(1216f, LeagueTable.SavedElo("MATT"), 1e-3f, "a boxer was rated against its twin");
                    Assert.Less(new RatedMatch().Report(league, "MATT", "KIM", 0.5f, false), 0f);
                }
                finally
                {
                    Object.DestroyImmediate(go);
                    foreach (PolicyProfile p in profiles) Object.DestroyImmediate(p);
                }

                ResetScratch();
                Dictionary<string, float> d = new RatedMatch().ReportPlacings(new List<string> { "AA", "BB", "CC", "DD" }, 32f);
                Assert.AreEqual(16f, d["AA"], 1e-3f);
                Assert.AreEqual(16f / 3f, d["BB"], 1e-3f);
                Assert.AreEqual(-16f / 3f, d["CC"], 1e-3f);
                Assert.AreEqual(-16f, d["DD"], 1e-3f);

                var ffa = new RatedMatch();
                d = ffa.ReportPlacings(new List<string> { "MATT", "KIM", "MATT II", "RACHEL" }, 32f);
                Assert.AreEqual(3, d.Count, "the twin was rated as a boxer of its own");
                Assert.AreEqual(16f, d["MATT"], 1e-3f);
                Assert.AreEqual(0f, d["KIM"], 1e-3f);
                Assert.AreEqual(-16f, d["RACHEL"], 1e-3f);
                Assert.AreEqual(0, ffa.ReportPlacings(new List<string> { "MATT", "KIM" }, 32f).Count, "a free-for-all was counted twice");

                ResetScratch();
                var placed = new List<string> { "MATT", "KIM", "MATT", "RACHEL" };
                float matt0 = LeagueTable.SavedElo("MATT"), rachel0 = LeagueTable.SavedElo("RACHEL");
                d = LeagueTable.ReportPlacings(placed, 32f);
                Assert.AreEqual(3, d.Count);
                Assert.Greater(d["MATT"], 0f);
                Assert.Less(d["RACHEL"], 0f);
                float sum = 0f;
                foreach (float v in d.Values) sum += v;
                Assert.AreEqual(0f, sum, 1e-3f, "ratings should only change hands");
                Assert.AreEqual(matt0 + d["MATT"], LeagueTable.SavedElo("MATT"), 1e-2f, "MATT's change was not saved");
                Assert.AreEqual(rachel0 + d["RACHEL"], LeagueTable.SavedElo("RACHEL"), 1e-2f, "RACHEL's change was not saved");
                Assert.AreEqual("MATT", FreeForAll.BaseName("MATT II"));
            }

            // VoiceGridAndLegacyCellsAreFilled
            {
                Assert.IsTrue(VoiceMatrix.Parse5("hurt-3", out Emotion5 e, out int level));
                Assert.AreEqual(Emotion5.Hurt, e);
                Assert.AreEqual(3, level);
                Assert.IsTrue(VoiceMatrix.Parse5("Celebrate-5_02", out e, out level));
                Assert.AreEqual(Emotion5.Celebrate, e);
                Assert.AreEqual(5, level);
                Assert.IsFalse(VoiceMatrix.Parse5("hurt-6", out _, out _));
                Assert.IsFalse(VoiceMatrix.Parse5("hurt-0", out _, out _));
                Assert.IsFalse(VoiceMatrix.Parse5("2-3", out _, out _));
                Assert.IsFalse(VoiceMatrix.Parse5("A_Voice_Matt_Pain_01", out _, out _));
                Assert.AreEqual(Emotion.Pain, VoiceMatrix.Map(Emotion5.Hurt, 2));
                Assert.AreEqual(Emotion.Groan, VoiceMatrix.Map(Emotion5.Hurt, 5));
                Assert.AreEqual(Emotion.Taunt, VoiceMatrix.Map(Emotion5.Insult, 1));
                Assert.AreEqual(Emotion.Effort, VoiceMatrix.Map(Emotion5.Angry, 4));
                Assert.AreEqual(1, VoiceMatrix.Level(0f));
                Assert.AreEqual(5, VoiceMatrix.Level(1f));
                var m = new VoiceMatrix { gridTakes = 1, Manifest = new VoiceManifest() };
                VoiceProfile v = VoiceProfile.For("MATT", 80f, false);
                foreach (Emotion5 x in System.Enum.GetValues(typeof(Emotion5)))
                    for (int l = 1; l <= VoiceMatrix.Levels; l++)
                    {
                        Assert.IsNotNull(m.Pick("MATT", x, l, v), $"{x} {l} is silent");
                        Assert.AreEqual(VoiceMatrix.Tier.Procedural, m.LastTier);
                    }

                var mOld = new VoiceMatrix { proceduralShare = 1f, takes = 1 };
                Assert.IsNotNull(mOld.Pick("MATT", Emotion.Taunt, null, v));
                Assert.AreEqual(VoiceMatrix.Tier.Procedural, mOld.LastTier);
            }

            // EveryEmotionHasAProceduralVoiceForEveryBoxer
            {
                foreach (string name in new[] { "MATT", "RACHEL", "NICK", "ALAN", "GRANDMA", "GRANDPA", "KIM", "MAYA", "NEWCOMER" })
                {
                    VoiceProfile v = VoiceProfile.For(name, 80f, name == "KIM" || name == "GRANDMA" || name == "RACHEL" || name == "MAYA");
                    foreach (Emotion e in System.Enum.GetValues(typeof(Emotion)))
                    {
                        float[] data = VoiceSynth.Render(v, e, new System.Random(1));
                        Assert.Greater(data.Length, VoiceSynth.Rate / 20, $"{name} {e} is too short");
                        Assert.Less(data.Length, VoiceSynth.Rate * 3, $"{name} {e} is too long");
                        float peak = 0f;
                        foreach (float x in data) { Assert.IsFalse(float.IsNaN(x) || float.IsInfinity(x), $"{name} {e} is not finite"); peak = Mathf.Max(peak, Mathf.Abs(x)); }
                        Assert.AreEqual(0.8f, peak, 1e-3f, $"{name} {e} is not normalised");
                    }
                }
            }
        }
    }
}
