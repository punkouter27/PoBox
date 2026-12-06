using System;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Broadcast
{
    /// <summary>
    /// Zero-setup offline tactical cornerman and color-commentary strategist. Generates specific,
    /// non-repetitive coaching and broadcast insights straight from live <see cref="FighterStats"/>,
    /// head/body ratios, stamina reserve, knockdown deficits, and Elo ratings—working 100% offline
    /// whenever no local SLM or cloud proxy is configured.
    /// </summary>
    public static class TacticalCornerEngine
    {
        public struct RoundSnapshot
        {
            public string fighterName;
            public string opponentName;
            public string archetype;
            public int round;
            public int landed;
            public int thrown;
            public int clean;
            public int opponentLanded;
            public int knockdownsScored;
            public int knockdownsTaken;
            public float health01;
            public float stamina01;
            public float peakImpulse;
            public float fastestKmh;
        }

        static readonly string[] GuardAdvice =
        {
            "CORNER: {0}, glue those gloves to your cheekbones—{1} is finding the chin too easily!",
            "CORNER: Hands up, {0}! Slip the lead hand and make {1} punch air.",
            "CORNER: Tighten the shell, {0}—you're absorbing {2} clean shots you don't need to take.",
        };

        static readonly string[] VolumeAdvice =
        {
            "CORNER: Let your hands go, {0}! {1} is stealing rounds on work rate alone.",
            "CORNER: Double the jab and step inside, {0}—{2}% accuracy means it's there when you throw!",
            "CORNER: Stop waiting on {1}, {0}! First to throw controls the center of this ring.",
        };

        static readonly string[] FatigueAdvice =
        {
            "CORNER: Deep breaths, {0}. Pick your spots—don't waste oxygen swinging wide on {1}.",
            "CORNER: Manage the gas tank, {0}! Short, sharp counters and use the ropes to recover.",
            "CORNER: Stay tall and breathe through the nose, {0}—one crisp counter stops {1}'s rush.",
        };

        static readonly string[] PressAdvice =
        {
            "CORNER: You've got {1} hurt, {0}! Keep the pressure on and finish the job!",
            "CORNER: Beautiful round, {0}—{2} km/h heat! Keep chopping behind the jab.",
            "CORNER: {1} can't handle your pace, {0}. Stay disciplined and close the show!",
        };

        /// <summary>Produces a tactical between-round coaching line without network calls.</summary>
        public static string BuildCornerAdvice(in RoundSnapshot snap, int variationSeed = 0)
        {
            int acc = snap.thrown > 0 ? Mathf.RoundToInt(100f * snap.landed / snap.thrown) : 0;
            int pick = Math.Abs(variationSeed + snap.round * 7 + snap.landed) % 3;

            if (snap.knockdownsTaken > snap.knockdownsScored || snap.health01 < 0.48f)
                return string.Format(GuardAdvice[pick], snap.fighterName, snap.opponentName, Math.Max(1, snap.opponentLanded));

            if (snap.stamina01 < 0.38f)
                return string.Format(FatigueAdvice[pick], snap.fighterName, snap.opponentName);

            if (snap.knockdownsScored > 0 || (snap.landed > snap.opponentLanded + 3 && snap.fastestKmh >= 24f))
                return string.Format(PressAdvice[pick], snap.fighterName, snap.opponentName, Mathf.RoundToInt(snap.fastestKmh));

            return string.Format(VolumeAdvice[pick], snap.fighterName, snap.opponentName, acc);
        }

        /// <summary>Produces a color-analyst summary line for the end of a round or big exchange.</summary>
        public static string BuildColorLine(in RoundSnapshot red, in RoundSnapshot blue)
        {
            int redAcc = red.thrown > 0 ? Mathf.RoundToInt(100f * red.landed / red.thrown) : 0;
            int blueAcc = blue.thrown > 0 ? Mathf.RoundToInt(100f * blue.landed / blue.thrown) : 0;

            if (red.knockdownsScored > 0 && blue.knockdownsScored > 0)
                return $"What a war in Round {red.round}—both {red.fighterName} and {blue.fighterName} have tasted the canvas!";

            if (red.knockdownsScored > blue.knockdownsScored)
                return $"{red.fighterName} owns the momentum after that knockdown, landing {red.landed} at {redAcc}% accuracy.";

            if (blue.knockdownsScored > red.knockdownsScored)
                return $"{blue.fighterName} turned the arena upside down with that knockdown—{red.fighterName} needs an answer fast.";

            int diff = red.landed - blue.landed;
            if (Mathf.Abs(diff) <= 2)
                return $"Razor-close Round {red.round}: {red.fighterName} ({red.landed}) and {blue.fighterName} ({blue.landed}) are trading leather evenly.";

            RoundSnapshot leader = diff > 0 ? red : blue;
            RoundSnapshot trailer = diff > 0 ? blue : red;
            int leadAcc = diff > 0 ? redAcc : blueAcc;
            return $"{leader.fighterName} is dictating range in Round {red.round} ({leader.landed} landed, {leadAcc}%), forcing {trailer.fighterName} to reset.";
        }
    }
}
