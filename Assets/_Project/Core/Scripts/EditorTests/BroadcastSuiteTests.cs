using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PoBox.Audio;
using PoBox.Broadcast;
using PoBox.Diag;
using PoBox.EditorTools;
using PoBox.Fx;
using PoBox.Mj;
using PoBox.Online;
using PoBox.Sim;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// Unit tests covering the non-retraining broadcast, rendering, compute, Burst cloth, softbody,
    /// biomechanical telemetry, granular/spatial audio, local AI, venue PCG, replay archive, and
    /// Boxer Forge asset-pipeline modules.
    /// </summary>
    public class BroadcastSuiteTests
    {
        [Test]
        public void QualityGovernorStepsDownOnThermalOrSlowFrames()
        {
            Assert.AreEqual(-1, BroadcastQualityGovernor.EvaluateStep(15f, ThermalLevel.Moderate, 19f, 14.5f));
            Assert.AreEqual(-1, BroadcastQualityGovernor.EvaluateStep(21f, ThermalLevel.Nominal, 19f, 14.5f));
            Assert.AreEqual(0, BroadcastQualityGovernor.EvaluateStep(16.6f, ThermalLevel.Nominal, 19f, 14.5f));
            Assert.AreEqual(1, BroadcastQualityGovernor.EvaluateStep(12f, ThermalLevel.Nominal, 19f, 14.5f));
            Assert.AreEqual(1, BroadcastQualityGovernor.EvaluateStep(12f, ThermalLevel.Light, 19f, 14.5f));
        }

        [Test]
        public void BurstXpbdClothStepsDeterministicallyWithoutNaN()
        {
            var go = new GameObject("TestXpbdCloth");
            try
            {
                var cloth = go.AddComponent<BurstXpbdCloth>();
                cloth.Initialize();
                Assert.Greater(cloth.ParticleCount, 0);
                Assert.Greater(cloth.ConstraintCount, 0);

                for (int i = 0; i < 10; i++)
                    cloth.StepSimulation(1f / 60f);

                Mesh mesh = go.GetComponent<MeshFilter>().sharedMesh;
                Assert.IsNotNull(mesh);
                foreach (Vector3 v in mesh.vertices)
                {
                    Assert.IsFalse(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z), "XPBD vertex became NaN");
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SoftbodyImpactWavePeaksAndDecays()
        {
            float atZero = SoftbodyImpactDeformer.EvaluateWave(0.02f, 0f, 14f, 9.5f);
            float later = Mathf.Abs(SoftbodyImpactDeformer.EvaluateWave(0.02f, 0.3f, 14f, 9.5f));
            Assert.AreEqual(0.02f, atZero, 1e-5f);
            Assert.Less(later, 0.002f);
            Assert.AreEqual(0f, SoftbodyImpactDeformer.EvaluateWave(0.02f, -0.1f, 14f, 9.5f));
        }

        [Test]
        public void FightScienceComputesForceEnergyAndHeadHic()
        {
            FightScienceReading head = FightScienceTelemetry.Compute("MATT", "NICK", PartKind.Head, PunchType.Hook, 15f, 8f, 12.5f);
            Assert.Greater(head.peakForceNewtons, 1500f);
            Assert.AreEqual(28.8f, head.gloveSpeedKmh, 0.1f);
            Assert.Greater(head.kineticEnergyJoules, 90f);
            Assert.Greater(head.headAccelG, 20f);
            Assert.Greater(head.hic15Proxy, 0f);
            StringAssert.Contains("MATT HOOK", head.SummaryLine);

            FightScienceReading body = FightScienceTelemetry.Compute("MATT", "NICK", PartKind.Torso, PunchType.Body, 12f, 7f, 14f);
            Assert.AreEqual(0f, body.headAccelG);
            Assert.AreEqual(0f, body.hic15Proxy);
        }

        [Test]
        public void GranularAudioRendersBoundedStereoGrains()
        {
            var go = new GameObject("TestGranular");
            try
            {
                var engine = go.AddComponent<GranularAudioEngine>();
                var pcm = new float[2048];
                engine.RenderBlock(pcm, 2, crowdLevel: 0.85f, ropeStrain: 0.6f, timeStretch: 0.5f, impactBurst: 0.9f);

                float peak = 0f;
                for (int i = 0; i < pcm.Length; i++)
                {
                    Assert.IsFalse(float.IsNaN(pcm[i]));
                    float a = Mathf.Abs(pcm[i]);
                    if (a > peak) peak = a;
                }
                Assert.Greater(peak, 0.001f, "granular cloud should emit audible signal under excitation");
                Assert.LessOrEqual(peak, 1f, "granular signal must stay bounded within [-1, 1]");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ArenaAcousticsDifferentiatesCloseMicAndWideHall()
        {
            ArenaAcoustics.AcousticPreset close = ArenaAcoustics.Evaluate(2.5f, 3.2f, 10.5f, BoutPhase.Fight);
            ArenaAcoustics.AcousticPreset wide = ArenaAcoustics.Evaluate(11.0f, 3.2f, 10.5f, BoutPhase.Fight);
            Assert.Less(close.decayTime, wide.decayTime);
            Assert.Greater(close.lowPassHz, wide.lowPassHz);
        }

        [Test]
        public void CrossPlatformTtsRoutesPersonas()
        {
            Assert.AreEqual(AnnouncerPersona.Cornerman, CrossPlatformTts.ClassifyPersona("CORNER: Keep your hands high!", 2));
            Assert.AreEqual(AnnouncerPersona.PlayByPlay, CrossPlatformTts.ClassifyPersona("DOWN GOES MATT!", 3));
            Assert.AreEqual(AnnouncerPersona.ColorAnalyst, CrossPlatformTts.ClassifyPersona("Matt is dictating range in Round 2 with crisp counter hooks and clean footwork.", 1));
        }

        [Test]
        public void OfflineTacticalCornerAndLocalLlmParsingWork()
        {
            var red = new TacticalCornerEngine.RoundSnapshot
            {
                fighterName = "MATT",
                opponentName = "ZOMBIE",
                round = 2,
                landed = 14,
                thrown = 30,
                opponentLanded = 8,
                knockdownsScored = 1,
                health01 = 0.82f,
                stamina01 = 0.7f,
                fastestKmh = 31f,
            };
            var blue = new TacticalCornerEngine.RoundSnapshot
            {
                fighterName = "ZOMBIE",
                opponentName = "MATT",
                round = 2,
                landed = 8,
                thrown = 28,
                opponentLanded = 14,
                knockdownsTaken = 1,
                health01 = 0.42f,
                stamina01 = 0.55f,
            };

            StringAssert.StartsWith("CORNER:", TacticalCornerEngine.BuildCornerAdvice(red, 1));
            StringAssert.StartsWith("CORNER:", TacticalCornerEngine.BuildCornerAdvice(blue, 2));
            StringAssert.Contains("MATT", TacticalCornerEngine.BuildColorLine(red, blue));

            string reqJson = LocalLlmCorner.BuildRequestJson("gemma3:1b", "Coach", "Round 1 summary");
            StringAssert.Contains("\"model\":\"gemma3:1b\"", reqJson);

            string parsed = LocalLlmCorner.ParseReplyContent("{\"choices\":[{\"message\":{\"content\":\"Keep that jab snapping!\"}}]}");
            Assert.AreEqual("Keep that jab snapping!", parsed);
            Assert.IsNull(LocalLlmCorner.ParseReplyContent("not valid json"));
        }

        [Test]
        public void WinProbabilityRespondsToEloAndLiveDominance()
        {
            var even = new WinProbabilityModel.StateSnapshot
            {
                redElo = 1200f, blueElo = 1200f,
                redHealth01 = 1f, blueHealth01 = 1f,
                redStamina01 = 1f, blueStamina01 = 1f,
                boutProgress01 = 0f,
            };
            Assert.AreEqual(0.5f, WinProbabilityModel.EvaluateRedWinProbability(even), 0.02f);

            var redDominant = even;
            redDominant.redHealth01 = 0.9f;
            redDominant.blueHealth01 = 0.35f;
            redDominant.redKnockdowns = 2;
            redDominant.redCleanHits = 20;
            redDominant.blueCleanHits = 4;
            redDominant.boutProgress01 = 0.8f;

            float prob = WinProbabilityModel.EvaluateRedWinProbability(redDominant);
            Assert.Greater(prob, 0.85f);
            Assert.LessOrEqual(prob, 0.99f);
        }

        [Test]
        public void HighlightDirectorRanksAndTrimsTopMoments()
        {
            var go = new GameObject("TestHighlights");
            try
            {
                var dir = go.AddComponent<HighlightDirector>();
                dir.RecordCandidate(new HighlightMoment { boutTime = 5f, dramaScore = 30f, label = "JAB" });
                dir.RecordCandidate(new HighlightMoment { boutTime = 15f, dramaScore = 150f, label = "KO", isKnockdown = true });
                dir.RecordCandidate(new HighlightMoment { boutTime = 25f, dramaScore = 65f, label = "FLURRY" });
                dir.RecordCandidate(new HighlightMoment { boutTime = 35f, dramaScore = 45f, label = "COUNTER" });

                Assert.AreEqual(3, dir.TopMoments.Count);
                Assert.AreEqual("KO", dir.TopMoments[0].label);
                Assert.AreEqual("FLURRY", dir.TopMoments[1].label);
                Assert.AreEqual("COUNTER", dir.TopMoments[2].label);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ParametricVenuesEscalateAcrossCupRounds()
        {
            Assert.AreEqual(VenueTier.UndergroundGym, ParametricArenaGenerator.TierForCupRound(0, 0));
            Assert.AreEqual(VenueTier.NeonStreetCage, ParametricArenaGenerator.TierForCupRound(0, 1));
            Assert.AreEqual(VenueTier.VegasPpvArena, ParametricArenaGenerator.TierForCupRound(1, 0));
            Assert.AreEqual(VenueTier.WorldTitleStadium, ParametricArenaGenerator.TierForCupRound(2, 0));

            ArenaVenuePreset.Spec stadium = ArenaVenuePreset.DefaultFor(VenueTier.WorldTitleStadium);
            ArenaVenuePreset.Spec gym = ArenaVenuePreset.DefaultFor(VenueTier.UndergroundGym);
            Assert.Greater(stadium.crowdTiers, gym.crowdTiers);
        }

        [Test]
        public void ReplayArchiveRoundTripsCompressedQposFrames()
        {
            var frames = new double[56 * 10];
            for (int i = 0; i < frames.Length; i++) frames[i] = (i % 19) * 0.05 - 0.4;

            var original = new ReplayArchive
            {
                Seed = 777,
                RedName = "MATT",
                BlueName = "NICK",
                RedFingerprint = 0x12345678u,
                BlueFingerprint = 0x9ABCDEF0u,
                SampleRate = 50f,
                Nq = 56,
                FrameCount = 10,
                QposFrames = frames,
            };

            byte[] bytes = original.ToBytes();
            Assert.Less(bytes.Length, frames.Length * sizeof(double), "GZip float32 archive should compress smaller than raw doubles");

            ReplayArchive loaded = ReplayArchive.FromBytes(bytes);
            Assert.AreEqual(777, loaded.Seed);
            Assert.AreEqual("MATT", loaded.RedName);
            Assert.AreEqual("NICK", loaded.BlueName);
            Assert.AreEqual(original.RedFingerprint, loaded.RedFingerprint);
            Assert.AreEqual(56, loaded.Nq);
            Assert.AreEqual(10, loaded.FrameCount);
            for (int i = 0; i < frames.Length; i++)
                Assert.AreEqual(frames[i], loaded.QposFrames[i], 1e-5);

            Assert.Throws<InvalidDataException>(() => ReplayArchive.FromBytes(new byte[32]));
        }

        [Test]
        public void VideoExporterSanitizesTagsAndBoxerForgeAuditsRoster()
        {
            Assert.AreEqual("matt_ko_r2", VideoClipExporter.SanitizeTag("Matt KO/R2"));
            Assert.AreEqual("clip", VideoClipExporter.SanitizeTag("   "));

            List<BoxerAssetValidator.BoxerAuditResult> audit = BoxerAssetValidator.AuditAllBoxers();
            Assert.AreEqual(8, audit.Count, "PoBox roster should have 8 boxers");
            foreach (BoxerAssetValidator.BoxerAuditResult r in audit)
                Assert.IsTrue(r.hasConfig, $"{r.id} should have config.json");
        }
    }
}
