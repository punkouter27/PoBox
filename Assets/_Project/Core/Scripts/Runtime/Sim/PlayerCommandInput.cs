using System;
using PoBox.Mj;
using UnityEngine;

namespace PoBox.Sim
{
    /// <summary>
    /// Human-player input bridge for any of the 8 boxers in 1P, 2P, or Heavy Bag mode.
    /// Translates keyboard, gamepad, or touch/virtual UI commands into the 9-float command vector
    /// appended to the boxer's 112-float player policy observation:
    /// [move_fwd, move_lat, punch_l, punch_r, guard, hook_l, hook_r, upper_l, upper_r].
    /// Legacy 108-float player policies automatically consume the first 5 channels.
    ///
    /// Punch triggers latch for <see cref="punchWindowSeconds"/> (0.45 s, matching Training/envs/player.py's
    /// PUNCH_WINDOW_S) and clear early as soon as that hand lands cleanly, so quick taps reliably complete
    /// full physics-driven strikes at 50 Hz control rate.
    /// </summary>
    [DefaultExecutionOrder(-45)]
    public class PlayerCommandInput : MonoBehaviour
    {
        public enum PunchKind
        {
            None = 0,
            Jab = 1,
            Hook = 2,
            Uppercut = 3,
        }

        [Header("Target")]
        public MjBoxer boxer;
        public Fighter fighter;
        public MjRing ring;

        [Header("Control")]
        [Tooltip("0 = Player 1 (Red), 1 = Player 2 (Blue).")]
        public int playerSlot;
        [Tooltip("When true (2-player local mode), P1 uses WASD + R/T (jab) F/G (hook) V/B (uppercut) + Shift and P2 uses Arrows + Numpad 7/4 (jab) 8/5 (hook) 9/6 (uppercut) + RShift/Num0.")]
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

        [Header("Player 1 Keyboard Bindings (Red: WASD + R/T Jab, F/G Hook, V/B Uppercut)")]
        public KeyCode p1LeftJabKey = KeyCode.R;
        public KeyCode p1RightJabKey = KeyCode.T;
        public KeyCode p1LeftHookKey = KeyCode.F;
        public KeyCode p1RightHookKey = KeyCode.G;
        public KeyCode p1LeftUppercutKey = KeyCode.V;
        public KeyCode p1RightUppercutKey = KeyCode.B;
        public KeyCode p1GuardKey = KeyCode.Space;
        public KeyCode p1GuardAltKey = KeyCode.LeftShift;

        [Header("Player 2 Keyboard Bindings (Blue: Arrows + Num 7/4 or U/I Jab, 8/5 or J/K Hook, 9/6 or N/M Uppercut)")]
        public KeyCode p2LeftJabKey = KeyCode.Keypad7;
        public KeyCode p2RightJabKey = KeyCode.Keypad4;
        public KeyCode p2LeftHookKey = KeyCode.Keypad8;
        public KeyCode p2RightHookKey = KeyCode.Keypad5;
        public KeyCode p2LeftUppercutKey = KeyCode.Keypad9;
        public KeyCode p2RightUppercutKey = KeyCode.Keypad6;
        public KeyCode p2LeftJabAltKey = KeyCode.U;
        public KeyCode p2RightJabAltKey = KeyCode.I;
        public KeyCode p2LeftHookAltKey = KeyCode.J;
        public KeyCode p2RightHookAltKey = KeyCode.K;
        public KeyCode p2LeftUppercutAltKey = KeyCode.N;
        public KeyCode p2RightUppercutAltKey = KeyCode.M;
        public KeyCode p2GuardKey = KeyCode.RightShift;
        public KeyCode p2GuardAltKey = KeyCode.Keypad0;
        public KeyCode p2GuardSlashKey = KeyCode.Slash;

        Vector2 _virtualMove;
        bool _virtualGuard;
        Vector2 _hwMove;
        bool _hwGuard;
        bool _hwPolledThisFrame;
        float _punchLeftTimer;
        float _punchRightTimer;
        PunchKind _leftPunchKind;
        PunchKind _rightPunchKind;
        PunchKind _recentLeftKind;
        PunchKind _recentRightKind;
        float _recentLeftAt = -99f;
        float _recentRightAt = -99f;

