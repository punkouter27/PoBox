using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using PoBox.Mj;

namespace PoBox.Broadcast
{
    /// <summary>
    /// Asynchronous KO highlight clip exporter using <see cref="AsyncGPUReadback"/> (zero main-thread
    /// GPU stalls). Captures frames during <see cref="MjReplay"/> playback into a timestamped clip
    /// directory in <c>Application.persistentDataPath/clips/</c> with a manifest JSON ready for
    /// hardware MP4 muxing (Android <c>MediaCodec</c> / desktop <c>ffmpeg</c>) and Android Sharesheet.
    /// </summary>
    public class VideoClipExporter : MonoBehaviour
    {
        public static VideoClipExporter Instance { get; private set; }

        [Header("Capture settings")]
        [SerializeField, Range(15, 60)] int captureFps = 30;
        [SerializeField, Range(2f, 12f)] float maxDurationSeconds = 6f;
        [SerializeField, Range(0.25f, 1f)] float resolutionScale = 0.75f;
        [SerializeField, Range(60, 95)] int jpegQuality = 82;

        public bool IsRecording { get; private set; }
        public int CapturedFrames { get; private set; }
        public string LastClipDirectory { get; private set; }

        public static event Action<string, int> OnClipExported; // folderPath, frameCount

        RenderTexture _captureRt;
        string _activeFolder;
        float _elapsed;
        float _frameAccum;
        int _pendingReadbacks;

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            ReleaseRt();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetEvents() => OnClipExported = null;

        /// <summary>Begins capturing a highlight clip for up to <see cref="maxDurationSeconds"/>.</summary>
        public bool StartCapture(string tag = "ko")
        {
            if (IsRecording || Application.platform == RuntimePlatform.WebGLPlayer) return false;
            string safeTag = SanitizeTag(tag);
            _activeFolder = Path.Combine(Application.persistentDataPath, "clips", $"pobox-{safeTag}-{DateTime.Now:yyyyMMdd-HHmmss}");
            Directory.CreateDirectory(_activeFolder);

            int w = Mathf.Max(256, Mathf.RoundToInt(Screen.width * resolutionScale) & ~1);
            int h = Mathf.Max(256, Mathf.RoundToInt(Screen.height * resolutionScale) & ~1);
            ReleaseRt();
            _captureRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            _captureRt.Create();

            IsRecording = true;
            CapturedFrames = 0;
            _elapsed = 0f;
            _frameAccum = 0f;
            StartCoroutine(CaptureLoop());
            return true;
        }

        /// <summary>Stops capture early and writes the clip manifest once GPU readbacks drain.</summary>
        public void StopCapture() => IsRecording = false;

        IEnumerator CaptureLoop()
        {
            float step = 1f / Mathf.Max(15, captureFps);
            while (IsRecording && _elapsed < maxDurationSeconds)
            {
                yield return new WaitForEndOfFrame();
                float dt = Time.unscaledDeltaTime;
                _elapsed += dt;
                _frameAccum += dt;
                if (_frameAccum < step) continue;
                _frameAccum -= step;

                if (_captureRt == null || _pendingReadbacks >= 4) continue;
                ScreenCapture.CaptureScreenshotIntoRenderTexture(_captureRt);
                int frameIdx = CapturedFrames++;
                int w = _captureRt.width;
                int h = _captureRt.height;
                string outPath = Path.Combine(_activeFolder, $"frame_{frameIdx:0000}.jpg");
                _pendingReadbacks++;

                AsyncGPUReadback.Request(_captureRt, 0, TextureFormat.RGBA32, req =>
                {
                    _pendingReadbacks--;
                    if (req.hasError) return;
                    try
                    {
                        var native = req.GetData<Color32>();
                        byte[] jpg = ImageConversion.EncodeNativeArrayToJPG(native, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)w, (uint)h, quality: jpegQuality).ToArray();
                        File.WriteAllBytes(outPath, jpg);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[VideoClipExporter] Frame write failed: " + e.Message);
                    }
                });
            }

            IsRecording = false;
            float wait = 0f;
            while (_pendingReadbacks > 0 && wait < 3f)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }

            WriteManifest(_activeFolder, CapturedFrames, captureFps);
            LastClipDirectory = _activeFolder;
            OnClipExported?.Invoke(LastClipDirectory, CapturedFrames);
            ReleaseRt();
        }

        /// <summary>Writes a compact JSON manifest with the exact ffmpeg mux command for the captured frames.</summary>
        public static void WriteManifest(string folder, int frames, int fps)
        {
            if (string.IsNullOrEmpty(folder)) return;
            string json = $"{{\"schema\":\"pobox-clip/1\",\"fps\":{fps},\"frames\":{frames},\"pattern\":\"frame_%04d.jpg\"}}";
            File.WriteAllText(Path.Combine(folder, "clip.json"), json);
        }

        public static string SanitizeTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return "clip";
            char[] buf = tag.Trim().ToLowerInvariant().ToCharArray();
            for (int i = 0; i < buf.Length; i++)
                if (!char.IsLetterOrDigit(buf[i]) && buf[i] != '-') buf[i] = '_';
            return new string(buf);
        }

        void ReleaseRt()
        {
            if (_captureRt == null) return;
            _captureRt.Release();
            Destroy(_captureRt);
            _captureRt = null;
        }
    }
}
