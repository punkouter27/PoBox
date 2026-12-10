using System.Collections.Generic;
using UnityEngine;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// The 2026-12-09 realism pass: what a boxer's body does between and under the punches.
    ///
    ///  - Each punch's breath is a "tss" through the teeth round the guard (<see cref="VoiceSynth.PunchHiss"/>), let go
    ///    just before the glove is at its fastest: when MuJoCo has that glove past most of <see cref="whooshSpeed"/>.x,
    ///    or at a lead for the punch if it never gets there. Ragged and louder the more spent the boxer is.
    ///  - A body shot drives the air out with the contact itself (<see cref="VoiceSynth.Winded"/>): no delay, it cuts
    ///    off whatever that boxer was saying, and its breathing holds and then gasps (<see cref="BreathAndWhooshSynth"/>).
    ///  - Sweat: the bout's wetness, rising round by round, is in every flesh contact's render.
    ///  - The microphone's view: a hit on the far side of the one struck (its normal facing away from the listener) is
    ///    muffled and quieter, and everything is a little darker the further it is (air takes the top off).
    ///  - The clinch: leather creaking as gloves and arms grind, and now and then wet skin smacking skin.
    /// </summary>
    public partial class AudioDirector
    {
        [Header("Breath and body (2026-12-09)")]
        [Tooltip("Seconds after a punch is thrown its breath is let go if the glove never gets fast enough to say so: jab, cross, hook, uppercut, body.")]
        public float[] hissLead = { 0.06f, 0.09f, 0.12f, 0.12f, 0.1f };
        [Range(0f, 1f)] public float hissVolume = 0.32f;
        [Range(0f, 1f)] public float windedVolume = 0.85f;
        [Tooltip("A hit wholly behind the one struck is this much quieter, and its top is taken off down to occludedCutoff Hz.")]
        [Range(0f, 1f)] public float occludedGain = 0.6f;
        public float occludedCutoff = 1800f;
        [Tooltip("At 30 m the air has taken everything above this off, Hz.")]
        public float farCutoff = 7000f;
        [Tooltip("Leather creaking and skin on skin in the clinch.")]
        [Range(0f, 1f)] public float clinchVolume = 0.35f;
        [Tooltip("How wet the boxers are at the first bell and at the last, 0..1: the sweat on every flesh contact.")]
        public Vector2 wetness = new Vector2(0.15f, 1f);

        readonly List<(Fighter f, int glove, float at, float deadline)> _hisses = new List<(Fighter, int, float, float)>();
        readonly Dictionary<string, AudioClip[][]> _hissTakes = new Dictionary<string, AudioClip[][]>(), _windTakes = new Dictionary<string, AudioClip[][]>();
        AudioSource _leather;
        Vector3 _lastRed, _lastBlue;
        float _clinch, _nextSmack;
        readonly float[] _slipAt = new float[2];

        // ------------------------------------------------------------ pure parts (tested)

        /// <summary>
        /// The air a glove moves, 0..1: as an aeroacoustic dipole, its power climbs with about the fifth power of the
        /// speed, so a glove at half speed is about 1/32 as loud. Silent at or under <paramref name="range"/>.x, full at .y.
        /// </summary>
        public static float WhooshLevel(float speed, Vector2 range)
        {
            float top = Mathf.Max(0.01f, range.y);
            float q = Mathf.Clamp01(speed / top), q0 = Mathf.Clamp01(range.x / top);
            if (q <= q0) return 0f;
            float q5 = q * q * q * q * q, q05 = q0 * q0 * q0 * q0 * q0;
            return Mathf.Clamp01((q5 - q05) / Mathf.Max(1e-5f, 1f - q05));
        }

        /// <summary>
        /// How hidden a contact is from the listener, 0..1: its normal (out of the one struck) facing away from the
        /// listener means the body is between them.
        /// </summary>
        public static float Occlusion(Vector3 normal, Vector3 point, Vector3 listener)
        {
            Vector3 to = listener - point;
            if (normal.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return 0f;
            float d = Vector3.Dot(normal.normalized, to.normalized);
            return Mathf.Clamp01((-d - 0.1f) / 0.6f);
        }

        /// <summary>The low-pass for a sound <paramref name="distance"/> m off and <paramref name="occlusion"/> hidden, Hz.</summary>
        public static float Cutoff(float distance, float occlusion, float far = 7000f, float occluded = 1800f)
        {
            float d = Mathf.InverseLerp(3f, 30f, distance);
            float c = 22000f * Mathf.Pow(Mathf.Max(100f, far) / 22000f, d);
            return c * Mathf.Pow(Mathf.Max(100f, occluded) / 22000f, Mathf.Clamp01(occlusion));
        }

        /// <summary>How sweaty the bout is, 0..1, from how far through it is.</summary>
        public static float WetnessAt(int round, int rounds, float timeLeft, float roundSeconds, Vector2 range)
        {
            float into = Mathf.Clamp01(1f - timeLeft / Mathf.Max(1f, roundSeconds));
            float through = Mathf.Clamp01((Mathf.Max(0, round - 1) + into) / Mathf.Max(1, rounds));
            return Mathf.Lerp(range.x, range.y, through);
        }

        // ------------------------------------------------------------ the scene

        float Wetness()
        {
            Bout b = bout != null ? bout : Bout.Instance;
            return b != null ? WetnessAt(b.Round, b.rounds, b.RoundTimeLeft, b.roundSeconds, wetness) : wetness.x;
        }

        /// <summary>How hidden a contact at <paramref name="point"/> with <paramref name="normal"/> is from the listener.</summary>
        float OcclusionOf(Vector3 point, Vector3 normal) => listener != null ? Occlusion(normal, point, listener.transform.position) : 0f;

        /// <summary>Metres above the canvas, read off the struck boxer's feet (0 when not known).</summary>
        static float HeightAbove(Fighter f, Vector3 point)
        {
            if (f == null || f.footL == null || f.footR == null) return 0f;
            float floor = Mathf.Min(f.footL.transform.position.y, f.footR.transform.position.y) - 0.04f;
            return Mathf.Clamp(point.y - floor, 0f, 2.5f);
        }

        /// <summary>Awake's part: the clinch's leather.</summary>
        void SetUpFoley()
        {
            if (_pool == null || _pool.Length == 0) return;
            _leather = Instantiate(_pool[0], transform);
            _leather.name = "Clinch Leather";
            _leather.clip = ProceduralClips.LeatherCreakLoop();
            _leather.loop = true;
            _leather.volume = 0f;
        }

        /// <summary>A punch thrown: its breath waits for the glove (or the lead).</summary>
        void QueueHiss(Fighter f, PunchType type, int hand)
        {
            float lead = hissLead != null && (int)type < hissLead.Length ? hissLead[(int)type] : 0.1f;
            _hisses.Add((f, hand > 0 ? 1 : 0, Time.unscaledTime, Time.unscaledTime + Mathf.Max(0.02f, lead)));
        }

        /// <summary>Once a frame: lets go each queued breath whose glove is nearly at speed, or whose lead is up.</summary>
        void Hisses()
        {
            float now = Time.unscaledTime;
            for (int i = _hisses.Count - 1; i >= 0; i--)
            {
                var h = _hisses[i];
                bool go = now >= h.deadline;
                if (!go && _ring != null && h.f != null && h.f.boxer != null && Bout.SimRunning)
                    go = _ring.GloveVelocity(h.f.boxer, h.glove).magnitude >= whooshSpeed.x * 0.8f;
                if (!go) continue;
                _hisses.RemoveAt(i);
                if (h.f == null || !h.f.isActiveAndEnabled || h.f.IsDown) continue;
                float tired = Tiredness(h.f);
                AudioClip clip = HissTake(h.f, tired);
                if (clip != null) Say(h.f, clip, 1, hissVolume * Mathf.Lerp(0.8f, 1.3f, tired) * Random.Range(0.85f, 1f), 0.06f, false);
                BreathAndWhooshSynth.Exhaled(h.f);
            }
        }

        AudioClip HissTake(Fighter f, float tired)
        {
            AudioClip[][] bank = Takes(_hissTakes, f, 3, 3, Emotion.Exhale,
                (v, k, rng) => { float[] d = VoiceSynth.PunchHiss(v, k, rng, out VisemeTrack m); return (d, m); });
            if (bank == null) return null;
            AudioClip[] level = bank[Mathf.Clamp(Mathf.FloorToInt(tired * 3f), 0, 2)];
            return level[Random.Range(0, level.Length)];
        }

        AudioClip WindedTake(Fighter f, float force)
        {
            AudioClip[][] bank = Takes(_windTakes, f, 3, 2, Emotion.Pain,
                (v, k, rng) => { float[] d = VoiceSynth.Winded(v, k, rng, out VisemeTrack m); return (d, m); });
            if (bank == null) return null;
            AudioClip[] level = bank[Mathf.Clamp(Mathf.FloorToInt(force * 3f), 0, 2)];
            return level[Random.Range(0, level.Length)];
        }

        /// <summary>A boxer's takes of a breath sound, <paramref name="levels"/> steps of <paramref name="takes"/>, made the first time (WarmVoices makes them before the bell).</summary>
        AudioClip[][] Takes(Dictionary<string, AudioClip[][]> cache, Fighter f, int levels, int takes, Emotion seedFrom,
                            System.Func<VoiceProfile, float, System.Random, (float[], VisemeTrack)> render, int salt = 0)
        {
            if (f == null) return null;
            string name = Base(f);
            if (cache.TryGetValue(name, out AudioClip[][] bank)) return bank;
            VoiceProfile v = ProfileOf(f);
            bank = new AudioClip[levels][];
            for (int l = 0; l < levels; l++)
            {
                float k = (l + 0.5f) / levels;
                bank[l] = VoiceSynth.MakeBreath($"{seedFrom} breath {name} {l}", takes, rng => render(v, k, rng),
                                                VoiceSynth.Seed(name, seedFrom, 100 + l + salt));
            }
            cache[name] = bank;
            return bank;
        }

        /// <summary>Before the bell: every boxer's punch breaths and winded takes, so the first is not made mid-fight.</summary>
        void WarmBreaths()
        {
            foreach (Fighter f in _all)
            {
                if (f == null) continue;
                HissTake(f, 0f);
                WindedTake(f, 0f);
            }
        }

        /// <summary>A body shot of <paramref name="k"/> 0..1: the air out with the contact, cutting off what it was saying; the breath held, then a gasp.</summary>
        void Wind(Fighter victim, float k)
        {
            AudioClip clip = WindedTake(victim, k);
            if (clip != null) Say(victim, clip, k > 0.5f ? 4 : 3, windedVolume * Mathf.Lerp(0.45f, 1f, k), 0.35f, k > 0.3f);
            BreathAndWhooshSynth.Winded(victim, k);
            // A heavy one hurts after the air has gone: a groan once it can draw breath.
            if (k > 0.6f) Later(0.5f, victim, Emotion5.Hurt, VoiceMatrix.Level(k), Mathf.Lerp(0.35f, painVolume, k) * 0.8f);
        }

        /// <summary>Once a frame: the queued breaths and the clinch.</summary>
        void Foley(float dt)
        {
            Hisses();
            Bout b = Bout.Instance;
            float rel = 0f;
            bool close = false;
            Vector3 mid = Vector3.zero;
            if (b != null && b.Phase == BoutPhase.Fight && b.red != null && b.blue != null && b.red.torso != null && b.blue.torso != null)
            {
                Vector3 r = b.red.torso.transform.position, u = b.blue.torso.transform.position;
                close = b.red.pelvis != null && b.blue.pelvis != null && (b.red.pelvis.transform.position - b.blue.pelvis.transform.position).magnitude < 0.55f;
                // How fast the two trunks move against each other: the grinding.
                if (dt > 1e-4f) rel = ((r - _lastRed) - (u - _lastBlue)).magnitude / dt;
                _lastRed = r;
                _lastBlue = u;
                mid = (r + u) * 0.5f;
            }
            _clinch = Mathf.MoveTowards(_clinch, close ? 1f : 0f, dt * 4f);
            ClinchEntry(close, rel, mid);
            if (_leather == null) return;
            float grind = Mathf.Clamp01(rel / 1.2f);
            _leather.transform.position = mid;
            _leather.pitch = Mathf.Lerp(0.85f, 1.2f, grind);
            Fade(_leather, _clinch * grind * clinchVolume * _hitsK, dt * 3f);
            // Wet skin on skin as they shove: now and then, not a stream.
            if (_clinch > 0.8f && rel > 0.6f && Time.unscaledTime >= _nextSmack && synth && ImpactSynth.LiveOn)
            {
                _nextSmack = Time.unscaledTime + Random.Range(0.35f, 1f);
                float wet = Wetness();
                if (ImpactSynth.Live(ContactKind.Torso, new ContactSynth.Params(Random.Range(0.04f, 0.15f), 0.1f, Mathf.Clamp01(wet * 1.4f), 1.2f), out AudioClip clip, out float vol))
                    PlayAt(clip, mid, vol * clinchVolume * Mathf.Lerp(0.5f, 1f, wet), 1f, OcclusionOf(mid, Vector3.zero));
            }
        }

        /// <summary>A foot sliding hard enough: the rubber sole's stick-slip squeal, one per slide.</summary>
        void Slip(int corner, float k, Vector3 at)
        {
            if (k < 0.5f || _squeak == null || Time.time - _slipAt[corner] < 0.28f) return;
            _slipAt[corner] = Time.time;
            PlayAt(_squeak, at, squeakVolume * 0.6f * k, Mathf.Lerp(0.8f, 1.1f, k) * Random.Range(0.95f, 1.05f));
        }
    }
}
