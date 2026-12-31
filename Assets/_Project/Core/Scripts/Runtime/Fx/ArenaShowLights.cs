using UnityEngine;
using PoBox.Audio;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Forward+ clustered broadcast show-light rig ("MegaLights"-style dynamic arena spectacle):
    /// manages a zero-allocation pool of non-shadowed point/spot lights for ringside camera flashes,
    /// walk-on corner strobes, jumbotron bounce pulses, and knockout sweeps driven automatically by
    /// <see cref="SimBus"/>, <see cref="Bout"/>, and <see cref="CrowdExcitement"/>.
    /// </summary>
    public class ArenaShowLights : MonoBehaviour
    {
        public static ArenaShowLights Instance { get; private set; }

        [Header("Ring geometry")]
        [SerializeField] Vector3 ringCentre = Vector3.zero;
        [SerializeField] float ringHalf = 3.05f;
        [SerializeField] float standRadius = 7.5f;
        [SerializeField] float standMinHeight = 1.6f;
        [SerializeField] float standMaxHeight = 5.0f;

        [Header("Flashbulb cluster (Forward+)")]
        [SerializeField, Range(0, 16)] int flashPoolSize = 10;
        [SerializeField] float flashRange = 9f;
        [SerializeField] float flashIntensity = 18f;
        [SerializeField] float flashDuration = 0.14f;
        [SerializeField] float minHitImpulse = 6f;
        [SerializeField] Color flashColor = new Color(0.92f, 0.96f, 1f);

        [Header("Jumbotron & walk-on strobes")]
        [SerializeField] float jumbotronHeight = 7.2f;
        [SerializeField] float jumbotronRange = 16f;
        [SerializeField] float jumbotronBaseIntensity = 4f;
        [SerializeField] float jumbotronExciteBoost = 10f;
        [SerializeField] Color redCornerColor = new Color(0.95f, 0.2f, 0.18f);
        [SerializeField] Color blueCornerColor = new Color(0.18f, 0.48f, 0.98f);
        [SerializeField] Color warmWhite = new Color(1f, 0.95f, 0.88f);
        [SerializeField] float strobeHz = 4.5f;

        [Header("Platform budget")]
        [Tooltip("Cap active dynamic show lights on WebGL or mobile thermal step-down.")]
        [SerializeField, Range(0, 16)] int maxActiveLights = 12;

        static readonly int FlashRimGlobalId = Shader.PropertyToID("_PoBoxFlashRim");

        Light[] _flashes = new Light[0];
        float[] _flashLife = new float[0];
        float[] _flashPeak = new float[0];
        Light _jumbotron;
        Light _redStrobe;
        Light _blueStrobe;
        int _flashCursor;
        uint _rng = 0x51A7F00Du;
        float _koSweepTimer;
        Color _koColor = Color.white;
        float _qualityScale = 1f;

        /// <summary>Scale applied by <see cref="Diag.BroadcastQualityGovernor"/> (0 = off, 1 = full).</summary>
        public float QualityScale
        {
            get => _qualityScale;
            set => _qualityScale = Mathf.Clamp01(value);
        }

        public int ActiveFlashCount { get; private set; }

        void Awake()
        {
            Instance = this;
            int budget = Application.platform == RuntimePlatform.WebGLPlayer
                ? Mathf.Min(flashPoolSize, 4)
                : Mathf.Min(flashPoolSize, maxActiveLights);
            BuildPool(budget);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.Knockdown += OnKnockdown;
            SimBus.PhaseChanged += OnPhaseChanged;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.Knockdown -= OnKnockdown;
            SimBus.PhaseChanged -= OnPhaseChanged;
        }

        void BuildPool(int count)
        {
            _flashes = new Light[count];
            _flashLife = new float[count];
            _flashPeak = new float[count];
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject($"ShowFlash_{i:00}");
                go.transform.SetParent(transform, false);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.Auto;
                l.range = flashRange;
                l.color = flashColor;
                l.intensity = 0f;
                l.enabled = false;
                _flashes[i] = l;
            }

            _jumbotron = MakePoint("JumbotronBounce", ringCentre + Vector3.up * jumbotronHeight, jumbotronRange, warmWhite);
            _redStrobe = MakePoint("WalkStrobe_Red", ringCentre + new Vector3(-ringHalf, 3.6f, -ringHalf), 11f, redCornerColor);
            _blueStrobe = MakePoint("WalkStrobe_Blue", ringCentre + new Vector3(ringHalf, 3.6f, ringHalf), 11f, blueCornerColor);
        }

        Light MakePoint(string lightName, Vector3 pos, float range, Color color)
        {
            var go = new GameObject(lightName);
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.range = range;
            l.color = color;
            l.intensity = 0f;
            l.enabled = false;
            return l;
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse < minHitImpulse || _flashes.Length == 0 || _qualityScale <= 0.05f) return;
            float strength = Mathf.Clamp01((e.impulse - minHitImpulse) / 18f);
            int burst = strength > 0.7f ? 3 : strength > 0.35f ? 2 : 1;
            Color tint = e.attacker != null
                ? Color.Lerp(flashColor, e.attacker.cornerColor, 0.25f)
                : flashColor;
            for (int i = 0; i < burst; i++)
                SpawnFlash(0.65f + 0.55f * strength, tint);
        }

        void OnKnockdown(Fighter victim, HitEvent cause)
        {
            _koSweepTimer = 2.6f;
            _koColor = cause.attacker != null ? cause.attacker.cornerColor : redCornerColor;
            int burst = Mathf.Min(5, _flashes.Length);
            for (int i = 0; i < burst; i++)
                SpawnFlash(1.35f, flashColor);
        }

        void OnPhaseChanged(BoutPhase from, BoutPhase to)
        {
            if (to == BoutPhase.WalkOn)
            {
                _koSweepTimer = 0f;
                for (int i = 0; i < Mathf.Min(3, _flashes.Length); i++)
                    SpawnFlash(0.9f, flashColor);
            }
            else if (to == BoutPhase.Results)
            {
                Bout b = Bout.Instance;
                _koColor = b != null && b.Winner != null ? b.Winner.cornerColor : warmWhite;
                _koSweepTimer = 4f;
            }
        }

        /// <summary>Fires a single pooled ringside camera flash in the stands.</summary>
        public void SpawnFlash(float scale, Color tint)
        {
            if (_flashes.Length == 0) return;
            int idx = _flashCursor % _flashes.Length;
            _flashCursor++;

            float angle = NextFloat() * Mathf.PI * 2f;
            float radius = standRadius + (NextFloat() - 0.5f) * 2.4f;
            float y = Mathf.Lerp(standMinHeight, standMaxHeight, NextFloat());
            Light l = _flashes[idx];
            l.transform.position = ringCentre + new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
            l.color = tint;
            l.enabled = true;
            _flashLife[idx] = flashDuration;
            _flashPeak[idx] = flashIntensity * scale * _qualityScale;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            int active = 0;
            float brightest = 0f;
            Vector3 brightestPos = ringCentre + Vector3.up * 4f;
            for (int i = 0; i < _flashes.Length; i++)
            {
                if (_flashLife[i] <= 0f) continue;
                _flashLife[i] -= dt;
                if (_flashLife[i] <= 0f)
                {
                    _flashes[i].intensity = 0f;
                    _flashes[i].enabled = false;
                }
                else
                {
                    float u = _flashLife[i] / Mathf.Max(0.01f, flashDuration);
                    float intensity = _flashPeak[i] * u * u;
                    _flashes[i].intensity = intensity;
                    if (intensity > brightest)
                    {
                        brightest = intensity;
                        brightestPos = _flashes[i].transform.position;
                    }
                    active++;
                }
            }
            ActiveFlashCount = active;
            // Publish brightest ringside flash for BroadcastGlass & wet-skin rim glints.
            Shader.SetGlobalVector(FlashRimGlobalId, new Vector4(brightestPos.x, brightestPos.y, brightestPos.z, Mathf.Clamp01(brightest / Mathf.Max(1f, flashIntensity))));

            UpdateShowLamps(dt);
        }

        void UpdateShowLamps(float dt)
        {
            if (_jumbotron == null) return;
            if (_qualityScale <= 0.05f)
            {
                _jumbotron.enabled = false;
                if (_redStrobe != null) _redStrobe.enabled = false;
                if (_blueStrobe != null) _blueStrobe.enabled = false;
                return;
            }

            float excite = CrowdExcitement.Instance != null ? CrowdExcitement.Instance.Value : 0f;
            Bout bout = Bout.Instance;
            BoutPhase phase = bout != null ? bout.Phase : BoutPhase.Fight;

            // Jumbotron overhead bounce tracks excitement and shifts slightly toward whoever is surging.
            Color sideTint = ArenaMood.Side < 0f
                ? Color.Lerp(warmWhite, redCornerColor, Mathf.Clamp01(-ArenaMood.Side) * 0.35f)
                : Color.Lerp(warmWhite, blueCornerColor, Mathf.Clamp01(ArenaMood.Side) * 0.35f);
            float jumboInt = (jumbotronBaseIntensity + jumbotronExciteBoost * excite) * _qualityScale;
            if (phase == BoutPhase.Count) jumboInt *= 0.35f;
            _jumbotron.color = sideTint;
            _jumbotron.intensity = jumboInt;
            _jumbotron.enabled = jumboInt > 0.05f;

            // Corner strobes animate during WalkOn, Knockdown sweeps, and Results celebration.
            bool walkStrobe = phase == BoutPhase.WalkOn;
            bool koSweep = _koSweepTimer > 0f;
            if (koSweep) _koSweepTimer = Mathf.Max(0f, _koSweepTimer - dt);

            if (walkStrobe || koSweep)
            {
                float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * strobeHz * Mathf.PI * 2f);
                float strength = (walkStrobe ? 10f : 14f * Mathf.Clamp01(_koSweepTimer)) * _qualityScale;
                if (_redStrobe != null)
                {
                    _redStrobe.color = walkStrobe ? redCornerColor : _koColor;
                    _redStrobe.intensity = strength * wave;
                    _redStrobe.enabled = _redStrobe.intensity > 0.1f;
                }
                if (_blueStrobe != null)
                {
                    _blueStrobe.color = walkStrobe ? blueCornerColor : _koColor;
                    _blueStrobe.intensity = strength * (1f - wave);
                    _blueStrobe.enabled = _blueStrobe.intensity > 0.1f;
                }
            }
            else
            {
                if (_redStrobe != null) _redStrobe.enabled = false;
                if (_blueStrobe != null) _blueStrobe.enabled = false;
            }
        }

        float NextFloat()
        {
            _rng ^= _rng << 13;
            _rng ^= _rng >> 17;
            _rng ^= _rng << 5;
            return (_rng & 0x00FFFFFFu) / 16777216f;
        }
    }
}
