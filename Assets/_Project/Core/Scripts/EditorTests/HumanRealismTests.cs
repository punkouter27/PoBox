using NUnit.Framework;
using PoBox.Audio;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The 2026-12-10 human-realism pass (<see cref="HumanVoice"/>): a voice from its body, the reaction's lag, the
    /// breath a combo owes, the voice's wear, the Lombard effect, each boxer's habits, the crowd's chant of a name, and
    /// the mix and crowd rules.
    /// </summary>
    public class HumanRealismTests
    {
        [Test]
        public void AVoiceFollowsItsBody()
        {
            HumanVoice.BodyScale(HumanVoice.RefHeight, HumanVoice.RefMass, out float fk, out float pk);
            Assert.AreEqual(1f, fk, 1e-5f, "the reference body keeps its tuned formants");
            Assert.AreEqual(1f, pk, 1e-5f, "the reference body keeps its tuned pitch");
            Assert.AreEqual(HumanVoice.RefHeight, HumanVoice.HeightFromPelvis(0.97f), 1e-4f, "the default boxer is the reference");

            HumanVoice.BodyScale(2.0f, 110f, out float tallF, out float heavyP);
            HumanVoice.BodyScale(1.6f, 60f, out float shortF, out float lightP);
            Assert.Less(tallF, 1f, "a longer vocal tract has lower formants");
            Assert.Greater(shortF, 1f);
            Assert.Less(heavyP, 1f, "a bigger larynx is lower");
            Assert.Greater(lightP, 1f);
            HumanVoice.BodyScale(3f, 300f, out float maxF, out float maxP);
            Assert.GreaterOrEqual(maxF, 0.92f, "clamped: a voice stays itself");
            Assert.GreaterOrEqual(maxP, 0.9f);
            Assert.Greater(HumanVoice.Lung(2f, 110f), HumanVoice.Lung(1.6f, 60f), "a bigger chest, bigger lungs");
        }

        [Test]
        public void TheCryLagsTheContactAndTheOutOnTheirFeetAreQuiet()
        {
            for (float f = 0f; f <= 1f; f += 0.25f)
                for (float d = 0f; d <= 1f; d += 0.25f)
                    Assert.That(HumanVoice.ReactionDelay(f, d, 0.5f), Is.InRange(0.05f, 0.17f), $"force {f} daze {d}");
            Assert.Greater(HumanVoice.ReactionDelay(1f, 0f, 0.5f), HumanVoice.ReactionDelay(0f, 0f, 0.5f), "harder, later");
            Assert.Greater(HumanVoice.ReactionDelay(0.5f, 1f, 0.5f), HumanVoice.ReactionDelay(0.5f, 0f, 0.5f), "dazed, later");
            Assert.AreEqual(0f, HumanVoice.SilentShare(0.8f));
            Assert.Greater(HumanVoice.SilentShare(1f), 0.5f);
        }

        [Test]
        public void ACombosBreathIsPaidBackWhenItStops()
        {
            var d = new HumanVoice.AirDebt();
            d.Punch();
            Assert.AreEqual(0f, d.Step(0.5f), "one jab owes too little for a breath of its own");
            var combo = new HumanVoice.AirDebt();
            for (int i = 0; i < 4; i++) { combo.Punch(); Assert.AreEqual(0f, combo.Step(0.15f), "mid-combo: no breath in"); }
            float size = combo.Step(0.3f);
            Assert.Greater(size, 0.5f, "four punches, then a big breath in");
            Assert.AreEqual(0f, combo.debt, "paid");
            Assert.AreEqual(0.5f * Mathf.Exp(-1f), HumanVoice.Recovered(0.5f, 20f), 1e-4f, "the corner brings it back");
        }

        [Test]
        public void ARecoveryBreathIsADeepPullIn()
        {
            var m = new BreathModel(16000, 5u) { tired = 0.5f };
            var buf = new float[16000];
            m.Render(buf, 1);
            int before = m.Cycles;
            m.Recover(1f);
            var pull = new float[(int)(0.6f * 16000)];
            m.Render(pull, 1);
            Assert.Greater(m.Cycles, before, "a breath in began");
            float last = m.InhaleSeconds[m.InhaleSeconds.Count - 1];
            Assert.Greater(last, 0.5f, "a big debt is a long breath in");
            Assert.Greater(Rms(pull, 0, pull.Length), 1e-3f);
        }

        [Test]
        public void AWornVoiceIsDullerAndCreakier()
        {
            VoiceProfile fresh = VoiceProfile.For("MATT", 80f, false);
            VoiceProfile same = HumanVoice.Worn(fresh, 0, 0.5f);
            Assert.AreEqual(fresh.f0, same.f0);
            Assert.AreEqual(0f, same.tilt);
            VoiceProfile battered = HumanVoice.Worn(fresh, 2, 1f);
            Assert.Greater(battered.tilt, 0.3f);
            Assert.Greater(battered.fry, 0.3f);
            Assert.Greater(battered.nasal, HumanVoice.Worn(fresh, 2, 0f).nasal, "face damage makes it nasal");
            Assert.Less(battered.f0, fresh.f0);
            Assert.AreEqual(0, HumanVoice.Tier(0.1f));
            Assert.AreEqual(1, HumanVoice.Tier(0.4f));
            Assert.AreEqual(2, HumanVoice.Tier(0.9f));
            Assert.Greater(HumanVoice.Wear(1f, 0.5f, 0.5f), HumanVoice.Wear(0f, 0.5f, 0.5f), "hurt wears a voice");

            float[] a = VoiceSynth.Render5(fresh, Emotion5.Hurt, 3, 0, "matt");
            float[] b = VoiceSynth.Render5(battered, Emotion5.Hurt, 3, 0, "matt");
            CollectionAssert.AreEqual(b, VoiceSynth.Render5(battered, Emotion5.Hurt, 3, 0, "matt"), "a worn take is deterministic");
            foreach (float x in b) Assert.IsFalse(float.IsNaN(x) || float.IsInfinity(x));
            Assert.Less(Crossings(b) / (float)b.Length, Crossings(a) / (float)a.Length, "duller: fewer zero crossings");
        }

        [Test]
        public void ALoudHallRaisesTheVoice()
        {
            HumanVoice.Lombard(0.1f, out float p0, out float g0, out int u0);
            Assert.AreEqual(1f, p0);
            Assert.AreEqual(1f, g0);
            Assert.AreEqual(0, u0);
            HumanVoice.Lombard(1f, out float p1, out float g1, out int u1);
            Assert.AreEqual(1.09f, p1, 1e-4f);
            Assert.AreEqual(Mathf.Pow(10f, 0.2f), g1, 1e-4f, "+4 dB");
            Assert.AreEqual(1, u1, "said a level harder");
        }

        [Test]
        public void EachBoxerHasItsOwnHabitsAndTheyRender()
        {
            HumanVoice.Habits a = HumanVoice.Habits.For("NICK"), b = HumanVoice.Habits.For("NICK"), c = HumanVoice.Habits.For("SOKOL");
            Assert.AreEqual(a.snort, b.snort, "the same every run");
            Assert.IsTrue(a.snort != c.snort || a.guardClick != c.guardClick, "two boxers, two sets of habits");
            Assert.Greater(HumanVoice.Habits.For("TRUMP").snort, HumanVoice.Habits.For("ZOMBIE").snort);

            VoiceProfile v = VoiceProfile.For("MATT", 80f, false);
            foreach (HumanVoice.Habit h in System.Enum.GetValues(typeof(HumanVoice.Habit)))
            {
                float[] x = VoiceSynth.Habit(v, h, new System.Random(3), out VisemeTrack mouth);
                Assert.IsNotNull(mouth, $"{h}: no mouth");
                Assert.That(x.Length / (float)VoiceSynth.Rate, Is.InRange(0.02f, 1.2f), $"{h}: length");
                float peak = 0f;
                foreach (float s in x) { Assert.IsFalse(float.IsNaN(s), $"{h}: NaN"); peak = Mathf.Max(peak, Mathf.Abs(s)); }
                Assert.AreEqual(0.8f, peak, 0.02f, $"{h}: peak");
                CollectionAssert.AreEqual(x, VoiceSynth.Habit(v, h, new System.Random(3), out _), $"{h}: not deterministic");
            }
        }

        [Test]
        public void TheCrowdChantsANamesSyllables()
        {
            var matt = HumanVoice.Syllables("MATT");
            Assert.AreEqual(1, matt.Count);
            Assert.AreEqual(("m", "a", "tt"), matt[0]);
            Assert.AreEqual(2, HumanVoice.Syllables("SOKOL").Count);
            Assert.AreEqual(2, HumanVoice.Syllables("ZOMBIE").Count);
            var mike = HumanVoice.Syllables("MIKE");
            Assert.AreEqual(1, mike.Count, "a silent e");
            Assert.AreEqual("k", mike[0].coda);
            Assert.AreEqual(0, HumanVoice.Syllables("").Count);

            float[] chant = VoiceSynth.Chant("SOKOL", 8, 4);
            Assert.Greater(chant.Length / (float)VoiceSynth.Rate, 1.5f);
            float peak = 0f;
            foreach (float s in chant) { Assert.IsFalse(float.IsNaN(s)); peak = Mathf.Max(peak, Mathf.Abs(s)); }
            Assert.AreEqual(0.85f, peak, 0.01f);
            CollectionAssert.AreEqual(chant, VoiceSynth.Chant("SOKOL", 8, 4));
        }

        [Test]
        public void TheMixAndTheCrowdsRules()
        {
            Assert.Greater(HumanVoice.VoicePerspective(1f), 1f, "a ringside microphone on a close shot");
            Assert.Less(HumanVoice.VoicePerspective(-1f), 0.6f, "the room's out wide");
            Assert.Greater(HumanVoice.Pump(1f), HumanVoice.Pump(0f));
            Assert.Greater(HumanVoice.Pump(0f), 0f, "every landed punch pumps a little");
            Assert.That(HumanVoice.CrowdLag(0f), Is.EqualTo(0.2f).Within(1e-5f));
            Assert.That(HumanVoice.CrowdLag(1f), Is.EqualTo(0.4f).Within(1e-5f));
            Assert.AreEqual(1.3f, HumanVoice.HomeBias(0, 0));
            Assert.AreEqual(0.7f, HumanVoice.HomeBias(1, 0));
            Assert.AreEqual(1f, HumanVoice.HomeBias(1, -1), "a neutral hall");
        }

        [Test]
        public void AWornCellIsMadeInTheBackgroundAndFallsBackUntilThen()
        {
            var m = new VoiceMatrix { gridTakes = 1, Manifest = new VoiceManifest() };
            VoiceProfile v = VoiceProfile.For("MATT", 80f, false);
            AudioClip fresh = m.Pick("MATT", Emotion5.Angry, 2, v);
            Assert.IsFalse(m.Ready5("MATT", Emotion5.Angry, 2, 2));
            AudioClip early = m.Pick("MATT", Emotion5.Angry, 2, HumanVoice.Worn(v, 2, 0.5f), 2);
            Assert.AreSame(fresh, early, "not made yet: the fresh take, not a hitch mid-punch");
            m.WarmCell5("MATT", Emotion5.Angry, 2, HumanVoice.Worn(v, 2, 0.5f), 2);
            Assert.IsTrue(m.Ready5("MATT", Emotion5.Angry, 2, 2));
            Assert.AreNotSame(fresh, m.Pick("MATT", Emotion5.Angry, 2, HumanVoice.Worn(v, 2, 0.5f), 2), "the worn take");
            Assert.IsTrue(VoiceMatrix.GuardIn(Emotion5.Hurt));
            Assert.IsFalse(VoiceMatrix.GuardIn(Emotion5.Celebrate), "the guard is out for the celebration");
        }

        static float Rms(float[] x, int from, int to)
        {
            double sum = 0;
            to = Mathf.Min(to, x.Length);
            for (int i = from; i < to; i++) sum += x[i] * x[i];
            return to > from ? (float)System.Math.Sqrt(sum / (to - from)) : 0f;
        }

        static int Crossings(float[] x)
        {
            int c = 0;
            for (int i = 1; i < x.Length; i++) if ((x[i - 1] < 0f) != (x[i] < 0f)) c++;
            return c;
        }
    }
}
