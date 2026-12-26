using System;
using System.Collections.Generic;
using UnityEngine;
using PoBox.Audio;
using PoBox.Sim;

namespace PoBox.Fx
{
    public enum FaceMood { Neutral, Happy, Sad, Angry, Hurt, Celebrate, Dazed, KnockedOut }

    [Serializable]
    public sealed class FaceMoodPreset
    {
        public string mood = "Neutral";
        public float smile;
        public float brow;
        public float eyeOpen = 1f;
        public float mouthOpen;
    }

    [Serializable]
    public sealed class FighterFaceScale
    {
        public string fighterId = "";
        public float amplitude = 1f;
    }

    [Serializable]
    public sealed class FaceExpressionPresetSet
    {
        public FaceMoodPreset[] moods = Array.Empty<FaceMoodPreset>();
        public FighterFaceScale[] fighterScales = Array.Empty<FighterFaceScale>();
    }

    /// <summary>
    /// Live facial expression controller driving real 3D ARKit/FACS blendshapes across all SkinnedMeshRenderers on a
    /// PoBox fighter (including FighterSkin extra/overlay renderers), falling back to a Head-mounted SDF overlay quad
    /// only when a rig has zero blendshapes (or when <see cref="forceOverlay"/> is enabled for comparison in
    /// FacialExpressionLab). Mood targets and per-fighter amplitude load from Resources/FaceExpressionPresets.json.
    /// Coordinates with <see cref="LipSync"/> (runs after LipSync at 100 and FighterSkin at 210) so speech mouth
    /// animation and facial expressions combine cleanly. Strictly zero PhysX.
    /// </summary>
    [DefaultExecutionOrder(220)]
    public class FaceExpressionController : MonoBehaviour
    {
        public static bool UsesPhysX => false;

        static FaceExpressionPresetSet s_presets;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_presets = null;

        public static FaceExpressionPresetSet Presets
        {
            get
            {
                if (s_presets == null) ReloadPresets();
                return s_presets;
            }
        }

