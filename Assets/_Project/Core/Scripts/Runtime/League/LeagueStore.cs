using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace PoBox.League
{
    /// <summary>One finished, rated match, as the ladder's history keeps it.</summary>
    [Serializable]
    public class MatchRecord
    {
        /// <summary>1, 2, 3 ... in the order the matches finished.</summary>
        public long id;
        /// <summary>When it finished, UTC, ISO 8601 (for people; nothing is computed from it).</summary>
        public string utc;
        /// <summary>"bout" (one on one) or "ffa" (a free-for-all's placings).</summary>
        public string kind;
        /// <summary>A bout's two boxers and A's score (1 win, 0.5 draw, 0 loss).</summary>
        public string a, b;
        public float scoreA;
        public bool knockout;
        /// <summary>The boxers, best first (a bout: A then B), and each one's rating change, in the same order.</summary>
        public List<string> names = new List<string>();
        public List<float> changes = new List<float>();
    }

    /// <summary>The ladder as it is saved: the version, every boxer's rating and record, and the matches.</summary>
    [Serializable]
    public class LeagueSave
    {
        public int schema_version = LeagueStore.Version;
        public List<LeagueTable.Row> rows = new List<LeagueTable.Row>();
        public List<MatchRecord> history = new List<MatchRecord>();
        public long lastMatchId;
    }

    /// <summary>
    /// The ladder on disk (owner's spec, 2026-12-02): one versioned JSON file, league.json, in the device's save folder.
    ///
    /// Writes are atomic: the new file is written beside the old one (league.json.tmp), flushed to the disk, and swapped
    /// in, and the file it replaces becomes the first of <see cref="Backups"/> backups (league.json.bak1 newest). A
    /// crash at any point leaves either the old file or the new one, never half of one. Reading tries league.json, then
    /// a complete league.json.tmp (a crash between the flush and the swap), then the backups, newest first; the first
    /// that reads and checks out wins, and a fresh ladder only if none does.
    ///
    /// Versions (<see cref="Version"/>): 1 is the ladder kept in PlayerPrefs ("pobox.league.v1", ratings from 1000,
    /// no history); 2 is this file, ratings from 1200 (<see cref="Elo.Base"/>). A version 1 ladder is moved up by 200,
    /// which keeps every gap, so every expected score, the same. It is read only when there is no file and no backup,
    /// and it is left where it is. A file from a newer game is read but never written over.
    /// </summary>
    public static class LeagueStore
    {
        public const int Version = 2;
        public const int Backups = 3;
        /// <summary>The newest matches kept; older ones drop off (the ratings and records keep their effect).</summary>
        public const int HistoryLimit = 500;
        public const string LegacyKey = "pobox.league.v1";
        const string FileName = "league.json";

        static string _folder;
        static LeagueSave _data;

        /// <summary>The save folder (the device's persistent data path unless a test sets another). Setting it forgets what was read.</summary>
        public static string Folder
        {
            get => _folder ?? Application.persistentDataPath;
            set { _folder = value; Forget(); }
        }

        /// <summary>Where a version 1 ladder is read from (PlayerPrefs unless a test sets another); null or "" when there is none.</summary>
        public static Func<string> Legacy { get; set; } = () => PlayerPrefs.GetString(LegacyKey, "");

        public static string FilePath => Path.Combine(Folder, FileName);
        static string TempPath => FilePath + ".tmp";
        static string BackupPath(int n) => FilePath + ".bak" + n;

        static string _source = "";
        static int _loadedVersion;
        static bool _readOnly;

        /// <summary>Where the ladder came from: "file", "tmp", "bak1".."bak3", "legacy" or "new" (reads it if it has not been).</summary>
        public static string Source { get { _ = Data; return _source; } }
        /// <summary>The version the ladder was read at, before any migration (0 for a new ladder).</summary>
        public static int LoadedVersion { get { _ = Data; return _loadedVersion; } }
        /// <summary>True when the file on disk is from a newer game: it is read, never written over.</summary>
        public static bool ReadOnly { get { _ = Data; return _readOnly; } }

        /// <summary>The ladder, read from disk the first time it is asked for. Everyone shares this one copy.</summary>
        public static LeagueSave Data => _data ??= Load();

        /// <summary>Forgets what was read; the next <see cref="Data"/> reads the disk again.</summary>
        public static void Forget()
        {
            _data = null;
            _source = "";
            _loadedVersion = 0;
            _readOnly = false;
        }

        /// <summary>Writes <see cref="Data"/> to disk, atomically, keeping the file it replaces as the newest backup. False if not written.</summary>
        public static bool Save()
        {
            LeagueSave d = Data;
            if (ReadOnly)
            {
                Debug.LogWarning($"[league] {FilePath} is from a newer game (version {LoadedVersion}); not written over");
                return false;
            }
            d.schema_version = Version;
            if (d.history.Count > HistoryLimit) d.history.RemoveRange(0, d.history.Count - HistoryLimit);
            try
            {
                Write(JsonUtility.ToJson(d, true));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[league] could not save {FilePath}: {e.Message}");
                return false;
            }
        }

        /// <summary>A fresh ladder (no ratings, no matches), saved; the old one stays as the newest backup.</summary>
        public static void Reset()
        {
            _data = new LeagueSave();
            _readOnly = false;
            _source = "new";
            _loadedVersion = 0;
            Save();
        }

        /// <summary>Adds a finished match to the history, numbered after the last; does not save.</summary>
        public static MatchRecord Record(MatchRecord m)
        {
            LeagueSave d = Data;
            m.id = ++d.lastMatchId;
            if (string.IsNullOrEmpty(m.utc)) m.utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            d.history.Add(m);
            return m;
        }

        // ---- reading -------------------------------------------------------------------------------------------------

        static LeagueSave Load()
        {
            _readOnly = false;
            var candidates = new List<(string path, string name)> { (FilePath, "file"), (TempPath, "tmp") };
            for (int n = 1; n <= Backups; n++) candidates.Add((BackupPath(n), "bak" + n));
            bool anyOnDisk = false;
            foreach (var (path, name) in candidates)
            {
                if (!File.Exists(path)) continue;
                anyOnDisk = true;
                string json;
                try { json = File.ReadAllText(path, Encoding.UTF8); }
                catch (Exception) { continue; }
                LeagueSave s = Parse(json, out int version, out string why);
                if (s == null)
                {
                    Debug.LogWarning($"[league] {Path.GetFileName(path)} skipped: {why}");
                    continue;
                }
                _source = name;
                _loadedVersion = version;
                _readOnly = version > Version;
                if (name != "file") Debug.LogWarning($"[league] {FileName} could not be read; the ladder is back from {Path.GetFileName(path)}");
                return s;
            }
            if (!anyOnDisk)
            {
                string old = null;
                try { old = Legacy?.Invoke(); }
                catch (Exception) { }
                if (!string.IsNullOrEmpty(old))
                {
                    LeagueSave s = Parse(old, out int version, out string why, legacy: true);
                    if (s != null)
                    {
                        _source = "legacy";
                        _loadedVersion = version;
                        return s;
                    }
                    Debug.LogWarning($"[league] the PlayerPrefs ladder skipped: {why}");
                }
            }
            _source = "new";
            _loadedVersion = 0;
            return new LeagueSave();
        }

        [Serializable]
        class VersionProbe { public int schema_version; }

        /// <summary>
        /// A saved ladder at the current version, or null (with the reason) if it does not read or check out. A ladder
        /// with no version is version 1 (the PlayerPrefs one). A newer one is returned as it is.
        /// </summary>
        public static LeagueSave Parse(string json, out int version, out string why, bool legacy = false)
        {
            version = 0;
            why = "";
            if (string.IsNullOrWhiteSpace(json)) { why = "empty"; return null; }
            LeagueSave s;
            try
            {
                VersionProbe probe = JsonUtility.FromJson<VersionProbe>(json);
                version = probe != null && probe.schema_version > 0 ? probe.schema_version : 1;
                s = JsonUtility.FromJson<LeagueSave>(json);
            }
            catch (Exception e) { why = "not JSON: " + e.Message; return null; }
            if (s == null) { why = "not a ladder"; return null; }
            if (legacy && version != 1) { why = $"PlayerPrefs holds version {version}"; return null; }
            s.rows ??= new List<LeagueTable.Row>();
            s.history ??= new List<MatchRecord>();
            for (int v = version; v < Version; v++) Migrate(s, v);
            if (!Valid(s, out why)) return null;
            return s;
        }

        /// <summary>One step: a ladder at <paramref name="from"/> to <paramref name="from"/> + 1.</summary>
        public static void Migrate(LeagueSave s, int from)
        {
            switch (from)
            {
                case 1:
                    // Ratings started at 1000; they start at 1200 now. The same 200 for everybody keeps every gap.
                    foreach (LeagueTable.Row r in s.rows) r.elo += (float)(Elo.Base - LeagueTable.LegacyStart);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(from), from, "no migration from this version");
            }
            s.schema_version = from + 1;
        }

        /// <summary>A ladder that can be used: names, finite ratings, counts of 0 or more, no boxer twice.</summary>
        public static bool Valid(LeagueSave s, out string why)
        {
            why = "";
            var seen = new HashSet<string>();
            foreach (LeagueTable.Row r in s.rows)
            {
                if (r == null || string.IsNullOrEmpty(r.name)) { why = "a row without a name"; return false; }
                if (float.IsNaN(r.elo) || float.IsInfinity(r.elo)) { why = $"{r.name}'s rating is not a number"; return false; }
                if (r.wins < 0 || r.losses < 0 || r.draws < 0 || r.knockouts < 0) { why = $"{r.name} has a negative count"; return false; }
                if (!seen.Add(r.name)) { why = $"{r.name} is there twice"; return false; }
            }
            return true;
        }

        // ---- writing -------------------------------------------------------------------------------------------------

        static void Write(string json)
        {
            Directory.CreateDirectory(Folder);
            byte[] bytes = new UTF8Encoding(false).GetBytes(json);
            using (var fs = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (!File.Exists(FilePath))
            {
                File.Move(TempPath, FilePath);
                return;
            }
            // bak2 -> bak3, bak1 -> bak2; the file being replaced becomes bak1.
            for (int n = Backups; n > 1; n--)
            {
                if (!File.Exists(BackupPath(n - 1))) continue;
                if (File.Exists(BackupPath(n))) File.Delete(BackupPath(n));
                File.Move(BackupPath(n - 1), BackupPath(n));
            }
            try
            {
                File.Replace(TempPath, FilePath, BackupPath(1), true);
            }
            catch (PlatformNotSupportedException)
            {
                // No atomic replace here: keep the old file as bak1 first, so a crash leaves it to read back.
                File.Copy(FilePath, BackupPath(1), true);
                File.Delete(FilePath);
                File.Move(TempPath, FilePath);
            }
        }
    }
}
