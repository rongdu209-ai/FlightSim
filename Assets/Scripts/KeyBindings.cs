using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Rebindable keyboard controls plus the stick settings, saved in PlayerPrefs.
/// A binding is stored as the integer value of the key enum of whichever input backend is compiled in
/// (Key for the Input System package, KeyCode for the legacy Input Manager), under a backend-specific name.
/// </summary>
public static class KeyBindings
{
    public enum Action
    {
        PullUp, PushDown, RollLeft, RollRight, YawLeft, YawRight, ThrottleUp, ThrottleDown,
        Brake, Gun, Release, CycleWeapon, NextTarget, Flare, Chaff,
        Gear, Flaps, View, Padlock, Eject, Reset, WingmanOrder
    }

    public const int Count = 22;

    public static readonly string[] Labels =
    {
        "PULL UP", "PUSH DOWN", "ROLL LEFT", "ROLL RIGHT", "YAW LEFT", "YAW RIGHT", "THROTTLE UP", "THROTTLE DOWN",
        "BRAKE", "GUN", "RELEASE WEAPON", "NEXT WEAPON", "NEXT TARGET", "FLARE", "CHAFF",
        "GEAR", "FLAPS", "VIEW", "PADLOCK", "EJECT (x2)", "RESET", "WINGMAN ORDER"
    };

    static readonly string[] ShortLabels =
    {
        "pull", "push", "roll L", "roll R", "yaw L", "yaw R", "thr+", "thr-",
        "brake", "gun", "release", "weapon", "target", "flare", "chaff",
        "gear", "flaps", "view", "padlock", "eject x2", "reset", "wingman"
    };

#if ENABLE_INPUT_SYSTEM
    const string Prefix = "FlightSim.Key.IS.";
    public const string BackendNote = "Gamepad and joystick axes are read automatically.";
    static readonly int[] Defaults =
    {
        (int)Key.S, (int)Key.W, (int)Key.A, (int)Key.D, (int)Key.Q, (int)Key.E, (int)Key.LeftShift, (int)Key.LeftCtrl,
        (int)Key.B, (int)Key.Space, (int)Key.Enter, (int)Key.C, (int)Key.T, (int)Key.X, (int)Key.Z,
        (int)Key.G, (int)Key.F, (int)Key.V, (int)Key.P, (int)Key.Backspace, (int)Key.R, (int)Key.N
    };
#else
    const string Prefix = "FlightSim.Key.IM.";
    public const string BackendNote = "Legacy input: joystick buttons can be bound here; stick axes need the Input System package.";
    static readonly int[] Defaults =
    {
        (int)KeyCode.S, (int)KeyCode.W, (int)KeyCode.A, (int)KeyCode.D, (int)KeyCode.Q, (int)KeyCode.E,
        (int)KeyCode.LeftShift, (int)KeyCode.LeftControl,
        (int)KeyCode.B, (int)KeyCode.Space, (int)KeyCode.Return, (int)KeyCode.C, (int)KeyCode.T, (int)KeyCode.X, (int)KeyCode.Z,
        (int)KeyCode.G, (int)KeyCode.F, (int)KeyCode.V, (int)KeyCode.P, (int)KeyCode.Backspace, (int)KeyCode.R, (int)KeyCode.N
    };
#endif

    const string SensitivityPref = "FlightSim.Stick.Sensitivity";
    const string DeadZonePref = "FlightSim.Stick.DeadZone";
    const string InvertPref = "FlightSim.Stick.InvertPitch";

    static int[] keys;
    static float sensitivity = 1f, deadZone = 0.1f;
    static bool invertPitch;
    static string helpText;

    /// <summary>Multiplier on stick deflection (0.5 .. 1.5).</summary>
    public static float Sensitivity { get { Load(); return sensitivity; } }
    /// <summary>Stick movement below this is ignored (0 .. 0.3).</summary>
    public static float DeadZone { get { Load(); return deadZone; } }
    /// <summary>When set, pushing the stick forward pulls the nose up.</summary>
    public static bool InvertPitch { get { Load(); return invertPitch; } }

