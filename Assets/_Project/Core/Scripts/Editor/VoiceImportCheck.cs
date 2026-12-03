using System.Collections.Generic;
using System.IO;
using PoBox.Audio;
using UnityEditor;
using UnityEngine;

namespace PoBox.EditorTools
{
    /// <summary>
    /// The voice/SFX delivery standard at import (owner's spec 2026-12-02, item 12): every .wav or .ogg put under the
    /// Voices folder is checked by <see cref="CueCheck"/> (named by the rule, 48 kHz, -16 LUFS ±1, at most -1.0 dBTP)
    /// and each one off it is reported in the console with what to fix. The game still plays it: a line too quiet is
    /// better than none, and the procedural voice stands in only for a cell not recorded. PoBox/Voices/Check recordings
    /// checks every file there and writes the table to Logs/voice_check.txt.
    /// </summary>
    public static class VoiceImportCheck
    {
        public const string ReportFile = "Logs/voice_check.txt";

        static bool IsRecording(string path) =>
            path.StartsWith(VoiceManifest.Root + "/", System.StringComparison.OrdinalIgnoreCase)
            && (path.EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ogg", System.StringComparison.OrdinalIgnoreCase));

        /// <summary>Checks one file under the Voices folder (an asset path). A .wav is read from its own bytes, an .ogg as Unity decoded it.</summary>
        public static CueCheck.Report Check(string assetPath)
        {
            string file = Path.GetFileName(assetPath);
            if (assetPath.EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase))
            {
                byte[] bytes = File.Exists(assetPath) ? File.ReadAllBytes(assetPath) : null;
                if (CueCheck.ReadWav(bytes, out float[] samples, out int channels, out int rate, out string why))
                    return CueCheck.Check(file, samples, channels, rate);
                return Unreadable(file, why);
            }
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null) return Unreadable(file, "Unity did not import it as audio");
            if (AssetImporter.GetAtPath(assetPath) is AudioImporter importer && importer.defaultSampleSettings.sampleRateSetting != AudioSampleRateSetting.PreserveSampleRate)
                return Unreadable(file, "its import settings change the sample rate: set Preserve Sample Rate");
            if (clip.loadType != AudioClipLoadType.DecompressOnLoad) clip.LoadAudioData();
            var data = new float[clip.samples * clip.channels];
            if (!clip.GetData(data, 0)) return Unreadable(file, "its samples could not be read (set Load Type to Decompress On Load)");
            return CueCheck.Check(file, data, clip.channels, clip.frequency);
        }

        static CueCheck.Report Unreadable(string file, string why) => new CueCheck.Report
        {
            file = file, lufs = double.NegativeInfinity, truePeakDb = double.NegativeInfinity,
            problems = new List<string> { why ?? "not readable" },
        };

        /// <summary>Called by the voice manifest's import hook with what was imported.</summary>
        public static void OnImported(string[] imported)
        {
            foreach (string p in imported)
                if (IsRecording(p))
                {
                    CueCheck.Report r = Check(p);
                    if (r.Ok) Debug.Log("[Voices] " + r);
                    else Debug.LogWarning($"[Voices] {p} is off the delivery standard (48 kHz, -16 LUFS, -1.0 dBTP, VOX_Entity_Emotion_NN): {r}");
                }
        }

        [MenuItem("PoBox/Voices/Check recordings")]
        public static void CheckAll()
        {
            var lines = new List<string>();
            int bad = 0;
            if (Directory.Exists(VoiceManifest.Root))
                foreach (string full in Directory.GetFiles(VoiceManifest.Root, "*.*", SearchOption.AllDirectories))
                {
                    string p = full.Replace('\\', '/');
                    if (!IsRecording(p)) continue;
                    CueCheck.Report r = Check(p);
                    if (!r.Ok) bad++;
                    lines.Add(r.ToString());
                }
            lines.Insert(0, $"{lines.Count} recordings under {VoiceManifest.Root}, {bad} off the standard (48 kHz, -16 LUFS ±1, at most -1.0 dBTP, VOX_Entity_Emotion_NN.wav|ogg)");
            Directory.CreateDirectory(Path.GetDirectoryName(ReportFile));
            File.WriteAllLines(ReportFile, lines);
            string summary = lines[0] + (lines.Count > 1 ? "\n" + string.Join("\n", lines.GetRange(1, Mathf.Min(20, lines.Count - 1))) : "");
            if (bad > 0) Debug.LogWarning("[Voices] " + summary);
            else Debug.Log("[Voices] " + summary);
        }
    }
}
