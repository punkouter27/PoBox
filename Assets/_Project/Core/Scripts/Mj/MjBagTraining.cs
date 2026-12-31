using System;
using Mujoco;
using UnityEngine;

namespace PoBox.Mj
{
    /// <summary>
    /// Runs a solo heavy punching bag training session in the middle of the boxing ring (MuJoCo only, no PhysX).
    /// Supports any of the 8 boxers in either CPU mode (match policy) or 1P human control (108-observation
    /// WASD/punch/guard player policy), measuring live glove-to-bag impacts and keeping a steady side-on camera
    /// framing both the fighter and the swinging heavy bag.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public unsafe class MjBagTraining : MonoBehaviour
    {
        [Header("Cast")]
        [Tooltip("All 8 boxer prefabs in the scene (switched off until picked for 1P or CPU).")]
        public MjBoxer[] cpuBoxers = new MjBoxer[0];
        [Tooltip("Default fighter name when the scene is opened directly in the editor without the menu.")]
        public string defaultFighter = "matt";
        public bool defaultHuman = true;

        [Header("Ring & Physics")]
        public float physicsStep = 0.005f;
        public float startDistanceFromBag = 0.85f;
        public Vector2 ringCentre;
        public bool autoResetOnFall = true;

        [Header("Side Camera")]
        public Camera sideCamera;
        public float cameraDistance = 3.8f;
        public float cameraHeight = 1.85f;
        public float cameraLookHeight = 1.15f;

        /// <summary>Currently active boxer in the ring.</summary>
        public MjBoxer ActiveBoxer { get; private set; }
        public string ActiveFighterName { get; private set; } = "";
        public bool IsHuman { get; private set; }
        public bool Ready => ActiveBoxer != null && ActiveBoxer.Bound;

        /// <summary>Live punch telemetry against the hanging heavy bag.</summary>
        public int Hits { get; private set; }
        public int HeadHits { get; private set; }
        public int BodyHits { get; private set; }
        public float LastHitSpeed { get; private set; }
        public float PeakHitSpeed { get; private set; }
        public float SessionSeconds { get; private set; }
        public float HitsPerMinute => SessionSeconds > 1f ? Hits * 60f / SessionSeconds : 0f;

        /// <summary>Raised whenever a clean punch lands on the heavy bag: (hand 0=L 1=R, upperBag, closingSpeed m/s).</summary>
        public event Action<int, bool, float> BagHit;
        /// <summary>Detailed soft-body impact event: (hand, upperBag, speed m/s, worldImpactPos, inwardVelocityDir).</summary>
        public event Action<int, bool, float, Vector3, Vector3> BagImpactDetailed;
        /// <summary>MuJoCo bag capsule dimensions in metres for high-res soft-body mesh matching.</summary>
        public float BagRadius { get; private set; } = 0.19f;
        public float BagHalfLength { get; private set; } = 0.45f;

        /// <summary>Returns the live world-space position and radius of the active boxer's glove (0=left, 1=right).</summary>
        public bool TryGetGloveWorld(int hand, out Vector3 worldPos, out float radius)
        {
            worldPos = Vector3.zero;
            radius = 0.065f;
            if (!Ready || _m == null || _d == null || hand < 0 || hand > 1) return false;
            int gg = ActiveBoxer.GloveGeom(hand);
            if (gg < 0 || gg >= (int)_m->ngeom) return false;
            double* gp = _d->geom_xpos + 3 * gg;
            worldPos = new Vector3((float)gp[0], (float)gp[2], (float)gp[1]);
            radius = Mathf.Max(0.04f, (float)_m->geom_size[3 * gg]);
            return true;
        }

        [Header("Impact Audio & FX")]
        public bool impactFeedback = true;
        AudioSource _audio;
        AudioClip _thudClip;
        ParticleSystem _sparks;

        MujocoLib.mjModel_* _m;
        MujocoLib.mjData_* _d;
        int _sub, _decimation = 4;
        double _dt = 0.02;
        double _downFor, _upFor, _getUpElapsed;
        bool _gettingUp;
        int _bagJoint = -1, _bagQ = -1, _bagV = -1;
        readonly bool[] _armed = { true, true };
        readonly double[] _cool = new double[2];
        readonly double[] _prevClosing = new double[2];
        readonly double[,] _prevGlove = new double[2, 3];
        readonly double[] _prevBagHead = new double[3];
        readonly double[] _prevBagBody = new double[3];
        bool _hasPrev;

        /// <summary>Configured by PoBox.UI.TrainingBagView or scene setup before Awake to override the active fighter.</summary>
        public static string OverrideFighter;
        public static bool? OverrideHuman;

        void Awake()
        {
            string wanted = !string.IsNullOrEmpty(OverrideFighter) ? OverrideFighter : defaultFighter;
            bool human = OverrideHuman ?? defaultHuman;
            OverrideFighter = null;
            OverrideHuman = null;

            IsHuman = human;
            ActiveFighterName = wanted;

            // Activate exactly one of the 8 boxers before MuJoCo compiles the scene.
            MjBoxer chosen = null;
            foreach (MjBoxer b in cpuBoxers)
            {
                if (b == null) continue;
                if (string.Equals(b.name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = b;
                    break;
                }
            }
            if (chosen == null && cpuBoxers.Length > 0)
            {
                chosen = cpuBoxers[0];
                if (chosen != null) ActiveFighterName = chosen.name.ToLowerInvariant();
            }

            foreach (MjBoxer b in cpuBoxers)
                if (b != null) b.gameObject.SetActive(b == chosen);

            ActiveBoxer = chosen;
            if (ActiveBoxer != null) ActiveBoxer.HumanControlled = IsHuman;
            ApplyGymBackdrop();

            if (impactFeedback) SetupImpactFeedback();

            Time.fixedDeltaTime = physicsStep;
            var scene = MjScene.Instance;
            scene.postInitEvent += OnModel;
            scene.preUpdateEvent += BeforePhysics;
            scene.postUpdateEvent += AfterPhysics;
        }

        void ApplyGymBackdrop()
        {
            Camera cam = sideCamera != null ? sideCamera : Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.055f, 0.07f, 0.11f, 1f);
            }
            RenderSettings.ambientIntensity = Mathf.Min(RenderSettings.ambientIntensity, 0.75f);
        }

