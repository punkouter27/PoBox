using UnityEngine;

namespace PoBox.Fx
{
    /// <summary>
    /// Real-time per-vertex viscoelastic + viscoplastic soft-body mesh simulator for the heavy punching bag
    /// (zero PhysX, zero MuJoCo parity drift). Replaces the rigid low-poly capsule visual mesh with a smooth
    /// high-tessellation capsule and runs coupled spring-damper + slow-recovering plastic dent simulation so
    /// every punch caves the leather inward with a volume-preserving bulge rim and realistic concave shadows.
    /// </summary>
    [DisallowMultipleComponent]
    public class SoftbodyBagMesh : MonoBehaviour
    {
        [Header("Soft-body leather physics")]
        [Tooltip("Elastic spring restoring stiffness (1/s^2).")]
        public float stiffness = 135f;
        [Tooltip("Velocity damping coefficient (1/s).")]
        public float damping = 13.5f;
        [Tooltip("Laplacian neighbor coupling across the leather surface so dents ripple smoothly.")]
        public float neighborCoupling = 26f;
        [Tooltip("Fraction of impact depth retained as a slow-recovering leather crease/dent.")]
        [Range(0f, 0.7f)] public float plasticRetention = 0.52f;
        [Tooltip("Rate (1/s) at which the lingering plastic leather dent relaxes back to smooth.")]
        public float plasticRecovery = 0.42f;
        [Tooltip("Maximum inward dent depth (metres) to prevent self-intersection through the bag core.")]
        public float maxDentMeters = 0.095f;
        [Tooltip("Volume-preserving outward bulge ratio around the crater perimeter.")]
        public float rimBulgeRatio = 0.28f;

        const int RadialSegments = 36;
        const int BodyRings = 28;
        const int CapRings = 6;

        MeshFilter _filter;
        Mesh _mesh;
        Vector3[] _restPos;
        Vector3[] _restNorm;
        Vector3[] _livePos;
        // Per-vertex 1D radial/normal displacement (negative = dented inward, positive = rim bulge),
        // velocity, and lingering plastic dent offset.
        float[] _disp;
        float[] _vel;
        float[] _plastic;
        float[] _laplacian;
        int _ringCount;
        int _stride;
        float _radius;
        float _halfHeight;
        bool _initialized;
        bool _sleeping = true;

        public bool Initialized => _initialized;
        public float PeakCurrentDent { get; private set; }

        /// <summary>Builds a high-resolution deformable capsule matching the MuJoCo bag geom dimensions.</summary>
        public void InitializeCapsule(MeshFilter targetFilter, float radius, float halfLength)
        {
            if (targetFilter == null) return;
            // Disable MuJoCo's MjMeshFilter on this geom so its first Update() does not destroy our deformable mesh!
            if (targetFilter.GetComponent("MjMeshFilter") is Behaviour mjMeshFilter)
                mjMeshFilter.enabled = false;
            _filter = targetFilter;
            _radius = Mathf.Max(0.08f, radius);
            _halfHeight = Mathf.Max(0.15f, halfLength);

            // Preserve the visual renderer's world scale by building in the filter's local space.
            Vector3 lossy = targetFilter.transform.lossyScale;
            float invX = Mathf.Abs(lossy.x) > 1e-4f ? 1f / lossy.x : 1f;
            float invY = Mathf.Abs(lossy.y) > 1e-4f ? 1f / lossy.y : 1f;
            float invZ = Mathf.Abs(lossy.z) > 1e-4f ? 1f / lossy.z : 1f;

            _stride = RadialSegments + 1;
            _ringCount = CapRings + BodyRings + CapRings + 1;
            int vertCount = _ringCount * _stride;

            _restPos = new Vector3[vertCount];
            _restNorm = new Vector3[vertCount];
            _livePos = new Vector3[vertCount];
            _disp = new float[vertCount];
            _vel = new float[vertCount];
            _plastic = new float[vertCount];
            _laplacian = new float[vertCount];
            var uvs = new Vector2[vertCount];

            // Build smooth capsule along local Y (Unity capsule axis).
            for (int r = 0; r < _ringCount; r++)
            {
                float ringRadius, yWorld, nyWorld, vCoord;
                if (r < CapRings)
                {
                    // Bottom hemisphere: -pi/2 -> 0
                    float t = r / (float)CapRings;
                    float phi = Mathf.Lerp(-Mathf.PI * 0.5f, 0f, t);
                    ringRadius = _radius * Mathf.Cos(phi);
                    yWorld = -_halfHeight + _radius * Mathf.Sin(phi);
                    nyWorld = Mathf.Sin(phi);
                    vCoord = t * 0.15f;
                }
                else if (r <= CapRings + BodyRings)
                {
                    // Cylindrical main striking surface
                    float t = (r - CapRings) / (float)BodyRings;
                    ringRadius = _radius;
                    yWorld = Mathf.Lerp(-_halfHeight, _halfHeight, t);
                    nyWorld = 0f;
                    vCoord = 0.15f + t * 0.70f;
                }
                else
                {
                    // Top hemisphere: 0 -> +pi/2
                    float t = (r - CapRings - BodyRings) / (float)CapRings;
                    float phi = Mathf.Lerp(0f, Mathf.PI * 0.5f, t);
                    ringRadius = _radius * Mathf.Cos(phi);
                    yWorld = _halfHeight + _radius * Mathf.Sin(phi);
                    nyWorld = Mathf.Sin(phi);
                    vCoord = 0.85f + t * 0.15f;
                }

                float horizNorm = Mathf.Sqrt(Mathf.Max(0f, 1f - nyWorld * nyWorld));
                for (int s = 0; s < _stride; s++)
                {
                    float u = s / (float)RadialSegments;
                    float theta = u * Mathf.PI * 2f;
                    float cx = Mathf.Cos(theta);
                    float sz = Mathf.Sin(theta);

                    int idx = r * _stride + s;
                    var pos = new Vector3(ringRadius * cx * invX, yWorld * invY, ringRadius * sz * invZ);
                    var nrm = new Vector3(horizNorm * cx, nyWorld, horizNorm * sz).normalized;
                    _restPos[idx] = pos;
                    _livePos[idx] = pos;
                    _restNorm[idx] = nrm;
                    uvs[idx] = new Vector2(u * 2f, vCoord * 2f);
                }
            }

            var tris = new int[(_ringCount - 1) * RadialSegments * 6];
            int ti = 0;
            for (int r = 0; r < _ringCount - 1; r++)
            {
                for (int s = 0; s < RadialSegments; s++)
                {
                    int a = r * _stride + s;
                    int b = a + 1;
                    int c = (r + 1) * _stride + s;
                    int d = c + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            }

            if (_mesh != null) Destroy(_mesh);
            _mesh = new Mesh { name = "SoftbodyHeavyBag" };
            _mesh.MarkDynamic();
            _mesh.vertices = _livePos;
            _mesh.normals = _restNorm;
            _mesh.uv = uvs;
            _mesh.triangles = tris;
            _mesh.RecalculateBounds();
            _filter.sharedMesh = _mesh;
            _initialized = true;
            _sleeping = true;
        }

        void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
                _mesh = null;
            }
        }

