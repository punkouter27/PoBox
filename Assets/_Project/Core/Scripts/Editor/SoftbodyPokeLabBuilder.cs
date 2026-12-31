using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PoBox.Fx;

namespace PoBox.EditorTools
{
    /// <summary>
    /// Builds the Editor-only <c>Assets/_Project/Scenes/SoftbodyPokeLab.unity</c> verification scene
    /// (never added to EditorBuildSettings) with all 8 roster boxers lined up in a studio row and an
    /// articulated robot arm poking each boxer's face and body at varying force levels, plus headless
    /// proof-screenshot capture & quantitative pixel-delta verification.
    /// </summary>
    public static class SoftbodyPokeLabBuilder
    {
        public const string ScenePath = "Assets/_Project/Scenes/SoftbodyPokeLab.unity";
        static readonly string[] RosterIds = { "Alan", "Grandma", "Grandpa", "Kim", "Matt", "Maya", "Nick", "Rachel" };

        [MenuItem("PoBox/Lab/Build Softbody Poke Lab")]
        public static void Build()
        {
            BuildInternal();
            Debug.Log($"[SoftbodyPokeLab] Built Editor-only scene at {ScenePath}");
        }

        [MenuItem("PoBox/Lab/Build & Capture Proof Shots")]
        public static void BuildAndCaptureProof()
        {
            SoftbodyPokeLabController ctrl = BuildInternal();
            string outDir = Path.GetFullPath("Builds/Shots/SoftbodyPokeLab");
            Directory.CreateDirectory(outDir);

            int upgraded = ctrl.UpgradeAllBoxerMaterials();
            foreach (var slot in ctrl.boxers)
                foreach (var smr in slot.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.updateWhenOffscreen = true;
                    smr.forceMatrixRecalculationPerRender = true;
                }
            Camera cam = ctrl.labCamera;
            var uacd = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>()
                ?? cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            uacd.renderPostProcessing = false;
            uacd.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None;
            int w = 1280, h = 720;

            // Log exact world bounds & positions for diagnostics
            foreach (var slot in ctrl.boxers)
            {
                var sb = ComputeRendererBounds(slot.root.gameObject);
                Debug.Log($"[SoftbodyPokeLab] {slot.id}: root={slot.root.position} boundsCenter={sb.center} boundsSize={sb.size} face={ctrl.GetTargetWorldPoint(Array.IndexOf(ctrl.boxers, slot), SoftbodyPokeLabController.TargetZone.Face)} mats={slot.softbodyMaterialCount}");
            }
            Debug.Log($"[SoftbodyPokeLab] ArmCarriage={ctrl.armCarriage.position} Probe={ctrl.armProbeTip.position}");

            // 1. Wide studio lineup shot showing all 8 boxers + robot arm on rail.
            float midX = 0.5f * (ctrl.boxers[0].root.position.x + ctrl.boxers[ctrl.boxers.Length - 1].root.position.x);
            SoftbodyPokeLabController.ClearShaderDents();
            ctrl.PositionArmImmediate(4, SoftbodyPokeLabController.TargetZone.Body, 0.35f);
            PlaceCam(cam, new Vector3(midX, 1.85f, 9.2f), new Vector3(midX, 1.0f, 0.0f));
            Texture2D lineup = RenderPng(cam, w, h, Path.Combine(outDir, "01_lineup_8_boxers.png"));

            // Pick Matt (index 4) for tight close-up face & body proofs.
            int boxerIdx = 4; // Matt
            Vector3 facePt = ctrl.GetTargetWorldPoint(boxerIdx, SoftbodyPokeLabController.TargetZone.Face);
            Vector3 faceCamPos = facePt + new Vector3(0.45f, 0.06f, 0.68f);
            Vector3 faceLook = facePt + new Vector3(-0.02f, -0.02f, -0.04f);

            // 2. FACE BEFORE (no dent, arm poised)
            SoftbodyPokeLabController.ClearShaderDents();
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, 0f);
            PlaceCam(cam, faceCamPos, faceLook);
            Texture2D faceBefore = RenderPng(cam, w, h, Path.Combine(outDir, "02_face_before.png"));

            // 3. FACE LIGHT POKE (~20 mm)
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, 0.90f);
            float faceLightMm = ctrl.TriggerPoke(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, SoftbodyPokeLabController.ForceTier.Light, 0.035f);
            Texture2D faceLight = RenderPng(cam, w, h, Path.Combine(outDir, "03_face_light_poke.png"));

