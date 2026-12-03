using System;
using System.Collections.Generic;
using UnityEngine;

namespace PoBox.Sim
{
    /// <summary>A match beginning: a one-on-one bout ("bout") or a free-for-all ("ffa").</summary>
    public sealed class MatchStart
    {
        /// <summary>1, 2, 3 ... for every match begun since the game started; the round ends and the result carry it too.</summary>
        public int id;
        public string kind;
        /// <summary>The boxers, as the scoreboard shows them (a bout: red, then blue).</summary>
        public List<string> entrants = new List<string>();
        public int rounds;
        /// <summary>The seed the match's randomness was started from.</summary>
        public int seed;
    }

    /// <summary>A round ended by the bell (a knockout ends the match, not the round, and raises only the result).</summary>
    public sealed class RoundEnd
    {
        public int id;
        public string kind;
        public int round;
        /// <summary>True when it was the last round: the result follows at once.</summary>
        public bool last;
        /// <summary>Each boxer's damage dealt plus knockdowns scored so far (<see cref="Bout.Score"/>), by name.</summary>
        public Dictionary<string, float> scores = new Dictionary<string, float>();
    }

    /// <summary>A match decided.</summary>
    public sealed class MatchComplete
    {
        public int id;
        public string kind;
        /// <summary>The winner's name; empty for a draw.</summary>
        public string winner = "";
        public bool Draw => string.IsNullOrEmpty(winner);
        /// <summary>How, as the result card says it ("KO R2 1:14", "UNANIMOUS DECISION" ...).</summary>
        public string method = "";
        public bool knockout;
        /// <summary>Everybody, best first (a bout's draw: red, then blue).</summary>
        public List<string> placings = new List<string>();
        /// <summary>Each boxer's rating change on the ladder, by its boxer's name; empty when the match was not rated.</summary>
        public Dictionary<string, float> ratingChanges = new Dictionary<string, float>();
        public int round;
    }

    /// <summary>
    /// The match lifecycle hooks (owner's spec 2026-12-02, item 3): <see cref="OnMatchStart"/>, <see cref="OnRoundEnd"/>
    /// and <see cref="OnMatchComplete"/>, raised by the rules (<see cref="Bout"/>, <see cref="FreeForAll"/>) the moment
    /// each happens and before anything is drawn or heard of it. What they carry is plain data, names and numbers, with
    /// no scene object in it, so a bracket, a save, a log or a headless run can follow matches without a camera, an
    /// audio source or the HUD. <see cref="SimBus"/> stays the broadcast layer's channel, moment to moment.
    ///
    /// A listener that throws is logged and skipped: the match and the other listeners carry on.
    /// </summary>
    public static class MatchLifecycle
    {
        public static event Action<MatchStart> OnMatchStart;
        public static event Action<RoundEnd> OnRoundEnd;
        public static event Action<MatchComplete> OnMatchComplete;

        static int _lastId;

        /// <summary>The id the last match begun was given (0 before any).</summary>
        public static int LastId => _lastId;

        /// <summary>Begins a match: numbers it and tells every listener. Returns its id, for its round ends and result.</summary>
        public static int Start(string kind, IEnumerable<string> entrants, int rounds, int seed)
        {
            var e = new MatchStart { id = ++_lastId, kind = kind, rounds = rounds, seed = seed };
            if (entrants != null) e.entrants.AddRange(entrants);
            Raise(OnMatchStart, e);
            return e.id;
        }

        public static void RoundEnded(RoundEnd e) => Raise(OnRoundEnd, e);

        public static void Completed(MatchComplete e) => Raise(OnMatchComplete, e);

        static void Raise<T>(Action<T> handlers, T e)
        {
            if (handlers == null) return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try { ((Action<T>)d)(e); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        // Statics outlive a play session when domain reload is off (as SimBus's do).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            OnMatchStart = null;
            OnRoundEnd = null;
            OnMatchComplete = null;
            _lastId = 0;
        }
    }
}