        /// <summary>Clears all dents and restores the bag to its smooth rest shape.</summary>
        public void ResetBag()
        {
            if (!_initialized || _mesh == null) return;
            System.Array.Clear(_disp, 0, _disp.Length);
            System.Array.Clear(_vel, 0, _vel.Length);
            System.Array.Clear(_plastic, 0, _plastic.Length);
            System.Array.Copy(_restPos, _livePos, _restPos.Length);
            _mesh.vertices = _livePos;
            _mesh.normals = _restNorm;
            PeakCurrentDent = 0f;
            _sleeping = true;
        }

        /// <summary>
        /// Applies a punch impact to the heavy bag at <paramref name="worldPoint"/> traveling along <paramref name="worldVelocityDir"/>,
        /// caving the struck leather deeply inward with a volume-preserving perimeter bulge and lingering leather dent.
        /// </summary>
        public void ApplyPunchImpact(Vector3 worldPoint, Vector3 worldVelocityDir, float speedMetersPerSec, float footprintRadius = 0.14f)
        {
            if (!_initialized || _filter == null) return;
            Transform tr = _filter.transform;
            Vector3 localPt = tr.InverseTransformPoint(worldPoint);
            Vector3 localInward = worldVelocityDir.sqrMagnitude > 1e-4f
                ? tr.InverseTransformDirection(worldVelocityDir).normalized
                : -localPt.normalized;

            float strength = Mathf.Clamp01((speedMetersPerSec - 0.8f) / 5.5f);
            float peakDepth = Mathf.Lerp(0.036f, maxDentMeters, strength);
            float r2 = Mathf.Max(0.04f, footprintRadius) * Mathf.Max(0.04f, footprintRadius);
            float maxR2 = r2 * 4.8f;

            for (int i = 0; i < _restPos.Length; i++)
            {
                Vector3 delta = _restPos[i] - localPt;
                // Convert local delta back to approximate world metres so scale never skews crater radius.
                Vector3 worldDelta = Vector3.Scale(delta, tr.lossyScale);
                float d2 = worldDelta.sqrMagnitude;
                if (d2 > maxR2) continue;

                float facing = Mathf.Clamp01(Vector3.Dot(_restNorm[i], -localInward) * 0.75f + 0.35f);
                if (facing <= 0.05f) continue;

                float u2 = d2 / r2;
                float crater = Mathf.Exp(-u2 * 1.15f);
                float rim = rimBulgeRatio * u2 * Mathf.Exp(-u2 * 0.88f);
                float profile = crater - rim; // positive = cave inward, negative = bulge outward

                // Immediate inward velocity kick + immediate dent + lingering viscoplastic leather crease.
                float deltaDent = -peakDepth * profile * facing;
                _disp[i] = Mathf.Clamp(_disp[i] + deltaDent * 0.55f, -maxDentMeters, maxDentMeters * 0.35f);
                _vel[i] += deltaDent * 12.5f;
                if (profile > 0f)
                {
                    float addPlastic = -peakDepth * profile * facing * plasticRetention;
                    _plastic[i] = Mathf.Clamp(_plastic[i] + addPlastic, -maxDentMeters * 0.55f, 0f);
                }
            }
            _sleeping = false;
        }

