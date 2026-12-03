using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using PoBox.Sim;
using PoBox.UI;

namespace PoBox.Tests
{
    /// <summary>
    /// The first screen's roster grid as it is drawn (owner's spec 2026-12-02, items 7-9), with the real stylesheet:
    /// sixteen slots of one size, the eight boxers ready with a rating, archetype and build and the rest BYE; and every
    /// state a card can be in (locked, loading, unassigned) drawn in the same place and size as ready: no layout shift.
    /// </summary>
    public class RosterGridMenuTests
    {
        [UnityTearDown]
        public IEnumerator LeaveNothingBehind() => TestScenes.Leave();

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        static List<Rect> Rects(VisualElement picker)
        {
            var rects = new List<Rect>();
            foreach (VisualElement card in picker.Children()) rects.Add(card.worldBound);
            return rects;
        }

        static void AssertSame(List<Rect> a, List<Rect> b, string what)
        {
            Assert.AreEqual(a.Count, b.Count, what + ": the number of cards changed");
            for (int i = 0; i < a.Count; i++)
                Assert.IsTrue(Mathf.Abs(a[i].x - b[i].x) < 0.5f && Mathf.Abs(a[i].y - b[i].y) < 0.5f
                              && Mathf.Abs(a[i].width - b[i].width) < 0.5f && Mathf.Abs(a[i].height - b[i].height) < 0.5f,
                    $"{what}: card {i} moved, {a[i]} to {b[i]}");
        }

        [UnityTest]
        public IEnumerator TheGridIsSixteenEvenSlotsAndNoStateMovesACard()
        {
            yield return SceneManager.LoadSceneAsync(MatchSelection.MenuScene, LoadSceneMode.Single);
            MenuView menu = null;
            for (float t = 0f; t < 20f; t += Time.unscaledDeltaTime)
            {
                menu = Object.FindAnyObjectByType<MenuView>();
                if (menu != null && menu.Views.Length > 0 && menu.Views[0].state != SlotState.Loading) break;
                yield return null;
            }
            Assert.IsNotNull(menu, "the Menu scene has no MenuView");
            yield return Frames(3);
            VisualElement picker = menu.Root.Q<VisualElement>("picker");
            Assert.IsNotNull(picker);

            SlotView[] views = menu.Views;
            Assert.AreEqual(MenuView.Slots, views.Length);
            Assert.AreEqual(MenuView.Slots, picker.childCount);
            int ready = 0;
            for (int i = 0; i < views.Length; i++)
            {
                if (i < menu.boxers.Length)
                {
                    Assert.AreEqual(SlotState.Ready, views[i].state, $"{menu.boxers[i].name}: {views[i].status}");
                    Assert.IsTrue(menu.Pickable(i));
                    Assert.IsFalse(string.IsNullOrEmpty(views[i].elo), menu.boxers[i].name + " shows no rating");
                    CollectionAssert.Contains(Archetypes.All, views[i].archetype);
                    StringAssert.Contains(" kg", views[i].status);
                    ready++;
                }
                else Assert.AreEqual(SlotState.Unassigned, views[i].state);
            }
            Assert.AreEqual(8, ready, "the roster is eight (owner, 2026-12-02)");

            List<Rect> before = Rects(picker);
            for (int i = 1; i < before.Count; i++)
            {
                Assert.AreEqual(before[0].width, before[i].width, 0.5f, $"card {i} is not the size of the first");
                Assert.AreEqual(before[0].height, before[i].height, 0.5f, $"card {i} is not the size of the first");
            }
            Assert.Greater(before[0].width, 20f, "the cards have no size");

            // Each state on every card at once, as the stylesheet draws it: nothing may move.
            var cards = new List<VisualElement>(picker.Children());
            foreach (string state in new[] { "pick--locked", "pick--loading", "pick--empty" })
            {
                foreach (VisualElement card in cards)
                {
                    card.AddToClassList(state);
                    Label s = card.Q<Label>(className: "pick-state");
                    if (s != null) s.text = state == "pick--locked" ? "LOCKED" : "LOADING";
                    Label d = card.Q<Label>(className: "pick-detail");
                    if (d != null) d.text = "LOCKED · A REASON LONG ENOUGH TO WRAP IF IT WERE GOING TO WRAP AT ALL";
                }
                yield return Frames(2);
                AssertSame(before, Rects(picker), state);
                foreach (VisualElement card in cards) card.RemoveFromClassList(state);
            }
        }
    }
}
