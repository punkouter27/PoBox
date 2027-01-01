using UnityEngine;
using PoBox.Mj;
using PoBox.Sim;

namespace PoBox.Fx
{
    /// <summary>
    /// The ring-card walker: a body on the MuJoCo plugin with a footwork brain of her own (<see cref="MjCrew"/>,
    /// Training/models/crew/cardwalker, trained to walk with her right arm up, the card in her hand beside her head).
    /// In the break before a round she is stood at one side of the ring and walks across it through the middle, the
    /// round coming up on the card (T_RoundCard_N on its M_Card face). The rest of the
    /// time she waits out of sight, well away from the ring on MuJoCo's floor, not drawn. On a collision layer of her own.
    /// </summary>
    public class RingCardWalker : MonoBehaviour
    {
        public MjCrew crew;
        [Tooltip("The card faces for rounds 2, 3, ... in order (index 0 is round 2).")]
        public Texture2D[] cards = new Texture2D[0];
        [Tooltip("Seconds into the break she sets off, and her poised walking speed, m/s.")]
        public float startAfter = 1.5f, speed = 0.52f;
        [Tooltip("Where she waits off duty, metres from the ring's middle (Unity x, z): far out of frustum on MuJoCo's floor plane.")]
        public Vector2 offDuty = new Vector2(0f, 32f);

        Renderer[] _renderers;
        readonly System.Collections.Generic.List<Material> _cardFaces = new System.Collections.Generic.List<Material>(2);
        Referee _referee;
        bool _shown = true, _walking, _parked;
        int _round = -1;
        Vector3 _waypoint;
        float _nextSteerAt;

        void Start()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _referee = FindAnyObjectByType<Referee>();
            foreach (Renderer r in _renderers)
                foreach (Material m in r.materials)
                    if (m.name.StartsWith("M_Card")) _cardFaces.Add(m);
            Show(false);
        }

        /// <summary>Clears cached walk state so a restarted seeded bout starts with the walker parked identically.</summary>
        public void ResetForMatch()
        {
            _parked = false;
            _walking = false;
            _round = -1;
            _nextSteerAt = 0f;
            Show(false);
        }

        void FixedUpdate()
        {
            Bout bout = Bout.Instance;
            if (crew == null || !crew.Ready || bout == null || bout.red == null || bout.red.ring == null) return;
            Vector2 c = bout.red.ring.centre;
            float half = bout.red.ring.ringHalf - 0.7f;
            // From one side of the ring to the other through the middle, between the corners (the referee waits in a neutral one).
            Vector3 from = new Vector3(c.x - half, 0f, c.y + 0.3f), to = new Vector3(c.x + half, 0f, c.y - 0.3f);
            Vector3 park = new Vector3(c.x + offDuty.x, 0f, c.y + offDuty.y);
            if (!_parked) { crew.Place(park, Vector3.forward); _parked = true; }
            int next = bout.Round + 1;
            bool due = bout.Phase == BoutPhase.RoundBreak && next <= bout.rounds && bout.PhaseTime > startAfter;

            if (due && !_walking && _round != next)
            {
                // On: stood at the start, facing across, the card for the next round up.
                _round = next;
                SetCard(next);
                crew.Place(from, to - from);
                _waypoint = to;
                _nextSteerAt = 0f;
                _walking = true;
                Show(true);
            }
            if (_walking)
            {
                Vector3 me = crew.Position;
                // Debounce steering waypoint updates so her walking brain glides smoothly without mid-stride wobbles.
                if (SimClock.Now >= _nextSteerAt)
                {
                    Vector3 candidate = SteerAroundBodies(me, to, new Vector3(c.x, 0f, c.y), half, bout);
                    if (Vector3.Distance(candidate, _waypoint) > 0.35f || Vector3.Distance(me, _waypoint) < 0.55f)
                        _waypoint = candidate;
                    _nextSteerAt = SimClock.Now + 0.35f;
                }
                bool arrived = Vector3.Distance(new Vector3(me.x, 0f, me.z), to) < 0.45f;
                double walkSpeed = System.Math.Min(speed, 0.56);
                bool there = arrived || crew.GoTo(_waypoint, to + (to - from), walkSpeed, 0.4f, 0.65f, 0.65f);
                if (there || bout.Phase != BoutPhase.RoundBreak)
                {
                    // Off: back where nobody sees her.
                    _walking = false;
                    crew.Place(park, Vector3.forward);
                    Show(false);
                }
            }
            else if (bout.Phase != BoutPhase.RoundBreak)
            {
                _round = -1;
                if (_shown) Show(false);
            }
        }

        /// <summary>
        /// Steers around boxers walking to their stools or the referee standing in the ring during a break so the
        /// solid card walker never walks straight into another body.
        /// </summary>
        Vector3 SteerAroundBodies(Vector3 me, Vector3 goal, Vector3 centre, float half, Bout bout)
        {
            Vector3 toGoal = goal - me;
            toGoal.y = 0f;
            float dist = toGoal.magnitude;
            if (dist < 0.5f) return goal;
            Vector3 dir = toGoal / dist;
            Vector3 deflect = Vector3.zero;
            AddRepulsion(ref deflect, me, dir, bout.red != null && bout.red.pelvis != null ? bout.red.pelvis.transform.position : Vector3.zero, bout.red != null && bout.red.pelvis != null);
            AddRepulsion(ref deflect, me, dir, bout.blue != null && bout.blue.pelvis != null ? bout.blue.pelvis.transform.position : Vector3.zero, bout.blue != null && bout.blue.pelvis != null);
            if (_referee != null && _referee.crew != null && _referee.crew.Ready)
                AddRepulsion(ref deflect, me, dir, _referee.crew.Position, true);
            if (deflect.sqrMagnitude < 1e-4f) return goal;
            Vector3 steered = me + (dir * Mathf.Min(dist, 1.8f) + deflect);
            return new Vector3(
                Mathf.Clamp(steered.x, centre.x - half, centre.x + half),
                0f,
                Mathf.Clamp(steered.z, centre.z - half, centre.z + half));
        }

        static void AddRepulsion(ref Vector3 deflect, Vector3 me, Vector3 dir, Vector3 obs, bool valid)
        {
            if (!valid) return;
            Vector3 d = obs - me;
            d.y = 0f;
            float r = d.magnitude;
            const float clearance = 1.25f;
            if (r < 0.05f || r >= clearance) return;
            float ahead = Vector3.Dot(d, dir);
            if (ahead < -0.25f) return;
            Vector3 perp = Vector3.Cross(Vector3.up, dir);
            float side = Vector3.Dot(d, perp) >= 0f ? -1f : 1f;
            deflect += perp * (side * (clearance - r) * 1.15f);
        }

        void SetCard(int round)
        {
            int i = round - 2;
            if (_cardFaces.Count == 0 || i < 0 || i >= cards.Length || cards[i] == null) return;
            for (int k = 0; k < _cardFaces.Count; k++)
            {
                Material face = _cardFaces[k];
                if (face == null) continue;
                face.mainTexture = cards[i];
                if (face.HasProperty("_BaseMap")) face.SetTexture("_BaseMap", cards[i]);
                if (face.HasProperty("_BaseColor")) face.SetColor("_BaseColor", Color.white);
            }
        }

        void Show(bool on)
        {
            if (on == _shown || _renderers == null) return;
            _shown = on;
            foreach (Renderer r in _renderers) r.enabled = on;
        }
    }
}
