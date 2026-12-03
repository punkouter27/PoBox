using System.Collections.Generic;
using NUnit.Framework;
using PoBox.Audio;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The voice/SFX matrix's names, lookup and takes (owner's spec 2026-12-02, items 11, 13 and 14): the file rule
    /// [VOX|SFX]_[Entity]_[Emotion]_[01-05].(ogg|wav) written and read exactly; every cell found by a table built when the
    /// manifest is read; and the takes a matrix hands out the same from one run to the next.
    /// </summary>
    public class CueNameTests
    {
        [Test]
        public void NamesAreWrittenByTheRule()
        {
            Assert.AreEqual("VOX_Matt_Hurt_03.wav", CueName.Of(CueKind.VOX, "matt", Emotion5.Hurt, 3));
            Assert.AreEqual("SFX_Grandma_Celebrate_05.ogg", CueName.Of(CueKind.SFX, "GRANDMA", Emotion5.Celebrate, 5, ".OGG"));
            Assert.AreEqual("VOX_BigBob_Angry_01.wav", CueName.Of(CueKind.VOX, "big bob", Emotion5.Angry, 1));
            Assert.AreEqual("BigBob", CueName.Entity("big_bob"));
            Assert.AreEqual("McGregor", CueName.Entity("McGregor"), "a mixed-case name keeps its own capitals");
            Assert.AreEqual("Kim2", CueName.Entity("kim2"));
            Assert.IsNull(CueName.Entity("2pac"), "an entity starts with a letter");
            Assert.IsNull(CueName.Entity("__"));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => CueName.Of(CueKind.VOX, "matt", Emotion5.Hurt, 0));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => CueName.Of(CueKind.VOX, "matt", Emotion5.Hurt, 6));
            Assert.Throws<System.ArgumentException>(() => CueName.Of(CueKind.VOX, "matt", Emotion5.Hurt, 3, "mp3"));
            Assert.Throws<System.ArgumentException>(() => CueName.Of(CueKind.VOX, "", Emotion5.Hurt, 3));
        }

        [Test]
        public void EveryNameWrittenIsReadBack()
        {
            foreach (CueKind k in System.Enum.GetValues(typeof(CueKind)))
                foreach (Emotion5 e in System.Enum.GetValues(typeof(Emotion5)))
                    for (int level = 1; level <= 5; level++)
                        foreach (string ext in CueName.Extensions)
                        {
                            string name = CueName.Of(k, "grandpa", e, level, ext);
                            StringAssert.IsMatch(CueName.Rule.ToString(), name);
                            Assert.IsTrue(CueName.TryParse("Voices/grandpa/" + name, out CueKey key), name);
                            Assert.AreEqual(k, key.kind);
                            Assert.AreEqual("Grandpa", key.entity);
                            Assert.AreEqual(e, key.emotion);
                            Assert.AreEqual(level, key.level);
                            Assert.AreEqual(ext, key.extension);
                            Assert.IsNull(CueName.Problem(name));
                        }
        }

        [Test]
        public void NamesOffTheRuleAreRefusedAndSaidWhy()
        {
            var bad = new Dictionary<string, string>
            {
                { "VOX_Matt_Hurt_03.mp3", "not .wav or .ogg" },
                { "VOX_Matt_Hurt_3.wav", "the level is 01 to 05" },
                { "VOX_Matt_Hurt_06.wav", "the level is 01 to 05" },
                { "VOX_Matt_Hurt_00.wav", "the level is 01 to 05" },
                { "vox_Matt_Hurt_03.wav", "the kind is VOX or SFX" },
                { "MUS_Matt_Hurt_03.wav", "the kind is VOX or SFX" },
                { "VOX_matt_Hurt_03.wav", "UpperCamelCase" },
                { "VOX_Big-Bob_Hurt_03.wav", "UpperCamelCase" },
                { "VOX_Matt_hurt_03.wav", "the emotion is" },
                { "VOX_Matt_Pain_03.wav", "the emotion is" },
                { "VOX_Matt_03.wav", "four parts" },
                { "VOX_Matt_Hurt_03_b.wav", "four parts" },
                { "matt/hurt-3.wav", "four parts" },
                { "VOX_Matt_Hurt_03.wav\n", "not .wav or .ogg" },
            };
            foreach (var kv in bad)
            {
                Assert.IsFalse(CueName.TryParse(kv.Key, out _), kv.Key + " was read as a cell");
                StringAssert.Contains(kv.Value, CueName.Problem(kv.Key), kv.Key);
            }
            Assert.IsFalse(CueName.TryParse(null, out _));
        }

        static VoiceManifest Roster(params string[] names)
        {
            var roster = new List<(string, float)>();
            foreach (string n in names) roster.Add((n, 80f));
            return VoiceManifest.Rebuild(null, roster, f => f.EndsWith("_Hurt_05.wav"), "test");
        }

        [Test]
        public void CellsAreFoundByTableNotBySearch()
        {
            VoiceManifest m = Roster("Matt", "Kim", "Grandma");
            Assert.AreSame(m.Find("kim"), m.Find("KIM"));
            Assert.AreSame(m.Find("Kim"), m.Find("KIM II"), "a twin is its boxer");
            Assert.IsNull(m.Find("Nobody"));
            Assert.IsNull(m.Find(null));
            VoiceManifest.Character kim = m.Find("kim");
            foreach (Emotion5 e in System.Enum.GetValues(typeof(Emotion5)))
                for (int level = 1; level <= 5; level++)
                {
                    VoiceManifest.Clip cell = kim.Cell(e, level);
                    Assert.AreEqual(level, cell.level);
                    Assert.AreEqual(VoiceManifest.FileFor("kim", e, level), cell.file);
                    Assert.AreEqual(e == Emotion5.Hurt && level == 5, cell.exists);
                }
            Assert.IsNull(kim.Cell(Emotion5.Hurt, 0));
            Assert.IsNull(kim.Cell(Emotion5.Hurt, 6));
            Assert.IsNull(kim.Cell((Emotion5)9, 3));

            // A manifest read from its file is indexed as it is read, the old schema too (its files as it names them).
            VoiceManifest read = VoiceManifest.Parse(JsonUtility.ToJson(m));
            Assert.IsNotNull(read);
            Assert.AreEqual("kim/VOX_Kim_Hurt_05.wav", read.Find("KIM").Cell(Emotion5.Hurt, 5).file);
            string old = JsonUtility.ToJson(m).Replace(VoiceManifest.Schema, VoiceManifest.Schema1).Replace("kim/VOX_Kim_Hurt_05.wav", "kim/hurt-5.wav");
            VoiceManifest v1 = VoiceManifest.Parse(old);
            Assert.IsNotNull(v1, "a po-voice-manifest/1 file is still read");
            Assert.AreEqual("kim/hurt-5.wav", v1.Find("kim").Cell(Emotion5.Hurt, 5).file);
            Assert.IsNull(VoiceManifest.Parse(JsonUtility.ToJson(m).Replace(VoiceManifest.Schema, "po-voice-manifest/9")));

            // A character added after the first lookup is found too.
            m.characters.Add(new VoiceManifest.Character { id = "zombie", name = "ZOMBIE" });
            Assert.IsNotNull(m.Find("zombie"));
        }

        static string Takes()
        {
            var matrix = new VoiceMatrix { gridTakes = 3, takes = 3, proceduralShare = 0.5f, Manifest = Roster("Matt") };
            VoiceProfile v = VoiceProfile.For("MATT", 80f, false);
            var heard = new System.Text.StringBuilder();
            for (int i = 0; i < 12; i++)
            {
                heard.Append(matrix.Pick("MATT", Emotion5.Angry, 1 + i % 2, v).name).Append(';');
                heard.Append(matrix.Pick("MATT", Emotion.Taunt, null, v).name).Append(';');
            }
            return heard.ToString();
        }

        [Test]
        public void TheTakesComeInTheSameOrderEveryTime()
        {
            string a = Takes(), b = Takes();
            Assert.AreEqual(a, b, "two runs heard different takes");
            // In turn: the first three picks of a cell are its three takes.
            var m = new VoiceMatrix { gridTakes = 3, Manifest = Roster("Matt") };
            VoiceProfile v = VoiceProfile.For("MATT", 80f, false);
            var seen = new HashSet<string>();
            for (int i = 0; i < 3; i++) seen.Add(m.Pick("MATT", Emotion5.Insult, 2, v).name);
            Assert.AreEqual(3, seen.Count, "a take came round again before the others were heard");
            string fourth = m.Pick("MATT", Emotion5.Insult, 2, v).name;
            m.Rewind();
            Assert.AreEqual(fourth, m.Pick("MATT", Emotion5.Insult, 2, v).name, "a new match starts from the first take again");
        }

        [Test]
        public void TheProceduralShareIsDealtEvenly()
        {
            var clip = AudioClip.Create("archetype", 100, 1, 48000, false);
            var m = new VoiceMatrix { takes = 1, proceduralShare = 0.25f, Manifest = new VoiceManifest() };
            VoiceProfile v = VoiceProfile.For("KIM", 55f, true);
            var tiers = new System.Text.StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                m.Pick("KIM", Emotion.Pain, new[] { clip }, v);
                tiers.Append(m.LastTier == VoiceMatrix.Tier.Procedural ? 'P' : 'A');
            }
            Assert.AreEqual("AAAPAAAP", tiers.ToString());
            Object.DestroyImmediate(clip);
        }
    }
}
