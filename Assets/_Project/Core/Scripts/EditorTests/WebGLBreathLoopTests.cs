using NUnit.Framework;
using PoBox.Audio;
using UnityEngine;

namespace PoBox.EditorTests
{
    public class WebGLBreathLoopTests
    {
        [Test]
        public void RenderLoopSamplesIsBoundedAudibleAndScalesWithTiredness()
        {
            float[] fresh = BreathModel.RenderLoopSamples(22050, 17u, 0.20f, 110f, 1f, 2.8f, 0.16f);
            float[] spent = BreathModel.RenderLoopSamples(22050, 17u, 0.90f, 110f, 1f, 2.8f, 0.16f);

            Assert.AreEqual(Mathf.RoundToInt(2.8f * 22050), fresh.Length);
            Assert.AreEqual(fresh.Length, spent.Length);

            float rmsFresh = Rms(fresh, out float peakFresh);
            float rmsSpent = Rms(spent, out float peakSpent);

            Assert.Greater(rmsFresh, 1e-4f, "Fresh WebGL breath loop should be audible");
            Assert.Greater(rmsSpent, rmsFresh * 2.0f, "Spent WebGL breath loop should be substantially louder than fresh");
            Assert.LessOrEqual(peakFresh, 0.95f);
            Assert.LessOrEqual(peakSpent, 0.95f);
        }

        [Test]
        public void TierForBucketsFreshWorkingAndSpent()
        {
            Assert.AreEqual(0, BreathModel.TierFor(0.1f));
            Assert.AreEqual(1, BreathModel.TierFor(0.55f));
            Assert.AreEqual(2, BreathModel.TierFor(0.85f));
        }

        static float Rms(float[] samples, out float peak)
        {
            double sum = 0.0;
            peak = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                Assert.IsFalse(float.IsNaN(s) || float.IsInfinity(s), "NaN/Inf in breath loop");
                float a = Mathf.Abs(s);
                if (a > peak) peak = a;
                sum += s * s;
            }
            return Mathf.Sqrt((float)(sum / samples.Length));
        }
    }
}