        void OnDestroy()
        {
            if (_thudClip != null) Destroy(_thudClip);
            if (!MjScene.InstanceExists) return;
            var scene = MjScene.Instance;
            scene.postInitEvent -= OnModel;
            scene.preUpdateEvent -= BeforePhysics;
            scene.postUpdateEvent -= AfterPhysics;
        }

        void OnModel(object sender, MjStepArgs a)
        {
            _m = a.model;
            _d = a.data;
            if (_m == null || ActiveBoxer == null) return;

            ActiveBoxer.ringCentre = ringCentre;
            ActiveBoxer.opponent = null;
            ActiveBoxer.Bind(_m, _d);

            // Human 1P runs the boxer's 108-input WASD player brain; CPU runs its match brain.
            ActiveBoxer.HumanControlled = IsHuman;
            if (IsHuman && ActiveBoxer.playerPolicy != null)
                ActiveBoxer.SetPolicy(ActiveBoxer.playerPolicy);
            else if (ActiveBoxer.matchPolicy != null)
                ActiveBoxer.SetPolicy(ActiveBoxer.matchPolicy);
            else if (ActiveBoxer.policy != null)
                ActiveBoxer.SetPolicy(ActiveBoxer.policy);

            _m->opt.timestep = 1.0 / ActiveBoxer.Config.physics_hz;
            _decimation = Math.Max(1, ActiveBoxer.Config.control_decimation);
            _dt = _m->opt.timestep * _decimation;

            _bagJoint = MujocoLib.mj_name2id(_m, (int)MujocoLib.mjtObj.mjOBJ_JOINT, "bag_swing");
            if (_bagJoint >= 0)
            {
                _bagQ = _m->jnt_qposadr[_bagJoint];
                _bagV = _m->jnt_dofadr[_bagJoint];
            }
            int bg = ActiveBoxer.BagGeom;
            if (bg >= 0 && bg < (int)_m->ngeom)
            {
                BagRadius = Mathf.Max(0.08f, (float)_m->geom_size[3 * bg]);
                BagHalfLength = Mathf.Max(0.15f, (float)_m->geom_size[3 * bg + 1]);
            }

            ResetSession();
        }

        void RestoreActivePolicy()
        {
            if (ActiveBoxer == null) return;
            ActiveBoxer.HumanControlled = IsHuman;
            if (IsHuman && ActiveBoxer.playerPolicy != null)
                ActiveBoxer.SetPolicy(ActiveBoxer.playerPolicy);
            else if (ActiveBoxer.matchPolicy != null)
                ActiveBoxer.SetPolicy(ActiveBoxer.matchPolicy);
            else if (ActiveBoxer.policy != null)
                ActiveBoxer.SetPolicy(ActiveBoxer.policy);
            ActiveBoxer.SetSpeedShare(1.0);
        }

