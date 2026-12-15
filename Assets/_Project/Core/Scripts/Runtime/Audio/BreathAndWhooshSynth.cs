using System.Collections.Generic;
using UnityEngine;
using PoBox.Sim;

namespace PoBox.Audio
{
    /// <summary>
    /// Every boxer's own breathing, heard from its head (2026-12-09): one <see cref="BreathModel"/> per boxer, rendered on
    /// a 3D source that follows it, as tired as that boxer is (<see cref="AudioDirector.Tiredness"/>), not the worse of
    /// the two from one flat source. The punch's hiss and a body shot's winding reach it through <see cref="Exhaled"/>
    /// and <see cref="Winded"/>, so a boxer breathes round its own punches.
    ///
    /// The glove's air used to be here too, an envelope fired when a punch was thrown; it is the director's now, from
    /// the speed MuJoCo measures at each glove (AudioDirector.Air), so it is heard once and follows the glove. The name
    /// stays: renaming the script would break the component already saved in the fight scenes.
    ///
    /// OnAudioFilterRead does not run in a browser: on WebGL this is off (<see cref="Active"/> false) and the director's
    /// panting takes are heard instead.
    /// </summary>
    public class BreathAndWhooshSynth : MonoBehaviour
    {
        public static BreathAndWhooshSynth Instance { get; private set; }

        [SerializeField, Range(0f, 1f)] float breathGain = 0.16f;
        [Tooltip("Breath is heard from 1 m and gone by this, metres.")]
        [SerializeField] float hearTo = 14f;

        /// <summary>True while boxers' breathing is being rendered here (not in a browser): the director's panting stays quiet.</summary>
        public static bool Active => Instance != null && Instance._ready;

        readonly Dictionary<Fighter, FighterBreath> _breaths = new Dictionary<Fighter, FighterBreath>();
        readonly List<Fighter> _gone = new List<Fighter>();
        bool _ready, _clipMode;
        float _lookAt;
        AudioClip _carrier;
        static readonly float[] TierTired = { 0.20f, 0.58f, 0.90f };

        void Awake()
        {
            Instance = this;
            _clipMode = Application.platform == RuntimePlatform.WebGLPlayer;
            _ready = true;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>A boxer has let a punch's breath go.</summary>
        public static void Exhaled(Fighter f)
        {
            if (Instance != null && f != null && Instance._breaths.TryGetValue(f, out FighterBreath b) && b.model != null) b.model.Exhaled();
        }

        /// <summary>A body shot of <paramref name="force"/> 0..1 has knocked the air out of a boxer.</summary>
        public static void Winded(Fighter f, float force)
        {
            if (Instance == null || f == null || !Instance._breaths.TryGetValue(f, out FighterBreath b)) return;
            if (Instance._clipMode) { if (b.source != null && b.gaspClip != null) b.source.PlayOneShot(b.gaspClip, Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(force))); }
            else if (b.model != null) b.model.Winded(force);
        }

        /// <summary>A combo has stopped: the boxer pulls back the air it owes (<see cref="HumanVoice.AirDebt"/>). False where breath is not rendered.</summary>
        public static bool Recover(Fighter f, float size)
        {
            if (Instance == null || f == null || !Instance._breaths.TryGetValue(f, out FighterBreath b)) return false;
            if (Instance._clipMode)
            {
                if (b.source != null && b.gaspClip != null) b.source.PlayOneShot(b.gaspClip, Mathf.Lerp(0.35f, 0.85f, Mathf.Clamp01(size)));
                return true;
            }
            if (b.model == null) return false;
            b.model.Recover(size);
            return true;
        }

