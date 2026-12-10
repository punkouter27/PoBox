using UnityEngine;

namespace PoBox.Audio
{
    public static partial class VoiceSynth
    {
        /// <summary>
        /// A voice's wear as it is rendered (2026-12-10): a profile's <see cref="VoiceProfile.tilt"/>,
        /// <see cref="VoiceProfile.fry"/>, <see cref="VoiceProfile.nasal"/> and <see cref="VoiceProfile.guard"/> applied
        /// sample by sample. All 0 (a fresh voice) passes everything through untouched and draws nothing from the
        /// random stream, so a fresh voice renders exactly as before.
        /// </summary>
        struct WearFx
        {
            readonly float _tilt, _fry, _nasal, _guard;
            Resonator _nose;
            float _lpTilt, _lpGuard;

            public WearFx(VoiceProfile v)
            {
                _tilt = Mathf.Clamp01(v.tilt);
                _fry = Mathf.Clamp01(v.fry);
                _nasal = Mathf.Clamp01(v.nasal);
                _guard = Mathf.Clamp01(v.guard);
                _nose = new Resonator();
                _lpTilt = _lpGuard = 0f;
            }

            /// <summary>Where (0..1 of a sound) the creak takes over: the last third of it, at most.</summary>
            float FryFrom => 1f - 0.35f * _fry;

            /// <summary>The pitch at <paramref name="t"/> (0..1 through the sound): in the creak, sinking towards 62 Hz.</summary>
            public float Pitch(float pitch, float t)
            {
                if (_fry <= 0f || t <= FryFrom) return pitch;
                float u = (t - FryFrom) / Mathf.Max(1e-4f, 1f - FryFrom);
                return Mathf.Lerp(pitch, Mathf.Min(pitch, 62f), Mathf.SmoothStep(0f, 1f, u));
            }

            /// <summary>How much more irregular a cycle is in the creak (vocal fry's pulses are uneven).</summary>
            public float JitterK(float t) => _fry > 0f && t > FryFrom ? 1f + 8f * _fry : 1f;

            /// <summary>The source with its top rolled off: a tired, hurt voice is duller (a steeper spectral tilt).</summary>
            public float Source(float x)
            {
                if (_tilt <= 0f) return x;
                _lpTilt += 0.35f * (x - _lpTilt);          // a one-pole low-pass near 1 kHz at 16 kHz
                return Mathf.Lerp(x, _lpTilt * 1.6f, _tilt);
            }

            /// <summary>The first formant's gain: a blocked nose damps it.</summary>
            public float F1Gain => 1f - 0.35f * _nasal;

            /// <summary>The second formant's shift: the tongue held low round a mouthguard.</summary>
            public float F2K => 1f - 0.08f * _guard;

            /// <summary>The output: the nose's murmur near 250 Hz added, and the guard's muffle over all of it.</summary>
            public float Out(float y, float source)
            {
                if (_nasal > 0f) y += _nose.Run(source, 250f, 100f) * 0.9f * _nasal;
                if (_guard > 0f)
                {
                    _lpGuard += 0.55f * (y - _lpGuard);
                    y = Mathf.Lerp(y, _lpGuard, 0.7f * _guard);
                }
                return y;
            }
        }
    }
}
