using UnityEngine;
using PoBox.Mj;

namespace PoBox.Broadcast
{
    /// <summary>
    /// The walk race's camera, in five shots, cut between as television does (a new shot is a cut, the same shot glides):
    ///   * PACK: behind the runners and above them, looking down the track, far enough back that every lane fits across
    ///     the picture at this screen's shape; it follows the pack's centre with the leader kept in view.
    ///   * SIDE: from high in the stand, across the lanes, level with the pack.
    ///   * FOLLOW: close behind one runner (picked by tapping its name on the board), its lane and the ones beside it.
    ///   * FINISH: the photo-finish camera, high in the stand level with the line, looking down along it: the line and
    ///     a few metres either side of it across a portrait screen.
    ///   * AUTO: PACK, and FINISH while somebody is within <see cref="finishCutAt"/> metres of the line or has just crossed
    ///     it (so a field strung out goes back to PACK between finishes); after the race PACK, settled on the finish.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class TrackCamera : MonoBehaviour
    {
        public enum Shot { Auto, Pack, Side, Follow, Finish }

        public MjTrack track;
        public Shot shot = Shot.Auto;
        [Tooltip("Width to keep in the picture across the track in the pack shot, metres: the lanes and a margin.")]
        public float frameWidth = 11f;
        [Tooltip("Width across the track in the follow shot, metres: the runner's lane and its neighbours' halves.")]
        public float followWidth = 3.6f;
        [Tooltip("Degrees below the horizon, the pack and follow shots.")]
        public float pitch = 24f;
        [Tooltip("The nearest the camera comes to what it frames, metres.")]
        public float minDistance = 4f;
        [Tooltip("Height looked at above the track, metres: about the chest.")]
        public float lookHeight = 1f;
        [Tooltip("Metres looked ahead of the pack's centre, towards the leader.")]
        public float leadAhead = 1.5f;
        [Tooltip("Degrees the camera is tipped up after framing: the runners sit lower in the picture, under the HUD's board.")]
        public float tiltUp = 4f;
        [Tooltip("The side shot: metres up, and metres out from the track's centre line toward the stand.")]
        public float sideHeight = 7f;
        public float sideOut = 12f;
        [Tooltip("The finish camera: metres past the line, up, and out toward the stand (in it, above the seats, under the roof).")]
        public Vector3 finishSpot = new Vector3(0.5f, 7f, 15f);
        [Tooltip("AUTO cuts to the finish camera when the leader is this many metres from the line.")]
        public float finishCutAt = 5f;
        [Tooltip("Seconds to settle on a moving framing.")]
        public float settle = 0.8f;

        /// <summary>The runner the follow shot is on; none is the pack shot.</summary>
        public MjTrack.Runner Target { get; private set; }
        /// <summary>The shot on screen now (AUTO resolved).</summary>
        public Shot Showing { get; private set; } = Shot.Pack;

        Camera _cam;
        Vector3 _posVel;
        Quaternion _rot;
        bool _cut = true;
        MjTrack.Runner _lastTarget;

        void Awake() => _cam = GetComponent<Camera>();

        /// <summary>The follow shot on this runner; null goes back to the shot before.</summary>
        public void Follow(MjTrack.Runner r)
        {
            Target = r;
            if (r != null) shot = Shot.Follow;
            else if (shot == Shot.Follow) shot = Shot.Auto;
        }

        /// <summary>The next shot of the four a viewer picks (FOLLOW starts from the leader).</summary>
        public void NextShot()
        {
            shot = shot == Shot.Auto ? Shot.Pack : shot == Shot.Pack ? Shot.Side : shot == Shot.Side ? Shot.Follow : shot == Shot.Follow ? Shot.Finish : Shot.Auto;
            if (shot == Shot.Follow && Target == null && track != null && track.Field.Count > 0) Target = track.Standings()[0];
        }

        public static string Name(Shot s) => s == Shot.Pack ? "PACK" : s == Shot.Side ? "SIDE" : s == Shot.Follow ? "FOLLOW" : s == Shot.Finish ? "FINISH" : "AUTO";

        Shot Resolve()
        {
            if (shot == Shot.Follow) return Target != null ? Shot.Follow : Shot.Pack;
            if (shot != Shot.Auto) return shot;
            return track.Phase == MjTrack.Stage.Racing && track.Race && NearTheLine() ? Shot.Finish : Shot.Pack;
        }

        /// <summary>Somebody still racing within <see cref="finishCutAt"/> of the line, or just over it.</summary>
        bool NearTheLine()
        {
            foreach (MjTrack.Runner r in track.Field)
            {
                if (r.dnf) continue;
                double toGo = track.distance - r.progress;
                if (!r.finished && toGo <= finishCutAt) return true;
                if (r.finished && toGo > -1.5) return true;
            }
            return false;
        }

        void LateUpdate()
        {
            if (track == null || !track.Ready) return;
            Shot now = Resolve();
            if (now != Showing || Target != _lastTarget) _cut = true;
            Showing = now;
            _lastTarget = Target;

            Vector3 at;
            Quaternion look;
            float z0 = track.transform.position.z, finishX = track.transform.position.x + track.distance;
            switch (now)
            {
                case Shot.Side:
                {
                    Vector3 pack = track.PackCentre(out _);
                    at = new Vector3(pack.x, sideHeight, z0 + sideOut);
                    look = Quaternion.LookRotation(new Vector3(pack.x, lookHeight * 0.8f, z0 - 1f) - at);
                    break;
                }
                case Shot.Follow:
                {
                    Vector3 p = Target.Position;
                    look = Quaternion.Euler(pitch * 0.75f, 90f, 0f);
                    at = new Vector3(p.x, lookHeight, p.z) - look * Vector3.forward * Distance(followWidth);
                    look *= Quaternion.Euler(-tiltUp, 0f, 0f);
                    break;
                }
                case Shot.Finish:
                    at = new Vector3(finishX + finishSpot.x, finishSpot.y, z0 + finishSpot.z);
                    look = Quaternion.LookRotation(new Vector3(finishX, 0.6f, z0) - at);
                    break;
                default:
                {
                    Vector3 pack = track.PackCentre(out float leaderX);
                    float x = track.Phase == MjTrack.Stage.Over && track.Race ? Mathf.Max(pack.x, finishX) : Mathf.Min(leaderX, pack.x + leadAhead);
                    look = Quaternion.Euler(pitch, 90f, 0f);          // down the track (+x), tipped down
                    at = new Vector3(x, lookHeight, z0) - look * Vector3.forward * Distance(frameWidth);
                    look *= Quaternion.Euler(-tiltUp, 0f, 0f);
                    break;
                }
            }
            if (_cut)
            {
                transform.SetPositionAndRotation(at, look);
                _posVel = Vector3.zero;
                _rot = look;
                _cut = false;
                return;
            }
            transform.position = Vector3.SmoothDamp(transform.position, at, ref _posVel, settle);
            _rot = Quaternion.Slerp(_rot, look, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f / Mathf.Max(0.05f, settle)));
            transform.rotation = _rot;
        }

        /// <summary>How far back the camera has to be for this width to fit across this screen.</summary>
        float Distance(float width)
        {
            float halfV = _cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float halfH = Mathf.Atan(Mathf.Tan(halfV) * Mathf.Max(0.1f, _cam.aspect));
            return Mathf.Max(minDistance, width * 0.5f / Mathf.Tan(halfH));
        }
    }
}
