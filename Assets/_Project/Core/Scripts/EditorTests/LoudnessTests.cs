using System;
using NUnit.Framework;
using PoBox.Audio;

namespace PoBox.EditorTests
{
    /// <summary>
    /// The import check's meter and rules (owner's spec 2026-12-02, item 12), on signals whose answers are known: a
    /// full-scale 997 Hz sine in one channel is -3.01 LUFS (BS.1770's own reference), silence is gated out, a sine at a
    /// quarter of the rate sampled 45 degrees off its crests reads -3 dB at the samples and 0 dBTP between them.
    /// </summary>
    public class LoudnessTests
    {
        const int Rate = 48000;

        static float[] Sine(double hz, double amplitude, double seconds, int channels = 1, double phase = 0.0, int rate = Rate)
        {
            int frames = (int)(seconds * rate);
            var s = new float[frames * channels];
            for (int i = 0; i < frames; i++)
                for (int c = 0; c < channels; c++)
                    s[i * channels + c] = (float)(amplitude * Math.Sin(2.0 * Math.PI * hz * i / rate + phase));
            return s;
        }

        [Test]
        public void AFullScaleSineIsMinusThreeLufs()
        {
            Assert.AreEqual(-3.01, Loudness.Integrated(Sine(997, 1.0, 5.0), 1, Rate), 0.05, "mono, the standard's reference");
            Assert.AreEqual(-0.0, Loudness.Integrated(Sine(997, 1.0, 5.0, 2), 2, Rate), 0.05, "the same in both channels is 3 dB more");
            Assert.AreEqual(-3.01 - 6.02, Loudness.Integrated(Sine(997, 0.5, 5.0), 1, Rate), 0.05, "half the amplitude is 6 dB less");
            Assert.AreEqual(-3.01, Loudness.Integrated(Sine(997, 1.0, 5.0, 1, 0.0, 44100), 1, 44100), 0.05, "the weighting is worked out for other rates");
            // The K-weighting lifts the top: a 4 kHz tone measures louder than a 1 kHz one of the same level, a 30 Hz one quieter.
            Assert.Greater(Loudness.Integrated(Sine(4000, 1.0, 3.0), 1, Rate), -3.01 + 2.0);
            Assert.Less(Loudness.Integrated(Sine(30, 1.0, 3.0), 1, Rate), -3.01 - 1.0);
        }

        [Test]
        public void SilenceIsGatedOutAndAGruntIsStillMeasured()
        {
            float[] tone = Sine(997, 0.1, 4.0), padded = new float[tone.Length * 3];
            Array.Copy(tone, 0, padded, tone.Length, tone.Length);   // 4 s of silence, the tone, 4 s of silence
            // Counted, the 8 s of silence would take it 4.8 dB down (a third of the power); gated out, only the blocks
            // straddling the tone's ends (above the relative gate, so kept, as the standard has it) move it, ~0.3 dB.
            Assert.AreEqual(Loudness.Integrated(tone, 1, Rate), Loudness.Integrated(padded, 1, Rate), 0.5, "the silence counted");
            Assert.AreEqual(double.NegativeInfinity, Loudness.Integrated(new float[Rate], 1, Rate));
            Assert.AreEqual(double.NegativeInfinity, Loudness.Integrated(Sine(997, 1e-5, 2.0), 1, Rate), "under the -70 gate");
            Assert.AreEqual(-3.01, Loudness.Integrated(Sine(997, 1.0, 0.25), 1, Rate), 0.3, "shorter than a block: one block of its own");
            Assert.AreEqual(double.NegativeInfinity, Loudness.Integrated(new float[0], 1, Rate));
        }

