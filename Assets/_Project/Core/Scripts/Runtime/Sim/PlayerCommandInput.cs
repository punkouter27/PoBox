using System;
using PoBox.Mj;
using UnityEngine;

namespace PoBox.Sim
{
    /// <summary>
    /// Human-player input bridge for any of the 8 boxers in 1P, 2P, or Heavy Bag mode.
    /// Translates keyboard, gamepad, or touch/virtual UI commands into the 5-float command vector
    /// appended to the boxer's 108-float player policy observation: [move_fwd, move_lat, punch_l, punch_r, guard].
    ///
    /// Punch triggers latch for <see cref="punchWindowSeconds"/> (0.45 s, matching Training/envs/player.py's
    /// PUNCH_WINDOW_S) and clear early as soon as that hand lands cleanly, so quick taps reliably complete
    /// full physics-driven strikes at 50 Hz control rate.
    /// </summary>
    [DefaultExecutionOrder(-45)]
    public class PlayerCommandInput : MonoBehaviour
    {
        [Header("Target")]
        public MjBoxer boxer;
        public Fighter fighter;
        public MjRing ring;

        [Header("Control")]
        [Tooltip("0 = Player 1 (Red), 1 = Player 2 (Blue).")]
        public int playerSlot;
        [Tooltip("When true (2-player local mode), P1 uses WASD+F/G+LeftShift and P2 uses Arrows+J/K+RightShift so both share one keyboard without conflicts.")]
        public bool sharedKeyboard;
        [Tooltip("When false, zero commands are sent (e.g. if this prefab is idle or controlled by AI).")]
        public bool humanControlled = true;
        [Tooltip("Forward / backward speed scale (m/s, clamped to [-0.6, 1.0]).")]
        public float forwardSpeed = 1.0f;
        public float backwardSpeed = 0.6f;
        [Tooltip("Left / right strafe speed scale (m/s, clamped to [-0.6, 0.6]).")]
        public float strafeSpeed = 0.6f;
        [Tooltip("Commanded velocity ramp rate (m/s^2) during live physics so sharp keyboard reversals stay balanced (0 = instant).")]
        public float moveAccel = 3.2f;
        [Tooltip("Duration (s) a punch button press stays latched in the command vector if it has not landed yet.")]
        public float punchWindowSeconds = 0.45f;
        [Tooltip("When true (default for side-view 1P/2P), horizontal input moves toward screen-right/screen-left and depth input moves away/toward the camera, projected into the fighter's heading frame.")]
        public bool screenRelativeMovement = true;
        [Tooltip("Read hardware keyboard/gamepad input in Update(). Disable in automated tests that drive virtual inputs.")]
        public bool readHardwareInput = true;

        [Header("Player 1 Keyboard Bindings (Red)")]
        public KeyCode p1LeftPunchKey = KeyCode.F;
        public KeyCode p1LeftPunchAltKey = KeyCode.Q;
        public KeyCode p1RightPunchKey = KeyCode.G;
        public KeyCode p1RightPunchAltKey = KeyCode.E;
        public KeyCode p1GuardKey = KeyCode.Space;
        public KeyCode p1GuardAltKey = KeyCode.LeftShift;

        [Header("Player 2 Keyboard Bindings (Blue)")]
        public KeyCode p2LeftPunchKey = KeyCode.J;
        public KeyCode p2LeftPunchAltKey = KeyCode.Comma;
        public KeyCode p2RightPunchKey = KeyCode.K;
        public KeyCode p2RightPunchAltKey = KeyCode.Period;
        public KeyCode p2GuardKey = KeyCode.RightShift;
        public KeyCode p2GuardAltKey = KeyCode.L;

        Vector2 _virtualMove;
        bool _virtualGuard;
        Vector2 _hwMove;
        bool _hwGuard;
        bool _hwPolledThisFrame;
        float _punchLeftTimer;
        float _punchRightTimer;

        /// <summary>Current commanded [move_fwd, move_lat, punch_l, punch_r, guard] state for HUD/debug inspection.</summary>
        public float MoveForward { get; private set; }
        public float MoveLateral { get; private set; }
        public bool PunchLeftActive => _punchLeftTimer > 0f;
        public bool PunchRightActive => _punchRightTimer > 0f;
        public bool GuardActive { get; private set; }

        void Reset()
        {
            boxer = GetComponent<MjBoxer>();
            fighter = GetComponent<Fighter>();
        }

        void OnEnable()
        {
            if (boxer == null) boxer = GetComponent<MjBoxer>();
            if (fighter == null) fighter = GetComponent<Fighter>();
            if (ring != null) ring.PunchLanded += OnPunchLanded;
        }

        void OnDisable()
        {
            if (ring != null) ring.PunchLanded -= OnPunchLanded;
            ClearCommands();
        }

        /// <summary>Sets virtual thumbstick / touch movement in normalized [-1, 1] (x = right/left, y = forward/back).</summary>
        public void SetVirtualMove(Vector2 stick)
        {
            _virtualMove = Vector2.ClampMagnitude(stick, 1f);
        }

