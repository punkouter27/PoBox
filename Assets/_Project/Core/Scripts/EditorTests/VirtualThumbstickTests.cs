using NUnit.Framework;
using PoBox.UI;
using UnityEngine;

namespace PoBox.EditorTests
{
    public class VirtualThumbstickTests
    {
        [Test]
        public void ComputeVectorMapsUiYDownToForwardUpAndClampsToRadius()
        {
            var center = new Vector2(64f, 64f);
            float radius = 46f;

            // Drag straight up in UI coordinates -> (0, +1) forward.
            Vector2 up = VirtualThumbstick.ComputeVector(new Vector2(64f, 18f), center, radius, out Vector2 knobUp);
            Assert.AreEqual(0f, up.x, 1e-4f);
            Assert.AreEqual(1f, up.y, 1e-4f);
            Assert.AreEqual(-radius, knobUp.y, 1e-3f);

            // Drag far right beyond radius -> clamped to (+1, 0) and knob clamped to radius.
            Vector2 right = VirtualThumbstick.ComputeVector(new Vector2(200f, 64f), center, radius, out Vector2 knobRight);
            Assert.AreEqual(1f, right.x, 1e-4f);
            Assert.AreEqual(0f, right.y, 1e-4f);
            Assert.AreEqual(radius, knobRight.x, 1e-3f);

            // Tiny jitter inside deadzone returns zero.
            Vector2 dead = VirtualThumbstick.ComputeVector(new Vector2(65f, 64.5f), center, radius, out _);
            Assert.AreEqual(Vector2.zero, dead);
        }
    }
}
