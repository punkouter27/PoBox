using System;
using System.Collections.Generic;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// End-to-end 20-feature sweat & blood fluid dynamics simulator for PoBox fighters (zero PhysX, WebGL2 & Desktop/Mobile safe).
    /// Runs per-fighter 256x256 GPU ping-pong UV fluid advection (PoBox/FighterFluidAdvect), tracks 6 anatomical head bleed
    /// anchors (L/R eyebrow, L/R nostril, lip/mouth, cheek) that drip continuously down the entire body from face to feet,
    /// simulates ballistic gravity sweat & blood droplets that splatter onto SurfaceDamageMap (canvas/floor), handles
    /// head-snap sweat/blood sprays, contact transfer smearing, and footwork bloody footprints/smudges.
    /// </summary>
    [DefaultExecutionOrder(225)]
    public class FighterFluidSim : MonoBehaviour
    {
        public enum BleedZone
        {
            LeftBrow = 0,
            RightBrow = 1,
            LeftNostril = 2,
            RightNostril = 3,
            Mouth = 4,
            Cheek = 5,
        }

        public const int BleedZoneCount = 6;
        const int FluidRes = 256;
        const int MaxDroplets = 48;

        /// <summary>0 = Off, 1 = Realistic (default), 2 = Heavy. Persisted in PlayerPrefs "pobox.blood".</summary>
        public static int BloodSetting
        {
            get => _bloodSetting;
            set
            {
                _bloodSetting = Mathf.Clamp(value, 0, 2);
                PlayerPrefs.SetInt("pobox.blood", _bloodSetting);
            }
        }
        static int _bloodSetting = 1;

        public static float BloodScale => _bloodSetting == 0 ? 0f : (_bloodSetting == 2 ? 1.75f : 1.0f);
        public static string BloodLabel => _bloodSetting == 0 ? "OFF" : (_bloodSetting == 2 ? "HEAVY" : "REALISTIC");

        public static void LoadBloodSetting()
        {
            _bloodSetting = Mathf.Clamp(PlayerPrefs.GetInt("pobox.blood", 1), 0, 2);
        }

        struct BleedState
        {
            public bool active;
            public float severity;      // 0..1 cut intensity
            public float dripLength;    // metres flowed downward down face/chest/torso/legs (0..1.85m)
            public float coagAge;       // 0 = fresh arterial, 1 = dark venous
            public float width;         // stream width (m)
            public float swellRim;      // glossy swollen cut rim intensity
            public float nextDripAt;    // next ballistic drop detachment timer
            public Vector2 uvCenter;    // approximate UV injection point
        }

        struct BallisticDrop
        {
            public bool active;
            public bool isBlood;
            public Vector3 pos;
            public Vector3 vel;
            public float size;
            public float life;
        }

        [Header("Scene / Lab Configuration")]
        public Fighter fighter;
        public Transform headAnchor;
        public Transform rootTransform;
        public Renderer[] targetRenderers = Array.Empty<Renderer>();
        public Shader advectShader;
        public float floorY = 0f;
        [Tooltip("Manual sweat override (used by SoftbodyPokeLab interactive controls; negative = automatic bout sweat).")]
        public float labSweatOverride = -1f;

        readonly BleedState[] _bleeds = new BleedState[BleedZoneCount];
        readonly Vector4[] _anchorBuf = new Vector4[BleedZoneCount];
        readonly Vector4[] _flowBuf = new Vector4[BleedZoneCount];
        readonly Vector4[] _uvInjectBuf = new Vector4[BleedZoneCount];
        readonly BallisticDrop[] _drops = new BallisticDrop[MaxDroplets];
        int _dropCursor;

        RenderTexture _fluidA, _fluidB;
        Material _advectMat;
        MaterialPropertyBlock _mpb;
        float _advectAccum;
        float _sweatLevel;
        float _nextSweatDrip;
        float _shoeBloodCharge;
        float _gloveBloodSmear;
        Vector4 _pendingSmearRect;
        Vector4 _pendingSmearDir;
        Vector3 _lastFootPos;
        bool _hasLastFoot;

        // Shared WebGL2-safe particle emitters for backlit sweat arcs, mouth blood spray, and soft teardrop drips.
        static ParticleSystem s_sweatEmitter;
        static ParticleSystem s_bloodEmitter;
        static Material s_dropMat;
        static Texture2D s_dropTex;

        static readonly int FluidMapId = Shader.PropertyToID("_FluidMap");
        static readonly int FluidParamsId = Shader.PropertyToID("_FluidParams");
        static readonly int FluidHeadPosId = Shader.PropertyToID("_FluidHeadPos");
        static readonly int FluidForwardId = Shader.PropertyToID("_FluidForward");
        static readonly int BleedAnchorsId = Shader.PropertyToID("_BleedAnchors");
        static readonly int BleedFlowsId = Shader.PropertyToID("_BleedFlows");
        static readonly int FluidStepId = Shader.PropertyToID("_FluidStep");
        static readonly int FluidPhysicsId = Shader.PropertyToID("_FluidPhysics");
        static readonly int BleedInjectId = Shader.PropertyToID("_BleedInject");
        static readonly int SmearRectId = Shader.PropertyToID("_SmearRect");
        static readonly int SmearDirId = Shader.PropertyToID("_SmearDir");

        // Exact anatomical head-local offsets (X = right/left, Y = up/down from head center, Z = forward along fighter facing).
        static readonly Vector3[] LocalOffsets =
        {
            new Vector3(-0.042f,  0.048f, 0.088f), // 0: Left Eyebrow
            new Vector3( 0.042f,  0.048f, 0.088f), // 1: Right Eyebrow
            new Vector3(-0.012f, -0.004f, 0.105f), // 2: Left Nostril
            new Vector3( 0.012f, -0.004f, 0.105f), // 3: Right Nostril
            new Vector3( 0.004f, -0.048f, 0.095f), // 4: Lower Lip / Mouth
            new Vector3( 0.056f,  0.005f, 0.080f), // 5: Cheekbone
        };

        static readonly Vector2[] DefaultUvCenters =
        {
            new Vector2(0.42f, 0.84f),
            new Vector2(0.58f, 0.84f),
            new Vector2(0.48f, 0.78f),
            new Vector2(0.52f, 0.78f),
            new Vector2(0.50f, 0.73f),
            new Vector2(0.62f, 0.79f),
        };

        public float SweatLevel => _sweatLevel;
        public int ActiveBleedCount
        {
            get
            {
                int c = 0;
                for (int i = 0; i < BleedZoneCount; i++) if (_bleeds[i].active) c++;
                return c;
            }
        }
        public bool IsBleeding => ActiveBleedCount > 0;
        public float MaxDripLength
        {
            get
            {
                float m = 0f;
                for (int i = 0; i < BleedZoneCount; i++) if (_bleeds[i].active && _bleeds[i].dripLength > m) m = _bleeds[i].dripLength;
                return m;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_sweatEmitter = null;
            s_bloodEmitter = null;
            s_dropMat = null;
            s_dropTex = null;
        }

        void Awake()
        {
            LoadBloodSetting();
            if (fighter == null) fighter = GetComponentInParent<Fighter>();
            if (rootTransform == null) rootTransform = transform;
            _mpb = new MaterialPropertyBlock();
            InitRenderTargets();
            ResolveTargets();
        }

        void OnDestroy()
        {
            if (_fluidA != null) { _fluidA.Release(); Destroy(_fluidA); _fluidA = null; }
            if (_fluidB != null) { _fluidB.Release(); Destroy(_fluidB); _fluidB = null; }
            if (_advectMat != null) { Destroy(_advectMat); _advectMat = null; }
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.FootStep += OnFootStep;
            SimBus.PhaseChanged += OnPhaseChanged;
            SimBus.Knockdown += OnKnockdown;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.FootStep -= OnFootStep;
            SimBus.PhaseChanged -= OnPhaseChanged;
            SimBus.Knockdown -= OnKnockdown;
        }

        void InitRenderTargets()
        {
            if (advectShader == null) advectShader = Shader.Find("PoBox/FighterFluidAdvect");
            if (advectShader != null && _advectMat == null)
                _advectMat = new Material(advectShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_fluidA == null) _fluidA = MakeFluidRT("PoBox_FluidA_" + name);
            if (_fluidB == null) _fluidB = MakeFluidRT("PoBox_FluidB_" + name);
            ClearRenderTargets();
        }

        static RenderTexture MakeFluidRT(string rtName)
        {
            var rt = new RenderTexture(FluidRes, FluidRes, 0, RenderTextureFormat.ARGB32)
            {
                name = rtName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
            };
            rt.Create();
            return rt;
        }

        void ClearRenderTargets()
        {
            if (_fluidA == null) return;
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = _fluidA;
            GL.Clear(false, true, Color.clear);
            if (_fluidB != null)
            {
                RenderTexture.active = _fluidB;
                GL.Clear(false, true, Color.clear);
            }
            RenderTexture.active = prev;
        }

        /// <summary>Discovers opaque skinned renderers & head anchor if not assigned explicitly.</summary>
        public void ResolveTargets()
        {
            if (targetRenderers == null || targetRenderers.Length == 0)
            {
                var skin = GetComponent<FighterSkin>();
                if (skin != null && skin.extraRenderers != null && skin.extraRenderers.Length > 0)
                    targetRenderers = skin.extraRenderers;
                else
                    targetRenderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            }
            if (headAnchor == null)
            {
                if (fighter != null && fighter.headAnchor != null) headAnchor = fighter.headAnchor;
                else if (fighter != null && fighter.head != null) headAnchor = fighter.head.transform;
                else headAnchor = FaceExpressionController.FindHead(rootTransform != null ? rootTransform : transform);
            }
        }

        public void ClearAllFluids()
        {
            for (int i = 0; i < BleedZoneCount; i++) _bleeds[i] = default;
            for (int i = 0; i < MaxDroplets; i++) _drops[i].active = false;
            _sweatLevel = labSweatOverride >= 0f ? Mathf.Clamp01(labSweatOverride) : 0f;
            _shoeBloodCharge = 0f;
            _gloveBloodSmear = 0f;
            _pendingSmearRect = Vector4.zero;
            ClearRenderTargets();
            PushShaderProperties();
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn || (to == BoutPhase.Intro && Bout.Instance != null && Bout.Instance.Round == 1))
                ClearAllFluids();
            else if (to == BoutPhase.RoundBreak)
            {
                // Between rounds: cuts partially clot/darken (cornerman wipe effect)
                for (int i = 0; i < BleedZoneCount; i++)
                {
                    if (!_bleeds[i].active) continue;
                    _bleeds[i].coagAge = Mathf.Clamp01(_bleeds[i].coagAge + 0.30f);
                    _bleeds[i].severity *= 0.78f;
                }
            }
        }

        void OnKnockdown(Fighter victim, HitEvent cause)
        {
            if (fighter == null || victim != fighter || BloodScale <= 0.001f) return;
            // Heavy knockdown triggers a nasal/mouth bleed if hurt
            if (fighter.Health < 55f)
            {
                OpenBleed(BleedZone.LeftNostril, 0.75f);
                OpenBleed(BleedZone.Mouth, 0.65f);
                EmitBloodSpray(GetAnchorWorld(BleedZone.Mouth), Vector3.down + GetFacing() * 0.4f, 0.85f, 8);
            }
        }

        void OnHit(HitEvent e)
        {
            if (fighter == null) return;

            // #16 Contact transfer: attacker hits a bleeding opponent -> crimson smear on attacker!
            if (e.attacker == fighter && e.victim != null && BloodScale > 0.001f)
            {
                var victimFluid = e.victim.GetComponentInChildren<FighterFluidSim>();
                if (victimFluid != null && victimFluid.IsBleeding)
                {
                    _gloveBloodSmear = Mathf.Clamp01(_gloveBloodSmear + 0.35f);
                    _pendingSmearRect = new Vector4(UnityEngine.Random.Range(0.25f, 0.75f), UnityEngine.Random.Range(0.35f, 0.65f), 0.09f, 0.65f);
                    _pendingSmearDir = new Vector4(e.velocity.x, e.velocity.y, 0f, 0f).normalized;
                }
                return;
            }

            if (e.victim != fighter || !e.clean) return;

            float strength = Mathf.Clamp01((e.impulse - 3.5f) / 14.0f);
            Vector3 velDir = e.velocity.sqrMagnitude > 0.1f ? e.velocity.normalized : -e.normal.normalized;

            // #5 Head-snap centrifugal sweat spray (scales with punch speed + live sweat wetness)
            if (e.zone == PartKind.Head && (_sweatLevel > 0.12f || e.gloveSpeed > 3.5f))
            {
                float sweatSpray = Mathf.Clamp01(0.35f + _sweatLevel * 0.9f) * Mathf.Clamp01(e.gloveSpeed / 7.5f);
                EmitSweatSpray(e.point, velDir, sweatSpray, Mathf.RoundToInt(Mathf.Lerp(6, 22, sweatSpray)));
            }

            // #7, #8, #9 Heavy clean haymakers (or repeated punishment to a battered head) split nose, eyebrows, mouth/lip, or cheek.
            // Light Round 1 jabs throw sweat mist without premature blood.
            bool headBattered = fighter.taken != null && fighter.taken.Length > Fighter.ZoneHead && fighter.taken[Fighter.ZoneHead] >= 25f;
            float cutImpulseThreshold = headBattered ? 6.2f : 8.5f;
            float cutSpeedThreshold = headBattered ? 5.0f : 5.8f;
            if (e.zone == PartKind.Head && BloodScale > 0.001f && (e.impulse >= cutImpulseThreshold || e.gloveSpeed >= cutSpeedThreshold))
            {
                BleedZone primary = PickClosestHeadZone(e.point);
                float cutBoost = Mathf.Lerp(0.45f, 1.0f, strength) * BloodScale;
                OpenBleed(primary, cutBoost);

                // Really heavy shots often split both nostrils or nose + lip simultaneously
                if (strength > 0.55f)
                {
                    BleedZone secondary = primary == BleedZone.LeftNostril ? BleedZone.RightNostril
                                        : primary == BleedZone.RightNostril ? BleedZone.LeftNostril
                                        : primary == BleedZone.Mouth ? BleedZone.LeftNostril
                                        : BleedZone.Mouth;
                    OpenBleed(secondary, cutBoost * 0.72f);
                }

                // #9 Directional mouth/cut crimson spray & mist following punch momentum!
                Vector3 sprayOrigin = GetAnchorWorld(primary);
                EmitBloodSpray(sprayOrigin, velDir, Mathf.Clamp01(0.5f + strength * 0.6f), Mathf.RoundToInt(Mathf.Lerp(6, 18, strength)));

                // #16 Smear existing wet blood across the struck cheek
                _pendingSmearRect = new Vector4(DefaultUvCenters[(int)primary].x, DefaultUvCenters[(int)primary].y, 0.11f, cutBoost);
                _pendingSmearDir = new Vector4(velDir.x, -0.4f, 0f, 0f).normalized;
            }
        }

        /// <summary>Public trigger used by SoftbodyPokeLab to demonstrate realistic cuts & sprays interactively.</summary>
        public void TriggerLabHeadCut(Vector3 impactWorld, Vector3 inwardDir, float force01, BleedZone? forcedZone = null)
        {
            if (BloodScale <= 0.001f) return;
            BleedZone z = forcedZone ?? PickClosestHeadZone(impactWorld);
            float sev = Mathf.Clamp01(0.55f + 0.55f * force01) * BloodScale;
            OpenBleed(z, sev);
            if (force01 >= 0.75f)
            {
                OpenBleed(BleedZone.LeftNostril, sev * 0.9f);
                OpenBleed(BleedZone.RightNostril, sev * 0.85f);
                OpenBleed(BleedZone.Mouth, sev * 0.8f);
                OpenBleed(BleedZone.LeftBrow, sev * 0.75f);
            }
            Vector3 origin = GetAnchorWorld(z);
            Vector3 dir = (GetFacing() * 0.55f + Vector3.up * 0.25f + Vector3.Cross(Vector3.up, inwardDir) * 0.35f).normalized;
            EmitBloodSpray(origin, dir, Mathf.Clamp01(0.6f + force01 * 0.5f), Mathf.RoundToInt(Mathf.Lerp(8, 22, force01)));
            if (_sweatLevel > 0.1f)
                EmitSweatSpray(origin, dir, _sweatLevel, Mathf.RoundToInt(Mathf.Lerp(6, 18, _sweatLevel)));
        }

        public void OpenBleed(BleedZone zone, float amount)
        {
            int idx = (int)zone;
            ref BleedState b = ref _bleeds[idx];
            bool wasActive = b.active;
            b.active = true;
            b.severity = Mathf.Clamp01(Mathf.Max(b.severity, amount) + (wasActive ? amount * 0.28f : 0f));
            // Fresh reopening resets coagulation back toward bright arterial red
            b.coagAge = wasActive ? b.coagAge * 0.25f : 0f;
            b.width = Mathf.Lerp(0.009f, 0.022f, b.severity);
            b.swellRim = Mathf.Clamp01(b.swellRim + 0.45f * amount);
            b.uvCenter = DefaultUvCenters[idx];
            if (!wasActive)
            {
                b.dripLength = 0.03f;
                b.nextDripAt = Time.time + UnityEngine.Random.Range(0.25f, 0.75f);
            }
        }

        void OnFootStep(Vector3 point, float speed)
        {
            if (fighter == null) return;
            // Filter steps belonging to this fighter (within 0.75m of pelvis XZ)
            Vector3 myPos = GetRootWorldPos();
            if (new Vector2(point.x - myPos.x, point.z - myPos.z).sqrMagnitude > 0.75f * 0.75f) return;

            Vector2 slipDir = Vector2.right;
            if (_hasLastFoot)
            {
                Vector2 delta = new Vector2(point.x - _lastFootPos.x, point.z - _lastFootPos.z);
                if (delta.sqrMagnitude > 1e-4f) slipDir = delta.normalized;
            }
            _lastFootPos = point;
            _hasLastFoot = true;

            SurfaceDamageMap map = SurfaceDamageMap.Instance;
            if (map == null) return;

            // #20 Sample fresh blood/sweat under foot -> smudge existing puddles + carry blood onto next 3-4 shoe tracks!
            float groundBlood = map.SampleFloorBlood(point);
            if (groundBlood > 0.08f)
            {
                _shoeBloodCharge = Mathf.Clamp01(Mathf.Max(_shoeBloodCharge, groundBlood * 1.15f));
                map.SplatDirectional(point, 0.14f, Vector4.zero, slipDir, 1.85f, smudge: 0.85f);
            }
            else if (_shoeBloodCharge > 0.06f && BloodScale > 0.001f)
            {
                // Stamp fading bloody shoe track on clean canvas!
                map.SplatDirectional(point, 0.095f, new Vector4(0f, 0.08f, _shoeBloodCharge * 0.55f * BloodScale, 0f), slipDir, 1.75f, smudge: 0.25f);
                _shoeBloodCharge *= 0.62f;
            }
        }

        BleedZone PickClosestHeadZone(Vector3 worldHit)
        {
            BleedZone best = BleedZone.LeftNostril;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < BleedZoneCount; i++)
            {
                float d2 = (GetAnchorWorld((BleedZone)i) - worldHit).sqrMagnitude;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = (BleedZone)i;
                }
            }
            return best;
        }

        Vector3 GetFacing()
        {
            if (fighter != null && fighter.boxer != null && fighter.boxer.Bound)
            {
                Vector3 f = fighter.boxer.Forward;
                if (f.sqrMagnitude > 0.01f) return f.normalized;
            }
            return rootTransform != null ? rootTransform.forward : transform.forward;
        }

        Vector3 GetHeadWorldCenter()
        {
            if (fighter != null) return fighter.HeadPosition;
            if (headAnchor != null) return headAnchor.position + Vector3.up * 0.08f;
            return (rootTransform != null ? rootTransform.position : transform.position) + Vector3.up * 1.54f;
        }

        Vector3 GetRootWorldPos()
        {
            if (fighter != null) return fighter.transform.position;
            return rootTransform != null ? rootTransform.position : transform.position;
        }

        public Vector3 GetAnchorWorld(BleedZone zone)
        {
            Vector3 hc = GetHeadWorldCenter();
            Vector3 fwd = GetFacing();
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            Vector3 off = LocalOffsets[(int)zone];
            return hc + right * off.x + Vector3.up * off.y + fwd * off.z;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;

            UpdateSweatProgression(dt);
            UpdateBleedCascades(dt);
            UpdateBallisticDroplets(dt);

            // Step GPU UV-space fluid advection at ~20 Hz (super fast on WebGL2)
            _advectAccum += dt;
            if (_advectAccum >= 0.05f)
            {
                StepUvFluidAdvection(_advectAccum);
                _advectAccum = 0f;
            }
        }

        void LateUpdate()
        {
            PushShaderProperties();
        }

        void UpdateSweatProgression(float dt)
        {
            if (labSweatOverride >= 0f)
            {
                _sweatLevel = Mathf.Clamp01(labSweatOverride);
            }
            else if (fighter != null)
            {
                float fatigue = 1f - fighter.Stamina;
                if (fighter.boxer != null && fighter.boxer.Bound && fighter.boxer.Config != null && fighter.boxer.Config.fatigue_j > 0.0)
                    fatigue = Mathf.Max(fatigue, 1f - (float)fighter.boxer.Reserve);

                float roundFactor = 0.08f;
                Bout bout = Bout.Instance;
                if (bout != null)
                {
                    float into = bout.Phase == BoutPhase.Fight || bout.Phase == BoutPhase.Count
                        ? 1f - Mathf.Clamp01(bout.RoundTimeLeft / Mathf.Max(1f, bout.roundSeconds))
                        : (bout.Phase == BoutPhase.RoundBreak || bout.Phase == BoutPhase.Results ? 1f : 0f);
                    roundFactor = 0.08f + (Mathf.Max(0, bout.Round - 1) + into) * 0.30f;
                }
                float target = Mathf.Clamp01(roundFactor + fatigue * 0.65f);
                // Sweat accumulates smoothly over the fight (never evaporates rapidly mid-round)
                _sweatLevel = Mathf.Max(_sweatLevel, Mathf.MoveTowards(_sweatLevel, target, dt * 0.14f));
            }
            else
            {
                // Gentle gradual sweat buildup in non-bout lab mode so original textures shine first and glisten progressively
                _sweatLevel = Mathf.Clamp01(_sweatLevel + dt * 0.014f);
            }

            // #6 Gravity-driven sweat drips detaching from chin/nose/elbows and falling to the floor as tiny clear droplets!
            if (_sweatLevel > 0.40f && Time.time >= _nextSweatDrip)
            {
                float interval = Mathf.Lerp(2.0f, 0.42f, Mathf.InverseLerp(0.40f, 1.0f, _sweatLevel));
                _nextSweatDrip = Time.time + interval * UnityEngine.Random.Range(0.75f, 1.35f);

                Vector3 dripOrigin = GetHeadWorldCenter() + GetFacing() * 0.09f + Vector3.down * 0.09f
                    + new Vector3(UnityEngine.Random.Range(-0.10f, 0.10f), UnityEngine.Random.Range(-0.16f, 0.01f), UnityEngine.Random.Range(-0.04f, 0.04f));
                SpawnBallisticDrop(dripOrigin, Vector3.down * 0.18f + UnityEngine.Random.insideUnitSphere * 0.06f, isBlood: false, size: UnityEngine.Random.Range(0.005f, 0.009f));
            }
        }

        void UpdateBleedCascades(float dt)
        {
            float scale = BloodScale;
            if (scale <= 0.001f) return;

            float headY = GetHeadWorldCenter().y;
            float maxFullBodyDrop = Mathf.Max(1.55f, headY - floorY + 0.08f);

            for (int i = 0; i < BleedZoneCount; i++)
            {
                ref BleedState b = ref _bleeds[i];
                if (!b.active) continue;

                // Gravity-driven rivulet elongation down face -> chin -> neck -> chest -> torso -> legs -> feet!
                // Viscous velocity slows gently as blood cools/coagulates, faster when cut is fresh & severe.
                float mobility = Mathf.Lerp(1.0f, 0.18f, b.coagAge) * (0.45f + 0.85f * b.severity);
                float flowSpeed = 0.26f * mobility * scale; // ~5-7 seconds to trickle from face all the way down the torso & legs!
                b.dripLength = Mathf.Min(maxFullBodyDrop, b.dripLength + flowSpeed * dt);

                // #10 Coagulation: fresh arterial red -> dark venous maroon over ~55 seconds
                b.coagAge = Mathf.Clamp01(b.coagAge + dt / 58f);

                // #18 Body-edge detachment: blood drips off chin, chest hem, and knees onto the floor!
                if (Time.time >= b.nextDripAt && b.severity > 0.15f && b.coagAge < 0.88f)
                {
                    float rate = Mathf.Lerp(1.4f, 0.22f, b.severity * (1f - b.coagAge * 0.6f));
                    b.nextDripAt = Time.time + rate * UnityEngine.Random.Range(0.65f, 1.35f);

                    Vector3 anc = GetAnchorWorld((BleedZone)i);
                    // Detach either from the chin/jaw overhang or from the current bottom tip of the body rivulet!
                    float detachY = Mathf.Max(floorY + 0.08f, anc.y - Mathf.Min(b.dripLength, UnityEngine.Random.Range(0.14f, Mathf.Max(0.16f, b.dripLength))));
                    Vector3 dropPos = new Vector3(
                        anc.x + UnityEngine.Random.Range(-0.045f, 0.045f),
                        detachY,
                        anc.z + UnityEngine.Random.Range(-0.045f, 0.045f));
                    Vector3 inheritVel = fighter != null ? fighter.HeadVelocity * 0.25f : Vector3.zero;
                    SpawnBallisticDrop(dropPos, inheritVel + Vector3.down * 0.22f, isBlood: true, size: UnityEngine.Random.Range(0.007f, 0.012f));
                }
            }
        }

        void SpawnBallisticDrop(Vector3 pos, Vector3 vel, bool isBlood, float size)
        {
            int idx = _dropCursor % MaxDroplets;
            _dropCursor++;
            _drops[idx] = new BallisticDrop
            {
                active = true,
                isBlood = isBlood,
                pos = pos,
                vel = vel,
                size = size,
                life = 2.5f,
            };

            // Emit matching soft translucent teardrop droplet in shared particle system (NEVER hard opaque rods!)
            EnsureEmitters();
            ParticleSystem ps = isBlood ? s_bloodEmitter : s_sweatEmitter;
            if (ps != null)
            {
                float fallH = Mathf.Max(0.05f, pos.y - floorY);
                float estLife = Mathf.Clamp(Mathf.Sqrt(2f * fallH / 9.81f) + 0.04f, 0.10f, 0.95f);
                var ep = new ParticleSystem.EmitParams
                {
                    position = pos,
                    velocity = vel,
                    startSize = size,
                    startLifetime = estLife,
                    startColor = isBlood
                        ? new Color32(142, 10, 14, 215)
                        : new Color32(225, 238, 250, 88),
                };
                ps.Emit(ep, 1);
            }
        }

        void EmitSweatSpray(Vector3 origin, Vector3 dir, float strength, int count)
        {
            EnsureEmitters();
            if (s_sweatEmitter == null) return;
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (dir + Vector3.up * 0.35f + UnityEngine.Random.insideUnitSphere * 0.55f).normalized
                          * Mathf.Lerp(1.4f, 4.2f, strength) * UnityEngine.Random.Range(0.55f, 1.15f);
                var ep = new ParticleSystem.EmitParams
                {
                    position = origin + UnityEngine.Random.insideUnitSphere * 0.025f,
                    velocity = v,
                    startSize = UnityEngine.Random.Range(0.006f, 0.013f),
                    startLifetime = UnityEngine.Random.Range(0.28f, 0.62f),
                    startColor = new Color32(230, 242, 255, 110),
                };
                s_sweatEmitter.Emit(ep, 1);
                if (i % 3 == 0) SpawnBallisticDrop(origin, v * 0.60f, isBlood: false, size: 0.007f);
            }
        }

        void EmitBloodSpray(Vector3 origin, Vector3 dir, float strength, int count)
        {
            EnsureEmitters();
            if (s_bloodEmitter == null) return;
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (dir + Vector3.up * 0.25f + UnityEngine.Random.insideUnitSphere * 0.45f).normalized
                          * Mathf.Lerp(1.2f, 3.8f, strength) * UnityEngine.Random.Range(0.5f, 1.15f);
                var ep = new ParticleSystem.EmitParams
                {
                    position = origin + UnityEngine.Random.insideUnitSphere * 0.02f,
                    velocity = v,
                    startSize = UnityEngine.Random.Range(0.007f, 0.015f),
                    startLifetime = UnityEngine.Random.Range(0.30f, 0.68f),
                    startColor = new Color32(150, 10, 14, 220),
                };
                s_bloodEmitter.Emit(ep, 1);
                if (i % 2 == 0) SpawnBallisticDrop(origin, v * 0.68f, isBlood: true, size: 0.009f);
            }
        }

        void UpdateBallisticDroplets(float dt)
        {
            SurfaceDamageMap map = SurfaceDamageMap.Instance;
            for (int i = 0; i < MaxDroplets; i++)
            {
                if (!_drops[i].active) continue;
                _drops[i].life -= dt;
                if (_drops[i].life <= 0f) { _drops[i].active = false; continue; }

                // Real gravity + quadratic air drag
                _drops[i].vel.y -= 9.81f * dt;
                _drops[i].vel *= Mathf.Exp(-0.45f * dt);
                _drops[i].pos += _drops[i].vel * dt;

                if (_drops[i].pos.y <= floorY + 0.01f)
                {
                    _drops[i].active = false;
                    if (map != null)
                    {
                        Vector2 horiz = new Vector2(_drops[i].vel.x, _drops[i].vel.z);
                        float hSpeed = horiz.magnitude;
                        float vSpeed = Mathf.Max(0.4f, Mathf.Abs(_drops[i].vel.y));
                        // #19 Impact angle determines splatter elongation: vertical drop -> round pool (1.0), shallow fast spray -> elongated streak (up to 3.8x)!
                        float elongation = Mathf.Clamp(1.0f + (hSpeed / vSpeed) * 1.45f, 1.0f, 3.8f);
                        Vector2 dirXZ = hSpeed > 0.05f ? horiz / hSpeed : Vector2.right;

                        if (_drops[i].isBlood && BloodScale > 0.001f)
                        {
                            float rad = UnityEngine.Random.Range(0.055f, 0.135f) * Mathf.Clamp(BloodScale, 0.8f, 1.4f);
                            map.SplatDirectional(_drops[i].pos, rad, new Vector4(0.18f, 0f, 0.75f * BloodScale, 0f), dirXZ, elongation, 0f);
                            CanvasMarks.Instance?.StampFluidDrop(_drops[i].pos, isBlood: true, sizeMeters: rad * 1.4f);
                        }
                        else if (!_drops[i].isBlood)
                        {
                            float rad = UnityEngine.Random.Range(0.065f, 0.14f);
                            map.SplatDirectional(_drops[i].pos, rad, new Vector4(0.42f, 0f, 0f, 0f), dirXZ, elongation, 0f);
                            CanvasMarks.Instance?.StampFluidDrop(_drops[i].pos, isBlood: false, sizeMeters: rad * 1.3f);
                        }
                    }
                    else
                    {
                        if (_drops[i].isBlood && BloodScale > 0.001f)
                            CanvasMarks.Instance?.StampFluidDrop(_drops[i].pos, isBlood: true, sizeMeters: 0.12f * BloodScale);
                        else if (!_drops[i].isBlood)
                            CanvasMarks.Instance?.StampFluidDrop(_drops[i].pos, isBlood: false, sizeMeters: 0.14f);
                    }
                }
            }
        }

        void StepUvFluidAdvection(float dt)
        {
            if (_advectMat == null || _fluidA == null || _fluidB == null) return;
            bool anyFluid = _sweatLevel > 0.02f || IsBleeding || _pendingSmearRect.w > 0.001f;
            if (!anyFluid) return;

            for (int i = 0; i < BleedZoneCount; i++)
            {
                if (_bleeds[i].active)
                    _uvInjectBuf[i] = new Vector4(_bleeds[i].uvCenter.x, _bleeds[i].uvCenter.y, 0.025f + 0.02f * _bleeds[i].severity, _bleeds[i].severity);
                else
                    _uvInjectBuf[i] = Vector4.zero;
            }

            _advectMat.SetVector(FluidStepId, new Vector4(dt, 0.055f, _sweatLevel * 0.12f, BloodScale));
            _advectMat.SetVector(FluidPhysicsId, new Vector4(1f / 58f, 0.35f, Time.time, 0.14f));
            _advectMat.SetVectorArray(BleedInjectId, _uvInjectBuf);
            _advectMat.SetVector(SmearRectId, _pendingSmearRect);
            _advectMat.SetVector(SmearDirId, _pendingSmearDir);
            _pendingSmearRect = Vector4.zero;

            Graphics.Blit(_fluidA, _fluidB, _advectMat);
            RenderTexture tmp = _fluidA;
            _fluidA = _fluidB;
            _fluidB = tmp;
        }

        void PushShaderProperties()
        {
            if (targetRenderers == null || targetRenderers.Length == 0) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            Vector3 headPos = GetHeadWorldCenter();
            Vector3 fwd = GetFacing();
            float footY = Mathf.Min(floorY, GetRootWorldPos().y);

            int activeCount = 0;
            for (int i = 0; i < BleedZoneCount; i++)
            {
                if (!_bleeds[i].active)
                {
                    _anchorBuf[i] = Vector4.zero;
                    _flowBuf[i] = Vector4.zero;
                    continue;
                }
                Vector3 wp = GetAnchorWorld((BleedZone)i);
                _anchorBuf[activeCount] = new Vector4(wp.x, wp.y, wp.z, _bleeds[i].severity);
                _flowBuf[activeCount] = new Vector4(_bleeds[i].dripLength, _bleeds[i].coagAge, _bleeds[i].width, _bleeds[i].swellRim);
                activeCount++;
            }

            _mpb.Clear();
            if (_fluidA != null) _mpb.SetTexture(FluidMapId, _fluidA);
            _mpb.SetVector(FluidParamsId, new Vector4(_sweatLevel, BloodScale, headPos.y, footY));
            _mpb.SetVector(FluidHeadPosId, new Vector4(headPos.x, headPos.y, headPos.z, activeCount));
            _mpb.SetVector(FluidForwardId, new Vector4(fwd.x, fwd.y, fwd.z, _gloveBloodSmear));
            _mpb.SetVectorArray(BleedAnchorsId, _anchorBuf);
            _mpb.SetVectorArray(BleedFlowsId, _flowBuf);

            for (int r = 0; r < targetRenderers.Length; r++)
            {
                Renderer ren = targetRenderers[r];
                if (ren != null) ren.SetPropertyBlock(_mpb);
            }
        }

        static Texture2D BuildDropletTexture()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "T_SoftDroplet_Runtime", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float ny = (y / (float)(S - 1)) * 2f - 1f; // -1 bottom, +1 top
                // Subtle teardrop pinch toward top (+ny) and rounded belly toward bottom (-ny)
                float pinch = Mathf.Lerp(1.0f, 0.48f, Mathf.Clamp01((ny + 0.1f) * 0.85f));
                for (int x = 0; x < S; x++)
                {
                    float nx = ((x / (float)(S - 1)) * 2f - 1f) / Mathf.Max(0.25f, pinch);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * (3f - 2f * a); // smooth radial falloff -> zero hard square edges!
                    // Crisp glossy specular dot near upper-left crown of the water/blood drop
                    float spec = Mathf.Exp(-((nx + 0.22f) * (nx + 0.22f) + (ny - 0.18f) * (ny - 0.18f)) * 18f);
                    byte rgb = (byte)Mathf.Clamp(Mathf.RoundToInt((0.84f + 0.16f * spec) * 255f), 0, 255);
                    byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    px[y * S + x] = new Color32(rgb, rgb, rgb, alpha);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static void EnsureEmitters()
        {
            if (s_sweatEmitter != null && s_bloodEmitter != null) return;
            var host = new GameObject("PoBox Fluid Droplet Emitters");
            if (s_dropTex == null) s_dropTex = BuildDropletTexture();
            if (s_dropMat == null)
            {
                // Sprites/Default guarantees clean SrcAlpha OneMinusSrcAlpha blending across WebGL2 & Desktop with zero opaque squares!
                Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (sh != null)
                {
                    s_dropMat = new Material(sh) { name = "M_FluidDrop_Runtime", mainTexture = s_dropTex };
                    if (s_dropMat.HasProperty("_BaseMap")) s_dropMat.SetTexture("_BaseMap", s_dropTex);
                    if (s_dropMat.HasProperty("_Surface")) s_dropMat.SetFloat("_Surface", 1f);
                    if (s_dropMat.HasProperty("_SrcBlend")) s_dropMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    if (s_dropMat.HasProperty("_DstBlend")) s_dropMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    if (s_dropMat.HasProperty("_ZWrite")) s_dropMat.SetFloat("_ZWrite", 0f);
                    s_dropMat.renderQueue = 3000;
                }
            }
            s_sweatEmitter = BuildEmitter(host.transform, "SweatDrops", 0.007f, 0.95f, new Color(0.88f, 0.94f, 1f, 0.36f));
            s_bloodEmitter = BuildEmitter(host.transform, "BloodDrops", 0.009f, 1.05f, new Color(0.58f, 0.03f, 0.04f, 0.86f));
        }

        static ParticleSystem BuildEmitter(Transform parent, string label, float size, float gravity, Color col)
        {
            var go = new GameObject(label);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.startLifetime = 0.55f;
            main.startSpeed = 0f;
            main.startSize = size;
            main.startColor = col;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 256;
            var em = ps.emission;
            em.enabled = false;
            var colLife = ps.colorOverLifetime;
            colLife.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.75f, 0.7f), new GradientAlphaKey(0f, 1f) });
            colLife.color = g;
            var ren = go.GetComponent<ParticleSystemRenderer>();
            if (ren != null)
            {
                // Soft spherical/teardrop billboards (NEVER long straight sticks!)
                ren.renderMode = ParticleSystemRenderMode.Billboard;
                ren.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ren.receiveShadows = false;
                if (s_dropMat != null) ren.sharedMaterial = s_dropMat;
            }
            return ps;
        }
    }
}
