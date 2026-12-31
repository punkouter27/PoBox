using System.Runtime.InteropServices;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// Tiered GPU compute-shader particle emitter for high-density velocity-streaked sweat droplets,
    /// mouth spit, and canvas-colliding knockdown chalk dust. Automatically checks
    /// <see cref="SystemInfo.supportsComputeShaders"/> and gracefully disables itself on WebGL/legacy GPUs
    /// where <see cref="HitSpray"/> provides the CPU fallback.
    /// </summary>
    public class GpuHitVfx : MonoBehaviour
    {
        public static GpuHitVfx Instance { get; private set; }

        [StructLayout(LayoutKind.Sequential)]
        struct GpuParticle
        {
            public Vector3 position;
            public float life;
            public Vector3 velocity;
            public float maxLife;
            public Vector4 color;
            public float size;
            public float drag;
            public float gravity;
            public float kind;
        }

        [Header("Resources")]
        [SerializeField] ComputeShader stepShader;
        [SerializeField] Shader renderShader;

        [Header("Simulation")]
        [SerializeField, Range(256, 4096)] int capacity = 1024;
        [SerializeField] float canvasY = 0.01f;
        [SerializeField] float minHitImpulse = 4.5f;
        [SerializeField] Color sweatColor = new Color(0.92f, 0.96f, 1f, 0.85f);
        [SerializeField] Color dustColor = new Color(0.88f, 0.85f, 0.78f, 0.45f);

        static readonly int ParticlesId = Shader.PropertyToID("_Particles");
        static readonly int DeltaTimeId = Shader.PropertyToID("_DeltaTime");
        static readonly int CanvasYId = Shader.PropertyToID("_CanvasY");
        static readonly int TimeId = Shader.PropertyToID("_Time");
        static readonly int CountId = Shader.PropertyToID("_Count");
        static readonly int FighterAId = Shader.PropertyToID("_FighterA");
        static readonly int FighterVelAId = Shader.PropertyToID("_FighterVelA");
        static readonly int FighterBId = Shader.PropertyToID("_FighterB");
        static readonly int FighterVelBId = Shader.PropertyToID("_FighterVelB");
        static readonly int SmokeVortexGlobalId = Shader.PropertyToID("_PoBoxSmokeVortex");
        static readonly int SmokeVortexTimeGlobalId = Shader.PropertyToID("_PoBoxSmokeVortexTime");

        Vector3 _prevRedPos, _prevBluePos;
        bool _hasPrevPos;

        ComputeBuffer _buffer;
        GpuParticle[] _staging;
        Material _material;
        int _kernel = -1;
        int _cursor;
        uint _rng = 0x13579BDFu;
        bool _gpuActive;
        Bounds _drawBounds;

        public bool IsGpuActive => _gpuActive;
        public int Capacity => capacity;

        void Awake()
        {
            Instance = this;
            _drawBounds = new Bounds(Vector3.up * 2f, new Vector3(14f, 8f, 14f));
            TryInitGpu();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _buffer?.Release();
            _buffer = null;
            if (_material != null) Destroy(_material);
        }

        void OnEnable()
        {
            SimBus.Hit += OnHit;
            SimBus.FloorImpact += OnFloorImpact;
        }

        void OnDisable()
        {
            SimBus.Hit -= OnHit;
            SimBus.FloorImpact -= OnFloorImpact;
        }

        void TryInitGpu()
        {
            if (!SystemInfo.supportsComputeShaders || Application.platform == RuntimePlatform.WebGLPlayer) return;
            if (stepShader == null) return;
            if (renderShader == null) renderShader = Shader.Find("PoBox/GpuHitParticles");
            if (renderShader == null) return;

            _kernel = stepShader.FindKernel("StepParticles");
            _staging = new GpuParticle[capacity];
            _buffer = new ComputeBuffer(capacity, Marshal.SizeOf<GpuParticle>());
            _buffer.SetData(_staging);
            _material = new Material(renderShader) { hideFlags = HideFlags.HideAndDontSave };
            _material.SetBuffer(ParticlesId, _buffer);
            _gpuActive = true;
        }

        void OnHit(HitEvent e)
        {
            if (!e.clean || e.impulse < minHitImpulse) return;
            float strength = Mathf.Clamp01(e.impulse / 22f);
            // Publish impact vortex globally so ArenaSmokeVolumetric swirls even on WebGL/CPU paths.
            Shader.SetGlobalVector(SmokeVortexGlobalId, new Vector4(e.point.x, e.point.y, e.point.z, strength));
            Shader.SetGlobalFloat(SmokeVortexTimeGlobalId, Time.time);

            if (!_gpuActive) return;
            int count = Mathf.RoundToInt(Mathf.Lerp(18f, 96f, strength));
            Vector3 baseVel = e.velocity.sqrMagnitude > 0.2f ? e.velocity * 0.72f : -e.normal * 4.5f;
            EmitBurst(e.point, baseVel, count, 1.8f + 2.5f * strength, 0.018f + 0.016f * strength, sweatColor, 0f, 9.81f, 1.2f);
            // Emit a trailing chalk/vapor mist plume that gets advected by the 3D curl field.
            EmitBurst(e.point, baseVel * 0.35f, Mathf.Max(6, count / 4), 0.9f + 1.1f * strength, 0.09f + 0.06f * strength, dustColor, 1f, 0.35f, 2.4f);
        }

        void OnFloorImpact(Vector3 point, float impulse)
        {
            if (!_gpuActive || impulse < 28f) return;
            float k = Mathf.Clamp01(impulse / 110f);
            int count = Mathf.RoundToInt(Mathf.Lerp(24f, 80f, k));
            EmitRing(new Vector3(point.x, canvasY + 0.04f, point.z), count, 1.1f + 2.2f * k, 0.12f + 0.14f * k, dustColor);
        }

        void EmitBurst(Vector3 origin, Vector3 baseVel, int count, float spread, float size, Color color, float kind, float gravity, float drag)
        {
            if (!_gpuActive || count <= 0) return;
            int start = _cursor;
            int written = Mathf.Min(count, capacity);
            for (int i = 0; i < written; i++)
            {
                int slot = (_cursor++) % capacity;
                Vector3 jitter = new Vector3(NextSigned(), NextSigned() * 0.6f + 0.35f, NextSigned()) * spread;
                float life = Mathf.Lerp(0.35f, 0.95f, NextFloat());
                _staging[slot] = new GpuParticle
                {
                    position = origin + jitter * 0.03f,
                    life = life,
                    velocity = baseVel + jitter,
                    maxLife = life,
                    color = new Vector4(color.r, color.g, color.b, color.a),
                    size = size * Mathf.Lerp(0.65f, 1.35f, NextFloat()),
                    drag = drag,
                    gravity = gravity,
                    kind = kind,
                };
            }
            UploadRange(start % capacity, written);
        }

        void EmitRing(Vector3 origin, int count, float radialSpeed, float size, Color color)
        {
            int start = _cursor;
            int written = Mathf.Min(count, capacity);
            for (int i = 0; i < written; i++)
            {
                int slot = (_cursor++) % capacity;
                float a = (i / (float)written) * Mathf.PI * 2f + NextSigned() * 0.15f;
                float spd = radialSpeed * Mathf.Lerp(0.6f, 1.3f, NextFloat());
                float life = Mathf.Lerp(0.45f, 1.1f, NextFloat());
                _staging[slot] = new GpuParticle
                {
                    position = origin,
                    life = life,
                    velocity = new Vector3(Mathf.Cos(a) * spd, 0.25f + 0.35f * NextFloat(), Mathf.Sin(a) * spd),
                    maxLife = life,
                    color = new Vector4(color.r, color.g, color.b, color.a),
                    size = size * Mathf.Lerp(0.7f, 1.4f, NextFloat()),
                    drag = 3.2f,
                    gravity = 0.6f,
                    kind = 1f,
                };
            }
            UploadRange(start % capacity, written);
        }

        void UploadRange(int start, int count)
        {
            int firstChunk = Mathf.Min(count, capacity - start);
            _buffer.SetData(_staging, start, start, firstChunk);
            int rem = count - firstChunk;
            if (rem > 0) _buffer.SetData(_staging, 0, 0, rem);
        }

        void Update()
        {
            if (!_gpuActive) return;
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                Vector4 posA = Vector4.zero, velA = Vector4.zero, posB = Vector4.zero, velB = Vector4.zero;
                Bout bout = Bout.Instance;
                if (bout != null && bout.red != null && bout.blue != null)
                {
                    Vector3 rPos = bout.red.transform.position + Vector3.up * 1.1f;
                    Vector3 bPos = bout.blue.transform.position + Vector3.up * 1.1f;
                    Vector3 rVel = _hasPrevPos ? (rPos - _prevRedPos) / Mathf.Max(dt, 1e-4f) : Vector3.zero;
                    Vector3 bVel = _hasPrevPos ? (bPos - _prevBluePos) / Mathf.Max(dt, 1e-4f) : Vector3.zero;
                    _prevRedPos = rPos;
                    _prevBluePos = bPos;
                    _hasPrevPos = true;
                    posA = new Vector4(rPos.x, rPos.y, rPos.z, rVel.magnitude);
                    velA = new Vector4(rVel.x, rVel.y, rVel.z, 1f);
                    posB = new Vector4(bPos.x, bPos.y, bPos.z, bVel.magnitude);
                    velB = new Vector4(bVel.x, bVel.y, bVel.z, 1f);
                }

                stepShader.SetBuffer(_kernel, ParticlesId, _buffer);
                stepShader.SetFloat(DeltaTimeId, dt);
                stepShader.SetFloat(CanvasYId, canvasY);
                stepShader.SetFloat(TimeId, Time.time);
                stepShader.SetInt(CountId, capacity);
                stepShader.SetVector(FighterAId, posA);
                stepShader.SetVector(FighterVelAId, velA);
                stepShader.SetVector(FighterBId, posB);
                stepShader.SetVector(FighterVelBId, velB);
                int groups = Mathf.CeilToInt(capacity / 64f);
                stepShader.Dispatch(_kernel, groups, 1, 1);
            }

            var rp = new RenderParams(_material) { worldBounds = _drawBounds };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, capacity * 6);
        }

        float NextFloat()
        {
            _rng ^= _rng << 13;
            _rng ^= _rng >> 17;
            _rng ^= _rng << 5;
            return (_rng & 0x00FFFFFFu) / 16777216f;
        }

        float NextSigned() => NextFloat() * 2f - 1f;
    }
}