        /// <summary>Latches a left punch (jab / lead) command pulse.</summary>
        public void TriggerLeftPunch() => _punchLeftTimer = Mathf.Max(0.02f, punchWindowSeconds);

        /// <summary>Latches a right punch (cross / rear) command pulse.</summary>
        public void TriggerRightPunch() => _punchRightTimer = Mathf.Max(0.02f, punchWindowSeconds);

        /// <summary>Holds or releases virtual guard / block.</summary>
        public void SetVirtualGuard(bool active) => _virtualGuard = active;

        /// <summary>Clears all latched commands immediately (e.g. on knockdown, round break, or reset).</summary>
        public void ClearCommands()
        {
            _virtualMove = Vector2.zero;
            _virtualGuard = false;
            _hwMove = Vector2.zero;
            _hwGuard = false;
            _hwPolledThisFrame = false;
            _punchLeftTimer = 0f;
            _punchRightTimer = 0f;
            MoveForward = 0f;
            MoveLateral = 0f;
            GuardActive = false;
            if (boxer != null) boxer.ClearPlayerCommand();
        }

        void OnPunchLanded(MjBoxer attacker, int hand, bool head, float speed, Vector3 at)
        {
            if (attacker != boxer) return;
            if (hand == 0) _punchLeftTimer = 0f;
            else if (hand == 1) _punchRightTimer = 0f;
        }

        /// <summary>
        /// Projects 2D screen-space stick input (x = screen right, y = into screen) into the fighter's
        /// horizontal heading frame: returns (localFwd, localLeft) where +localLeft matches MuJoCo +y.
        /// </summary>
        public static Vector2 ProjectScreenMove(Vector2 rawMove, Vector3 camForward, Vector3 camRight, Vector3 fighterForward)
        {
            Vector3 cf = Vector3.ProjectOnPlane(camForward, Vector3.up);
            Vector3 cr = Vector3.ProjectOnPlane(camRight, Vector3.up);
            Vector3 ff = Vector3.ProjectOnPlane(fighterForward, Vector3.up);
            if (cf.sqrMagnitude < 1e-6f || cr.sqrMagnitude < 1e-6f || ff.sqrMagnitude < 1e-6f)
                return new Vector2(rawMove.y, -rawMove.x);
            cf.Normalize();
            cr.Normalize();
            ff.Normalize();
            Vector3 fLeft = Vector3.Cross(ff, Vector3.up);
            Vector3 world = cr * rawMove.x + cf * rawMove.y;
            return new Vector2(Vector3.Dot(world, ff), Vector3.Dot(world, fLeft));
        }

        /// <summary>Explicitly advances command timers and pushes the 5-float command to <see cref="MjBoxer"/> (testable in EditMode).</summary>
        public void StepCommands(float dt, Vector2 rawMove, bool guardPressed, Transform cameraTransform = null)
        {
            if (!humanControlled || boxer == null)
            {
                if (boxer != null) boxer.ClearPlayerCommand();
                return;
            }

            bool down = fighter != null && fighter.IsDown;
            bool blockedByBout = Bout.Instance != null && (!Bout.Fighting || Bout.Instance.Paused);
            if (down || blockedByBout)
            {
                _punchLeftTimer = 0f;
                _punchRightTimer = 0f;
                MoveForward = 0f;
                MoveLateral = 0f;
                GuardActive = false;
                boxer.ClearPlayerCommand();
                return;
            }

            if (dt > 0f)
            {
                _punchLeftTimer = Mathf.Max(0f, _punchLeftTimer - dt);
                _punchRightTimer = Mathf.Max(0f, _punchRightTimer - dt);
            }

            float localFwd, localLeft;
            Transform cam = cameraTransform != null ? cameraTransform : (Camera.main != null ? Camera.main.transform : null);
            if (screenRelativeMovement && cam != null && boxer.Bound)
            {
                Vector2 proj = ProjectScreenMove(rawMove, cam.forward, cam.right, boxer.Forward);
                localFwd = proj.x;
                localLeft = proj.y;
            }
            else
            {
                // Fallback heading-relative: y = forward/back, x = right/left (+left = -x in MuJoCo heading).
                localFwd = rawMove.y;
                localLeft = -rawMove.x;
            }

            float fwd = localFwd >= 0f ? localFwd * forwardSpeed : localFwd * backwardSpeed;
            float lat = localLeft * strafeSpeed;

            float targetFwd = Mathf.Clamp(fwd, (float)MjBoxer.PlayerFwdMin, (float)MjBoxer.PlayerFwdMax);
            float targetLat = Mathf.Clamp(lat, -(float)MjBoxer.PlayerLatMax, (float)MjBoxer.PlayerLatMax);
            if (dt > 0f && boxer.Bound && moveAccel > 0f)
            {
                float maxDelta = moveAccel * dt;
                MoveForward = Mathf.MoveTowards(MoveForward, targetFwd, maxDelta);
                MoveLateral = Mathf.MoveTowards(MoveLateral, targetLat, maxDelta);
            }
            else
            {
                MoveForward = targetFwd;
                MoveLateral = targetLat;
            }
            GuardActive = guardPressed;

            boxer.SetPlayerCommand(MoveForward, MoveLateral, _punchLeftTimer > 0f, _punchRightTimer > 0f, GuardActive);
        }

