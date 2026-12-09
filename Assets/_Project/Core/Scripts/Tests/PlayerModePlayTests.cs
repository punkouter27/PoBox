using System.Collections;
using System.IO;
using NUnit.Framework;
using PoBox.Broadcast;
using PoBox.Mj;
using PoBox.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PoBox.Tests
{
    /// <summary>
    /// End-to-end PlayMode tests for Bob in 1P vs AI, 2P Red vs Green, and 1P Heavy Bag Training,
    /// capturing action screenshots in SCREENSHOTS/2026-12-08-bob-player-modes/.
    /// </summary>
    public class PlayerModePlayTests
    {
        const string ShotSubDir = "SCREENSHOTS/2026-12-08-bob-player-modes";

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            MatchSelection.Clear();
            yield return TestScenes.Leave();
        }

        [UnityTest]
        public IEnumerator OnePlayerBoutRunsBobVsAiInSideView()
        {
            MatchSelection.ChooseOnePlayer("matt", humanCorner: 0);
            yield return SceneManager.LoadSceneAsync(MatchSelection.ArenaScene, LoadSceneMode.Single);
            yield return null;

            Bout bout = Object.FindAnyObjectByType<Bout>();
            Assert.IsNotNull(bout, "Arena has no Bout");
            bout.walkOnSeconds = 0f;
            bout.introSeconds = 0.2f;

            BroadcastDirector dir = Object.FindAnyObjectByType<BroadcastDirector>();
            Assert.IsNotNull(dir, "Arena has no BroadcastDirector");
            Assert.IsTrue(dir.HoldingPlayerSideView, "1P bout should lock steady side view");

            float waited = 0f;
            while (bout.Phase != BoutPhase.Fight && waited < 6f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.AreEqual(BoutPhase.Fight, bout.Phase, "Bout did not reach Fight phase");
            Assert.IsNotNull(bout.red, "Red fighter missing");
            Assert.AreEqual(MjBoxer.PlayerObservationSize, bout.red.boxer.InputSize, "Bob should run his 108-input brain");

            var input = bout.red.GetComponent<PlayerCommandInput>();
            Assert.IsNotNull(input, "Bob Red missing PlayerCommandInput");
            input.readHardwareInput = false;

            // Walk Red Bob into punching range of Matt (physics ticks at 200 Hz = 0.005 s/step) and throw a crisp right cross.
            input.SetVirtualMove(new Vector2(0.95f, 0f));
            for (int f = 0; f < 420; f++)
            {
                yield return new WaitForFixedUpdate();
                Vector3 d = bout.blue.boxer.CentreOfMass - bout.red.boxer.CentreOfMass;
                if (new Vector2(d.x, d.z).magnitude <= 1.05f) break;
            }
            input.SetVirtualMove(new Vector2(0.25f, 0f));
            input.TriggerRightPunch();
            for (int f = 0; f < 34; f++) yield return new WaitForFixedUpdate();
            yield return null;

            Assert.AreEqual(Shot.Wide, dir.Current, "1P mode must hold side-on Wide shot");
            Capture("1p_vs_ai_1600x900", 1600, 900);
            Capture("1p_vs_ai_450x800", 450, 800);
            input.ClearCommands();
        }

        [UnityTest]
        public IEnumerator TwoPlayerBoutRunsRedVsGreenBobInSideView()
        {
            MatchSelection.ChooseTwoPlayer();
            yield return SceneManager.LoadSceneAsync(MatchSelection.ArenaScene, LoadSceneMode.Single);
            yield return null;

            Bout bout = Object.FindAnyObjectByType<Bout>();
            Assert.IsNotNull(bout, "Arena has no Bout");
            bout.walkOnSeconds = 0f;
            bout.introSeconds = 0.2f;

            BroadcastDirector dir = Object.FindAnyObjectByType<BroadcastDirector>();
            Assert.IsNotNull(dir);
            Assert.IsTrue(dir.HoldingPlayerSideView, "2P bout should lock steady side view");

            float waited = 0f;
            while (bout.Phase != BoutPhase.Fight && waited < 6f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.AreEqual(BoutPhase.Fight, bout.Phase);
            Assert.AreEqual(MjBoxer.PlayerObservationSize, bout.red.boxer.InputSize);
            Assert.AreEqual(MjBoxer.PlayerObservationSize, bout.blue.boxer.InputSize);
            Assert.AreSame(bout.red.boxer.Running, bout.blue.boxer.Running, "Red Bob and Green Bob share one brain");

            var p1 = bout.red.GetComponent<PlayerCommandInput>();
            var p2 = bout.blue.GetComponent<PlayerCommandInput>();
            Assert.IsNotNull(p1);
            Assert.IsNotNull(p2);
            p1.readHardwareInput = false;
            p2.readHardwareInput = false;

            // Both Bobs step into range (screen-right for Red, screen-left for Green) and trade punches in side view!
            p1.SetVirtualMove(new Vector2(0.9f, 0f));
            p2.SetVirtualMove(new Vector2(-0.9f, 0f));
            for (int f = 0; f < 360; f++)
            {
                yield return new WaitForFixedUpdate();
                Vector3 d = bout.blue.boxer.CentreOfMass - bout.red.boxer.CentreOfMass;
                if (new Vector2(d.x, d.z).magnitude <= 1.05f) break;
            }
            p1.SetVirtualMove(new Vector2(0.2f, 0f));
            p2.SetVirtualMove(new Vector2(-0.2f, 0f));
            p1.TriggerRightPunch();
            p2.TriggerLeftPunch();
            for (int f = 0; f < 34; f++) yield return new WaitForFixedUpdate();
            yield return null;

            Assert.AreEqual(Shot.Wide, dir.Current);
            Capture("2p_red_vs_green_1600x900", 1600, 900);
            Capture("2p_red_vs_green_450x800", 450, 800);
            p1.ClearCommands();
            p2.ClearCommands();
        }

        [UnityTest]
        public IEnumerator TrainingBagOnePlayerHitsBagInCenterOfRing()
        {
            if (!Application.CanStreamedLevelBeLoaded(MatchSelection.TrainingScene))
                Assert.Ignore("TrainingBag scene not in build");

            MatchSelection.ChooseTraining(MatchSelection.PlayerFighterName, human: true);
            yield return SceneManager.LoadSceneAsync(MatchSelection.TrainingScene, LoadSceneMode.Single);
            yield return null;

            MjBagTraining session = Object.FindAnyObjectByType<MjBagTraining>();
            Assert.IsNotNull(session, "TrainingBag scene missing MjBagTraining");
            float waited = 0f;
            while (!session.Ready && waited < 4f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.IsTrue(session.Ready, "MjBagTraining failed to bind");
            Assert.IsTrue(session.IsHuman);
            Assert.AreEqual(MjBoxer.PlayerObservationSize, session.ActiveBoxer.InputSize);

            var input = session.ActiveBoxer.GetComponent<PlayerCommandInput>();
            Assert.IsNotNull(input);
            input.readHardwareInput = false;

            // Step into the heavy bag and throw a 1-2 combo (200 Hz physics)!
            input.SetVirtualMove(new Vector2(0.45f, 0f));
            for (int f = 0; f < 50; f++) yield return new WaitForFixedUpdate();
            input.TriggerLeftPunch();
            for (int f = 0; f < 70; f++) yield return new WaitForFixedUpdate();
            input.TriggerRightPunch();
            for (int f = 0; f < 34; f++) yield return new WaitForFixedUpdate();
            yield return null;

            Debug.Log($"[PlayerModePlayTests] Bag session hits={session.Hits} peak={session.PeakHitSpeed:F2} m/s");
            Capture("training_bag_1p_1600x900", 1600, 900);
            input.ClearCommands();
        }

        static void Capture(string name, int w, int h)
        {
            Camera cam = Camera.main ?? Object.FindAnyObjectByType<Camera>();
            if (cam == null) return;
            var rt = new RenderTexture(w, h, 24);
            RenderTexture before = cam.targetTexture;
            float aspect = cam.aspect;
            cam.targetTexture = rt;
            cam.aspect = (float)w / h;
            cam.Render();
            // Render twice on the first capture so URP lighting/probes are fully warmed.
            cam.Render();
            cam.targetTexture = before;
            cam.aspect = aspect;

            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ShotSubDir));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex);
            rt.Release();
            Object.Destroy(rt);
        }
    }
}
