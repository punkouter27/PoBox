using System.IO;
using System.Linq;
using NUnit.Framework;
using PoBox.Broadcast;
using PoBox.Mj;
using PoBox.Sim;
using UnityEditor;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// Verifies the generic human-player humanoid ('Bob') contract:
    ///   - 108-float command-conditioned observation layout (103 base + 5 player commands, no reordering)
    ///   - MjBoxer.SetPlayerCommand clamping and NaN guards
    ///   - PlayerCommandInput punch pulse latching and clear-on-clear
    ///   - MatchSelection one-player mode state and reset
    ///   - Bob's skinned mesh, prefabs, config, and isolation outside the 8-boxer AI roster
    /// </summary>
    public class PlayerHumanoidTests
    {
        const string BobDir = "Assets/_Project/Agents/Player/Bob";
        const string BobGlb = "Assets/_Project/Environments/Models/SK_Bob.glb";

        [Test]
        public void PlayerObservationContractAppendsFiveCommandsAfter103()
        {
            Assert.AreEqual(103, MjBoxer.ObservationSize);
            Assert.AreEqual(5, MjBoxer.PlayerCommandInputs);
            Assert.AreEqual(108, MjBoxer.PlayerObservationSize);
        }

        [Test]
        public void SetPlayerCommandClampsRangesAndSanitizesNonFinite()
        {
            var go = new GameObject("BobCmdTest");
            try
            {
                var boxer = go.AddComponent<MjBoxer>();
                boxer.SetPlayerCommand(5.0, -5.0, true, false, true);
                Assert.AreEqual(MjBoxer.PlayerFwdMax, boxer.PlayerCmd[0], 1e-9);
                Assert.AreEqual(-MjBoxer.PlayerLatMax, boxer.PlayerCmd[1], 1e-9);
                Assert.AreEqual(1.0, boxer.PlayerCmd[2], 1e-9);
                Assert.AreEqual(0.0, boxer.PlayerCmd[3], 1e-9);
                Assert.AreEqual(1.0, boxer.PlayerCmd[4], 1e-9);

                boxer.SetPlayerCommand(double.NaN, double.PositiveInfinity, false, true, false);
                Assert.AreEqual(0.0, boxer.PlayerCmd[0], 1e-9);
                Assert.AreEqual(0.0, boxer.PlayerCmd[1], 1e-9);
                Assert.AreEqual(0.0, boxer.PlayerCmd[2], 1e-9);
                Assert.AreEqual(1.0, boxer.PlayerCmd[3], 1e-9);
                Assert.AreEqual(0.0, boxer.PlayerCmd[4], 1e-9);

                boxer.ClearPlayerCommand();
                for (int i = 0; i < MjBoxer.PlayerCommandInputs; i++)
                    Assert.AreEqual(0.0, boxer.PlayerCmd[i], 1e-9);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlayerCommandInputLatchesPunchWindowAndMapsHeadingLateralSign()
        {
            var go = new GameObject("BobInputTest");
            try
            {
                var boxer = go.AddComponent<MjBoxer>();
                var input = go.AddComponent<PlayerCommandInput>();
                input.boxer = boxer;
                input.readHardwareInput = false;
                input.punchWindowSeconds = 0.45f;

                input.TriggerLeftPunch();
                // Pressing right (+x = +1) maps to negative MuJoCo heading y (left is +y).
                input.StepCommands(0.02f, new Vector2(1f, 1f), true);
                Assert.AreEqual(1.0, boxer.PlayerCmd[0], 1e-5);
                Assert.AreEqual(-0.6, boxer.PlayerCmd[1], 1e-5);
                Assert.AreEqual(1.0, boxer.PlayerCmd[2], 1e-5);
                Assert.AreEqual(0.0, boxer.PlayerCmd[3], 1e-5);
                Assert.AreEqual(1.0, boxer.PlayerCmd[4], 1e-5);

                // After punch window expires, left punch clears automatically while movement continues.
                input.StepCommands(0.50f, new Vector2(0f, -1f), false);
                Assert.AreEqual(-0.6, boxer.PlayerCmd[0], 1e-5);
                Assert.AreEqual(0.0, boxer.PlayerCmd[1], 1e-5);
                Assert.AreEqual(0.0, boxer.PlayerCmd[2], 1e-5);
                Assert.AreEqual(0.0, boxer.PlayerCmd[4], 1e-5);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ScreenRelativeProjectionMovesBothCornersTowardScreenRightAndLeft()
        {
            // Side camera looking along +Z (screen right = +X, into screen = +Z).
            Vector3 camFwd = Vector3.forward;
            Vector3 camRight = Vector3.right;

            // Player 1 (Red) on the left facing right (+X): Right -> forward (+1), Up -> left strafe (+1).
            Vector2 p1Right = PlayerCommandInput.ProjectScreenMove(new Vector2(1f, 0f), camFwd, camRight, Vector3.right);
            Vector2 p1Up = PlayerCommandInput.ProjectScreenMove(new Vector2(0f, 1f), camFwd, camRight, Vector3.right);
            Assert.AreEqual(1f, p1Right.x, 1e-5f);
            Assert.AreEqual(0f, p1Right.y, 1e-5f);
            Assert.AreEqual(0f, p1Up.x, 1e-5f);
            Assert.AreEqual(1f, p1Up.y, 1e-5f);

            // Player 2 (Green) on the right facing left (-X): Left -> forward (+1), Right -> back (-1), Up -> right strafe (-1).
            Vector2 p2Left = PlayerCommandInput.ProjectScreenMove(new Vector2(-1f, 0f), camFwd, camRight, Vector3.left);
            Vector2 p2Right = PlayerCommandInput.ProjectScreenMove(new Vector2(1f, 0f), camFwd, camRight, Vector3.left);
            Vector2 p2Up = PlayerCommandInput.ProjectScreenMove(new Vector2(0f, 1f), camFwd, camRight, Vector3.left);
            Assert.AreEqual(1f, p2Left.x, 1e-5f);
            Assert.AreEqual(0f, p2Left.y, 1e-5f);
            Assert.AreEqual(-1f, p2Right.x, 1e-5f);
            Assert.AreEqual(0f, p2Right.y, 1e-5f);
            Assert.AreEqual(0f, p2Up.x, 1e-5f);
            Assert.AreEqual(-1f, p2Up.y, 1e-5f);
        }

        [Test]
        public void MatchSelectionOneAndTwoPlayerSetsAndClearsCleanly()
        {
            MatchSelection.Clear();
            Assert.IsFalse(MatchSelection.OnePlayer);
            Assert.IsFalse(MatchSelection.TwoPlayer);
            Assert.IsFalse(MatchSelection.HasHumanPlayer);

            MatchSelection.ChooseOnePlayer("matt", 0);
            Assert.IsTrue(MatchSelection.OnePlayer);
            Assert.IsFalse(MatchSelection.TwoPlayer);
            Assert.IsTrue(MatchSelection.HasHumanPlayer);
            Assert.AreEqual(0, MatchSelection.HumanCorner);
            Assert.AreEqual(MatchSelection.PlayerFighterName, MatchSelection.Red);
            Assert.AreEqual("matt", MatchSelection.Blue);

            MatchSelection.ChooseOnePlayer("nick", 1);
            Assert.IsTrue(MatchSelection.OnePlayer);
            Assert.AreEqual(1, MatchSelection.HumanCorner);
            Assert.AreEqual("nick", MatchSelection.Red);
            Assert.AreEqual(MatchSelection.PlayerFighterName, MatchSelection.Blue);

            MatchSelection.ChooseTwoPlayer();
            Assert.IsFalse(MatchSelection.OnePlayer);
            Assert.IsTrue(MatchSelection.TwoPlayer);
            Assert.IsTrue(MatchSelection.HasHumanPlayer);
            Assert.AreEqual(MatchSelection.PlayerFighterName, MatchSelection.Red);
            Assert.AreEqual(MatchSelection.PlayerFighterName, MatchSelection.Blue);

            var dirGo = new GameObject("SideViewTest");
            try
            {
                var dir = dirGo.AddComponent<BroadcastDirector>();
                Assert.IsTrue(dir.HoldingPlayerSideView, "1P and 2P modes keep the side-on two-shot active");
                MatchSelection.Clear();
                Assert.IsFalse(dir.HoldingPlayerSideView, "AI vs AI bouts use normal broadcast cuts");
            }
            finally
            {
                Object.DestroyImmediate(dirGo);
            }

            Assert.IsFalse(MatchSelection.OnePlayer);
            Assert.IsFalse(MatchSelection.TwoPlayer);
            Assert.IsFalse(MatchSelection.Chosen);

            MatchSelection.ChooseTraining("matt", human: false);
            Assert.IsFalse(MatchSelection.OnePlayer);
            Assert.IsFalse(MatchSelection.TrainingHuman);
            Assert.AreEqual("matt", MatchSelection.TrainingFighter);

            MatchSelection.ChooseTraining(MatchSelection.PlayerFighterName, human: true);
            Assert.IsTrue(MatchSelection.OnePlayer);
            Assert.IsTrue(MatchSelection.TrainingHuman);
            Assert.AreEqual(MatchSelection.PlayerFighterName, MatchSelection.TrainingFighter);

            MatchSelection.Clear();
            Assert.IsFalse(MatchSelection.TrainingHuman);
            Assert.IsNull(MatchSelection.TrainingFighter);
        }

        [Test]
        public void BobAssetsAndRedGreenPrefabsShareModelAndBrainOutsideAiRoster()
        {
            Assert.IsTrue(File.Exists(BobGlb), $"Missing skinned mesh {BobGlb}");
            Assert.IsFalse(Directory.Exists("Assets/_Project/Agents/Boxers/Bob"), "Bob must stay outside the 8-boxer AI roster");

            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BobDir}/Bob.prefab");
            var redPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BobDir}/Bob Red.prefab");
            var greenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BobDir}/Bob Green.prefab");
            Assert.IsNotNull(basePrefab, "Bob.prefab missing");
            Assert.IsNotNull(redPrefab, "Bob Red.prefab missing");
            Assert.IsNotNull(greenPrefab, "Bob Green.prefab missing");

            // Both Red and Green variants inherit the exact same base model & brain asset.
            Assert.AreSame(basePrefab, PrefabUtility.GetCorrespondingObjectFromSource(redPrefab));
            Assert.AreSame(basePrefab, PrefabUtility.GetCorrespondingObjectFromSource(greenPrefab));
            var redBrain = new SerializedObject(redPrefab.GetComponent<MjBoxer>()).FindProperty("policy").objectReferenceValue;
            var greenBrain = new SerializedObject(greenPrefab.GetComponent<MjBoxer>()).FindProperty("policy").objectReferenceValue;
            Assert.IsNotNull(redBrain);
            Assert.AreSame(redBrain, greenBrain);

            var redInput = redPrefab.GetComponent<PlayerCommandInput>();
            var greenInput = greenPrefab.GetComponent<PlayerCommandInput>();
            Assert.IsNotNull(redInput, "Bob Red needs PlayerCommandInput");
            Assert.IsNotNull(greenInput, "Bob Green needs PlayerCommandInput");
            Assert.AreEqual(0, redInput.playerSlot);
            Assert.AreEqual(1, greenInput.playerSlot);

            // Distinct Red and Green corner colors + tinted materials
            Color rc = redPrefab.GetComponent<Fighter>().cornerColor;
            Color gc = greenPrefab.GetComponent<Fighter>().cornerColor;
            Assert.Greater(rc.r, rc.g, "Bob Red should be predominantly red");
            Assert.Greater(gc.g, gc.r, "Bob Green should be predominantly green");
            Assert.IsTrue(redPrefab.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Any(m => m != null && m.name == "M_Bob_Red"));
            Assert.IsTrue(greenPrefab.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Any(m => m != null && m.name == "M_Bob_Green"));

            var cfgText = AssetDatabase.LoadAssetAtPath<TextAsset>($"{BobDir}/config.json");
            Assert.IsNotNull(cfgText, "Bob config.json missing");
            var cfg = JsonUtility.FromJson<BoxerConfig>(cfgText.text);
            Assert.AreEqual(5, cfg.player_commands);
            Assert.AreEqual(21, cfg.joint_order.Length);
            Assert.IsTrue(cfg.obs_state);
            Assert.IsTrue(cfg.speed_limit);
        }
    }
}