        /// <summary>Resets boxer stance, stills the heavy bag in the center of the ring, and zeroes punch counters.</summary>
        public void ResetSession()
        {
            if (!Ready) return;
            Hits = HeadHits = BodyHits = 0;
            LastHitSpeed = PeakHitSpeed = SessionSeconds = 0f;
            _downFor = _upFor = _getUpElapsed = 0.0;
            _gettingUp = false;
            _sub = 0;
            _hasPrev = false;
            _armed[0] = _armed[1] = true;
            _cool[0] = _cool[1] = 0.0;
            _prevClosing[0] = _prevClosing[1] = 0.0;

            if (_bagJoint >= 0 && _bagQ >= 0 && _bagV >= 0)
            {
                _d->qpos[_bagQ] = 1.0;
                _d->qpos[_bagQ + 1] = 0.0;
                _d->qpos[_bagQ + 2] = 0.0;
                _d->qpos[_bagQ + 3] = 0.0;
                _d->qvel[_bagV] = _d->qvel[_bagV + 1] = _d->qvel[_bagV + 2] = 0.0;
            }

            RestoreActivePolicy();
            ActiveBoxer.Reserve = 1.0;
            ActiveBoxer.DriveScale = 1.0;
            ActiveBoxer.Limp = 0.0;
            ActiveBoxer.ClearPlayerCommand();
            ActiveBoxer.ResetToGuard(ringCentre.x - startDistanceFromBag, ringCentre.y, 0.0);
            ActiveBoxer.SetEpisodeAt(MjBoxer.Bag, 0, 0, 0, ringCentre.x, ringCentre.y);
            MjScene.Instance.SyncUnityToMjState();
        }

        void BeforePhysics(object sender, MjStepArgs a)
        {
            if (!Ready) return;
            if (_sub != 0)
            {
                ActiveBoxer.HoldTargets();
                return;
            }
            ActiveBoxer.Observe();
            ActiveBoxer.Infer();
            ActiveBoxer.Drive();
        }

        void AfterPhysics(object sender, MjStepArgs a)
        {
            if (!Ready) return;
            _sub = (_sub + 1) % _decimation;
            if (_sub != 0) return;

            SessionSeconds += (float)_dt;
            MeasureBagHits();

            if (autoResetOnFall)
            {
                if (_gettingUp)
                {
                    _getUpElapsed += _dt;
                    bool standing = ActiveBoxer.PelvisHeight > ActiveBoxer.Config.stand_height * 0.86 && ActiveBoxer.Upright > 0.84;
                    _upFor = standing ? _upFor + _dt : 0.0;
                    if (_upFor >= 1.2)
                    {
                        _gettingUp = false;
                        _downFor = _upFor = _getUpElapsed = 0.0;
                        RestoreActivePolicy();
                        ActiveBoxer.SetEpisodeAt(MjBoxer.Bag, 0, 0, 0, ringCentre.x, ringCentre.y);
                    }
                    else if (_getUpElapsed >= 8.5)
                    {
                        // Safety fallback only if physically unable to rise after 8.5 s.
                        _gettingUp = false;
                        _downFor = _upFor = _getUpElapsed = 0.0;
                        RestoreActivePolicy();
                        ActiveBoxer.ResetToGuard(ringCentre.x - startDistanceFromBag, ringCentre.y, 0.0);
                        ActiveBoxer.SetEpisodeAt(MjBoxer.Bag, 0, 0, 0, ringCentre.x, ringCentre.y);
                        MjScene.Instance.SyncUnityToMjState();
                        _hasPrev = false;
                    }
                }
                else
                {
                    bool fallen = ActiveBoxer.PelvisHeight < ActiveBoxer.Config.stand_height * 0.52 || ActiveBoxer.Upright < 0.35;
                    _downFor = fallen ? _downFor + _dt : 0.0;
                    if (_downFor >= 1.0 && ActiveBoxer.getUpPolicy != null)
                    {
                        _gettingUp = true;
                        _downFor = _upFor = _getUpElapsed = 0.0;
                        ActiveBoxer.ClearPlayerCommand();
                        ActiveBoxer.SetPolicy(ActiveBoxer.getUpPolicy);
                        ActiveBoxer.SetSpeedShare(ActiveBoxer.Config.getup_speed_share);
                        ActiveBoxer.SetEpisodeAt(MjBoxer.GetUp, 0, 0, 0, ringCentre.x, ringCentre.y);
                    }
                    else if (_downFor >= 2.0)
                    {
                        _downFor = 0.0;
                        ActiveBoxer.ResetToGuard(ringCentre.x - startDistanceFromBag, ringCentre.y, 0.0);
                        ActiveBoxer.SetEpisodeAt(MjBoxer.Bag, 0, 0, 0, ringCentre.x, ringCentre.y);
                        MjScene.Instance.SyncUnityToMjState();
                        _hasPrev = false;
                    }
                }
            }
        }

