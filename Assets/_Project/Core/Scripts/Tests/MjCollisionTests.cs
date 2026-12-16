using System.Collections;
using System.Collections.Generic;
using Mujoco;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Tests
{
    /// <summary>
    /// Boxers do not go through each other: every shape of one against every shape of the other, by MuJoCo's own
    /// signed distance (<see cref="MjRing.MeasureOverlap"/>), over 2500 control steps (50 s) of fighting at four times the speed.
    ///
    /// Contacts are soft (MuJoCo's default solref 0.02 s, as the trainer has them), so a glove at 9 m/s, moving 4.5 cm a
    /// physics step, sinks a few centimetres into what it hits before it is pushed out: measured 4.7 to 6.3 cm at the
    /// worst for four pairs (7.1 cm once, feet trodden on), deeper than 3 cm in about 1% of control steps, nearly all of it a
    /// forearm into a trunk.
    /// Passing through is a body most of its thickness inside another (a trunk is 20 cm across), and that is what the
    /// limits here are set to catch. Nothing passes through anything on purpose any more (2026-12-16, the owner: "no
    /// ghost"): a boxer down is solid to the one standing, and two shapes whose collision bits do not meet must never
    /// overlap at all (MjRing.DeepestOverlap[2]).
    /// </summary>
    public class MjCollisionTests
    {
        /// <summary>An empty scene after every test, so nothing of this one is in the next fixture's way (TestScenes).</summary>
        [UnityEngine.TestTools.UnityTearDown]
        public System.Collections.IEnumerator LeaveNothingBehind() => TestScenes.Leave();

        const double OnTheirFeet = 0.10, OneDown = 0.20;     // metres: half a trunk, and a trunk
        const int Steps = 2500;
        const int EndedSteps = 500;         // a free-for-all counted out before Steps: still this many to judge by
        // Measure waits up to 240 s for the steps and the scene load up to 30 s: the Test Framework's default 180 s
        // timeout cut the eight-boxer melee short on a busy PC (2026-11-23) before its own limit could report.
        const int TestTimeoutMs = 360000;

        [UnityTest, Timeout(TestTimeoutMs)]
        public IEnumerator TwoBoxersDoNotGoThroughEachOther()
        {
            yield return SceneManager.LoadSceneAsync(MatchSelection.ArenaScene, LoadSceneMode.Single);
            for (float t = 0f; (Bout.Instance == null || Bout.Instance.Phase != BoutPhase.Fight) && t < 30f; t += Time.unscaledDeltaTime) yield return null;
            Assert.IsNotNull(Bout.Instance, "the Arena scene has no Bout");
            yield return Measure(() => { Bout.Instance.userTimeScale = 4f; Bout.Instance.resultsSeconds = 0.5f; Bout.Instance.autoAdvance = true; });
            Assert.Less(MjRing.DeepestOverlap[0], OnTheirFeet, "two boxers on their feet went into each other: " + MjRing.DeepestWhere[0]);
            Assert.Less(MjRing.DeepestOverlap[1], OnTheirFeet, "a held boxer was put inside the other: " + MjRing.DeepestWhere[1]);
            Assert.Less(MjRing.DeepestOverlap[3], OneDown, "a boxer went through one on the canvas: " + MjRing.DeepestWhere[3]);
            Assert.AreEqual(0.0, MjRing.DeepestOverlap[2], "two boxers passed through each other as ghosts: " + MjRing.DeepestWhere[2]);
            Assert.Less(MjRing.Over3cm, MjRing.OverlapSteps * 0.03, $"{MjRing.Over3cm} of {MjRing.OverlapSteps} control steps had two boxers 3 cm inside each other");
        }

        [UnityTest, Timeout(TestTimeoutMs)]
        public IEnumerator EightBoxersDoNotGoThroughEachOther()
        {
            if (!Application.CanStreamedLevelBeLoaded(MatchSelection.MeleeScene)) Assert.Ignore("the build has no Melee scene");
            yield return SceneManager.LoadSceneAsync(MatchSelection.MeleeScene, LoadSceneMode.Single);
            for (float t = 0f; (FreeForAll.Instance == null || FreeForAll.Instance.Phase != FreeForAll.Stage.Fight) && t < 30f; t += Time.unscaledDeltaTime) yield return null;
            Assert.IsNotNull(FreeForAll.Instance, "the Melee scene has no FreeForAll");
            FreeForAll.Instance.rated = false;      // a test's melee is not a result for the owner's ladder (FreeForAll.rated)
            yield return Measure(() => Time.timeScale = 4f);
            Assert.Less(MjRing.DeepestOverlap[0], OnTheirFeet, "two boxers on their feet went into each other: " + MjRing.DeepestWhere[0]);
            Assert.Less(MjRing.DeepestOverlap[3], OneDown, "a boxer went through one on the canvas: " + MjRing.DeepestWhere[3]);
            Assert.AreEqual(0.0, MjRing.DeepestOverlap[2], "two boxers passed through each other as ghosts: " + MjRing.DeepestWhere[2]);
        }

        /// <summary>
        /// A boxer whose collision layer is changed at run time still stands on the canvas (MuJoCo 4.1 also filters by
        /// body masks, set at compile: <see cref="MjLayers"/>). The leaving layer (16, the walk out after a result) is the
        /// one layer a boxer still changes to at run time. Replayed in Python 4.1
        /// without the masks recomputed, the legs went through the canvas and the pelvis rested at 0.135 m.
        /// </summary>
        [UnityTest, Timeout(TestTimeoutMs)]
        public IEnumerator ALayerChangedAtRunTimeStillStandsOnTheCanvas()
        {
            yield return SceneManager.LoadSceneAsync(MatchSelection.ArenaScene, LoadSceneMode.Single);
            for (float t = 0f; (Bout.Instance == null || Bout.Instance.Phase != BoutPhase.Fight) && t < 30f; t += Time.unscaledDeltaTime) yield return null;
            MjRing ring = Object.FindAnyObjectByType<MjRing>();
            Assert.IsTrue(ring != null && ring.Ready, "the Arena has no bound MjRing");
            MjBoxer boxer = ring.red;
            var mine = new List<int>();
            foreach (MjGeom g in boxer.GetComponentsInChildren<MjGeom>()) if (g.MujocoId >= 0) mine.Add(g.MujocoId);
            int floor = -1;
            foreach (MjGeom g in Object.FindObjectsByType<MjGeom>(FindObjectsInactive.Exclude)) if (g.name == "floor") floor = g.MujocoId;
            Assert.GreaterOrEqual(floor, 0, "the Arena has no MuJoCo geom named floor");
            ring.SetLeaving(boxer, true);
            double lowest = double.MaxValue;
            string stale;
            try
            {
                for (float until = Time.time + 2f; Time.time < until;)
                {
                    yield return null;
                    lowest = System.Math.Min(lowest, LowestAboveFloor(mine, floor));
                }
                stale = StaleBodyMask();
            }
            finally
            {
                ring.SetLeaving(boxer, false);
            }
            Debug.Log($"leaving layer: lowest shape centre {lowest * 100:0.0} cm above the canvas; stale mask: {stale ?? "none"}");
            Assert.Greater(lowest, -0.05, $"a shape of {boxer.name} went {-lowest * 100:0} cm through the canvas on the leaving layer");
            Assert.IsNull(stale, "a body's collision masks are not the OR of its geoms': " + stale);
        }

        /// <summary>The lowest centre of the given geoms above the floor geom, in metres (MuJoCo's z is up).</summary>
        static unsafe double LowestAboveFloor(List<int> geoms, int floor)
        {
            MujocoLib.mjData_* d = MjScene.Instance.Data;
            double low = double.MaxValue;
            foreach (int g in geoms) low = System.Math.Min(low, d->geom_xpos[3 * g + 2]);
            return low - d->geom_xpos[3 * floor + 2];
        }

        /// <summary>The first body whose contype/conaffinity differ from the OR of its geoms', or null.</summary>
        static unsafe string StaleBodyMask()
        {
            MujocoLib.mjModel_* m = MjScene.Instance.Model;
            int nbody = (int)m->nbody;
            var ct = new int[nbody];
            var ca = new int[nbody];
            for (int g = 0; g < (int)m->ngeom; g++) { ct[m->geom_bodyid[g]] |= m->geom_contype[g]; ca[m->geom_bodyid[g]] |= m->geom_conaffinity[g]; }
            for (int b = 0; b < nbody; b++)
                if (m->body_contype[b] != ct[b] || m->body_conaffinity[b] != ca[b])
                    return $"body {b}: {m->body_contype[b]}/{m->body_conaffinity[b]}, geoms {ct[b]}/{ca[b]}";
            return null;
        }

        static IEnumerator Measure(System.Action fast)
        {
            MjRing.ResetOverlap();
            MjRing.MeasureOverlap = true;
            try
            {
                fast();
                // Counted in control steps: a bout over inside the distance stops the physics on its result card.
                float until = Time.realtimeSinceStartup + 240f;
                float began = Time.realtimeSinceStartup;
                int frames = Time.frameCount;
                // A free-for-all is over when everyone but one (or everyone) is counted out to ten (owner, 2026-12-16): that is
                // the rule working, not a test too short to judge, so it ends the measuring too, given enough steps to judge by.
                System.Func<bool> over = () => FreeForAll.Instance != null && FreeForAll.Instance.Phase == FreeForAll.Stage.Over;
                while (MjRing.OverlapSteps < Steps && !over() && Time.realtimeSinceStartup < until) yield return null;
                float took = Time.realtimeSinceStartup - began;
                string where = FreeForAll.Instance != null ? $"free-for-all {FreeForAll.Instance.Phase}" : Bout.Instance != null ? $"bout {Bout.Instance.Phase}" : "-";
                Debug.Log($"measured {MjRing.OverlapSteps} control steps in {took:0} s real ({(Time.frameCount - frames) / Mathf.Max(took, 0.01f):0} fps, scale {Time.timeScale}), {where}");
                Assert.GreaterOrEqual(MjRing.OverlapSteps, over() ? EndedSteps : Steps, $"the physics did not run long enough to judge ({where} after {took:0} s)");
            }
            finally
            {
                MjRing.MeasureOverlap = false;
                Time.timeScale = 1f;
            }
            Debug.Log($"overlap over {MjRing.OverlapSteps} control steps: on their feet {MjRing.DeepestOverlap[0] * 100:0.0} cm ({MjRing.DeepestWhere[0]}), " +
                      $"held {MjRing.DeepestOverlap[1] * 100:0.0} cm, passing {MjRing.DeepestOverlap[2] * 100:0.0} cm, one down {MjRing.DeepestOverlap[3] * 100:0.0} cm ({MjRing.DeepestWhere[3]}); " +
                      $">1 cm {MjRing.Over1cm}, >3 cm {MjRing.Over3cm}");
        }
    }
}
