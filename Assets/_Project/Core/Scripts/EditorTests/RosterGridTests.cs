using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PoBox.UI;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The first screen's roster grid (owner's spec 2026-12-02, items 7-9): the roster file as shipped, the checks each
    /// entry gets when read, what each slot shows (ready, locked with why, loading, unassigned) with its rating,
    /// archetype and build, how many columns fit a portrait or a landscape space, and a slot's size never depending on
    /// what it shows.
    /// </summary>
    public class RosterGridTests
    {
        static RosterManifest.Entry Good(string id, string archetype = Archetypes.AllRounder) => new RosterManifest.Entry
        {
            id = id, name = id.ToUpperInvariant(), heightM = 1.8f, massKg = 80f, archetype = archetype,
            corners = true, matchBrain = true, getUpBrain = true, voice = true,
        };

        static RosterManifest Of(params RosterManifest.Entry[] entries)
        {
            var m = new RosterManifest();
            m.boxers.AddRange(entries);
            m.Validate();
            return m;
        }

        [Test]
        public void TheShippedRosterIsTheEightAndAllReady()
        {
            string path = Path.Combine(Application.dataPath, "..", RosterManifest.Root, "roster.json");
            Assert.IsTrue(File.Exists(path), "no roster.json: run PoBox/Roster/Rebuild roster.json");
            RosterManifest m = RosterManifest.Parse(File.ReadAllText(path));
            Assert.IsNotNull(m, "roster.json is not a " + RosterManifest.Schema);
            var dirs = new List<string>();
            foreach (string d in Directory.GetDirectories(Path.Combine(Application.dataPath, "_Project", "Agents", "Boxers")))
                if (File.Exists(Path.Combine(d, "config.json"))) dirs.Add(Path.GetFileName(d).ToLowerInvariant());
            Assert.AreEqual(dirs.Count, m.boxers.Count, "roster.json is not the boxers' folders: rebuild it");
            foreach (string id in dirs)
            {
                RosterManifest.Entry e = m.Find(id);
                Assert.IsNotNull(e, id + " is not in roster.json");
                Assert.IsTrue(e.Valid, $"{id}: {e.FirstProblem}");
                Assert.IsTrue(e.getUpBrain, id + " has no get-up brain");
                Assert.IsTrue(e.voice, id + " is not in voices.json");
            }
            Assert.AreEqual(Archetypes.Slugger, m.Find("trump").archetype);
            Assert.AreEqual(Archetypes.Counter, m.Find("grandma").archetype);
            Assert.AreEqual(Archetypes.AllRounder, m.Find("matt").archetype);
            Assert.AreSame(m.Find("kim"), m.Find("KIM"), "by name or id, case not minded");
        }

        [Test]
        public void ArchetypesComeFromTheTrainedStyle()
        {
            Assert.AreEqual(Archetypes.AllRounder, Archetypes.Of(null));
            Assert.AreEqual(Archetypes.AllRounder, Archetypes.Of(new Archetypes.Style()));
            Assert.AreEqual(Archetypes.Slugger, Archetypes.Of(new Archetypes.Style { power = 1.8f, press = 1.5f }), "power first");
            Assert.AreEqual(Archetypes.Counter, Archetypes.Of(new Archetypes.Style { counter = 1.8f, body = 1.6f }));
            Assert.AreEqual(Archetypes.Pressure, Archetypes.Of(new Archetypes.Style { press = 1.2f }));
            Assert.AreEqual(Archetypes.Jabber, Archetypes.Of(new Archetypes.Style { hand_l = 1.4f, hand_r = 0.8f }));
            Assert.AreEqual(Archetypes.Body, Archetypes.Of(new Archetypes.Style { body = 1.5f }));
            Assert.AreEqual(Archetypes.OutBoxer, Archetypes.Of(new Archetypes.Style { range_m = 0.9f }));
            Assert.AreEqual(Archetypes.Swarmer, Archetypes.Of(new Archetypes.Style { pace_s = 0.25f }));
            foreach (string a in Archetypes.All) Assert.IsFalse(string.IsNullOrEmpty(a));
        }

        [Test]
        public void EachEntryIsCheckedWhenRead()
        {
            var noBrain = Good("kim");
            noBrain.matchBrain = false;
            var badId = Good("Big Bob");
            var twice = Good("matt");
            var tiny = Good("nick");
            tiny.massKg = 3f;
            var odd = Good("sokol", "NINJA");
            var flagged = Good("zombie");
            flagged.problems = new[] { "no config on Zombie Red.prefab" };
            RosterManifest m = Of(Good("matt"), noBrain, badId, twice, tiny, odd, flagged);
            Assert.IsTrue(m.boxers[0].Valid);
            Assert.AreEqual("no match brain", noBrain.FirstProblem);
            StringAssert.Contains("not lower-case", badId.FirstProblem);
            StringAssert.Contains("used twice", twice.FirstProblem);
            Assert.AreSame(m.boxers[0], m.Find("matt"), "the first of two with one id is the one kept");
            StringAssert.Contains("mass 3", tiny.FirstProblem);
            StringAssert.Contains("archetype \"NINJA\" unknown", odd.FirstProblem);
            Assert.AreEqual("no config on Zombie Red.prefab", flagged.FirstProblem, "what the editor found is kept");
            Assert.IsNull(RosterManifest.Parse("{}"));
            Assert.IsNull(RosterManifest.Parse("not json"));
            RosterManifest back = RosterManifest.Parse(JsonUtility.ToJson(m));
            Assert.IsNotNull(back);
            Assert.IsFalse(back.Find("kim").Valid, "checked again when read back");
        }

        static readonly List<(string, string)> Cards = new List<(string, string)> { ("matt", "MATT"), ("kim", "KIM"), ("ghost", "GHOST") };

        [Test]
        public void EverySlotSaysWhatItIs()
        {
            var kim = Good("kim", Archetypes.Counter);
            kim.getUpBrain = false;
            var locked = Good("matt");
            locked.corners = false;
            RosterManifest m = Of(Good("matt", Archetypes.Slugger), kim);

            SlotView[] v = RosterGrid.Build(Cards, m, 6, null, n => n == "MATT" ? "1216 · W2" : "1200");
            Assert.AreEqual(6, v.Length, "the slots, boxers or not");
            Assert.AreEqual(SlotState.Ready, v[0].state);
            Assert.AreEqual(Archetypes.Slugger, v[0].archetype);
            Assert.AreEqual("1.80 m · 80 kg", v[0].status);
            Assert.AreEqual("1216 · W2", v[0].elo);
            Assert.IsTrue(v[0].Pickable);
            Assert.AreEqual("1.80 m · 80 kg · NO GET-UP", v[1].status, "a boxer that cannot get up is still pickable, and says so");
            Assert.IsTrue(v[1].Pickable);
            Assert.AreEqual(SlotState.Locked, v[2].state, "a card for a boxer the roster does not have");
            StringAssert.Contains("NOT IN THE ROSTER", v[2].status);
            Assert.IsFalse(v[2].Pickable);
            for (int i = 3; i < 6; i++)
            {
                Assert.AreEqual(SlotState.Unassigned, v[i].state);
                Assert.AreEqual("BYE", v[i].title);
                Assert.IsFalse(v[i].Pickable);
            }

            // The roster still being read: every boxer LOADING, the ratings already shown (they are the ladder's).
            v = RosterGrid.Build(Cards, null, 4, null, _ => "1200");
            for (int i = 0; i < 3; i++) { Assert.AreEqual(SlotState.Loading, v[i].state); Assert.IsFalse(v[i].Pickable); Assert.AreEqual("1200", v[i].elo); }
            Assert.AreEqual(SlotState.Unassigned, v[3].state);

            // An arena loading for two of them.
            v = RosterGrid.Build(Cards, m, 4, new HashSet<string> { "kim" });
            Assert.AreEqual(SlotState.Ready, v[0].state);
            Assert.AreEqual(SlotState.Loading, v[1].state);

            // A boxer failing its checks: LOCKED, and why.
            v = RosterGrid.Build(Cards, Of(locked), 3);
            Assert.AreEqual(SlotState.Locked, v[0].state);
            Assert.AreEqual("LOCKED · NO CORNER PREFABS", v[0].status);

            // More boxers than slots: every boxer gets one.
            Assert.AreEqual(3, RosterGrid.Build(Cards, m, 2).Length);
        }

        [Test]
        public void TheColumnsSuitTheSpace()
        {
            Assert.AreEqual((4, 4), RosterGrid.Fit(1000f, 1400f, 16), "a portrait phone: four by four");
            var (cols, rows) = RosterGrid.Fit(1800f, 800f, 16);
            Assert.GreaterOrEqual(cols, 6, "landscape: wider");
            Assert.LessOrEqual(rows, 3);
            Assert.AreEqual((2, 4), RosterGrid.Fit(1000f, 2400f, 8), "eight in a tall column: two by four");
            Assert.AreEqual((4, 2), RosterGrid.Fit(1600f, 1000f, 8));
            Assert.AreEqual((4, 4), RosterGrid.Fit(0f, 0f, 16), "no size yet: four across");
            for (int n = 1; n <= 24; n++)
                foreach (var (w, h) in new[] { (400f, 900f), (900f, 400f), (700f, 700f) })
                {
                    var (c, r) = RosterGrid.Fit(w, h, n);
                    Assert.GreaterOrEqual(c * r, n, $"{n} in {w}x{h}: not room for all");
                    Assert.Less((r - 1) * c, n, $"{n} in {w}x{h}: a whole empty row");
                }
        }

        [Test]
        public void ASlotsSizeDoesNotDependOnWhatItShows()
        {
            // The size comes from the space and the slot count alone: the same before the roster is read, after, and
            // with a boxer locked or loading (no layout shift: owner's spec, item 8).
            RosterManifest m = Of(Good("matt"), Good("kim"));
            int before = RosterGrid.Build(Cards, null, 16).Length, after = RosterGrid.Build(Cards, m, 16, new HashSet<string> { "matt" }).Length;
            Assert.AreEqual(before, after, "a state change changed the number of slots");
            var (c, r) = RosterGrid.Fit(1000f, 1400f, before);
            var (w, h) = RosterGrid.CellPercent(c, r);
            Assert.AreEqual((100f - 3 * 1.6f) / 4f, w, 1e-4);
            Assert.AreEqual((100f - 3 * 1.6f) / 4f, h, 1e-4);
            Assert.AreEqual(100f, c * w + (c - 1) * 1.6f, 1e-3, "the slots and gaps fill the width exactly");
        }
    }
}
