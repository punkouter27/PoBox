using System;
using UnityEngine;

namespace PoBox.Fx
{
    /// <summary>
    /// Editor-only interactive & automated verification lab where all 8 roster boxers stand lined up
    /// in a studio row and an articulated 3D robot arm on a front rail pokes each boxer in the FACE
    /// and BODY with varying force tiers (Light / Medium / Heavy) to visually verify real-time
    /// viscoelastic + viscoplastic soft-body denting on the actual struck opaque body meshes.
    /// </summary>
    public class SoftbodyPokeLabController : MonoBehaviour
    {
        public enum TargetZone { Face, Body }
        public enum ForceTier { Light = 0, Medium = 1, Heavy = 2 }

        [Serializable]
        public class BoxerSlot
        {
            public string id;
            public Transform root;
            public Transform headTarget;
            public Transform bodyTarget;
            public FighterFluidSim fluid;
            public Vector3 faceWorldOffset;
            public Vector3 bodyWorldOffset;
            public int softbodyMaterialCount;
        }

        [Header("Lineup & Robot Arm")]
        public BoxerSlot[] boxers = new BoxerSlot[0];
        public Transform armCarriage;
        public Transform armTurret;
        public Transform armUpper;
        public Transform armForearm;
        public Transform armProbeTip;
        public Camera labCamera;
        public SoftbodyImpactDeformer deformer;
        public Shader softbodyShader;

        [Header("Lab Tuning (Exaggerated Depth + Varying Force)")]
        public float[] faceDentMeters = { 0.020f, 0.038f, 0.054f };   // Light 20 mm, Medium 38 mm, Heavy 54 mm
        public float[] bodyDentMeters = { 0.026f, 0.046f, 0.064f };   // Light 26 mm, Medium 46 mm, Heavy 64 mm
        public float faceRadius = 0.115f;
        public float bodyRadius = 0.165f;
        public float plasticShare = 0.42f;
        public float plasticDecay = 0.85f;
        public float cycleDuration = 2.4f;
        public bool autoCycle = true;
        public bool lineupCameraView;

        public int CurrentBoxerIndex { get; private set; }
        public TargetZone CurrentZone { get; private set; } = TargetZone.Face;
        public ForceTier CurrentForce { get; private set; } = ForceTier.Heavy;
        public float CurrentDentMm { get; private set; }

        float _cycleTime;
        bool _impactFired;
        bool _manualPokeActive;
        Vector3 _camPosVel;
        GUIStyle _panelStyle, _titleStyle, _infoStyle, _btnStyle, _btnActiveStyle;

        static readonly int SoftCountId = Shader.PropertyToID("_PoBoxSoftCount");
        static readonly int SoftPosId = Shader.PropertyToID("_PoBoxSoftPos");
        static readonly int SoftDirId = Shader.PropertyToID("_PoBoxSoftDir");

        void Start()
        {
            if (deformer == null) deformer = SoftbodyImpactDeformer.EnsureExists();
            UpgradeAllBoxerMaterials();
            PositionArmImmediate(0, TargetZone.Face, 0f);
        }

