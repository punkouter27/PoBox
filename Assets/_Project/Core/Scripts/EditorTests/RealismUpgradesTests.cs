using NUnit.Framework;
using PoBox.Broadcast;
using PoBox.Fx;
using PoBox.Sim;
using UnityEditor;
using UnityEngine;

namespace PoBox.EditorTests
{
    public class RealismUpgradesTests
    {
        [Test]
        public void MeleeCameraClearPitchStaysBelowOverheadRig()
        {
            float clear = MeleeCamera.ComputeClearPitch(40f, 18f, 1.1f, 9f, 5.4f);
            float camY = 1.1f + 9f * Mathf.Sin(clear * Mathf.Deg2Rad);
            Assert.LessOrEqual(camY, 5.4f + 1e-3f, "Camera height should stay at or below maxHeight.");
            Assert.GreaterOrEqual(clear, 18f);
            Assert.Less(clear, 40f);

            float unchanged = MeleeCamera.ComputeClearPitch(30f, 18f, 1.1f, 4f, 5.4f);
            Assert.AreEqual(30f, unchanged, 1e-3f);
        }

        [Test]
        public void FighterKineticChainRewardsMassDrivePlantAndPenalizesArmFatigue()
        {
            float heavyPlanted = Fighter.ComputeEffectiveImpulse(6f, 89f, new Vector3(1.2f, 0f, 0f), Vector3.right, true, 0f);
            float lightUnplanted = Fighter.ComputeEffectiveImpulse(6f, 41f, new Vector3(-0.3f, 0f, 0f), Vector3.right, false, 0.8f);
            Assert.Greater(heavyPlanted, lightUnplanted * 1.35f);

            float freshArm = Fighter.ComputeEffectiveImpulse(6f, 72f, Vector3.zero, Vector3.right, true, 0f);
            float tiredArm = Fighter.ComputeEffectiveImpulse(6f, 72f, Vector3.zero, Vector3.right, true, 1f);
            Assert.Less(tiredArm, freshArm);
        }

        [Test]
        public void BoutHeavyKoWaveOffOnlyTriggersWhenOutColdAndHeavy()
        {
            Assert.IsTrue(Bout.ShouldWaveOffHeavyKo(true, true, 22f, 20f));
            Assert.IsFalse(Bout.ShouldWaveOffHeavyKo(true, false, 25f, 20f));
            Assert.IsFalse(Bout.ShouldWaveOffHeavyKo(true, true, 15f, 20f));
            Assert.IsFalse(Bout.ShouldWaveOffHeavyKo(false, true, 30f, 20f));
        }

        [Test]
        public void FaceExpressionExertionAddsBreathingAndEyeSquintWhenWorn()
        {
            FaceExpressionController.ComputeExertionModifiers(0.95f, 0f, 1.0f, out float freshBreath, out float freshSquint);
            Assert.AreEqual(0f, freshBreath, 1e-4f);
            Assert.AreEqual(0f, freshSquint, 1e-4f);

            FaceExpressionController.ComputeExertionModifiers(0.20f, 100f, 1.0f, out float tiredBreath, out float wornSquint);
            Assert.Greater(tiredBreath, 0.05f);
            Assert.Greater(wornSquint, 0.15f);
        }

        [Test]
        public void SkinBinderBindsTwistBonesOnDetailedRig()
        {
            const string path = "Assets/_Project/Agents/Boxers/Rachel/Rachel.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, $"{path} missing");

            GameObject instance = Object.Instantiate(prefab);
            try
            {
                var binder = instance.GetComponent<SkinBinder>();
                Assert.IsNotNull(binder);
                if (!binder.IsBound) binder.Bind();
                Assert.IsTrue(binder.IsBound);
                Assert.GreaterOrEqual(binder.TwistBoneCount, 4, "Expected Rachel's upperarm/forearm twist bones to bind.");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
