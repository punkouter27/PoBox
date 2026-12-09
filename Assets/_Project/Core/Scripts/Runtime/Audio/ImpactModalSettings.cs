using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// The modal impact sounds, data-driven (2026-11-25): one <see cref="ModalContactSet"/> per kind of contact
    /// (head, torso, glove on glove, canvas). <see cref="ImpactSynth.BuildModal"/> renders each set's banks at
    /// load (bodies by force, cracks by speed); <see cref="AudioDirector"/> picks and scales them from the contact
    /// SimBus reports (impulse N s and glove speed m/s, both measured from MuJoCo's contact). A new asset starts
    /// from the values the synthesised punches had before (ImpactSynth's Punch, BlockHit, FloorHit).
    /// </summary>
    [CreateAssetMenu(menuName = "PoBox/Audio/Impact Modal Settings", fileName = "ImpactModalSettings")]
    public class ImpactModalSettings : ScriptableObject
    {
        public ModalContactSet head = ModalContactSet.Head();
        public ModalContactSet torso = ModalContactSet.Torso();
        public ModalContactSet gloveOnGlove = ModalContactSet.GloveOnGlove();
        public ModalContactSet canvas = ModalContactSet.Canvas();

        [Header("Where it landed (2026-12-09)")]
        public ModalContactSet jaw = ModalContactSet.Jaw();
        public ModalContactSet nose = ModalContactSet.Nose();
        public ModalContactSet temple = ModalContactSet.Temple();
        public ModalContactSet liver = ModalContactSet.Liver();
        public ModalContactSet arm = ModalContactSet.Arm();

        [Header("Live (2026-12-09)")]
        [Tooltip("Each contact rendered as it happens from its own measured force, speed and place (ContactSynth), not picked from the banks and re-pitched. The banks are still made, for when this is off.")]
        public bool liveSynthesis = true;
        [Tooltip("Hits rendered live in flight at once, per contact kind, before the oldest's clip is reused.")]
        [Range(2, 12)] public int liveVoices = 6;

        [Tooltip("Steps each bank is rendered at: bodies by force, cracks by speed.")]
        [Range(2, 8)] public int levels = 4;
        [Tooltip("Variants a step, so no two hits in a row are the same.")]
        [Range(1, 4)] public int variants = 3;
        [Tooltip("Seed of the variants: the same asset always renders the same sounds.")]
        public int seed = 20261125;
        [Tooltip("Rate the modal banks are rendered at, Hz. A punch carries nothing above 8 kHz, so 22050 halves the memory and the work at load with nothing heard lost.")]
        [Range(8000, 44100)] public int sampleRate = 22050;

        public ModalContactSet For(ContactKind kind)
        {
            switch (kind)
            {
                case ContactKind.Head: return head;
                case ContactKind.Torso: return torso;
                case ContactKind.GloveOnGlove: return gloveOnGlove;
                case ContactKind.Jaw: return jaw;
                case ContactKind.Nose: return nose;
                case ContactKind.Temple: return temple;
                case ContactKind.Liver: return liver;
                case ContactKind.Arm: return arm;
                default: return canvas;
            }
        }
    }
}
