using System;
using System.Collections.Generic;

namespace PoBox.League
{
    public enum BracketFormat { SingleElimination, DoubleElimination, FreeForAll }

    /// <summary>One boxer in a bracket: who, the rating it was seeded on, and its seed (1 = top).</summary>
    [Serializable]
    public class BracketEntrant
    {
        public string id;
        public float rating;
        public int seed;
    }

    /// <summary>
    /// One match of a bracket. A one-on-one has two slots; a free-for-all heat has as many as it seats. A slot is
    /// empty ("") until the match feeding it is decided, and <see cref="Bracket.Bye"/> when nobody will come.
    /// </summary>
    [Serializable]
    public class BracketMatch
    {
        public int id;
        /// <summary>"W" winners' bracket, "L" losers' bracket, "GF" grand final, "GF2" its reset, "H" a free-for-all heat.</summary>
        public string stage;
        /// <summary>Round within its stage, from 1.</summary>
        public int round;
        public List<string> slots = new List<string>();
        /// <summary>Decided: <see cref="winner"/> (and for a heat <see cref="placings"/>) are set.</summary>
        public bool done;
        /// <summary>Decided without being fought: a bye, or nobody in it.</summary>
        public bool walkover;
        public string winner = "";
        public string loser = "";
        /// <summary>A heat's finishing order, best first.</summary>
        public List<string> placings = new List<string>();
        /// <summary>Where the winner and the loser go: a match id and a slot; -1 for nowhere.</summary>
        public int winnerTo = -1, winnerSlot, loserTo = -1, loserSlot;

        /// <summary>Every slot is filled and the match is not decided: it can be fought.</summary>
        public bool Ready => !done && slots.TrueForAll(s => !string.IsNullOrEmpty(s));
    }

    /// <summary>
    /// The bracket scheduler (owner's spec 2026-12-02, item 1): single elimination, double elimination and
    /// free-for-all heats, for any number of entrants, with byes. Pure: no scene, no clock, no randomness, so the
    /// same entrants and seed give the same bracket and the same order of matches every time.
    ///
    /// Seeding (<see cref="Seed"/>): best rated first; equal ratings are ordered by a hash of the bracket's seed and
    /// the boxer's id, so a tie is broken the same way every time for the same seed and differently for another seed.
    /// An elimination bracket is the next power of two in size, in the standard order (1 v 8, 4 v 5, 2 v 7, 3 v 6 for
    /// eight), and the places past the last entrant are byes, so the top seeds get them. A bye is decided at once.
    ///
    /// Double elimination: a loser drops into the losers' bracket; the winners' champion meets the losers' champion
    /// in the grand final, and if the losers' champion wins it (the winners' champion's first loss) a reset match
    /// decides it (<see cref="BracketMatch.stage"/> "GF2"), unless the bracket was made without one.
    ///
    /// Free-for-all: heats of at most <c>heatSize</c>, seeded in a snake (1, 2, 3, 3, 2, 1 ...); the best of each
    /// heat go through to the next round, until a field small enough for one heat fights the final.
    /// </summary>
    [Serializable]
    public class Bracket
    {
        public const string Bye = "(bye)";

        public BracketFormat format;
        public ulong seed;
        public List<BracketEntrant> entrants = new List<BracketEntrant>();
        public List<BracketMatch> matches = new List<BracketMatch>();
        /// <summary>The winner once the bracket is decided; empty until then.</summary>
        public string champion = "";
        public bool grandFinalReset = true;
        public int heatSize = 8;

        public bool Done => !string.IsNullOrEmpty(champion);

        // ---- making one --------------------------------------------------------------------------------------------

