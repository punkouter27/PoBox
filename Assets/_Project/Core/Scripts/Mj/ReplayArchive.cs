using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PoBox.Mj
{
    /// <summary>
    /// Compact deterministic <c>.poboxreplay</c> binary archive format. Stores bout metadata
    /// (seed, fighter names, policy fingerprints, sample rate, <c>nq</c>) plus GZip-compressed
    /// float32 MuJoCo <c>qpos</c> frames—shrinking an 8-second 50 Hz 2-boxer KO replay to ~35 KB
    /// for instant sharing, historic re-watching from any camera angle, or deterministic bug reports.
    /// </summary>
    public sealed class ReplayArchive
    {
        public const uint Magic = 0x52424F50u; // "POBR"
        public const ushort SchemaVersion = 1;

        public int Seed { get; set; }
        public string RedName { get; set; } = "";
        public string BlueName { get; set; } = "";
        public uint RedFingerprint { get; set; }
        public uint BlueFingerprint { get; set; }
        public float SampleRate { get; set; } = 50f;
        public int Nq { get; set; }
        public int FrameCount { get; set; }
        public double[] QposFrames { get; set; } = Array.Empty<double>();

        /// <summary>Serializes the replay archive into a compressed <c>.poboxreplay</c> byte array.</summary>
        public byte[] ToBytes()
        {
            if (Nq < 0 || FrameCount < 0) throw new InvalidDataException("Negative replay dimensions.");
            int expected = checked(Nq * FrameCount);
            if (QposFrames == null || QposFrames.Length < expected)
                throw new InvalidDataException($"QposFrames length ({QposFrames?.Length ?? 0}) < nq*frames ({expected}).");

            using (var ms = new MemoryStream())
            {
                using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
                {
                    bw.Write(Magic);
                    bw.Write(SchemaVersion);
                    bw.Write(Seed);
                    bw.Write(RedName ?? "");
                    bw.Write(BlueName ?? "");
                    bw.Write(RedFingerprint);
                    bw.Write(BlueFingerprint);
                    bw.Write(SampleRate);
                    bw.Write(Nq);
                    bw.Write(FrameCount);
                }

                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                using (var payload = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
                {
                    for (int i = 0; i < expected; i++)
                        payload.Write((float)QposFrames[i]);
                }

                return ms.ToArray();
            }
        }

        /// <summary>Deserializes a <c>.poboxreplay</c> binary blob back into a <see cref="ReplayArchive"/>.</summary>
        public static ReplayArchive FromBytes(byte[] data)
        {
            if (data == null || data.Length < 16) throw new InvalidDataException("Replay archive too small.");
            using (var ms = new MemoryStream(data))
            using (var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true))
            {
                uint magic = br.ReadUInt32();
                if (magic != Magic) throw new InvalidDataException($"Invalid replay magic 0x{magic:X8}.");
                ushort version = br.ReadUInt16();
                if (version != SchemaVersion) throw new InvalidDataException($"Unsupported replay schema v{version}.");

                var archive = new ReplayArchive
                {
                    Seed = br.ReadInt32(),
                    RedName = br.ReadString(),
                    BlueName = br.ReadString(),
                    RedFingerprint = br.ReadUInt32(),
                    BlueFingerprint = br.ReadUInt32(),
                    SampleRate = br.ReadSingle(),
                    Nq = br.ReadInt32(),
                    FrameCount = br.ReadInt32(),
                };

                if (archive.Nq < 0 || archive.FrameCount < 0)
                    throw new InvalidDataException("Corrupt negative replay dimensions.");
                int total = checked(archive.Nq * archive.FrameCount);
                archive.QposFrames = new double[total];

                using (var gz = new GZipStream(ms, CompressionMode.Decompress, leaveOpen: true))
                using (var payload = new BinaryReader(gz, Encoding.UTF8, leaveOpen: true))
                {
                    for (int i = 0; i < total; i++)
                        archive.QposFrames[i] = payload.ReadSingle();
                }

                return archive;
            }
        }

        /// <summary>Atomically writes this replay archive to disk (temp file + replace).</summary>
        public void SaveAtomic(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            byte[] bytes = ToBytes();
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static ReplayArchive LoadFile(string path) => FromBytes(File.ReadAllBytes(path));
    }
}
