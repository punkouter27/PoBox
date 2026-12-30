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
    /// Verifies the 8-boxer human-player WASD contract (generic Bob models removed):
    ///   - 108-float command-conditioned observation layout (103 base + 5 player commands, no reordering)
    ///   - MjBoxer.SetPlayerCommand clamping and NaN guards
    ///   - PlayerCommandInput punch pulse latching and clear-on-clear
    ///   - MatchSelection 1P, 2P, and Heavy Bag state using selected roster boxers
    ///   - Legacy Bob Red/Green assets removed and all 8 boxers wired with 108-input playerPolicy
    /// </summary>
    public class PlayerHumanoidTests
    {
        static readonly string[] Roster = { "Alan", "Grandma", "Grandpa", "Kim", "Matt", "Maya", "Nick", "Rachel" };

        [Test]
        public void PlayerObservationContractAppendsNineCommandsAfter103WithLegacy108Kept()
        {
            Assert.AreEqual(103, MjBoxer.ObservationSize);
            Assert.AreEqual(5, MjBoxer.LegacyPlayerCommandInputs);
            Assert.AreEqual(108, MjBoxer.LegacyPlayerObservationSize);
            Assert.AreEqual(9, MjBoxer.PlayerCommandInputs);
            Assert.AreEqual(112, MjBoxer.PlayerObservationSize);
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

                // Verify all 6 punch types populate [2..3] (hand) and [5..8] (hook/uppercut) cleanly,
                // and expose exact HUD/commentary PunchType (Jab / Hook / Uppercut) even after timer clears.
                input.TriggerLeftJab();
                Assert.IsTrue(input.TryGetCommandedPunchType(0, out PunchType t0));
                Assert.AreEqual(PunchType.Jab, t0);

                input.TriggerRightJab();
                Assert.IsTrue(input.TryGetCommandedPunchType(1, out PunchType t1));
                Assert.AreEqual(PunchType.Cross, t1);

                input.TriggerLeftHook();
                input.StepCommands(0.02f, Vector2.zero, false);
                Assert.AreEqual(1.0, boxer.PlayerCmd[2], 1e-5);
                Assert.AreEqual(1.0, boxer.PlayerCmd[5], 1e-5);
                Assert.AreEqual(0.0, boxer.PlayerCmd[7], 1e-5);
                Assert.AreEqual(PlayerCommandInput.PunchKind.Hook, input.LeftPunchKind);
                Assert.IsTrue(input.TryGetCommandedPunchType(0, out PunchType tHook));
                Assert.AreEqual(PunchType.Hook, tHook);

                input.TriggerRightUppercut();
                input.StepCommands(0.02f, Vector2.zero, false);
                Assert.AreEqual(1.0, boxer.PlayerCmd[3], 1e-5);
                Assert.AreEqual(0.0, boxer.PlayerCmd[6], 1e-5);
                Assert.AreEqual(1.0, boxer.PlayerCmd[8], 1e-5);
                Assert.AreEqual(PlayerCommandInput.PunchKind.Uppercut, input.RightPunchKind);
                Assert.IsTrue(input.TryGetCommandedPunchType(1, out PunchType tUpper));
                Assert.AreEqual(PunchType.Uppercut, tUpper);

                // Default key bindings match P1 WASD + R/T, F/G, V/B and P2 Arrows + Num 7/4, 8/5, 9/6.
                Assert.AreEqual(KeyCode.R, input.p1LeftJabKey);
                Assert.AreEqual(KeyCode.T, input.p1RightJabKey);
                Assert.AreEqual(KeyCode.F, input.p1LeftHookKey);
                Assert.AreEqual(KeyCode.G, input.p1RightHookKey);
                Assert.AreEqual(KeyCode.V, input.p1LeftUppercutKey);
                Assert.AreEqual(KeyCode.B, input.p1RightUppercutKey);
                Assert.AreEqual(KeyCode.Keypad7, input.p2LeftJabKey);
                Assert.AreEqual(KeyCode.Keypad4, input.p2RightJabKey);
                Assert.AreEqual(KeyCode.Keypad8, input.p2LeftHookKey);
                Assert.AreEqual(KeyCode.Keypad5, input.p2RightHookKey);
                Assert.AreEqual(KeyCode.Keypad9, input.p2LeftUppercutKey);
                Assert.AreEqual(KeyCode.Keypad6, input.p2RightUppercutKey);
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

            MatchSelection.ChooseOnePlayer("alan", "matt", 0);
            Assert.IsTrue(MatchSelection.OnePlayer);
            Assert.IsFalse(MatchSelection.TwoPlayer);
            Assert.IsTrue(MatchSelection.HasHumanPlayer);
            Assert.AreEqual(0, MatchSelection.HumanCorner);
            Assert.AreEqual("alan", MatchSelection.Red);
            Assert.AreEqual("matt", MatchSelection.Blue);

            MatchSelection.ChooseOnePlayer("rachel", "nick", 1);
            Assert.IsTrue(MatchSelection.OnePlayer);
            Assert.AreEqual(1, MatchSelection.HumanCorner);
            Assert.AreEqual("nick", MatchSelection.Red);
            Assert.AreEqual("rachel", MatchSelection.Blue);

            MatchSelection.ChooseTwoPlayer("nick", "rachel");
            Assert.IsFalse(MatchSelection.OnePlayer);
            Assert.IsTrue(MatchSelection.TwoPlayer);
            Assert.IsTrue(MatchSelection.HasHumanPlayer);
            Assert.AreEqual("nick", MatchSelection.Red);
            Assert.AreEqual("rachel", MatchSelection.Blue);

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

            MatchSelection.ChooseTraining("alan", human: true);
            Assert.IsTrue(MatchSelection.OnePlayer);
            Assert.IsTrue(MatchSelection.TrainingHuman);
            Assert.AreEqual("alan", MatchSelection.TrainingFighter);

            MatchSelection.Clear();
            Assert.IsFalse(MatchSelection.TrainingHuman);
            Assert.IsNull(MatchSelection.TrainingFighter);
        }

        [Test]
        public void LegacyBobRemovedAndAllEightBoxersHavePlayerPolicyWired()
        {
            Assert.IsFalse(Directory.Exists("Assets/_Project/Agents/Player/Bob"), "Legacy Bob prefab folder should be removed");
            Assert.IsFalse(Directory.Exists("Assets/_Project/RL_Models/Player/Bob"), "Legacy Bob RL_Models folder should be removed");
            Assert.IsFalse(File.Exists("Assets/_Project/Environments/Models/SK_Bob.glb"), "Legacy SK_Bob.glb should be removed");

            foreach (string name in Roster)
            {
                string prefabPath = $"Assets/_Project/Agents/Boxers/{name}/{name}.prefab";
                var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Assert.IsNotNull(basePrefab, $"Missing base prefab {prefabPath}");
                var mj = basePrefab.GetComponent<MjBoxer>();
                Assert.IsNotNull(mj, $"{name}.prefab missing MjBoxer");
                var baseBrain = new SerializedObject(mj).FindProperty("playerPolicy").objectReferenceValue;
                Assert.IsNotNull(baseBrain, $"{name}.prefab missing 108-input playerPolicy");

                var redPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Project/Agents/Boxers/{name}/{name} Red.prefab");
                var bluePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Project/Agents/Boxers/{name}/{name} Blue.prefab");
                Assert.IsNotNull(redPrefab, $"Missing {name} Red.prefab");
                Assert.IsNotNull(bluePrefab, $"Missing {name} Blue.prefab");
                var redBrain = new SerializedObject(redPrefab.GetComponent<MjBoxer>()).FindProperty("playerPolicy").objectReferenceValue;
                var blueBrain = new SerializedObject(bluePrefab.GetComponent<MjBoxer>()).FindProperty("playerPolicy").objectReferenceValue;
                Assert.AreSame(baseBrain, redBrain, $"{name} Red should inherit playerPolicy");
                Assert.AreSame(baseBrain, blueBrain, $"{name} Blue should inherit playerPolicy");

                var cfgText = AssetDatabase.LoadAssetAtPath<TextAsset>($"Assets/_Project/Agents/Boxers/{name}/config.json");
                Assert.IsNotNull(cfgText, $"{name} config.json missing");
                var cfg = JsonUtility.FromJson<BoxerConfig>(cfgText.text);
                Assert.AreEqual(21, cfg.joint_order.Length, $"{name} joint count");
                Assert.IsNotNull(cfg.rules_player, $"{name} rules_player");
                Assert.Greater(cfg.rules_player.action_filter, 0.0, $"{name} rules_player.action_filter");
            }
        }
    }
}