        /// <summary>Upgrades every lined-up boxer's opaque SkinnedMeshRenderer materials to FighterSoftbodyLit.</summary>
        public int UpgradeAllBoxerMaterials()
        {
            Shader soft = softbodyShader != null ? softbodyShader : Shader.Find("PoBox/URP/FighterSoftbodyLit");
            if (soft == null || boxers == null) return 0;

            int totalUpgraded = 0;
            int baseMapId = Shader.PropertyToID("_BaseMap");
            int baseColorId = Shader.PropertyToID("_BaseColor");
            int bumpMapId = Shader.PropertyToID("_BumpMap");
            int bumpScaleId = Shader.PropertyToID("_BumpScale");
            int mrMapId = Shader.PropertyToID("_MetallicGlossMap");
            int metalId = Shader.PropertyToID("_Metallic");
            int smoothId = Shader.PropertyToID("_Smoothness");
            int isGltfId = Shader.PropertyToID("_IsGltfMR");
            int occMapId = Shader.PropertyToID("_OcclusionMap");
            int occStrId = Shader.PropertyToID("_OcclusionStrength");

            foreach (BoxerSlot slot in boxers)
            {
                if (slot == null || slot.root == null) continue;
                int count = 0;
                foreach (Renderer ren in slot.root.GetComponentsInChildren<Renderer>(true))
                {
                    if (ren == null) continue;
                    Material[] srcMats = ren.sharedMaterials;
                    if (srcMats == null || srcMats.Length == 0) continue;
                    bool changed = false;
                    var dstMats = new Material[srcMats.Length];
                    for (int m = 0; m < srcMats.Length; m++)
                    {
                        Material src = srcMats[m];
                        if (src == null || src.renderQueue >= 3000) { dstMats[m] = src; continue; }
                        if (src.shader == soft) { dstMats[m] = src; count++; continue; }

                        var dst = new Material(soft) { name = src.name + " (SoftbodyLab)" };
                        Texture bt = PickTex(src, "baseColorTexture", "_BaseMap", "_MainTex");
                        if (bt != null) dst.SetTexture(baseMapId, bt);
                        if (src.HasProperty("baseColorFactor")) dst.SetColor(baseColorId, src.GetColor("baseColorFactor"));
                        else if (src.HasProperty("_BaseColor")) dst.SetColor(baseColorId, src.GetColor("_BaseColor"));
                        else if (src.HasProperty("_Color")) dst.SetColor(baseColorId, src.GetColor("_Color"));
                        else dst.SetColor(baseColorId, Color.white);

                        Texture bm = PickTex(src, "normalTexture", "_BumpMap");
                        if (bm != null) dst.SetTexture(bumpMapId, bm);
                        if (src.HasProperty("normalTexture_scale")) dst.SetFloat(bumpScaleId, src.GetFloat("normalTexture_scale"));
                        else if (src.HasProperty("normalTextureScale")) dst.SetFloat(bumpScaleId, src.GetFloat("normalTextureScale"));
                        else if (src.HasProperty("_BumpScale")) dst.SetFloat(bumpScaleId, src.GetFloat("_BumpScale"));

                        bool isGltf = src.HasProperty("metallicRoughnessTexture") || src.HasProperty("roughnessFactor");
                        dst.SetFloat(isGltfId, isGltf ? 1f : 0f);
                        Texture mr = PickTex(src, "metallicRoughnessTexture", "_MetallicGlossMap");
                        if (mr != null)
                        {
                            dst.SetTexture(mrMapId, mr);
                            if (src.HasProperty("metallicFactor")) dst.SetFloat(metalId, src.GetFloat("metallicFactor"));
                            else if (src.HasProperty("_Metallic")) dst.SetFloat(metalId, src.GetFloat("_Metallic"));
                        }
                        else
                        {
                            // glTF omits metallicFactor (=1.0) on models with no MR map; boxers/cloth without an MR map are non-metallic!
                            float mf = src.HasProperty("metallicFactor") ? src.GetFloat("metallicFactor")
                                     : (src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : 0f);
                            dst.SetFloat(metalId, mf >= 0.95f ? 0f : mf);
                        }
                        if (src.HasProperty("roughnessFactor")) dst.SetFloat(smoothId, 1f - Mathf.Clamp01(src.GetFloat("roughnessFactor")));
                        else if (src.HasProperty("_Smoothness")) dst.SetFloat(smoothId, src.GetFloat("_Smoothness"));
                        else dst.SetFloat(smoothId, 0.28f);

                        Texture occ = PickTex(src, "occlusionTexture", "_OcclusionMap");
                        if (occ != null) dst.SetTexture(occMapId, occ);
                        if (src.HasProperty("occlusionTexture_strength")) dst.SetFloat(occStrId, src.GetFloat("occlusionTexture_strength"));
                        else if (src.HasProperty("occlusionTextureStrength")) dst.SetFloat(occStrId, src.GetFloat("occlusionTextureStrength"));
                        dstMats[m] = dst;
                        changed = true;
                        count++;
                    }
                    if (changed) ren.sharedMaterials = dstMats;
                }
                slot.softbodyMaterialCount = count;
                totalUpgraded += count;
            }
            return totalUpgraded;
        }

        static Texture PickTex(Material mat, params string[] props)
        {
            for (int i = 0; i < props.Length; i++)
                if (mat.HasProperty(props[i]))
                {
                    Texture t = mat.GetTexture(props[i]);
                    if (t != null) return t;
                }
            return null;
        }