    static void Load()
    {
        if (keys != null) return;
        keys = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            int value = PlayerPrefs.GetInt(Prefix + i, Defaults[i]);
            keys[i] = IsValid(value) ? value : Defaults[i];
        }
        sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityPref, 1f), 0.5f, 1.5f);
        deadZone = Mathf.Clamp(PlayerPrefs.GetFloat(DeadZonePref, 0.1f), 0f, 0.3f);
        invertPitch = PlayerPrefs.GetInt(InvertPref, 0) != 0;
    }

    static bool IsValid(int value)
    {
#if ENABLE_INPUT_SYSTEM
        return value > 0 && value != (int)Key.IMESelected && System.Enum.IsDefined(typeof(Key), value);
#else
        return value > 0 && System.Enum.IsDefined(typeof(KeyCode), value);
#endif
    }

    /// <summary>True while the key bound to the action is held down.</summary>
    public static bool Held(Action action)
    {
        Load();
        int key = keys[(int)action];
#if ENABLE_INPUT_SYSTEM
        Keyboard kb = Keyboard.current;
        return kb != null && kb[(Key)key].isPressed;
#else
        return Input.GetKey((KeyCode)key);
#endif
    }

    /// <summary>True only on the frame the key bound to the action went down.</summary>
    public static bool Pressed(Action action)
    {
        Load();
        int key = keys[(int)action];
#if ENABLE_INPUT_SYSTEM
        Keyboard kb = Keyboard.current;
        return kb != null && kb[(Key)key].wasPressedThisFrame;
#else
        return Input.GetKeyDown((KeyCode)key);
#endif
    }

    /// <summary>Name of the key bound to the action, for display.</summary>
    public static string Name(int action)
    {
        Load();
#if ENABLE_INPUT_SYSTEM
        return ((Key)keys[action]).ToString();
#else
        return ((KeyCode)keys[action]).ToString();
#endif
    }

    /// <summary>
    /// The key that went down this frame, as a value for Set, or -1 if none did.
    /// Escape is never returned (it cancels a rebind), and neither are mouse buttons.
    /// </summary>
    public static int Capture()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard kb = Keyboard.current;
        if (kb == null) return -1;
        var all = kb.allKeys;
        for (int i = 0; i < all.Count; i++)
        {
            var control = all[i];
            if (control == null || !control.wasPressedThisFrame) continue;
            int value = (int)control.keyCode;
            if (control.keyCode != Key.Escape && IsValid(value)) return value;
        }
        return -1;
#else
        foreach (KeyCode code in System.Enum.GetValues(typeof(KeyCode)))
        {
            if (code == KeyCode.None || code == KeyCode.Escape) continue;
            if (code >= KeyCode.Mouse0 && code <= KeyCode.Mouse6) continue;
            if (Input.GetKeyDown(code)) return (int)code;
        }
        return -1;
#endif
    }

    /// <summary>
    /// Binds a key (a value from Capture) to an action. If another action already used that key,
    /// the two swap, so no key ever does two things.
    /// </summary>
    public static void Set(int action, int key)
    {
        Load();
        if (action < 0 || action >= Count || !IsValid(key)) return;
        for (int i = 0; i < Count; i++)
            if (i != action && keys[i] == key) keys[i] = keys[action];
        keys[action] = key;
        Save();
    }

    public static void ResetToDefaults()
    {
        Load();
        for (int i = 0; i < Count; i++) keys[i] = Defaults[i];
        sensitivity = 1f;
        deadZone = 0.1f;
        invertPitch = false;
        Save();
    }

    public static void SetStick(float newSensitivity, float newDeadZone, bool newInvertPitch)
    {
        Load();
        sensitivity = Mathf.Clamp(newSensitivity, 0.5f, 1.5f);
        deadZone = Mathf.Clamp(newDeadZone, 0f, 0.3f);
        invertPitch = newInvertPitch;
        Save();
    }

    static void Save()
    {
        for (int i = 0; i < Count; i++) PlayerPrefs.SetInt(Prefix + i, keys[i]);
        PlayerPrefs.SetFloat(SensitivityPref, sensitivity);
        PlayerPrefs.SetFloat(DeadZonePref, deadZone);
        PlayerPrefs.SetInt(InvertPref, invertPitch ? 1 : 0);
        PlayerPrefs.Save();
        helpText = null;
    }

    /// <summary>Applies the dead zone and sensitivity to one stick axis (-1..1).</summary>
    public static float ShapeAxis(float value)
    {
        Load();
        float magnitude = Mathf.Abs(value);
        if (magnitude <= deadZone) return 0f;
        float shaped = (magnitude - deadZone) / (1f - deadZone) * sensitivity;
        return Mathf.Sign(value) * Mathf.Clamp01(shaped);
    }

    /// <summary>One line listing the current keys, for the bottom of the screen.</summary>
    public static string HelpText()
    {
        Load();
        if (helpText == null)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < Count; i++)
                sb.Append(Name(i)).Append(' ').Append(ShortLabels[i]).Append("  ");
            sb.Append("RMB look  Esc menu");
            helpText = sb.ToString();
        }
        return helpText;
    }
}