        [Test]
        public void TheTruePeakIsFoundBetweenTheSamples()
        {
            float[] between = Sine(Rate / 4.0, 1.0, 1.0, 1, Math.PI / 4);   // every sample at ±0.707
            Assert.AreEqual(-3.01, Loudness.SamplePeakDb(between), 0.01);
            Assert.AreEqual(0.0, Loudness.TruePeakDb(between, 1, Rate), 0.2, "the crests between the samples were missed");
            float[] on = Sine(997, 0.5, 1.0);
            Assert.AreEqual(-6.02, Loudness.TruePeakDb(on, 1, Rate), 0.05, "a slow sine's true peak is its sample peak");
            Assert.AreEqual(double.NegativeInfinity, Loudness.TruePeakDb(new float[100], 1, Rate));
        }

        static float[] AtMinus16() => Sine(997, Math.Pow(10.0, (-16.0 + 3.01) / 20.0), 2.0);

        [Test]
        public void TheStandardIsFortyEightKilohertzMinusSixteenLufsAndMinusOneDbtp()
        {
            CueCheck.Report ok = CueCheck.Check("VOX_Matt_Hurt_03.wav", AtMinus16(), 1, Rate);
            Assert.IsTrue(ok.Ok, ok.ToString());
            Assert.AreEqual(-16.0, ok.lufs, 0.1);

            CueCheck.Report loud = CueCheck.Check("VOX_Matt_Hurt_03.wav", Sine(997, 0.9, 2.0), 1, Rate);
            Assert.IsFalse(loud.Ok);
            StringAssert.Contains("LUFS, not -16", loud.ToString());
            StringAssert.Contains("dB to fix", loud.ToString());

            float[] hot = AtMinus16();
            hot[Rate / 2] = 0.99f;   // one spike near full scale: loudness barely moves, the peak is over
            CueCheck.Report spike = CueCheck.Check("VOX_Matt_Hurt_03.wav", hot, 1, Rate);
            StringAssert.Contains("dBTP, over -1.0", spike.ToString());

            StringAssert.Contains("44100 Hz, not 48000", CueCheck.Check("VOX_Matt_Hurt_03.wav", Sine(997, 0.22, 2.0, 1, 0.0, 44100), 1, 44100).ToString());
            StringAssert.Contains("the level is 01 to 05", CueCheck.Check("VOX_Matt_Hurt_9.wav", AtMinus16(), 1, Rate).ToString());
            StringAssert.Contains("silent", CueCheck.Check("VOX_Matt_Hurt_03.wav", new float[Rate], 1, Rate).ToString());
            StringAssert.Contains("no audio", CueCheck.Check("VOX_Matt_Hurt_03.wav", null, 1, Rate).ToString());
        }

        [Test]
        public void AWavIsReadFromItsBytes()
        {
            float[] stereo = Sine(440, 0.5, 0.1, 2);
            byte[] file = CueCheck.WriteWav16(stereo, 2, Rate);
            Assert.IsTrue(CueCheck.ReadWav(file, out float[] back, out int channels, out int rate, out string why), why);
            Assert.AreEqual(2, channels);
            Assert.AreEqual(Rate, rate);
            Assert.AreEqual(stereo.Length, back.Length);
            for (int i = 0; i < back.Length; i++) Assert.AreEqual(stereo[i], back[i], 1.0 / 32768 + 1e-6);

            // 24-bit, by hand: -1, 0, just under +1.
            byte[] b24 = CueCheck.WriteWav16(new float[0], 1, Rate);
            Array.Resize(ref b24, 44 + 9);
            BitConverter.GetBytes((short)24).CopyTo(b24, 34);
            BitConverter.GetBytes(9).CopyTo(b24, 40);
            byte[] s24 = { 0x00, 0x00, 0x80, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0x7F };
            s24.CopyTo(b24, 44);
            Assert.IsTrue(CueCheck.ReadWav(b24, out back, out _, out _, out why), why);
            Assert.AreEqual(-1f, back[0]);
            Assert.AreEqual(0f, back[1]);
            Assert.AreEqual(1f, back[2], 1e-6);

            Assert.IsFalse(CueCheck.ReadWav(new byte[] { 1, 2, 3 }, out _, out _, out _, out why));
            StringAssert.Contains("RIFF", why);
            Assert.IsFalse(CueCheck.ReadWav(null, out _, out _, out _, out _));
        }
    }
}