        /// <summary>
        /// Continuously molds the leather surface around a glove pressing into the bag in real time
        /// (handles follow-through and pushes smoothly without instantaneous pop-in).
        /// </summary>
        public void PressGloveContact(Vector3 gloveWorldPos, float gloveRadius)
        {
            if (!_initialized || _filter == null) return;
            Transform tr = _filter.transform;
            Vector3 localGlove = tr.InverseTransformPoint(gloveWorldPos);
            Vector3 lossy = tr.lossyScale;

            // Quick reject if glove is far outside the bag's horizontal reach.
            float horizDist = new Vector2(localGlove.x * lossy.x, localGlove.z * lossy.z).magnitude;
            if (horizDist > _radius + gloveRadius + 0.05f) return;

            float contactR = gloveRadius + 0.03f;
            float contactR2 = contactR * contactR;
            bool touched = false;

            for (int i = 0; i < _restPos.Length; i++)
            {
                Vector3 dWorld = Vector3.Scale(_restPos[i] - localGlove, lossy);
                float d2 = dWorld.sqrMagnitude;
                if (d2 >= contactR2) continue;

                float d = Mathf.Sqrt(d2);
                float pen = (contactR - d) * 0.85f;
                float target = -Mathf.Min(maxDentMeters, pen);
                if (target < _disp[i])
                {
                    _disp[i] = Mathf.Lerp(_disp[i], target, 0.55f);
                    _plastic[i] = Mathf.Min(_plastic[i], target * plasticRetention * 0.7f);
                    touched = true;
                }
            }
            if (touched) _sleeping = false;
        }

        void LateUpdate()
        {
            if (!_initialized || _sleeping || _filter == null || _mesh == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.025f);
            if (dt <= 0f) return;

            int n = _restPos.Length;
            // Compute 4-neighbor Laplacian on the capsule grid for true surface-wave propagation.
            for (int r = 1; r < _ringCount - 1; r++)
            {
                int row = r * _stride;
                for (int s = 0; s < RadialSegments; s++)
                {
                    int idx = row + s;
                    int left = row + (s == 0 ? RadialSegments - 1 : s - 1);
                    int right = row + (s + 1 == RadialSegments ? 0 : s + 1);
                    float avg = 0.25f * (_disp[idx - _stride] + _disp[idx + _stride] + _disp[left] + _disp[right]);
                    _laplacian[idx] = avg - _disp[idx];
                }
                // Seam column mirrors column 0 so the capsule never tears along UV seam.
                _laplacian[row + RadialSegments] = _laplacian[row];
            }

            Vector3 lossy = _filter.transform.lossyScale;
            float invX = Mathf.Abs(lossy.x) > 1e-4f ? 1f / lossy.x : 1f;
            float invY = Mathf.Abs(lossy.y) > 1e-4f ? 1f / lossy.y : 1f;
            float invZ = Mathf.Abs(lossy.z) > 1e-4f ? 1f / lossy.z : 1f;

            float peak = 0f;
            float energy = 0f;
            float plasticDecayStep = Mathf.Exp(-plasticRecovery * dt);

            for (int i = 0; i < n; i++)
            {
                _plastic[i] *= plasticDecayStep;
                // Spring restores toward the slowly-recovering plastic rest shape (_plastic[i]).
                float accel = -stiffness * (_disp[i] - _plastic[i]) - damping * _vel[i] + neighborCoupling * _laplacian[i];
                _vel[i] += accel * dt;
                _disp[i] = Mathf.Clamp(_disp[i] + _vel[i] * dt, -maxDentMeters, maxDentMeters * 0.35f);

                float absD = Mathf.Abs(_disp[i]);
                if (absD > peak) peak = absD;
                energy += absD + Mathf.Abs(_vel[i]) * 0.05f;

                Vector3 nm = _restNorm[i];
                float d = _disp[i];
                _livePos[i] = new Vector3(
                    _restPos[i].x + nm.x * d * invX,
                    _restPos[i].y + nm.y * d * invY,
                    _restPos[i].z + nm.z * d * invZ);
            }

            // Ensure UV seam matches column 0 exactly.
            for (int r = 0; r < _ringCount; r++)
            {
                int row = r * _stride;
                _disp[row + RadialSegments] = _disp[row];
                _vel[row + RadialSegments] = _vel[row];
                _plastic[row + RadialSegments] = _plastic[row];
                _livePos[row + RadialSegments] = _livePos[row];
            }

            PeakCurrentDent = peak;
            _mesh.vertices = _livePos;
            _mesh.RecalculateNormals();

            if (energy < 0.002f && peak < 0.0003f)
            {
                ResetBag();
            }
        }
    }
}
