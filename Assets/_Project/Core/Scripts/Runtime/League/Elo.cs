using System;

namespace PoBox.League
{
    /// <summary>
    /// The ladder's arithmetic, apart from any scene or save: base 1200, K 32 (owner's spec, 2026-12-02; the ladder
    /// started at 1000 before, and <see cref="LeagueStore"/> moves those saves up by 200, so every gap is kept).
    ///
    /// Deterministic: the same ratings and score give the same result, bit for bit, on every run. The change is rounded
    /// to <see cref="Decimals"/> places before it is applied, so a rating that went through a save (single precision)
    /// rates the same as one that did not. Zero-sum: what one side gains the other loses, exactly.
    /// </summary>
    public static class Elo
    {
        public const double Base = 1200.0;
        public const double K = 32.0;
        /// <summary>Places a change is rounded to (well inside a float's precision at ratings of a few thousand).</summary>
        public const int Decimals = 3;

        /// <summary>The chance A beats B on rating alone, in [0, 1].</summary>
        public static double Expected(double a, double b)
        {
            Finite(a, nameof(a));
            Finite(b, nameof(b));
            return 1.0 / (1.0 + Math.Pow(10.0, (b - a) / 400.0));
        }

        /// <summary>A's change for one result: <paramref name="scoreA"/> 1 a win, 0.5 a draw, 0 a loss (any value in [0, 1]).</summary>
        public static double Change(double a, double b, double scoreA, double k = K)
        {
            if (double.IsNaN(scoreA) || scoreA < 0.0 || scoreA > 1.0)
                throw new ArgumentOutOfRangeException(nameof(scoreA), scoreA, "a score is 0 (loss), 0.5 (draw) or 1 (win)");
            if (double.IsNaN(k) || double.IsInfinity(k) || k < 0.0)
                throw new ArgumentOutOfRangeException(nameof(k), k, "K is a finite number, 0 or more");
            return Math.Round(k * (scoreA - Expected(a, b)), Decimals, MidpointRounding.ToEven);
        }

        /// <summary>Both ratings after one result; B's change is exactly minus A's.</summary>
        public static (double a, double b) Rate(double a, double b, double scoreA, double k = K)
        {
            double d = Change(a, b, scoreA, k);
            return (a + d, b - d);
        }

        static void Finite(double r, string name)
        {
            if (double.IsNaN(r) || double.IsInfinity(r))
                throw new ArgumentOutOfRangeException(name, r, "a rating is a finite number");
        }
    }
}
