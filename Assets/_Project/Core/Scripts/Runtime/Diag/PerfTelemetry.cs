using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PoBox.Diag
{
    /// <summary>
    /// Real-time performance readings for the HUD's frame-rate chip, its debug chip and the frame-time graph:
    /// frame time, set-pass calls, triangles, garbage per frame and memory from the engine's own profiler
    /// counters (which work in a release build), and the physics cost from a stopwatch round the step.
    ///
    /// It also reads the phone's own thermal status and forecast (Android's PowerManager, once a second), which
    /// <see cref="BroadcastQualityGovernor"/>, the one render-scale governor, acts on. It changes nothing itself.
    /// </summary>
    public class PerfTelemetry : MonoBehaviour
    {
        public static PerfTelemetry Instance { get; private set; }

        public int targetFps = 60;
        [Tooltip("Seconds ahead the phone is asked to forecast its heat.")]
        public int thermalForecast = 10;
        /// <summary>The phone's forecast thermal headroom, 0 cool to 1 throttling (more is past it); -1 not known (the editor, or a phone that does not say).</summary>
        public float ThermalHeadroom { get; private set; } = -1f;
        /// <summary>Android's PowerManager thermal status, 0 none to 6 shutdown; -1 not known.</summary>
        public int ThermalStatus { get; private set; } = -1;

        public const int HistoryLength = 120;
        public readonly float[] frameHistory = new float[HistoryLength];
        public int HistoryHead { get; private set; }

        public float Fps { get; private set; }
        public float FrameMs { get; private set; }
        public float WorstMs { get; private set; }
        public float PhysicsMs { get; private set; }
        /// <summary>Every boxer's brains thinking, ms a frame, smoothed (<see cref="Mj.MjBoxer.TakeInferSeconds"/>).</summary>
        public float InferMs { get; private set; }
        /// <summary>The GPU's time on the last frame it reported, ms, smoothed (FrameTimingManager; needs Player
        /// Settings' Frame Timing Stats, on in this project). 0 where the platform does not report it.</summary>
        public float GpuMs { get; private set; }
        readonly FrameTiming[] _timing = new FrameTiming[1];
        public long DrawCalls { get; private set; }
        public long Batches { get; private set; }
        public long SetPass { get; private set; }
        public long Triangles { get; private set; }
        public float GcKb { get; private set; }
        /// <summary>Garbage a frame, averaged over the last second or so. The single-frame figure jumps whenever anything is asked of the editor.</summary>
        public float GcAverageKb { get; private set; }
        public float MemoryMb { get; private set; }
        /// <summary>The pipeline's render scale this frame (set by <see cref="BroadcastQualityGovernor"/>).</summary>
        public float RenderScale { get; private set; } = 1f;
        /// <summary>0 good, 1 watch, 2 bad: the colour of the dot on the debug chip.</summary>
        public int Grade => FrameMs <= Budget * 1.1f ? 0 : FrameMs <= Budget * 1.6f ? 1 : 2;
        float Budget => 1000f / Mathf.Max(15, targetFps);

        ProfilerRecorder _draw, _batches, _setPass, _tris, _gc, _memory;
        float _smoothed = 16.6f;
        Mj.MjRing _ring;
        AndroidJavaObject _power;
        float _nextThermal;

        void Awake() => Instance = this;

        void OnEnable()
        {
            Application.targetFrameRate = targetFps;
            _draw = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            _setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            _tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            _gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            _memory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "System Used Memory");
        }

        void OnDisable()
        {
            _draw.Dispose(); _batches.Dispose(); _setPass.Dispose();
            _tris.Dispose(); _gc.Dispose(); _memory.Dispose();
            _power?.Dispose();
            _power = null;
            if (Instance == this) Instance = null;
        }

        public void SetTargetFps(int fps)
        {
            targetFps = fps;
            Application.targetFrameRate = fps;
        }

        void Update()
        {
            float ms = Time.unscaledDeltaTime * 1000f;
            _smoothed += (ms - _smoothed) * 0.1f;
            FrameMs = _smoothed;
            Fps = _smoothed > 0.01f ? 1000f / _smoothed : 0f;

            frameHistory[HistoryHead] = ms;
            HistoryHead = (HistoryHead + 1) % HistoryLength;
            float worst = 0f;
            for (int i = 0; i < HistoryLength; i++) if (frameHistory[i] > worst) worst = frameHistory[i];
            WorstMs = worst;

            if (_draw.Valid) DrawCalls = _draw.LastValue;
            if (_batches.Valid) Batches = _batches.LastValue;
            if (_setPass.Valid) SetPass = _setPass.LastValue;
            if (_tris.Valid) Triangles = _tris.LastValue;
            if (_gc.Valid) GcKb = _gc.LastValue / 1024f;
            GcAverageKb += (GcKb - GcAverageKb) * 0.02f;
            if (_memory.Valid) MemoryMb = _memory.LastValue / (1024f * 1024f);
            // MuJoCo's own time this frame, timed by the ring round its steps.
            if (_ring == null) _ring = FindAnyObjectByType<Mj.MjRing>();
            PhysicsMs = _ring != null ? (float)_ring.PhysicsMs : 0f;
            // The policies' time since the last frame: read once a frame, here and nowhere else.
            InferMs += ((float)(Mj.MjBoxer.TakeInferSeconds() * 1000.0) - InferMs) * 0.1f;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _timing) > 0 && _timing[0].gpuFrameTime > 0.0)
                GpuMs += ((float)_timing[0].gpuFrameTime - GpuMs) * 0.1f;

            UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
            RenderScale = asset != null ? asset.renderScale : 1f;
            ReadThermal();
        }

        /// <summary>
        /// PowerManager.getThermalHeadroom (API 30) and getCurrentThermalStatus (API 29); the player's minimum
        /// is 31. Once a second at most: asked more often, the headroom comes back NaN.
        /// </summary>
        void ReadThermal()
        {
            if (Application.platform != RuntimePlatform.Android || Time.unscaledTime < _nextThermal) return;
            _nextThermal = Time.unscaledTime + 1.1f;
            try
            {
                if (_power == null)
                {
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    _power = activity.Call<AndroidJavaObject>("getSystemService", "power");
                }
                ThermalStatus = _power.Call<int>("getCurrentThermalStatus");
                float headroom = _power.Call<float>("getThermalHeadroom", thermalForecast);
                // No forecast on this phone: the status, on the headroom's scale (3, severe, is 1).
                ThermalHeadroom = float.IsNaN(headroom) ? ThermalStatus / 3f : headroom;
            }
            catch (System.Exception)
            {
                _nextThermal = float.MaxValue;      // a phone without the service: frame time alone
                ThermalHeadroom = -1f;
            }
        }

        /// <summary>Frame-time sample <paramref name="i"/>, oldest first.</summary>
        public float Sample(int i) => frameHistory[(HistoryHead + i) % HistoryLength];
    }
}