        /// <summary>Entrants best first, seeds 1..n: by rating, ties by a hash of the seed and the id, then the id.</summary>
        public static List<BracketEntrant> Seed(IEnumerable<(string id, float rating)> field, ulong seed)
        {
            var list = new List<BracketEntrant>();
            var seen = new HashSet<string>();
            foreach (var (id, rating) in field)
            {
                if (string.IsNullOrEmpty(id) || id == Bye) throw new ArgumentException("an entrant needs an id");
                if (!seen.Add(id)) throw new ArgumentException($"{id} is entered twice");
                if (float.IsNaN(rating)) throw new ArgumentException($"{id}'s rating is not a number");
                list.Add(new BracketEntrant { id = id, rating = rating });
            }
            list.Sort((a, b) =>
            {
                int c = b.rating.CompareTo(a.rating);
                if (c != 0) return c;
                c = Hash(seed, a.id).CompareTo(Hash(seed, b.id));
                return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
            });
            for (int i = 0; i < list.Count; i++) list[i].seed = i + 1;
            return list;
        }

        /// <summary>The standard order of seeds in a bracket of <paramref name="size"/> (a power of two): 1, 8, 4, 5, 2, 7, 3, 6 for eight.</summary>
        public static int[] StandardOrder(int size)
        {
            if (size < 1 || (size & (size - 1)) != 0) throw new ArgumentException("a bracket's size is a power of two");
            var order = new List<int> { 1 };
            while (order.Count < size)
            {
                int n = order.Count * 2;
                var next = new List<int>(n);
                foreach (int s in order) { next.Add(s); next.Add(n + 1 - s); }
                order = next;
            }
            return order.ToArray();
        }

        /// <summary>
        /// A single-elimination bracket. <paramref name="size"/> is the least number of first-round places (the cup
        /// always draws eight, so two boxers still meet in a FINAL); the bracket is the next power of two at or above
        /// both it and the field.
        /// </summary>
        public static Bracket SingleElimination(IEnumerable<(string id, float rating)> field, ulong seed = 0, int size = 0) =>
            Make(BracketFormat.SingleElimination, field, seed, true, 8, size);

        public static Bracket DoubleElimination(IEnumerable<(string id, float rating)> field, ulong seed = 0, bool grandFinalReset = true) =>
            Make(BracketFormat.DoubleElimination, field, seed, grandFinalReset, 8);

        public static Bracket FreeForAll(IEnumerable<(string id, float rating)> field, ulong seed = 0, int heatSize = 8) =>
            Make(BracketFormat.FreeForAll, field, seed, true, heatSize);

        static Bracket Make(BracketFormat format, IEnumerable<(string id, float rating)> field, ulong seed, bool reset, int heatSize,
                            int minSize = 0)
        {
            var b = new Bracket { format = format, seed = seed, grandFinalReset = reset, heatSize = heatSize };
            b.entrants = Seed(field, seed);
            if (b.entrants.Count < 2) throw new ArgumentException("a bracket needs two entrants or more");
            if (format == BracketFormat.FreeForAll)
            {
                if (heatSize < 2) throw new ArgumentException("a heat seats two or more");
                b.Heats(1, b.SeedOrder());
            }
            else b.Elimination(minSize);
            b.Settle();
            return b;
        }

        List<string> SeedOrder()
        {
            var ids = new List<string>();
            foreach (BracketEntrant e in entrants) ids.Add(e.id);
            return ids;
        }

        BracketMatch Add(string stage, int round, int slotCount)
        {
            var m = new BracketMatch { id = matches.Count + 1, stage = stage, round = round };
            for (int i = 0; i < slotCount; i++) m.slots.Add("");
            matches.Add(m);
            return m;
        }

        static void Feed(BracketMatch from, BracketMatch to, int slot, bool loser)
        {
            if (loser) { from.loserTo = to.id; from.loserSlot = slot; }
            else { from.winnerTo = to.id; from.winnerSlot = slot; }
        }