        /// <summary>Current commanded state for HUD/debug inspection.</summary>
        public float MoveForward { get; private set; }
        public float MoveLateral { get; private set; }
        public bool PunchLeftActive => _punchLeftTimer > 0f;
        public bool PunchRightActive => _punchRightTimer > 0f;
        public PunchKind LeftPunchKind => _punchLeftTimer > 0f ? _leftPunchKind : PunchKind.None;
        public PunchKind RightPunchKind => _punchRightTimer > 0f ? _rightPunchKind : PunchKind.None;
        public bool HookLeftActive => _punchLeftTimer > 0f && _leftPunchKind == PunchKind.Hook;
        public bool HookRightActive => _punchRightTimer > 0f && _rightPunchKind == PunchKind.Hook;
        public bool UpperLeftActive => _punchLeftTimer > 0f && _leftPunchKind == PunchKind.Uppercut;
        public bool UpperRightActive => _punchRightTimer > 0f && _rightPunchKind == PunchKind.Uppercut;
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

        /// <summary>Latches a left jab command pulse.</summary>
        public void TriggerLeftJab() => TriggerLeft(PunchKind.Jab);

        /// <summary>Latches a right jab / straight cross command pulse.</summary>
        public void TriggerRightJab() => TriggerRight(PunchKind.Jab);

        /// <summary>Latches a left hook command pulse.</summary>
        public void TriggerLeftHook() => TriggerLeft(PunchKind.Hook);

        /// <summary>Latches a right hook command pulse.</summary>
        public void TriggerRightHook() => TriggerRight(PunchKind.Hook);

        /// <summary>Latches a left uppercut command pulse.</summary>
        public void TriggerLeftUppercut() => TriggerLeft(PunchKind.Uppercut);

        /// <summary>Latches a right uppercut command pulse.</summary>
        public void TriggerRightUppercut() => TriggerRight(PunchKind.Uppercut);

        /// <summary>Backwards-compatible alias for left jab (used by touch UI and tests).</summary>
        public void TriggerLeftPunch() => TriggerLeftJab();

        /// <summary>Backwards-compatible alias for right jab/cross (used by touch UI and tests).</summary>
        public void TriggerRightPunch() => TriggerRightJab();

        void TriggerLeft(PunchKind kind)
        {
            _leftPunchKind = kind;
            _recentLeftKind = kind;
            _recentLeftAt = Time.time;
            _punchLeftTimer = Mathf.Max(0.02f, punchWindowSeconds);
        }

        void TriggerRight(PunchKind kind)
        {
            _rightPunchKind = kind;
            _recentRightKind = kind;
            _recentRightAt = Time.time;
            _punchRightTimer = Mathf.Max(0.02f, punchWindowSeconds);
        }

        /// <summary>Clears the active punch latch for <paramref name="hand"/> (0 = left, 1 = right) when a strike lands (e.g. Heavy Bag hit).</summary>
        public void NotifyHandLanded(int hand)
        {
            if (hand == 0) { _punchLeftTimer = 0f; _leftPunchKind = PunchKind.None; }
            else if (hand == 1) { _punchRightTimer = 0f; _rightPunchKind = PunchKind.None; }
        }

        /// <summary>
        /// Returns the exact human-commanded <see cref="PunchType"/> (<c>Jab</c>, <c>Cross</c>, <c>Hook</c>, or <c>Uppercut</c>)
        /// for <paramref name="hand"/> (0 = left, 1 = right) while active or within the recent punch window so HUD
        /// badges and commentary always call out the player's chosen strike even after impact clears the latch.
        /// </summary>
        public bool TryGetCommandedPunchType(int hand, out PunchType type)
        {
            PunchKind kind = hand == 0 ? LeftPunchKind : RightPunchKind;
            if (kind == PunchKind.None)
            {
                float at = hand == 0 ? _recentLeftAt : _recentRightAt;
                if (Time.time - at <= Mathf.Max(0.6f, punchWindowSeconds + 0.2f))
                    kind = hand == 0 ? _recentLeftKind : _recentRightKind;
            }
            switch (kind)
            {
                case PunchKind.Jab: type = hand == 0 ? PunchType.Jab : PunchType.Cross; return true;
                case PunchKind.Hook: type = PunchType.Hook; return true;
                case PunchKind.Uppercut: type = PunchType.Uppercut; return true;
                default: type = hand == 0 ? PunchType.Jab : PunchType.Cross; return false;
            }
        }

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
            _leftPunchKind = PunchKind.None;
            _rightPunchKind = PunchKind.None;
            _recentLeftKind = PunchKind.None;
            _recentRightKind = PunchKind.None;
            _recentLeftAt = -99f;
            _recentRightAt = -99f;
            MoveForward = 0f;
            MoveLateral = 0f;
            GuardActive = false;
            if (boxer != null) boxer.ClearPlayerCommand();
        }