        void Update()
        {
            bool menuOrPaused = PoBox.UI.HudView.AnyMenuOpen || (Bout.Instance != null && Bout.Instance.Paused);
            if (!humanControlled || !readHardwareInput || menuOrPaused)
            {
                _hwMove = Vector2.zero;
                _hwGuard = false;
                _hwPolledThisFrame = false;
                return;
            }

            PollHardwareState();
            _hwPolledThisFrame = true;

            if (playerSlot == 0)
            {
                bool lp = Input.GetKeyDown(p1LeftPunchKey) || Input.GetKeyDown(p1LeftPunchAltKey) || Input.GetKeyDown(KeyCode.Joystick1Button2);
                bool rp = Input.GetKeyDown(p1RightPunchKey) || Input.GetKeyDown(p1RightPunchAltKey) || Input.GetKeyDown(KeyCode.Joystick1Button1);
                if (!sharedKeyboard)
                {
                    lp = lp || Input.GetKeyDown(p2LeftPunchKey) || Input.GetKeyDown(KeyCode.JoystickButton2);
                    rp = rp || Input.GetKeyDown(p2RightPunchKey) || Input.GetKeyDown(KeyCode.JoystickButton1);
                }
                if (lp) TriggerLeftPunch();
                if (rp) TriggerRightPunch();
            }
            else
            {
                if (Input.GetKeyDown(p2LeftPunchKey) || Input.GetKeyDown(p2LeftPunchAltKey) || Input.GetKeyDown(KeyCode.Keypad1) || Input.GetKeyDown(KeyCode.Joystick2Button2))
                    TriggerLeftPunch();
                if (Input.GetKeyDown(p2RightPunchKey) || Input.GetKeyDown(p2RightPunchAltKey) || Input.GetKeyDown(KeyCode.Keypad2) || Input.GetKeyDown(KeyCode.Joystick2Button1))
                    TriggerRightPunch();
            }
        }

        void PollHardwareState()
        {
            Vector2 hw = ReadKeyboardMove();
            if (!sharedKeyboard && playerSlot == 0 && hw.sqrMagnitude < 0.01f)
            {
                Vector2 axis = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
                if (axis.sqrMagnitude > 1f) axis.Normalize();
                hw = axis;
            }
            _hwMove = hw;

            if (playerSlot == 0)
            {
                bool g = Input.GetKey(p1GuardKey)
                    || Input.GetKey(p1GuardAltKey)
                    || Input.GetKey(KeyCode.Joystick1Button0)
                    || Input.GetKey(KeyCode.Joystick1Button4);
                if (!sharedKeyboard)
                    g = g || Input.GetKey(p2GuardAltKey) || Input.GetKey(KeyCode.JoystickButton0);
                _hwGuard = g;
            }
            else
            {
                _hwGuard = Input.GetKey(p2GuardKey)
                    || Input.GetKey(p2GuardAltKey)
                    || Input.GetKey(KeyCode.Keypad0)
                    || Input.GetKey(KeyCode.Joystick2Button0)
                    || Input.GetKey(KeyCode.Joystick2Button4);
            }
        }

        Vector2 ReadKeyboardMove()
        {
            float x = 0f, y = 0f;
            if (playerSlot == 0)
            {
                if (Input.GetKey(KeyCode.A)) x -= 1f;
                if (Input.GetKey(KeyCode.D)) x += 1f;
                if (Input.GetKey(KeyCode.W)) y += 1f;
                if (Input.GetKey(KeyCode.S)) y -= 1f;
                if (!sharedKeyboard)
                {
                    if (Input.GetKey(KeyCode.LeftArrow)) x -= 1f;
                    if (Input.GetKey(KeyCode.RightArrow)) x += 1f;
                    if (Input.GetKey(KeyCode.UpArrow)) y += 1f;
                    if (Input.GetKey(KeyCode.DownArrow)) y -= 1f;
                }
            }
            else
            {
                if (Input.GetKey(KeyCode.LeftArrow)) x -= 1f;
                if (Input.GetKey(KeyCode.RightArrow)) x += 1f;
                if (Input.GetKey(KeyCode.UpArrow)) y += 1f;
                if (Input.GetKey(KeyCode.DownArrow)) y -= 1f;
            }
            Vector2 v = new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
            return v.sqrMagnitude > 1f ? v.normalized : v;
        }

        void FixedUpdate()
        {
            Vector2 move = _virtualMove;
            bool guard = _virtualGuard;

            if (readHardwareInput)
            {
                if (!_hwPolledThisFrame) PollHardwareState();
                if (_hwMove.sqrMagnitude > move.sqrMagnitude) move = _hwMove;
                guard = guard || _hwGuard;
            }

            StepCommands(Time.fixedDeltaTime, move, guard);
        }
    }
}
