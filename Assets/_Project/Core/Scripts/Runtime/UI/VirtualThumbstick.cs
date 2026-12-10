using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PoBox.UI
{
    /// <summary>
    /// Lightweight UI Toolkit virtual movement thumbstick for 1P human control on touch and mouse devices.
    /// Converts pointer drags inside a circular pad into normalized 2D stick coordinates (x = screen right,
    /// y = screen up / forward) matching <see cref="Sim.PlayerCommandInput.SetVirtualMove"/>.
    /// </summary>
    public sealed class VirtualThumbstick
    {
        readonly VisualElement _pad;
        readonly VisualElement _knob;
        readonly Action<Vector2> _onMove;
        int _pointerId = -1;
        Vector2 _value;

        public Vector2 Value => _value;
        public bool Active => _pointerId >= 0;

        public VirtualThumbstick(VisualElement pad, VisualElement knob, Action<Vector2> onMove)
        {
            _pad = pad;
            _knob = knob;
            _onMove = onMove;
            if (_pad == null) return;
            _pad.RegisterCallback<PointerDownEvent>(OnDown);
            _pad.RegisterCallback<PointerMoveEvent>(OnMove);
            _pad.RegisterCallback<PointerUpEvent>(OnUp);
            _pad.RegisterCallback<PointerCancelEvent>(OnCancel);
            _pad.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
        }

        /// <summary>
        /// Maps a local pointer position in UI Toolkit coordinates (Y downwards) relative to the pad centre
        /// into a clamped [-1, 1] stick vector (Y upwards) and a clamped visual knob offset in panel pixels.
        /// </summary>
        public static Vector2 ComputeVector(Vector2 localPos, Vector2 center, float radius, out Vector2 knobOffset)
        {
            if (radius <= 1e-4f)
            {
                knobOffset = Vector2.zero;
                return Vector2.zero;
            }
            Vector2 delta = localPos - center;
            float mag = delta.magnitude;
            if (mag > radius) delta *= radius / mag;
            knobOffset = delta;
            Vector2 stick = new Vector2(delta.x / radius, -delta.y / radius);
            if (stick.sqrMagnitude < 0.0025f) return Vector2.zero; // 5% center deadzone
            return Vector2.ClampMagnitude(stick, 1f);
        }

        public void Reset()
        {
            _pointerId = -1;
            _value = Vector2.zero;
            ApplyKnob(Vector2.zero);
            _pad?.EnableInClassList("stick--active", false);
            _onMove?.Invoke(Vector2.zero);
        }

        void OnDown(PointerDownEvent e)
        {
            if (_pointerId >= 0) return;
            _pointerId = e.pointerId;
            _pad.CapturePointer(_pointerId);
            _pad.EnableInClassList("stick--active", true);
            UpdateFromLocal(e.localPosition);
            e.StopPropagation();
        }

        void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointerId) return;
            UpdateFromLocal(e.localPosition);
            e.StopPropagation();
        }

        void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointerId) return;
            if (_pad.HasPointerCapture(_pointerId)) _pad.ReleasePointer(_pointerId);
            Reset();
            e.StopPropagation();
        }

        void OnCancel(PointerCancelEvent e)
        {
            if (e.pointerId != _pointerId) return;
            Reset();
        }

        void OnCaptureOut(PointerCaptureOutEvent e)
        {
            if (_pointerId >= 0) Reset();
        }

        void UpdateFromLocal(Vector3 local)
        {
            Rect r = _pad.contentRect;
            float radius = Mathf.Max(8f, Mathf.Min(r.width, r.height) * 0.5f - 18f);
            Vector2 center = new Vector2(r.width * 0.5f, r.height * 0.5f);
            _value = ComputeVector(new Vector2(local.x, local.y), center, radius, out Vector2 offset);
            ApplyKnob(offset);
            _onMove?.Invoke(_value);
        }

        void ApplyKnob(Vector2 offset)
        {
            if (_knob == null) return;
            _knob.style.translate = new Translate(Length.Pixels(offset.x), Length.Pixels(offset.y));
        }
    }
}
