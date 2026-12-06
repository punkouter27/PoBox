using UnityEngine;
using PoBox.Broadcast;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Localized world-anchored refractive shockwave lens pool driven by <see cref="SimBus.Hit"/>
    /// and <see cref="SimBus.Knockdown"/>. Uses <c>PoBox/HitShockwaveLens</c> to refract only the
    /// pixels covered by the impact ring instead of copying the entire screen.
    /// </summary>
    public class HitShockwaveController : MonoBehaviour
    {
        public static HitShockwaveController Instance { get; private set; }

        struct RingWave
        {
            public GameObject go;
            public MeshRenderer renderer;
            public Vector3 origin;
            public float age;
            public float duration;
            public float maxScale;
            public float strength;
            public bool active;
        }

        [Header("Shockwave tuning")]
        [SerializeField] Shader shockwaveShader;
        [SerializeField, Range(1, 4)] int poolSize = 3;
        [SerializeField] float minImpulse = 10f;
        [SerializeField] float baseDuration = 0.24f;
        [SerializeField] float maxWorldRadius = 1.35f;

        static readonly int RingRadiusId = Shader.PropertyToID("_RingRadius");
        static readonly int RefractStrengthId = Shader.PropertyToID("_RefractStrength");
        static readonly int EdgeTintId = Shader.PropertyToID("_EdgeTint");

        RingWave[] _pool = new RingWave[0];
        Material _sharedMat;
        MaterialPropertyBlock _block;
        Mesh _quad;
        int _cursor;

        public int ActiveCount { get; private set; }

        void Awake()
        {
            Instance = this;
            _block = new MaterialPropertyBlock();
            BuildPool();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_sharedMat != null) Destroy(_sharedMat);
            if (_quad != null) Destroy(_quad);
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.Knockdown += OnKnockdown;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.Knockdown -= OnKnockdown;
        }

        void BuildPool()
        {
            if (shockwaveShader == null) shockwaveShader = Shader.Find("PoBox/HitShockwaveLens");
            if (shockwaveShader == null) return;
            _sharedMat = new Material(shockwaveShader) { hideFlags = HideFlags.HideAndDontSave };
            _quad = BuildQuad();
            _pool = new RingWave[poolSize];
            for (int i = 0; i < poolSize; i++)
            {
                var go = new GameObject($"HitShockwave_{i}");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _quad;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _sharedMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                _pool[i] = new RingWave { go = go, renderer = mr };
            }
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse < minImpulse) return;
            float k = Mathf.Clamp01((e.impulse - minImpulse) / 16f);
            Spawn(e.point, 0.55f + 0.45f * k, baseDuration);
        }

        void OnKnockdown(Fighter victim, HitEvent cause)
        {
            Vector3 p = cause.point.sqrMagnitude > 0.01f ? cause.point : (victim != null ? victim.HeadPosition : Vector3.up);
            Spawn(p, 1.25f, baseDuration * 1.45f);
        }

        public void Spawn(Vector3 worldPos, float strength, float duration)
        {
            if (_pool.Length == 0) return;
            int idx = _cursor % _pool.Length;
            _cursor++;
            ref RingWave w = ref _pool[idx];
            w.origin = worldPos;
            w.age = 0f;
            w.duration = Mathf.Max(0.08f, duration);
            w.maxScale = maxWorldRadius * Mathf.Clamp(strength, 0.4f, 1.4f);
            w.strength = Mathf.Clamp(strength, 0.25f, 1.4f);
            w.active = true;
            if (w.go != null)
            {
                w.go.transform.position = worldPos;
                w.go.SetActive(true);
            }
        }

        void LateUpdate()
        {
            Camera cam = BroadcastDirector.Instance != null && BroadcastDirector.Instance.mainCamera != null
                ? BroadcastDirector.Instance.mainCamera
                : Camera.main;
            float dt = Time.deltaTime;
            int active = 0;
            for (int i = 0; i < _pool.Length; i++)
            {
                if (!_pool[i].active) continue;
                ref RingWave w = ref _pool[i];
                w.age += dt;
                if (w.age >= w.duration)
                {
                    w.active = false;
                    if (w.go != null) w.go.SetActive(false);
                    continue;
                }
                float u = w.age / w.duration;
                float easeOut = 1f - (1f - u) * (1f - u);
                float fade = 1f - u;
                w.go.transform.position = w.origin;
                if (cam != null) w.go.transform.rotation = cam.transform.rotation;
                w.go.transform.localScale = Vector3.one * (w.maxScale * (0.25f + 0.75f * easeOut));

                _block.SetFloat(RingRadiusId, Mathf.Lerp(0.18f, 0.82f, easeOut));
                _block.SetFloat(RefractStrengthId, 0.036f * w.strength * fade);
                _block.SetColor(EdgeTintId, new Color(1f, 0.92f, 0.78f, 0.5f * fade));
                w.renderer.SetPropertyBlock(_block);
                active++;
            }
            ActiveCount = active;
        }

        static Mesh BuildQuad()
        {
            var m = new Mesh { name = "ShockwaveQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            return m;
        }
    }
}