        /// <summary>Returns the exact world-space target point on the boxer's front face or torso surface.</summary>
        public Vector3 GetTargetWorldPoint(int boxerIndex, TargetZone zone)
        {
            if (boxers == null || boxers.Length == 0) return Vector3.up;
            BoxerSlot s = boxers[Mathf.Clamp(boxerIndex, 0, boxers.Length - 1)];
            if (zone == TargetZone.Face)
                return s.headTarget != null ? s.headTarget.position + s.faceWorldOffset : s.root.position + new Vector3(0f, 1.56f, 0.11f);
            return s.bodyTarget != null ? s.bodyTarget.position + s.bodyWorldOffset : s.root.position + new Vector3(0f, 1.12f, 0.14f);
        }

        /// <summary>
        /// Explicitly poses the articulated robot arm for a given boxer, target zone, and thrust extension (0 = poised, 1 = deep contact).
        /// Also usable in EditMode headless proof capture.
        /// </summary>
        public void PositionArmImmediate(int boxerIndex, TargetZone zone, float thrust01)
        {
            if (boxers == null || boxers.Length == 0 || armCarriage == null) return;
            Vector3 target = GetTargetWorldPoint(boxerIndex, zone);

            // Rail runs along X in front of the lineup at z = +0.95 (boxers face +Z toward camera/arm).
            Vector3 railPos = new Vector3(target.x, 0f, 0.95f);
            armCarriage.position = railPos;

            // At thrust01=0 arm is poised 0.50m in front of the boxer's face/chest; at thrust01=1 the red glove
            // probe physically presses 2cm into the exact face/chest contact surface!
            float reachDist = Mathf.Lerp(0.50f, -0.02f, Mathf.Clamp01(thrust01));
            Vector3 tipGoal = target + new Vector3(0f, 0f, reachDist);

            if (armTurret != null)
            {
                // Exact analytical 2-link IK in world space (shoulder -> elbow -> wrist/probe) so the upper link,
                // forearm link, and red boxing glove probe are ALWAYS physically connected and smash the exact face/chest!
                Vector3 shoulder = armTurret.position;
                Vector3 wristGoal = tipGoal + new Vector3(0f, 0f, 0.06f); // glove probe extends 6cm forward of wrist
                Vector3 toWrist = wristGoal - shoulder;
                float l1 = 0.56f, l2 = 0.56f;
                float d = Mathf.Clamp(toWrist.magnitude, 0.14f, l1 + l2 - 0.01f);
                Vector3 dir = toWrist.sqrMagnitude > 1e-6f ? toWrist.normalized : Vector3.back;

                // Bend elbow cleanly UPWARD (+Y in the arm's YZ plane) like an industrial robotic punching arm.
                Vector3 planeRight = Vector3.right;
                Vector3 bendUp = Vector3.Cross(planeRight, dir).normalized;
                if (bendUp.y < 0f) bendUp = -bendUp;

                float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
                float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
                Vector3 elbow = shoulder + dir * (l1 * cosA) + bendUp * (l1 * sinA);

                if (armUpper != null)
                {
                    armUpper.position = shoulder;
                    armUpper.rotation = Quaternion.LookRotation(elbow - shoulder, Vector3.up);
                }
                if (armForearm != null)
                {
                    armForearm.position = elbow;
                    armForearm.rotation = Quaternion.LookRotation(wristGoal - elbow, Vector3.up);
                }
                if (armProbeTip != null)
                {
                    armProbeTip.position = tipGoal;
                    armProbeTip.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                }
            }
        }

