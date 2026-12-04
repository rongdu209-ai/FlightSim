using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Reads keyboard (rebindable, see KeyBindings) / mouse (and gamepad or joystick, when the Input System
/// package is active) and exposes
/// smoothed control axes in the range -1..1 plus button states.
/// Works with both the new Input System and the legacy Input Manager.
/// </summary>
public class AircraftInput : MonoBehaviour
{
    [Tooltip("How fast a control surface moves toward the requested deflection (per second).")]
    public float responsiveness = 4f;
    [Tooltip("When set, keyboard / mouse / gamepad are ignored and an AI pilot supplies the controls through SetControls.")]
    public bool aiControlled;

    /// <summary>+1 = pull up (nose up), -1 = push (nose down).</summary>
    public float Pitch { get; private set; }
    /// <summary>+1 = roll right.</summary>
    public float Roll { get; private set; }
    /// <summary>+1 = nose right.</summary>
    public float Yaw { get; private set; }
    /// <summary>+1 = increase throttle, -1 = decrease.</summary>
    public float ThrottleAxis { get; private set; }
    /// <summary>Held: wheel brakes on the ground, airbrake in the air.</summary>
    public bool Brake { get; private set; }
    /// <summary>Held: fire the gun.</summary>
    public bool FireGun { get; private set; }

    // The following are true only on the frame the key was pressed.
    public bool FireMissilePressed { get; private set; }
    public bool NextTargetPressed { get; private set; }
    public bool ReleaseFlarePressed { get; private set; }
    public bool ReleaseChaffPressed { get; private set; }
    public bool CycleWeaponPressed { get; private set; }
    public bool PadlockPressed { get; private set; }
    /// <summary>Cycles the wingman's orders.</summary>
    public bool WingmanOrderPressed { get; private set; }
    /// <summary>True on the second of two presses of the eject key within one second.</summary>
    public bool EjectPressed { get; private set; }
    /// <summary>Held: look around with the mouse.</summary>
    public bool LookHeld { get; private set; }
    /// <summary>Mouse movement this frame, in degrees of head rotation (x = right, y = up).</summary>
    public Vector2 LookDelta { get; private set; }

    float lastEjectPress = -10f;
    public bool ToggleGearPressed { get; private set; }
    public bool ToggleFlapsPressed { get; private set; }
    public bool ToggleViewPressed { get; private set; }
    public bool ResetPressed { get; private set; }

    /// <summary>Used by an AI pilot instead of the input devices. Only has an effect when aiControlled is set.</summary>
    public void SetControls(float pitch, float roll, float yaw, float throttleAxis, bool brake)
    {
        if (!aiControlled) return;
        Pitch = Mathf.Clamp(pitch, -1f, 1f);
        Roll = Mathf.Clamp(roll, -1f, 1f);
        Yaw = Mathf.Clamp(yaw, -1f, 1f);
        ThrottleAxis = Mathf.Clamp(throttleAxis, -1f, 1f);
        Brake = brake;
    }

    int resumeFrame;

    /// <summary>Drops every button state, so nothing pressed in the menu reaches the aircraft.</summary>
    void ClearPressed()
    {
        FireGun = false;
        FireMissilePressed = NextTargetPressed = ReleaseFlarePressed = ReleaseChaffPressed = false;
        CycleWeaponPressed = PadlockPressed = EjectPressed = WingmanOrderPressed = false;
        ToggleGearPressed = ToggleFlapsPressed = ToggleViewPressed = ResetPressed = false;
        LookHeld = false;
        LookDelta = Vector2.zero;
        ThrottleAxis = 0f;
        Brake = false;
        lastEjectPress = -10f;
    }

    void Update()
    {
        if (aiControlled) return;

        // Paused (the menu is open): the keys belong to the menu. Also skip the frame the game resumes on.
        if (Time.timeScale == 0f)
        {
            resumeFrame = Time.frameCount + 1;
            ClearPressed();
            return;
        }
        if (Time.frameCount <= resumeFrame)
        {
            ClearPressed();
            return;
        }

        float pitch = 0f, roll = 0f, yaw = 0f, throttle = 0f;
        bool brake = false, gun = false;
        bool padlock = false, ejectKey = false, look = false, wingmanOrder = false;
        Vector2 lookDelta = Vector2.zero;
        bool missile = false, nextTarget = false, flare = false, chaff = false, cycleWeapon = false, gear = false, flaps = false, toggleView = false, reset = false;

        // Keyboard: the rebindable keys (see KeyBindings; changed from the CONTROLS page of the menu).
        if (KeyBindings.Held(KeyBindings.Action.PullUp)) pitch += 1f;
        if (KeyBindings.Held(KeyBindings.Action.PushDown)) pitch -= 1f;
        if (KeyBindings.Held(KeyBindings.Action.RollRight)) roll += 1f;
        if (KeyBindings.Held(KeyBindings.Action.RollLeft)) roll -= 1f;
        if (KeyBindings.Held(KeyBindings.Action.YawRight)) yaw += 1f;
        if (KeyBindings.Held(KeyBindings.Action.YawLeft)) yaw -= 1f;
        if (KeyBindings.Held(KeyBindings.Action.ThrottleUp)) throttle += 1f;
        if (KeyBindings.Held(KeyBindings.Action.ThrottleDown)) throttle -= 1f;
        if (KeyBindings.Held(KeyBindings.Action.Brake)) brake = true;
        if (KeyBindings.Held(KeyBindings.Action.Gun)) gun = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Release)) missile = true;
        if (KeyBindings.Pressed(KeyBindings.Action.CycleWeapon)) cycleWeapon = true;
        if (KeyBindings.Pressed(KeyBindings.Action.NextTarget)) nextTarget = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Flare)) flare = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Chaff)) chaff = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Gear)) gear = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Flaps)) flaps = true;
        if (KeyBindings.Pressed(KeyBindings.Action.View)) toggleView = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Padlock)) padlock = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Eject)) ejectKey = true;
        if (KeyBindings.Pressed(KeyBindings.Action.Reset)) reset = true;
        if (KeyBindings.Pressed(KeyBindings.Action.WingmanOrder)) wingmanOrder = true;

        // Fixed extras: arrow keys, mouse, and (with the Input System package) gamepad and joystick.
