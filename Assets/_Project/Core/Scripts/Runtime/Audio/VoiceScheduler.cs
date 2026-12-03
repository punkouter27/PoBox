using System.Collections.Generic;

namespace PoBox.Audio
{
    /// <summary>
    /// Who may speak now (owner's spec 2026-12-02, item 15): at most <see cref="maxVoices"/> voices at once, one at a
    /// time per boxer, a cooldown per boxer after each line, and a line at intensity 4 or 5 cutting in over a lower one
    /// (the one it replaces is faded out, not stopped dead: no click). Pure, with the time passed in, so it is the same
    /// every run and can be tested without a scene.
    ///
    /// A new line, from a boxer, at a level 1..5:
    ///   1. the boxer is speaking: a level-4/5 line over a lower one replaces it; anything else waits its turn (dropped);
    ///   2. the boxer is in its cooldown: a level-4/5 line goes anyway; a lower one is dropped;
    ///   3. all <see cref="maxVoices"/> are speaking: a level-4/5 line replaces the lowest (the oldest of the lowest) if
    ///      it is lower; anything else is dropped.
    /// A line that must be heard (the result, a knockout) counts as level 5, and goes over a line as strong as itself.
    /// </summary>
    public sealed class VoiceScheduler
    {
        public const int PreemptLevel = 4;

        /// <summary>Voices at once, every boxer together.</summary>
        public int maxVoices = 4;
        /// <summary>Seconds a cue's sound is faded out over when another replaces it.</summary>
        public float fadeSeconds = 0.03f;

        public enum Verdict { Play, Busy, Cooldown, Full }

        public struct Decision
        {
            public Verdict verdict;
            /// <summary>The cue to fade out to make room (-1 for none).</summary>
            public int replaces;
            /// <summary>This cue's id when it plays (-1 when not).</summary>
            public int id;
            public bool Plays => verdict == Verdict.Play;
        }

        sealed class Cue
        {
            public int id, level;
            public string who;
            public double endsAt;
        }

        readonly List<Cue> _playing = new List<Cue>();
        readonly Dictionary<string, double> _quietUntil = new Dictionary<string, double>();
        int _nextId = 1;

        /// <summary>Lines playing now (after <see cref="Ask"/> or <see cref="Tick"/> let the finished ones go).</summary>
        public int Playing => _playing.Count;

        /// <summary>Lets the lines that have finished by <paramref name="now"/> go.</summary>
        public void Tick(double now) => _playing.RemoveAll(c => c.endsAt <= now);

        /// <summary>
        /// May <paramref name="who"/> say a line at <paramref name="level"/> now? <paramref name="length"/> is how long
        /// it sounds; <paramref name="cooldown"/> how long after it starts before this boxer's next ordinary line.
        /// </summary>
        public Decision Ask(string who, int level, double now, double length, double cooldown, bool must = false)
        {
            Tick(now);
            who ??= "";
            if (must) level = 5;
            bool strong = level >= PreemptLevel;
            int replaces = -1;

            Cue mine = _playing.Find(c => c.who == who);
            if (mine != null)
            {
                // A line that must be heard goes over one as strong as itself (a roar at the win over a groan at 5).
                if (!strong || level < mine.level || (level == mine.level && !must)) return Refuse(Verdict.Busy);
                replaces = mine.id;
            }
            else if (!strong && _quietUntil.TryGetValue(who, out double quiet) && now < quiet)
                return Refuse(Verdict.Cooldown);

            if (replaces < 0 && _playing.Count >= maxVoices)
            {
                if (!strong) return Refuse(Verdict.Full);
                Cue lowest = null;
                foreach (Cue c in _playing) if (lowest == null || c.level < lowest.level) lowest = c;   // the first is the oldest
                if (lowest == null || lowest.level > level || (lowest.level == level && !must)) return Refuse(Verdict.Full);
                replaces = lowest.id;
            }

            if (replaces >= 0) _playing.RemoveAll(c => c.id == replaces);
            var cue = new Cue { id = _nextId++, level = level, who = who, endsAt = now + System.Math.Max(0.0, length) };
            _playing.Add(cue);
            _quietUntil[who] = now + System.Math.Max(0.0, cooldown);
            return new Decision { verdict = Verdict.Play, replaces = replaces, id = cue.id };
        }

        /// <summary>Is the cue <paramref name="id"/> still sounding (not finished, not replaced)?</summary>
        public bool IsPlaying(int id) => _playing.Exists(c => c.id == id);

        /// <summary>
        /// The gain of a sound being faded out, <paramref name="elapsed"/> seconds into a fade of
        /// <paramref name="seconds"/>: 1 to 0 along a quarter cosine (no corner at either end), 0 after.
        /// </summary>
        public static float FadeGain(double elapsed, double seconds)
        {
            if (elapsed <= 0.0) return 1f;
            if (seconds <= 0.0 || elapsed >= seconds) return 0f;
            return (float)System.Math.Cos(0.5 * System.Math.PI * elapsed / seconds);
        }

        static Decision Refuse(Verdict v) => new Decision { verdict = v, replaces = -1, id = -1 };

        /// <summary>Forgets everything (a new match).</summary>
        public void Clear()
        {
            _playing.Clear();
            _quietUntil.Clear();
        }
    }
}