        void OnPunchLanded(MjBoxer attacker, int hand, bool head, float speed, Vector3 at)
        {
            if (attacker != boxer) return;
            if (hand == 0) { _punchLeftTimer = 0f; _leftPunchKind = PunchKind.None; }
            else if (hand == 1) { _punchRightTimer = 0f; _rightPunchKind = PunchKind.None; }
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
                _leftPunchKind = PunchKind.None;
                _rightPunchKind = PunchKind.None;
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
                if (_punchLeftTimer <= 0f) _leftPunchKind = PunchKind.None;
                if (_punchRightTimer <= 0f) _rightPunchKind = PunchKind.None;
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

            bool lp = _punchLeftTimer > 0f;
            bool rp = _punchRightTimer > 0f;
            boxer.SetPlayerCommand(
                MoveForward,
                MoveLateral,
                lp,
                rp,
                GuardActive,
                lp && _leftPunchKind == PunchKind.Hook,
                rp && _rightPunchKind == PunchKind.Hook,
                lp && _leftPunchKind == PunchKind.Uppercut,
                rp && _rightPunchKind == PunchKind.Uppercut);
        }

        void Update()
        {
            bool menuOrPaused = PoBox.UI.HudView.AnyMenuOpen
                || PoBox.UI.TrainingBagView.AnyMenuOpen
                || (Bout.Instance != null && Bout.Instance.Paused)
                || Time.timeScale <= 0f;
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
                bool lJab = Input.GetKeyDown(p1LeftJabKey) || Input.GetKeyDown(KeyCode.Joystick1Button2);
                bool rJab = Input.GetKeyDown(p1RightJabKey) || Input.GetKeyDown(KeyCode.Joystick1Button1);
                bool lHook = Input.GetKeyDown(p1LeftHookKey);
                bool rHook = Input.GetKeyDown(p1RightHookKey);
                bool lUpper = Input.GetKeyDown(p1LeftUppercutKey);
                bool rUpper = Input.GetKeyDown(p1RightUppercutKey);
                if (!sharedKeyboard)
                {
                    // Ergonomic two-handed 1P bindings (WASD left hand + J/K Jab, U/I Hook, O/L Uppercut right hand)
                    // in addition to R/T, F/G, V/B and Numpad so players can move and punch simultaneously.
                    lJab = lJab || Input.GetKeyDown(KeyCode.J) || Input.GetKeyDown(p2LeftJabKey) || Input.GetKeyDown(KeyCode.JoystickButton2);
                    rJab = rJab || Input.GetKeyDown(KeyCode.K) || Input.GetKeyDown(p2RightJabKey) || Input.GetKeyDown(KeyCode.JoystickButton1);
                    lHook = lHook || Input.GetKeyDown(KeyCode.U) || Input.GetKeyDown(p2LeftHookKey);
                    rHook = rHook || Input.GetKeyDown(KeyCode.I) || Input.GetKeyDown(p2RightHookKey);
                    lUpper = lUpper || Input.GetKeyDown(KeyCode.O) || Input.GetKeyDown(p2LeftUppercutKey);
                    rUpper = rUpper || Input.GetKeyDown(KeyCode.L) || Input.GetKeyDown(p2RightUppercutKey);
                }
                if (lJab) TriggerLeftJab();
                if (lHook) TriggerLeftHook();
                if (lUpper) TriggerLeftUppercut();
                if (rJab) TriggerRightJab();
                if (rHook) TriggerRightHook();
                if (rUpper) TriggerRightUppercut();
            }
            else
            {
                if (Input.GetKeyDown(p2LeftJabKey) || Input.GetKeyDown(p2LeftJabAltKey) || Input.GetKeyDown(KeyCode.Joystick2Button2)) TriggerLeftJab();
                if (Input.GetKeyDown(p2LeftHookKey) || Input.GetKeyDown(p2LeftHookAltKey)) TriggerLeftHook();
                if (Input.GetKeyDown(p2LeftUppercutKey) || Input.GetKeyDown(p2LeftUppercutAltKey)) TriggerLeftUppercut();
                if (Input.GetKeyDown(p2RightJabKey) || Input.GetKeyDown(p2RightJabAltKey) || Input.GetKeyDown(KeyCode.Joystick2Button1)) TriggerRightJab();
                if (Input.GetKeyDown(p2RightHookKey) || Input.GetKeyDown(p2RightHookAltKey)) TriggerRightHook();
                if (Input.GetKeyDown(p2RightUppercutKey) || Input.GetKeyDown(p2RightUppercutAltKey)) TriggerRightUppercut();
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
                    || Input.GetKey(p2GuardSlashKey)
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
