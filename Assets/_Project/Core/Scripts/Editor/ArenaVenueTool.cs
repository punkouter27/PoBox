using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using PoBox.Broadcast;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Editor menu automation for PoBox's parametric PCG venue generator: switches the active arena
    /// between all 5 venue tiers and ensures a <see cref="ParametricArenaGenerator"/> exists in the scene.
    /// </summary>
    public static class ArenaVenueTool
    {
        [MenuItem("PoBox/Venues/Apply Underground Gym")]
        public static void ApplyGym() => Apply(VenueTier.UndergroundGym);

        [MenuItem("PoBox/Venues/Apply Rooftop Ring")]
        public static void ApplyRooftop() => Apply(VenueTier.RooftopRing);

        [MenuItem("PoBox/Venues/Apply Neon Street Arena")]
        public static void ApplyNeon() => Apply(VenueTier.NeonStreetCage);

        [MenuItem("PoBox/Venues/Apply Vegas PPV Arena")]
        public static void ApplyVegas() => Apply(VenueTier.VegasPpvArena);

        [MenuItem("PoBox/Venues/Apply World Title Stadium")]
        public static void ApplyStadium() => Apply(VenueTier.WorldTitleStadium);

        static void Apply(VenueTier tier)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid()) return;
            ParametricArenaGenerator gen = Object.FindAnyObjectByType<ParametricArenaGenerator>();
            if (gen == null)
            {
                var go = new GameObject("ParametricArenaGenerator");
                gen = go.AddComponent<ParametricArenaGenerator>();
            }
            gen.ApplyTier(tier);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"[PoBox] Applied parametric venue: {tier}");
        }
    }
}
