using UnityEngine;

namespace PoBox.Sim
{
    /// <summary>
    /// Which two boxers the menu picked, carried from the menu scene into the arena. Nothing chosen means
    /// the arena was opened on its own (the editor's Play button, a test), and it uses its own default pair.
    /// The last pick is also kept on the device, so the menu opens on it next time.
    /// </summary>
    public static class MatchSelection
    {
        public const string MenuScene = "Menu";
        public const string ArenaScene = "Arena";
        /// <summary>Every boxer at once, last one standing (<see cref="FreeForAll"/>).</summary>
        public const string MeleeScene = "Melee";
        /// <summary>The behaviour tests (the first screen's TESTS): every boxer walking 50 m in a lane (<see cref="PoBox.Mj.MjTrack"/>).</summary>
        public const string WalkRaceScene = "WalkRace";
        /// <summary>Heavy punching bag training in the middle of the ring (CPU or 1P human control of any of the 8 boxers).</summary>
        public const string TrainingScene = "TrainingBag";
        const string RedKey = "pobox.pick.red", BlueKey = "pobox.pick.blue";

        public static string Red { get; private set; }
        public static string Blue { get; private set; }
        public static bool Chosen => !string.IsNullOrEmpty(Red) && !string.IsNullOrEmpty(Blue);
        /// <summary>One-player mode: the human controls their chosen boxer in <see cref="HumanCorner"/> (0 = Red, 1 = Blue).</summary>
        public static bool OnePlayer { get; private set; }
        /// <summary>Two-player mode: both corners are human-controlled boxers selected from the 8-boxer roster (Red P1 vs Blue P2).</summary>
        public static bool TwoPlayer { get; private set; }
        public static bool HasHumanPlayer => OnePlayer || TwoPlayer;
        public static int HumanCorner { get; private set; }
        public const string DefaultFighterName = "matt";
        /// <summary>Heavy-bag training mode selection: which fighter steps into the ring and whether 1P controls it.</summary>
        public static string TrainingFighter { get; private set; }
        public static bool TrainingHuman { get; private set; }

        public static string LastRed => PlayerPrefs.GetString(RedKey, "");
        public static string LastBlue => PlayerPrefs.GetString(BlueKey, "");

        /// <summary>The menu scene is in the build: there is somewhere to go back to.</summary>
        public static bool HasMenu => Application.CanStreamedLevelBeLoaded(MenuScene);

        static void SavePicks(string red, string blue)
        {
            if (!string.IsNullOrEmpty(red)) PlayerPrefs.SetString(RedKey, red);
            if (!string.IsNullOrEmpty(blue)) PlayerPrefs.SetString(BlueKey, blue);
            PlayerPrefs.Save();
        }

        public static void Choose(string red, string blue)
        {
            OnePlayer = false;
            TwoPlayer = false;
            HumanCorner = 0;
            Red = red;
            Blue = blue;
            SavePicks(red, blue);
        }

        /// <summary>Starts a one-player bout with <paramref name="humanFighter"/> in <paramref name="humanCorner"/> (0 = Red, 1 = Blue) against an AI opponent.</summary>
        public static void ChooseOnePlayer(string humanFighter, string opponent, int humanCorner = 0)
        {
            string h = string.IsNullOrEmpty(humanFighter) ? DefaultFighterName : humanFighter;
            string o = string.IsNullOrEmpty(opponent) ? (h == "matt" ? "nick" : "matt") : opponent;
            OnePlayer = true;
            TwoPlayer = false;
            HumanCorner = humanCorner == 1 ? 1 : 0;
            Red = HumanCorner == 0 ? h : o;
            Blue = HumanCorner == 1 ? h : o;
            SavePicks(Red, Blue);
        }

        /// <summary>Starts a local two-player bout: <paramref name="redFighter"/> (P1 Red) vs <paramref name="blueFighter"/> (P2 Blue).</summary>
        public static void ChooseTwoPlayer(string redFighter, string blueFighter)
        {
            string r = string.IsNullOrEmpty(redFighter) ? DefaultFighterName : redFighter;
            string b = string.IsNullOrEmpty(blueFighter) ? (r == "matt" ? "nick" : "matt") : blueFighter;
            OnePlayer = false;
            TwoPlayer = true;
            HumanCorner = 0;
            Red = r;
            Blue = b;
            SavePicks(Red, Blue);
        }

        /// <summary>Starts heavy-bag training in the middle of the ring with any of the 8 boxers as 1P human or CPU.</summary>
        public static void ChooseTraining(string fighter, bool human)
        {
            OnePlayer = human;
            TwoPlayer = false;
            HumanCorner = 0;
            TrainingFighter = string.IsNullOrEmpty(fighter) ? DefaultFighterName : fighter;
            TrainingHuman = human;
            SavePicks(TrainingFighter, null);
        }

        /// <summary>Back to nothing chosen. Also at every start: statics outlive a play session when the editor is set not to reload the domain.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Clear()
        {
            Red = null;
            Blue = null;
            OnePlayer = false;
            TwoPlayer = false;
            HumanCorner = 0;
            TrainingFighter = null;
            TrainingHuman = false;
        }
    }
}
