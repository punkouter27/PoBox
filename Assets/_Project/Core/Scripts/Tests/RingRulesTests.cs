using System.Collections;
using Mujoco;
using NUnit.Framework;
using PoBox.Mj;
using PoBox.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PoBox.Tests
{
    /// <summary>
    /// The ring as the rules and the owner have it (2026-12-16, "there should be no ghost and collisions should always be
    /// realistic"): over a count the boxer left standing goes to a neutral corner, not held where it stood over the one
    /// down; and the ropes are bodies on springs that rest where they are drawn and meet bodies alone.
    /// </summary>
    public unsafe class RingRulesTests
    {
        [UnityTearDown]
        public IEnumerator LeaveNothingBehind() => TestScenes.Leave();

        /// <summary>The boxers' collision layer (MjRing.LayerBoxer, internal to the game's assembly).</summary>
        const int Boxer = 1;

        static void Layers(int geom, out int type, out int affinity)
        {
            MujocoLib.mjModel_* m = MjScene.Instance.Model;
            type = m->geom_contype[geom];
            affinity = m->geom_conaffinity[geom];
        }

        static double Qpos(int address) => MjScene.Instance.Data->qpos[address];

        static IEnumerator ToTheBell()
        {
            yield return SceneManager.LoadSceneAsync(MatchSelection.ArenaScene, LoadSceneMode.Single);
            for (float t = 0f; (Bout.Instance == null || Bout.Instance.Phase != BoutPhase.Fight) && t < 30f; t += Time.unscaledDeltaTime) yield return null;
            Assert.IsNotNull(Bout.Instance, "the Arena scene has no Bout");
            Assert.AreEqual(BoutPhase.Fight, Bout.Instance.Phase, "the bout never reached the bell");
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator OverACountTheOtherGoesToANeutralCorner()
        {
            yield return ToTheBell();
            Bout bout = Bout.Instance;
            bout.roundSeconds = 120f;
            bout.userTimeScale = 2f;
            MjRing ring = bout.red.ring;
            MjBrain standing = bout.blue.GetComponent<MjBrain>();
            Assert.IsNotNull(standing, "blue has no MjBrain");
            bout.red.ForceDown();
            float closest = float.MaxValue, nearestCorner = float.MaxValue;
            bool held = false, reached = false, fell = false;
            float began = Time.time, counted = 0f;
            Vector3 from = bout.blue.pelvis.transform.position;
            string kinds = "";
            for (float until = Time.time + 14f; Time.time < until && (bout.Phase == BoutPhase.Count || Time.time - began < 1f);)
            {
                yield return new WaitForFixedUpdate();
                if (bout.Phase == BoutPhase.Count) counted = Time.time - began;
                string k = bout.blue.boxer.Kind.ToString();
                if (!kinds.EndsWith(k)) kinds += (kinds.Length > 0 ? ">" : "") + k;
                fell |= bout.blue.IsDown;
                if (!standing.InNeutralCorner) continue;
                held |= ring.Held(bout.blue.boxer);
                Vector3 me = bout.blue.pelvis.transform.position, them = bout.red.pelvis.transform.position;
                me.y = them.y = 0f;
                Vector3 spot = standing.NeutralSpot;
                float there = (me - spot).magnitude;
                nearestCorner = Mathf.Min(nearestCorner, there);
                if (there < 0.6f) { reached = true; closest = Mathf.Min(closest, (me - them).magnitude); }
            }
            Vector3 s = standing.NeutralSpot, red = bout.redCorner.position, blue = bout.blueCorner.position;
            s.y = red.y = blue.y = 0f;
            Vector3 walked = bout.blue.pelvis.transform.position - from;
            walked.y = 0f;
            Debug.Log($"neutral corner: reached {reached}, nearest it came {nearestCorner:0.00} m, then {closest:0.00} m from the one down, held {held}; " +
                      $"count {counted:0.0} s, phase now {bout.Phase}, walked {walked.magnitude:0.00} m, fell {fell}, episodes {kinds}, spot {s}");
            Assert.IsFalse(held, "the boxer standing was held on its spot over the count (an immovable body over the one down)");
            // The footwork policy handed a body in the middle of a fight (crouched, moving): it must walk, not fold. It
            // learnt from the keyframe's stance alone until the hand-over starts (Training/envs/footwork.py, handover_bank).
            Assert.IsFalse(fell, $"the boxer standing fell on its way to the neutral corner (episodes {kinds})");
            Assert.IsTrue(reached, $"the boxer standing never reached its neutral corner (nearest {nearestCorner:0.00} m)");
            Assert.Greater((s - red).magnitude, 2f, "the neutral spot is in the red corner");
            Assert.Greater((s - blue).magnitude, 2f, "the neutral spot is in the blue corner");
            Assert.Greater(closest, 1.5f, "standing in its corner, it was on top of the one down");
        }

        /// <summary>Puts a boxer's whole body this far out along x from the ring's middle, still and where it was in height.</summary>
        static void PutOutside(Fighter f, float x)
        {
            MjFreeJoint root = f.boxer.GetComponentInChildren<MjFreeJoint>();
            Assert.IsNotNull(root, f.name + " has no free joint");
            MujocoLib.mjData_* d = MjScene.Instance.Data;
            d->qpos[root.QposAddress] = f.ring.centre.x + x;
            for (int i = 0; i < 6; i++) d->qvel[root.DofAddress + i] = 0.0;
        }

        /// <summary>
        /// Out of the ring through the ropes is a knockout at once (owner 2026-12-16): the bout ends with RING OUT, the
        /// other boxer the winner, the commentary calls it, and the result plays the fall twice, each slower than an
        /// ordinary replay. It is the pelvis that counts: draped over a rope, or pushed through on its feet, a boxer
        /// boxes on while its pelvis is inside and is knocked out the moment it is out.
        /// </summary>
        [UnityTest, Timeout(150000)]
        public IEnumerator OutOfTheRingIsAKnockoutReplayedTwiceSlowly()
        {
            yield return ToTheBell();
            Bout bout = Bout.Instance;
            string called = null;
            System.Action<string, int> heard = (text, priority) => { if (text.Contains("OUT OF THE RING")) called = text; };
            SimBus.Line += heard;
            try
            {
                PutOutside(bout.red, bout.red.ring.ringHalf + 1.2f);
                for (float t = 0f; bout.Phase != BoutPhase.Results && t < 5f; t += Time.unscaledDeltaTime) yield return null;
            }
            finally
            {
                SimBus.Line -= heard;
            }
            Assert.IsNotNull(called, "the commentary did not call the ring-out");
            Assert.AreEqual(BoutPhase.Results, bout.Phase, "a boxer out of the ring did not end the bout");
            Assert.AreSame(bout.red, bout.RingOut);
            Assert.AreSame(bout.blue, bout.Winner);
            StringAssert.StartsWith("KO", bout.Method);
            StringAssert.Contains("RING OUT", bout.Method);
            int shown = 0;
            bool was = false;
            float began = 0f, first = 0f;
            for (float t = 0f; t < 80f && !(shown >= 2 && !MjReplay.Playing); t += Time.unscaledDeltaTime)
            {
                bool now = MjReplay.Playing;
                if (now && !was) { shown++; began = t; }
                if (!now && was && shown == 1) first = t - began;
                was = now;
                yield return null;
            }
            Debug.Log($"ring out: {bout.Method}; replays {shown}, the first {first:0.0} s long");
            Assert.AreEqual(2, shown, "the ring-out was not replayed twice");
            // The last 4 s of the clip at a quarter of real speed is 16 s; an ordinary replay at half speed would be 8.
            Assert.Greater(first, 12f, "the ring-out replay was not in slow motion");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator TheRopesAreBodiesOnSprings()
        {
            yield return ToTheBell();
            int bodies = 0, joints = 0;
            foreach (MjBody b in Object.FindObjectsByType<MjBody>(FindObjectsInactive.Exclude)) if (b.name.StartsWith("rope_")) bodies++;
            foreach (MjSlideJoint j in Object.FindObjectsByType<MjSlideJoint>(FindObjectsInactive.Exclude)) if (j.name.StartsWith("rope_")) joints++;
            Assert.AreEqual(16, bodies, "the ring should have 16 rope bodies (Training/rig_to_mjcf.ring_xml)");
            Assert.AreEqual(32, joints, "each rope should have two sprung slide joints");
            foreach (MjGeom g in Object.FindObjectsByType<MjGeom>(FindObjectsInactive.Exclude))
            {
                if (!g.name.StartsWith("rope_") || g.MujocoId < 0) continue;
                Layers(g.MujocoId, out int type, out int affinity);
                Assert.AreEqual(0, type, g.name + " should touch nothing of itself (another rope, a post)");
                Assert.AreNotEqual(0, affinity & Boxer, g.name + " does not meet the boxers");
                Assert.AreNotEqual(0, affinity & MjCrew.Layer, g.name + " does not meet the crew");
            }
            Bout.Instance.userTimeScale = 2f;
            for (float until = Time.time + 3f; Time.time < until;) yield return null;
            double most = 0.0;
            foreach (MjSlideJoint j in Object.FindObjectsByType<MjSlideJoint>(FindObjectsInactive.Exclude))
            {
                if (!j.name.StartsWith("rope_")) continue;
                double q = Qpos(j.QposAddress);
                Assert.IsFalse(double.IsNaN(q) || double.IsInfinity(q), j.name + " is not a number");
                most = System.Math.Max(most, System.Math.Abs(q));
            }
            Debug.Log($"ropes: 16 bodies, 32 joints; furthest from rest after 3 s of boxing {most * 100:0.0} cm");
            Assert.Less(most, 0.55, "a rope went past its travel: the springs blew up");
        }
    }
}
