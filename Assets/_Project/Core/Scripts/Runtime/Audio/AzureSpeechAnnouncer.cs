using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace PoBox.Audio
{
    /// <summary>
    /// Azure AI Speech Neural ring-announcer client with persistent local WAV caching and zero-cost
    /// offline fallback. Follows PoBox's Cloud AI rule (Azure by default): synthesizes dramatic SSML
    /// fight-card & custom bracket announcements only when <c>AZURE_SPEECH_KEY</c> and
    /// <c>AZURE_SPEECH_REGION</c> (or inspector overrides) are configured; caches every spoken phrase
    /// by SHA-256 hash in <see cref="Application.persistentDataPath"/> so repeat calls cost $0.
    /// </summary>
    public class AzureSpeechAnnouncer : MonoBehaviour
    {
        public static AzureSpeechAnnouncer Instance { get; private set; }

        [Header("Azure AI Speech (optional; falls back to offline clips when empty)")]
        [SerializeField] string regionOverride = "";
        [SerializeField] string voiceName = "en-US-DavisNeural";
        [SerializeField] string styleName = "shouting";
        [SerializeField, Range(-20, 20)] int pitchPercent = -6;
        [SerializeField, Range(-20, 20)] int ratePercent = -4;
        [SerializeField] float requestTimeoutSeconds = 6f;

        string _cacheDir;

        public bool IsConfigured => !string.IsNullOrEmpty(ResolveKey()) && !string.IsNullOrEmpty(ResolveRegion());

        void Awake()
        {
            Instance = this;
            _cacheDir = Path.Combine(Application.persistentDataPath, "azure_tts_cache");
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Builds expressive boxing-announcer SSML for Azure AI Speech.</summary>
        public string BuildRingAnnouncerSsml(string spokenText)
        {
            string escaped = System.Security.SecurityElement.Escape(spokenText ?? string.Empty);
            string pitch = pitchPercent >= 0 ? $"+{pitchPercent}%" : $"{pitchPercent}%";
            string rate = ratePercent >= 0 ? $"+{ratePercent}%" : $"{ratePercent}%";
            return "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' " +
                   "xmlns:mstts='https://www.w3.org/2001/mstts' xml:lang='en-US'>" +
                   $"<voice name='{voiceName}'>" +
                   $"<mstts:express-as style='{styleName}' styledegree='1.6'>" +
                   $"<prosody pitch='{pitch}' rate='{rate}'>{escaped}</prosody>" +
                   "</mstts:express-as></voice></speak>";
        }

        /// <summary>
        /// Fetches a cached or newly synthesized Azure AI Speech <see cref="AudioClip"/>, invoking
        /// <paramref name="onReady"/> with null when offline/unconfigured so callers fall back cleanly.
        /// </summary>
        public void SpeakOrFallback(string text, Action<AudioClip> onReady)
        {
            if (onReady == null) return;
            if (string.IsNullOrWhiteSpace(text) || !IsConfigured)
            {
                onReady(null);
                return;
            }
            StartCoroutine(FetchClipRoutine(text.Trim(), onReady));
        }

        IEnumerator FetchClipRoutine(string text, Action<AudioClip> onReady)
        {
            string hash = ComputeHash($"{voiceName}|{styleName}|{pitchPercent}|{ratePercent}|{text}");
            string wavPath = Path.Combine(_cacheDir, hash + ".wav");

            if (Application.platform != RuntimePlatform.WebGLPlayer && File.Exists(wavPath))
            {
                yield return LoadLocalWav(wavPath, onReady);
                yield break;
            }

            string region = ResolveRegion();
            string key = ResolveKey();
            string url = $"https://{region}.tts.speech.microsoft.com/cognitiveservices/v1";
            byte[] ssmlBytes = Encoding.UTF8.GetBytes(BuildRingAnnouncerSsml(text));

            using var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            req.uploadHandler = new UploadHandlerRaw(ssmlBytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.timeout = Mathf.Max(2, Mathf.RoundToInt(requestTimeoutSeconds));
            req.SetRequestHeader("Ocp-Apim-Subscription-Key", key);
            req.SetRequestHeader("Content-Type", "application/ssml+xml");
            req.SetRequestHeader("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
            req.SetRequestHeader("User-Agent", "PoBoxBroadcast");

            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success || req.downloadHandler.data == null || req.downloadHandler.data.Length < 44)
            {
                onReady(null);
                yield break;
            }

            byte[] wav = req.downloadHandler.data;
            if (Application.platform != RuntimePlatform.WebGLPlayer)
            {
                try
                {
                    Directory.CreateDirectory(_cacheDir);
                    File.WriteAllBytes(wavPath, wav);
                }
                catch
                {
                    // Cache write failures never block playback.
                }
            }

            AudioClip clip = DecodePcm16Wav(wav, $"AzureAnnouncer_{hash.Substring(0, 8)}");
            onReady(clip);
        }

        IEnumerator LoadLocalWav(string path, Action<AudioClip> onReady)
        {
            byte[] bytes = null;
            try { bytes = File.ReadAllBytes(path); }
            catch { bytes = null; }
            onReady(bytes != null ? DecodePcm16Wav(bytes, Path.GetFileNameWithoutExtension(path)) : null);
            yield break;
        }

        /// <summary>Zero-dependency RIFF PCM16 mono WAV decoder with -1 dBTP peak guard.</summary>
        public static AudioClip DecodePcm16Wav(byte[] wav, string clipName)
        {
            if (wav == null || wav.Length < 44) return null;
            int channels = BitConverter.ToInt16(wav, 22);
            int sampleRate = BitConverter.ToInt32(wav, 24);
            int bits = BitConverter.ToInt16(wav, 34);
            if (channels <= 0 || sampleRate <= 0 || bits != 16) return null;

            int pos = 12;
            while (pos + 8 <= wav.Length)
            {
                string id = Encoding.ASCII.GetString(wav, pos, 4);
                int size = BitConverter.ToInt32(wav, pos + 4);
                pos += 8;
                if (id == "data")
                {
                    int byteCount = Math.Min(size, wav.Length - pos);
                    int sampleCount = byteCount / 2;
                    if (sampleCount <= 0) return null;
                    var samples = new float[sampleCount];
                    float peak = 1e-4f;
                    for (int i = 0; i < sampleCount; i++)
                    {
                        short s = BitConverter.ToInt16(wav, pos + i * 2);
                        float v = s / 32768f;
                        samples[i] = v;
                        peak = Mathf.Max(peak, Mathf.Abs(v));
                    }
                    if (peak > 0.89f)
                    {
                        float g = 0.89f / peak;
                        for (int i = 0; i < sampleCount; i++) samples[i] *= g;
                    }
                    var clip = AudioClip.Create(clipName, sampleCount / channels, channels, sampleRate, false);
                    clip.SetData(samples, 0);
                    return clip;
                }
                pos += size;
            }
            return null;
        }

        string ResolveRegion() => !string.IsNullOrWhiteSpace(regionOverride)
            ? regionOverride.Trim()
            : (Environment.GetEnvironmentVariable("AZURE_SPEECH_REGION") ?? "").Trim();

        static string ResolveKey() => (Environment.GetEnvironmentVariable("AZURE_SPEECH_KEY") ?? "").Trim();

        static string ComputeHash(string input)
        {
            using var sha = SHA256.Create();
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
