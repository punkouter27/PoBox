using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>One boxer's breath on its own source: the model's samples added to the (silent) carrier, then placed.</summary>
    public class FighterBreath : MonoBehaviour
    {
        public BreathModel model;

        void OnAudioFilterRead(float[] data, int channels)
        {
            BreathModel m = model;
            if (m == null || m.gain <= 0f) return;
            m.Render(data, channels);
        }
    }
}
