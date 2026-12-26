using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PoBox.Announcer;
using PoBox.EditorTools;
using PoBox.Fx;
using UnityEditor;
using UnityEngine;

namespace PoBox.EditorTests
{
    public class SkinBinderPrefabTests
    {
        static readonly string[] AgentRoots =
        {
            "Assets/_Project/Agents/Boxers",
            "Assets/_Project/Agents/Crew",
            "Assets/_Project/Agents/Player",
        };

        [Test]
        public void EveryAgentPrefabHasValidSkinBinderAndResolvedBones()
        {
            var checkedPaths = new List<string>();
            var problems = new List<string>();

            foreach (string root in AgentRoots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string file in Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories))
                {
                    string assetPath = file.Replace('\\', '/');
                    if (Path.GetFileName(assetPath) == "CubePool.prefab") continue;

                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    if (prefab == null)
                    {
                        problems.Add($"{assetPath}: failed to load prefab");
                        continue;
                    }

                    checkedPaths.Add(assetPath);
                    var binder = prefab.GetComponent<SkinBinder>();
                    if (binder == null)
                    {
                        problems.Add($"{assetPath}: missing SkinBinder component");
                        continue;
                    }
                    if (!binder.enabled) problems.Add($"{assetPath}: SkinBinder is disabled");
                    if (binder.skin == null) problems.Add($"{assetPath}: SkinBinder.skin is null");
                    if (binder.rigRoot == null) problems.Add($"{assetPath}: SkinBinder.rigRoot is null");
                    if (binder.map == null || binder.map.Count < 12)
                        problems.Add($"{assetPath}: SkinBinder.map has {(binder.map == null ? 0 : binder.map.Count)} entries (expected >= 12)");
                    if (binder.skin == null || binder.rigRoot == null) continue;

                    var bodies = new Dictionary<string, Transform>();
                    foreach (Transform t in binder.rigRoot.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.IsChildOf(binder.skin.transform)) continue;
                        if (!bodies.ContainsKey(t.name)) bodies[t.name] = t;
                        if (t.name.Length > 2 && t.name[1] == '_' && !bodies.ContainsKey(t.name.Substring(2)))
                            bodies[t.name.Substring(2)] = t;
                    }

                    var bones = new Dictionary<string, Transform>();
                    foreach (Transform t in binder.skin.GetComponentsInChildren<Transform>(true))
                        if (!bones.ContainsKey(t.name)) bones[t.name] = t;

                    if (binder.map != null)
                    {
                        foreach (SkinBinder.BoneMap m in binder.map)
                        {
                            if (!bodies.ContainsKey(m.body))
                                problems.Add($"{assetPath}: BoneMap body '{m.body}' not found");
                            if (!bones.ContainsKey(m.bone))
                                problems.Add($"{assetPath}: BoneMap bone '{m.bone}' not found");
                        }
                    }