        /// <summary>Applies a direct soft-body dent at the boxer's face or body for live or EditMode verification.</summary>
        public float TriggerPoke(int boxerIndex, TargetZone zone, ForceTier tier, float elapsedOverride = -1f)
        {
            if (boxers == null || boxers.Length == 0) return 0f;
            int idx = Mathf.Clamp(boxerIndex, 0, boxers.Length - 1);
            BoxerSlot slot = boxers[idx];
            Vector3 worldPt = GetTargetWorldPoint(idx, zone);
            // Boxers face +Z, so inward punch direction from the front robot arm is -Z.
            Vector3 inwardDir = Vector3.back;
            int t = Mathf.Clamp((int)tier, 0, 2);
            float peakDepth = zone == TargetZone.Face ? faceDentMeters[t] : bodyDentMeters[t];
            float radius = zone == TargetZone.Face ? faceRadius : bodyRadius;
            Transform anchor = zone == TargetZone.Face ? (slot.headTarget != null ? slot.headTarget : slot.root)
                                                       : (slot.bodyTarget != null ? slot.bodyTarget : slot.root);

            if (elapsedOverride >= 0f)
            {
                // Deterministic shader push for EditMode proof captures.
                float depth = SoftbodyImpactDeformer.EvaluateDent(peakDepth, elapsedOverride, 13f, 8.5f, plasticShare, plasticDecay);
                var posArr = new Vector4[SoftbodyImpactDeformer.MaxWaves];
                var dirArr = new Vector4[SoftbodyImpactDeformer.MaxWaves];
                posArr[0] = new Vector4(worldPt.x, worldPt.y, worldPt.z, radius);
                dirArr[0] = new Vector4(inwardDir.x, inwardDir.y, inwardDir.z, depth);
                Shader.SetGlobalFloat(SoftCountId, depth > 1e-4f ? 1f : 0f);
                Shader.SetGlobalVectorArray(SoftPosId, posArr);
                Shader.SetGlobalVectorArray(SoftDirId, dirArr);
                CurrentDentMm = depth * 1000f;
                return CurrentDentMm;
            }

            if (deformer == null) deformer = SoftbodyImpactDeformer.EnsureExists();
            deformer.RegisterDent(anchor, worldPt, inwardDir, radius, peakDepth, plasticShare, plasticDecay, 13f, 8.5f, 2.2f);
            CurrentDentMm = peakDepth * 1000f;
            // Heavy / Medium face pokes trigger anatomical nose/brow/mouth bleeding + sweat spray + floor splatters!
            if (zone == TargetZone.Face && slot.fluid != null && tier >= ForceTier.Medium)
            {
                float force01 = tier == ForceTier.Heavy ? 1.0f : 0.6f;
                slot.fluid.TriggerLabHeadCut(worldPt, inwardDir, force01);
            }
            return CurrentDentMm;
        }

        public static void ClearShaderDents()
        {
            Shader.SetGlobalFloat(SoftCountId, 0f);
        }