        void Elimination(int minSize)
        {
            int size = 1, k = 0;
            while (size < entrants.Count || size < minSize) { size *= 2; k++; }
            int[] order = StandardOrder(size);

            // Winners' bracket: round r has size / 2^r matches.
            var wb = new List<List<BracketMatch>>();
            for (int r = 1; r <= k; r++)
            {
                var round = new List<BracketMatch>();
                for (int i = 0; i < size >> r; i++) round.Add(Add("W", r, 2));
                wb.Add(round);
            }
            for (int i = 0; i < size; i++)
                wb[0][i / 2].slots[i % 2] = order[i] <= entrants.Count ? entrants[order[i] - 1].id : Bye;
            for (int r = 0; r + 1 < k; r++)
                for (int i = 0; i < wb[r].Count; i++) Feed(wb[r][i], wb[r + 1][i / 2], i % 2, false);

            if (format == BracketFormat.SingleElimination) return;

            // Losers' bracket, 2(k - 1) rounds: an odd round pairs the survivors among themselves (the first pairs the
            // first round's losers), an even one meets the losers dropping from the next winners' round, in reverse
            // order so two who met in the winners' bracket do not meet again at once.
            BracketMatch final = wb[k - 1][0];
            BracketMatch lbChampionFrom = null;
            int lbChampionLoserOf = -1;
            if (k == 1)
            {
                lbChampionLoserOf = final.id;   // two entrants: the first match's loser goes straight to the grand final
            }
            else
            {
                var lb = new List<List<BracketMatch>>();
                for (int r = 1; r <= 2 * (k - 1); r++)
                {
                    int count = size >> ((r + 1) / 2 + 1);
                    var round = new List<BracketMatch>();
                    for (int i = 0; i < count; i++) round.Add(Add("L", r, 2));
                    lb.Add(round);
                }
                for (int i = 0; i < wb[0].Count; i++) Feed(wb[0][i], lb[0][i / 2], i % 2, true);
                for (int r = 1; r <= lb.Count; r++)
                {
                    List<BracketMatch> round = lb[r - 1];
                    if (r % 2 == 0)
                    {
                        // Losers of winners' round r / 2 + 1 come in on slot 1.
                        List<BracketMatch> drop = wb[r / 2];
                        for (int i = 0; i < drop.Count; i++) Feed(drop[i], round[round.Count - 1 - i], 1, true);
                    }
                    if (r == lb.Count) break;
                    List<BracketMatch> next = lb[r];
                    if (r % 2 == 1)
                        for (int i = 0; i < round.Count; i++) Feed(round[i], next[i], 0, false);   // to slot 0, against a drop
                    else
                        for (int i = 0; i < round.Count; i++) Feed(round[i], next[i / 2], i % 2, false);
                }
                lbChampionFrom = lb[lb.Count - 1][0];
            }

            BracketMatch gf = Add("GF", 1, 2);
            Feed(final, gf, 0, false);
            if (lbChampionFrom != null) Feed(lbChampionFrom, gf, 1, false);
            else Feed(Find(lbChampionLoserOf), gf, 1, true);
        }

        /// <summary>A free-for-all round: the field (best first) dealt into heats in a snake.</summary>
        void Heats(int round, List<string> field)
        {
            int heats = (field.Count + heatSize - 1) / heatSize;
            var made = new List<BracketMatch>();
            var seats = new List<List<string>>();
            for (int h = 0; h < heats; h++) seats.Add(new List<string>());
            for (int i = 0; i < field.Count; i++)
            {
                int lap = i / heats, pos = i % heats;
                seats[lap % 2 == 0 ? pos : heats - 1 - pos].Add(field[i]);
            }
            for (int h = 0; h < heats; h++)
            {
                BracketMatch m = Add("H", round, seats[h].Count);
                for (int s = 0; s < seats[h].Count; s++) m.slots[s] = seats[h][s];
                made.Add(m);
            }
        }

        /// <summary>How many of each heat go through, so the next round is at most one heat's worth where it can be.</summary>
        int Advance(int heats) => Math.Max(1, heatSize / heats);

        // ---- running it --------------------------------------------------------------------------------------------

        public BracketMatch Find(int id) => id >= 1 && id <= matches.Count ? matches[id - 1] : null;

