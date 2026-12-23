using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using PoBox.EditorTools;
using PoBox.Fx;

namespace PoBox.EditorTests
{
    public class FaceExpressionTests
    {
        static readonly string[] RequiredShapes =
        {
            "mouthSmile", "mouthFrown", "jawOpen", "browDown", "browUp", "eyeBlink"
        };

        static readonly (string id, string path, string[] preserved)[] FighterGlbs =
        {
            ("ALAN",    "Assets/_Project/Environments/Models/SK_Alan.glb",    new[] { "Jaw_Open", "Smile" }),
            ("BOB",     "Assets/_Project/Environments/Models/SK_Bob.glb",     new string[0]),
            ("GRANDMA", "Assets/_Project/Environments/Models/SK_Grandma.glb", new string[0]),
            ("GRANDPA", "Assets/_Project/Environments/Models/SK_Grandpa.glb", new string[0]),
            ("KIM",     "Assets/_Project/Environments/Models/SK_Kim.glb",     new string[0]),
            ("MATT",    "Assets/_Project/Environments/Models/SK_Matt.glb",    new string[0]),
            ("NICK",    "Assets/_Project/Environments/Models/SK_Nick.glb",    new string[0]),
            ("RACHEL",  "Assets/_Project/Environments/Models/SK_Rachel.glb",  new[] { "V_Open", "V_Tight_O", "V_Wide", "Jaw_Open" }),
            ("SOKOL",   "Assets/_Project/Environments/Models/SK_Sokol.glb",   new string[0]),
        };

        [Test]
        public void AllNineFighterGlbsExposeSixBlendShapesAndPreserveAuthoredKeys()
        {
            foreach (var (id, path, preserved) in FighterGlbs)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(prefab, $"Missing GLB asset for {id}: {path}");

                var foundShapes = new HashSet<string>();
                foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh == null) continue;
                    for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                        foundShapes.Add(smr.sharedMesh.GetBlendShapeName(i));
                }

