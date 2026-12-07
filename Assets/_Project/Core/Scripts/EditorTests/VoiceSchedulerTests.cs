using NUnit.Framework;
using PoBox.Audio;

namespace PoBox.EditorTests
{
    /// <summary>
    /// Who may speak now (owner's spec 2026-12-02, items 10 and 15): the 0..1 to level 1..5 mapping in equal fifths, at
    /// most N voices, one line a boxer, a cooldown a boxer, a line at 4-5 cutting in over a weaker one (and the one it
    /// replaces named, so it can be faded), and the fade itself starting at full and ending at silence with no corner.
    /// </summary>
    public class VoiceSchedulerTests
    {
        static VoiceScheduler New(int voices = 4) => new VoiceScheduler { maxVoices = voices };

        [Test]
        public void StrengthLevelsSingleBoxerCooldownAndPreemption()
        {
            Assert.AreEqual(1, VoiceMatrix.Level(0f));
            Assert.AreEqual(1, VoiceMatrix.Level(0.199f));
            Assert.AreEqual(2, VoiceMatrix.Level(0.2f));
            Assert.AreEqual(2, VoiceMatrix.Level(0.399f));
            Assert.AreEqual(3, VoiceMatrix.Level(0.4f));
            Assert.AreEqual(3, VoiceMatrix.Level(0.5f));
            Assert.AreEqual(4, VoiceMatrix.Level(0.6f));
            Assert.AreEqual(5, VoiceMatrix.Level(0.8f));
            Assert.AreEqual(5, VoiceMatrix.Level(1f));
            Assert.AreEqual(1, VoiceMatrix.Level(-3f), "below 0 is 0");
            Assert.AreEqual(5, VoiceMatrix.Level(7f), "above 1 is 1");
            Assert.AreEqual(1, VoiceMatrix.Level(float.NaN));
            var count = new int[6];
            for (int i = 0; i < 1000; i++) count[VoiceMatrix.Level((i + 0.5f) / 1000f)]++;
            for (int l = 1; l <= 5; l++) Assert.AreEqual(200, count[l], $"level {l}");

            VoiceScheduler s = New();
            Assert.IsTrue(s.Ask("MATT", 2, 0.0, 1.0, 1.5).Plays);
            Assert.AreEqual(VoiceScheduler.Verdict.Busy, s.Ask("MATT", 3, 0.5, 1.0, 1.5).verdict, "a weaker line talked over its own");
            Assert.AreEqual(VoiceScheduler.Verdict.Cooldown, s.Ask("MATT", 3, 1.2, 1.0, 1.5).verdict, "spoke again inside the cooldown");
            Assert.IsTrue(s.Ask("MATT", 3, 1.5, 1.0, 1.5).Plays, "the cooldown ran out, the line should play");
            Assert.IsTrue(s.Ask("KIM", 1, 1.6, 1.0, 1.5).Plays, "another boxer is not held up by this one");

            VoiceScheduler s2 = New();
            VoiceScheduler.Decision first = s2.Ask("MATT", 2, 0.0, 2.0, 0.5);
            VoiceScheduler.Decision cut = s2.Ask("MATT", 4, 0.3, 1.0, 0.5);
            Assert.IsTrue(cut.Plays);
            Assert.AreEqual(first.id, cut.replaces, "the line cut off is the one to fade");
            Assert.IsFalse(s2.IsPlaying(first.id));
            Assert.IsTrue(s2.IsPlaying(cut.id));
            Assert.AreEqual(1, s2.Playing);
            Assert.AreEqual(VoiceScheduler.Verdict.Busy, s2.Ask("MATT", 4, 0.4, 1.0, 0.5).verdict, "as strong is not stronger");
            Assert.IsTrue(s2.Ask("MATT", 5, 0.5, 1.0, 0.5).Plays, "5 over 4");
            s2.Clear();
            Assert.IsTrue(s2.Ask("MATT", 1, 0.0, 0.1, 3.0).Plays);
            Assert.AreEqual(VoiceScheduler.Verdict.Cooldown, s2.Ask("MATT", 3, 1.0, 0.1, 3.0).verdict);
            VoiceScheduler.Decision strong = s2.Ask("MATT", 4, 1.0, 0.1, 3.0);
            Assert.IsTrue(strong.Plays);
            Assert.AreEqual(-1, strong.replaces, "nothing was sounding: nothing to fade");
        }

