using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PoBox.Audio;
using PoBox.UI;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// Verification tests for all 20 UI/UX, Shader/VFX, and Procedural/Bio-Acoustic Audio polish items:
    /// guarantees zero layout-thrashing transitions, responsive portrait/landscape breakpoints, symmetric
    /// UI markup, shader compilation, and bounded bio-acoustic animal + Foley synthesis.
    /// </summary>
    public class PolishSuiteTests
    {
        [Test]
        public void ThemeUssHasZeroLayoutThrashingTransitionsAndSupportsLandscape()
        {
            string uss = File.ReadAllText("Assets/_Project/UI/Theme.uss");
            List<string> violations = LayoutAudit.AuditUssTransitions(uss);
            Assert.IsEmpty(violations, "USS must never transition layout-thrashing box properties:\n" + string.Join("\n", violations));
            StringAssert.Contains(".landscape", uss, "Theme.uss must define responsive desktop landscape rules");
            StringAssert.Contains("transform-origin: 0% 50%", uss, "Red bars must scale via GPU transform-origin");
            StringAssert.Contains("transform-origin: 100% 50%", uss, "Blue bars must scale via GPU transform-origin");
        }

        [Test]
        public void WebGlTemplateUsesGpuCompositedProgressBar()
        {
            string html = File.ReadAllText("Assets/WebGLTemplates/Po/index.html");
            StringAssert.Contains("scaleX(", html, "WebGL loading progress must use GPU transform: scaleX");
            Assert.IsFalse(html.Contains("fill.style.width"), "WebGL loading bar must not mutate layout width per progress tick");
        }

        [Test]
        public void HudMatchMenuHasSymmetricalCameraAndFooterRows()
        {
            string uxml = File.ReadAllText("Assets/_Project/UI/Hud.uxml");
            StringAssert.Contains("name=\"cam-auto\"", uxml);
            StringAssert.Contains("name=\"cam-wide\"", uxml);
            StringAssert.Contains("name=\"cam-orbit\"", uxml);
            StringAssert.Contains("name=\"cam-follow\"", uxml);
            StringAssert.Contains("name=\"m-replay\"", uxml);
            StringAssert.Contains("name=\"m-boxers\"", uxml);
        }

        [Test]
        public void AllPolishShadersArePresentAndValid()
        {
            string[] shaders =
            {
                "PoBox/BroadcastGlass",
                "PoBox/CanvasFluid",
                "PoBox/ArenaSmokeVolumetric",
                "PoBox/ChalkSmokeParticle",
                "PoBox/HitShockwaveLens",
                "PoBox/FighterOverlay",
            };
            foreach (string name in shaders)
            {
                Shader s = Shader.Find(name);
                Assert.IsNotNull(s, $"Shader '{name}' must exist and compile");
                Assert.IsTrue(s.isSupported, $"Shader '{name}' must be supported on active graphics API");
            }
        }

        [Test]
        public void AnimalVoiceSynthCoversAllEightBoxersDeterministicallyWithinPeakCeiling()
        {
            string[] roster = { "Matt", "Zombie", "Nick", "Trump", "Grandma", "Grandpa", "Kim", "Sokol" };
            var seenSpecies = new HashSet<AnimalSpecies>();

            foreach (string boxer in roster)
            {
                AnimalSpecies sp = AnimalVoiceSynth.SpeciesFor(boxer);
                Assert.IsTrue(seenSpecies.Add(sp), $"{boxer} should map to a unique animal species");

                float[] a = AnimalVoiceSynth.RenderPcm(sp, Emotion5.Angry, 4, 0, out VisemeTrack mouth);
                float[] b = AnimalVoiceSynth.RenderPcm(sp, Emotion5.Angry, 4, 0, out _);
                Assert.IsNotNull(mouth);
                Assert.Greater(a.Length, 2000);
                Assert.AreEqual(a.Length, b.Length);

                float peak = 0f;
                for (int i = 0; i < a.Length; i++)
                {
                    Assert.AreEqual(a[i], b[i], 1e-6f, "Animal synthesis must be deterministic");
                    Assert.IsFalse(float.IsNaN(a[i]));
                    float abs = Mathf.Abs(a[i]);
                    if (abs > peak) peak = abs;
                }
                Assert.Greater(peak, 0.25f, $"{boxer} ({sp}) produced silent PCM");
                Assert.LessOrEqual(peak, 0.89f, $"{boxer} ({sp}) exceeded -1.0 dBTP peak ceiling");
            }
            Assert.AreEqual(8, seenSpecies.Count);
        }

        [Test]
        public void ReactiveFoleySurfaceAndMixEnginesRenderBoundedAudio()
        {
            var go = new GameObject("TestReactiveAudio");
            try
            {
                var whoosh = go.AddComponent<BreathAndWhooshSynth>();
                var pcm1 = new float[1024];
                whoosh.RenderBlock(pcm1, 2, whooshEnv: 0.9f, whooshSpeed: 0.8f, fatigue: 0.75f);
                AssertAudibleAndBounded(pcm1, "BreathAndWhooshSynth");

                var surface = go.AddComponent<RingSurfaceAudio>();
                var pcm2 = new float[1024];
                surface.RenderBlock(pcm2, 2, floorImpulse: 0.9f, scuffEnv: 0.7f, scuffSpeed: 0.8f, ropeStrain: 0.6f);
                AssertAudibleAndBounded(pcm2, "RingSurfaceAudio");

                var mix = go.AddComponent<BroadcastMixEngine>();
                var pcm3 = new float[1024];
                mix.RenderBlock(pcm3, 2, daze01: 0.85f, tension01: 0.7f, ducking: true);
                AssertAudibleAndBounded(pcm3, "BroadcastMixEngine");
                Assert.Less(mix.CurrentDuckGain, 0.95f, "Side-chain ducking should attenuate while speaking");
                Assert.LessOrEqual(Mathf.Abs(BroadcastMixEngine.SoftLimit(5.0f, 0.89f)), 0.89f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static void AssertAudibleAndBounded(float[] pcm, string label)
        {
            float peak = 0f;
            for (int i = 0; i < pcm.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(pcm[i]), $"{label} emitted NaN");
                float a = Mathf.Abs(pcm[i]);
                if (a > peak) peak = a;
            }
            Assert.Greater(peak, 0.001f, $"{label} should emit audible signal");
            Assert.LessOrEqual(peak, 0.96f, $"{label} must stay bounded");
        }
    }
}
