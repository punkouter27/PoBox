using System;
using System.Collections.Generic;

namespace PoBox.Audio
{
    /// <summary>
    /// Loudness and true peak as ITU-R BS.1770-4 measures them (owner's spec 2026-12-02, item 12: every recording
    /// -16 LUFS integrated, at most -1.0 dBTP). Pure: samples in, numbers out.
    ///
    /// Integrated loudness: each channel K-weighted (a high shelf of about +4 dB above 1.5 kHz, then a high-pass at
    /// 38 Hz), mean square over 400 ms blocks every 100 ms, gated at -70 LUFS and then 10 LU under the mean of what
    /// passed, -0.691 + 10 log10 of what is left. Channels weigh 1 each (left, right, centre; a mono file is one).
    /// A line shorter than one block (a grunt) is measured as one block of its own length.
    ///
    /// True peak: the signal oversampled 4x (at 48 kHz; 2x at 96 kHz, as the standard says) through a windowed-sinc
    /// interpolator, and the largest magnitude, in dB. A sample peak under 0 dBFS can still be over it between samples.
    /// </summary>
    public static class Loudness
    {
        public const double BlockSeconds = 0.4, StepSeconds = 0.1, AbsoluteGate = -70.0, RelativeGate = -10.0;

        /// <summary>A biquad (direct form I), a, b normalised by a0.</summary>
        struct Biquad
        {
            public double b0, b1, b2, a1, a2;
            double x1, x2, y1, y2;

            public double Run(double x)
            {
                double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x;
                y2 = y1; y1 = y;
                return y;
            }
        }

        /// <summary>The K-weighting's two stages at a sample rate (the standard's 48 kHz table, worked out for any rate).</summary>
        static (Biquad shelf, Biquad highPass) KWeighting(int rate)
        {
            // Stage 1: the head's high shelf.
            double f0 = 1681.974450955533, g = 3.999843853973347, q = 0.7071752369554196;
            double k = Math.Tan(Math.PI * f0 / rate), vh = Math.Pow(10.0, g / 20.0), vb = Math.Pow(vh, 0.4996667741545416);
            double a0 = 1.0 + k / q + k * k;
            var shelf = new Biquad
            {
                b0 = (vh + vb * k / q + k * k) / a0, b1 = 2.0 * (k * k - vh) / a0, b2 = (vh - vb * k / q + k * k) / a0,
                a1 = 2.0 * (k * k - 1.0) / a0, a2 = (1.0 - k / q + k * k) / a0,
            };
            // Stage 2: the RLB high-pass.
            f0 = 38.13547087602444; q = 0.5003270373238773;
            k = Math.Tan(Math.PI * f0 / rate);
            a0 = 1.0 + k / q + k * k;
            var hp = new Biquad { b0 = 1.0, b1 = -2.0, b2 = 1.0, a1 = 2.0 * (k * k - 1.0) / a0, a2 = (1.0 - k / q + k * k) / a0 };
            return (shelf, hp);
        }

        /// <summary>
        /// Integrated loudness, LUFS, of <paramref name="samples"/> (interleaved, <paramref name="channels"/> of them,
        /// at <paramref name="rate"/> Hz). -infinity for silence, or for nothing above the absolute gate.
        /// </summary>
        public static double Integrated(float[] samples, int channels, int rate)
        {
            if (samples == null || channels < 1 || rate < 8000) throw new ArgumentException("samples, at least one channel, a rate of 8 kHz or more");
            int frames = samples.Length / channels;
            if (frames == 0) return double.NegativeInfinity;

            // K-weighted squares, summed over the channels (each weighs 1), per frame.
            var power = new double[frames];
            for (int c = 0; c < channels; c++)
            {
                var (shelf, hp) = KWeighting(rate);
                for (int i = 0; i < frames; i++)
                {
                    double y = hp.Run(shelf.Run(samples[i * channels + c]));
                    power[i] += y * y;
                }
            }

            int block = (int)Math.Round(BlockSeconds * rate), step = (int)Math.Round(StepSeconds * rate);
            var blocks = new List<double>();
            if (frames < block) blocks.Add(Mean(power, 0, frames));
            else
                for (int start = 0; start + block <= frames; start += step) blocks.Add(Mean(power, start, block));

            double absolute = Gate(blocks, double.NegativeInfinity, AbsoluteGate, out int passed);
            if (passed == 0) return double.NegativeInfinity;
            double relative = Lufs(absolute) + RelativeGate;
            double gated = Gate(blocks, relative, AbsoluteGate, out passed);
            return passed == 0 ? double.NegativeInfinity : Lufs(gated);
        }

        static double Mean(double[] power, int start, int count)
        {
            double s = 0.0;
            for (int i = start; i < start + count; i++) s += power[i];
            return count > 0 ? s / count : 0.0;
        }

        /// <summary>The mean power of the blocks above both gates (LUFS).</summary>
        static double Gate(List<double> blocks, double relative, double absolute, out int passed)
        {
            double s = 0.0;
            passed = 0;
            foreach (double z in blocks)
            {
                double l = Lufs(z);
                if (l <= absolute || l <= relative) continue;
                s += z;
                passed++;
            }
            return passed > 0 ? s / passed : 0.0;
        }

        static double Lufs(double meanSquare) => meanSquare > 0.0 ? -0.691 + 10.0 * Math.Log10(meanSquare) : double.NegativeInfinity;

        const int Taps = 12;   // each side of the interpolation point, per phase

        /// <summary>The largest sample magnitude, in dBFS (-infinity for silence).</summary>
        public static double SamplePeakDb(float[] samples)
        {
            double p = 0.0;
            if (samples != null) foreach (float x in samples) p = Math.Max(p, Math.Abs((double)x));
            return Db(p);
        }

        /// <summary>The true peak, dBTP: the largest magnitude of the signal between its samples too (see the class).</summary>
        public static double TruePeakDb(float[] samples, int channels, int rate)
        {
            if (samples == null || channels < 1) throw new ArgumentException("samples and at least one channel");
            int over = rate >= 176400 ? 1 : rate >= 88200 ? 2 : 4;
            int frames = samples.Length / channels;
            double peak = 0.0;
            // Windowed-sinc kernel for each fractional position j/over, j = 1..over-1 (j = 0 is the sample itself).
            var kernel = new double[over, 2 * Taps];
            for (int j = 1; j < over; j++)
                for (int n = 0; n < 2 * Taps; n++)
                {
                    double t = n - (Taps - 1) - (double)j / over;   // distance from the point to sample n's place
                    double sinc = Math.Abs(t) < 1e-12 ? 1.0 : Math.Sin(Math.PI * t) / (Math.PI * t);
                    double w = 0.5 * (1.0 + Math.Cos(Math.PI * t / (Taps + 0.5)));   // Hann over the span
                    kernel[j, n] = sinc * w;
                }
            for (int c = 0; c < channels; c++)
                for (int i = 0; i < frames; i++)
                {
                    peak = Math.Max(peak, Math.Abs((double)samples[i * channels + c]));
                    for (int j = 1; j < over; j++)
                    {
                        double y = 0.0;
                        for (int n = 0; n < 2 * Taps; n++)
                        {
                            int at = i - (Taps - 1) + n;
                            if (at >= 0 && at < frames) y += kernel[j, n] * samples[at * channels + c];
                        }
                        peak = Math.Max(peak, Math.Abs(y));
                    }
                }
            return Db(peak);
        }

        static double Db(double linear) => linear > 0.0 ? 20.0 * Math.Log10(linear) : double.NegativeInfinity;
    }
}
