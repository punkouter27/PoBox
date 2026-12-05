using UnityEngine;
using PoBox.Mj;

namespace PoBox.Broadcast
{
    /// <summary>
    /// What on the walk race's track answers the race (authored in the scene by Editor/WalkRaceScene.cs): the finish
    /// tape, a length a lane in two halves hinged on the lane lines. When a runner crosses the line its lane's halves
    /// swing open past the line and droop; AGAIN closes them. It is not a MuJoCo body: the runners pass through it.
    /// </summary>
    public class TrackDressing : MonoBehaviour
    {
        public MjTrack track;
        [Tooltip("A lane's tape halves, lane 1 first: the hinge on its inside lane line (the half reaching out) and on its outside one.")]
        public Transform[] tapeInside = new Transform[0];
        public Transform[] tapeOutside = new Transform[0];
        [Tooltip("Seconds a broken tape takes to swing open, and how far it swings and droops, degrees.")]
        public float breakSeconds = 0.6f;
        public float swing = 80f;
        public float droop = 55f;

        float[] _brokeAt = new float[0];

        void OnEnable()
        {
            _brokeAt = new float[Mathf.Max(tapeInside.Length, tapeOutside.Length)];
            Close();
            if (track == null) return;
            track.Restarted += Close;
            track.RunnerFinished += Break;
        }

        void OnDisable()
        {
            if (track == null) return;
            track.Restarted -= Close;
            track.RunnerFinished -= Break;
        }

        void Close()
        {
            for (int i = 0; i < _brokeAt.Length; i++) _brokeAt[i] = -1f;
            Pose(1f);
        }

        void Break(MjTrack.Runner r)
        {
            int i = r.lane - 1;
            if (i >= 0 && i < _brokeAt.Length && _brokeAt[i] < 0f) _brokeAt[i] = Time.time;
        }

        void Update() => Pose(Time.time);

        void Pose(float now)
        {
            for (int i = 0; i < _brokeAt.Length; i++)
            {
                float t = _brokeAt[i] < 0f ? 0f : Mathf.Clamp01((now - _brokeAt[i]) / Mathf.Max(0.05f, breakSeconds));
                t = 1f - (1f - t) * (1f - t);           // out fast, settling
                // The inside half reaches toward +z from its hinge, the outside one toward -z: both swing toward +x, down the track.
                if (i < tapeInside.Length && tapeInside[i] != null) tapeInside[i].localRotation = Quaternion.Euler(0f, swing * t, 0f) * Quaternion.Euler(droop * t, 0f, 0f);
                if (i < tapeOutside.Length && tapeOutside[i] != null) tapeOutside[i].localRotation = Quaternion.Euler(0f, -swing * t, 0f) * Quaternion.Euler(-droop * t, 0f, 0f);
            }
        }
    }
}