                    if (binder.aims != null)
                    {
                        foreach (SkinBinder.Aim a in binder.aims)
                        {
                            if (!bones.ContainsKey(a.bone))
                                problems.Add($"{assetPath}: Aim bone '{a.bone}' not found");
                            if (!bones.ContainsKey(a.towardBone))
                                problems.Add($"{assetPath}: Aim towardBone '{a.towardBone}' not found");
                            if (!bodies.ContainsKey(a.body))
                                problems.Add($"{assetPath}: Aim body '{a.body}' not found");
                            if (!bodies.ContainsKey(a.towardBody))
                                problems.Add($"{assetPath}: Aim towardBody '{a.towardBody}' not found");
                        }
                    }
                }
            }

            Assert.GreaterOrEqual(checkedPaths.Count, 11, "Expected at least 11 agent prefabs.");
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void FingeredFightersCurlFistsOnBind()
        {
            var cases = new[]
            {
                (name: "Alan",   lHand: "LeftHand",  lProx: "LeftIndexProximal", lTip: "LeftIndexIntermediate", rHand: "RightHand", rProx: "RightIndexProximal", rTip: "RightIndexIntermediate"),
                (name: "Matt",   lHand: "LeftHand",  lProx: "LeftHandIndex1",    lTip: "LeftHandIndex3",        rHand: "RightHand", rProx: "RightHandIndex1",    rTip: "RightHandIndex3"),
                (name: "Rachel", lHand: "hand_l",    lProx: "index_01_l",        lTip: "index_03_l",            rHand: "hand_r",    rProx: "index_01_r",         rTip: "index_03_r"),
            };

            foreach (var c in cases)
            {
                string path = $"Assets/_Project/Agents/Boxers/{c.name}/{c.name}.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.IsNotNull(prefab, $"{path} missing");

                Transform prefabLHand = FindDeep(prefab.transform, c.lHand);
                Transform prefabLProx = FindDeep(prefab.transform, c.lProx);
                Transform prefabLTip = FindDeep(prefab.transform, c.lTip);
                Transform prefabRHand = FindDeep(prefab.transform, c.rHand);
                Transform prefabRProx = FindDeep(prefab.transform, c.rProx);
                Transform prefabRTip = FindDeep(prefab.transform, c.rTip);
                Assert.IsNotNull(prefabLHand, $"{c.name}: missing {c.lHand}");
                Assert.IsNotNull(prefabLProx, $"{c.name}: missing {c.lProx}");
                Assert.IsNotNull(prefabLTip, $"{c.name}: missing {c.lTip}");
                Assert.IsNotNull(prefabRHand, $"{c.name}: missing {c.rHand}");
                Assert.IsNotNull(prefabRProx, $"{c.name}: missing {c.rProx}");
                Assert.IsNotNull(prefabRTip, $"{c.name}: missing {c.rTip}");

                Quaternion restLeft = prefabLProx.localRotation;
                Quaternion restRight = prefabRProx.localRotation;
                float restRatioL = Vector3.Distance(prefabLTip.position, prefabLHand.position) / Mathf.Max(1e-4f, Vector3.Distance(prefabLProx.position, prefabLHand.position));
                float restRatioR = Vector3.Distance(prefabRTip.position, prefabRHand.position) / Mathf.Max(1e-4f, Vector3.Distance(prefabRProx.position, prefabRHand.position));

                GameObject instance = Object.Instantiate(prefab);
                try
                {
                    var binder = instance.GetComponent<SkinBinder>();
                    Assert.IsNotNull(binder, $"{c.name}: missing SkinBinder");
                    if (!binder.IsBound) binder.Bind();

                    Assert.IsTrue(binder.IsBound, $"{c.name}: SkinBinder failed to bind");
                    Assert.IsTrue(binder.FingersCurled, $"{c.name}: FingersCurled should be true");

                    Transform liveLHand = FindDeep(instance.transform, c.lHand);
                    Transform liveLProx = FindDeep(instance.transform, c.lProx);
                    Transform liveLTip = FindDeep(instance.transform, c.lTip);
                    Transform liveRHand = FindDeep(instance.transform, c.rHand);
                    Transform liveRProx = FindDeep(instance.transform, c.rProx);
                    Transform liveRTip = FindDeep(instance.transform, c.rTip);

                    Assert.Greater(Quaternion.Angle(restLeft, liveLProx.localRotation), 20f, $"{c.name}: left index did not curl");
                    Assert.Greater(Quaternion.Angle(restRight, liveRProx.localRotation), 20f, $"{c.name}: right index did not curl");

                    float liveRatioL = Vector3.Distance(liveLTip.position, liveLHand.position) / Mathf.Max(1e-4f, Vector3.Distance(liveLProx.position, liveLHand.position));
                    float liveRatioR = Vector3.Distance(liveRTip.position, liveRHand.position) / Mathf.Max(1e-4f, Vector3.Distance(liveRProx.position, liveRHand.position));
                    Assert.Less(liveRatioL, restRatioL * 0.85f, $"{c.name}: left index did not curl inward toward palm ({liveRatioL:0.00} vs {restRatioL:0.00})");
                    Assert.Less(liveRatioR, restRatioR * 0.85f, $"{c.name}: right index did not curl inward toward palm ({liveRatioR:0.00} vs {restRatioR:0.00})");
                }
                finally
                {
                    Object.DestroyImmediate(instance);
                }
            }
        }

        [Test]
        public void TeethAnnouncerPrefabHasValidJawReferences()
        {
            const string path = "Assets/_Project/Environments/Announcer/TeethAnnouncer.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, $"{path} missing");

            var announcer = prefab.GetComponent<TeethAnnouncer>();
            Assert.IsNotNull(announcer, $"{path}: missing TeethAnnouncer component");
            Assert.IsNotNull(announcer.mount, $"{path}: TeethAnnouncer.mount is null");
            Assert.IsNotNull(announcer.upperJaw, $"{path}: TeethAnnouncer.upperJaw is null");
            Assert.IsNotNull(announcer.lowerJaw, $"{path}: TeethAnnouncer.lowerJaw is null");
        }

        [Test]
        public void BoxerAssetValidatorPassesAllBoxers()
        {
            List<BoxerAssetValidator.BoxerAuditResult> results = BoxerAssetValidator.AuditAllBoxers();
            Assert.GreaterOrEqual(results.Count, 8, "Expected at least 8 boxers.");

            var failures = new List<string>();
            foreach (BoxerAssetValidator.BoxerAuditResult r in results)
                if (!r.Passed) failures.Add($"{r.id}: {string.Join("; ", r.issues)}");

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        static Transform FindDeep(Transform root, string targetName)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == targetName) return t;
            return null;
        }
    }
}
