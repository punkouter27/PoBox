using System.Collections;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using PoBox.Sim;

namespace PoBox.Tests
{
    /// <summary>
    /// The speed controller's promise (owner's spec 2026-12-02, item 2): the same bout with the same seed plays out the
    /// same at 1x and at 4x. The arena is loaded fresh for each run (the scene's default pair, unrated), the seed set,
    /// and both boxers' bodies, health and punches written down every 250 physics steps of the first ten seconds of the fight; the 1x run is
    /// made twice, so a difference between speeds is told apart from a match that does not repeat at all.
    /// </summary>
    public class SpeedDeterminismTests
    {
        const int Steps = 2000, Every = 250, Seed = 7;

        [UnityTearDown]
        public IEnumerator LeaveNothingBehind()
        {
            SpeedControl.Set(SimSpeed.Normal);
            return TestScenes.Leave();
        }

        static string F(float v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

        static string Fingerprint(Bout bout)
        {
            var s = new StringBuilder();
            s.Append(bout.Phase).Append(' ').Append(F(Bout.Clock));
            foreach (Fighter f in new[] { bout.red, bout.blue })
            {
                Vector3 p = f.pelvis.transform.position;
                s.Append($" | {f.displayName} {F(p.x)},{F(p.y)},{F(p.z)} hp {F(f.Health)} landed {f.stats.landed} dmg {F(f.stats.damageDealt)} down {f.IsDown}");
            }
            return s.ToString();
        }

        static int _traced;

        static string Detail(Bout bout)
        {
            var s = new StringBuilder();
            foreach (Fighter f in new[] { bout.red, bout.blue })
            {
                Vector3 p = f.pelvis.transform.position, h = f.HeadPosition;
                s.Append($"{f.displayName} p {p.x:0.000000},{p.y:0.000000},{p.z:0.000000} h {h.x:0.000000},{h.y:0.000000},{h.z:0.000000} " +
                         $"st {f.Stamina:0.000000} au {f.Authority:0.0000} dr {f.DriveScale:0.0000} dz {f.Daze:0.000000} hu {f.Hurt:0.000000} " +
                         $"th {f.stats.thrown} la {f.stats.landed} lag {f.boxer.Lag} sh {f.TimeSinceHit:0.000} | ");
            }
            return s.ToString();
        }

        static IEnumerator Run(SimSpeed speed, string[] result)
        {
            yield return SceneManager.LoadSceneAsync(MatchSelection.ArenaScene, LoadSceneMode.Single);
            for (float t = 0f; Bout.Instance == null && t < 30f; t += Time.unscaledDeltaTime) yield return null;
            Bout bout = Bout.Instance;
            Assert.IsNotNull(bout, "the Arena scene has no Bout");
            bout.league = null;             // not a result for the owner's ladder
            bout.rounds = 1;
            bout.roundSeconds = 60f;        // no bell inside the steps compared
            bout.autoAdvance = false;
            // A fresh match from the same seed, at this speed.
            yield return new WaitForFixedUpdate();
            bout.SetSeed(Seed);
            SpeedControl.Set(speed);
            bout.Restart();

            for (int guard = 0; bout.Phase != BoutPhase.Fight && guard < 20000; guard++) yield return new WaitForFixedUpdate();
            Assert.AreEqual(BoutPhase.Fight, bout.Phase, "the fight never started");
            var s = new StringBuilder();
            var trace = new StringBuilder();
            for (int step = 1; step <= Steps; step++)
            {
                yield return new WaitForFixedUpdate();
                if (step % Every == 0) s.Append("step ").Append(step).Append(": ").Append(Fingerprint(bout)).Append('\n');
                trace.Append(step).Append(' ').Append(Detail(bout)).Append('\n');
            }
            result[0] = s.ToString();
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.temporaryCachePath, $"speed_trace_{++_traced}.txt"), trace.ToString());
            SpeedControl.Set(SimSpeed.Normal);
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator TheSameSeedPlaysOutTheSameAtOneAndFourTimesSpeed()
        {
            string[] a = new string[1], b = new string[1], c = new string[1];
            yield return Run(SimSpeed.Normal, a);
            yield return Run(SimSpeed.Quad, b);
            yield return Run(SimSpeed.Normal, c);
            Debug.Log($"[SpeedDeterminismTests] 1x:\n{a[0]}\n4x:\n{b[0]}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.temporaryCachePath, "speed_determinism.txt"),
                $"1x:\n{a[0]}\n4x:\n{b[0]}\n1x again:\n{c[0]}");
            // Not a match standing still: the bodies moved between the first sample and the last.
            string[] lines = a[0].Trim().Split('\n');
            Assert.AreEqual(Steps / Every, lines.Length);
            Assert.AreNotEqual(lines[0].Substring(lines[0].IndexOf('|')), lines[lines.Length - 1].Substring(lines[lines.Length - 1].IndexOf('|')),
                "nothing moved in the steps compared");
            Assert.AreEqual(a[0], c[0], "the same bout at the same speed did not repeat: something outside the seed decides it");
            Assert.AreEqual(a[0], b[0], "the same bout played out differently at 4x than at 1x");
        }
    }
}
