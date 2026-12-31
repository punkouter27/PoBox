using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using PoBox.Audio;
using PoBox.Broadcast;
using PoBox.Fx;

namespace PoBox.EditorTools
{
    /// <summary>
    /// One-click interactive scene wiring utility for PoBox's upgraded broadcast systems
    /// (Azure AI Speech announcer host, Spline PCG arena generator, APV scenario blender,
    /// softbody deformer, GPU hit VFX, and crowd compute controller).
    /// </summary>
    public static class BroadcastUpgradeWiring
    {
        const string ArenaScenePath = "Assets/_Project/Scenes/Arena.unity";

        [MenuItem("PoBox/Scene/Wire Broadcast Upgrades")]
        public static void WireArena()
        {
            var scene = EditorSceneManager.OpenScene(ArenaScenePath, OpenSceneMode.Single);
            int added = 0;

            added += EnsureComponent<AzureSpeechAnnouncer>("Azure Speech Announcer");
            added += EnsureComponent<ArenaProbeScenarioBlender>("Arena Probe Scenario Blender");
            added += EnsureComponent<SoftbodyImpactDeformer>("Softbody Impact Deformer");
            added += EnsureComponent<SurfaceDamageMap>("Surface Damage Map");
            added += EnsureComponent<ParametricArenaGenerator>("Parametric Arena Generator");

            if (added > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }

            Debug.Log($"[PoBox] Broadcast upgrades wired in Arena.unity ({added} component(s) added).");
        }

        static int EnsureComponent<T>(string objectName) where T : Component
        {
            if (Object.FindAnyObjectByType<T>() != null) return 0;
            var go = new GameObject(objectName);
            go.AddComponent<T>();
            return 1;
        }
    }
}