#if ENABLE_INPUT_SYSTEM
        float invert = KeyBindings.InvertPitch ? -1f : 1f;
        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.downArrowKey.isPressed) pitch += 1f;
            if (kb.upArrowKey.isPressed) pitch -= 1f;
            if (kb.rightArrowKey.isPressed) roll += 1f;
            if (kb.leftArrowKey.isPressed) roll -= 1f;
        }

        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            if (mouse.leftButton.isPressed) gun = true;
            if (mouse.rightButton.isPressed)
            {
                look = true;
                lookDelta = mouse.delta.ReadValue() * 0.15f; // pixels -> degrees
            }
        }

        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            Vector2 stick = pad.leftStick.ReadValue();
            pitch += KeyBindings.ShapeAxis(-stick.y) * invert;   // stick back = pull up
            roll += KeyBindings.ShapeAxis(stick.x);
            yaw += KeyBindings.ShapeAxis(pad.rightStick.ReadValue().x);
            throttle += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
            if (pad.buttonSouth.isPressed) brake = true;
            if (pad.rightShoulder.isPressed) gun = true;
            if (pad.buttonEast.wasPressedThisFrame) missile = true;
            if (pad.buttonWest.wasPressedThisFrame) nextTarget = true;
            if (pad.leftShoulder.wasPressedThisFrame) flare = true;
            if (pad.dpad.left.wasPressedThisFrame) chaff = true;
            if (pad.dpad.right.wasPressedThisFrame) cycleWeapon = true;
            if (pad.dpad.down.wasPressedThisFrame) gear = true;
            if (pad.dpad.up.wasPressedThisFrame) flaps = true;
            if (pad.buttonNorth.wasPressedThisFrame) toggleView = true;
            if (pad.rightStickButton.wasPressedThisFrame) padlock = true;
            if (pad.startButton.wasPressedThisFrame) reset = true;
            if (pad.selectButton.wasPressedThisFrame) wingmanOrder = true;
        }

        // Flight stick: stick for pitch and roll, twist for rudder, trigger for the gun.
        Joystick joystick = Joystick.current;
        if (joystick != null)
        {
            Vector2 stick = joystick.stick.ReadValue();
            pitch += KeyBindings.ShapeAxis(-stick.y) * invert;
            roll += KeyBindings.ShapeAxis(stick.x);
            if (joystick.twist != null) yaw += KeyBindings.ShapeAxis(joystick.twist.ReadValue());
            if (joystick.trigger != null && joystick.trigger.isPressed) gun = true;
        }
#else
        if (Input.GetKey(KeyCode.DownArrow)) pitch += 1f;
        if (Input.GetKey(KeyCode.UpArrow)) pitch -= 1f;
        if (Input.GetKey(KeyCode.RightArrow)) roll += 1f;
        if (Input.GetKey(KeyCode.LeftArrow)) roll -= 1f;
        if (Input.GetMouseButton(0)) gun = true;
        if (Input.GetMouseButton(1))
        {
            look = true;
            lookDelta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 3f;
        }
#endif

        float step = responsiveness * Time.deltaTime;
        Pitch = Mathf.MoveTowards(Pitch, Mathf.Clamp(pitch, -1f, 1f), step);
        Roll = Mathf.MoveTowards(Roll, Mathf.Clamp(roll, -1f, 1f), step);
        Yaw = Mathf.MoveTowards(Yaw, Mathf.Clamp(yaw, -1f, 1f), step);
        ThrottleAxis = Mathf.Clamp(throttle, -1f, 1f);
        Brake = brake;
        FireGun = gun;
        FireMissilePressed = missile;
        NextTargetPressed = nextTarget;
        ReleaseFlarePressed = flare;
        ReleaseChaffPressed = chaff;
        CycleWeaponPressed = cycleWeapon;
        PadlockPressed = padlock;
        WingmanOrderPressed = wingmanOrder;
        LookHeld = look;
        LookDelta = lookDelta;

        // Eject needs two presses within a second, so it cannot happen by accident.
        bool eject = false;
        if (ejectKey)
        {
            if (Time.unscaledTime - lastEjectPress < 1f)
            {
                eject = true;
                lastEjectPress = -10f;
            }
            else
            {
                lastEjectPress = Time.unscaledTime;
            }
        }
        EjectPressed = eject;
        ToggleGearPressed = gear;
        ToggleFlapsPressed = flaps;
        ToggleViewPressed = toggleView;
        ResetPressed = reset;
    }
}