        void MeasureBagHits()
        {
            int bh = ActiveBoxer.BagHeadSite, bb = ActiveBoxer.BagBodySite, bg = ActiveBoxer.BagGeom;
            if (bh < 0 || bb < 0 || bg < 0) return;

            double* pHead = _d->site_xpos + 3 * bh;
            double* pBody = _d->site_xpos + 3 * bb;
            double bagRadius = _m->geom_size[3 * bg];

            if (!_hasPrev)
            {
                for (int k = 0; k < 3; k++)
                {
                    _prevBagHead[k] = pHead[k];
                    _prevBagBody[k] = pBody[k];
                }
                for (int h = 0; h < 2; h++)
                {
                    double* g = _d->geom_xpos + 3 * ActiveBoxer.GloveGeom(h);
                    for (int k = 0; k < 3; k++) _prevGlove[h, k] = g[k];
                }
                _hasPrev = true;
                return;
            }

            double invDt = 1.0 / Math.Max(1e-4, _dt);
            double vhx = (pHead[0] - _prevBagHead[0]) * invDt, vhy = (pHead[1] - _prevBagHead[1]) * invDt, vhz = (pHead[2] - _prevBagHead[2]) * invDt;
            double vbx = (pBody[0] - _prevBagBody[0]) * invDt, vby = (pBody[1] - _prevBagBody[1]) * invDt, vbz = (pBody[2] - _prevBagBody[2]) * invDt;

            for (int h = 0; h < 2; h++)
            {
                int gg = ActiveBoxer.GloveGeom(h);
                double* gp = _d->geom_xpos + 3 * gg;
                double gloveRadius = _m->geom_size[3 * gg];
                double vgx = (gp[0] - _prevGlove[h, 0]) * invDt;
                double vgy = (gp[1] - _prevGlove[h, 1]) * invDt;
                double vgz = (gp[2] - _prevGlove[h, 2]) * invDt;

                double dh = DistanceAndClosing(gp, pHead, vgx, vgy, vgz, vhx, vhy, vhz, out double ch);
                double db = DistanceAndClosing(gp, pBody, vgx, vgy, vgz, vbx, vby, vbz, out double cb);
                bool upper = dh <= db;
                double gap = (upper ? dh : db) - gloveRadius - bagRadius;
                double closing = upper ? ch : cb;
                double speed = Math.Min(9.0, Math.Max(0.0, Math.Max(closing, _prevClosing[h])));
                _prevClosing[h] = closing;
                _cool[h] = Math.Max(0.0, _cool[h] - _dt);

                if (gap < 0.04 && _armed[h] && speed > 1.2 && _cool[h] <= 0.0)
                {
                    _armed[h] = false;
                    _cool[h] = 0.25;
                    Hits++;
                    if (upper) HeadHits++; else BodyHits++;
                    LastHitSpeed = (float)speed;
                    if (LastHitSpeed > PeakHitSpeed) PeakHitSpeed = LastHitSpeed;
                    // MuJoCo (x, y, z) -> Unity (x, z, y)
                    Vector3 impactUnity = new Vector3((float)gp[0], (float)gp[2], (float)gp[1]);
                    double* pTarget = upper ? pHead : pBody;
                    Vector3 toBagUnity = new Vector3((float)(pTarget[0] - gp[0]), (float)(pTarget[2] - gp[2]), (float)(pTarget[1] - gp[1]));
                    Vector3 velUnity = new Vector3((float)vgx, (float)vgz, (float)vgy);
                    Vector3 inwardDir = velUnity.sqrMagnitude > 0.25f ? velUnity.normalized : (toBagUnity.sqrMagnitude > 1e-4f ? toBagUnity.normalized : Vector3.right);
                    EmitBagImpact(impactUnity, LastHitSpeed);
                    BagHit?.Invoke(h, upper, LastHitSpeed);
                    BagImpactDetailed?.Invoke(h, upper, LastHitSpeed, impactUnity, inwardDir);
                }
                else if (gap > 0.28)
                {
                    _armed[h] = true;
                }

                for (int k = 0; k < 3; k++) _prevGlove[h, k] = gp[k];
            }

            for (int k = 0; k < 3; k++)
            {
                _prevBagHead[k] = pHead[k];
                _prevBagBody[k] = pBody[k];
            }
        }

