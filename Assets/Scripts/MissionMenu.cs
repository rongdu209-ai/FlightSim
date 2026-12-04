using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Mission set-up screen, drawn with IMGUI: mission, difficulty, wingman, time of day and weather,
/// plus a CONTROLS page for key rebinding and stick settings.
/// Open at start-up; Esc reopens it. The game is paused (Time.timeScale = 0) while it is open.
/// Everything can be done from the keyboard as well as with the mouse.
/// </summary>
public class MissionMenu : MonoBehaviour
{
    public MissionManager mission;
    public EnvironmentController environment;

    public bool Open { get; private set; }

    static readonly string[] OffOn = { "OFF", "ON" };

    int selectedMission = 1;
    int difficulty = 1;
    int wingman = 1;
    int timeOfDay = 0;
    int weather = 0;
    // CONTROLS page: key rebinding and stick settings.
    bool controlsPage;
    int selectedAction;
    bool capturing;
    GUIStyle title, text, rowLabel, button, selectedButton;

    void Awake()
    {
        SetOpen(true);
    }

    void OnDestroy()
    {
        Time.timeScale = 1f;
    }

    void SetOpen(bool open)
    {
        Open = open;
        Time.timeScale = open ? 0f : 1f;
    }

    void ToggleUnlockAll()
    {
        MissionManager.UnlockAll = !MissionManager.UnlockAll;
        // Locks back on: fall back to the newest mission the campaign has opened.
        if (!MissionManager.IsUnlocked(selectedMission)) selectedMission = MissionManager.Unlocked;
    }

    void StartMission()
    {
        if (!MissionManager.IsUnlocked(selectedMission)) return;
        if (environment != null) environment.Apply(timeOfDay, weather);
        if (mission != null) mission.Begin(selectedMission, difficulty, wingman == 1);
        SetOpen(false);
    }

    /// <summary>
    /// Keyboard control of the menu. Read here (not from IMGUI events) so that it also works
    /// when the project only has the new Input System enabled. Update still runs while paused.
    /// </summary>
    void Update()
    {
        bool esc = false, enter = false, keyDifficulty = false, keyWingman = false, keyTime = false, keyWeather = false;
        bool keyControls = false, up = false, down = false, left = false, right = false;
        bool del = false, keyInvert = false, pageUp = false, pageDown = false, keyUnlock = false;
        int digit = -1;
#if ENABLE_INPUT_SYSTEM
        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            esc = kb.escapeKey.wasPressedThisFrame;
            enter = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
            keyDifficulty = kb.dKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame;
            keyWingman = kb.wKey.wasPressedThisFrame;
            keyTime = kb.tKey.wasPressedThisFrame;
            keyWeather = kb.cKey.wasPressedThisFrame;
            keyControls = kb.kKey.wasPressedThisFrame;
            up = kb.upArrowKey.wasPressedThisFrame;
            down = kb.downArrowKey.wasPressedThisFrame;
            left = kb.leftArrowKey.wasPressedThisFrame;
            right = kb.rightArrowKey.wasPressedThisFrame;
            del = kb.deleteKey.wasPressedThisFrame;
            keyInvert = kb.iKey.wasPressedThisFrame;
            pageUp = kb.pageUpKey.wasPressedThisFrame;
            pageDown = kb.pageDownKey.wasPressedThisFrame;
            if (kb.digit1Key.wasPressedThisFrame) digit = 0;
            if (kb.digit2Key.wasPressedThisFrame) digit = 1;
            if (kb.digit3Key.wasPressedThisFrame) digit = 2;
            if (kb.digit4Key.wasPressedThisFrame) digit = 3;
            if (kb.digit5Key.wasPressedThisFrame) digit = 4;
            keyUnlock = kb.uKey.wasPressedThisFrame;
        }
#else
        esc = Input.GetKeyDown(KeyCode.Escape);
        enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        keyDifficulty = Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.Tab);
        keyWingman = Input.GetKeyDown(KeyCode.W);
        keyTime = Input.GetKeyDown(KeyCode.T);
        keyWeather = Input.GetKeyDown(KeyCode.C);
        keyControls = Input.GetKeyDown(KeyCode.K);
        keyUnlock = Input.GetKeyDown(KeyCode.U);
        up = Input.GetKeyDown(KeyCode.UpArrow);
        down = Input.GetKeyDown(KeyCode.DownArrow);
        left = Input.GetKeyDown(KeyCode.LeftArrow);
        right = Input.GetKeyDown(KeyCode.RightArrow);
        del = Input.GetKeyDown(KeyCode.Delete);
        keyInvert = Input.GetKeyDown(KeyCode.I);
        pageUp = Input.GetKeyDown(KeyCode.PageUp);
        pageDown = Input.GetKeyDown(KeyCode.PageDown);
        for (int i = 0; i < MissionManager.Missions.Length; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i)) digit = i;
