using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PoBox.Fx
{
    /// <summary>
    /// Burst-compiled Extended Position-Based Dynamics (XPBD) cloth and hair solver—zero PhysX,
    /// deterministic sub-stepping, capsule limb collisions against MuJoCo bones, and structural +
    /// shear + bend compliance. Upgrades <see cref="VerletCloth"/> for boxing trunks, walk-on robes,
    /// corner towels, and hair strands while keeping main-thread cost negligible on mobile.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class BurstXpbdCloth : MonoBehaviour
    {
        public struct CapsuleColliderData
        {
            public float3 a;
            public float3 b;
            public float radius;
        }

        public struct DistanceConstraint
        {
            public int i;
            public int j;
            public float restLength;
            public float compliance;
        }

        [Serializable]
        public struct BoneCapsule
        {
            public Transform startBone;
            public Transform endBone;
            public float radius;
        }

        [Header("Geometry")]
        [SerializeField, Range(2, 24)] int columns = 10;
        [SerializeField, Range(2, 24)] int rows = 8;
        [SerializeField] float width = 0.48f;
        [SerializeField] float length = 0.52f;
        [SerializeField] bool strandMode;

        [Header("Bindings (MuJoCo bones, no PhysX)")]
        [SerializeField] Transform[] pins = new Transform[0];
        [SerializeField] BoneCapsule[] limbCapsules = new BoneCapsule[0];

        [Header("XPBD material")]
        [SerializeField] float gravity = 9.81f;
        [SerializeField, Range(0f, 10f)] float linearDrag = 1.6f;
        [SerializeField, Range(0f, 0.05f)] float stretchCompliance = 0.0005f;
        [SerializeField, Range(0f, 0.2f)] float bendCompliance = 0.025f;
        [SerializeField, Range(1, 6)] int substeps = 3;
        [SerializeField] Vector3 arenaDraft = new Vector3(0.35f, 0f, 0.2f);
        [SerializeField] float teleportThreshold = 1.2f;

        NativeArray<float3> _pos;
        NativeArray<float3> _prev;
        NativeArray<float3> _vel;
        NativeArray<float> _invMass;
        NativeArray<float3> _pinTargets;
        NativeArray<DistanceConstraint> _constraints;
        NativeArray<CapsuleColliderData> _capsules;
        Vector3[] _vertices;
        Vector3[] _normals;
        Mesh _mesh;
        bool _initialized;
        bool _settled;
        float3 _lastAnchor;

        public int ParticleCount => columns * rows;
        public int ConstraintCount => _constraints.IsCreated ? _constraints.Length : 0;

        void Awake() => Initialize();

        void OnEnable() => _settled = false;

        void OnDestroy() => DisposeBuffers();

        /// <summary>Allocates native XPBD buffers and builds the two-sided cloth/hair mesh.</summary>
        public void Initialize()
        {
            if (_initialized) return;
            int n = ParticleCount;
            _pos = new NativeArray<float3>(n, Allocator.Persistent);
            _prev = new NativeArray<float3>(n, Allocator.Persistent);
            _vel = new NativeArray<float3>(n, Allocator.Persistent);
            _invMass = new NativeArray<float>(n, Allocator.Persistent);
            _pinTargets = new NativeArray<float3>(columns, Allocator.Persistent);

            for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                    _invMass[y * columns + x] = y == 0 ? 0f : 1f;

            BuildConstraints();
            _capsules = new NativeArray<CapsuleColliderData>(Mathf.Max(1, limbCapsules.Length), Allocator.Persistent);
            BuildMesh();
            _initialized = true;
            SettleImmediate();
        }

        void DisposeBuffers()
        {
            if (_pos.IsCreated) _pos.Dispose();
            if (_prev.IsCreated) _prev.Dispose();
            if (_vel.IsCreated) _vel.Dispose();
            if (_invMass.IsCreated) _invMass.Dispose();
            if (_pinTargets.IsCreated) _pinTargets.Dispose();
            if (_constraints.IsCreated) _constraints.Dispose();
            if (_capsules.IsCreated) _capsules.Dispose();
            if (_mesh != null) { Destroy(_mesh); _mesh = null; }
            _initialized = false;
        }

        void BuildConstraints()
        {
            float dx = width / Mathf.Max(1, columns - 1);
            float dy = length / Mathf.Max(1, rows - 1);
            float diag = Mathf.Sqrt(dx * dx + dy * dy);
            var list = new List<DistanceConstraint>(columns * rows * 5);

            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++)
                {
                    int idx = y * columns + x;
                    // Vertical structural link (always active, including hair strand mode).
                    if (y + 1 < rows)
                        list.Add(new DistanceConstraint { i = idx, j = idx + columns, restLength = dy, compliance = stretchCompliance });
                    if (y + 2 < rows)
                        list.Add(new DistanceConstraint { i = idx, j = idx + columns * 2, restLength = dy * 2f, compliance = bendCompliance });

                    if (strandMode) continue;

                    // Horizontal & shear links for fabric meshes (trunks, robes, towels).
                    if (x + 1 < columns)
                        list.Add(new DistanceConstraint { i = idx, j = idx + 1, restLength = dx, compliance = stretchCompliance });
                    if (x + 2 < columns)
                        list.Add(new DistanceConstraint { i = idx, j = idx + 2, restLength = dx * 2f, compliance = bendCompliance });
                    if (x + 1 < columns && y + 1 < rows)
                    {
                        list.Add(new DistanceConstraint { i = idx, j = idx + columns + 1, restLength = diag, compliance = stretchCompliance * 2f });
                        list.Add(new DistanceConstraint { i = idx + 1, j = idx + columns, restLength = diag, compliance = stretchCompliance * 2f });
                    }
                }
            }

            _constraints = new NativeArray<DistanceConstraint>(list.Count, Allocator.Persistent);
            for (int i = 0; i < list.Count; i++) _constraints[i] = list[i];
        }

        void BuildMesh()
        {
            int n = ParticleCount;
            _vertices = new Vector3[n * 2];
            _normals = new Vector3[n * 2];
            var uvs = new Vector2[n * 2];
            var tris = new int[(columns - 1) * (rows - 1) * 12];
            int t = 0;
            for (int y = 0; y < rows - 1; y++)
            {
                for (int x = 0; x < columns - 1; x++)
                {
                    int a = y * columns + x, b = a + 1, c = a + columns, d = c + 1;
                    tris[t++] = a; tris[t++] = b; tris[t++] = c;
                    tris[t++] = b; tris[t++] = d; tris[t++] = c;
                    tris[t++] = n + a; tris[t++] = n + c; tris[t++] = n + b;
                    tris[t++] = n + b; tris[t++] = n + c; tris[t++] = n + d;
                }
            }
            for (int i = 0; i < n; i++)
            {
                var uv = new Vector2((i % columns) / (float)Mathf.Max(1, columns - 1), 1f - (i / columns) / (float)Mathf.Max(1, rows - 1));
                uvs[i] = uv;
                uvs[n + i] = uv;
            }
            _mesh = new Mesh { name = "BurstXpbdCloth" };
            _mesh.MarkDynamic();
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.uv = uvs;
            _mesh.triangles = tris;
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        float3 ReadPin(int x)
        {
            float u = x / (float)Mathf.Max(1, columns - 1);
            if (pins.Length >= 2)
            {
                float f = u * (pins.Length - 1);
                int idx = Mathf.Min((int)f, pins.Length - 2);
                if (pins[idx] != null && pins[idx + 1] != null)
                    return Vector3.Lerp(pins[idx].position, pins[idx + 1].position, f - idx);
            }
            Transform root = pins.Length >= 1 && pins[0] != null ? pins[0] : transform;
            return root.position + root.right * ((u - 0.5f) * width);
        }

        /// <summary>Snaps all cloth particles into a calm vertical rest drape beneath the pins.</summary>
        public void SettleImmediate()
        {
            if (!_initialized) return;
            float dy = length / Mathf.Max(1, rows - 1);
            for (int x = 0; x < columns; x++)
            {
                float3 top = ReadPin(x);
                _pinTargets[x] = top;
                for (int y = 0; y < rows; y++)
                {
                    int idx = y * columns + x;
                    float3 p = top + new float3(0f, -y * dy, 0f);
                    _pos[idx] = p;
                    _prev[idx] = p;
                    _vel[idx] = float3.zero;
                }
            }
            _lastAnchor = _pinTargets[0];
            _settled = true;
            UploadMesh();
        }

        /// <summary>Advances the Burst XPBD solver by <paramref name="dt"/> seconds (callable in tests).</summary>
        public void StepSimulation(float dt)
        {
            if (!_initialized || dt <= 0f) return;
            for (int x = 0; x < columns; x++) _pinTargets[x] = ReadPin(x);

            if (!_settled || math.distance(_pinTargets[0], _lastAnchor) > teleportThreshold)
            {
                SettleImmediate();
                return;
            }
            _lastAnchor = _pinTargets[0];

            int activeCapsules = 0;
            for (int i = 0; i < limbCapsules.Length; i++)
            {
                BoneCapsule c = limbCapsules[i];
                if (c.startBone == null) continue;
                float3 a = c.startBone.position;
                float3 b = c.endBone != null ? (float3)c.endBone.position : a + new float3(0f, -0.15f, 0f);
                _capsules[activeCapsules++] = new CapsuleColliderData { a = a, b = b, radius = Mathf.Max(0.02f, c.radius) };
            }

            float clampedDt = Mathf.Min(dt, 1f / 30f);
            float gust = 0.7f + 0.3f * Mathf.Sin(Time.time * 2.1f);
            var job = new XpbdStepJob
            {
                pos = _pos,
                prev = _prev,
                vel = _vel,
                invMass = _invMass,
                pinTargets = _pinTargets,
                constraints = _constraints,
                capsules = _capsules,
                capsuleCount = activeCapsules,
                columns = columns,
                substeps = substeps,
                dt = clampedDt,
                gravity = new float3(0f, -gravity, 0f),
                wind = (float3)arenaDraft * gust,
                drag = linearDrag,
            };
            job.Run();
            UploadMesh();
        }

        void LateUpdate() => StepSimulation(Time.deltaTime);

        void UploadMesh()
        {
            int n = ParticleCount;
            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;
            for (int i = 0; i < n; i++)
            {
                Vector3 lp = worldToLocal.MultiplyPoint3x4(_pos[i]);
                _vertices[i] = lp;
                _vertices[n + i] = lp;
            }
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++)
                {
                    int idx = y * columns + x;
                    int x0 = Mathf.Max(0, x - 1), x1 = Mathf.Min(columns - 1, x + 1);
                    int y0 = Mathf.Max(0, y - 1), y1 = Mathf.Min(rows - 1, y + 1);
                    Vector3 dx = _vertices[y * columns + x1] - _vertices[y * columns + x0];
                    Vector3 dy = _vertices[y1 * columns + x] - _vertices[y0 * columns + x];
                    Vector3 normal = Vector3.Cross(dy, dx);
                    normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.forward;
                    _normals[idx] = normal;
                    _normals[n + idx] = -normal;
                }
            }
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.RecalculateBounds();
        }

        [BurstCompile]
        struct XpbdStepJob : IJob
        {
            public NativeArray<float3> pos;
            public NativeArray<float3> prev;
            public NativeArray<float3> vel;
            [ReadOnly] public NativeArray<float> invMass;
            [ReadOnly] public NativeArray<float3> pinTargets;
            [ReadOnly] public NativeArray<DistanceConstraint> constraints;
            [ReadOnly] public NativeArray<CapsuleColliderData> capsules;
            public int capsuleCount;
            public int columns;
            public int substeps;
            public float dt;
            public float3 gravity;
            public float3 wind;
            public float drag;

            public void Execute()
            {
                float h = dt / math.max(1, substeps);
                float invH = 1f / math.max(1e-5f, h);
                float invH2 = invH * invH;
                float damp = math.saturate(1f - drag * h);
                int n = pos.Length;

                for (int s = 0; s < substeps; s++)
                {
                    // 1. Semi-implicit Euler prediction
                    for (int i = 0; i < n; i++)
                    {
                        prev[i] = pos[i];
                        if (invMass[i] <= 0f)
                        {
                            pos[i] = pinTargets[i % columns];
                            vel[i] = float3.zero;
                            continue;
                        }
                        float3 v = (vel[i] + (gravity + wind) * h) * damp;
                        vel[i] = v;
                        pos[i] += v * h;
                    }

                    // 2. XPBD distance + bend constraints
                    for (int c = 0; c < constraints.Length; c++)
                    {
                        DistanceConstraint con = constraints[c];
                        float w1 = invMass[con.i];
                        float w2 = invMass[con.j];
                        float wSum = w1 + w2;
                        if (wSum <= 0f) continue;

                        float3 delta = pos[con.i] - pos[con.j];
                        float dist = math.length(delta);
                        if (dist < 1e-6f) continue;
                        float C = dist - con.restLength;
                        float alpha = con.compliance * invH2;
                        float lambda = -C / (wSum + alpha);
                        float3 corr = (delta / dist) * lambda;
                        if (w1 > 0f) pos[con.i] += corr * w1;
                        if (w2 > 0f) pos[con.j] -= corr * w2;
                    }

                    // 3. Capsule limb collision projection (MuJoCo thighs, arms, torso)
                    for (int i = 0; i < n; i++)
                    {
                        if (invMass[i] <= 0f) continue;
                        float3 p = pos[i];
                        for (int k = 0; k < capsuleCount; k++)
                        {
                            CapsuleColliderData cap = capsules[k];
                            float3 ab = cap.b - cap.a;
                            float ab2 = math.dot(ab, ab);
                            float t = ab2 > 1e-6f ? math.saturate(math.dot(p - cap.a, ab) / ab2) : 0f;
                            float3 closest = cap.a + ab * t;
                            float3 diff = p - closest;
                            float d2 = math.dot(diff, diff);
                            float r = cap.radius;
                            if (d2 < r * r)
                            {
                                float d = math.sqrt(math.max(d2, 1e-8f));
                                p = closest + (diff / d) * r;
                            }
                        }
                        pos[i] = p;
                        vel[i] = (p - prev[i]) * invH;
                    }
                }
            }
        }
    }
}