        static double DistanceAndClosing(double* g, double* t, double vgx, double vgy, double vgz, double vtx, double vty, double vtz, out double closing)
        {
            double dx = t[0] - g[0], dy = t[1] - g[1], dz = t[2] - g[2];
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double inv = d > 1e-4 ? 1.0 / d : 0.0;
            double nx = dx * inv, ny = dy * inv, nz = dz * inv;
            double rel = (vgx - vtx) * nx + (vgy - vty) * ny + (vgz - vtz) * nz;
            double own = vgx * nx + vgy * ny + vgz * nz;
            closing = Math.Min(rel, own);
            return d;
        }

        void SetupImpactFeedback()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            _thudClip = BuildLeatherThudClip();

            var fxGo = new GameObject("Bag Impact FX");
            fxGo.transform.SetParent(transform, false);
            _sparks = fxGo.AddComponent<ParticleSystem>();
            _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _sparks.main;
            main.playOnAwake = false;
            main.duration = 0.25f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 4.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.055f);
            main.startColor = new Color(1f, 0.86f, 0.45f, 0.95f);
            main.gravityModifier = 0.6f;
            main.maxParticles = 64;
            var emission = _sparks.emission;
            emission.enabled = false;
            var shape = _sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.06f;
            var r = _sparks.GetComponent<ParticleSystemRenderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (sh != null) r.sharedMaterial = new Material(sh);
            }
        }

        void EmitBagImpact(Vector3 worldPos, float speed)
        {
            if (!impactFeedback) return;
            float norm = Mathf.Clamp01((speed - 1.0f) / 6.5f);
            bool muted = PlayerPrefs.GetInt("pobox.muted", 0) == 1 || AudioListener.pause || AudioListener.volume <= 0.001f;
            if (!muted && _audio != null && _thudClip != null)
            {
                _audio.pitch = Mathf.Lerp(0.82f, 1.18f, norm);
                _audio.PlayOneShot(_thudClip, Mathf.Lerp(0.32f, 1.0f, norm));
            }
            if (_sparks != null)
            {
                _sparks.transform.position = worldPos;
                _sparks.Emit(Mathf.RoundToInt(Mathf.Lerp(6, 20, norm)));
            }
        }

        static AudioClip BuildLeatherThudClip()
        {
            const int sr = 22050;
            const int len = (int)(sr * 0.14f);
            float[] samples = new float[len];
            var rng = new System.Random(42);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                // Heavy bag leather thump: decaying low 68->38 Hz body resonance + short leather slap transient
                float freq = Mathf.Lerp(72f, 36f, Mathf.Min(1f, t / 0.09f));
                float body = Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t * 26f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.72f + noise * 0.28f;
                float slap = lp * Mathf.Exp(-t * 85f) * 0.65f;
                samples[i] = Mathf.Clamp((body * 0.85f + slap) * 0.9f, -1f, 1f);
            }
            var clip = AudioClip.Create("A_BagThud_Synth", len, 1, sr, false);
            clip.SetData(samples, 0);
            return clip;
        }

        void LateUpdate()
        {
            if (sideCamera == null || ActiveBoxer == null) return;
            // Steady side-on view showing both the boxer and the heavy bag in the middle of the ring.
            Vector3 bagPos = new Vector3(ringCentre.x, cameraLookHeight, ringCentre.y);
            Vector3 fighterPos = ActiveBoxer.Bound ? ActiveBoxer.CentreOfMass : ActiveBoxer.transform.position;
            Vector3 mid = Vector3.Lerp(bagPos, new Vector3(fighterPos.x, cameraLookHeight, fighterPos.z), 0.5f);
            float aspect = Mathf.Max(0.35f, sideCamera.aspect);
            float portraitScale = aspect < 1f ? Mathf.Clamp(0.95f / aspect, 1f, 2.0f) : 1f;
            float span = Mathf.Max(1.0f, Vector2.Distance(new Vector2(bagPos.x, bagPos.z), new Vector2(fighterPos.x, fighterPos.z)) + 0.6f);
            float dist = Mathf.Max(cameraDistance, span * 2.2f) * portraitScale;
            Vector3 wanted = new Vector3(mid.x, cameraHeight, mid.z - dist);
            sideCamera.transform.position = Vector3.Lerp(sideCamera.transform.position, wanted, Mathf.Clamp01(Time.unscaledDeltaTime * 6f));
            sideCamera.transform.LookAt(mid, Vector3.up);
        }
    }
}