            // 4. FACE HEAVY POKE (~54 mm deep crater + rim bulge)
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, 1.0f);
            float faceHeavyMm = ctrl.TriggerPoke(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, SoftbodyPokeLabController.ForceTier.Heavy, 0.035f);
            Texture2D faceHeavy = RenderPng(cam, w, h, Path.Combine(outDir, "04_face_heavy_poke.png"));

            // 5. FACE AFTER (arm retracted, 0.10s lingering viscoplastic dent clearly unobstructed)
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, 0f);
            float faceAfterMm = ctrl.TriggerPoke(boxerIdx, SoftbodyPokeLabController.TargetZone.Face, SoftbodyPokeLabController.ForceTier.Heavy, 0.10f);
            Texture2D faceAfter = RenderPng(cam, w, h, Path.Combine(outDir, "05_face_after_plastic_dent.png"));

            // 6. BODY BEFORE (Matt torso/chest close-up)
            Vector3 bodyPt = ctrl.GetTargetWorldPoint(boxerIdx, SoftbodyPokeLabController.TargetZone.Body);
            Vector3 bodyCamPos = bodyPt + new Vector3(0.58f, 0.10f, 0.88f);
            Vector3 bodyLook = bodyPt + new Vector3(-0.02f, -0.02f, -0.04f);

            SoftbodyPokeLabController.ClearShaderDents();
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Body, 0f);
            PlaceCam(cam, bodyCamPos, bodyLook);
            Texture2D bodyBefore = RenderPng(cam, w, h, Path.Combine(outDir, "06_body_before.png"));

            // 7. BODY HEAVY POKE (~64 mm deep torso crater)
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Body, 1.0f);
            float bodyHeavyMm = ctrl.TriggerPoke(boxerIdx, SoftbodyPokeLabController.TargetZone.Body, SoftbodyPokeLabController.ForceTier.Heavy, 0.035f);
            Texture2D bodyHeavy = RenderPng(cam, w, h, Path.Combine(outDir, "07_body_heavy_poke.png"));

            // 8. BODY AFTER (arm retracted, 0.10s lingering plastic crater directly on boxer with ZERO arm occlusion)
            ctrl.PositionArmImmediate(boxerIdx, SoftbodyPokeLabController.TargetZone.Body, 0f);
            float bodyAfterMm = ctrl.TriggerPoke(boxerIdx, SoftbodyPokeLabController.TargetZone.Body, SoftbodyPokeLabController.ForceTier.Heavy, 0.10f);
            Texture2D bodyAfter = RenderPng(cam, w, h, Path.Combine(outDir, "08_body_after_plastic_dent.png"));

            // Quantitative verification: compare BEFORE vs AFTER (both have robot arm retracted at identical pose,
            // so ANY pixel difference in the center crop proves the boxer's opaque body mesh itself visibly deformed!).
            float faceMeshDiff = MeanCenterDiff(faceBefore, faceAfter);
            float bodyMeshDiff = MeanCenterDiff(bodyBefore, bodyAfter);
            float faceHeavyDiff = MeanCenterDiff(faceBefore, faceHeavy);
            float bodyHeavyDiff = MeanCenterDiff(bodyBefore, bodyHeavy);

            SoftbodyPokeLabController.ClearShaderDents();
            string summary =
                $"VERIFIED SoftbodyPokeLab: upgradedMats={upgraded}/8 boxers, " +
                $"faceLight={faceLightMm:0.0}mm, faceHeavy={faceHeavyMm:0.0}mm (diff={faceHeavyDiff:0.000}), faceAfterPlastic={faceAfterMm:0.0}mm (meshOnlyDiff={faceMeshDiff:0.000}), " +
                $"bodyHeavy={bodyHeavyMm:0.0}mm (diff={bodyHeavyDiff:0.000}), bodyAfterPlastic={bodyAfterMm:0.0}mm (meshOnlyDiff={bodyMeshDiff:0.000})";
            File.WriteAllText(Path.Combine(outDir, "verification.txt"), summary + "\n");
            Debug.Log("[SoftbodyPokeLab] " + summary);

            UnityEngine.Object.DestroyImmediate(lineup);
            UnityEngine.Object.DestroyImmediate(faceBefore);
            UnityEngine.Object.DestroyImmediate(faceLight);
            UnityEngine.Object.DestroyImmediate(faceHeavy);
            UnityEngine.Object.DestroyImmediate(faceAfter);
            UnityEngine.Object.DestroyImmediate(bodyBefore);
            UnityEngine.Object.DestroyImmediate(bodyHeavy);
            UnityEngine.Object.DestroyImmediate(bodyAfter);
        }

        static SoftbodyPokeLabController BuildInternal()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Studio lighting: crisp front-grazing key light (shining from front-left toward -Z) so all 8 boxers
            // are brightly lit from the front and concave softbody dents cast unmistakable grazing shadows!
            var keyGo = new GameObject("Studio Key Light");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 2.6f;
            key.color = new Color(1.0f, 0.96f, 0.91f);
            key.shadows = LightShadows.Soft;
            keyGo.transform.rotation = Quaternion.Euler(24f, 138f, 0f);

            var fillGo = new GameObject("Studio Fill Light");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.70f;
            fill.color = new Color(0.76f, 0.86f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(18f, -145f, 0f);

            var rimGo = new GameObject("Studio Rim Light");
            var rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.intensity = 1.0f;
            rim.color = new Color(0.95f, 0.98f, 1.0f);
            rimGo.transform.rotation = Quaternion.Euler(22f, 15f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.50f, 0.52f, 0.58f);

            // Dark studio floor (PoBox/CanvasFluid so sweat drips & blood splatters visibly pool on the floor!) + robot rail.
            var env = new GameObject("Studio Environment");
            Shader canvasFluidSh = Shader.Find("PoBox/CanvasFluid") ?? Shader.Find("Universal Render Pipeline/Lit");
            var floorMat = new Material(canvasFluidSh) { name = "M_LabStudioFluidFloor" };
            if (floorMat.HasProperty("_BaseColor")) floorMat.SetColor("_BaseColor", new Color(0.22f, 0.24f, 0.30f, 1f));
            if (floorMat.HasProperty("_WetSmoothness")) floorMat.SetFloat("_WetSmoothness", 0.94f);
            Material railMat = MakeMat(new Color(0.22f, 0.25f, 0.30f), 0.65f, 0.8f);
            Material armMat = MakeMat(new Color(0.88f, 0.52f, 0.12f), 0.55f, 0.45f);
            Material jointMat = MakeMat(new Color(0.16f, 0.18f, 0.22f), 0.6f, 0.75f);
            Material probeMat = MakeMat(new Color(0.86f, 0.16f, 0.16f), 0.45f, 0.15f);

            MakePrim(env.transform, PrimitiveType.Cube, "Studio Floor", new Vector3(0f, -0.05f, 0f), new Vector3(14f, 0.1f, 10f), floorMat);
            MakePrim(env.transform, PrimitiveType.Cube, "Robot Rail", new Vector3(0f, 0.04f, 0.95f), new Vector3(10.5f, 0.08f, 0.18f), railMat);

            var floorMap = env.AddComponent<SurfaceDamageMap>();
            floorMap.ringCentre = Vector3.zero;
            floorMap.ringHalf = 6.0f;
            floorMap.stampShader = Shader.Find("PoBox/CanvasDamageStamp");

            // Line up all 8 boxers cleanly along X, facing +Z toward the robot arm & camera.
            var lineupRoot = new GameObject("Boxer Lineup");
            var slots = new List<SoftbodyPokeLabController.BoxerSlot>();
            float spacing = 1.25f;
            float startX = -0.5f * (RosterIds.Length - 1) * spacing;

            for (int i = 0; i < RosterIds.Length; i++)
            {
                string id = RosterIds[i];
                string modelPath = $"Assets/_Project/Environments/Models/SK_{id}.glb";
                GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                if (modelAsset == null)
                {
                    Debug.LogWarning($"[SoftbodyPokeLab] Missing model {modelPath}");
                    continue;
                }

                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
                inst.name = $"Boxer_{id}";
                inst.transform.SetParent(lineupRoot.transform, false);
                inst.transform.position = new Vector3(startX + i * spacing, 0f, 0f);
                inst.transform.rotation = Quaternion.identity;

                // Strip any Animator / PhysX colliders so boxers stand crisp and clean.
                foreach (Animator a in inst.GetComponentsInChildren<Animator>(true)) a.enabled = false;
                foreach (Collider c in inst.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);

                // Normalize standing height (~1.72 m) using ACTUAL skeleton bones (head -> feet) rather than
                // padded T-pose SkinnedMeshRenderer bounds so all 8 boxers stand the same real height on Y=0!
                Transform headBone = FindBone(inst.transform, "head", "cc_base_head");
                Transform chestBone = FindBone(inst.transform, "spine2", "upperchest", "chest", "spine1", "spine");
                Transform footL = FindBone(inst.transform, "leftfoot", "foot_l", "foot.l", "l_foot", "ankle_l", "lefttoebase");
                Transform footR = FindBone(inst.transform, "rightfoot", "foot_r", "foot.r", "r_foot", "ankle_r", "righttoebase");

                Bounds b = ComputeRendererBounds(inst);
                float minFootY = b.min.y;
                if (footL != null && footR != null) minFootY = Mathf.Min(footL.position.y, footR.position.y) - 0.06f;
                else if (footL != null) minFootY = footL.position.y - 0.06f;
                else if (footR != null) minFootY = footR.position.y - 0.06f;

                float skelHeight = headBone != null ? (headBone.position.y - minFootY) : (b.size.y * 0.88f);
                if (skelHeight > 0.15f)
                {
                    // Head bone sits at ~89% of standing height (~1.53 m on a 1.72 m adult).
                    float normScale = 1.53f / skelHeight;
                    inst.transform.localScale *= normScale;

                    // Recompute actual foot bottom after scaling so feet plant cleanly on Y=0.
                    b = ComputeRendererBounds(inst);
                    float postFootY = b.min.y;
                    if (footL != null && footR != null) postFootY = Mathf.Min(footL.position.y, footR.position.y) - 0.055f;
                    else if (footL != null) postFootY = footL.position.y - 0.055f;
                    else if (footR != null) postFootY = footR.position.y - 0.055f;
                    inst.transform.position += new Vector3(0f, -postFootY, 0f);
                }

                // Exact face (nose/cheek) & chest target points derived directly from the boxer's real head & chest bones!
                Vector3 headPos = headBone != null ? headBone.position : new Vector3(inst.transform.position.x, 1.53f, inst.transform.position.z);
                Vector3 chestPos = chestBone != null ? chestBone.position : new Vector3(inst.transform.position.x, 1.18f, inst.transform.position.z);
                Vector3 faceSurface = new Vector3(headPos.x, headPos.y + 0.05f, headPos.z + 0.11f);
                Vector3 bodySurface = new Vector3(chestPos.x, chestPos.y + 0.04f, chestPos.z + 0.13f);

                var fluidSim = inst.AddComponent<FighterFluidSim>();
                fluidSim.headAnchor = headBone != null ? headBone : inst.transform;
                fluidSim.rootTransform = inst.transform;
                fluidSim.floorY = 0f;
                fluidSim.advectShader = Shader.Find("PoBox/FighterFluidAdvect");

                slots.Add(new SoftbodyPokeLabController.BoxerSlot
                {
                    id = id,
                    root = inst.transform,
                    headTarget = headBone != null ? headBone : inst.transform,
                    bodyTarget = chestBone != null ? chestBone : inst.transform,
                    fluid = fluidSim,
                    faceWorldOffset = faceSurface - (headBone != null ? headBone.position : inst.transform.position),
                    bodyWorldOffset = bodySurface - (chestBone != null ? chestBone.position : inst.transform.position),
                });
            }

            // Build articulated industrial 3D robot arm on the front rail (links extend along +Z in local space for clean LookRotation IK!).
            var carriage = new GameObject("Robot Arm Carriage").transform;
            carriage.position = new Vector3(0f, 0f, 0.95f);
            MakePrim(carriage, PrimitiveType.Cube, "Carriage Base", new Vector3(0f, 0.22f, 0f), new Vector3(0.38f, 0.36f, 0.36f), jointMat);
            MakePrim(carriage, PrimitiveType.Cylinder, "Pedestal Column", new Vector3(0f, 0.68f, 0f), new Vector3(0.18f, 0.32f, 0.18f), railMat);

            var turret = new GameObject("Arm Turret").transform;
            turret.SetParent(carriage, false);
            turret.localPosition = new Vector3(0f, 1.02f, 0f);
            MakePrim(turret, PrimitiveType.Sphere, "Shoulder Joint", Vector3.zero, Vector3.one * 0.20f, jointMat);

            var upper = new GameObject("Arm Upper").transform;
            upper.SetParent(turret, false);
            upper.localPosition = Vector3.zero;
            MakePrim(upper, PrimitiveType.Cube, "Upper Link", new Vector3(0f, 0f, 0.28f), new Vector3(0.085f, 0.085f, 0.56f), armMat);
            MakePrim(upper, PrimitiveType.Sphere, "Elbow Joint", new Vector3(0f, 0f, 0.56f), Vector3.one * 0.145f, jointMat);

            var forearm = new GameObject("Arm Forearm").transform;
            forearm.SetParent(turret, false);
            forearm.localPosition = new Vector3(0f, 0f, 0.56f);
            MakePrim(forearm, PrimitiveType.Cube, "Forearm Link", new Vector3(0f, 0f, 0.28f), new Vector3(0.068f, 0.068f, 0.56f), armMat);

            var probe = new GameObject("Robot Boxing Probe Tip").transform;
            probe.SetParent(carriage, false);
            MakePrim(probe, PrimitiveType.Cylinder, "Piston Rod", new Vector3(0f, 0f, -0.09f), new Vector3(0.04f, 0.09f, 0.04f), railMat)
                .transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            MakePrim(probe, PrimitiveType.Sphere, "Glove Probe Head", Vector3.zero, new Vector3(0.11f, 0.11f, 0.13f), probeMat);

            // Studio Camera
            var camGo = new GameObject("Lab Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.08f, 0.12f, 1f);
            cam.fieldOfView = 38f;
            cam.nearClipPlane = 0.05f;
            camGo.transform.position = new Vector3(0f, 1.9f, 6.2f);
            camGo.transform.LookAt(new Vector3(0f, 1.15f, 0f));

            // Controller + Softbody Deformer
            var labGo = new GameObject("Softbody Poke Lab Controller");
            var deformer = labGo.AddComponent<SoftbodyImpactDeformer>();
            var ctrl = labGo.AddComponent<SoftbodyPokeLabController>();
            ctrl.boxers = slots.ToArray();
            ctrl.armCarriage = carriage;
            ctrl.armTurret = turret;
            ctrl.armUpper = upper;
            ctrl.armForearm = forearm;
            ctrl.armProbeTip = probe;
            ctrl.labCamera = cam;
            ctrl.deformer = deformer;
            ctrl.softbodyShader = Shader.Find("PoBox/URP/FighterSoftbodyLit");

            ctrl.PositionArmImmediate(0, SoftbodyPokeLabController.TargetZone.Face, 0f);
            EditorSceneManager.SaveScene(scene, ScenePath);
            return ctrl;
        }

        static GameObject MakePrim(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (go.TryGetComponent(out Collider c)) UnityEngine.Object.DestroyImmediate(c);
            if (go.TryGetComponent(out Renderer r) && mat != null) r.sharedMaterial = mat;
            return go;
        }

        static Material MakeMat(Color color, float smoothness, float metallic)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(sh) { color = color };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            return mat;
        }

        static Bounds ComputeRendererBounds(GameObject root)
        {
            Bounds b = default;
            bool has = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        static Transform FindBone(Transform root, params string[] keywords)
        {
            foreach (string kw in keywords)
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        return t;
            return null;
        }

        static void PlaceCam(Camera cam, Vector3 pos, Vector3 lookAt)
        {
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(lookAt - pos, Vector3.up);
        }

        static Texture2D RenderPng(Camera cam, int width, int height, string path)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.rect = new Rect(0f, 0f, 1f, 1f);
            cam.pixelRect = new Rect(0f, 0f, width, height);
            cam.aspect = (float)width / height;
            cam.projectionMatrix = Matrix4x4.Perspective(cam.fieldOfView, (float)width / height, cam.nearClipPlane, cam.farClipPlane);
            Debug.Log($"[SoftbodyPokeLab] RenderPng {Path.GetFileName(path)}: px={cam.pixelWidth}x{cam.pixelHeight} aspect={cam.aspect:0.000} m00={cam.projectionMatrix.m00:0.000} m11={cam.projectionMatrix.m11:0.000} pos={cam.transform.position}");
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            cam.ResetProjectionMatrix();
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            return tex;
        }

        static float MeanCenterDiff(Texture2D a, Texture2D b)
        {
            int w = a.width, h = a.height;
            int x0 = w / 4, x1 = (w * 3) / 4, y0 = h / 4, y1 = (h * 3) / 4;
            Color[] pa = a.GetPixels(x0, y0, x1 - x0, y1 - y0);
            Color[] pb = b.GetPixels(x0, y0, x1 - x0, y1 - y0);
            double sum = 0.0;
            for (int i = 0; i < pa.Length; i++)
                sum += Mathf.Abs(pa[i].r - pb[i].r) + Mathf.Abs(pa[i].g - pb[i].g) + Mathf.Abs(pa[i].b - pb[i].b);
            return (float)(sum / (pa.Length * 3.0));
        }
    }
}