#endif

        if (Open && controlsPage)
        {
            if (capturing)
            {
                // Waiting for the key to bind. Esc cancels.
                if (esc)
                {
                    capturing = false;
                }
                else
                {
                    int key = KeyBindings.Capture();
                    if (key >= 0)
                    {
                        KeyBindings.Set(selectedAction, key);
                        capturing = false;
                    }
                }
            }
            else if (esc || keyControls) controlsPage = false;
            else if (up) selectedAction = (selectedAction + KeyBindings.Count - 1) % KeyBindings.Count;
            else if (down) selectedAction = (selectedAction + 1) % KeyBindings.Count;
            else if (enter) capturing = true;
            else if (del) KeyBindings.ResetToDefaults();
            else if (left || right)
                KeyBindings.SetStick(KeyBindings.Sensitivity + (right ? 0.1f : -0.1f), KeyBindings.DeadZone, KeyBindings.InvertPitch);
            else if (pageUp || pageDown)
                KeyBindings.SetStick(KeyBindings.Sensitivity, KeyBindings.DeadZone + (pageUp ? 0.05f : -0.05f), KeyBindings.InvertPitch);
            else if (keyInvert)
                KeyBindings.SetStick(KeyBindings.Sensitivity, KeyBindings.DeadZone, !KeyBindings.InvertPitch);
            return;
        }

        bool started = mission != null && mission.CurrentState != MissionManager.State.NotStarted;
        if (esc)
        {
            // Esc opens the menu, and closes it again if a mission is already running.
            if (!Open) SetOpen(true);
            else if (started) SetOpen(false);
        }
        else if (Open)
        {
            if (digit >= 0 && digit < MissionManager.Missions.Length)
            {
                if (MissionManager.IsUnlocked(digit)) selectedMission = digit;
            }
            else if (keyUnlock) ToggleUnlockAll();
            else if (keyDifficulty) difficulty = (difficulty + 1) % MissionManager.DifficultyNames.Length;
            else if (keyWingman) wingman = (wingman + 1) % OffOn.Length;
            else if (keyTime) timeOfDay = (timeOfDay + 1) % EnvironmentController.TimeNames.Length;
            else if (keyWeather) weather = (weather + 1) % EnvironmentController.WeatherNames.Length;
            else if (keyControls) controlsPage = true;
            else if (enter) StartMission();
        }
    }

    void OnGUI()
    {
        GUI.depth = -10; // draw on top of the HUD
        if (!Open) return;

        float s = Screen.height / 720f;
        if (title == null)
        {
            title = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            title.normal.textColor = Color.white;
            text = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft, wordWrap = true };
            text.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            rowLabel = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold };
            rowLabel.normal.textColor = Color.white;
            button = new GUIStyle(GUI.skin.button);
            selectedButton = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
            selectedButton.normal.textColor = new Color(0.3f, 1f, 0.4f);
            selectedButton.hover.textColor = new Color(0.3f, 1f, 0.4f);
        }
        title.fontSize = Mathf.RoundToInt(30 * s);
        text.fontSize = Mathf.RoundToInt(15 * s);
        rowLabel.fontSize = Mathf.RoundToInt(15 * s);
        button.fontSize = selectedButton.fontSize = Mathf.RoundToInt(16 * s);

        // Dim the game behind the menu.
        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = previous;

        if (controlsPage)
        {
            DrawControlsPage(s);
            return;
        }

        float w = 600 * s, rowH = 34 * s, gap = 7 * s;
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height * 0.5f - 345 * s;

        GUI.Label(new Rect(x, y, w, 44 * s), "MISSION SETUP", title);
        y += 56 * s;

        for (int i = 0; i < MissionManager.Missions.Length; i++)
        {
            bool unlocked = MissionManager.IsUnlocked(i);
            string caption = (i + 1) + ".  " + MissionManager.Missions[i].name +
                (unlocked ? "     best: " + MissionManager.BestRating(i) : "     [LOCKED - complete the mission above]");
            if (GUI.Button(new Rect(x, y, w, rowH), caption, i == selectedMission ? selectedButton : button) && unlocked)
                selectedMission = i;
            y += rowH + gap;
        }

        GUI.Label(new Rect(x, y, w, 40 * s), MissionManager.Missions[selectedMission].description, text);
        y += 48 * s;

        difficulty = OptionRow("[D] DIFFICULTY", MissionManager.DifficultyNames, difficulty, x, ref y, w, rowH, gap, s);
        wingman = OptionRow("[W] WINGMAN", OffOn, wingman, x, ref y, w, rowH, gap, s);
        timeOfDay = OptionRow("[T] TIME", EnvironmentController.TimeNames, timeOfDay, x, ref y, w, rowH, gap, s);
        weather = OptionRow("[C] WEATHER", EnvironmentController.WeatherNames, weather, x, ref y, w, rowH, gap, s);
        y += 10 * s;

        if (GUI.Button(new Rect(x, y, w, rowH * 1.2f), "START  [Enter]", selectedButton))
            StartMission();
        y += rowH * 1.2f + gap;

        float halfW = (w - gap) * 0.5f;
        if (GUI.Button(new Rect(x, y, halfW, rowH), "CONTROLS  [K]", button))
            controlsPage = true;
        if (GUI.Button(new Rect(x + halfW + gap, y, halfW, rowH),
            MissionManager.UnlockAll ? "ALL MISSIONS OPEN  [U]" : "CAMPAIGN LOCKS ON  [U]", button))
            ToggleUnlockAll();
        y += rowH + 10 * s;

        GUI.Label(new Rect(x, y, w, 22 * s), "1-5: mission    D / W / T / C: options    K: controls    U: locks    Enter: start    Esc: menu", text);
    }

    /// <summary>Key rebinding (two columns of actions) and the stick settings.</summary>
    void DrawControlsPage(float s)
    {
        float w = 780 * s, rowH = 28 * s, gap = 5 * s, columnGap = 24 * s;
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height * 0.5f - 320 * s;

        GUI.Label(new Rect(x, y, w, 44 * s), "CONTROLS", title);
        y += 54 * s;

        int perColumn = (KeyBindings.Count + 1) / 2;
        float columnW = (w - columnGap) * 0.5f;
        for (int i = 0; i < KeyBindings.Count; i++)
        {
            float cx = x + (i / perColumn) * (columnW + columnGap);
            float cy = y + (i % perColumn) * (rowH + gap);
            GUI.Label(new Rect(cx, cy, columnW * 0.55f, rowH), KeyBindings.Labels[i], rowLabel);

            string caption = capturing && i == selectedAction ? "PRESS A KEY..." : KeyBindings.Name(i);
            Rect cell = new Rect(cx + columnW * 0.55f, cy, columnW * 0.45f, rowH);
            if (GUI.Button(cell, caption, i == selectedAction ? selectedButton : button))
            {
                selectedAction = i;
                capturing = true;
            }
        }
        y += perColumn * (rowH + gap) + 8 * s;

        // Stick settings: value in the middle, a button either side.
        float labelW = 300 * s, buttonW = 60 * s, valueW = 90 * s;
        float sensitivity = KeyBindings.Sensitivity, deadZone = KeyBindings.DeadZone;
        bool invert = KeyBindings.InvertPitch;

        GUI.Label(new Rect(x, y, labelW, rowH), "[Left/Right] STICK SENSITIVITY", rowLabel);
        if (GUI.Button(new Rect(x + labelW, y, buttonW, rowH), "-", button)) sensitivity -= 0.1f;
        GUI.Label(new Rect(x + labelW + buttonW, y, valueW, rowH), sensitivity.ToString("0.0"), ValueStyle());
        if (GUI.Button(new Rect(x + labelW + buttonW + valueW, y, buttonW, rowH), "+", button)) sensitivity += 0.1f;
        y += rowH + gap;

        GUI.Label(new Rect(x, y, labelW, rowH), "[PgUp/PgDn] STICK DEAD ZONE", rowLabel);
        if (GUI.Button(new Rect(x + labelW, y, buttonW, rowH), "-", button)) deadZone -= 0.05f;
        GUI.Label(new Rect(x + labelW + buttonW, y, valueW, rowH), deadZone.ToString("0.00"), ValueStyle());
        if (GUI.Button(new Rect(x + labelW + buttonW + valueW, y, buttonW, rowH), "+", button)) deadZone += 0.05f;
        y += rowH + gap;

        GUI.Label(new Rect(x, y, labelW, rowH), "[I] INVERT STICK PITCH", rowLabel);
        if (GUI.Button(new Rect(x + labelW, y, buttonW * 2f + valueW, rowH), OffOn[invert ? 1 : 0], invert ? selectedButton : button))
            invert = !invert;
        y += rowH + gap + 6 * s;

        if (!Mathf.Approximately(sensitivity, KeyBindings.Sensitivity) || !Mathf.Approximately(deadZone, KeyBindings.DeadZone)
            || invert != KeyBindings.InvertPitch)
            KeyBindings.SetStick(sensitivity, deadZone, invert);

        float half = (w - columnGap) * 0.5f;
        if (GUI.Button(new Rect(x, y, half, rowH * 1.2f), "RESET TO DEFAULTS  [Del]", button))
        {
            capturing = false;
            KeyBindings.ResetToDefaults();
        }
        if (GUI.Button(new Rect(x + half + columnGap, y, half, rowH * 1.2f), "BACK  [Esc]", selectedButton))
        {
            capturing = false;
            controlsPage = false;
        }
        y += rowH * 1.2f + 10 * s;

        GUI.Label(new Rect(x, y, w, 40 * s),
            "Up/Down: select    Enter: rebind (Esc cancels)    Arrow keys and the mouse buttons are fixed.\n" + KeyBindings.BackendNote, text);
    }

    /// <summary>Centred value text for the settings rows.</summary>
    GUIStyle ValueStyle()
    {
        if (valueStyle == null)
        {
            valueStyle = new GUIStyle(rowLabel) { alignment = TextAnchor.MiddleCenter };
        }
        valueStyle.fontSize = rowLabel.fontSize;
        return valueStyle;
    }

    GUIStyle valueStyle;

    /// <summary>One labelled row of mutually exclusive buttons. Returns the (possibly new) selection.</summary>
    int OptionRow(string caption, string[] options, int selected, float x, ref float y, float w, float rowH, float gap, float s)
    {
        float labelW = 170 * s;
        GUI.Label(new Rect(x, y, labelW, rowH), caption, rowLabel);

        float cellW = (w - labelW - gap * (options.Length - 1)) / options.Length;
        for (int i = 0; i < options.Length; i++)
        {
            Rect cell = new Rect(x + labelW + i * (cellW + gap), y, cellW, rowH);
            if (GUI.Button(cell, options[i], i == selected ? selectedButton : button))
                selected = i;
        }
        y += rowH + gap;
        return selected;
    }
}