        /// <summary>Every match that can be fought now, in order.</summary>
        public List<BracketMatch> Ready()
        {
            var ready = new List<BracketMatch>();
            foreach (BracketMatch m in matches) if (m.Ready) ready.Add(m);
            return ready;
        }

        /// <summary>The next match to fight (the lowest numbered that is ready); null when there is none.</summary>
        public BracketMatch Next()
        {
            foreach (BracketMatch m in matches) if (m.Ready) return m;
            return null;
        }

        /// <summary>A one-on-one's result. A draw is not a result a bracket can take: the caller decides it (the cup gives it to the higher seed).</summary>
        public void Report(int matchId, string winner)
        {
            BracketMatch m = Check(matchId);
            if (m.slots.Count != 2) throw new InvalidOperationException($"match {matchId} is a heat: report its placings");
            if (winner != m.slots[0] && winner != m.slots[1]) throw new ArgumentException($"{winner} is not in match {matchId}");
            Decide(m, winner, winner == m.slots[0] ? m.slots[1] : m.slots[0], false);
            Settle();
        }

        /// <summary>
        /// A boxer entered after the draw (single elimination): it takes the bye facing the best seed whose walkover
        /// has not been used yet (the match that seed went through to is not decided), so that seed fights it instead,
        /// and it takes that place's seed. False when no such bye is left.
        /// </summary>
        public bool EnterLate(string id, float rating)
        {
            if (format != BracketFormat.SingleElimination) throw new InvalidOperationException("late entry is for single elimination");
            if (string.IsNullOrEmpty(id) || id == Bye) throw new ArgumentException("an entrant needs an id");
            if (SeedOf(id) != int.MaxValue) throw new ArgumentException($"{id} is entered twice");
            if (float.IsNaN(rating)) throw new ArgumentException($"{id}'s rating is not a number");
            List<BracketMatch> first = matches.FindAll(m => m.stage == "W" && m.round == 1);
            int[] order = StandardOrder(first.Count * 2);
            // From the bottom seed's place up: the bottom seed's bye faces the top seed, who loses its bye first.
            for (int seedNo = order.Length; seedNo >= 1; seedNo--)
            {
                int i = Array.IndexOf(order, seedNo);
                BracketMatch m = first[i / 2];
                if (m.slots[i % 2] != Bye) continue;
                BracketMatch next = m.winnerTo > 0 ? Find(m.winnerTo) : null;
                if (next != null && next.done) continue;   // the walkover has been used
                if (m.done)
                {
                    if (next != null) next.slots[m.winnerSlot] = "";
                    m.done = m.walkover = false;
                    m.winner = m.loser = "";
                    champion = "";
                }
                m.slots[i % 2] = id;
                entrants.Add(new BracketEntrant { id = id, rating = rating, seed = seedNo });
                Settle();
                return true;
            }
            return false;
        }

        /// <summary>A heat's finishing order, best first: everybody in it, once each.</summary>
        public void ReportPlacings(int matchId, IList<string> bestFirst)
        {
            BracketMatch m = Check(matchId);
            if (m.stage != "H") throw new InvalidOperationException($"match {matchId} is one on one: report its winner");
            var inIt = new HashSet<string>(m.slots);
            var given = new HashSet<string>();
            foreach (string s in bestFirst)
                if (!inIt.Contains(s) || !given.Add(s)) throw new ArgumentException($"{s} is not in heat {matchId}, or is placed twice");
            if (given.Count != inIt.Count) throw new ArgumentException($"heat {matchId} has {inIt.Count} to place, {given.Count} were");
            m.placings = new List<string>(bestFirst);
            Decide(m, bestFirst[0], "", false);
            Settle();
        }

        BracketMatch Check(int matchId)
        {
            BracketMatch m = Find(matchId) ?? throw new ArgumentException($"there is no match {matchId}");
            if (m.done) throw new InvalidOperationException($"match {matchId} is decided already");
            if (!m.Ready) throw new InvalidOperationException($"match {matchId} is waiting on another");
            return m;
        }

