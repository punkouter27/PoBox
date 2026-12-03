using System;
using System.Collections.Generic;
using System.IO;
using PoBox.Audio;
using PoBox.Mj;
using PoBox.UI;
using UnityEditor;
using UnityEngine;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Writes the roster file, Assets/_Project/Data/Resources/Roster/roster.json (<see cref="RosterManifest"/>), that the
    /// first screen's grid is built from: every folder under Assets/_Project/Agents/Boxers with a config.json, its build
    /// and archetype from the config, and what loading the boxer finds: both corner prefabs (NAME Red, NAME Blue) with a
    /// match brain and a get-up brain on them, and an entry in voices.json. Menu PoBox/Roster/Rebuild roster.json, and on
    /// its own when a config.json or a prefab under the boxers' folder is imported. Written only when something but the
    /// time stamp changed.
    /// </summary>
    public class RosterManifestTool : AssetPostprocessor
    {
        const string BoxersDir = "Assets/_Project/Agents/Boxers";
        static string ManifestFile => RosterManifest.Root + "/roster.json";

        [Serializable]
        class Config
        {
            public string name;
            public float total_mass_kg, height_m;
            public Archetypes.Style style;
        }

        [MenuItem("PoBox/Roster/Rebuild roster.json")]
        public static void RebuildMenu()
        {
            RosterManifest m = Rebuild();
            int ok = 0;
            var locked = new List<string>();
            foreach (RosterManifest.Entry e in m.boxers)
                if (e.Valid) ok++;
                else locked.Add($"{e.name}: {string.Join(", ", e.checkedProblems)}");
            string text = $"[Roster] {m.boxers.Count} boxers, {ok} ready" + (locked.Count > 0 ? "; locked: " + string.Join("; ", locked) : "");
            if (locked.Count > 0) Debug.LogWarning(text);
            else Debug.Log(text);
        }

        public static RosterManifest Rebuild()
        {
            var m = new RosterManifest { generated = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") };
            VoiceManifest voices = File.Exists(VoiceManifest.Root + "/voices.json") ? VoiceManifest.Parse(File.ReadAllText(VoiceManifest.Root + "/voices.json")) : null;
            if (Directory.Exists(BoxersDir))
            {
                var dirs = new List<string>(Directory.GetDirectories(BoxersDir));
                dirs.Sort(StringComparer.Ordinal);
                foreach (string dir in dirs)
                {
                    string folder = Path.GetFileName(dir), config = Path.Combine(dir, "config.json");
                    if (!File.Exists(config)) continue;
                    m.boxers.Add(Entry(folder, dir.Replace('\\', '/'), config, voices));
                }
            }
            m.Validate();
            string json = JsonUtility.ToJson(m, true);
            if (!File.Exists(ManifestFile) || Strip(File.ReadAllText(ManifestFile)) != Strip(json))
            {
                Directory.CreateDirectory(RosterManifest.Root);
                File.WriteAllText(ManifestFile, json);
                AssetDatabase.ImportAsset(ManifestFile);
            }
            RosterManifest.Reload();
            return m;
        }

        static RosterManifest.Entry Entry(string folder, string dir, string configPath, VoiceManifest voices)
        {
            var problems = new List<string>();
            Config c = null;
            try { c = JsonUtility.FromJson<Config>(File.ReadAllText(configPath)); }
            catch (Exception ex) { problems.Add("config.json unreadable: " + ex.Message); }
            var e = new RosterManifest.Entry
            {
                id = folder.ToLowerInvariant(),
                name = folder.ToUpperInvariant(),
                heightM = c != null ? (float)Math.Round(c.height_m, 3) : 0f,
                massKg = c != null ? (float)Math.Round(c.total_mass_kg, 1) : 0f,
                archetype = Archetypes.Of(c?.style),
            };
            bool corners = true, match = true, getUp = true;
            foreach (string corner in new[] { "Red", "Blue" })
            {
                string path = $"{dir}/{folder} {corner}.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                MjBoxer boxer = prefab != null ? prefab.GetComponentInChildren<MjBoxer>(true) : null;
                if (boxer == null) { corners = false; problems.Add($"no boxer in {folder} {corner}.prefab"); continue; }
                if (boxer.config == null) problems.Add($"no config on {folder} {corner}.prefab");
                if (boxer.matchPolicy == null && boxer.policy == null) match = false;
                if (boxer.getUpPolicy == null) getUp = false;
            }
            e.corners = corners;
            e.matchBrain = corners && match;
            e.getUpBrain = corners && getUp;
            e.voice = voices?.Find(e.id) != null;
            e.problems = problems.ToArray();
            return e;
        }

        static string Strip(string json)
        {
            int at = json.IndexOf("\"generated\"", StringComparison.Ordinal);
            if (at < 0) return json;
            int end = json.IndexOf('\n', at);
            return end < 0 ? json.Substring(0, at) : json.Remove(at, end - at);
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (Touches(imported) || Touches(deleted) || Touches(moved) || Touches(movedFrom)) RebuildMenu();
        }

        static bool Touches(string[] paths)
        {
            foreach (string p in paths)
                if (p.StartsWith(BoxersDir + "/", StringComparison.OrdinalIgnoreCase)
                    && (p.EndsWith("/config.json", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)))
                    return true;
            return false;
        }
    }
}
