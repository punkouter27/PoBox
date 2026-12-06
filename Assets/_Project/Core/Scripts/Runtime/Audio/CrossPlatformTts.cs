using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using PoBox.Sim;

namespace PoBox.Audio
{
    public enum AnnouncerPersona { PlayByPlay, ColorAnalyst, Cornerman }

    /// <summary>
    /// Cross-platform broadcast TTS bridge that extends <see cref="SpeechCommentary"/> beyond Android JNI:
    /// 1) Optional local Neural TTS endpoint (e.g. Piper / Kokoro / sherpa-onnx WAV server) played through
    ///    a real <see cref="AudioSource"/> with crowd ducking and <see cref="LipSync"/> energy.
    /// 2) WebGL browser <c>window.speechSynthesis</c> via <c>PoBoxSpeech.jslib</c>.
    /// 3) Persona-aware pitch/rate routing (Play-by-Play vs. Color Analyst vs. Cornerman).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class CrossPlatformTts : MonoBehaviour
    {
        public static CrossPlatformTts Instance { get; private set; }
        public const string NeuralEndpointPrefKey = "pobox.tts.url";

        [Header("Routing & personas")]
        [SerializeField] bool enableWebGlSpeech = true;
        [SerializeField] int minPriority = 1;
        [SerializeField] float maxLagSeconds = 1.2f;
        [SerializeField] float playByPlayRate = 1.12f;
        [SerializeField] float playByPlayPitch = 1.04f;
        [SerializeField] float colorAnalystRate = 0.96f;
        [SerializeField] float colorAnalystPitch = 0.88f;

        AudioSource _source;
        string _pendingText;
        int _pendingPriority;
        AnnouncerPersona _pendingPersona;
        float _pendingAt;
        bool _fetching;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int PoBoxSpeech_IsSupported();
        [DllImport("__Internal")] static extern void PoBoxSpeech_Speak(string text, float rate, float pitch, float volume);
        [DllImport("__Internal")] static extern void PoBoxSpeech_Stop();
#endif

        public static string NeuralTtsUrl => PlayerPrefs.GetString(NeuralEndpointPrefKey, "").Trim();
        public bool IsSpeaking => _source != null && _source.isPlaying;

        void Awake()
        {
            Instance = this;
            _source = GetComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            StopAllSpeech();
        }

        void OnEnable() => SimBus.Line += OnLine;
        void OnDisable()
        {
            SimBus.Line -= OnLine;
            StopAllSpeech();
        }

        void OnLine(string text, int priority)
        {
            if (priority < minPriority || string.IsNullOrWhiteSpace(text)) return;
            // On Android without a neural TTS server, let native SpeechCommentary handle it to avoid double speech.
            if (Application.platform == RuntimePlatform.Android && string.IsNullOrEmpty(NeuralTtsUrl)) return;
            if (_pendingText != null && priority < _pendingPriority) return;

            _pendingText = text.Trim();
            _pendingPriority = priority;
            _pendingPersona = ClassifyPersona(_pendingText, priority);
            _pendingAt = Time.unscaledTime;
        }

        /// <summary>Routes commentary lines to the appropriate broadcast voice persona.</summary>
        public static AnnouncerPersona ClassifyPersona(string line, int priority)
        {
            if (string.IsNullOrEmpty(line)) return AnnouncerPersona.PlayByPlay;
            if (line.StartsWith("CORNER:", StringComparison.OrdinalIgnoreCase) || line.Contains("COACH:"))
                return AnnouncerPersona.Cornerman;
            if (priority <= 1 && line.Length > 52)
                return AnnouncerPersona.ColorAnalyst;
            return AnnouncerPersona.PlayByPlay;
        }

        public void StopAllSpeech()
        {
            _pendingText = null;
            if (_source != null && _source.isPlaying) _source.Stop();
#if UNITY_WEBGL && !UNITY_EDITOR
            if (PoBoxSpeech_IsSupported() != 0) PoBoxSpeech_Stop();
#endif
        }

        void Update()
        {
            bool quiet = !SpeechCommentary.Enabled || AudioDirector.Muted;
            if (quiet)
            {
                if (IsSpeaking) StopAllSpeech();
                _pendingText = null;
                return;
            }

            if (IsSpeaking) AudioDirector.Speaking = true;

            if (_pendingText == null) return;
            if (Time.unscaledTime - _pendingAt > maxLagSeconds)
            {
                _pendingText = null;
                return;
            }

            if ((IsSpeaking || _fetching) && _pendingPriority < 3) return;

            string text = _pendingText;
            AnnouncerPersona persona = _pendingPersona;
            _pendingText = null;

            string neuralUrl = NeuralTtsUrl;
            if (!string.IsNullOrEmpty(neuralUrl))
            {
                StartCoroutine(SpeakViaNeuralEndpoint(neuralUrl, text, persona));
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            if (enableWebGlSpeech && PoBoxSpeech_IsSupported() != 0)
            {
                float rate = persona == AnnouncerPersona.PlayByPlay ? playByPlayRate : colorAnalystRate;
                float pitch = persona == AnnouncerPersona.PlayByPlay ? playByPlayPitch : colorAnalystPitch;
                PoBoxSpeech_Speak(text, rate, pitch, 1f);
            }
#else
            _ = enableWebGlSpeech;
            _ = persona;
            _ = text;
#endif
        }

        IEnumerator SpeakViaNeuralEndpoint(string url, string text, AnnouncerPersona persona)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)) yield break;
            if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) yield break;

            _fetching = true;
            string voice = persona == AnnouncerPersona.PlayByPlay ? "pbp" : persona == AnnouncerPersona.ColorAnalyst ? "color" : "corner";
            float rate = persona == AnnouncerPersona.PlayByPlay ? playByPlayRate : colorAnalystRate;
            string payload = $"{{\"text\":\"{EscapeJson(text)}\",\"voice\":\"{voice}\",\"rate\":{rate:0.00}}}";

            using (var req = new UnityWebRequest(uri.AbsoluteUri, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
                req.downloadHandler = new DownloadHandlerAudioClip(uri.AbsoluteUri, AudioType.WAV);
                req.SetRequestHeader("content-type", "application/json");
                req.timeout = 3;
                yield return req.SendWebRequest();
                _fetching = false;

                if (req.result == UnityWebRequest.Result.Success && _source != null && !AudioDirector.Muted)
                {
                    AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                    if (clip != null)
                    {
                        _source.clip = clip;
                        _source.pitch = persona == AnnouncerPersona.PlayByPlay ? playByPlayPitch : colorAnalystPitch;
                        _source.Play();
                    }
                }
            }
        }

        static string EscapeJson(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
    }
}
