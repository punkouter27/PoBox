using UnityEngine;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Where on a boxer a punch landed, for its sound (2026-12-09). The simulation says which link was struck (head,
    /// trunk, arm); this reads the contact point in the struck boxer's own frame (forward towards its opponent, right,
    /// up) to say which part of it: a chin sounds nothing like a forehead, nor a liver like a chest. Pure, so it can be
    /// tested without a scene.
    /// </summary>
    public static class ContactZones
    {
        /// <summary>Below the head's centre by more than this, metres: the chin and jaw.</summary>
        public const float JawBelow = 0.045f;
        /// <summary>To the side of the head's centre by more than this, metres: the temple.</summary>
        public const float TempleSide = 0.06f;
        /// <summary>The nose: ahead of the centre by more than this, within <see cref="NoseHalfWidth"/> of the midline and under <see cref="NoseAbove"/> (above it, the forehead).</summary>
        public const float NoseAhead = 0.05f, NoseHalfWidth = 0.035f, NoseAbove = 0.03f;
        /// <summary>The liver and floating ribs: below the trunk's centre by more than <see cref="LiverBelow"/>, or out to the side by <see cref="RibSide"/>.</summary>
        public const float LiverBelow = 0.05f, RibSide = 0.11f;
        /// <summary>Within this of one of the defender's gloves, metres: the punch was taken on the glove, not the arm.</summary>
        public const float GloveReach = 0.13f;

        /// <summary>
        /// The contact kind for a punch on <paramref name="zone"/>; <paramref name="local"/> is the contact point
        /// relative to the struck link's centre in the defender's frame (x right, y up, z forward, metres);
        /// <paramref name="onGlove"/> whether it was within <see cref="GloveReach"/> of one of the defender's gloves.
        /// </summary>
        public static ContactKind Classify(PartKind zone, bool clean, Vector3 local, bool onGlove)
        {
            if (!clean || zone == PartKind.UpperArm || zone == PartKind.Forearm)
                return onGlove || (zone != PartKind.UpperArm && zone != PartKind.Forearm) ? ContactKind.GloveOnGlove : ContactKind.Arm;
            if (zone == PartKind.Head)
            {
                if (local.y < -JawBelow) return ContactKind.Jaw;
                if (local.z > NoseAhead && Mathf.Abs(local.x) < NoseHalfWidth && local.y < NoseAbove) return ContactKind.Nose;
                if (Mathf.Abs(local.x) > TempleSide) return ContactKind.Temple;
                return ContactKind.Head;
            }
            // The trunk: the liver sits low on the right of the one hit (and a hook to the left floating ribs sounds alike).
            if (local.y < -LiverBelow && local.x > 0f) return ContactKind.Liver;
            if (Mathf.Abs(local.x) > RibSide) return ContactKind.Liver;
            return ContactKind.Torso;
        }

        /// <summary>
        /// <paramref name="point"/> relative to <paramref name="centre"/> in a boxer's frame: z towards
        /// <paramref name="facing"/> (flattened), y up, x to its right.
        /// </summary>
        public static Vector3 Local(Vector3 point, Vector3 centre, Vector3 facing)
        {
            Vector3 fwd = new Vector3(facing.x, 0f, facing.z);
            fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 d = point - centre;
            return new Vector3(Vector3.Dot(d, right), d.y, Vector3.Dot(d, fwd));
        }

        /// <summary>
        /// The contact kind of a hit, read from the scene: its link, where on it, and whether it met a glove. A boxer
        /// without its body wired reads as the link alone (head or trunk).
        /// </summary>
        public static ContactKind Of(in HitEvent e)
        {
            Fighter v = e.victim;
            if (v == null) return e.zone == PartKind.Head ? ContactKind.Head : e.clean ? ContactKind.Torso : ContactKind.GloveOnGlove;
            Vector3 facing = v.opponent != null ? v.opponent.HeadPosition - v.HeadPosition : v.transform.forward;
            Vector3 centre = e.zone == PartKind.Head ? v.HeadPosition
                : v.torso != null ? v.torso.transform.position : v.transform.position + Vector3.up * 1.2f;
            bool onGlove = false;
            if (v.boxer != null)
                for (int h = 0; h < 2 && !onGlove; h++) onGlove = (v.boxer.GlovePosition(h) - e.point).sqrMagnitude < GloveReach * GloveReach;
            return Classify(e.zone, e.clean, Local(e.point, centre, facing), onGlove);
        }

        /// <summary>The flesh kinds: a punch that a body takes (and that knocks breath out of a trunk).</summary>
        public static bool IsTrunk(ContactKind k) => k == ContactKind.Torso || k == ContactKind.Liver;

        /// <summary>A kind on the head.</summary>
        public static bool IsHead(ContactKind k) => k == ContactKind.Head || k == ContactKind.Jaw || k == ContactKind.Nose || k == ContactKind.Temple;
    }
}