        void Update()
        {
            if (!_ready) return;
            // Whoever is in the ring, looked for again now and then (a free-for-all's are switched on as they come).
            if (Time.unscaledTime >= _lookAt)
            {
                _lookAt = Time.unscaledTime + 2f;
                foreach (Fighter f in FindObjectsByType<Fighter>(FindObjectsInactive.Exclude))
                    if (!_breaths.ContainsKey(f)) _breaths[f] = Make(f);
            }
            bool fighting = Bout.SimRunning;
            _gone.Clear();
            foreach (KeyValuePair<Fighter, FighterBreath> kv in _breaths)
            {
                Fighter f = kv.Key;
                FighterBreath b = kv.Value;
                if (f == null || b == null) { _gone.Add(f); if (b != null) Destroy(b.gameObject); continue; }
                b.transform.position = f.HeadPosition + Vector3.down * 0.08f;     // the mouth and nose, under the head's centre
                // Down, the director's groans are heard; out of a bout, nothing. In the corner between rounds the
                // breathing goes on, slowing as the boxer gets it back (AudioDirector.BreathTiredness).
                bool heard = fighting && f.isActiveAndEnabled && !f.IsDown && !AudioDirector.Muted;
                float tired = AudioDirector.BreathTiredness(f);
                if (_clipMode)
                {
                    if (b.source != null && b.tierClips != null)
                    {
                        int tier = BreathModel.TierFor(tired);
                        if (tier != b.activeTier && tier < b.tierClips.Length && b.tierClips[tier] != null)
                        {
                            b.activeTier = tier;
                            b.source.clip = b.tierClips[tier];
                            b.source.Play();
                        }
                        b.source.volume = heard ? Mathf.Clamp01(Mathf.Lerp(0.35f, 1f, tired)) : 0f;
                    }
                }
                else if (b.model != null)
                {
                    b.model.tired = tired;
                    b.model.gain = heard ? breathGain * Mathf.Sqrt(b.model.lung) : 0f;
                }
            }
            foreach (Fighter f in _gone) _breaths.Remove(f);
        }

        FighterBreath Make(Fighter f)
        {
            if (_carrier == null)
            {
                // A silent loop for the source to play: the breath is added to it in OnAudioFilterRead, and placed as it is.
                _carrier = AudioClip.Create("Breath carrier", 4096, 1, AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000, false);
                _carrier.SetData(new float[4096], 0);
            }
            var go = new GameObject("Breath " + f.displayName);
            go.transform.SetParent(transform, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = true;
            src.clip = _carrier;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 1f;
            src.maxDistance = Mathf.Max(2f, hearTo);
            src.dopplerLevel = 0f;
            FighterBreath b = go.AddComponent<FighterBreath>();
            b.source = src;
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            uint seed = (uint)VoiceSynth.Seed(f.displayName, Emotion.Pant, 0) | 1u;
            // The body's own lungs (a big chest breathes slower and deeper), and the voice it is heard in, from the director.
            float height = HumanVoice.HeightFromPelvis(f.standingPelvisHeight);
            AudioDirector director = AudioDirector.Current;
            float f0 = director != null ? director.VoiceOf(f).f0 : 105f * Mathf.Sqrt(80f / Mathf.Max(40f, f.totalMass));
            float lung = HumanVoice.Lung(height, f.totalMass);
            if (_clipMode)
            {
                const int webRate = 22050;
                float g = breathGain * Mathf.Sqrt(lung);
                b.tierClips = new AudioClip[TierTired.Length];
                for (int t = 0; t < TierTired.Length; t++)
                {
                    float[] pcm = BreathModel.RenderLoopSamples(webRate, seed + (uint)(t * 97), TierTired[t], f0, lung, 2.8f, g);
                    var clip = AudioClip.Create($"Breath_{f.displayName}_T{t}", pcm.Length, 1, webRate, false);
                    clip.SetData(pcm, 0);
                    b.tierClips[t] = clip;
                }
                // Short recovery/gasp one-shot for Winded / Recover in WebGL.
                var gaspModel = new BreathModel(webRate, seed ^ 0x55AAu) { tired = 0.85f, f0 = f0, lung = lung, gain = g * 1.25f };
                gaspModel.Recover(0.85f);
                var gaspPcm = new float[(int)(0.75f * webRate)];
                gaspModel.Render(gaspPcm, 1);
                b.gaspClip = AudioClip.Create($"BreathGasp_{f.displayName}", gaspPcm.Length, 1, webRate, false);
                b.gaspClip.SetData(gaspPcm, 0);
                b.activeTier = 0;
                src.clip = b.tierClips[0];
                src.volume = 0f;
                src.Play();
            }
            else
            {
                b.model = new BreathModel(rate, seed) { gain = 0f, f0 = f0, lung = lung };
                src.Play();
            }
            return b;
        }
    }
}
