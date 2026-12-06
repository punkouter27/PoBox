using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using PoBox.Audio;
using PoBox.Broadcast;
using PoBox.Diag;
using PoBox.Fx;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Ensures URP renderer assets use Forward+ (clustered multi-light rendering) and provides one-click
    /// wiring of the entire non-retraining broadcast feature suite (with shader/compute/light references
    /// populated) into <c>Arena.unity</c> and <c>Melee.unity</c>.
    /// </summary>
    public static class ForwardPlusSetup
    {
        const string GpuHitComputePath = "Assets/_Project/Environments/Shaders/GpuHitParticles.compute";
        const string GpuHitShaderPath = "Assets/_Project/Environments/Shaders/GpuHitParticles.shader";
        const string CrowdComputePath = "Assets/_Project/Environments/Shaders/CrowdWave.compute";
        const string CrowdShaderPath = "Assets/_Project/Environments/Shaders/CrowdInstanced.shader";
        const string DamageStampPath = "Assets/_Project/Environments/Shaders/CanvasDamageStamp.shader";
        const string ShockwaveShaderPath = "Assets/_Project/Environments/Shaders/HitShockwaveLens.shader";
        const string GlassShaderPath = "Assets/_Project/Environments/Shaders/BroadcastGlass.shader";
        const string FluidShaderPath = "Assets/_Project/Environments/Shaders/CanvasFluid.shader";
        const string SmokeShaderPath = "Assets/_Project/Environments/Shaders/ArenaSmokeVolumetric.shader";
        const string ChalkShaderPath = "Assets/_Project/Environments/Shaders/ChalkSmokeParticle.shader";
        const string MaterialsDir = "Assets/_Project/Environments/Materials";

        [MenuItem("PoBox/Graphics/Verify Forward+ & Show Lights")]
        public static void VerifyAndWire()
        {
            string[] guids = AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets/_Project/Data/Settings" });
            int updated = 0;
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (renderer == null) continue;
                var so = new SerializedObject(renderer);
                SerializedProperty mode = so.FindProperty("m_RenderingMode");
                if (mode != null && mode.intValue != (int)RenderingMode.ForwardPlus)
                {
                    mode.intValue = (int)RenderingMode.ForwardPlus;
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(renderer);
                    updated++;
                    Debug.Log($"[PoBox] Switched {path} to Forward+ clustered lighting.");
                }
            }
            if (updated > 0) AssetDatabase.SaveAssets();

            WireBroadcastSuiteInOpenScene();
            Debug.Log($"[PoBox] Forward+ audit complete ({guids.Length} renderer assets checked, {updated} upgraded).");
        }

        [MenuItem("PoBox/Pipeline/Wire Broadcast Feature Suite (Arena + Melee)")]
        public static void WireAllFightScenes()
        {
            string original = EditorSceneManager.GetActiveScene().path;
            foreach (string scenePath in new[] { "Assets/_Project/Scenes/Arena.unity", "Assets/_Project/Scenes/Melee.unity" })
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                WireBroadcastSuiteInOpenScene();
                EditorSceneManager.SaveOpenScenes();
            }
            if (!string.IsNullOrEmpty(original))
                EditorSceneManager.OpenScene(original, OpenSceneMode.Single);
            Debug.Log("[PoBox] Wired and saved broadcast feature suite into Arena.unity and Melee.unity.");
        }

        [MenuItem("PoBox/Pipeline/Wire Broadcast Feature Suite")]
        public static void WireBroadcastSuiteInOpenScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (!scene.IsValid()) return;

            GameObject root = GameObject.Find("BroadcastFeatureSuite");
            if (root == null) root = new GameObject("BroadcastFeatureSuite");

            Ensure<ArenaShowLights>(root, "ArenaShowLights");
            Ensure<ArenaProbeScenarioBlender>(root, "ArenaProbeScenarioBlender");

            SurfaceDamageMap damageMap = Ensure<SurfaceDamageMap>(root, "SurfaceDamageMap");
            AssignObjectRef(damageMap, "stampShader", AssetDatabase.LoadAssetAtPath<Shader>(DamageStampPath));

            Ensure<BroadcastQualityGovernor>(root, "BroadcastQualityGovernor");

            GpuHitVfx hitVfx = Ensure<GpuHitVfx>(root, "GpuHitVfx");
            AssignObjectRef(hitVfx, "stepShader", AssetDatabase.LoadAssetAtPath<ComputeShader>(GpuHitComputePath));
            AssignObjectRef(hitVfx, "renderShader", AssetDatabase.LoadAssetAtPath<Shader>(GpuHitShaderPath));

            GpuCrowdController crowd = Ensure<GpuCrowdController>(root, "GpuCrowdController");
            AssignObjectRef(crowd, "crowdCompute", AssetDatabase.LoadAssetAtPath<ComputeShader>(CrowdComputePath));
            AssignObjectRef(crowd, "crowdShader", AssetDatabase.LoadAssetAtPath<Shader>(CrowdShaderPath));
            // Place compute-driven upper-bowl ring outside existing lower stands so both layer cleanly.
            SetFloatProp(crowd, "firstRowRadius", 12.2f);
            SetIntProp(crowd, "tiers", 5);

            // Live Burst XPBD corner towel pinned at the red corner rope height (zero PhysX).
            BurstXpbdCloth towel = Ensure<BurstXpbdCloth>(root, "CornerTowel_XPBD");
            towel.transform.position = new Vector3(-2.95f, 1.32f, -2.95f);
            towel.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
            MeshRenderer towelRenderer = towel.GetComponent<MeshRenderer>();
            if (towelRenderer != null && towelRenderer.sharedMaterial == null)
                towelRenderer.sharedMaterial = FindAnyLitMaterial();

            Ensure<SoftbodyImpactDeformer>(root, "SoftbodyImpactDeformer");
            Ensure<FightScienceTelemetry>(root, "FightScienceTelemetry");
            Ensure<GranularAudioEngine>(root, "GranularAudioEngine");

            ArenaAcoustics acoustics = Ensure<ArenaAcoustics>(root, "ArenaAcoustics");
            AudioListener listener = Object.FindAnyObjectByType<AudioListener>();
            if (listener != null)
            {
                AudioReverbFilter rev = listener.GetComponent<AudioReverbFilter>() ?? listener.gameObject.AddComponent<AudioReverbFilter>();
                AudioLowPassFilter lpf = listener.GetComponent<AudioLowPassFilter>() ?? listener.gameObject.AddComponent<AudioLowPassFilter>();
                AssignObjectRef(acoustics, "reverbFilter", rev);
                AssignObjectRef(acoustics, "lowPassFilter", lpf);
            }

            Ensure<CrossPlatformTts>(root, "CrossPlatformTts");
            Ensure<WinProbabilityModel>(root, "WinProbabilityModel");
            Ensure<HighlightDirector>(root, "HighlightDirector");

            ParametricArenaGenerator venueGen = Ensure<ParametricArenaGenerator>(root, "ParametricArenaGenerator");
            WireVenueSpots(venueGen);

            Ensure<VideoClipExporter>(root, "VideoClipExporter");

            // Polish suite: localized refractive shockwave, bio-acoustic/reactive audio DSP, and bounded shader materials.
            HitShockwaveController shock = Ensure<HitShockwaveController>(root, "HitShockwaveController");
            AssignObjectRef(shock, "shockwaveShader", AssetDatabase.LoadAssetAtPath<Shader>(ShockwaveShaderPath));

            Ensure<BreathAndWhooshSynth>(root, "BreathAndWhooshSynth");
            Ensure<RingSurfaceAudio>(root, "RingSurfaceAudio");
            Ensure<BroadcastMixEngine>(root, "BroadcastMixEngine");

            Material glassMat = EnsureMaterial("M_BroadcastGlass.mat", GlassShaderPath);
            Material fluidMat = EnsureMaterial("M_CanvasFluid.mat", FluidShaderPath);
            Material smokeMat = EnsureMaterial("M_ArenaSmokeVolumetric.mat", SmokeShaderPath);
            Material chalkMat = EnsureMaterial("M_ChalkSmokeParticle.mat", ChalkShaderPath);

            EnsureVolumetricSmokeVeil(root, smokeMat);
            EnsureCornerGlassAndFluidProps(root, glassMat, fluidMat);
            WireChalkMaterialOnHitSpray(chalkMat);

            EditorSceneManager.MarkSceneDirty(scene);
        }

        static Material EnsureMaterial(string fileName, string shaderPath)
        {
            string matPath = $"{MaterialsDir}/{fileName}";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (mat == null && sh != null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat != null && sh != null && mat.shader != sh)
            {
                mat.shader = sh;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        static void EnsureVolumetricSmokeVeil(GameObject root, Material smokeMat)
        {
            if (smokeMat == null || root.transform.Find("ArenaSmokeVeil") != null) return;
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "ArenaSmokeVeil";
            Object.DestroyImmediate(quad.GetComponent<Collider>()); // Zero PhysX invariant
            quad.transform.SetParent(root.transform, false);
            quad.transform.position = new Vector3(0f, 3.8f, 0f);
            quad.transform.localScale = new Vector3(8.5f, 5.2f, 1f);
            quad.GetComponent<MeshRenderer>().sharedMaterial = smokeMat;
        }

        static void EnsureCornerGlassAndFluidProps(GameObject root, Material glassMat, Material fluidMat)
        {
            if (glassMat != null && root.transform.Find("CornerBottleGlass") == null)
            {
                GameObject bottle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                bottle.name = "CornerBottleGlass";
                Object.DestroyImmediate(bottle.GetComponent<Collider>()); // Zero PhysX invariant
                bottle.transform.SetParent(root.transform, false);
                bottle.transform.position = new Vector3(-3.35f, 0.22f, -3.35f);
                bottle.transform.localScale = new Vector3(0.09f, 0.16f, 0.09f);
                bottle.GetComponent<MeshRenderer>().sharedMaterial = glassMat;
            }
            if (fluidMat != null && root.transform.Find("CornerBucketFluid") == null)
            {
                GameObject fluid = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                fluid.name = "CornerBucketFluid";
                Object.DestroyImmediate(fluid.GetComponent<Collider>()); // Zero PhysX invariant
                fluid.transform.SetParent(root.transform, false);
                fluid.transform.position = new Vector3(3.35f, 0.24f, 3.35f);
                fluid.transform.localScale = new Vector3(0.28f, 0.01f, 0.28f);
                fluid.GetComponent<MeshRenderer>().sharedMaterial = fluidMat;
            }
        }

        static void WireChalkMaterialOnHitSpray(Material chalkMat)
        {
            if (chalkMat == null) return;
            HitSpray spray = Object.FindAnyObjectByType<HitSpray>();
            if (spray == null) return;
            var so = new SerializedObject(spray);
            SerializedProperty dust = so.FindProperty("dustMaterial");
            if (dust != null && dust.objectReferenceValue == null)
            {
                dust.objectReferenceValue = chalkMat;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(spray);
            }
        }

        static T Ensure<T>(GameObject parent, string childName) where T : Component
        {
            T existing = Object.FindAnyObjectByType<T>();
            if (existing != null) return existing;
            var go = new GameObject(childName);
            go.transform.SetParent(parent.transform, false);
            return go.AddComponent<T>();
        }

        static void AssignObjectRef(Object target, string propName, Object asset)
        {
            if (target == null || asset == null) return;
            var so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null && prop.objectReferenceValue != asset)
            {
                prop.objectReferenceValue = asset;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(target);
            }
        }

        static void SetFloatProp(Object target, string propName, float value)
        {
            if (target == null) return;
            var so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.floatValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(target);
            }
        }

        static void SetIntProp(Object target, string propName, int value)
        {
            if (target == null) return;
            var so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.intValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(target);
            }
        }

        static void WireVenueSpots(ParametricArenaGenerator venueGen)
        {
            var spots = new List<Light>();
            foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
                if (l.name.StartsWith("Spot_")) spots.Add(l);
            if (spots.Count == 0) return;

            var so = new SerializedObject(venueGen);
            SerializedProperty arr = so.FindProperty("keySpots");
            if (arr == null) return;
            arr.arraySize = spots.Count;
            for (int i = 0; i < spots.Count; i++)
                arr.GetArrayElementAtIndex(i).objectReferenceValue = spots[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(venueGen);
        }

        static Material FindAnyLitMaterial()
        {
            string[] mats = AssetDatabase.FindAssets("M_Rope t:Material", new[] { "Assets/_Project/Environments/Materials" });
            if (mats.Length > 0) return AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(mats[0]));
            return AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
        }
    }
}
