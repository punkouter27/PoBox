using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mujoco;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PoBox.Mj;
using PoBox.Sim;
using PoBox.UI;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Authors Assets/_Project/Scenes/TrainingBag.unity: a boxing ring with a real physics-driven
    /// hanging heavy punching bag (imported directly from Training/models/player/bob_bag.xml for exact
    /// trainer parity) suspended in the center of the ring, all 8 CPU boxer prefabs + Bob (1P),
    /// <see cref="MjBagTraining"/>, and <see cref="TrainingBagView"/>. Zero PhysX components anywhere.
    ///
    /// Menu:      PoBox/Scene/Build Training Bag
    /// Batchmode: Unity.exe -batchmode -nographics -quit -projectPath . -executeMethod PoBox.EditorTools.TrainingBagScene.Build
    /// </summary>
    public static class TrainingBagScene
    {
        public const string ScenePath = "Assets/_Project/Scenes/TrainingBag.unity";
        const string BagXml = "Training/models/player/bob_bag.xml";
        const string Materials = "Assets/_Project/Environments/Materials";
        const string BoxersDir = "Assets/_Project/Agents/Boxers";
        const string BobPrefab = "Assets/_Project/Agents/Player/Bob/Bob.prefab";
        const string Uxml = "Assets/_Project/UI/TrainingBag.uxml";
        const string Panel = "Assets/_Project/UI/PoBoxPanel.asset";
        static readonly string[] CpuField = { "Matt", "Zombie", "Nick", "Trump", "Grandma", "Grandpa", "Kim", "Sokol" };

        [MenuItem("PoBox/Scene/Build Training Bag")]
        public static void BuildFromMenu() => Debug.Log(Make());

        public static void Build()
        {
            string report = Make();
            Debug.Log(report);
            if (Application.isBatchMode && report.StartsWith("training bag: failed")) EditorApplication.Exit(1);
        }

        public static string Make()
        {
            if (!File.Exists(BagXml)) return $"training bag: failed, missing {BagXml}";
            Scene src = EditorSceneManager.OpenScene(Paths.TestbedScene, OpenSceneMode.Single);
            Scene dst = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);

            Camera cam = null;
            foreach (GameObject root in src.GetRootGameObjects())
            {
                bool floor = root.GetComponentsInChildren<MjGeom>(true).Any(g => g.name == "floor");
                bool keep = floor || root.GetComponent<MjGlobalSettings>() != null || root.GetComponent<Light>() != null || root.GetComponent<Camera>() != null;
                if (!keep) continue;
                GameObject copy = Object.Instantiate(root);
                copy.name = root.name;
                SceneManager.MoveGameObjectToScene(copy, dst);
                if (copy.TryGetComponent(out Camera c)) cam = c;
                foreach (MjGeom g in copy.GetComponentsInChildren<MjGeom>(true))
                    if (g.name == "floor" && g.TryGetComponent(out MeshRenderer r)) r.enabled = false;
            }
            EditorSceneManager.CloseScene(src, true);
            SceneManager.SetActiveScene(dst);
            if (cam == null) return "training bag: failed, testbed has no camera";

            // Import exact heavy punching bag (body "bag", ball joint "bag_swing", geom "bag_geom", sites "bag_head"/"bag_body").
            Material bagMat = Mat("M_BagLeather", new Color(0.58f, 0.12f, 0.11f), 0.35f);
            MjcfImporter.DefaultMujocoMaterial = bagMat;
            GameObject bagImport = new MjcfImporter().ImportString(File.ReadAllText(BagXml), "bag_import");
            Transform bagBody = bagImport.transform.Find("bag");
            if (bagBody == null)
            {
                Object.DestroyImmediate(bagImport);
                return "training bag: failed, bob_bag.xml has no 'bag' body";
            }
            bagBody.SetParent(null, true);
            bagBody.name = "bag";
            Object.DestroyImmediate(bagImport);

            // Style the hanging bag and add visual chain cylinder (no PhysX collider).
            foreach (MeshRenderer mr in bagBody.GetComponentsInChildren<MeshRenderer>(true))
            {
                mr.enabled = true;
                mr.sharedMaterial = bagMat;
            }
            Primitive(bagBody, PrimitiveType.Cylinder, "Bag Chain", new Vector3(0f, -0.31f, 0f), new Vector3(0.03f, 0.31f, 0.03f), Mat("M_BagChain", new Color(0.65f, 0.67f, 0.72f), 0.6f, 0.85f));
            Primitive(bagBody, PrimitiveType.Cylinder, "Bag Cap", new Vector3(0f, -0.60f, 0f), new Vector3(0.24f, 0.02f, 0.24f), Mat("M_BagSteel", new Color(0.18f, 0.20f, 0.24f), 0.55f, 0.75f));

            BuildRingAndGantry();

            // Place all 8 CPU boxer prefabs + Bob (1P) switched off; MjBagTraining enables only the chosen one.
            var controllerGo = new GameObject("Training Bag Controller");
            var session = controllerGo.AddComponent<MjBagTraining>();
            session.sideCamera = cam;
            session.ringCentre = Vector2.zero;

            var castRoot = new GameObject("Fighters").transform;
            var cpuList = new List<MjBoxer>();
            foreach (string name in CpuField)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{BoxersDir}/{name}/{name}.prefab");
                if (prefab == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, castRoot);
                inst.name = name;
                inst.SetActive(false);
                var mj = inst.GetComponent<MjBoxer>();
                if (mj != null) cpuList.Add(mj);
            }
            session.cpuBoxers = cpuList.ToArray();

            var bobAsset = AssetDatabase.LoadAssetAtPath<GameObject>(BobPrefab);
            if (bobAsset != null)
            {
                var bobInst = (GameObject)PrefabUtility.InstantiatePrefab(bobAsset, castRoot);
                bobInst.name = "Bob";
                var input = bobInst.AddComponent<PlayerCommandInput>();
                input.boxer = bobInst.GetComponent<MjBoxer>();
                input.playerSlot = 0;
                input.humanControlled = true;
                bobInst.SetActive(false);
                session.playerBob = bobInst.GetComponent<MjBoxer>();
            }

            // Wire HUD document (TrainingBag.uxml)
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Uxml);
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(Panel);
            if (uxml == null || panel == null) return $"training bag: failed, missing {Uxml} or {Panel}";
            var uiGo = new GameObject("Training Bag UI");
            var doc = uiGo.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = uxml;
            var view = uiGo.AddComponent<TrainingBagView>();
            view.session = session;

            // Initial side-view camera framing
            cam.transform.position = new Vector3(-0.4f, 1.85f, -3.8f);
            cam.transform.LookAt(new Vector3(-0.4f, 1.15f, 0f), Vector3.up);

            EditorSceneManager.SaveScene(dst, ScenePath);
            AddToBuild();
            AssetDatabase.SaveAssets();
            return $"training bag: wrote {ScenePath} ({cpuList.Count} CPU boxers, Bob {(session.playerBob != null ? "ready" : "missing")}, bag centered at (0, 2.45, 0), in build)";
        }

        static void BuildRingAndGantry()
        {
            const float half = 3.05f;
            Transform root = new GameObject("Training Ring").transform;
            Material canvas = Mat("M_BagCanvas", new Color(0.84f, 0.86f, 0.90f), 0.15f);
            Material apron = Mat("M_BagApron", new Color(0.11f, 0.14f, 0.22f), 0.30f);
            Material steel = Mat("M_BagSteel", new Color(0.18f, 0.20f, 0.24f), 0.55f, 0.75f);
            Material rope = Mat("M_BagRope", new Color(0.88f, 0.88f, 0.90f), 0.35f);
            Material redPost = Mat("M_BagPostRed", new Color(0.84f, 0.18f, 0.18f), 0.35f);
            Material bluePost = Mat("M_BagPostBlue", new Color(0.18f, 0.45f, 0.88f), 0.35f);
            Material whitePost = Mat("M_BagPostWhite", new Color(0.92f, 0.93f, 0.95f), 0.35f);

            // Canvas & raised apron
            Box(root, "Canvas", new Vector3(0f, -0.05f, 0f), new Vector3(half * 2f + 0.6f, 0.10f, half * 2f + 0.6f), canvas);
            Box(root, "Apron", new Vector3(0f, -0.55f, 0f), new Vector3(half * 2f + 0.8f, 0.90f, half * 2f + 0.8f), apron);
            Box(root, "Gym Floor", new Vector3(0f, -1.05f, 0f), new Vector3(32f, 0.10f, 32f), Mat("M_BagGymFloor", new Color(0.09f, 0.10f, 0.13f), 0.2f));

            // 4 corner posts
            Vector3[] corners =
            {
                new Vector3(-half, 0.75f, -half),
                new Vector3(half, 0.75f, half),
                new Vector3(-half, 0.75f, half),
                new Vector3(half, 0.75f, -half),
            };
            Material[] postMats = { redPost, bluePost, whitePost, whitePost };
            for (int i = 0; i < 4; i++)
                Primitive(root, PrimitiveType.Cylinder, $"Post {i}", corners[i], new Vector3(0.14f, 0.75f, 0.14f), postMats[i]);

            // 3 rope tiers along all 4 sides
            float[] heights = { 0.48f, 0.92f, 1.35f };
            for (int r = 0; r < heights.Length; r++)
            {
                float y = heights[r];
                Box(root, $"Rope N {r}", new Vector3(0f, y, half), new Vector3(half * 2f, 0.032f, 0.032f), rope);
                Box(root, $"Rope S {r}", new Vector3(0f, y, -half), new Vector3(half * 2f, 0.032f, 0.032f), rope);
                Box(root, $"Rope E {r}", new Vector3(half, y, 0f), new Vector3(0.032f, 0.032f, half * 2f), rope);
                Box(root, $"Rope W {r}", new Vector3(-half, y, 0f), new Vector3(0.032f, 0.032f, half * 2f), rope);
            }

            // Overhead heavy-bag gantry spanning the ring along X so the side camera (on -Z) has a 100% clear view.
            float gSpan = half + 0.45f;
            Box(root, "Gantry Pillar West", new Vector3(-gSpan, 1.35f, 0f), new Vector3(0.14f, 2.70f, 0.14f), steel);
            Box(root, "Gantry Pillar East", new Vector3(gSpan, 1.35f, 0f), new Vector3(0.14f, 2.70f, 0.14f), steel);
            Box(root, "Gantry Crossbeam", new Vector3(0f, 2.55f, 0f), new Vector3(gSpan * 2f + 0.2f, 0.16f, 0.16f), steel);
            Box(root, "Bag Swivel Mount", new Vector3(0f, 2.46f, 0f), new Vector3(0.22f, 0.06f, 0.22f), steel);
        }

        static void AddToBuild()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == ScenePath)) return;
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat) =>
            Primitive(parent, PrimitiveType.Cube, name, pos, scale, mat);

        static GameObject Primitive(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            // No PhysX colliders in a MuJoCo scene.
            var col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            if (go.TryGetComponent(out Renderer r) && mat != null) r.sharedMaterial = mat;
            return go;
        }

        static Material Mat(string name, Color color, float smooth = 0.4f, float metal = 0f)
        {
            string path = $"{Materials}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Directory.CreateDirectory(Materials);
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
                mat.SetFloat("_Smoothness", smooth);
                mat.SetFloat("_Metallic", metal);
                AssetDatabase.CreateAsset(mat, path);
            }
            return mat;
        }
    }
}
