using System;
using System.Collections.Generic;
using UnityEngine;

namespace PoBox.Fx
{
    /// <summary>
    /// Puts the owner's skinned mesh on a physics rig: every frame, each mapped bone of the mesh's skeleton
    /// is placed where its physics link is. After PoDecath's binder, with one addition.
    ///
    /// The addition is the first step of <see cref="Bind"/>. A binder that simply remembers each bone's
    /// offset from its link assumes the mesh and the rig start in the same pose. The rig always starts with
    /// arms straight out and legs straight down; the mesh starts however its author left it (the zombie
    /// rests with its arms by its sides and its feet apart). So before any offset is taken, each limb bone
    /// of the mesh is turned to point the way the rig's link points. Unmapped bones (fingers, neck, head,
    /// toes) follow their parents.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class SkinBinder : MonoBehaviour
    {
        [Serializable]
        public struct BoneMap { public string body; public string bone; }

        /// <summary>Turn <c>bone</c> so that it points at <c>towardBone</c> the way <c>body</c> points at <c>towardBody</c>.</summary>
        [Serializable]
        public struct Aim { public string bone, towardBone, body, towardBody; }

        [Tooltip("The object the physics links live under.")]
        public Transform rigRoot;
        public GameObject skin;
        [Tooltip("Physics body name -> skeleton bone name.")]
        public List<BoneMap> map = new List<BoneMap>();
        [Tooltip("Limb bones to straighten onto the rig before binding, parents before children.")]
        public List<Aim> aims = new List<Aim>();
        [Tooltip("Turns the mesh, which faces +Z as imported, to face the rig's forward (+X). Only used if the skeleton cannot say which way it stands.")]
        public Vector3 skinRootEuler = new Vector3(0f, 90f, 0f);
        [Tooltip("Uniform scale for the mesh. 0 = size it to the rig's legs.")]
        public float skinScale = 0f;
        [Tooltip("Curl unmapped finger bones into a closed boxing fist at bind time.")]
        public bool curlFingers = true;

        struct Link { public Transform body, bone; public Quaternion rotOffset; public Vector3 posOffset; public bool isArm; }
        struct Clavicle { public Transform bone, armBody; public Quaternion restLocalRot; public Vector3 restLocalPos, restDirLocal; public float restLen; }
        struct TwistBone { public Transform bone, refA, refB; public Quaternion restLocalRot, restRelRot; public Vector3 axisInRefA, twistAxisLocal; public float weight; }
        readonly List<Link> _links = new List<Link>();
        readonly List<Clavicle> _clavicles = new List<Clavicle>();
        readonly List<TwistBone> _twists = new List<TwistBone>();
        public bool IsBound => _links.Count > 0;
        public float FittedScale { get; private set; } = 1f;
        public bool FingersCurled { get; private set; }
        public int TwistBoneCount => _twists.Count;

        // Bound in Awake, before anything has moved: the rig is then still in the pose it was built in.
        void Awake()
        {
            if (skin == null || rigRoot == null)
            {
                Debug.LogWarning($"[SkinBinder] missing {(skin == null ? "skin" : "rigRoot")} reference on {name}; mesh will stay in rest pose.", this);
                return;
            }
            if (!IsBound) Bind();
        }

        public void Bind()
        {
            _links.Clear();
            _clavicles.Clear();
            _twists.Clear();
            FingersCurled = false;
            if (rigRoot == null || skin == null) return;

            skin.transform.SetParent(rigRoot, false);
            skin.transform.localPosition = Vector3.zero;
            skin.transform.localRotation = Quaternion.Euler(skinRootEuler);
            skin.transform.localScale = Vector3.one;
            // An idle clip would pose the same bones this drives; the physics is the only thing allowed to.
            foreach (Animator animator in skin.GetComponentsInChildren<Animator>(true)) animator.enabled = false;

            var bodies = new Dictionary<string, Transform>();
            foreach (Transform t in rigRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t.IsChildOf(skin.transform)) continue;
                if (!bodies.ContainsKey(t.name)) bodies[t.name] = t;
                // A body of the MuJoCo plugin carries its corner in its name (a_thigh_l); the maps do not.
                if (t.name.Length > 2 && t.name[1] == '_' && !bodies.ContainsKey(t.name.Substring(2))) bodies[t.name.Substring(2)] = t;
            }
            var bones = new Dictionary<string, Transform>();
            foreach (Transform t in skin.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones[t.name] = t;

            var pairs = new List<(Transform body, Transform bone)>();
            foreach (BoneMap m in map)
            {
                if (!bodies.TryGetValue(m.body, out Transform body) || !bones.TryGetValue(m.bone, out Transform bone))
                {
                    Debug.LogWarning($"[SkinBinder] could not bind body '{m.body}' to bone '{m.bone}' on {name}.", this);
                    continue;
                }
                pairs.Add((body, bone));
            }
            if (pairs.Count == 0) return;

            // 0. Stand the mesh the way the rig stands. Which way a file calls up and which way its figure
            // faces is its exporter's business (the zombie, by way of FBX and Blender, arrives lying on its
            // back), so it is read off the skeleton: up is hips to shoulders, left is right limb to left limb.
            // Snapped to whole axes, because that is all an exporter's convention ever is, and anything
            // finer would be this figure's slouch, which is not to be straightened out of it.
            var boneOf = new Dictionary<string, Transform>();
            foreach (BoneMap m in map)
                if (bones.TryGetValue(m.bone, out Transform mapped)) boneOf[m.body] = mapped;
            if (boneOf.TryGetValue("thigh_l", out Transform thighL) && boneOf.TryGetValue("thigh_r", out Transform thighR) &&
                boneOf.TryGetValue("upper_arm_l", out Transform armL) && boneOf.TryGetValue("upper_arm_r", out Transform armR))
            {
                skin.transform.localRotation = Quaternion.identity;
                Transform root = skin.transform;
                Vector3 up = Snap(root.InverseTransformDirection(0.5f * (armL.position + armR.position) - 0.5f * (thighL.position + thighR.position)));
                Vector3 left = Snap(root.InverseTransformDirection(thighL.position - thighR.position + armL.position - armR.position));
                // The rig's up is +Y and, looking along +X, its left is +Z.
                if (Mathf.Abs(Vector3.Dot(up, left)) < 0.5f) root.localRotation = Quaternion.Inverse(Quaternion.LookRotation(left, up));
                else root.localRotation = Quaternion.Euler(skinRootEuler);
            }

            // 1. Straighten the mesh's limbs onto the rig's.
            foreach (Aim a in aims)
            {
                if (!bones.TryGetValue(a.bone, out Transform bone) || !bones.TryGetValue(a.towardBone, out Transform toBone)) continue;
                if (!bodies.TryGetValue(a.body, out Transform body) || !bodies.TryGetValue(a.towardBody, out Transform toBody)) continue;
                Vector3 has = toBone.position - bone.position, wants = toBody.position - body.position;
                if (has.sqrMagnitude < 1e-8f || wants.sqrMagnitude < 1e-8f) continue;
                bone.rotation = Quaternion.FromToRotation(has, wants) * bone.rotation;
            }

            // 2. Size it. Limb lengths do not depend on the pose, so the aimed bones are what is measured.
            float s = skinScale;
            if (s <= 0f)
            {
                float rig = 0f, mesh = 0f;
                foreach (Aim a in aims)
                {
                    if (!bones.TryGetValue(a.bone, out Transform bone) || !bones.TryGetValue(a.towardBone, out Transform toBone)) continue;
                    if (!bodies.TryGetValue(a.body, out Transform body) || !bodies.TryGetValue(a.towardBody, out Transform toBody)) continue;
                    rig += Vector3.Distance(body.position, toBody.position);
                    mesh += Vector3.Distance(bone.position, toBone.position);
                }
                s = mesh > 1e-4f ? Mathf.Clamp(rig / mesh, 0.01f, 200f) : 1f;
            }
            FittedScale = s;
            skin.transform.localScale = Vector3.one * s;

            // 3. Remember where each bone sits relative to its link, record unmapped clavicle parents for
            //    deltoid continuity, and curl unmapped fingers into a closed boxing fist.
            var mappedBones = new HashSet<Transform>();
            foreach ((Transform body, Transform bone) in pairs)
            {
                mappedBones.Add(bone);
                Quaternion inv = Quaternion.Inverse(body.rotation);
                // Only the rotation offset is kept from the mesh; the bone sits on the link's own origin.
                // The joints are the same joints, and a position offset taken across two differently
                // proportioned rest poses would stretch the limb.
                bool isArm = body.name.EndsWith("upper_arm_l") || body.name.EndsWith("upper_arm_r")
                          || body.name.EndsWith("forearm_l") || body.name.EndsWith("forearm_r");
                _links.Add(new Link { body = body, bone = bone, rotOffset = inv * bone.rotation, posOffset = Vector3.zero, isArm = isArm });
            }

            foreach ((Transform body, Transform bone) in pairs)
            {
                if (!body.name.EndsWith("upper_arm_l") && !body.name.EndsWith("upper_arm_r")) continue;
                Transform parent = bone.parent;
                if (parent == null || mappedBones.Contains(parent) || bone.localPosition.sqrMagnitude < 1e-6f) continue;
                string pn = parent.name.ToLowerInvariant();
                if (!pn.Contains("shoulder") && !pn.Contains("clavicle")) continue;
                _clavicles.Add(new Clavicle
                {
                    bone = parent,
                    armBody = body,
                    restLocalRot = parent.localRotation,
                    restLocalPos = parent.localPosition,
                    restDirLocal = bone.localPosition.normalized,
                    restLen = bone.localPosition.magnitude,
                });
            }

            BindTwistBones(pairs, mappedBones);

            if (curlFingers) FingersCurled = CurlFingers(bones, mappedBones);

            // 4. Everything above the mapped bones rides on the pelvis. Some skeletons hang the pelvis and
            // the spine side by side under a hip bone that nothing here maps (Character Creator's do); left
            // where it was, that bone holds its share of the belly at the spot the fighter was built on while
            // the rest of the body walks away, and the mesh stretches across the ring like toffee.
            _carrier = pairs[0].body;
            Quaternion carrierInv = Quaternion.Inverse(_carrier.rotation);
            _rootRot = carrierInv * skin.transform.rotation;
            _rootPos = carrierInv * (skin.transform.position - pairs[0].bone.position);

            foreach (SkinnedMeshRenderer smr in skin.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.updateWhenOffscreen = true;
        }

        static Vector3 Snap(Vector3 v)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
            if (x >= y && x >= z) return new Vector3(Mathf.Sign(v.x), 0f, 0f);
            return y >= z ? new Vector3(0f, Mathf.Sign(v.y), 0f) : new Vector3(0f, 0f, Mathf.Sign(v.z));
        }

        Transform _carrier;
        Quaternion _rootRot;
        Vector3 _rootPos;
        /// <summary>When true (e.g. boxer hidden off-ring after walking out), skips LateUpdate bone posing.</summary>
        public bool Paused { get; set; }

        void LateUpdate()
        {
            if (Paused) return;
            if (_carrier != null && skin != null)
                skin.transform.SetPositionAndRotation(_carrier.position + _carrier.rotation * _rootPos, _carrier.rotation * _rootRot);

            // Pose trunk/legs first so unmapped clavicles inherit the live chest transform before aiming at the arms.
            for (int i = 0; i < _links.Count; i++)
            {
                Link l = _links[i];
                if (l.isArm || l.body == null || l.bone == null) continue;
                l.bone.SetPositionAndRotation(l.body.position + l.body.rotation * l.posOffset, l.body.rotation * l.rotOffset);
            }

            PoseClavicles();

            for (int i = 0; i < _links.Count; i++)
            {
                Link l = _links[i];
                if (!l.isArm || l.body == null || l.bone == null) continue;
                l.bone.SetPositionAndRotation(l.body.position + l.body.rotation * l.posOffset, l.body.rotation * l.rotOffset);
            }

            PoseTwistBones();
        }

        void BindTwistBones(List<(Transform body, Transform bone)> pairs, HashSet<Transform> mappedBones)
        {
            foreach (string s in new[] { "l", "r" })
            {
                Transform upperBody = null, foreBody = null, upperBone = null, foreBone = null;
                foreach ((Transform body, Transform bone) in pairs)
                {
                    if (body.name.EndsWith("upper_arm_" + s)) { upperBody = body; upperBone = bone; }
                    else if (body.name.EndsWith("forearm_" + s)) { foreBody = body; foreBone = bone; }
                }
                if (upperBody == null || foreBody == null || upperBone == null || foreBone == null) continue;

                Vector3 limbWorld = foreBody.position - upperBody.position;
                if (limbWorld.sqrMagnitude < 1e-6f) continue;
                limbWorld.Normalize();
                Quaternion restRel = Quaternion.Inverse(upperBody.rotation) * foreBody.rotation;
                Vector3 axisInRefA = upperBody.InverseTransformDirection(limbWorld).normalized;

                var added = new HashSet<Transform>();
                foreach (Transform root in new[] { upperBone, foreBone })
                {
                    bool isUpper = root == upperBone;
                    foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    {
                        if (t == root || mappedBones.Contains(t) || !added.Add(t)) continue;
                        string tn = t.name.ToLowerInvariant();
                        if (!tn.Contains("twist")) continue;
                        Vector3 localAxis = t.InverseTransformDirection(limbWorld);
                        localAxis = localAxis.sqrMagnitude > 1e-6f ? localAxis.normalized : Vector3.up;
                        float weight = tn.EndsWith("02") ? 0.65f : 0.35f;
                        if (isUpper) weight = -weight;
                        _twists.Add(new TwistBone
                        {
                            bone = t,
                            refA = upperBody,
                            refB = foreBody,
                            restLocalRot = t.localRotation,
                            restRelRot = restRel,
                            axisInRefA = axisInRefA,
                            twistAxisLocal = localAxis,
                            weight = weight,
                        });
                    }
                }
            }
        }

        void PoseTwistBones()
        {
            for (int i = 0; i < _twists.Count; i++)
            {
                TwistBone t = _twists[i];
                if (t.bone == null || t.refA == null || t.refB == null) continue;
                Quaternion delta = Quaternion.Inverse(t.restRelRot) * (Quaternion.Inverse(t.refA.rotation) * t.refB.rotation);
                Vector3 qv = new Vector3(delta.x, delta.y, delta.z);
                Vector3 proj = Vector3.Project(qv, t.axisInRefA);
                Quaternion twist = new Quaternion(proj.x, proj.y, proj.z, delta.w);
                float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
                if (mag <= 1e-5f) continue;
                twist.x /= mag; twist.y /= mag; twist.z /= mag; twist.w /= mag;
                twist.ToAngleAxis(out float ang, out Vector3 ax);
                if (ang > 180f) ang -= 360f;
                float signed = Vector3.Dot(ax, t.axisInRefA) >= 0f ? ang : -ang;
                signed = Mathf.Clamp(signed * t.weight, -55f, 55f);
                t.bone.localRotation = t.restLocalRot * Quaternion.AngleAxis(signed, t.twistAxisLocal);
            }
        }

        void PoseClavicles()
        {
            for (int i = 0; i < _clavicles.Count; i++)
            {
                Clavicle c = _clavicles[i];
                if (c.bone == null || c.armBody == null) continue;
                c.bone.localRotation = c.restLocalRot;
                c.bone.localPosition = c.restLocalPos;

                Vector3 targetWorld = c.armBody.position - c.bone.position;
                if (targetWorld.sqrMagnitude > 1e-6f)
                {
                    Vector3 curDir = c.bone.TransformDirection(c.restDirLocal);
                    Quaternion delta = Quaternion.FromToRotation(curDir, targetWorld.normalized);
                    delta.ToAngleAxis(out float ang, out Vector3 axis);
                    if (ang > 180f) ang -= 360f;
                    ang = Mathf.Clamp(ang, -24f, 24f);
                    if (axis.sqrMagnitude > 1e-6f && Mathf.Abs(ang) > 0.01f)
                        c.bone.rotation = Quaternion.AngleAxis(ang, axis) * c.bone.rotation;
                }

                Vector3 tipWorld = c.bone.TransformPoint(c.restDirLocal * c.restLen);
                Vector3 gap = c.armBody.position - tipWorld;
                if (gap.sqrMagnitude > 1e-8f)
                {
                    Vector3 clampedGap = Vector3.ClampMagnitude(gap, 0.022f);
                    c.bone.position += clampedGap;
                }
            }
        }

        static bool CurlFingers(Dictionary<string, Transform> bones, HashSet<Transform> mappedBones)
        {
            bool left = CurlHand(bones, mappedBones, isLeft: true);
            bool right = CurlHand(bones, mappedBones, isLeft: false);
            return left || right;
        }

        static Transform FindBone(Dictionary<string, Transform> bones, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
                if (bones.TryGetValue(names[i], out Transform t)) return t;
            return null;
        }

        static bool CurlHand(Dictionary<string, Transform> bones, HashSet<Transform> mappedBones, bool isLeft)
        {
            string side = isLeft ? "Left" : "Right";
            string s = isLeft ? "l" : "r";
            Transform indexProx = FindBone(bones, side + "IndexProximal", side + "HandIndex1", "index_01_" + s);
            Transform littleProx = FindBone(bones, side + "LittleProximal", side + "PinkyProximal", side + "HandPinky1", "pinky_01_" + s);
            if (indexProx == null || littleProx == null || mappedBones.Contains(indexProx) || mappedBones.Contains(littleProx))
                return false;

            Vector3 across = isLeft ? (indexProx.position - littleProx.position) : (littleProx.position - indexProx.position);
            if (across.sqrMagnitude < 1e-8f) return false;
            Vector3 curlAxis = across.normalized;

            (string[] prox, string[] inter, string[] dist)[] fingerSets =
            {
                (
                    new[] { side + "IndexProximal", side + "HandIndex1", "index_01_" + s },
                    new[] { side + "IndexIntermediate", side + "HandIndex2", "index_02_" + s },
                    new[] { side + "IndexDistal", side + "HandIndex3", "index_03_" + s }
                ),
                (
                    new[] { side + "MiddleProximal", side + "HandMiddle1", "middle_01_" + s },
                    new[] { side + "MiddleIntermediate", side + "HandMiddle2", "middle_02_" + s },
                    new[] { side + "MiddleDistal", side + "HandMiddle3", "middle_03_" + s }
                ),
                (
                    new[] { side + "RingProximal", side + "HandRing1", "ring_01_" + s },
                    new[] { side + "RingIntermediate", side + "HandRing2", "ring_02_" + s },
                    new[] { side + "RingDistal", side + "HandRing3", "ring_03_" + s }
                ),
                (
                    new[] { side + "LittleProximal", side + "PinkyProximal", side + "HandPinky1", "pinky_01_" + s },
                    new[] { side + "LittleIntermediate", side + "PinkyIntermediate", side + "HandPinky2", "pinky_02_" + s },
                    new[] { side + "LittleDistal", side + "PinkyDistal", side + "HandPinky3", "pinky_03_" + s }
                ),
            };

            bool curledAny = false;
            foreach (var (proxNames, interNames, distNames) in fingerSets)
            {
                Transform prox = FindBone(bones, proxNames);
                Transform inter = FindBone(bones, interNames);
                Transform dist = FindBone(bones, distNames);
                bool twoBone = dist == null;
                float proxDeg = twoBone ? 86f : 78f;
                float interDeg = twoBone ? 96f : 88f;
                if (prox != null && !mappedBones.Contains(prox)) { prox.rotation = Quaternion.AngleAxis(proxDeg, curlAxis) * prox.rotation; curledAny = true; }
                if (inter != null && !mappedBones.Contains(inter)) { inter.rotation = Quaternion.AngleAxis(interDeg, curlAxis) * inter.rotation; curledAny = true; }
                if (dist != null && !mappedBones.Contains(dist)) { dist.rotation = Quaternion.AngleAxis(55f, curlAxis) * dist.rotation; curledAny = true; }
            }

            Transform thumbProx = FindBone(bones, side + "ThumbProximal", side + "HandThumb1", "thumb_01_" + s);
            Transform thumbInter = FindBone(bones, side + "ThumbIntermediate", side + "HandThumb2", "thumb_02_" + s);
            Transform thumbDist = FindBone(bones, side + "ThumbDistal", side + "HandThumb3", "thumb_03_" + s);
            Transform middleProx = FindBone(bones, side + "MiddleProximal", side + "HandMiddle1", "middle_01_" + s);
            if (thumbProx != null && !mappedBones.Contains(thumbProx))
            {
                thumbProx.rotation = Quaternion.AngleAxis(50f, curlAxis) * thumbProx.rotation;
                if (middleProx != null)
                {
                    Vector3 palmNormal = Vector3.Cross(curlAxis, (middleProx.position - thumbProx.position).normalized);
                    if (palmNormal.sqrMagnitude > 1e-4f)
                        thumbProx.rotation = Quaternion.AngleAxis(34f, palmNormal.normalized) * thumbProx.rotation;
                }
                curledAny = true;
            }
            if (thumbInter != null && !mappedBones.Contains(thumbInter))
            {
                thumbInter.rotation = Quaternion.AngleAxis(58f, curlAxis) * thumbInter.rotation;
                curledAny = true;
            }
            if (thumbDist != null && !mappedBones.Contains(thumbDist))
            {
                thumbDist.rotation = Quaternion.AngleAxis(45f, curlAxis) * thumbDist.rotation;
                curledAny = true;
            }
            return curledAny;
        }
    }
}
