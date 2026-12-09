using System;
using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// How one kind of contact sounds (2026-11-25): the modes of what was struck and the slap of the contact, and
    /// how the measured contact maps onto them. Force (the solver's impulse over the first 50 ms of the touch, N s,
    /// as SimBus.Hit and FloorImpact carry it) picks how hard a body to play, which is lower, longer and brighter
    /// in its upper modes the harder it is, and how loud; speed (the glove's at first touch, m/s, from Hit and
    /// Block) picks the contact's crack, which is brighter, louder and higher the faster it arrived.
    /// </summary>
    [Serializable]
    public class ModalContactSet
    {
        [Header("What was struck")]
        public ModalMode[] modes = new ModalMode[0];
        [Tooltip("Seconds of the rendered body.")]
        public float length = 0.3f;
        [Tooltip("Mode frequencies times this, soft to hard: a harder hit sinks lower.")]
        public Vector2 sink = new Vector2(1.08f, 0.88f);
        [Tooltip("Mode decays times this, soft to hard: a harder hit rings longer.")]
        public Vector2 decayScale = new Vector2(0.8f, 1.3f);
        [Tooltip("How far the upper modes come up at full force (0 none, 1 the top mode doubled): brightness from force.")]
        [Range(0f, 2f)] public float brightnessTilt = 0.6f;
        [Tooltip("Random spread of each mode's frequency between variants, a share.")]
        [Range(0f, 0.2f)] public float detune = 0.04f;

        [Header("The contact")]
        [Tooltip("Seconds the surfaces are in contact, soft to hard (padding crushed): the slap lasts about twice that.")]
        public Vector2 contactSeconds = new Vector2(0.006f, 0.014f);
        [Tooltip("The slap: band-pass centre (Hz), Q and level.")]
        public float slapHz = 2000f, slapQ = 1.1f, slapGain = 0.55f;
        [Tooltip("The crack laid over it by speed: centre (Hz) at no speed (it climbs to 1.5x at full), and seconds long.")]
        public float crackHz = 5000f, crackSeconds = 0.006f;
        [Tooltip("Short noisy rattles after the hit at full force (sprung boards under the canvas, a nose's cartilage).")]
        [Range(0, 12)] public int rattles;
        public float rattleHz = 420f;

        [Header("Flesh (2026-12-09, ContactSynth)")]
        [Tooltip("The sharpest any mode may ring (its Q): flesh soaks a ring up in a few cycles (2-6), bone a little longer, sprung boards far longer. A mode's decay is cut to this.")]
        [Range(1f, 60f)] public float maxQ = 6f;
        [Tooltip("How much of what drives the modes is noise rather than the smooth force pulse: near 1 a broadband thud with a hint of pitch, near 0 a struck tone.")]
        [Range(0f, 1f)] public float noiseMix = 0.75f;
        [Tooltip("How far above their rest pitch the modes start (tissue stiffens as it is crushed) before falling back over the contact, a share at full force.")]
        [Range(0f, 0.5f)] public float glide = 0.15f;
        [Tooltip("How much sweat is heard on it: spray and crackle, times the bout's wetness. 0 for leather and canvas.")]
        [Range(0f, 2f)] public float wetGain = 1f;
        [Tooltip("Teeth snapped shut by the blow: how many bony clicks, a few milliseconds after the contact.")]
        [Range(0, 3)] public int clacks;
        public float clackHz = 3200f, clackGain = 0.5f;
        [Tooltip("A heavy shot on a body is felt as much as heard: a low thump under it above this force (0..1, 1 none).")]
        [Range(0f, 1f)] public float subFrom = 0.7f;

        [Header("Measured contact to sound")]
        [Tooltip("Impulse (N s) from which the body is heard at its softest, and at which it is at its hardest.")]
        public Vector2 forceRange = new Vector2(2f, 22f);
        [Tooltip("Contact speed (m/s) from which the crack is heard, and at which it is as bright as it gets.")]
        public Vector2 speedRange = new Vector2(2f, 9f);
        [Tooltip("The body's volume, softest to hardest.")]
        public Vector2 bodyVolume = new Vector2(0.4f, 1f);
        [Tooltip("The crack's volume, slowest to fastest.")]
        public Vector2 crackVolume = new Vector2(0.05f, 0.45f);
        [Tooltip("The crack's playback pitch, slowest to fastest.")]
        public Vector2 crackPitch = new Vector2(0.9f, 1.25f);
        [Tooltip("The body's playback pitch, slowest to fastest contact (a quick one rings a touch higher).")]
        public Vector2 bodyPitch = new Vector2(0.97f, 1.04f);

        /// <summary>A skull at the forehead: high, short modes, a bone's Q.</summary>
        public static ModalContactSet Head() => new ModalContactSet
        {
            modes = new[] { new ModalMode(190f, 0.55f, 0.07f), new ModalMode(410f, 0.45f, 0.05f), new ModalMode(870f, 0.25f, 0.03f), new ModalMode(1450f, 0.12f, 0.02f) },
            length = 0.28f, slapHz = 2600f, crackHz = 5200f, maxQ = 8f, noiseMix = 0.65f, glide = 0.12f,
        };

        /// <summary>The chin and jaw: a bony knock with the teeth snapping shut a beat after it.</summary>
        public static ModalContactSet Jaw() => new ModalContactSet
        {
            modes = new[] { new ModalMode(240f, 0.5f, 0.05f), new ModalMode(560f, 0.45f, 0.035f), new ModalMode(1150f, 0.3f, 0.02f), new ModalMode(2300f, 0.12f, 0.012f) },
            length = 0.26f, slapHz = 2800f, crackHz = 5600f, maxQ = 9f, noiseMix = 0.6f, glide = 0.1f,
            clacks = 2, clackHz = 3400f, clackGain = 0.55f, brightnessTilt = 0.8f,
        };

        /// <summary>The nose: soft cartilage over bone, a wet, squashy crunch with little ring.</summary>
        public static ModalContactSet Nose() => new ModalContactSet
        {
            modes = new[] { new ModalMode(300f, 0.6f, 0.03f), new ModalMode(720f, 0.35f, 0.02f), new ModalMode(1600f, 0.2f, 0.012f) },
            length = 0.24f, slapHz = 2200f, slapQ = 0.9f, crackHz = 4600f, maxQ = 3f, noiseMix = 0.9f, glide = 0.25f,
            rattles = 5, rattleHz = 2100f, wetGain = 1.6f, subFrom = 0.85f,
        };

        /// <summary>The temple: thin bone at the side of the skull, hard, short and bright.</summary>
        public static ModalContactSet Temple() => new ModalContactSet
        {
            modes = new[] { new ModalMode(260f, 0.45f, 0.04f), new ModalMode(640f, 0.45f, 0.03f), new ModalMode(1500f, 0.3f, 0.018f), new ModalMode(2900f, 0.15f, 0.01f) },
            length = 0.22f, slapHz = 3000f, crackHz = 6000f, maxQ = 10f, noiseMix = 0.55f, glide = 0.08f, brightnessTilt = 0.9f,
            contactSeconds = new Vector2(0.005f, 0.011f),
        };

        /// <summary>A chest and belly: a low, longer cavity thud.</summary>
        public static ModalContactSet Torso() => new ModalContactSet
        {
            modes = new[] { new ModalMode(68f, 0.9f, 0.16f), new ModalMode(112f, 0.6f, 0.12f), new ModalMode(185f, 0.35f, 0.07f), new ModalMode(320f, 0.15f, 0.04f) },
            length = 0.42f, slapHz = 1700f, crackHz = 4200f, brightnessTilt = 0.4f, maxQ = 5f, noiseMix = 0.8f, glide = 0.18f,
            subFrom = 0.6f,
        };

        /// <summary>The liver and the floating ribs: a deep, dull, swallowed thud, the trunk's lows damped harder still.</summary>
        public static ModalContactSet Liver() => new ModalContactSet
        {
            modes = new[] { new ModalMode(55f, 1f, 0.18f), new ModalMode(92f, 0.7f, 0.12f), new ModalMode(150f, 0.3f, 0.06f), new ModalMode(260f, 0.1f, 0.03f) },
            length = 0.46f, slapHz = 1400f, slapGain = 0.45f, crackHz = 3600f, brightnessTilt = 0.25f, maxQ = 4f, noiseMix = 0.85f,
            glide = 0.2f, contactSeconds = new Vector2(0.008f, 0.018f), subFrom = 0.5f,
        };

        /// <summary>A forearm or shoulder in the way: thin padding on bone, a mid knock, neither the guard's pop nor a body's thud.</summary>
        public static ModalContactSet Arm() => new ModalContactSet
        {
            modes = new[] { new ModalMode(160f, 0.6f, 0.05f), new ModalMode(380f, 0.45f, 0.03f), new ModalMode(900f, 0.2f, 0.015f) },
            length = 0.24f, slapHz = 1500f, slapGain = 0.5f, crackHz = 3800f, maxQ = 5f, noiseMix = 0.75f, glide = 0.12f,
            wetGain = 0.6f, subFrom = 1f, forceRange = new Vector2(1f, 18f), bodyVolume = new Vector2(0.3f, 0.85f),
        };

        /// <summary>Padding on padding: a dull pop, little top.</summary>
        public static ModalContactSet GloveOnGlove() => new ModalContactSet
        {
            modes = new[] { new ModalMode(240f, 0.6f, 0.05f), new ModalMode(520f, 0.25f, 0.03f) },
            length = 0.22f, contactSeconds = new Vector2(0.008f, 0.016f), slapHz = 650f, slapQ = 0.9f, slapGain = 0.7f,
            crackHz = 3000f, crackSeconds = 0.003f, detune = 0.06f, brightnessTilt = 0.3f,
            forceRange = new Vector2(1f, 16f), bodyVolume = new Vector2(0.35f, 0.9f), crackVolume = new Vector2(0.03f, 0.3f),
            crackPitch = new Vector2(1.0f, 1.2f), bodyPitch = new Vector2(0.97f, 1.03f),
            maxQ = 4f, noiseMix = 0.7f, glide = 0.06f, wetGain = 0.3f, subFrom = 1f,
        };

        /// <summary>Sprung boards under foam and canvas: a low boom and a rattle of the boards.</summary>
        public static ModalContactSet Canvas() => new ModalContactSet
        {
            modes = new[] { new ModalMode(58f, 1f, 0.25f), new ModalMode(93f, 0.7f, 0.17f), new ModalMode(147f, 0.4f, 0.09f) },
            length = 0.9f, sink = new Vector2(1.04f, 0.94f), decayScale = new Vector2(0.75f, 1.3f), detune = 0.05f,
            contactSeconds = new Vector2(0.01f, 0.025f), slapHz = 900f, slapQ = 0.8f, slapGain = 0.45f,
            crackHz = 1800f, crackSeconds = 0.01f, rattles = 8, rattleHz = 420f, brightnessTilt = 0.3f,
            forceRange = new Vector2(5f, 120f), speedRange = new Vector2(0.5f, 5f),
            bodyVolume = new Vector2(0.12f, 1f), crackVolume = new Vector2(0.03f, 0.25f),
            crackPitch = new Vector2(0.9f, 1.1f), bodyPitch = new Vector2(0.97f, 1.03f),
            maxQ = 18f, noiseMix = 0.35f, glide = 0.04f, wetGain = 0f, subFrom = 0.4f,
        };
    }
}
