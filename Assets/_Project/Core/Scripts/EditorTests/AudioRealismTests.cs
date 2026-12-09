using System.Collections.Generic;
using NUnit.Framework;
using PoBox.Audio;
using PoBox.Sim;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The 2026-12-09 realism pass: contacts rendered from one force pulse (<see cref="ContactSynth"/>), where on a boxer
    /// a punch landed (<see cref="ContactZones"/>), the breath a fight forces (<see cref="VoiceSynth.PunchHiss"/>,
    /// <see cref="VoiceSynth.Winded"/>), each boxer's breathing (<see cref="BreathModel"/>) and the director's pure parts
    /// (the glove's air, the microphone's view, the sweat).
    /// </summary>
    public class AudioRealismTests
    {
        const int Rate = 22050;

        static ImpactModalSettings Settings() => ScriptableObject.CreateInstance<ImpactModalSettings>();

        [Test]
        public void EveryContactRendersBoundedDeterministicAndEachHitIsItsOwn()
        {
            ImpactModalSettings settings = Settings();
            try
            {
                foreach (ContactKind k in System.Enum.GetValues(typeof(ContactKind)))
                {
                    ModalContactSet set = settings.For(k);
                    var p = new ContactSynth.Params(0.8f, 0.7f, 0.6f, 1.4f);
                    float[] a = ContactSynth.Render(set, p, new System.Random(5), Rate);
                    float[] b = ContactSynth.Render(set, p, new System.Random(5), Rate);
                    float[] c = ContactSynth.Render(set, p, new System.Random(6), Rate);
                    CollectionAssert.AreEqual(a, b, $"{k}: not deterministic for a seed");
                    float peak = 0f;
                    foreach (float x in a)
                    {
                        Assert.IsFalse(float.IsNaN(x) || float.IsInfinity(x), $"{k}: NaN");
                        peak = Mathf.Max(peak, Mathf.Abs(x));
                    }
                    Assert.AreEqual(0.9f, peak, 0.02f, $"{k}: peak");
                    // Another seed is another hit: the same contact, not the same waveform.
                    Assert.Less(Correlation(a, c), 0.95f, $"{k}: two hits are the same shape");
                }
            }
            finally { Object.DestroyImmediate(settings); }
        }

        [Test]
        public void ContactIsLongerTheHarderAndShorterTheFaster()
        {
            ModalContactSet head = ModalContactSet.Head();
            Assert.Greater(ContactSynth.ContactSeconds(head, 1f, 0.5f), ContactSynth.ContactSeconds(head, 0f, 0.5f), "padding crushed");
            Assert.Less(ContactSynth.ContactSeconds(head, 0.5f, 1f), ContactSynth.ContactSeconds(head, 0.5f, 0f), "stiffer the faster");
            // The pulse is zero outside the contact, and a bottomed-out one spikes in the middle.
            float t = 0.01f;
            Assert.AreEqual(0f, ContactSynth.Pulse(-0.001f, t, 1f));
            Assert.AreEqual(0f, ContactSynth.Pulse(t, t, 1f));
            Assert.Greater(ContactSynth.Pulse(t / 2f, t, 1f), ContactSynth.Pulse(t / 2f, t, 0.5f) + 0.2f, "no bottoming out");
        }

        [Test]
        public void FleshRingsForAFewCyclesNotLikeADrum()
        {
            // A head's lowest mode (190 Hz) driven by a pure pulse: after 60 ms the ring has all but gone.
            ModalContactSet head = ModalContactSet.Head();
            head.noiseMix = 0f;
            head.wetGain = 0f;
            head.crackVolume = Vector2.zero;
            head.slapGain = 0f;
            float[] o = ContactSynth.Render(head, new ContactSynth.Params(0.3f, 0.3f), new System.Random(1), Rate);
            float early = Rms(o, 0, (int)(0.02f * Rate)), late = Rms(o, (int)(0.06f * Rate), (int)(0.08f * Rate));
            Assert.Less(late, early * 0.1f, "the skull rings like a woodblock");
        }

        [Test]
        public void TheMicrophoneGivesOnlyOnHeavyShotsAndStaysInBounds()
        {
            Assert.AreEqual(1f, ContactSynth.Drive(0.5f));
            Assert.Greater(ContactSynth.Drive(1f), 3f);
            for (float x = -1f; x <= 1f; x += 0.05f)
            {
                float y = ContactSynth.Saturate(x, 3.5f);
                Assert.LessOrEqual(Mathf.Abs(y), 1.0001f);
                Assert.GreaterOrEqual(Mathf.Abs(y), Mathf.Abs(x) - 1e-4f, "a soft clip lifts, never cuts");
            }
            Assert.AreEqual(2f * 1.5f / 343f, ContactSynth.ReflectionDelay(1.5f), 1e-6f);
            Assert.AreEqual(0f, ContactSynth.ReflectionDelay(0f));
        }

        [Test]
        public void APunchSoundsWhereItLanded()
        {
            // x right, y up, z forward (towards the opponent), from the struck link's centre.
            Assert.AreEqual(ContactKind.Jaw, ContactZones.Classify(PartKind.Head, true, new Vector3(0f, -0.08f, 0.05f), false));
            Assert.AreEqual(ContactKind.Nose, ContactZones.Classify(PartKind.Head, true, new Vector3(0.01f, 0f, 0.1f), false));
            Assert.AreEqual(ContactKind.Temple, ContactZones.Classify(PartKind.Head, true, new Vector3(0.09f, 0.02f, 0f), false));
            Assert.AreEqual(ContactKind.Head, ContactZones.Classify(PartKind.Head, true, new Vector3(0f, 0.06f, 0.08f), false));
            Assert.AreEqual(ContactKind.Liver, ContactZones.Classify(PartKind.Torso, true, new Vector3(0.08f, -0.1f, 0.1f), false));
            Assert.AreEqual(ContactKind.Torso, ContactZones.Classify(PartKind.Torso, true, new Vector3(0f, 0.1f, 0.12f), false));
            Assert.AreEqual(ContactKind.Arm, ContactZones.Classify(PartKind.Forearm, false, Vector3.zero, false));
            Assert.AreEqual(ContactKind.GloveOnGlove, ContactZones.Classify(PartKind.Forearm, false, Vector3.zero, true));
            Assert.AreEqual(ContactKind.GloveOnGlove, ContactZones.Classify(PartKind.Head, false, Vector3.zero, false));
            // The frame: a point ahead of a boxer facing +x is forward, whichever way the world is.
            Vector3 local = ContactZones.Local(new Vector3(1.1f, 1.6f, 0f), new Vector3(1f, 1.6f, 0f), Vector3.right);
            Assert.AreEqual(0.1f, local.z, 1e-5f);
            Assert.AreEqual(0f, local.x, 1e-5f);
            Assert.IsTrue(ContactZones.IsTrunk(ContactKind.Liver));
            Assert.IsTrue(ContactZones.IsHead(ContactKind.Jaw));
        }

        [Test]
        public void ThePunchsBreathIsAShortSibilantRaggedderWhenSpent()
        {
            VoiceProfile matt = VoiceProfile.For("MATT", 80f, false);
            float[] fresh = VoiceSynth.PunchHiss(matt, 0f, new System.Random(2), out VisemeTrack mouth);
            float[] spent = VoiceSynth.PunchHiss(matt, 1f, new System.Random(2), out _);
            Assert.IsNotNull(mouth);
            float freshSec = fresh.Length / (float)VoiceSynth.Rate, spentSec = spent.Length / (float)VoiceSynth.Rate;
            Assert.That(freshSec, Is.InRange(0.05f, 0.09f));
            Assert.Greater(spentSec, freshSec, "a spent boxer's breath is longer");
            // Sibilant: the sign changes far more often than a vowel's (a 5 kHz band crosses zero ~10 000 times a second).
            Assert.Greater(Crossings(fresh) / freshSec, 4000f);
            Assert.Less(Crossings(spent) / spentSec, Crossings(fresh) / freshSec, "a spent one is breathier, lower");
        }

        [Test]
        public void ABodyShotForcesTheAirOutAtOnceAndLongerTheHarder()
        {
            VoiceProfile kim = VoiceProfile.For("KIM", 60f, true);
            float[] soft = VoiceSynth.Winded(kim, 0.2f, new System.Random(4), out VisemeTrack mouth);
            float[] hard = VoiceSynth.Winded(kim, 1f, new System.Random(4), out _);
            Assert.IsNotNull(mouth);
            Assert.Greater(hard.Length, soft.Length);
            // Loud within the first 10 ms: no lead-in.
            float onset = 0f;
            for (int i = 0; i < VoiceSynth.Rate / 100; i++) onset = Mathf.Max(onset, Mathf.Abs(soft[i]));
            Assert.Greater(onset, 0.1f, "the air is not forced out with the contact");
        }

        [Test]
        public void BreathingIsIrregularAndFasterWhenSpent()
        {
            int Count(float tired)
            {
                var m = new BreathModel(16000, 11u) { tired = tired };
                var buf = new float[16000];
                for (int s = 0; s < 40; s++) { System.Array.Clear(buf, 0, buf.Length); m.Render(buf, 1); }
                return m.Cycles;
            }
            int fresh = Count(0.1f), spent = Count(0.95f);
            Assert.Greater(spent, fresh * 2, "a spent boxer breathes faster");

            var model = new BreathModel(16000, 3u) { tired = 0.8f };
            var block = new float[16000];
            for (int s = 0; s < 30; s++) model.Render(block, 1);
            List<float> inhales = model.InhaleSeconds;
            Assert.Greater(inhales.Count, 10);
            float min = float.MaxValue, max = 0f;
            foreach (float x in inhales) { min = Mathf.Min(min, x); max = Mathf.Max(max, x); }
            Assert.Greater(max - min, 0.05f, "every breath the same length: a metronome, not a boxer");
        }

        [Test]
        public void AWindedBoxerHoldsItsBreath()
        {
            var m = new BreathModel(16000, 9u) { tired = 0.9f };
            var buf = new float[16000];
            m.Render(buf, 1);
            m.Winded(1f);
            var held = new float[(int)(0.25f * 16000)];
            m.Render(held, 1);
            // The filters ring down within a few ms; after that the hold is silent.
            Assert.Less(Rms(held, 800, held.Length), 1e-4f);
        }

        [Test]
        public void TheGlovesAirClimbsWithTheFifthPowerOfItsSpeed()
        {
            var range = new Vector2(0f, 10f);
            Assert.AreEqual(1f / 32f, AudioDirector.WhooshLevel(5f, range), 1e-4f);
            Assert.AreEqual(1f, AudioDirector.WhooshLevel(12f, range));
            Assert.AreEqual(0f, AudioDirector.WhooshLevel(3f, new Vector2(3.5f, 9f)));
            Assert.Greater(AudioDirector.WhooshLevel(8f, new Vector2(3.5f, 9f)), AudioDirector.WhooshLevel(6f, new Vector2(3.5f, 9f)) * 2f);
        }

        [Test]
        public void AHitBehindABodyIsHiddenAndFarSoundsAreDarker()
        {
            Vector3 point = Vector3.zero, toward = Vector3.forward;
            Assert.AreEqual(0f, AudioDirector.Occlusion(toward, point, new Vector3(0f, 0f, 5f)), "facing us");
            Assert.AreEqual(1f, AudioDirector.Occlusion(toward, point, new Vector3(0f, 0f, -5f)), "the far side");
            Assert.AreEqual(22000f, AudioDirector.Cutoff(3f, 0f), 1f);
            Assert.AreEqual(7000f, AudioDirector.Cutoff(30f, 0f), 1f);
            Assert.Less(AudioDirector.Cutoff(3f, 1f), 2000f);
        }

        [Test]
        public void TheBoutGetsSweatier()
        {
            var range = new Vector2(0.15f, 1f);
            float first = AudioDirector.WetnessAt(1, 3, 45f, 45f, range), last = AudioDirector.WetnessAt(3, 3, 0f, 45f, range);
            Assert.AreEqual(0.15f, first, 1e-4f);
            Assert.AreEqual(1f, last, 1e-4f);
            Assert.Less(first, AudioDirector.WetnessAt(2, 3, 20f, 45f, range));
        }

        [Test]
        public void LiveContactsReuseTheirClipsAndFollowTheForce()
        {
            ImpactModalSettings settings = Settings();
            settings.levels = 2;
            settings.variants = 1;
            settings.liveVoices = 3;
            try
            {
                ImpactSynth.BuildModal(settings);
                Assert.IsTrue(ImpactSynth.LiveOn);
                var seen = new HashSet<AudioClip>();
                for (int i = 0; i < 7; i++)
                {
                    Assert.IsTrue(ImpactSynth.Live(ContactKind.Jaw, new ContactSynth.Params(0.5f, 0.5f), out AudioClip clip, out _));
                    seen.Add(clip);
                }
                Assert.AreEqual(3, seen.Count, "a ring of three clips, refilled");
                ImpactSynth.Live(ContactKind.Torso, new ContactSynth.Params(0f, 0.5f), out _, out float soft);
                ImpactSynth.Live(ContactKind.Torso, new ContactSynth.Params(1f, 0.5f), out _, out float hard);
                Assert.Greater(hard, soft);
                Assert.IsTrue(ImpactSynth.Normalised(ContactKind.Torso, 30f, -1f, out float f, out float s));
                Assert.AreEqual(1f, f);
                Assert.AreEqual(1f, s, "an unknown speed reads as the force");
            }
            finally { Object.DestroyImmediate(settings); }
        }

        // ------------------------------------------------------------ helpers

        static float Rms(float[] x, int from, int to)
        {
            double sum = 0;
            to = Mathf.Min(to, x.Length);
            for (int i = from; i < to; i++) sum += x[i] * x[i];
            return to > from ? (float)System.Math.Sqrt(sum / (to - from)) : 0f;
        }

        static float Correlation(float[] a, float[] b)
        {
            int n = Mathf.Min(a.Length, b.Length);
            double ab = 0, aa = 0, bb = 0;
            for (int i = 0; i < n; i++) { ab += a[i] * b[i]; aa += a[i] * a[i]; bb += b[i] * b[i]; }
            return (float)(ab / System.Math.Sqrt(aa * bb + 1e-12));
        }

        static int Crossings(float[] x)
        {
            int c = 0;
            for (int i = 1; i < x.Length; i++) if ((x[i - 1] < 0f) != (x[i] < 0f)) c++;
            return c;
        }
    }
}
