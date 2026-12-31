using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>One boxer's breath on its own source: the model's samples added to the (silent) carrier, then placed.</summary>
    public class FighterBreath : MonoBehaviour
    {
        [System.NonSerialized] public BreathModel model;
        [System.NonSerialized] public AudioSource source;
        [System.NonSerialized] public AudioClip[] tierClips;
        [System.NonSerialized] public AudioClip gaspClip;
        [System.NonSerialized] public int activeTier = -1;

#if !UNITY_WEBGL || UNITY_EDITOR
        void OnAudioFilterRead(float[] data, int channels)
        {
            BreathModel m = model;
            if (m == null || m.gain <= 0f) return;
            m.Render(data, channels);
        }
#endif
    }
}
