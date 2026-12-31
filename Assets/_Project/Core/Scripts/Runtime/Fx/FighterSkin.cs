using System;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// What a fighter looks like, as opposed to what it weighs: which renderers are which part of it, where
    /// its head, chest and pelvis are for the cameras, and the trails behind its gloves.
    ///
    /// It also feeds the overlay shader, per renderer through a property block. On the stand-in, whose body
    /// is one renderer a link, that is a dull bruise on a part that has been hit. On a trained fighter the
    /// overlay is drawn over the owner's own skinned mesh, and the bruises are marks at the very places the
    /// punches landed: each is remembered on the link it landed on, and its place in the world is handed to
    /// the shader every frame, so it moves with the body. Both get a wet highlight as the fighter tires (its
    /// stamina, or its muscles' reserve where it has one, whichever is lower), a flush round the face as
    /// its health goes, and the corner colour as a rim. The sheen is the overlay's, not the body material's
    /// smoothness: a property block on the body itself would take it out of the SRP batcher.
    ///
    /// The head of the owner's mesh moves too, though MuJoCo's head is a ball fixed on the trunk: a punch to it
    /// snaps it away from the glove on a spring and lets it come back, and a tired fighter's chin sinks. That is
    /// drawn only, on the neck bone the skin binder leaves to follow the chest; no number of the fight changes.
    /// It runs after the binder (order 200), so the chest it turns the neck from is this frame's.
    ///
    /// The skin also gets wetter over a bout (<c>_Wet</c>): a broad sheen that rises through every round and
    /// carries over into the next, plus a share of the fatigue, so a fighter in the last round shines even when
    /// fresh. The bad marks on the head swell (the shader reads the same marks; nothing more is sent).
    /// </summary>
    [DefaultExecutionOrder(210)]
    public class FighterSkin : MonoBehaviour
    {
        [Serializable]
        public class Part
        {
            public Transform bone;
            public Renderer[] renderers = new Renderer[0];
        }

        /// <summary>Order of the first three parts on every skin. The cameras rely on it.</summary>
        public const int Pelvis = 0, Torso = 1, Head = 2;

        [Tooltip("Same order as Fighter.parts: pelvis, torso, head, then the limbs.")]
        public Part[] parts = new Part[0];
        [Tooltip("Left glove, right glove.")]
        public TrailRenderer[] trails = new TrailRenderer[0];
        public Fighter fighter;
        public Color rimColor = Color.white;
        [Tooltip("From the head part's origin to the middle of the head. Zero when the part is already there.")]
        public Vector3 headOffset = new Vector3(0f, 0.12f, 0f);
        [Tooltip("Anything else that is this fighter to look at and is not a part: the skinned mesh.")]
        public Renderer[] extraRenderers = new Renderer[0];
        [Tooltip("The overlay drawn over the skinned mesh: bruises where punches landed, sweat, the corner's rim.")]
        public Renderer[] overlayRenderers = new Renderer[0];
        [Tooltip("Glove speed at which the trail starts, m/s.")]
        public float trailSpeed = 4.5f;
        [Header("Head (drawn only)")]
        [Tooltip("How fast a head shot turns the head, degrees a second per m/s of the punch. Body shots a third of it.")]
        public float snapPerSpeed = 70f;
        [Tooltip("The neck's spring: how often it swings back, a second, and how much each swing loses.")]
        public float snapHz = 2.6f, snapDamping = 0.35f;
        [Tooltip("The furthest the head turns, degrees.")]
        public float snapMax = 38f;
        [Tooltip("How far a spent or dazed fighter's chin sinks, degrees.")]
        public float tiredDroop = 14f;

        static readonly int BruiseId = Shader.PropertyToID("_Bruise");
        static readonly int SweatId = Shader.PropertyToID("_Sweat");
        static readonly int RimId = Shader.PropertyToID("_RimColor");
        static readonly int MarksId = Shader.PropertyToID("_BruiseMarks");
        static readonly int MarkCountId = Shader.PropertyToID("_BruiseCount");
        static readonly int FlushId = Shader.PropertyToID("_Flush");
        static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
        [Tooltip("The rim's strength as authored, and how much more of it a boxer on the ropes under pressure gets.")]
        public float rimIntensity = 0.55f, pressedRim = 1.4f;
        float _pressed;
        static readonly int WetId = Shader.PropertyToID("_Wet");
        [Header("Wet sheen (_Wet)")]
        [Tooltip("Sheen gained over each full round of a bout, 0..1. Round one ends at this, round two at twice it.")]
        [SerializeField] float wetPerRound = 0.25f;
        [Tooltip("Share of the fatigue (the same 0..1 as the beaded sweat) that adds to the sheen.")]
        [SerializeField] float wetFromFatigue = 0.5f;
        [Tooltip("Sheen before the first bell (the walk-on: oiled for the cameras).")]
        [SerializeField] float wetAtStart = 0.08f;
        static readonly int RippleId = Shader.PropertyToID("_Ripple");
        static readonly int RippleStrengthId = Shader.PropertyToID("_RippleStrength");
        static readonly int LoadId = Shader.PropertyToID("_Load");
        static readonly int LoadCountId = Shader.PropertyToID("_LoadCount");
        [Tooltip("A clean punch of this impulse, N s, sends a full-strength ripple over the skin.")]
        public float rippleImpulse = 12f;
        readonly Vector4[] _load = new Vector4[12];
        Vector3 _ripplePoint;
        float _rippleAt = -10f, _rippleStrength;

        MaterialPropertyBlock _block;
        BodyPart[] _source;
        bool _visible = true;
        readonly Vector4[] _marks = new Vector4[Fighter.MaxBruises];

        Transform _neck;
        Quaternion _neckRest;
        bool _neckSought;
        Vector3 _snap, _snapRate;           // the head's turn and its rate, as world rotation vectors (degrees)

        public bool Visible => _visible;
        public Transform NeckTransform => _neck;

        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
        static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
        static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        static readonly int IsGltfMrId = Shader.PropertyToID("_IsGltfMR");
        static readonly int OcclusionMapId = Shader.PropertyToID("_OcclusionMap");
        static readonly int OcclusionStrengthId = Shader.PropertyToID("_OcclusionStrength");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int CutoffId = Shader.PropertyToID("_Cutoff");

        void Awake()
        {
            if (Application.isPlaying && GetComponent<FaceExpressionController>() == null)
                gameObject.AddComponent<FaceExpressionController>();
            if (Application.isPlaying)
            {
                SoftbodyImpactDeformer.EnsureExists();
                UpgradeOpaqueMaterialsForSoftbody();
                if (GetComponent<FighterFluidSim>() == null)
                {
                    var fluid = gameObject.AddComponent<FighterFluidSim>();
                    fluid.fighter = fighter != null ? fighter : GetComponentInParent<Fighter>();
                    fluid.targetRenderers = extraRenderers;
                }
                if (GetComponent<BoxerHairRenderer>() == null)
                {
                    var hair = gameObject.AddComponent<BoxerHairRenderer>();
                    hair.fighter = fighter != null ? fighter : GetComponentInParent<Fighter>();
                    hair.skin = this;
                }
            }
        }

        /// <summary>
        /// Upgrades the fighter's opaque skinned body materials to <c>PoBox/URP/FighterSoftbodyLit</c> so punches
        /// visibly dent the actual 3D cheek, jaw, chest, ribs, and stomach mesh (and shadows) in real time.
        /// </summary>
        void UpgradeOpaqueMaterialsForSoftbody()
        {
            Shader softShader = Shader.Find("PoBox/URP/FighterSoftbodyLit");
            if (softShader == null || extraRenderers == null || extraRenderers.Length == 0) return;

            for (int r = 0; r < extraRenderers.Length; r++)
            {
                Renderer ren = extraRenderers[r];
                if (ren == null) continue;
                Material[] srcMats = ren.sharedMaterials;
                if (srcMats == null || srcMats.Length == 0) continue;

                bool changed = false;
                var dstMats = new Material[srcMats.Length];
                for (int m = 0; m < srcMats.Length; m++)
                {
                    Material src = srcMats[m];
                    if (src == null || src.shader == softShader || src.renderQueue >= 3000)
                    {
                        dstMats[m] = src;
                        continue;
                    }
                    dstMats[m] = CloneToSoftbodyMaterial(src, softShader);
                    changed = true;
                }
                if (changed) ren.sharedMaterials = dstMats;
            }
        }

        static Material CloneToSoftbodyMaterial(Material src, Shader softShader)
        {
            var dst = new Material(softShader) { name = src.name + " (Softbody)" };

            // Base color texture & factor (supports both glTFast PBR and URP Lit).
            Texture baseTex = GetTex(src, "baseColorTexture", "_BaseMap", "_MainTex");
            if (baseTex != null) dst.SetTexture(BaseMapId, baseTex);
            if (src.HasProperty("baseColorFactor")) dst.SetColor(BaseColorId, src.GetColor("baseColorFactor"));
            else if (src.HasProperty("_BaseColor")) dst.SetColor(BaseColorId, src.GetColor("_BaseColor"));
            else if (src.HasProperty("_Color")) dst.SetColor(BaseColorId, src.GetColor("_Color"));

            // Normal map
            Texture bump = GetTex(src, "normalTexture", "_BumpMap");
            if (bump != null) dst.SetTexture(BumpMapId, bump);
            if (src.HasProperty("normalTextureScale")) dst.SetFloat(BumpScaleId, src.GetFloat("normalTextureScale"));
            else if (src.HasProperty("_BumpScale")) dst.SetFloat(BumpScaleId, src.GetFloat("_BumpScale"));

            // Metallic & Roughness / Smoothness
            bool isGltf = src.HasProperty("metallicRoughnessTexture") || src.HasProperty("roughnessFactor");
            dst.SetFloat(IsGltfMrId, isGltf ? 1f : 0f);
            Texture mrTex = GetTex(src, "metallicRoughnessTexture", "_MetallicGlossMap");
            if (mrTex != null)
            {
                dst.SetTexture(MetallicGlossMapId, mrTex);
                if (src.HasProperty("metallicFactor")) dst.SetFloat(MetallicId, src.GetFloat("metallicFactor"));
                else if (src.HasProperty("_Metallic")) dst.SetFloat(MetallicId, src.GetFloat("_Metallic"));
            }
            else
            {
                float mf = src.HasProperty("metallicFactor") ? src.GetFloat("metallicFactor")
                         : (src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : 0f);
                dst.SetFloat(MetallicId, mf >= 0.95f ? 0f : mf);
            }
            if (src.HasProperty("roughnessFactor")) dst.SetFloat(SmoothnessId, 1f - Mathf.Clamp01(src.GetFloat("roughnessFactor")));
            else if (src.HasProperty("_Smoothness")) dst.SetFloat(SmoothnessId, src.GetFloat("_Smoothness"));
            else dst.SetFloat(SmoothnessId, 0.28f);

            // Occlusion & Emission
            Texture occ = GetTex(src, "occlusionTexture", "_OcclusionMap");
            if (occ != null) dst.SetTexture(OcclusionMapId, occ);
            if (src.HasProperty("occlusionTextureStrength")) dst.SetFloat(OcclusionStrengthId, src.GetFloat("occlusionTextureStrength"));
            else if (src.HasProperty("_OcclusionStrength")) dst.SetFloat(OcclusionStrengthId, src.GetFloat("_OcclusionStrength"));
            if (src.HasProperty("emissiveFactor")) dst.SetColor(EmissionColorId, src.GetColor("emissiveFactor"));
            else if (src.HasProperty("_EmissionColor")) dst.SetColor(EmissionColorId, src.GetColor("_EmissionColor"));

            // Alpha cutout if used
            if (src.HasProperty("alphaCutoff")) dst.SetFloat(CutoffId, src.GetFloat("alphaCutoff"));
            else if (src.HasProperty("_Cutoff") && src.IsKeywordEnabled("_ALPHATEST_ON")) dst.SetFloat(CutoffId, src.GetFloat("_Cutoff"));

            return dst;
        }

        static Texture GetTex(Material mat, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
                if (mat.HasProperty(names[i]))
                {
                    Texture t = mat.GetTexture(names[i]);
                    if (t != null) return t;
                }
            return null;
        }

        void OnEnable() => SimBus.Hit += OnHit;
        void OnDisable() => SimBus.Hit -= OnHit;

        void OnHit(HitEvent e)
        {
            if (e.victim != fighter || fighter == null) return;
            if (e.clean)
            {
                _ripplePoint = e.point;
                _rippleAt = Time.time;
                _rippleStrength = Mathf.Clamp(e.impulse / rippleImpulse, 0.3f, 1.5f);
            }
            // Away from the glove; a punch from below (an uppercut) tips the head back, away from the puncher.
            Vector3 away = Vector3.ProjectOnPlane(-e.normal, Vector3.up);
            if (away.sqrMagnitude < 0.09f && e.attacker != null) away = Vector3.ProjectOnPlane(HeadPoint - e.attacker.HeadPosition, Vector3.up);
            if (away.sqrMagnitude < 1e-6f) return;
            float share = e.zone == PartKind.Head ? 1f : e.clean ? 0.33f : 0.1f;
            _snapRate += Vector3.Cross(Vector3.up, away.normalized) * (snapPerSpeed * share * e.gloveSpeed);
        }

        /// <summary>The first bone of the mesh called neck (or, failing that, head): what the head is turned by.</summary>
        void FindNeck()
        {
            _neckSought = true;
            foreach (string word in new[] { "neck", "head" })
                foreach (Renderer r in extraRenderers)
                    if (r is SkinnedMeshRenderer smr && smr.rootBone != null)
                        foreach (Transform t in smr.rootBone.GetComponentsInChildren<Transform>(true))
                            if (t.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0 && t.parent != null)
                            {
                                _neck = t;
                                _neckRest = t.localRotation;
                                return;
                            }
        }

        void TurnHead(float dt)
        {
            if (!_neckSought) FindNeck();
            if (_neck == null) return;
            // A damped spring back to straight, in steps short enough to stay steady at a low frame rate.
            float w = 2f * Mathf.PI * snapHz;
            for (float left = dt; left > 0f; left -= 0.01f)
            {
                float h = Mathf.Min(0.01f, left);
                _snapRate += (-w * w * _snap - 2f * snapDamping * w * _snapRate) * h;
                _snap += _snapRate * h;
            }
            _snap = Vector3.ClampMagnitude(_snap, snapMax);

            float spent = 1f - fighter.Stamina;
            Mj.MjBoxer boxer = fighter.boxer;
            if (boxer != null && boxer.Bound && boxer.Config.fatigue_j > 0.0) spent = Mathf.Max(spent, 1f - (float)boxer.Reserve);
            float droop = tiredDroop * Mathf.Max(Mathf.InverseLerp(0.5f, 1f, spent), fighter.Daze01);
            Vector3 forward = boxer != null && boxer.Bound ? boxer.Forward : transform.forward;
            Vector3 turn = _snap + Vector3.Cross(Vector3.up, forward) * droop;

            _neck.localRotation = _neckRest;
            if (turn.sqrMagnitude > 1e-4f) _neck.rotation = Quaternion.AngleAxis(turn.magnitude, turn.normalized) * _neck.rotation;
        }
        public Vector3 HeadPoint => parts.Length > Head && parts[Head].bone != null ? parts[Head].bone.TransformPoint(headOffset) : transform.position;
        public Vector3 ChestPoint => parts.Length > Torso && parts[Torso].bone != null ? parts[Torso].bone.TransformPoint(0f, 0.25f, 0f) : transform.position;
        public Vector3 PelvisPoint => parts.Length > Pelvis && parts[Pelvis].bone != null ? parts[Pelvis].bone.position : transform.position;

        public void SetVisible(bool visible)
        {
            _visible = visible;
            foreach (Part p in parts)
                foreach (Renderer r in p.renderers)
                    if (r != null) r.enabled = visible;
            foreach (Renderer r in extraRenderers)
                if (r != null) r.enabled = visible;
            foreach (Renderer r in overlayRenderers)
                if (r != null) r.enabled = visible;
            foreach (TrailRenderer t in trails)
            {
                if (t == null) continue;
                t.Clear();
                t.emitting = false;
                t.enabled = visible;
            }
        }

        // Made on first use: Unity forbids creating a global keyword in a MonoBehaviour's static initialiser.
        static UnityEngine.Rendering.GlobalKeyword _skinHq;
        static bool _skinHqMade;
        static int _qualitySeen = -1;

        /// <summary>The High tier lights the skin as skin (FighterOverlay's _POBOX_SKIN_HQ); the others keep the plain overlay.</summary>
        static void SkinQuality()
        {
            int level = QualitySettings.GetQualityLevel();
            if (level == _qualitySeen) return;
            _qualitySeen = level;
            string[] names = QualitySettings.names;
            if (!_skinHqMade) { _skinHq = UnityEngine.Rendering.GlobalKeyword.Create("_POBOX_SKIN_HQ"); _skinHqMade = true; }
            Shader.SetKeyword(_skinHq, level >= 0 && level < names.Length && names[level] == "High");
        }

        /// <summary>The round's wet sheen, 0..1: rounds fought (and how far into this one) plus a share of the fatigue.</summary>
        float Wet(float fatigue)
        {
            float rounds = 0f;
            Bout bout = Bout.Instance;
            if (bout != null)
            {
                float into = bout.Phase == BoutPhase.Fight || bout.Phase == BoutPhase.Count
                    ? 1f - Mathf.Clamp01(bout.RoundTimeLeft / Mathf.Max(1f, bout.roundSeconds)) : bout.Phase == BoutPhase.RoundBreak || bout.Phase == BoutPhase.Results ? 1f : 0f;
                rounds = bout.Phase == BoutPhase.WalkOn || (bout.Phase == BoutPhase.Intro && bout.Round == 1) ? 0f : bout.Round - 1 + into;
            }
            return Mathf.Clamp01(wetAtStart + rounds * wetPerRound + fatigue * wetFromFatigue);
        }

        void LateUpdate()
        {
            SkinQuality();
            if (fighter == null || !_visible) return;
            if (_block == null) _block = new MaterialPropertyBlock();
            if (Application.isPlaying) TurnHead(Time.deltaTime);

            // Matched by bone, not by position in the list: the skin may carry a part the fighter has
            // no link for (a trained body's head is on its torso link).
            if (_source == null || _source.Length != parts.Length)
            {
                _source = new BodyPart[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    foreach (BodyPart p in fighter.parts)
                        if (p != null && p.transform == parts[i].bone) { _source[i] = p; break; }
            }

            if (trails.Length >= 2)
            {
                if (trails[0] != null) trails[0].emitting = fighter.GloveSpeedL > trailSpeed;
                if (trails[1] != null) trails[1].emitting = fighter.GloveSpeedR > trailSpeed;
            }

            float sweat = 1f - fighter.Stamina;
            Mj.MjBoxer boxer = fighter.boxer;
            if (boxer != null && boxer.Config != null && boxer.Config.fatigue_j > 0.0) sweat = Mathf.Max(sweat, 1f - (float)boxer.Reserve);
            // The face: where it is, and how flushed (the health lost, the first half of it showing most).
            float wet = Wet(sweat);
            Vector3 head = HeadPoint;
            var flush = new Vector4(head.x, head.y, head.z, Mathf.Sqrt(Mathf.Clamp01(1f - fighter.Health / 100f)));
            for (int i = 0; i < parts.Length; i++)
            {
                Renderer[] rs = parts[i].renderers;
                if (rs.Length == 0) continue;
                _block.Clear();
                _block.SetFloat(BruiseId, _source[i] != null ? _source[i].bruise : 0f);
                _block.SetFloat(SweatId, sweat);
                _block.SetFloat(WetId, wet);
                _block.SetColor(RimId, rimColor);
                _block.SetVector(FlushId, flush);
                for (int r = 0; r < rs.Length; r++)
                    if (rs[r] != null) rs[r].SetPropertyBlock(_block);
            }

            if (overlayRenderers.Length == 0) return;
            // Where each mark is now: xyz in the world, w how bad it is, plus 1 on the head (where a bad one bleeds).
            // Unused slots are zeroed. The rigs have no head body (it is the torso's), so the head is by height.
            int count = Mathf.Min(fighter.bruises.Count, _marks.Length);
            float headFrom = fighter.HeadPosition.y - 0.12f;
            for (int i = 0; i < _marks.Length; i++)
            {
                if (i >= count || fighter.bruises[i].bone == null) { _marks[i] = Vector4.zero; continue; }
                Fighter.Bruise b = fighter.bruises[i];
                Vector3 w = b.bone.TransformPoint(b.local);
                _marks[i] = new Vector4(w.x, w.y, w.z, b.amount + (w.y > headFrom ? 1f : 0f));
            }
            _block.Clear();
            _block.SetFloat(BruiseId, 0f);
            _block.SetFloat(SweatId, sweat);
            _block.SetFloat(WetId, wet);
            _block.SetColor(RimId, rimColor);
            _block.SetVectorArray(MarksId, _marks);
            _block.SetFloat(MarkCountId, count);
            _block.SetVector(FlushId, flush);
            // On the ropes under pressure: the rim up, eased in and out over a third of a second.
            _pressed = Mathf.MoveTowards(_pressed, fighter.OnTheRopes ? 1f : 0f, Time.deltaTime * 3f);
            _block.SetFloat(RimIntensityId, rimIntensity * (1f + pressedRim * _pressed));
            // The ripple of the last clean punch, and how hard each joint is working (its link's origin is the joint).
            _block.SetVector(RippleId, new Vector4(_ripplePoint.x, _ripplePoint.y, _ripplePoint.z, Time.time - _rippleAt));
            _block.SetFloat(RippleStrengthId, _rippleStrength);
            int joints = 0;
            foreach (BodyPart p in fighter.parts)
            {
                if (p == null || joints == _load.Length) continue;
                Vector3 at = p.transform.position;
                _load[joints++] = new Vector4(at.x, at.y, at.z, p.stress);
            }
            for (int i = joints; i < _load.Length; i++) _load[i] = Vector4.zero;
            _block.SetVectorArray(LoadId, _load);
            _block.SetFloat(LoadCountId, joints);
            for (int r = 0; r < overlayRenderers.Length; r++)
                if (overlayRenderers[r] != null) overlayRenderers[r].SetPropertyBlock(_block);
        }
    }
}