                foreach (var s in RequiredShapes)
                    Assert.IsTrue(foundShapes.Contains(s), $"{id} missing required blendshape '{s}' (found: {string.Join(", ", foundShapes)})");
                foreach (var p in preserved)
                    Assert.IsTrue(foundShapes.Contains(p), $"{id} lost preserved shape key '{p}'");
            }
        }

        [Test]
        public void PresetsLoadAllSixMoodsAndNineFightersAndClampEdits()
        {
            FaceExpressionController.ReloadPresets();
            var set = FaceExpressionController.Presets;
            Assert.IsNotNull(set);
            Assert.AreEqual(8, set.moods.Length, "Expected 8 mood presets");
            Assert.AreEqual(9, set.fighterScales.Length, "Expected 9 fighter amplitude scales");

            foreach (var (id, _, _) in FighterGlbs)
                Assert.IsTrue(set.fighterScales.Any(s => s.fighterId == id), $"Missing fighterScale for {id}");

            try
            {
                FaceExpressionController.SetLiveMoodTargets(FaceMood.Happy, 5f, -5f, 2f, -1f);
                FaceExpressionController.GetTargetsFor(FaceMood.Happy, out float s, out float b, out float e, out float m);
                Assert.AreEqual(1f, s, 1e-4f);
                Assert.AreEqual(-1f, b, 1e-4f);
                Assert.AreEqual(1f, e, 1e-4f);
                Assert.AreEqual(0f, m, 1e-4f);

                FaceExpressionController.SetFighterAmplitude("MATT", 99f);
                Assert.AreEqual(2f, FaceExpressionController.GetFighterAmplitude("MATT"), 1e-4f);
                FaceExpressionController.SetFighterAmplitude("MATT", 0.01f);
                Assert.AreEqual(0.25f, FaceExpressionController.GetFighterAmplitude("MATT"), 1e-4f);
            }
            finally
            {
                FaceExpressionController.ReloadPresets();
            }
        }

        [Test]
        public void EvaluateLiveMoodCoversBoxingSituations()
        {
            Assert.AreEqual(FaceMood.Celebrate, FaceExpressionController.EvaluateLiveMood(true, true, false, false, false, false, 0.8f, 0f, 0f, 0f, false, 0f, false, 0.2f));
            Assert.AreEqual(FaceMood.Sad, FaceExpressionController.EvaluateLiveMood(true, false, true, false, false, false, 0.2f, 0f, 0f, 0f, false, 0f, false, -0.3f));
            Assert.AreEqual(FaceMood.KnockedOut, FaceExpressionController.EvaluateLiveMood(false, false, false, true, false, false, 0.5f, 0f, 0f, 0f, false, 0f, false, 0f));
            Assert.AreEqual(FaceMood.Hurt, FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.7f, 0f, 0f, 0.4f, false, 0f, false, 0f));
            Assert.AreEqual(FaceMood.Dazed, FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.7f, 0.6f, 0f, 0f, false, 0f, false, 0f));
            Assert.AreEqual(FaceMood.Sad, FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.5f, 0.35f, 0f, 0f, true, 0f, false, 0f));
            Assert.AreEqual(FaceMood.Happy, FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.8f, 0.1f, 0f, 0f, false, 0f, true, 0.1f));
            Assert.AreEqual(FaceMood.Happy, FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.9f, 0.1f, 0f, 0f, false, 0f, false, 0.35f));
            Assert.AreEqual(FaceMood.Angry, FaceExpressionController.EvaluateLiveMood(false, false, false, false, true, false, 0.6f, 0.1f, 0f, 0f, false, 0f, false, 0f));
            Assert.AreEqual(FaceMood.Angry, FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.7f, 0.1f, 0f, 0f, false, 0.55f, false, 0f));
            Assert.IsNull(FaceExpressionController.EvaluateLiveMood(false, false, false, false, false, false, 0.9f, 0.05f, 0.05f, 0f, false, 0.1f, false, 0f));
        }

        [Test]
        public void ApplyExpressionNowDrivesNativeScaledBlendShapesOnSampleFighters()
        {
            Assert.IsFalse(FaceExpressionController.UsesPhysX);
            string[] samples = { "MATT", "RACHEL", "GRANDMA", "BOB" };
            FaceMood[] nonNeutral = { FaceMood.Happy, FaceMood.Sad, FaceMood.Angry, FaceMood.Hurt, FaceMood.Celebrate, FaceMood.Dazed, FaceMood.KnockedOut };

            foreach (var sampleId in samples)
            {
                var entry = FighterGlbs.First(g => g.id == sampleId);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.path);
                Assert.IsNotNull(prefab);
                var go = Object.Instantiate(prefab);
                try
                {
                    var ctrl = go.AddComponent<FaceExpressionController>();
                    ctrl.fighterId = sampleId;
                    ctrl.BindBlendShapes();
                    Assert.IsTrue(ctrl.HasBlendShapes, $"{sampleId} should bind 3D blendshapes");

                    var smr = go.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .First(s => s.sharedMesh != null && s.sharedMesh.blendShapeCount >= 6);

                    foreach (var mood in nonNeutral)
                    {
                        ctrl.ApplyExpressionNow(mood, mood == FaceMood.Celebrate ? 0.55f : 0f);
                        float maxApplied = 0f;
                        for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                            maxApplied = Mathf.Max(maxApplied, smr.GetBlendShapeWeight(i));
                        Assert.Greater(maxApplied, 0.1f, $"{sampleId} {mood} produced zero blendshape weight");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }
        }

        [Test]
        public void FacialExpressionLabSceneIsCleanAndHasNineZeroPhysXFighters()
        {
            var scene = EditorSceneManager.OpenScene(FacialExpressionLabBuilder.ScenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid(), "FacialExpressionLab.unity failed to open");

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject), $"Missing script on {t.name}");
                Assert.IsNull(root.GetComponentInChildren<Collider>(true), $"Collider found under {root.name}");
                Assert.IsNull(root.GetComponentInChildren<Rigidbody>(true), $"Rigidbody found under {root.name}");
            }

            var ctrl = Object.FindAnyObjectByType<FacialExpressionLabController>();
            Assert.IsNotNull(ctrl, "FacialExpressionLabController missing");
            Assert.AreEqual(9, ctrl.fighterIds.Length, "Expected 9 fighters in lab scene");
            Assert.AreEqual(9, ctrl.faces.Length, "Expected 9 FaceExpressionControllers in lab scene");
            Assert.IsNotNull(ctrl.uiDocument, "UIDocument missing");
            Assert.IsNotNull(ctrl.uiDocument.panelSettings, "UIDocument.panelSettings missing");
            Assert.IsNotNull(ctrl.labCamera, "Lab camera missing");
        }
    }
}
