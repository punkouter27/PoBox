using System.Collections;
using UnityEngine;
using UnityEngine.Audio;
using PoBox.Mj;

namespace PoBox.Audio
{
    /// <summary>
    /// The walk race's sound, from clips the boxing already has (Environments/Audio/Real, Environments/Announcer/Voice):
    /// the crowd's bed under everything; a beep at ON YOUR MARKS and at SET and the bell for GO; the crowd's swell as the
    /// leader comes within <see cref="swellAt"/> metres of the line; applause for the winner over it; a groan and the
    /// announcer's "down" at a fall (not more than one in <see cref="fallGap"/> seconds); and at the end the announcer:
    /// "the winner", then the name. Crowd sounds go to the mixer's Crowd group, the rest to Ring.
    /// </summary>
    public class RaceAudio : MonoBehaviour
    {
        public MjTrack track;
        public AudioMixer mixer;
        public AudioClip crowdBed, crowdSwell, applause, groan, beep, bell, winner, down;
        [Tooltip("The announcer's names: a clip a boxer, A_<name>.wav, matched on the name.")]
        public AudioClip[] names = new AudioClip[0];
        [Range(0f, 1f)] public float bedVolume = 0.35f;
        [Range(0f, 1f)] public float crowdVolume = 0.8f;
        [Range(0f, 1f)] public float callVolume = 0.7f;
        [Range(0f, 1f)] public float voiceVolume = 1f;
        public float swellAt = 8f;
        public float fallGap = 3f;

        AudioSource _bed, _crowd, _call, _voice;
        bool _setBeeped, _swelled;
        float _lastFall = -100f;

        void Awake()
        {
            AudioMixerGroup crowd = Group("Crowd"), ring = Group("Ring");
            _bed = Source(crowd);
            _bed.loop = true;
            _bed.clip = crowdBed;
            _bed.volume = bedVolume;
            _crowd = Source(crowd);
            _call = Source(ring);
            _voice = Source(ring);
        }

        void OnEnable()
        {
            if (track == null) return;
            track.Restarted += OnMarks;
            track.RaceStarted += OnGo;
            track.RunnerFell += OnFall;
            track.RunnerFinished += OnFinish;
            track.RaceOver += OnOver;
        }

        void OnDisable()
        {
            if (track == null) return;
            track.Restarted -= OnMarks;
            track.RaceStarted -= OnGo;
            track.RunnerFell -= OnFall;
            track.RunnerFinished -= OnFinish;
            track.RaceOver -= OnOver;
        }

        void OnMarks()
        {
            StopAllCoroutines();
            _voice.Stop();
            _setBeeped = _swelled = false;
            if (_bed.clip != null && !_bed.isPlaying) _bed.Play();
            Play(_call, beep, callVolume);
        }

        void OnGo() => Play(_call, bell, callVolume);

        void OnFall(MjTrack.Runner r)
        {
            if (Time.unscaledTime - _lastFall < fallGap) return;
            _lastFall = Time.unscaledTime;
            Play(_crowd, groan, crowdVolume);
            Play(_voice, down, voiceVolume);
        }

        void OnFinish(MjTrack.Runner r)
        {
            if (r.place == 1) Play(_crowd, applause, crowdVolume);
        }

        void OnOver()
        {
            var order = track.Standings();
            if (order.Count == 0 || !order[0].finished) return;
            StopAllCoroutines();
            StartCoroutine(Announce(NameClip(order[0].Name)));
        }

        IEnumerator Announce(AudioClip name)
        {
            if (winner != null)
            {
                Play(_voice, winner, voiceVolume);
#if UNITY_WEBGL && !UNITY_EDITOR
                yield return new WaitForSecondsRealtime(1.25f);
#else
                yield return new WaitForSecondsRealtime(winner.length + 0.15f);
#endif
            }
            Play(_voice, name, voiceVolume);
        }

        void Update()
        {
            if (track == null || !track.Ready) return;
            if (track.Phase == MjTrack.Stage.Marks && !_setBeeped && track.Clock >= -1.0)
            {
                _setBeeped = true;
                Play(_call, beep, callVolume);
            }
            if (track.Phase == MjTrack.Stage.Racing && !_swelled && track.LeaderProgress >= track.distance - swellAt)
            {
                _swelled = true;
                Play(_crowd, crowdSwell, crowdVolume);
            }
        }

        /// <summary>The announcer's clip for a boxer's name (A_matt for MATT), or none.</summary>
        public AudioClip NameClip(string name)
        {
            string want = "A_" + name.ToLowerInvariant();
            foreach (AudioClip c in names)
                if (c != null && c.name == want) return c;
            return null;
        }

        static void Play(AudioSource s, AudioClip clip, float volume)
        {
            if (s == null || clip == null) return;
            s.PlayOneShot(clip, volume);
        }

        AudioMixerGroup Group(string name)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return null;
#else
            if (mixer == null) return null;
            AudioMixerGroup[] found = mixer.FindMatchingGroups(name);
            return found != null && found.Length > 0 ? found[0] : null;
#endif
        }

        AudioSource Source(AudioMixerGroup group)
        {
            AudioSource s = gameObject.AddComponent<AudioSource>();
            s.spatialBlend = 0f;
            s.playOnAwake = false;
            s.outputAudioMixerGroup = group;
            return s;
        }
    }
}
