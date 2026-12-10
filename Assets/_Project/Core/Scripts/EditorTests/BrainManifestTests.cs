using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;

namespace PoBox.EditorTests
{
    /// <summary>
    /// Verifies that every ONNX brain under <c>Assets/_Project/RL_Models</c> has a matching provenance
    /// entry in <c>brains_manifest.json</c> (path, byte size, SHA-256 hash, run id, and valid gate status),
    /// catching silent overwrites or untracked experimental copies before publish.
    /// </summary>
    public class BrainManifestTests
    {
        const string ModelsRoot = "Assets/_Project/RL_Models";
        static readonly string ManifestPath = Path.Combine(ModelsRoot, "brains_manifest.json");
        static readonly HashSet<string> ValidGates = new HashSet<string> { "passed", "legacy", "experimental", "placeholder" };

        [Serializable]
        class Manifest
        {
            public int schema_version = 0;
            public string mujoco_version = "";
            public Entry[] brains = Array.Empty<Entry>();
        }

        [Serializable]
        class Entry
        {
            public string path = "";
            public string boxer = "";
            public string role = "";
            public string body_gen = "";
            public string mujoco_version = "";
            public string run_id = "";
            public string gate_status = "";
            public string sha256 = "";
            public long size_bytes = 0;
            public string notes = "";
        }

        [Test]
        public void EveryShippedOnnxMatchesManifest()
        {
            Assert.IsTrue(File.Exists(ManifestPath), $"Missing brain manifest: {ManifestPath}");
            Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
            Assert.IsNotNull(manifest, "Failed to parse brains_manifest.json");
            Assert.IsNotNull(manifest.brains, "brains_manifest.json has no brains array");

            var byPath = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (Entry e in manifest.brains)
            {
                Assert.IsFalse(string.IsNullOrEmpty(e.path), "Manifest entry missing path");
                Assert.IsFalse(byPath.ContainsKey(e.path), $"Duplicate manifest entry: {e.path}");
                byPath[e.path] = e;
            }

            string rootFull = Path.GetFullPath(ModelsRoot);
            var disk = Directory.GetFiles(rootFull, "*.onnx", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(rootFull, p).Replace('\\', '/'))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

            Assert.IsNotEmpty(disk, "Expected ONNX files under Assets/_Project/RL_Models");

            var missing = disk.Where(p => !byPath.ContainsKey(p)).ToList();
            Assert.IsEmpty(missing, "ONNX files missing from brains_manifest.json: " + string.Join(", ", missing));

            var extra = byPath.Keys.Where(p => !disk.Contains(p)).ToList();
            Assert.IsEmpty(extra, "Manifest entries missing on disk: " + string.Join(", ", extra));

            using var sha = SHA256.Create();
            foreach (string rel in disk)
            {
                Entry e = byPath[rel];
                string full = Path.Combine(rootFull, rel);
                var info = new FileInfo(full);
                Assert.AreEqual(e.size_bytes, info.Length, $"Byte size mismatch for {rel}");
                using FileStream stream = File.OpenRead(full);
                string actualSha = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                Assert.AreEqual(e.sha256, actualSha, $"SHA-256 mismatch for {rel} (run brain_manifest.py --record or restore shipped brain)");
                Assert.IsTrue(ValidGates.Contains(e.gate_status), $"Invalid gate_status '{e.gate_status}' for {rel}");
                Assert.IsFalse(string.IsNullOrEmpty(e.run_id), $"Missing run_id for {rel}");
            }
        }
    }
}