        [Test]
        public void VoiceCapWeakestReplacementAndMustPlay()
        {
            VoiceScheduler s = New(3);
            int a = s.Ask("A", 3, 0.0, 5.0, 0.0).id, b = s.Ask("B", 1, 0.1, 5.0, 0.0).id, c = s.Ask("C", 1, 0.2, 5.0, 0.0).id;
            Assert.AreEqual(3, s.Playing);
            Assert.AreEqual(VoiceScheduler.Verdict.Full, s.Ask("D", 3, 0.3, 1.0, 0.0).verdict, "a fourth voice at 3 got in");
            VoiceScheduler.Decision d = s.Ask("D", 4, 0.4, 1.0, 0.0);
            Assert.IsTrue(d.Plays);
            Assert.AreEqual(b, d.replaces, "the weakest, and of those the oldest, makes room");
            Assert.AreEqual(3, s.Playing, "never more than the limit");
            Assert.AreEqual(c, s.Ask("E", 5, 0.5, 1.0, 0.0).replaces);
            Assert.AreEqual(a, s.Ask("F", 5, 0.6, 1.0, 0.0).replaces, "3 is weaker than 5");
            Assert.AreEqual(VoiceScheduler.Verdict.Full, s.Ask("G", 4, 0.7, 1.0, 0.0).verdict, "nothing weaker than 4 left to replace");
            Assert.IsTrue(s.Ask("G", 1, 10.0, 1.0, 0.0).Plays);
            Assert.AreEqual(1, s.Playing);

            VoiceScheduler s1 = New(1);
            int groan = s1.Ask("MATT", 5, 0.0, 3.0, 0.0).id;
            Assert.AreEqual(VoiceScheduler.Verdict.Busy, s1.Ask("MATT", 5, 0.1, 1.0, 0.0).verdict);
            VoiceScheduler.Decision roar = s1.Ask("MATT", 1, 0.2, 1.0, 0.0, must: true);
            Assert.IsTrue(roar.Plays, "the result was not heard");
            Assert.AreEqual(groan, roar.replaces);
            Assert.AreEqual(roar.id, s1.Ask("KIM", 2, 0.3, 1.0, 0.0, must: true).replaces, "full: a must line replaces the weakest even at its own level");
        }

        [Test]
        public void DeterminismAndSmoothEqualPowerFade()
        {
            string Run()
            {
                VoiceScheduler s = New(2);
                var log = new System.Text.StringBuilder();
                for (int i = 0; i < 200; i++)
                {
                    string who = "B" + (i * 7 % 5);
                    int level = 1 + i * 3 % 5;
                    VoiceScheduler.Decision d = s.Ask(who, level, i * 0.13, 0.4 + i % 3 * 0.3, 0.6);
                    log.Append(d.verdict).Append(d.replaces).Append(',');
                }
                return log.ToString();
            }
            Assert.AreEqual(Run(), Run());

            const double T = 0.03;
            Assert.AreEqual(1f, VoiceScheduler.FadeGain(0.0, T));
            Assert.AreEqual(0f, VoiceScheduler.FadeGain(T, T));
            Assert.AreEqual(0f, VoiceScheduler.FadeGain(1.0, T));
            Assert.AreEqual(0f, VoiceScheduler.FadeGain(0.01, 0.0), "no fade: off at once");
            Assert.AreEqual(System.Math.Sqrt(0.5), VoiceScheduler.FadeGain(T / 2, T), 1e-6, "equal power at the middle");
            float last = 1f, biggest = 0f;
            for (int i = 1; i <= 1440; i++)
            {
                float g = VoiceScheduler.FadeGain(i / 48000.0, T);
                Assert.LessOrEqual(g, last, "the fade went back up");
                biggest = System.Math.Max(biggest, last - g);
                last = g;
            }
            Assert.AreEqual(0f, last);
            Assert.Less(biggest, 0.002f, "a step in the fade would click");
        }
    }
}
