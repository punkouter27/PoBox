using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Rebuilds <c>Training/clips/boxing.npz</c> from any local RGB MoCap captures dropped into
    /// <c>Training/clips/rgb_raw/</c> (merged with the kinematic starter pack) by running
    /// <c>Training/amp.py prep-boxing --starter-pack</c>.
    /// </summary>
    public static class BoxingClipsTool
    {
        static string RepoRoot => Directory.GetParent(Application.dataPath)?.FullName ?? Directory.GetCurrentDirectory();
        static string RawDir => Path.Combine(RepoRoot, "Training", "clips", "rgb_raw");

        [MenuItem("PoBox/Clips/Rebuild Boxing Clips")]
        public static void RebuildBoxingClips()
        {
            string root = RepoRoot;
            string ampScript = Path.Combine(root, "Training", "amp.py");
            if (!File.Exists(ampScript))
            {
                Debug.LogError("[Clips] Training/amp.py not found under project root.");
                return;
            }

            string venvPython = Path.Combine(root, ".venv", "Scripts", "python.exe");
            bool useVenv = File.Exists(venvPython);
            string exe = useVenv ? venvPython : "uv";
            string args = useVenv
                ? "\"Training/amp.py\" prep-boxing --starter-pack"
                : "run --no-sync python \"Training/amp.py\" prep-boxing --starter-pack";

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = root,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            try
            {
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    Debug.LogError($"[Clips] Failed to start {exe}.");
                    return;
                }
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode == 0)
                    Debug.Log($"[Clips] Rebuilt boxing clips successfully:\n{stdout.Trim()}");
                else
                    Debug.LogError($"[Clips] Rebuild failed (exit {proc.ExitCode}):\n{stdout}\n{stderr}".Trim());
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Clips] Could not run boxing clip builder: {ex.Message}");
            }
        }

        [MenuItem("PoBox/Clips/Open RGB MoCap Drop Folder")]
        public static void OpenRgbDropFolder()
        {
            Directory.CreateDirectory(RawDir);
            EditorUtility.RevealInFinder(RawDir);
        }
    }
}
