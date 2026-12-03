using System;
using System.Text;
using System.Text.RegularExpressions;

namespace PoBox.Audio
{
    /// <summary>A voice line or a sound effect.</summary>
    public enum CueKind { VOX, SFX }

    /// <summary>A cell of the voice/SFX matrix as its file names it.</summary>
    public struct CueKey
    {
        public CueKind kind;
        /// <summary>UpperCamelCase ("Matt", "Grandma").</summary>
        public string entity;
        public Emotion5 emotion;
        public int level;
        /// <summary>"wav" or "ogg".</summary>
        public string extension;
    }

    /// <summary>
    /// The voice/SFX matrix's file names (owner's spec 2026-12-02, item 11):
    /// <c>[VOX|SFX]_[EntityID]_[Emotion]_[01-05].(ogg|wav)</c>, the entity in UpperCamelCase, the emotion one of the
    /// five (<see cref="Emotion5"/>) as written, the level two digits: <c>VOX_Matt_Hurt_03.wav</c>. Anything else is not
    /// a cell, so a misnamed file is found at import, not missed at a knockout.
    /// </summary>
    public static class CueName
    {
        public const int MinLevel = 1, MaxLevel = 5;
        public static readonly string[] Extensions = { "wav", "ogg" };

        /// <summary>The whole rule, for a bare file name.</summary>
        public static readonly Regex Rule = new Regex(@"^(VOX|SFX)_([A-Z][A-Za-z0-9]*)_(Angry|Happy|Hurt|Insult|Celebrate)_(0[1-5])\.(ogg|wav)\z", RegexOptions.CultureInvariant);

        /// <summary>
        /// An id or name as the entity part: "matt" and "MATT" are "Matt", "big bob" and "big_bob" "BigBob", "McGregor"
        /// stays as it is. Letters and digits only; a word all one case is capitalised, a mixed one keeps its own.
        /// Null if nothing is left, or it starts with a digit.
        /// </summary>
        public static string Entity(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var s = new StringBuilder(id.Length);
            foreach (string word in Regex.Split(id, "[^A-Za-z0-9]+"))
            {
                if (word.Length == 0) continue;
                bool mixed = word != word.ToLowerInvariant() && word != word.ToUpperInvariant();
                s.Append(char.ToUpperInvariant(word[0]));
                s.Append(mixed ? word.Substring(1) : word.Substring(1).ToLowerInvariant());
            }
            return s.Length > 0 && char.IsLetter(s[0]) ? s.ToString() : null;
        }

        /// <summary>"VOX_Matt_Hurt_03.wav". Throws for a level outside 1..5, an id with no entity in it, or another extension.</summary>
        public static string Of(CueKind kind, string id, Emotion5 emotion, int level, string extension = "wav")
        {
            if (level < MinLevel || level > MaxLevel) throw new ArgumentOutOfRangeException(nameof(level), level, "a level is 1..5");
            string entity = Entity(id) ?? throw new ArgumentException($"\"{id}\" has no entity name in it", nameof(id));
            string ext = (extension ?? "").TrimStart('.').ToLowerInvariant();
            if (Array.IndexOf(Extensions, ext) < 0) throw new ArgumentException($"\"{extension}\" is not .wav or .ogg", nameof(extension));
            return $"{kind}_{entity}_{emotion}_{level:00}.{ext}";
        }

        /// <summary>
        /// Reads a cell's file name (a path is read by its last part). False for anything not exactly the rule: a
        /// lower-case kind or emotion, level 6 or "3", an .mp3, a missing part.
        /// </summary>
        public static bool TryParse(string fileName, out CueKey key)
        {
            key = default;
            if (string.IsNullOrEmpty(fileName)) return false;
            int slash = Math.Max(fileName.LastIndexOf('/'), fileName.LastIndexOf('\\'));
            Match m = Rule.Match(slash >= 0 ? fileName.Substring(slash + 1) : fileName);
            if (!m.Success) return false;
            key = new CueKey
            {
                kind = (CueKind)Enum.Parse(typeof(CueKind), m.Groups[1].Value),
                entity = m.Groups[2].Value,
                emotion = (Emotion5)Enum.Parse(typeof(Emotion5), m.Groups[3].Value),
                level = int.Parse(m.Groups[4].Value),
                extension = m.Groups[5].Value,
            };
            return true;
        }

        /// <summary>Why a file name is not a cell's, or null if it is (for the import check's report).</summary>
        public static string Problem(string fileName)
        {
            if (TryParse(fileName, out _)) return null;
            string name = fileName ?? "";
            int slash = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            if (slash >= 0) name = name.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            string ext = dot >= 0 ? name.Substring(dot + 1) : "";
            if (ext != "wav" && ext != "ogg") return $"{name}: not .wav or .ogg";
            string[] p = name.Substring(0, dot).Split('_');
            if (p.Length != 4) return $"{name}: not KIND_Entity_Emotion_NN (four parts with _)";
            if (p[0] != "VOX" && p[0] != "SFX") return $"{name}: the kind is VOX or SFX, not {p[0]}";
            if (!Regex.IsMatch(p[1], "^[A-Z][A-Za-z0-9]*$")) return $"{name}: the entity is UpperCamelCase letters and digits, not {p[1]}";
            if (!Regex.IsMatch(p[2], "^(Angry|Happy|Hurt|Insult|Celebrate)$")) return $"{name}: the emotion is Angry, Happy, Hurt, Insult or Celebrate, not {p[2]}";
            return $"{name}: the level is 01 to 05, not {p[3]}";
        }
    }
}
