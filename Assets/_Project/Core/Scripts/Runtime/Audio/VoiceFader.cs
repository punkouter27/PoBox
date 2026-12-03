using System.Collections.Generic;
using UnityEngine;

namespace PoBox.Audio
{
    /// <summary>
    /// Sources being faded out (a voice line cut off by a stronger one: owner's spec 2026-12-02, item 15), a quarter
    /// cosine over a few hundredths of a second (<see cref="VoiceScheduler.FadeGain"/>) and then stopped, instead of
    /// stopped dead, which clicks. Stepped once a frame with the volume (the platform smooths a volume change over its
    /// mix buffer; WebGL calls no audio-thread filter, so the fade cannot be done per sample).
    /// </summary>
    public sealed class VoiceFader
    {
        struct Fade
        {
            public AudioSource source;
            public AudioClip clip;
            public float from, startedAt, seconds;
        }

        readonly List<Fade> _fades = new List<Fade>();

        public int Count => _fades.Count;

        /// <summary>Fades <paramref name="source"/> out from its volume now, if it is still playing <paramref name="clip"/> (null: whatever it plays).</summary>
        public void Out(AudioSource source, AudioClip clip, float seconds, float now)
        {
            if (source == null || !source.isPlaying || (clip != null && source.clip != clip)) return;
            Forget(source);
            _fades.Add(new Fade { source = source, clip = source.clip, from = source.volume, startedAt = now, seconds = seconds });
            if (seconds <= 0f) Step(now);
        }

        /// <summary>The source is being used again for something else: no longer faded.</summary>
        public void Forget(AudioSource source) => _fades.RemoveAll(f => f.source == source);

        public void Step(float now)
        {
            for (int i = _fades.Count - 1; i >= 0; i--)
            {
                Fade f = _fades[i];
                if (f.source == null || f.source.clip != f.clip) { _fades.RemoveAt(i); continue; }
                float g = VoiceScheduler.FadeGain(now - f.startedAt, f.seconds);
                if (g <= 0f || !f.source.isPlaying)
                {
                    f.source.Stop();
                    f.source.volume = f.from;
                    _fades.RemoveAt(i);
                }
                else f.source.volume = f.from * g;
            }
        }
    }
}
