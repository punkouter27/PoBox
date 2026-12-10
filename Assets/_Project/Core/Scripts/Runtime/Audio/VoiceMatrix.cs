using System;
using System.Collections.Generic;
using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// The boxers' voices, as a matrix: a boxer (by the name on the scoreboard, a twin by its boxer's) by an
    /// <see cref="Emotion"/>. Each cell is filled from the first tier that has something for it:
    ///
    ///   1. (Recorded: the boxer's own A_Voice_&lt;Boxer&gt;_&lt;Emotion&gt;_&lt;n&gt; clips, found by searching
    ///      Resources/Voices while playing, until 2026-12-03. None was ever recorded, and the owner's spec of 2026-12-02
    ///      (item 13) has no file searched for while playing: a recording is a 5x5 cell, listed in voices.json.)
    ///   2. The archetype: the shared low (a man's) or high (a woman's) takes (Assets/_Project/Environments/Audio/Synth/A_voice_*.wav)
    ///      for the five emotions they have (exhale, effort, pain, groan, pant), mixed with tier 3 by
    ///      <see cref="proceduralShare"/>, so each boxer still sounds like itself.
    ///   3. Procedural: <see cref="VoiceSynth"/> in the boxer's own <see cref="VoiceProfile"/>, made the first
    ///      time a cell is wanted and kept. Always there, so no cell is ever silent.
    ///
    /// The tournament standard's 5x5 layer on top (2026-11-22): every boxer by an <see cref="Emotion5"/> (angry, happy,
    /// hurt, insult, celebrate) by a level 1..5, as the voice manifest (Resources/Voices/voices.json,
    /// <see cref="VoiceManifest"/>) lists it: its recording if the manifest says it exists, else the procedural
    /// imitation (VoiceSynth.Render5) in the boxer's manifest voice, made ahead of the bell (<see cref="Warm5"/>).
    ///
    /// Which take of a cell is heard goes round them in turn, and the archetype/procedural share is dealt out evenly
    /// (not drawn at random): the same match sounds the same (item 14).
    /// </summary>
    [Serializable]
    public class VoiceMatrix
    {
        public enum Tier { Recorded, Archetype, Procedural }

        [Tooltip("The share of picks from the procedural voice where the archetype has takes too: 0 archetype only, 1 procedural only.")]
        [Range(0f, 1f)] public float proceduralShare = 0.5f;
        [Tooltip("Procedural takes made per boxer and emotion.")]
        [Range(1, 6)] public int takes = 3;

        readonly Dictionary<(string, Emotion), AudioClip[]> _made = new Dictionary<(string, Emotion), AudioClip[]>();
        readonly Dictionary<(string, Emotion5, int), AudioClip[]> _made5 = new Dictionary<(string, Emotion5, int), AudioClip[]>();
        // Each cell's next take, and how far each boxer and emotion is into its procedural share.
        readonly Dictionary<(string, Emotion), int> _turn = new Dictionary<(string, Emotion), int>();
        readonly Dictionary<(string, Emotion5, int), int> _turn5 = new Dictionary<(string, Emotion5, int), int>();
        readonly Dictionary<(string, Emotion), float> _share = new Dictionary<(string, Emotion), float>();

        /// <summary>The intensity levels of the 5x5 layer: 1 (barely) to 5 (all out).</summary>
        public const int Levels = 5;
        [Tooltip("Procedural takes made per boxer, emotion and level in the 5x5 layer.")]
        [Range(1, 6)] public int gridTakes = 2;

        /// <summary>Which tier the last <see cref="Pick"/> came from (for the debug readout and the tests).</summary>
        public Tier LastTier { get; private set; }

        /// <summary>The recordings voices.json lists, and the cells still procedural.</summary>
        public string Inventory() => Manifest.Summary();

        /// <summary>
        /// One take for this boxer and emotion. <paramref name="archetype"/> is the shared set's takes of it (empty if
        /// it has none); <paramref name="voice"/> the boxer's make, for the procedural tier.
        /// </summary>
        public AudioClip Pick(string boxer, Emotion e, AudioClip[] archetype, VoiceProfile voice)
        {
            var key = (boxer ?? "", e);
            bool hasArchetype = archetype != null && archetype.Length > 0;
            // The procedural share dealt out evenly: 0.5 is every other pick, 0.25 every fourth.
            _share.TryGetValue(key, out float owed);
            owed += proceduralShare;
            bool procedural = !hasArchetype || owed >= 1f - 1e-6f;
            if (procedural && hasArchetype) owed -= 1f;
            _share[key] = owed;
            if (procedural)
            {
                AudioClip[] made = Made(boxer, e, voice);
                if (made.Length > 0)
                {
                    LastTier = Tier.Procedural;
                    return Turn(_turn, key, made);
                }
            }
            LastTier = Tier.Archetype;
            return hasArchetype ? Turn(_turn, key, archetype) : null;
        }

        /// <summary>The next of <paramref name="takes"/> for <paramref name="key"/>, in turn.</summary>
        static AudioClip Turn<TKey>(Dictionary<TKey, int> turns, TKey key, AudioClip[] takes)
        {
            turns.TryGetValue(key, out int n);
            turns[key] = n + 1;
            return takes[n % takes.Length];
        }

        /// <summary>Back to the first take of every cell (a new match: it sounds as the last one did).</summary>
        public void Rewind()
        {
            _turn.Clear();
            _turn5.Clear();
            _share.Clear();
        }

        /// <summary>
        /// The 5x5 layer's cell for this boxer (a twin is its boxer), emotion and level (clamped to 1..5):
        ///   1. the recording the voice manifest lists for it, if the manifest says it exists (a file it says is
        ///      missing is never asked for);
        ///   2. else the procedural imitation (<see cref="VoiceSynth.Render5"/>) in the boxer's voice, its takes in turn.
        /// </summary>
        public AudioClip Pick(string boxer, Emotion5 e, int level, VoiceProfile voice) => Pick(boxer, e, level, voice, 0);

        /// <summary>
        /// As <see cref="Pick(string, Emotion5, int, VoiceProfile)"/>, at a wear tier (2026-12-10, 0 fresh .. 2
        /// battered; <paramref name="voice"/> is already worn to it). A worn cell not made yet falls back to the
        /// tier under it, so the director can make worn cells a few a frame (<see cref="WarmCell5"/>), not mid-punch.
        /// </summary>
        public AudioClip Pick(string boxer, Emotion5 e, int level, VoiceProfile voice, int wear)
        {
            level = Mathf.Clamp(level, 1, Levels);
            VoiceManifest.Character who = Manifest.Find(boxer);
            AudioClip wav = Wav(who, e, level);
            if (wav != null)
            {
                LastTier = Tier.Recorded;
                return wav;
            }
            string id = who != null ? who.id : (boxer ?? "").ToLowerInvariant();
            if (AnimalVoiceSynth.Enabled && level >= 3)
            {
                AudioClip[] animal = MadeAnimal(id, e, level);
                if (animal.Length > 0)
                {
                    LastTier = Tier.Procedural;
                    return Turn(_turn5, (id, e, level), animal);
                }
            }
            while (wear > 0 && !_made5.ContainsKey((Key(id, wear), e, level))) wear--;
            AudioClip[] made = Made(id, e, level, voice, wear);
            LastTier = Tier.Procedural;
            return made.Length > 0 ? Turn(_turn5, (id, e, level), made) : null;
        }

        [Tooltip("How much a cell said mid-fight (angry, hurt, insult) is muffled by the mouthguard: F2 lower, the top dulled. 0 off.")]
        [Range(0f, 1f)] public float mouthguard = 0.6f;

        /// <summary>Whether a cell is said with the guard in: the fight's own sounds, not a laugh or a cheer after it.</summary>
        public static bool GuardIn(Emotion5 e) => e == Emotion5.Angry || e == Emotion5.Hurt || e == Emotion5.Insult;

        /// <summary>A worn tier's cache key: the boxer's id, marked with the tier.</summary>
        static string Key(string id, int wear) => wear > 0 ? id + "~" + wear : id;

        /// <summary>True if the cell at this wear is made (or recorded, or an animal's, which do not wear).</summary>
        public bool Ready5(string boxer, Emotion5 e, int level, int wear)
        {
            VoiceManifest.Character who = Manifest.Find(boxer);
            VoiceManifest.Clip cell = who?.Cell(e, level);
            if (cell != null && cell.exists) return true;
            if (AnimalVoiceSynth.Enabled && level >= 3) return true;
            string id = who != null ? who.id : (boxer ?? "").ToLowerInvariant();
            return _made5.ContainsKey((Key(id, wear), e, level));
        }

        /// <summary>Makes one worn cell (the director calls this a cell a frame as a boxer's voice wears).</summary>
        public void WarmCell5(string boxer, Emotion5 e, int level, VoiceProfile voice, int wear)
        {
            if (Ready5(boxer, e, level, wear)) return;
            VoiceManifest.Character who = Manifest.Find(boxer);
            string id = who != null ? who.id : (boxer ?? "").ToLowerInvariant();
            Made(id, e, level, voice, wear);
        }

        readonly Dictionary<(string, Emotion5, int), AudioClip[]> _madeAnimal = new Dictionary<(string, Emotion5, int), AudioClip[]>();

        AudioClip[] MadeAnimal(string id, Emotion5 e, int level)
        {
            var key = (id, e, level);
            if (_madeAnimal.TryGetValue(key, out AudioClip[] existing)) return existing;
            int count = Mathf.Max(1, gridTakes);
            var clips = new AudioClip[count];
            for (int t = 0; t < count; t++) clips[t] = AnimalVoiceSynth.MakeClip(id, e, level, t);
            _madeAnimal[key] = clips;
            return clips;
        }

        /// <summary>The manifest this matrix reads: the game's (Resources/Voices/voices.json) unless a test sets one.</summary>
        public VoiceManifest Manifest
        {
            get => _manifest ?? VoiceManifest.Loaded;
            set => _manifest = value;
        }
        VoiceManifest _manifest;
        readonly Dictionary<string, AudioClip> _wavs = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A boxer's voice from the manifest; <paramref name="otherwise"/> if the manifest does not list it.</summary>
        public VoiceProfile ProfileFor(string boxer, VoiceProfile otherwise)
        {
            VoiceManifest.Character who = Manifest.Find(boxer);
            return who != null && who.voice != null && who.voice.pitchHz > 0f ? who.voice.Profile() : otherwise;
        }

        /// <summary>The cell's recorded WAV, loaded once, if the manifest says it exists; null otherwise.</summary>
        AudioClip Wav(VoiceManifest.Character who, Emotion5 e, int level)
        {
            VoiceManifest.Clip cell = who?.Cell(e, level);
            if (cell == null || !cell.exists || string.IsNullOrEmpty(cell.file)) return null;
            if (_wavs.TryGetValue(cell.file, out AudioClip clip)) return clip;
            string path = "Voices/" + cell.file;
            int dot = path.LastIndexOf('.');
            if (dot > 0) path = path.Substring(0, dot);
            clip = Resources.Load<AudioClip>(path);
            if (clip == null) Debug.LogWarning($"[VoiceMatrix] voices.json lists {cell.file} as recorded, but Resources has no {path}: run PoBox/Voices/Rebuild voices.json.");
            _wavs[cell.file] = clip;
            return clip;
        }

        /// <summary>
        /// The older emotion a 5x5 cell is nearest: angry an effort grunt, happy and celebrate a triumph, hurt pain
        /// (levels 1-3) or a groan (4-5), insult a taunt.
        /// </summary>
        public static Emotion Map(Emotion5 e, int level)
        {
            switch (e)
            {
                case Emotion5.Angry: return Emotion.Effort;
                case Emotion5.Hurt: return level <= 3 ? Emotion.Pain : Emotion.Groan;
                case Emotion5.Insult: return Emotion.Taunt;
                default: return Emotion.Triumph;
            }
        }

        /// <summary>
        /// A 0..1 strength as a level, 1..5, in five equal fifths (owner's spec 2026-12-02, item 10): [0, 0.2) is 1,
        /// [0.2, 0.4) 2, ... [0.8, 1] 5. (It rounded before, which gave levels 1 and 5 an eighth each and the rest a quarter.)
        /// Not a number is 1.
        /// </summary>
        public static int Level(float strength01)
        {
            if (float.IsNaN(strength01)) return 1;
            return 1 + Mathf.Min(Levels - 1, Mathf.FloorToInt(Mathf.Clamp01(strength01) * Levels));
        }

        /// <summary>The 5x5 layer for a boxer ahead of the bell: each recording loaded, each other cell made procedurally.</summary>
        public void Warm5(string boxer, VoiceProfile voice)
        {
            VoiceManifest.Character who = Manifest.Find(boxer);
            string id = who != null ? who.id : (boxer ?? "").ToLowerInvariant();
            foreach (Emotion5 e in (Emotion5[])Enum.GetValues(typeof(Emotion5)))
                for (int level = 1; level <= Levels; level++)
                {
                    VoiceManifest.Clip cell = who?.Cell(e, level);
                    if (cell != null && cell.exists && Wav(who, e, level) != null) continue;   // the recording, loaded now, not at the first punch
                    if (AnimalVoiceSynth.Enabled && level >= 3) MadeAnimal(id, e, level);
                    else Made(id, e, level, voice);
                }
        }

        AudioClip[] Made(string id, Emotion5 e, int level, VoiceProfile voice, int wear = 0)
        {
            var key = (Key(id, wear), e, level);
            if (_made5.TryGetValue(key, out AudioClip[] clips)) return clips;
            // Said round the guard mid-fight; the seed is the boxer's own at every wear (the same line, worn).
            if (GuardIn(e)) voice.guard = Mathf.Max(voice.guard, mouthguard);
            try { clips = VoiceSynth.Make5(voice, e, level, id, gridTakes); }
            catch (Exception ex) { Debug.LogWarning($"[VoiceMatrix] {id} {e} {level}: {ex.Message}"); clips = new AudioClip[0]; }
            _made5[key] = clips;
            return clips;
        }

        /// <summary>"hurt-3" is Hurt at level 3; "Celebrate-5_02" too, another take. Levels outside 1..5 are not read.</summary>
        public static bool Parse5(string name, out Emotion5 emotion, out int level)
        {
            emotion = Emotion5.Angry;
            level = 0;
            if (string.IsNullOrEmpty(name)) return false;
            int under = name.IndexOf('_');
            string cell = under >= 0 ? name.Substring(0, under) : name;
            int dash = cell.LastIndexOf('-');
            if (dash <= 0 || dash == cell.Length - 1) return false;
            string word = cell.Substring(0, dash);
            // Enum.TryParse takes "2" as a value too: only the emotion's name counts.
            if (int.TryParse(word, out _) || !Enum.TryParse(word, true, out emotion)) return false;
            return int.TryParse(cell.Substring(dash + 1), out level) && level >= 1 && level <= Levels;
        }

        /// <summary>Makes the procedural cells for a boxer ahead of time (at the walk-on, not in the middle of a punch).</summary>
        public void Warm(string boxer, VoiceProfile voice, params Emotion[] emotions)
        {
            foreach (Emotion e in emotions) Made(boxer, e, voice);
        }

        AudioClip[] Made(string boxer, Emotion e, VoiceProfile voice)
        {
            var key = (boxer ?? "", e);
            if (_made.TryGetValue(key, out AudioClip[] clips)) return clips;
            try { clips = VoiceSynth.Make(voice, e, boxer, takes); }
            catch (Exception ex) { Debug.LogWarning($"[VoiceMatrix] {boxer} {e}: {ex.Message}"); clips = new AudioClip[0]; }
            _made[key] = clips;
            return clips;
        }
    }
}