        public static void ReloadPresets()
        {
            var asset = Resources.Load<TextAsset>("FaceExpressionPresets");
            if (asset != null && !string.IsNullOrWhiteSpace(asset.text))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<FaceExpressionPresetSet>(asset.text);
                    if (loaded != null && loaded.moods != null && loaded.moods.Length > 0)
                    {
                        loaded.fighterScales ??= Array.Empty<FighterFaceScale>();
                        s_presets = loaded;
                        return;
                    }
                }
                catch { /* fall back to defaults */ }
            }
            s_presets = BuildDefaultPresets();
        }

        public static FaceExpressionPresetSet BuildDefaultPresets() => new()
        {
            moods = new[]
            {
                new FaceMoodPreset { mood = nameof(FaceMood.Neutral),   smile =  0.00f, brow =  0.00f, eyeOpen = 1.00f, mouthOpen = 0.00f },
                new FaceMoodPreset { mood = nameof(FaceMood.Happy),     smile =  0.85f, brow =  0.30f, eyeOpen = 0.94f, mouthOpen = 0.28f },
                new FaceMoodPreset { mood = nameof(FaceMood.Sad),       smile = -0.95f, brow =  0.95f, eyeOpen = 0.62f, mouthOpen = 0.12f },
                new FaceMoodPreset { mood = nameof(FaceMood.Angry),     smile = -0.55f, brow = -1.00f, eyeOpen = 0.78f, mouthOpen = 0.38f },
                new FaceMoodPreset { mood = nameof(FaceMood.Hurt),      smile = -0.82f, brow =  0.80f, eyeOpen = 0.20f, mouthOpen = 0.85f },
                new FaceMoodPreset { mood = nameof(FaceMood.Celebrate), smile =  1.00f, brow =  0.65f, eyeOpen = 1.00f, mouthOpen = 0.72f },
                new FaceMoodPreset { mood = nameof(FaceMood.Dazed),     smile = -0.25f, brow =  0.45f, eyeOpen = 0.45f, mouthOpen = 0.35f },
                new FaceMoodPreset { mood = nameof(FaceMood.KnockedOut), smile = -0.30f, brow =  0.20f, eyeOpen = 0.00f, mouthOpen = 0.55f },
            },
            fighterScales = new[]
            {
                new FighterFaceScale { fighterId = "ALAN",    amplitude = 1.15f },
                new FighterFaceScale { fighterId = "BOB",     amplitude = 1.25f },
                new FighterFaceScale { fighterId = "GRANDMA", amplitude = 1.05f },
                new FighterFaceScale { fighterId = "GRANDPA", amplitude = 1.20f },
                new FighterFaceScale { fighterId = "KIM",     amplitude = 1.25f },
                new FighterFaceScale { fighterId = "MATT",    amplitude = 1.35f },
                new FighterFaceScale { fighterId = "NICK",    amplitude = 1.15f },
                new FighterFaceScale { fighterId = "RACHEL",  amplitude = 1.15f },
                new FighterFaceScale { fighterId = "MAYA",    amplitude = 1.20f },
            },
        };

        public static void DefaultTargetsFor(FaceMood mood, out float smile, out float brow, out float eye, out float mouth)
        {
            switch (mood)
            {
                case FaceMood.Happy:     smile = 0.85f; brow = 0.30f; eye = 0.94f; mouth = 0.28f; break;
                case FaceMood.Celebrate: smile = 1.00f; brow = 0.65f; eye = 1.00f; mouth = 0.72f; break;
                case FaceMood.Sad:       smile = -0.95f; brow = 0.95f; eye = 0.62f; mouth = 0.12f; break;
                case FaceMood.Angry:     smile = -0.55f; brow = -1.00f; eye = 0.78f; mouth = 0.38f; break;
                case FaceMood.Hurt:      smile = -0.82f; brow = 0.80f; eye = 0.20f; mouth = 0.85f; break;
                case FaceMood.Dazed:     smile = -0.25f; brow = 0.45f; eye = 0.45f; mouth = 0.35f; break;
                case FaceMood.KnockedOut: smile = -0.30f; brow = 0.20f; eye = 0.00f; mouth = 0.55f; break;
                default:                 smile = 0.00f; brow = 0.00f; eye = 1.00f; mouth = 0.00f; break;
            }
        }

        public static void GetTargetsFor(FaceMood mood, out float smile, out float brow, out float eye, out float mouth)
        {
            string name = mood.ToString();
            var list = Presets.moods;
            if (list != null)
            {
                for (int i = 0; i < list.Length; i++)
                {
                    var p = list[i];
                    if (p != null && string.Equals(p.mood, name, StringComparison.OrdinalIgnoreCase))
                    {
                        smile = p.smile;
                        brow = p.brow;
                        eye = p.eyeOpen;
                        mouth = p.mouthOpen;
                        return;
                    }
                }
            }
            DefaultTargetsFor(mood, out smile, out brow, out eye, out mouth);
        }

        public static void SetLiveMoodTargets(FaceMood mood, float smile, float brow, float eye, float mouth)
        {
            var set = Presets;
            string name = mood.ToString();
            for (int i = 0; i < set.moods.Length; i++)
            {
                var p = set.moods[i];
                if (p != null && string.Equals(p.mood, name, StringComparison.OrdinalIgnoreCase))
                {
                    p.smile = Mathf.Clamp(smile, -1f, 1f);
                    p.brow = Mathf.Clamp(brow, -1f, 1f);
                    p.eyeOpen = Mathf.Clamp01(eye);
                    p.mouthOpen = Mathf.Clamp01(mouth);
                    return;
                }
            }
            var list = new List<FaceMoodPreset>(set.moods)
            {
                new()
                {
                    mood = name,
                    smile = Mathf.Clamp(smile, -1f, 1f),
                    brow = Mathf.Clamp(brow, -1f, 1f),
                    eyeOpen = Mathf.Clamp01(eye),
                    mouthOpen = Mathf.Clamp01(mouth),
                }
            };
            set.moods = list.ToArray();
        }

        public static float GetFighterAmplitude(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return 1f;
            var scales = Presets.fighterScales;
            if (scales != null)
            {
                for (int i = 0; i < scales.Length; i++)
                {
                    var s = scales[i];
                    if (s != null && string.Equals(s.fighterId, id, StringComparison.OrdinalIgnoreCase))
                        return Mathf.Clamp(s.amplitude, 0.25f, 2.0f);
                }
            }
            return 1f;
        }

        public static void SetFighterAmplitude(string id, float amp)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            amp = Mathf.Clamp(amp, 0.25f, 2.0f);
            var set = Presets;
            for (int i = 0; i < set.fighterScales.Length; i++)
            {
                var s = set.fighterScales[i];
                if (s != null && string.Equals(s.fighterId, id, StringComparison.OrdinalIgnoreCase))
                {
                    s.amplitude = amp;
                    return;
                }
            }
            var list = new List<FighterFaceScale>(set.fighterScales)
            {
                new() { fighterId = id.ToUpperInvariant(), amplitude = amp }
            };
            set.fighterScales = list.ToArray();
        }

        struct BlendBinding
        {
            public SkinnedMeshRenderer smr;
            public int smile, frown, jaw, browDown, browUp, blink;
            public float sSmile, sFrown, sJaw, sBrowDown, sBrowUp, sBlink;
        }

        public FaceMood CurrentMood { get; private set; } = FaceMood.Neutral;
        public float Smile { get; private set; }
        public float Brow { get; private set; }
        public float EyeOpen { get; private set; } = 1f;
        public float MouthOpen { get; private set; }
        public float CurrentMoodWeight01 => CurrentMood == FaceMood.Neutral ? 0f : 1f;
        public bool HasBlendShapes => _blendBindings.Count > 0;
        public int BlendShapeCount { get; private set; }

        public (float smile, float frown, float jaw, float browDown, float browUp, float blink) AppliedWeights =>
            (Mathf.Clamp01(Smile) * 100f,
             Mathf.Clamp01(-Smile) * 100f,
             Mathf.Clamp01(MouthOpen) * 100f,
             Mathf.Clamp01(-Brow) * 100f,
             Mathf.Clamp01(Brow) * 100f,
             Mathf.Clamp01(1f - EyeOpen) * 100f);

        [Tooltip("Optional character ID for per-fighter expression amplitude from FaceExpressionPresets.json.")]
        public string fighterId = "";
        [Tooltip("Face overlay forward offset (m) in Head local space (used only if GLB has 0 blendshapes or forceOverlay is true).")]
        public float forwardOffset = 0.125f;
        public float overlayScale = 0.18f;
        [Tooltip("Show the SDF overlay quad even when 3D blendshapes are present (for side-by-side lab comparison).")]
        public bool forceOverlay = false;
        [Tooltip("Skip the periodic eye blink (screenshot capture).")]
        public bool disableBlink;

        static readonly int SmileId = Shader.PropertyToID("_Smile");
        static readonly int BrowId = Shader.PropertyToID("_Brow");
        static readonly int EyeOpenId = Shader.PropertyToID("_EyeOpen");
        static readonly int MouthOpenId = Shader.PropertyToID("_MouthOpen");
        static readonly int BlushId = Shader.PropertyToID("_Blush");

        Fighter _fighter;
        FighterSkin _skin;
        LipSync _lipSync;
        Transform _head;
        MeshRenderer _faceRenderer;
        readonly List<BlendBinding> _blendBindings = new();
        readonly HashSet<SkinnedMeshRenderer> _seenSmr = new();
        readonly int[] _moodCounts = new int[8];
        FaceMood _lastCountedMood = (FaceMood)(-1);
        float _liveEvalTimer;
        MaterialPropertyBlock _mpb;
        float _holdRemaining;
        float _speechPulse;
        float _blinkTimer = 2.6f;

        /// <summary>Total times this fighter transitioned into <paramref name="mood"/> since enable or last reset.</summary>
        public int GetMoodCount(FaceMood mood) => _moodCounts[(int)mood];

        /// <summary>How many of the 6 facial moods this fighter has genuinely entered.</summary>
        public int DistinctMoodsUsed
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _moodCounts.Length; i++) if (_moodCounts[i] > 0) count++;
                return count;
            }
        }

        public void ResetMoodCounts()
        {
            Array.Clear(_moodCounts, 0, _moodCounts.Length);
            _lastCountedMood = (FaceMood)(-1);
            RecordMood(CurrentMood);
        }

        void RecordMood(FaceMood mood)
        {
            int idx = (int)mood;
            if (idx < 0 || idx >= _moodCounts.Length) return;
            if (mood != _lastCountedMood)
            {
                _lastCountedMood = mood;
                _moodCounts[idx]++;
            }
        }

        /// <summary>Pure situational evaluator mapping one fighter's live boxing state to a facial mood (null = relax to Neutral).</summary>
        public static FaceMood? EvaluateLiveMood(
            bool boutOver,
            bool wonBout,
            bool lostBout,
            bool isDown,
            bool isRising,
            bool isOut,
            float health01,
            float daze01,
            float hurt01,
            float rockedSec,
            bool onTheRopes,
            float meanStress,
            bool opponentDown,
            float healthLead01)
        {
            if (boutOver && wonBout) return FaceMood.Celebrate;
            if (boutOver && lostBout) return FaceMood.Sad;
            if (isOut || (isDown && !isRising)) return FaceMood.KnockedOut;
            if (rockedSec > 0f || (isRising && health01 < 0.25f)) return FaceMood.Hurt;
            if (daze01 >= 0.55f) return FaceMood.Dazed;
            if ((onTheRopes && daze01 >= 0.30f) || (health01 < 0.30f && healthLead01 <= -0.25f))
                return FaceMood.Sad;
            if (opponentDown || (healthLead01 >= 0.25f && daze01 < 0.20f && !isDown))
                return FaceMood.Happy;
            if (isRising || meanStress >= 0.45f || hurt01 >= 0.40f)
                return FaceMood.Angry;
            return null;
        }

        static int MoodUrgency(FaceMood mood) => mood switch
        {
            FaceMood.KnockedOut => 6,
            FaceMood.Celebrate => 5,
            FaceMood.Hurt => 4,
            FaceMood.Dazed => 4,
            FaceMood.Sad => 3,
            FaceMood.Angry => 2,
            FaceMood.Happy => 1,
            _ => 0,
        };

        void Awake()
        {
            _fighter = GetComponentInParent<Fighter>();
            _skin = GetComponent<FighterSkin>();
            _lipSync = GetComponent<LipSync>();
            _mpb ??= new MaterialPropertyBlock();
            if (string.IsNullOrWhiteSpace(fighterId) && _fighter != null)
            {
                string raw = FreeForAll.BaseName(_fighter.displayName);
                fighterId = string.IsNullOrWhiteSpace(raw) ? "" : raw.ToUpperInvariant();
            }
        }

        void OnEnable()
        {
            if (_fighter != null)
            {
                SimBus.Hit += OnHit;
                SimBus.Knockdown += OnKnockdown;
                SimBus.GotUp += OnGotUp;
                SimBus.PunchThrown += OnPunchThrown;
                SimBus.Block += OnBlock;
                SimBus.PhaseChanged += OnPhaseChanged;
                AudioDirector.VoiceSpoken += OnVoiceSpoken;
            }
            BindBlendShapes();
            RecordMood(CurrentMood);
            if (Application.isPlaying && (!HasBlendShapes || forceOverlay)) EnsureFaceQuad();
        }

        void OnDisable()
        {
            if (_fighter != null)
            {
                SimBus.Hit -= OnHit;
                SimBus.Knockdown -= OnKnockdown;
                SimBus.GotUp -= OnGotUp;
                SimBus.PunchThrown -= OnPunchThrown;
                SimBus.Block -= OnBlock;
                SimBus.PhaseChanged -= OnPhaseChanged;
                AudioDirector.VoiceSpoken -= OnVoiceSpoken;
            }
        }

        void AddSmrCandidate(SkinnedMeshRenderer smr, List<SkinnedMeshRenderer> target)
        {
            if (smr != null && _seenSmr.Add(smr))
                target.Add(smr);
        }

        /// <summary>Binds ARKit/FACS 3D blendshapes across every SkinnedMeshRenderer on this fighter (including overlays).</summary>
        public void BindBlendShapes()
        {
            if (_skin == null) _skin = GetComponent<FighterSkin>();
            _blendBindings.Clear();
            _seenSmr.Clear();
            BlendShapeCount = 0;

            var candidates = new List<SkinnedMeshRenderer>();
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                AddSmrCandidate(smr, candidates);
            if (_skin != null)
            {
                if (_skin.extraRenderers != null)
                    foreach (var r in _skin.extraRenderers)
                        if (r is SkinnedMeshRenderer smr) AddSmrCandidate(smr, candidates);
                if (_skin.overlayRenderers != null)
                    foreach (var r in _skin.overlayRenderers)
                        if (r is SkinnedMeshRenderer smr) AddSmrCandidate(smr, candidates);
            }

            foreach (var smr in candidates)
            {
                if (smr == null || smr.sharedMesh == null || smr.sharedMesh.blendShapeCount <= 0) continue;
                var mesh = smr.sharedMesh;
                int count = mesh.blendShapeCount;
                var b = new BlendBinding { smr = smr, smile = -1, frown = -1, jaw = -1, browDown = -1, browUp = -1, blink = -1 };
                bool exactSmile = false, exactJaw = false;
                for (int i = 0; i < count; i++)
                {
                    string n = mesh.GetBlendShapeName(i).ToLowerInvariant();
                    if (n == "mouthsmile" || n.EndsWith(".mouthsmile")) { b.smile = i; exactSmile = true; }
                    else if (!exactSmile && (n.EndsWith("mouthsmile") || n == "smile")) b.smile = i;
                    else if (n.EndsWith("mouthfrown") || n == "frown") b.frown = i;
                    else if (n == "jawopen" || n.EndsWith(".jawopen")) { b.jaw = i; exactJaw = true; }
                    else if (!exactJaw && n.EndsWith("jawopen")) b.jaw = i;
                    else if (n.EndsWith("browdown")) b.browDown = i;
                    else if (n.EndsWith("browup")) b.browUp = i;
                    else if (n.EndsWith("eyeblink") || n == "blink") b.blink = i;
                }
                if (b.smile >= 0 || b.frown >= 0 || b.jaw >= 0 || b.browDown >= 0 || b.browUp >= 0 || b.blink >= 0)
                {
                    b.sSmile = NativeMaxWeight(mesh, b.smile);
                    b.sFrown = NativeMaxWeight(mesh, b.frown);
                    b.sJaw = NativeMaxWeight(mesh, b.jaw);
                    b.sBrowDown = NativeMaxWeight(mesh, b.browDown);
                    b.sBrowUp = NativeMaxWeight(mesh, b.browUp);
                    b.sBlink = NativeMaxWeight(mesh, b.blink);
                    _blendBindings.Add(b);
                    BlendShapeCount = Mathf.Max(BlendShapeCount, count);
                }
            }
        }

        /// <summary>Returns the mesh's native target frame weight (glTFast uses 1.0, Unity FBX uses 100.0).</summary>
        static float NativeMaxWeight(Mesh mesh, int idx)
        {
            if (idx < 0 || mesh == null) return 100f;
            int fc = mesh.GetBlendShapeFrameCount(idx);
            float fw = fc > 0 ? mesh.GetBlendShapeFrameWeight(idx, fc - 1) : 100f;
            return fw > 0.001f ? fw : 100f;
        }

        public void SetMood(FaceMood mood, float holdSeconds = 2.0f)
        {
            CurrentMood = mood;
            RecordMood(mood);
            _holdRemaining = Mathf.Max(0.1f, holdSeconds);
            ApplyImmediate(mood);
        }

        /// <summary>Instantly poses this fighter's face without smoothing or expiry (used by Lab &amp; screenshot capture).</summary>
        public void ApplyExpressionNow(FaceMood mood, float speechPulse = 0f)
        {
            _mpb ??= new MaterialPropertyBlock();
            if (_blendBindings.Count == 0) BindBlendShapes();
            CurrentMood = mood;
            RecordMood(mood);
            _speechPulse = Mathf.Clamp01(speechPulse);
            _holdRemaining = float.PositiveInfinity;
            GetTargetsFor(mood, out float ts, out float tb, out float te, out float tm);
            Smile = ts;
            Brow = tb;
            EyeOpen = te;
            MouthOpen = Mathf.Max(tm, _speechPulse);
            PushWeightsToRenderers();
        }

        public void SetOverlayEnabled(bool enabled)
        {
            forceOverlay = enabled;
            if (enabled && _faceRenderer == null) EnsureFaceQuad();
            if (_faceRenderer != null) _faceRenderer.gameObject.SetActive(enabled || !HasBlendShapes);
            PushWeightsToRenderers();
        }

        public void TriggerSpeechPulse(float strength = 0.85f)
        {
            _speechPulse = Mathf.Clamp01(Mathf.Max(_speechPulse, strength));
            MouthOpen = Mathf.Max(MouthOpen, _speechPulse);
        }

        void OnHit(HitEvent e)
        {
            if (_fighter == null) return;
            if (e.victim == _fighter)
            {
                float hold = Mathf.Lerp(1.0f, 2.0f, Mathf.InverseLerp(2f, 18f, e.impulse));
                SetMood(FaceMood.Hurt, hold);
                if (e.clean || e.zone == PartKind.Head)
                    TriggerSpeechPulse(Mathf.Lerp(0.45f, 0.90f, Mathf.InverseLerp(4f, 16f, e.impulse)));
            }
            else if (e.attacker == _fighter && e.clean && e.impulse >= 11f)
            {
                if (CurrentMood != FaceMood.Hurt && CurrentMood != FaceMood.Celebrate)
                {
                    bool big = e.impulse >= 15f;
                    SetMood(big ? FaceMood.Happy : FaceMood.Angry, big ? 1.2f : 0.9f);
                }
            }
        }

        void OnKnockdown(Fighter victim, HitEvent cause)
        {
            if (_fighter == null) return;
            if (victim == _fighter)
            {
                SetMood(FaceMood.KnockedOut, 3.0f);
                TriggerSpeechPulse(0.8f);
            }
            else if (cause.attacker == _fighter)
            {
                SetMood(FaceMood.Celebrate, 2.5f);
                TriggerSpeechPulse(0.6f);
            }
        }

        void OnGotUp(Fighter f)
        {
            if (_fighter != null && f == _fighter)
                SetMood(FaceMood.Angry, 1.4f);
        }

        void OnPunchThrown(Fighter f, PunchType t, int hand)
        {
            if (_fighter == null || f != _fighter) return;
            if (t == PunchType.Jab) return;
            if (CurrentMood != FaceMood.Hurt && CurrentMood != FaceMood.Celebrate)
                SetMood(FaceMood.Angry, 0.6f);
        }

        void OnBlock(Fighter defender, Vector3 at, float speed)
        {
            if (_fighter == null || defender != _fighter) return;
            if (CurrentMood != FaceMood.Hurt && CurrentMood != FaceMood.Celebrate)
                SetMood(FaceMood.Angry, 0.5f);
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (_fighter == null) return;
            if (to == BoutPhase.Fight)
            {
                _holdRemaining = Mathf.Min(_holdRemaining, 0.4f);
                _liveEvalTimer = 0f;
            }
            else if (to == BoutPhase.Results && Bout.Instance != null)
            {
                Fighter winner = Bout.Instance.Winner;
                if (winner == _fighter)
                {
                    SetMood(FaceMood.Celebrate, 6.0f);
                    TriggerSpeechPulse(0.75f);
                }
                else if (winner != null)
                {
                    SetMood(FaceMood.Sad, 6.0f);
                }
            }
        }

        void OnVoiceSpoken(Fighter f, Emotion5 emotion, int level)
        {
            if (_fighter == null || f != _fighter) return;
            var mood = emotion switch
            {
                Emotion5.Happy => FaceMood.Happy,
                Emotion5.Celebrate => FaceMood.Celebrate,
                Emotion5.Angry => FaceMood.Angry,
                Emotion5.Insult => FaceMood.Angry,
                Emotion5.Hurt => FaceMood.Hurt,
                _ => FaceMood.Neutral,
            };
            SetMood(mood, 1.4f + level * 0.25f);
            TriggerSpeechPulse(0.4f + level * 0.11f);
        }

        void EnsureFaceQuad()
        {
            if (_faceRenderer != null) return;
            _head = FindHead(transform);
            if (_head == null) return;
            var shader = Shader.Find("PoBox/URP/FaceExpression");
            if (shader == null) return;

            var q = new GameObject("FaceExpressionOverlay");
            var mf = q.AddComponent<MeshFilter>();
            mf.sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            q.transform.SetParent(_head, false);
            q.transform.localPosition = new Vector3(0f, 0.04f, forwardOffset);
            q.transform.localRotation = Quaternion.identity;
            q.transform.localScale = new Vector3(overlayScale, overlayScale, 1f);
            _faceRenderer = q.AddComponent<MeshRenderer>();
            _faceRenderer.sharedMaterial = new Material(shader) { name = "FaceExpression_Runtime" };
            _faceRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public static Transform FindHead(Transform root)
        {
            Transform fallback = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n.Equals("Head", StringComparison.OrdinalIgnoreCase) || n.Equals("cc_base_head", StringComparison.OrdinalIgnoreCase))
                    return t;
                if (fallback == null && n.EndsWith("_head", StringComparison.OrdinalIgnoreCase))
                    fallback = t;
            }
            return fallback;
        }

        void ApplyImmediate(FaceMood mood)
        {
            GetTargetsFor(mood, out float ts, out float tb, out float te, out float tm);
            Smile = ts;
            Brow = tb;
            EyeOpen = te;
            MouthOpen = Mathf.Max(tm, _speechPulse);
            PushWeightsToRenderers();
        }

        public static void ComputeExertionModifiers(float stamina01, float headDamageTaken, float timeSec, out float breathMouth, out float eyeSquint)
        {
            float tired = Mathf.Clamp01((0.55f - Mathf.Clamp01(stamina01)) / 0.55f);
            breathMouth = tired > 0.01f
                ? tired * (0.14f + 0.14f * (0.5f + 0.5f * Mathf.Sin(timeSec * (3.2f + 2.5f * tired))))
                : 0f;
            eyeSquint = Mathf.Clamp01(Mathf.Max(0f, headDamageTaken) / 140f) * 0.28f;
        }

        void LateUpdate()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            if (_holdRemaining > 0f && !float.IsInfinity(_holdRemaining))
            {
                _holdRemaining -= dt;
                if (_holdRemaining <= 0f && CurrentMood != FaceMood.Neutral)
                {
                    CurrentMood = FaceMood.Neutral;
                    RecordMood(FaceMood.Neutral);
                }
            }

            EvaluateLiveSituation(dt);

            GetTargetsFor(CurrentMood, out float ts, out float tb, out float te, out float tm);
            if (CurrentMood == FaceMood.Celebrate)
                tm = Mathf.Clamp01(tm + 0.18f * Mathf.Max(0f, Mathf.Sin(Time.unscaledTime * 5.0f)));
            if (Application.isPlaying && _fighter != null && !float.IsInfinity(_holdRemaining))
            {
                float reserve01 = _fighter.boxer != null && _fighter.boxer.Bound && _fighter.boxer.Config.fatigue_j > 0.0
                    ? Mathf.Min(_fighter.Stamina, (float)_fighter.boxer.Reserve)
                    : _fighter.Stamina;
                ComputeExertionModifiers(reserve01, _fighter.taken[Fighter.ZoneHead], Time.unscaledTime, out float breathMouth, out float eyeSquint);
                te = Mathf.Clamp01(te - eyeSquint);
                tm = Mathf.Max(tm, breathMouth);
            }
            float k = 1f - Mathf.Exp(-10f * dt);
            _speechPulse = Mathf.Max(0f, _speechPulse - dt * 2.4f);

            // Periodic natural eye blink
            _blinkTimer -= dt;
            float blink = 1f;
            if (_blinkTimer <= 0f && !disableBlink)
            {
                if (_blinkTimer > -0.11f) blink = 0.12f;
                else _blinkTimer = 2.4f + (Mathf.Abs(GetHashCode()) % 17) * 0.12f;
            }

            float lipOpen = _lipSync != null ? _lipSync.Open : 0f;
            Smile = Mathf.Lerp(Smile, ts, k);
            Brow = Mathf.Lerp(Brow, tb, k);
            EyeOpen = Mathf.Lerp(EyeOpen, te * blink, k * 1.4f);
            MouthOpen = Mathf.Lerp(MouthOpen, Mathf.Max(tm, Mathf.Max(_speechPulse, lipOpen)), k * 1.8f);
            PushWeightsToRenderers();
        }

        void EvaluateLiveSituation(float dt)
        {
            if (!Application.isPlaying || _fighter == null) return;
            _liveEvalTimer -= dt;
            if (_liveEvalTimer > 0f) return;
            _liveEvalTimer = 0.25f;

            var bout = Bout.Instance;
            bool boutOver = bout != null && bout.Phase == BoutPhase.Results;
            Fighter winner = boutOver ? bout.Winner : null;
            bool wonBout = boutOver && winner == _fighter;
            bool lostBout = boutOver && winner != null && winner != _fighter;

            if (!boutOver && !Bout.SimRunning) return;

            var opp = _fighter.opponent;
            float myHp = Mathf.Clamp01(_fighter.Health / 100f);
            float oppHp = opp != null ? Mathf.Clamp01(opp.Health / 100f) : myHp;

            var wantOpt = EvaluateLiveMood(
                boutOver,
                wonBout,
                lostBout,
                _fighter.IsDown,
                _fighter.IsRising,
                _fighter.IsOut,
                myHp,
                _fighter.Daze01,
                _fighter.Hurt01,
                _fighter.Rocked,
                _fighter.OnTheRopes,
                _fighter.MeanStress,
                opp != null && opp.IsDown,
                myHp - oppHp);
            if (!wantOpt.HasValue) return;

            var want = wantOpt.Value;
            int wantUrg = MoodUrgency(want);
            int curUrg = MoodUrgency(CurrentMood);
            bool swingToWin = CurrentMood == FaceMood.Hurt && want == FaceMood.Celebrate;
            if (_holdRemaining > 0f && wantUrg <= curUrg && !swingToWin) return;

            switch (want)
            {
                case FaceMood.Celebrate:
                    SetMood(FaceMood.Celebrate, 2.8f);
                    TriggerSpeechPulse(0.65f);
                    break;
                case FaceMood.Hurt:
                    SetMood(FaceMood.Hurt, 1.4f);
                    TriggerSpeechPulse(0.55f);
                    break;
                case FaceMood.KnockedOut:
                    SetMood(FaceMood.KnockedOut, 2.0f);
                    break;
                case FaceMood.Dazed:
                    SetMood(FaceMood.Dazed, 1.5f);
                    break;
                case FaceMood.Sad:
                    SetMood(FaceMood.Sad, 1.6f);
                    break;
                case FaceMood.Angry:
                    SetMood(FaceMood.Angry, 1.2f);
                    break;
                case FaceMood.Happy:
                    SetMood(FaceMood.Happy, 1.4f);
                    break;
            }
        }

        void PushWeightsToRenderers()
        {
            float amp = Mathf.Clamp(GetFighterAmplitude(fighterId), 0.25f, 2.0f);
            float nSmile = Mathf.Clamp(Mathf.Clamp01(Smile) * amp, 0f, 1.5f);
            float nFrown = Mathf.Clamp(Mathf.Clamp01(-Smile) * amp, 0f, 1.5f);
            float nJaw = Mathf.Clamp(Mathf.Clamp01(MouthOpen) * amp, 0f, 1.5f);
            float nBrowDown = Mathf.Clamp(Mathf.Clamp01(-Brow) * amp, 0f, 1.5f);
            float nBrowUp = Mathf.Clamp(Mathf.Clamp01(Brow) * amp, 0f, 1.5f);
            float nBlink = Mathf.Clamp(Mathf.Clamp01(1f - EyeOpen) * amp, 0f, 1.5f);
            for (int i = 0; i < _blendBindings.Count; i++)
            {
                var b = _blendBindings[i];
                if (b.smr == null) continue;
                if (b.smile >= 0) b.smr.SetBlendShapeWeight(b.smile, nSmile * b.sSmile);
                if (b.frown >= 0) b.smr.SetBlendShapeWeight(b.frown, nFrown * b.sFrown);
                if (b.jaw >= 0) b.smr.SetBlendShapeWeight(b.jaw, nJaw * b.sJaw);
                if (b.browDown >= 0) b.smr.SetBlendShapeWeight(b.browDown, nBrowDown * b.sBrowDown);
                if (b.browUp >= 0) b.smr.SetBlendShapeWeight(b.browUp, nBrowUp * b.sBrowUp);
                if (b.blink >= 0) b.smr.SetBlendShapeWeight(b.blink, nBlink * b.sBlink);
            }

            if (_faceRenderer == null || (HasBlendShapes && !forceOverlay)) return;
            _mpb ??= new MaterialPropertyBlock();
            _mpb.Clear();
            _mpb.SetFloat(SmileId, Smile);
            _mpb.SetFloat(BrowId, Brow);
            _mpb.SetFloat(EyeOpenId, EyeOpen);
            _mpb.SetFloat(MouthOpenId, MouthOpen);
            float blush = _fighter != null ? Mathf.Clamp01(1f - _fighter.Stamina) : 0f;
            _mpb.SetFloat(BlushId, blush);
            _faceRenderer.SetPropertyBlock(_mpb);
        }
    }
}
