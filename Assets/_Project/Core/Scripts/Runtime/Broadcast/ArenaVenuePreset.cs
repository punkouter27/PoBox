using System;
using UnityEngine;

namespace PoBox.Broadcast
{
    public enum VenueTier { UndergroundGym = 0, RooftopRing = 1, NeonStreetCage = 2, VegasPpvArena = 3, WorldTitleStadium = 4 }

    /// <summary>
    /// Parametric venue definition ("PCG" rule preset) controlling palette, crowd size, lighting
    /// atmosphere, and spline-placed arena banners/trusses for <see cref="ParametricArenaGenerator"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "PoBox/Arena Venue Preset", fileName = "VenuePreset")]
    public class ArenaVenuePreset : ScriptableObject
    {
        [Serializable]
        public struct Spec
        {
            public string venueName;
            public VenueTier tier;
            public int seed;
            public Color canvasTint;
            public Color apronColor;
            public Color ropeColor;
            public Color ambientColor;
            public Color keyLightTint;
            public float keyLightMultiplier;
            public float fogDensity;
            public int crowdTiers;
            public float firstCrowdRadius;
            public int bannerCount;
        }

        public Spec spec = DefaultFor(VenueTier.VegasPpvArena);

        /// <summary>Built-in procedural specs so venues work immediately without hand-authored assets.</summary>
        public static Spec DefaultFor(VenueTier tier)
        {
            switch (tier)
            {
                case VenueTier.UndergroundGym:
                    return new Spec
                    {
                        venueName = "UNDERGROUND GYM",
                        tier = tier,
                        seed = 101,
                        canvasTint = new Color(0.76f, 0.72f, 0.65f),
                        apronColor = new Color(0.18f, 0.16f, 0.15f),
                        ropeColor = new Color(0.82f, 0.78f, 0.70f),
                        ambientColor = new Color(0.16f, 0.14f, 0.12f),
                        keyLightTint = new Color(1.0f, 0.90f, 0.75f),
                        keyLightMultiplier = 0.88f,
                        fogDensity = 0.028f,
                        crowdTiers = 3,
                        firstCrowdRadius = 5.4f,
                        bannerCount = 4,
                    };
                case VenueTier.RooftopRing:
                    return new Spec
                    {
                        venueName = "ROOFTOP RING",
                        tier = tier,
                        seed = 202,
                        canvasTint = new Color(0.82f, 0.85f, 0.90f),
                        apronColor = new Color(0.14f, 0.20f, 0.30f),
                        ropeColor = new Color(0.92f, 0.25f, 0.22f),
                        ambientColor = new Color(0.12f, 0.16f, 0.26f),
                        keyLightTint = new Color(0.92f, 0.96f, 1.0f),
                        keyLightMultiplier = 1.05f,
                        fogDensity = 0.014f,
                        crowdTiers = 4,
                        firstCrowdRadius = 5.8f,
                        bannerCount = 6,
                    };
                case VenueTier.NeonStreetCage:
                    return new Spec
                    {
                        venueName = "NEON STREET ARENA",
                        tier = tier,
                        seed = 303,
                        canvasTint = new Color(0.22f, 0.24f, 0.30f),
                        apronColor = new Color(0.08f, 0.06f, 0.14f),
                        ropeColor = new Color(0.18f, 0.92f, 0.98f),
                        ambientColor = new Color(0.14f, 0.08f, 0.24f),
                        keyLightTint = new Color(0.96f, 0.85f, 1.0f),
                        keyLightMultiplier = 1.12f,
                        fogDensity = 0.032f,
                        crowdTiers = 5,
                        firstCrowdRadius = 5.6f,
                        bannerCount = 8,
                    };
                case VenueTier.WorldTitleStadium:
                    return new Spec
                    {
                        venueName = "WORLD TITLE STADIUM",
                        tier = tier,
                        seed = 505,
                        canvasTint = new Color(0.90f, 0.92f, 0.96f),
                        apronColor = new Color(0.09f, 0.11f, 0.18f),
                        ropeColor = new Color(0.95f, 0.78f, 0.25f),
                        ambientColor = new Color(0.22f, 0.23f, 0.28f),
                        keyLightTint = new Color(1.0f, 0.97f, 0.92f),
                        keyLightMultiplier = 1.25f,
                        fogDensity = 0.022f,
                        crowdTiers = 12,
                        firstCrowdRadius = 6.6f,
                        bannerCount = 12,
                    };
                default:
                    return new Spec
                    {
                        venueName = "VEGAS PPV ARENA",
                        tier = VenueTier.VegasPpvArena,
                        seed = 404,
                        canvasTint = new Color(0.86f, 0.87f, 0.90f),
                        apronColor = new Color(0.12f, 0.14f, 0.22f),
                        ropeColor = new Color(0.88f, 0.88f, 0.90f),
                        ambientColor = new Color(0.20f, 0.20f, 0.24f),
                        keyLightTint = new Color(1.0f, 0.96f, 0.90f),
                        keyLightMultiplier = 1.10f,
                        fogDensity = 0.024f,
                        crowdTiers = 8,
                        firstCrowdRadius = 6.2f,
                        bannerCount = 8,
                    };
            }
        }
    }
}
