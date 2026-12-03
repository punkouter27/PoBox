using System;
using System.Collections.Generic;

namespace PoBox.Audio
{
    /// <summary>
    /// The voice/SFX matrix's delivery standard (owner's spec 2026-12-02, item 12), checked on a recording: named by the
    /// rule (<see cref="CueName"/>), .ogg or .wav, 48 kHz, -16 LUFS integrated (within <see cref="ToleranceLu"/>), true
    /// peak at most -1.0 dBTP (<see cref="Loudness"/>). The editor runs it on every file imported under the Voices
    /// folder and from PoBox/Voices/Check recordings; nothing here touches a file, so the tests can run it on made-up audio.
    /// </summary>
    public static class CueCheck
    {
        public const int Rate = 48000;
        public const double TargetLufs = -16.0, ToleranceLu = 1.0, MaxTruePeakDb = -1.0;

        public struct Report
        {
            public string file;
            public int rate, channels;
            public double seconds, lufs, truePeakDb;
            public List<string> problems;
            public bool Ok => problems == null || problems.Count == 0;

            public override string ToString() =>
                $"{file}: {rate} Hz, {channels} ch, {seconds:0.00} s, {lufs:0.0} LUFS, {truePeakDb:0.0} dBTP" +
                (Ok ? ": ok" : ": " + string.Join("; ", problems));
        }

        /// <summary>Checks <paramref name="samples"/> (interleaved) as the recording <paramref name="file"/>.</summary>
        public static Report Check(string file, float[] samples, int channels, int rate)
        {
            var r = new Report { file = file, rate = rate, channels = channels, problems = new List<string>() };
            string name = CueName.Problem(file);
            if (name != null) r.problems.Add(name);
            if (rate != Rate) r.problems.Add($"{rate} Hz, not {Rate}");
            if (samples == null || channels < 1 || samples.Length < channels)
            {
                r.problems.Add("no audio");
                r.lufs = r.truePeakDb = double.NegativeInfinity;
                return r;
            }
            r.seconds = (double)(samples.Length / channels) / Math.Max(1, rate);
            r.lufs = Loudness.Integrated(samples, channels, Math.Max(8000, rate));
            r.truePeakDb = Loudness.TruePeakDb(samples, channels, rate);
            if (double.IsNegativeInfinity(r.lufs)) r.problems.Add("silent");
            else if (Math.Abs(r.lufs - TargetLufs) > ToleranceLu)
                r.problems.Add($"{r.lufs:0.0} LUFS, not {TargetLufs:0} ±{ToleranceLu:0} ({TargetLufs - r.lufs:+0.0;-0.0} dB to fix)");
            if (r.truePeakDb > MaxTruePeakDb) r.problems.Add($"true peak {r.truePeakDb:0.00} dBTP, over {MaxTruePeakDb:0.0}");
            return r;
        }

        /// <summary>
        /// Reads a .wav file's bytes: PCM 8/16/24/32-bit or 32/64-bit float, any channel count, the format chunk's own
        /// rate (what the file was delivered at, not what an importer made of it). False, with why, for anything else.
        /// </summary>
        public static bool ReadWav(byte[] bytes, out float[] samples, out int channels, out int rate, out string why)
        {
            samples = null;
            channels = rate = 0;
            why = null;
            if (bytes == null || bytes.Length < 12 || Tag(bytes, 0) != "RIFF" || Tag(bytes, 8) != "WAVE") { why = "not a RIFF/WAVE file"; return false; }
            int format = 0, bits = 0, pos = 12;
            int dataAt = -1, dataLength = 0;
            while (pos + 8 <= bytes.Length)
            {
                string id = Tag(bytes, pos);
                int size = BitConverter.ToInt32(bytes, pos + 4);
                int body = pos + 8;
                if (size < 0 || body + size > bytes.Length) size = bytes.Length - body;   // a truncated last chunk: read what is there
                if (id == "fmt " && size >= 16)
                {
                    format = BitConverter.ToUInt16(bytes, body);
                    channels = BitConverter.ToUInt16(bytes, body + 2);
                    rate = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToUInt16(bytes, body + 14);
                    if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(bytes, body + 24);   // WAVE_FORMAT_EXTENSIBLE: the sub-format
                }
                else if (id == "data") { dataAt = body; dataLength = size; }
                pos = body + size + (size & 1);
            }
            if (channels < 1 || rate < 1) { why = "no format chunk"; return false; }
            if (dataAt < 0) { why = "no data chunk"; return false; }
            bool pcm = format == 1, flt = format == 3;
            if (!(pcm && (bits == 8 || bits == 16 || bits == 24 || bits == 32)) && !(flt && (bits == 32 || bits == 64)))
            { why = $"format {format}, {bits}-bit: not PCM or float"; return false; }
            int width = bits / 8, count = dataLength / width;
            samples = new float[count - count % channels];
            for (int i = 0; i < samples.Length; i++)
            {
                int at = dataAt + i * width;
                if (flt) samples[i] = bits == 32 ? BitConverter.ToSingle(bytes, at) : (float)BitConverter.ToDouble(bytes, at);
                else if (bits == 8) samples[i] = (bytes[at] - 128) / 128f;
                else if (bits == 16) samples[i] = BitConverter.ToInt16(bytes, at) / 32768f;
                else if (bits == 24) samples[i] = ((bytes[at] << 8 | bytes[at + 1] << 16 | bytes[at + 2] << 24) >> 8) / 8388608f;
                else samples[i] = (float)(BitConverter.ToInt32(bytes, at) / 2147483648.0);
            }
            return true;
        }

        static string Tag(byte[] b, int at) => at + 4 <= b.Length ? System.Text.Encoding.ASCII.GetString(b, at, 4) : "";

        /// <summary>A 16-bit PCM .wav (for the tests, and a tool that writes a fixed recording).</summary>
        public static byte[] WriteWav16(float[] samples, int channels, int rate)
        {
            int data = samples.Length * 2;
            var b = new byte[44 + data];
            void Put(int at, string s) { for (int i = 0; i < 4; i++) b[at + i] = (byte)s[i]; }
            void I32(int at, int v) => BitConverter.GetBytes(v).CopyTo(b, at);
            void I16(int at, int v) => BitConverter.GetBytes((short)v).CopyTo(b, at);
            Put(0, "RIFF"); I32(4, 36 + data); Put(8, "WAVE");
            Put(12, "fmt "); I32(16, 16); I16(20, 1); I16(22, channels); I32(24, rate); I32(28, rate * channels * 2); I16(32, channels * 2); I16(34, 16);
            Put(36, "data"); I32(40, data);
            for (int i = 0; i < samples.Length; i++)
                I16(44 + i * 2, (int)Math.Round(Math.Max(-1f, Math.Min(1f, samples[i])) * 32767f));
            return b;
        }
    }
}
