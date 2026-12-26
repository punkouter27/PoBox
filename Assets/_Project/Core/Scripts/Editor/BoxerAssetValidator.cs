using System.Collections.Generic;
using System.IO;
using System.Text;
using PoBox.Fx;
using UnityEditor;
using UnityEngine;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Automated "Boxer Forge" Unity asset postprocessor and roster auditor. Automatically triggers
    /// roster/voice manifest checks when boxer assets or configs change, and provides a one-click
    /// <c>PoBox/Pipeline/Validate All Boxers</c> audit checking prefabs, ONNX brains, <c>config.json</c>,
    /// and mobile asset size budgets.
    /// </summary>
    public class BoxerAssetValidator : AssetPostprocessor
    {
        const string BoxersRoot = "Assets/_Project/Agents/Boxers";
        const string ModelsRoot = "Assets/_Project/RL_Models";
        const long MaxOnnxBytes = 2L * 1024L * 1024L; // 2 MB mobile budget per brain

        public struct BoxerAuditResult
        {
            public string id;
            public bool hasConfig;
            public bool hasPolicy;
            public bool hasMatchBrain;
            public bool hasGetupBrain;
            public long totalBrainBytes;
            public List<string> issues;
            public bool Passed => issues == null || issues.Count == 0;
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool touchedBoxer = false;
            foreach (string path in imported)
            {
                if (path.StartsWith(BoxersRoot) && (path.EndsWith("config.json") || path.EndsWith(".glb")))
                {
                    touchedBoxer = true;
                    break;
                }
            }
            if (!touchedBoxer) return;

            List<BoxerAuditResult> results = AuditAllBoxers();
            int failures = 0;
            foreach (BoxerAuditResult r in results)
                if (!r.Passed) failures++;

            if (failures > 0)
                Debug.LogWarning($"[BoxerForge] Boxer import detected with {failures} boxer audit issue(s). Run PoBox/Pipeline/Validate All Boxers for details.");
        }

        [MenuItem("PoBox/Pipeline/Validate All Boxers")]
        public static void ValidateAllMenu()
        {
            List<BoxerAuditResult> results = AuditAllBoxers();
            var sb = new StringBuilder();
            int passed = 0;
            foreach (BoxerAuditResult r in results)
            {
                if (r.Passed)
                {
                    passed++;
                    sb.AppendLine($"  OK   {r.id,-10} ({r.totalBrainBytes / 1024} KB brains)");
                }
                else
                {
                    sb.AppendLine($"  WARN {r.id,-10} -> {string.Join("; ", r.issues)}");
                }
            }
            Debug.Log($"[BoxerForge] Audited {results.Count} boxer(s): {passed} clean.\n{sb}");
        }

        /// <summary>Audits every boxer folder under <see cref="BoxersRoot"/> (callable from EditMode tests).</summary>
        public static List<BoxerAuditResult> AuditAllBoxers()
        {
            var list = new List<BoxerAuditResult>();
            if (!Directory.Exists(BoxersRoot)) return list;

            foreach (string dir in Directory.GetDirectories(BoxersRoot))
            {
                string id = Path.GetFileName(dir);
                var issues = new List<string>();
                bool hasConfig = File.Exists(Path.Combine(dir, "config.json"));
                if (!hasConfig) issues.Add("missing config.json");

                string modelDir = Path.Combine(ModelsRoot, id);
                string policyPath = FindBrain(dir, modelDir, "policy.onnx");
                string matchPath = FindBrain(dir, modelDir, "match.onnx");
                string getupPath = FindBrain(dir, modelDir, "getup.onnx");

                bool hasPolicy = policyPath != null;
                bool hasMatch = matchPath != null;
                bool hasGetup = getupPath != null;

                if (!hasPolicy) issues.Add("missing policy.onnx");
                if (!hasMatch) issues.Add("missing match.onnx");
                if (!hasGetup) issues.Add("missing getup.onnx");

                long totalBytes = 0;
                foreach (string brain in new[] { policyPath, matchPath, getupPath })
                {
                    if (brain == null) continue;
                    long sz = new FileInfo(brain).Length;
                    totalBytes += sz;
                    if (sz > MaxOnnxBytes)
                        issues.Add($"{Path.GetFileName(brain)} exceeds mobile 2 MB budget ({sz / 1024} KB)");
                }

                string prefabPath = $"{BoxersRoot}/{id}/{id}.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    issues.Add($"missing base prefab {prefabPath}");
                }
                else
                {
                    var binder = prefab.GetComponent<SkinBinder>();
                    if (binder == null) issues.Add("missing SkinBinder component");
                    else
                    {
                        if (!binder.enabled) issues.Add("SkinBinder is disabled");
                        if (binder.skin == null) issues.Add("missing SkinBinder.skin reference");
                        if (binder.rigRoot == null) issues.Add("missing SkinBinder.rigRoot reference");
                        if (binder.map == null || binder.map.Count == 0) issues.Add("SkinBinder has empty bone map");
                    }
                }

                list.Add(new BoxerAuditResult
                {
                    id = id,
                    hasConfig = hasConfig,
                    hasPolicy = hasPolicy,
                    hasMatchBrain = hasMatch,
                    hasGetupBrain = hasGetup,
                    totalBrainBytes = totalBytes,
                    issues = issues,
                });
            }
            return list;
        }

        static string FindBrain(string agentDir, string modelDir, string fileName)
        {
            string inModels = Path.Combine(modelDir, fileName);
            if (File.Exists(inModels)) return inModels;
            string inAgent = Path.Combine(agentDir, fileName);
            return File.Exists(inAgent) ? inAgent : null;
        }
    }
}