        void Update()
        {
            if (boxers == null || boxers.Length == 0) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Menu");
                return;
            }
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                CurrentBoxerIndex = (CurrentBoxerIndex + 1) % boxers.Length;
                _cycleTime = 0f; _impactFired = false;
            }
            else if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            {
                CurrentBoxerIndex = (CurrentBoxerIndex + boxers.Length - 1) % boxers.Length;
                _cycleTime = 0f; _impactFired = false;
            }
            if (Input.GetKeyDown(KeyCode.F)) { CurrentZone = CurrentZone == TargetZone.Face ? TargetZone.Body : TargetZone.Face; _cycleTime = 0f; _impactFired = false; }
            if (Input.GetKeyDown(KeyCode.Alpha1)) { CurrentForce = ForceTier.Light; _cycleTime = 0f; _impactFired = false; }
            if (Input.GetKeyDown(KeyCode.Alpha2)) { CurrentForce = ForceTier.Medium; _cycleTime = 0f; _impactFired = false; }
            if (Input.GetKeyDown(KeyCode.Alpha3)) { CurrentForce = ForceTier.Heavy; _cycleTime = 0f; _impactFired = false; }
            if (Input.GetKeyDown(KeyCode.C)) lineupCameraView = !lineupCameraView;
            if (Input.GetKeyDown(KeyCode.Space)) autoCycle = !autoCycle;
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.P)) FireManualPoke();

            if (autoCycle || _manualPokeActive)
            {
                _cycleTime += Time.deltaTime;
                if (_cycleTime >= cycleDuration)
                {
                    _cycleTime = 0f;
                    _impactFired = false;
                    if (_manualPokeActive && !autoCycle)
                    {
                        _manualPokeActive = false;
                    }
                    else
                    {
                        // Advance Force: Light -> Medium -> Heavy, then Zone: Face -> Body, then next Boxer.
                        if (CurrentForce < ForceTier.Heavy) CurrentForce++;
                        else
                        {
                            CurrentForce = ForceTier.Light;
                            if (CurrentZone == TargetZone.Face) CurrentZone = TargetZone.Body;
                            else
                            {
                                CurrentZone = TargetZone.Face;
                                CurrentBoxerIndex = (CurrentBoxerIndex + 1) % boxers.Length;
                            }
                        }
                    }
                }
            }

            float u = Mathf.Clamp01(_cycleTime / Mathf.Max(0.2f, cycleDuration));
            float thrust;
            if (u < 0.22f) thrust = Mathf.SmoothStep(0f, 1f, u / 0.22f);
            else if (u < 0.42f) thrust = 1f;
            else if (u < 0.65f) thrust = Mathf.SmoothStep(1f, 0f, (u - 0.42f) / 0.23f);
            else thrust = 0f;

            if (!_impactFired && u >= 0.20f)
            {
                _impactFired = true;
                TriggerPoke(CurrentBoxerIndex, CurrentZone, CurrentForce);
            }

            PositionArmImmediate(CurrentBoxerIndex, CurrentZone, thrust);
            UpdateCamera();
        }

        void UpdateCamera()
        {
            if (labCamera == null || boxers == null || boxers.Length == 0) return;
            Vector3 desiredPos, lookAt;
            if (lineupCameraView)
            {
                float midX = 0.5f * (boxers[0].root.position.x + boxers[boxers.Length - 1].root.position.x);
                desiredPos = new Vector3(midX, 2.0f, 6.8f);
                lookAt = new Vector3(midX, 1.15f, 0.2f);
            }
            else
            {
                Vector3 tgt = GetTargetWorldPoint(CurrentBoxerIndex, CurrentZone);
                // 3/4 side-front close-up so both the robot probe tip and the concave crater shadow are unmistakable.
                desiredPos = tgt + new Vector3(0.95f, 0.14f, 1.15f);
                lookAt = tgt + new Vector3(0f, -0.02f, 0.05f);
            }
            labCamera.transform.position = Vector3.SmoothDamp(labCamera.transform.position, desiredPos, ref _camPosVel, 0.22f);
            labCamera.transform.rotation = Quaternion.LookRotation(lookAt - labCamera.transform.position, Vector3.up);
        }

        void FireManualPoke()
        {
            _cycleTime = 0f;
            _impactFired = false;
            _manualPokeActive = true;
        }

        void EnsureGuiStyles()
        {
            if (_panelStyle != null) return;
            Texture2D bg = MakeSolidTex(new Color(0.06f, 0.08f, 0.13f, 0.86f));
            Texture2D btnBg = MakeSolidTex(new Color(0.16f, 0.20f, 0.30f, 0.94f));
            Texture2D btnActiveBg = MakeSolidTex(new Color(0.86f, 0.28f, 0.18f, 0.96f));
            _panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
            _titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
            _infoStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, normal = { textColor = new Color(0.84f, 0.89f, 0.96f) } };
            _btnStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold, normal = { background = btnBg, textColor = Color.white }, hover = { background = btnActiveBg, textColor = Color.white } };
            _btnActiveStyle = new GUIStyle(_btnStyle) { normal = { background = btnActiveBg, textColor = Color.white } };
        }

        static Texture2D MakeSolidTex(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        void OnGUI()
        {
            if (boxers == null || boxers.Length == 0) return;
            EnsureGuiStyles();
            BoxerSlot s = boxers[CurrentBoxerIndex];
            FighterFluidSim fl = s.fluid != null ? s.fluid : (s.root != null ? s.root.GetComponent<FighterFluidSim>() : null);
            float pw = Mathf.Min(640f, Screen.width - 28f);
            GUI.Box(new Rect(14, 14, pw, 238), "", _panelStyle);

            GUI.Label(new Rect(26, 22, pw - 130f, 24), $"SOFTBODY & FLUID LAB  |  {s.id.ToUpperInvariant()} ({CurrentBoxerIndex + 1}/{boxers.Length})", _titleStyle);
            if (GUI.Button(new Rect(14 + pw - 102f, 20, 90, 26), "MENU", _btnStyle))
                UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Menu");

            string fluidStats = fl != null
                ? $"SWEAT {Mathf.RoundToInt(fl.SweatLevel * 100f)}%  |  BLEEDS {fl.ActiveBleedCount}  |  DRIP {fl.MaxDripLength:0.00}m"
                : "FLUIDS READY";
            GUI.Label(new Rect(26, 48, pw - 24f, 22), $"{CurrentZone.ToString().ToUpperInvariant()}  |  {CurrentForce.ToString().ToUpperInvariant()} ({CurrentDentMm:0.0} mm)  |  {fluidStats}", _infoStyle);

            // Row 1: Boxer selector + Camera toggle
            if (GUI.Button(new Rect(26, 76, 134, 30), "< PREV BOXER", _btnStyle)) { CurrentBoxerIndex = (CurrentBoxerIndex + boxers.Length - 1) % boxers.Length; FireManualPoke(); }
            if (GUI.Button(new Rect(166, 76, 134, 30), "NEXT BOXER >", _btnStyle)) { CurrentBoxerIndex = (CurrentBoxerIndex + 1) % boxers.Length; FireManualPoke(); }
            if (GUI.Button(new Rect(308, 76, 152, 30), lineupCameraView ? "VIEW: LINEUP" : "VIEW: CLOSE-UP", lineupCameraView ? _btnActiveStyle : _btnStyle)) lineupCameraView = !lineupCameraView;
            if (GUI.Button(new Rect(466, 76, 158, 30), autoCycle ? "AUTO: ON" : "AUTO: PAUSED", autoCycle ? _btnActiveStyle : _btnStyle)) autoCycle = !autoCycle;

            // Row 2: Target Zone + Force Tier + Manual Poke
            if (GUI.Button(new Rect(26, 114, 96, 30), "FACE", CurrentZone == TargetZone.Face ? _btnActiveStyle : _btnStyle)) { CurrentZone = TargetZone.Face; FireManualPoke(); }
            if (GUI.Button(new Rect(128, 114, 96, 30), "BODY", CurrentZone == TargetZone.Body ? _btnActiveStyle : _btnStyle)) { CurrentZone = TargetZone.Body; FireManualPoke(); }
            if (GUI.Button(new Rect(234, 114, 88, 30), "LIGHT", CurrentForce == ForceTier.Light ? _btnActiveStyle : _btnStyle)) { CurrentForce = ForceTier.Light; FireManualPoke(); }
            if (GUI.Button(new Rect(328, 114, 88, 30), "MED", CurrentForce == ForceTier.Medium ? _btnActiveStyle : _btnStyle)) { CurrentForce = ForceTier.Medium; FireManualPoke(); }
            if (GUI.Button(new Rect(422, 114, 92, 30), "HEAVY", CurrentForce == ForceTier.Heavy ? _btnActiveStyle : _btnStyle)) { CurrentForce = ForceTier.Heavy; FireManualPoke(); }
            if (GUI.Button(new Rect(520, 114, 104, 30), "POKE!", _btnActiveStyle)) FireManualPoke();

            // Row 3: Live Sweat & Blood Fluid Controls
            if (GUI.Button(new Rect(26, 152, 132, 28), "SWEAT +25%", _btnStyle) && fl != null)
                fl.labSweatOverride = Mathf.Clamp01((fl.labSweatOverride < 0f ? fl.SweatLevel : fl.labSweatOverride) + 0.25f);
            if (GUI.Button(new Rect(164, 152, 162, 28), "HEAD CUT (BLEED)", _btnActiveStyle) && fl != null)
                fl.TriggerLabHeadCut(GetTargetWorldPoint(CurrentBoxerIndex, TargetZone.Face), Vector3.back, 1.0f);
            if (GUI.Button(new Rect(332, 152, 174, 28), $"BLOOD: {FighterFluidSim.BloodLabel}", FighterFluidSim.BloodSetting > 0 ? _btnActiveStyle : _btnStyle))
                FighterFluidSim.BloodSetting = (FighterFluidSim.BloodSetting + 1) % 3;
            if (GUI.Button(new Rect(512, 152, 112, 28), "CLEAR", _btnStyle))
            {
                foreach (var b in boxers) b.fluid?.ClearAllFluids();
                SurfaceDamageMap.Instance?.Clear();
            }

            // Row 4: Quick boxer roster strip
            float bw = (pw - 24f - 7f * 4f) / boxers.Length;
            for (int i = 0; i < boxers.Length; i++)
            {
                string label = boxers[i].id.ToUpperInvariant();
                if (label == "GRANDMA") label = "G.MA";
                else if (label == "GRANDPA") label = "G.PA";
                if (GUI.Button(new Rect(26 + i * (bw + 4f), 188, bw, 26), label, i == CurrentBoxerIndex ? _btnActiveStyle : _btnStyle))
                {
                    CurrentBoxerIndex = i;
                    FireManualPoke();
                }
            }
            GUI.Label(new Rect(26, 220, pw - 24f, 20), "Keys: [A/D] Boxer  [F] Face/Body  [1/2/3] Force  [C] Camera  [Space] Auto  [P] Poke  [Esc] Menu", _infoStyle);
        }
    }
}