        void Decide(BracketMatch m, string winner, string loser, bool walkover)
        {
            m.done = true;
            m.walkover = walkover;
            m.winner = winner;
            m.loser = loser;
            if (m.winnerTo > 0) Find(m.winnerTo).slots[m.winnerSlot] = winner;
            if (m.loserTo > 0) Find(m.loserTo).slots[m.loserSlot] = loser;
        }

        /// <summary>Decides every match that needs no fight (byes, empty ones), adds what a finished round makes, and crowns a champion.</summary>
        void Settle()
        {
            bool moved = true;
            while (moved)
            {
                moved = false;
                foreach (BracketMatch m in matches)
                {
                    if (!m.Ready) continue;
                    if (m.stage == "H")
                    {
                        // A heat of one goes through unfought.
                        if (m.slots.Count != 1) continue;
                        m.placings = new List<string>(m.slots);
                        Decide(m, m.slots[0], "", true);
                        moved = true;
                        continue;
                    }
                    if (!m.slots.Contains(Bye)) continue;
                    string a = m.slots[0], b = m.slots[1];
                    string w = a == Bye ? b : a;   // two byes: a bye goes on
                    Decide(m, w, Bye, true);
                    moved = true;
                }
            }

            switch (format)
            {
                case BracketFormat.SingleElimination:
                    BracketMatch last = matches[matches.Count - 1];
                    if (last.done) champion = last.winner;
                    break;
                case BracketFormat.DoubleElimination:
                    SettleGrandFinal();
                    break;
                case BracketFormat.FreeForAll:
                    SettleHeats();
                    break;
            }
        }

        void SettleGrandFinal()
        {
            BracketMatch gf = null, reset = null;
            foreach (BracketMatch m in matches)
            {
                if (m.stage == "GF") gf = m;
                if (m.stage == "GF2") reset = m;
            }
            if (gf == null || !gf.done) return;
            if (reset != null) { if (reset.done) champion = reset.winner; return; }
            // The winners' champion (slot 0) had not lost: a win for it ends it, a loss is its first and forces a reset.
            if (gf.winner == gf.slots[0] || !grandFinalReset || gf.walkover) { champion = gf.winner; return; }
            reset = Add("GF2", 1, 2);
            reset.slots[0] = gf.slots[0];
            reset.slots[1] = gf.slots[1];
        }

        void SettleHeats()
        {
            int round = matches[matches.Count - 1].round;
            var heats = matches.FindAll(m => m.round == round);
            if (!heats.TrueForAll(m => m.done)) return;
            if (heats.Count == 1)
            {
                champion = heats[0].winner;
                return;
            }
            // Through: the top of each heat, by finishing place, then by seed.
            int a = Advance(heats.Count);
            var through = new List<(int place, int seed, string id)>();
            foreach (BracketMatch h in heats)
                for (int p = 0; p < Math.Min(a, h.placings.Count); p++) through.Add((p, SeedOf(h.placings[p]), h.placings[p]));
            through.Sort((x, y) => x.place != y.place ? x.place.CompareTo(y.place) : x.seed.CompareTo(y.seed));
            var field = new List<string>();
            foreach (var t in through) field.Add(t.id);
            if (field.Count == 1) { champion = field[0]; return; }
            Heats(round + 1, field);
            Settle();
        }

        int SeedOf(string id)
        {
            foreach (BracketEntrant e in entrants) if (e.id == id) return e.seed;
            return int.MaxValue;
        }

        /// <summary>FNV-1a over the seed and the id, mixed (SplitMix64's finaliser): the same on every machine and run.</summary>
        public static ulong Hash(ulong seed, string id)
        {
            ulong h = 14695981039346656037UL ^ seed;
            foreach (char c in id)
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            h ^= h >> 30; h *= 0xbf58476d1ce4e5b9UL;
            h ^= h >> 27; h *= 0x94d049bb133111ebUL;
            return h ^ (h >> 31);
        }
    }
}
