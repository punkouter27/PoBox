using System;
using UnityEngine;
using PoBox.Broadcast;
using PoBox.Fx;
using PoBox.Mj;

namespace PoBox.Sim
{
    /// <summary>
    /// Puts the two chosen boxers in the ring.
    ///
    /// The arena holds every boxer twice, once dressed for each corner (prefabs of Assets/_Project/Agents/Boxers), all switched
    /// off, and one MuJoCo ring. Before anything else in the scene wakes up, this switches on the two that
    /// <see cref="MatchSelection"/> names (or the scene's default pair), introduces them to each other, hands
    /// them to the ring, and tells the bout and the cameras who is fighting. Everything after that carries on as if those two had always been the only
    /// fighters in the scene.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class MatchSetup : MonoBehaviour
    {
        [Serializable]
        public class Boxer
        {
            public string name;
            [Tooltip("This boxer dressed for the red corner, and for the blue one.")]
            public Fighter red, blue;
        }

        public Boxer[] boxers = new Boxer[0];
        [Tooltip("Optional generic human player fighters ('Bob Red' and 'Bob Green') used in 1P and 2P modes.")]
        public Fighter playerRed, playerGreen;
        [Tooltip("The one MuJoCo ring: it simulates whichever two boxers are switched on.")]
        public MjRing ring;
        [Tooltip("Who fights when the arena is opened without the menu.")]
        public string defaultRed, defaultBlue;
        public Bout bout;
        public BroadcastDirector director;

        void Awake()
        {
            Boxer r = Find(MatchSelection.Chosen ? MatchSelection.Red : defaultRed) ?? Find(defaultRed);
            Boxer b = Find(MatchSelection.Chosen ? MatchSelection.Blue : defaultBlue) ?? Find(defaultBlue);
            bool redHuman = MatchSelection.TwoPlayer || (MatchSelection.OnePlayer && MatchSelection.HumanCorner == 0);
            bool blueHuman = MatchSelection.TwoPlayer || (MatchSelection.OnePlayer && MatchSelection.HumanCorner == 1);
            Fighter red = redHuman && playerRed != null ? playerRed : r?.red;
            Fighter blue = blueHuman && playerGreen != null ? playerGreen : b?.blue;
            if (red == null || blue == null)
            {
                Debug.LogError("[MatchSetup] the arena has no boxers to put in the ring.", this);
                return;
            }

            WireHumanInput(red, redHuman, 0, MatchSelection.TwoPlayer);
            WireHumanInput(blue, blueHuman, 1, MatchSelection.TwoPlayer);

            red.opponent = blue;
            blue.opponent = red;
            // The ring's model is made from what is switched on when it first steps: these two, and nothing of the rest.
            red.gameObject.SetActive(true);
            blue.gameObject.SetActive(true);
            if (ring != null)
            {
                ring.red = red.boxer;
                ring.blue = blue.boxer;
            }
            else Debug.LogError("[MatchSetup] the arena has no MjRing.", this);

            if (bout != null)
            {
                bout.red = red;
                bout.blue = blue;
            }
            if (director != null)
            {
                director.redLive = red.GetComponent<FighterSkin>();
                director.blueLive = blue.GetComponent<FighterSkin>();
            }
        }

        void WireHumanInput(Fighter fighter, bool human, int slot, bool sharedKeyboard)
        {
            if (fighter == null) return;
            var input = fighter.GetComponent<PlayerCommandInput>();
            if (input == null) return;
            input.ring = ring;
            input.boxer = fighter.boxer;
            input.fighter = fighter;
            input.playerSlot = slot;
            input.sharedKeyboard = sharedKeyboard;
            input.humanControlled = human;
            input.enabled = human;
        }

        Boxer Find(string name)
        {
            foreach (Boxer x in boxers) if (x.name == name) return x;
            return null;
        }
    }
}
