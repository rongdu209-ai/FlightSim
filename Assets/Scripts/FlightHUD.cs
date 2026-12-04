using UnityEngine;

/// <summary>
/// Instruments drawn with IMGUI (no Canvas setup required).
/// Chase view: plain text readout.
/// Cockpit view: head-up display with pitch ladder, flight path marker,
/// speed / altitude tapes and a heading tape. The ladder and flight path marker
/// are conformal: they are projected through the camera so they line up with the outside world.
/// Both views: target markers, weapon state, mission status.
/// </summary>
public class FlightHUD : MonoBehaviour
{
    public AircraftController aircraft;
    public ChaseCamera view;
    public WeaponSystem weapons;
    public MissionManager mission;
    public GroundService service;
    public bool showHelp = true;
    public Color hudColor = new Color(0.2f, 1f, 0.3f, 0.95f);
    [Tooltip("Distance from the centre of the radar scope to its edge (metres).")]
    public float radarRange = 15000f;

    GUIStyle label, warning, help;
    GUIStyle hudLeft, hudRight, hudCenter, hudBig, radioStyle;
    Texture2D ringTexture, discTexture, bezelTexture, thinRingTexture;
    Camera cam;
    Damageable playerHealth;
    float s = 1f; // UI scale relative to a 720p screen

    void OnGUI()
    {
        if (aircraft == null || Event.current.type != EventType.Repaint) return;

        s = Screen.height / 720f;
        EnsureStyles();

        if (cam == null && view != null) cam = view.GetComponent<Camera>();
        if (cam == null) cam = Camera.main;
        if (playerHealth == null) playerHealth = aircraft.GetComponent<Damageable>();

        // Cockpit instruments are only drawn while the pilot is looking forward.
        bool cockpit = view != null && view.IsCockpit && !view.LookingAway && cam != null;
        if (cockpit) DrawCockpitHud();
        else DrawTextReadout();

        if (cam != null && !aircraft.Crashed)
        {
            DrawTargets();
            DrawImpactPipper();
        }
        DrawMissionStatus();
        if (cockpit) DrawInstrumentPanel(); // drawn over the lower part of the HUD
        DrawRadar();
        DrawRwr();
        DrawRefuelling();
        DrawRadio(cockpit);
        DrawIls(cockpit);

        Rect center = new Rect(0, Screen.height * 0.22f, Screen.width, 60 * s);
        if (aircraft.Crashed) GUI.Label(center, aircraft.Ejected ? "EJECTED" : "DESTROYED", warning);
        else if (FlightAudio.MissileInbound(playerHealth)) GUI.Label(center, "MISSILE", warning);
        else if (aircraft.Stalled) GUI.Label(center, "STALL", warning);
        else if (!aircraft.GearDown && Altitude() < 300f && aircraft.Speed < 110f && aircraft.VerticalSpeed < 0f)
            GUI.Label(center, "GEAR", warning);

        DrawFailures();

        if (showHelp && !cockpit) // in the cockpit the instrument panel occupies the bottom of the screen
        {
            // Built from the current key bindings; two lines, as there are many of them.
            GUI.Label(new Rect(20 * s, Screen.height - 44 * s, Screen.width - 40 * s, 40 * s), KeyBindings.HelpText(), help);
        }

        DrawDebrief();
    }

    /// <summary>Failed systems, in red along the top of the screen.</summary>
    void DrawFailures()
    {
        AircraftController.Failure f = aircraft.Failures;
        if (f == AircraftController.Failure.None || aircraft.Crashed) return;

        string text = "";
        if ((f & AircraftController.Failure.Engine) != 0) text += "ENGINE DMG   ";
        if ((f & AircraftController.Failure.Controls) != 0) text += "CONTROLS DMG   ";
        if ((f & AircraftController.Failure.FuelLeak) != 0) text += "FUEL LEAK   ";
        if ((f & AircraftController.Failure.Gear) != 0) text += "GEAR FAIL   ";
        if ((f & AircraftController.Failure.Hydraulics) != 0) text += "HYD FAIL   ";

        Color previous = GUI.color;
        GUI.color = new Color(1f, 0.3f, 0.25f);
        GUI.Label(new Rect(0f, 6 * s, Screen.width, 22 * s), text.TrimEnd(), hudBig);
        GUI.color = previous;
    }

    /// <summary>After a successful mission: the results, in a box in the middle of the screen.</summary>
    void DrawDebrief()
    {
        if (mission == null || mission.CurrentState != MissionManager.State.Success || mission.Debrief == null) return;

        string[] lines = mission.Debrief;
        float lineH = 26 * s, w = 520 * s;
        float h = (lines.Length + 3) * lineH + 20 * s;
        Rect box = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.8f);
        Fill(box);
        GUI.color = hudColor;
        Outline(box, 2 * s);

        float y = box.y + 10 * s;
        GUI.Label(new Rect(box.x, y, w, lineH), "MISSION SUCCESS", hudBig);
        y += lineH * 1.5f;
        GUI.color = Color.white;
        for (int i = 0; i < lines.Length; i++)
        {
            GUI.Label(new Rect(box.x + 30 * s, y, w - 60 * s, lineH), lines[i], label);
            y += lineH;
        }
        GUI.color = hudColor;
        GUI.Label(new Rect(box.x, y + lineH * 0.3f, w, lineH), "Esc: mission menu", hudCenter);
        GUI.color = previous;
    }

    /// <summary>Engine, configuration and weapon state as short lines of text.</summary>
    string[] StatusLines()
    {
        string engine = "THR " + (aircraft.Throttle * 100f).ToString("0") + (aircraft.Afterburner ? "  AB" : "");
        string config = (aircraft.GearDown ? "GEAR " : "") + (aircraft.FlapsDown ? "FLAPS " : "") +
                        (aircraft.AirbrakeOut ? "BRK" : "");
        string arms = "", stores = "";
        if (weapons != null)
        {
            arms = "GUN " + weapons.GunAmmo + "  FLR " + weapons.Flares + "  CHF " + weapons.Chaff;
            // The selected store is shown in brackets.
            stores = Store("MSL", weapons.Missiles, WeaponSystem.Mode.Missile) + " " +
                     Store("RDR", weapons.RadarMissiles, WeaponSystem.Mode.RadarMissile) + " " +
                     Store("BMB", weapons.Bombs, WeaponSystem.Mode.Bomb) + " " +
                     Store("RKT", weapons.Rockets, WeaponSystem.Mode.Rocket);
        }
        string health = playerHealth != null ? "HP  " + playerHealth.Health.ToString("0") : "";
        string fuel = "FUEL " + aircraft.Fuel.ToString("0") + " kg" +
                      (aircraft.Fuel < aircraft.fuelCapacity * 0.2f ? "  BINGO" : "");
        return new[] { engine, fuel, config, arms, stores, health };
    }

    string Store(string name, int count, WeaponSystem.Mode mode)
    {
        string textValue = name + " " + count;
        return weapons.SelectedWeapon == mode ? "[" + textValue + "]" : textValue;
    }

    void EnsureStyles()
    {
        if (label == null)
        {
            label = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            label.normal.textColor = Color.white;
            warning = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
            warning.normal.textColor = new Color(1f, 0.25f, 0.2f);
            help = new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.LowerLeft };
            help.normal.textColor = new Color(1f, 1f, 1f, 0.8f);

            // HUD text is white and tinted through GUI.color, so it matches the HUD lines.
            hudLeft = new GUIStyle(label) { alignment = TextAnchor.MiddleLeft };
            hudRight = new GUIStyle(label) { alignment = TextAnchor.MiddleRight };
            hudCenter = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
            hudBig = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
        }
        label.fontSize = Mathf.RoundToInt(20 * s);
        warning.fontSize = Mathf.RoundToInt(40 * s);
        help.fontSize = Mathf.RoundToInt(12 * s);
        hudLeft.fontSize = hudRight.fontSize = hudCenter.fontSize = Mathf.RoundToInt(14 * s);
        hudBig.fontSize = Mathf.RoundToInt(18 * s);
    }

    // ------------------------------------------------------------------ chase view

    void DrawTextReadout()
    {
        float x = 20 * s, y = 20 * s, w = 400 * s, h = 28 * s;
        GUI.Label(new Rect(x, y, w, h), "SPD  " + SpeedKmh().ToString("0") + " km/h   M " + aircraft.Mach.ToString("0.00"), label); y += h;
        GUI.Label(new Rect(x, y, w, h), "ALT  " + Altitude().ToString("0") + " m", label); y += h;
        GUI.Label(new Rect(x, y, w, h), "V/S  " + aircraft.VerticalSpeed.ToString("+0.0;-0.0") + " m/s", label); y += h;
        GUI.Label(new Rect(x, y, w, h), "HDG  " + Heading().ToString("000") + "°", label); y += h;
        GUI.Label(new Rect(x, y, w, h), "AoA  " + aircraft.AngleOfAttack.ToString("0.0") + "°", label); y += h;
        GUI.Label(new Rect(x, y, w, h), "G    " + aircraft.GForce.ToString("0.0"), label); y += h;
        foreach (string line in StatusLines())
        {
            if (line.Length == 0) continue;
            GUI.Label(new Rect(x, y, w, h), line, label); y += h;
        }
        if (aircraft.Grounded) GUI.Label(new Rect(x, y, w, h), "ON GROUND", label);
    }

    // ------------------------------------------------------------------ cockpit HUD

    void DrawCockpitHud()
    {
        Color previous = GUI.color;
        GUI.color = hudColor;

        Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        DrawPitchLadder(center);
        DrawBoresight(center);
        DrawFlightPathMarker();

        float tapeHeight = 260 * s, tapeWidth = 70 * s, tapeOffset = 250 * s;
        Rect speedTape = new Rect(center.x - tapeOffset - tapeWidth, center.y - tapeHeight * 0.5f, tapeWidth, tapeHeight);
        Rect altTape = new Rect(center.x + tapeOffset, center.y - tapeHeight * 0.5f, tapeWidth, tapeHeight);
        DrawVerticalTape(speedTape, SpeedKmh(), 10f, 5, 2f * s, true);
        DrawVerticalTape(altTape, Altitude(), 20f, 5, 1f * s, false);

        GUI.Label(new Rect(speedTape.x, speedTape.y - 22 * s, tapeWidth, 20 * s), "KM/H", hudCenter);
        GUI.Label(new Rect(altTape.x, altTape.y - 22 * s, tapeWidth, 20 * s), "M", hudCenter);
        GUI.Label(new Rect(altTape.x - 20 * s, altTape.yMax + 4 * s, tapeWidth + 40 * s, 20 * s),
            "VS " + aircraft.VerticalSpeed.ToString("+0.0;-0.0"), hudCenter);

        DrawHeadingTape(new Rect(center.x - 180 * s, center.y - 230 * s, 360 * s, 40 * s));

        // Data block, lower left of the HUD.
        float x = speedTape.x, y = speedTape.yMax + 6 * s, h = 18 * s;
        float w = 200 * s;
        GUI.Label(new Rect(x, y, w, h), "M   " + aircraft.Mach.ToString("0.00"), hudLeft); y += h;
        GUI.Label(new Rect(x, y, w, h), "G   " + aircraft.GForce.ToString("0.0"), hudLeft); y += h;
        GUI.Label(new Rect(x, y, w, h), "AOA " + aircraft.AngleOfAttack.ToString("0.0"), hudLeft);
        // Engine, fuel, configuration and weapons are on the instrument panel below.

        GUI.color = previous;
    }

    /// <summary>Lines every 5 degrees of pitch, projected through the camera so they stay on the real horizon.</summary>
    void DrawPitchLadder(Vector2 center)
    {
        float heading = Heading();
        float clipRadius = 190 * s;
        Vector3 eye = cam.transform.position;

        for (int pitch = -80; pitch <= 80; pitch += 5)
        {
            // Unity: positive rotation about x points the nose down, hence -pitch.
            Vector3 mid, left, right;
            if (!Project(eye, Quaternion.Euler(-pitch, heading, 0f) * Vector3.forward, out mid)) continue;
            if ((new Vector2(mid.x, mid.y) - center).magnitude > clipRadius) continue;
            if (!Project(eye, Quaternion.Euler(-pitch, heading - 2f, 0f) * Vector3.forward, out left)) continue;
            if (!Project(eye, Quaternion.Euler(-pitch, heading + 2f, 0f) * Vector3.forward, out right)) continue;

            float angle = Mathf.Atan2(right.y - left.y, right.x - left.x) * Mathf.Rad2Deg;
            Vector2 c = new Vector2(mid.x, mid.y);

            Matrix4x4 saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, c);

            float gap = 45 * s, t = 2 * s;
            if (pitch == 0)
            {
                float len = 170 * s;
                Fill(new Rect(c.x - gap - len, c.y - t * 0.5f, len, t));
                Fill(new Rect(c.x + gap, c.y - t * 0.5f, len, t));
            }
            else
            {
                float len = 60 * s;
                if (pitch > 0)
                {
                    Fill(new Rect(c.x - gap - len, c.y - t * 0.5f, len, t));
                    Fill(new Rect(c.x + gap, c.y - t * 0.5f, len, t));
                }
                else
                {
                    // Below the horizon: dashed.
                    float dash = len / 5f;
                    for (int d = 0; d < 3; d++)
                    {
                        Fill(new Rect(c.x - gap - len + d * dash * 2f, c.y - t * 0.5f, dash, t));
                        Fill(new Rect(c.x + gap + d * dash * 2f, c.y - t * 0.5f, dash, t));
                    }
                }

                // End ticks point toward the horizon.
                float tick = 8 * s;
                float tickY = pitch > 0 ? c.y : c.y - tick;
                Fill(new Rect(c.x - gap - len, tickY, t, tick));
                Fill(new Rect(c.x + gap + len - t, tickY, t, tick));

                string text = Mathf.Abs(pitch).ToString();
                GUI.Label(new Rect(c.x - gap - len - 36 * s, c.y - 10 * s, 32 * s, 20 * s), text, hudRight);
                GUI.Label(new Rect(c.x + gap + len + 4 * s, c.y - 10 * s, 32 * s, 20 * s), text, hudLeft);
            }

            GUI.matrix = saved;
        }
    }

    /// <summary>Fixed cross showing where the nose points.</summary>
    void DrawBoresight(Vector2 c)
    {
        float t = 2 * s, inner = 4 * s, len = 10 * s;
        Fill(new Rect(c.x - inner - len, c.y - t * 0.5f, len, t));
        Fill(new Rect(c.x + inner, c.y - t * 0.5f, len, t));
        Fill(new Rect(c.x - t * 0.5f, c.y - inner - len, t, len));
        Fill(new Rect(c.x - t * 0.5f, c.y + inner, t, len));
    }

    /// <summary>Circle with wings showing where the aircraft is actually going.</summary>
    void DrawFlightPathMarker()
    {
        if (aircraft.Speed < 5f) return;
        Rigidbody rb = aircraft.GetComponent<Rigidbody>();
#if UNITY_6000_0_OR_NEWER
        Vector3 velocity = rb.linearVelocity;
#else
        Vector3 velocity = rb.velocity;
#endif
        Vector3 p;
        if (!Project(cam.transform.position, velocity.normalized, out p)) return;

        if (ringTexture == null) ringTexture = MakeRing(64, 0.78f);
        float r = 9 * s, t = 2 * s, wing = 14 * s;
        GUI.DrawTexture(new Rect(p.x - r, p.y - r, r * 2f, r * 2f), ringTexture);
        Fill(new Rect(p.x - r - wing, p.y - t * 0.5f, wing, t));
        Fill(new Rect(p.x + r, p.y - t * 0.5f, wing, t));
        Fill(new Rect(p.x - t * 0.5f, p.y - r - 8 * s, t, 8 * s));
    }

    /// <summary>Scrolling scale with the current value boxed in the middle.</summary>
    void DrawVerticalTape(Rect r, float value, float tickStep, int majorEvery, float pixelsPerUnit, bool ticksOnRight)
    {
        float half = r.height * 0.5f;
        float range = half / pixelsPerUnit;
        float t = 2 * s;

        GUI.BeginGroup(r); // clips to the tape area
        int first = Mathf.CeilToInt((value - range) / tickStep);
        int last = Mathf.FloorToInt((value + range) / tickStep);
        for (int k = first; k <= last; k++)
        {
            float v = k * tickStep;
            if (v < 0f) continue;
            float y = half - (v - value) * pixelsPerUnit;
            bool major = k % majorEvery == 0;
            float len = (major ? 14f : 7f) * s;
            Fill(new Rect(ticksOnRight ? r.width - len : 0f, y - t * 0.5f, len, t));
            if (major)
            {
                Rect textRect = ticksOnRight
                    ? new Rect(0f, y - 10 * s, r.width - len - 4 * s, 20 * s)
                    : new Rect(len + 4 * s, y - 10 * s, r.width - len - 4 * s, 20 * s);
                GUI.Label(textRect, v.ToString("0"), ticksOnRight ? hudRight : hudLeft);
            }
        }
        // Spine of the scale.
        Fill(new Rect(ticksOnRight ? r.width - t : 0f, 0f, t, r.height));
        GUI.EndGroup();

        // Current value box, on the side away from the ticks so it does not hide the scale.
        float boxW = 76 * s, boxH = 28 * s;
        Rect box = ticksOnRight
            ? new Rect(r.x - boxW + 20 * s, r.center.y - boxH * 0.5f, boxW, boxH)
            : new Rect(r.xMax - 20 * s, r.center.y - boxH * 0.5f, boxW, boxH);
        Color c = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        Fill(box);
        GUI.color = c;
        Outline(box, t);
        GUI.Label(box, value.ToString("0"), hudBig);
    }

    void DrawHeadingTape(Rect r)
    {
        float heading = Heading();
        float pixelsPerDegree = 6f * s;
        float half = r.width * 0.5f;
        float range = half / pixelsPerDegree;
        float t = 2 * s;

        GUI.BeginGroup(r);
        int first = Mathf.CeilToInt((heading - range) / 5f);
        int last = Mathf.FloorToInt((heading + range) / 5f);
        for (int k = first; k <= last; k++)
        {
            float deg = k * 5f;
            float x = half + (deg - heading) * pixelsPerDegree;
            bool major = k % 2 == 0;
            float len = (major ? 10f : 5f) * s;
            Fill(new Rect(x - t * 0.5f, r.height - len, t, len));
            if (major)
            {
                int shown = Mathf.RoundToInt(Mathf.Repeat(deg, 360f) / 10f);
                if (shown == 0) shown = 36;
                GUI.Label(new Rect(x - 20 * s, 0f, 40 * s, 20 * s), shown.ToString("00"), hudCenter);
            }
        }
        GUI.EndGroup();

        // Caret and exact heading below the tape.
        Fill(new Rect(r.center.x - t * 0.5f, r.yMax, t, 10 * s));
        GUI.Label(new Rect(r.center.x - 30 * s, r.yMax + 10 * s, 60 * s, 20 * s), heading.ToString("000"), hudCenter);
    }

    // ------------------------------------------------------------------ targets and mission

    /// <summary>
    /// Boxes around hostiles. The selected target also gets its name, range and closure rate,
    /// a diamond once the missile seeker has locked, and an arrow when it is off screen.
    /// </summary>
    void DrawTargets()
    {
        Color previous = GUI.color;
        GUI.color = hudColor;

        Damageable selected = weapons != null ? weapons.Target : null;
        Vector3 eye = cam.transform.position;
        Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        float t = 2 * s;

        for (int i = 0; i < Damageable.All.Count; i++)
        {
            Damageable d = Damageable.All[i];
            if (d == null || d.IsDead || d == playerHealth) continue;
            if (playerHealth != null && d.team == playerHealth.team) continue;

            Vector3 p = cam.WorldToScreenPoint(d.transform.position);
            bool onScreen = p.z > 0f && p.x > 0f && p.x < Screen.width && p.y > 0f && p.y < Screen.height;
            Vector2 c = new Vector2(p.x, Screen.height - p.y);

            if (d != selected)
            {
                if (onScreen) Outline(new Rect(c.x - 9 * s, c.y - 9 * s, 18 * s, 18 * s), t);
                continue;
            }

            float range = (d.transform.position - eye).magnitude;
            if (onScreen)
            {
                float half = 22 * s;
                Rect box = new Rect(c.x - half, c.y - half, half * 2f, half * 2f);
                if (weapons.Locked)
                {
                    // Locked: the box turns into a diamond.
                    Matrix4x4 saved = GUI.matrix;
                    GUIUtility.RotateAroundPivot(45f, c);
                    Outline(box, t);
                    GUI.matrix = saved;
                }
                else
                {
                    Outline(box, t);
                    // Seeker acquiring: a bar grows under the box.
                    if (weapons.LockProgress > 0f)
                        Fill(new Rect(box.x, box.yMax + 3 * s, box.width * weapons.LockProgress, t));
                }

                Vector3 toTarget = (d.transform.position - aircraft.transform.position).normalized;
                float closure = Vector3.Dot(aircraft.WorldVelocity - d.velocity, toTarget);
                string info = d.displayName + "  " + (range / 1000f).ToString("0.0") + " km";
                GUI.Label(new Rect(c.x - 100 * s, box.yMax + 8 * s, 200 * s, 18 * s), info, hudCenter);
                GUI.Label(new Rect(c.x - 100 * s, box.yMax + 26 * s, 200 * s, 18 * s),
                    "Vc " + closure.ToString("+0;-0") + " m/s", hudCenter);
                if (weapons.Locked)
                    GUI.Label(new Rect(c.x - 100 * s, box.y - 28 * s, 200 * s, 22 * s), "SHOOT", hudBig);
            }
            else
            {
                // Off screen: an arrow from the centre toward the target, plus its range.
                Vector3 local = cam.transform.InverseTransformPoint(d.transform.position);
                Vector2 dir = new Vector2(local.x, -local.y); // GUI y points down
                if (dir.sqrMagnitude < 0.0001f) dir = Vector2.up;
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

                Matrix4x4 saved = GUI.matrix;
                GUIUtility.RotateAroundPivot(angle, center);
                float r0 = 150 * s, len = 40 * s;
                Fill(new Rect(center.x + r0, center.y - t * 0.5f, len, t));
                Fill(new Rect(center.x + r0 + len - t, center.y - 7 * s, t, 14 * s)); // arrow head (bar)
                GUI.matrix = saved;

                Vector2 textPos = center + dir.normalized * (r0 + len + 30 * s);
                GUI.Label(new Rect(textPos.x - 60 * s, textPos.y - 10 * s, 120 * s, 20 * s),
                    d.displayName + " " + (range / 1000f).ToString("0.0"), hudCenter);
            }
        }

        GUI.color = previous;
    }

    void DrawMissionStatus()
    {
        if (mission == null) return;

        float w = 260 * s, h = 26 * s;
        float x = Screen.width - w - 20 * s, y = 20 * s;
        if (!string.IsNullOrEmpty(mission.MissionName))
        {
            GUI.Label(new Rect(x, y, w, h), mission.MissionName, label); y += h;
        }
        if (mission.AircraftTotal > 0)
        {
            GUI.Label(new Rect(x, y, w, h), "AIR  " + mission.AircraftAlive + " / " + mission.AircraftTotal, label); y += h;
        }
        if (mission.GroundTotal > 0)
        {
            GUI.Label(new Rect(x, y, w, h), "GND  " + mission.GroundAlive + " / " + mission.GroundTotal, label); y += h;
        }

        // Steering to the runway: bearing to fly and distance.
        Vector3 toBase = mission.runwayCenter - aircraft.transform.position;
        float bearing = Mathf.Repeat(Mathf.Atan2(toBase.x, toBase.z) * Mathf.Rad2Deg, 360f);
        float baseDistance = new Vector2(toBase.x, toBase.z).magnitude;
        GUI.Label(new Rect(x, y, w, h),
            "BASE " + bearing.ToString("000") + "°  " + (baseDistance / 1000f).ToString("0.0") + " km", label);
        y += h;

        // Steering to the tanker, with its altitude.
        Tanker tanker = Tanker.Current;
        if (tanker != null)
        {
            Vector3 toTanker = tanker.transform.position - aircraft.transform.position;
            float tankerBearing = Mathf.Repeat(Mathf.Atan2(toTanker.x, toTanker.z) * Mathf.Rad2Deg, 360f);
            float tankerDistance = new Vector2(toTanker.x, toTanker.z).magnitude;
            GUI.Label(new Rect(x, y, w, h),
                "TNKR " + tankerBearing.ToString("000") + "°  " + (tankerDistance / 1000f).ToString("0.0") + " km", label);
            y += h;
            GUI.Label(new Rect(x, y, w, h), "     ALT " + tanker.transform.position.y.ToString("0") + " m", label);
            y += h;
        }

        // Steering to the carrier.
        Carrier ship = Carrier.Current;
        if (ship != null)
        {
            Vector3 toShip = ship.transform.position - aircraft.transform.position;
            float shipBearing = Mathf.Repeat(Mathf.Atan2(toShip.x, toShip.z) * Mathf.Rad2Deg, 360f);
            float shipDistance = new Vector2(toShip.x, toShip.z).magnitude;
            GUI.Label(new Rect(x, y, w, h),
                "CVN  " + shipBearing.ToString("000") + "°  " + (shipDistance / 1000f).ToString("0.0") + " km", label);
        }

        string message = null;
        if (mission.CurrentState == MissionManager.State.ReturnToBase)
            message = "ALL TARGETS DESTROYED - RETURN TO BASE AND LAND";
        if (message != null)
            GUI.Label(new Rect(0, Screen.height * 0.12f, Screen.width, 30 * s), message, hudBig);
    }

    /// <summary>
    /// Top-down scope, bottom right, own aircraft at the centre with its nose pointing up.
    /// Filled square = hostile aircraft, hollow square = ground target, larger = selected,
    /// "B" = home base, red dot = missile guiding on the player.
    /// </summary>
    void DrawRadar()
    {
        if (aircraft.Crashed) return;

        float size = 190 * s, radius = size * 0.5f;
        Rect area = new Rect(Screen.width - size - 20 * s, Screen.height - size - 50 * s, size, size);
        Vector2 c = area.center;
        float t = 2 * s;

        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        Fill(area);
        GUI.color = hudColor;
        Outline(area, t);

        // Own aircraft and a mid-range tick on each axis.
        Fill(new Rect(c.x - t * 0.5f, c.y - 6 * s, t, 12 * s));
        Fill(new Rect(c.x - 5 * s, c.y - t * 0.5f, 10 * s, t));
        Fill(new Rect(c.x - 3 * s, c.y - radius * 0.5f, 6 * s, t));
        Fill(new Rect(c.x - 3 * s, c.y + radius * 0.5f, 6 * s, t));
        Fill(new Rect(c.x - radius * 0.5f, c.y - 3 * s, t, 6 * s));
        Fill(new Rect(c.x + radius * 0.5f, c.y - 3 * s, t, 6 * s));
        GUI.Label(new Rect(area.x, area.y - 20 * s, size, 18 * s),
            "RDR " + (ScopeRange() / 1000f).ToString("0") + " km", hudLeft);

        // Radar warning: a SAM site is tracking us.
        if (SamSite.AnyTracking())
        {
            GUI.color = new Color(1f, 0.25f, 0.2f);
            GUI.Label(new Rect(area.x, area.y - 20 * s, size, 18 * s), "SAM TRACK", hudRight);
            GUI.color = hudColor;
        }

        Damageable selected = weapons != null ? weapons.Target : null;
        for (int i = 0; i < Damageable.All.Count; i++)
        {
            Damageable d = Damageable.All[i];
            if (d == null || d.IsDead || d == playerHealth) continue;

            Vector2 p;
            if (!RadarPoint(d.transform.position, c, radius, out p)) continue;
            if (playerHealth != null && d.team == playerHealth.team)
            {
                // Friendly: a small cross.
                Fill(new Rect(p.x - 5 * s, p.y - t * 0.5f, 10 * s, t));
                Fill(new Rect(p.x - t * 0.5f, p.y - 5 * s, t, 10 * s));
                continue;
            }
            float half = (d == selected ? 6f : 4f) * s;
            Rect blip = new Rect(p.x - half, p.y - half, half * 2f, half * 2f);
            if (d.isAircraft) Fill(blip);
            else Outline(blip, t);
        }

        if (mission != null)
        {
            Vector2 p;
            if (RadarPoint(mission.runwayCenter, c, radius, out p))
                GUI.Label(new Rect(p.x - 10 * s, p.y - 10 * s, 20 * s, 20 * s), "B", hudCenter);
        }

        GUI.color = new Color(1f, 0.25f, 0.2f);
        for (int i = 0; i < Missile.Active.Count; i++)
        {
            Missile m = Missile.Active[i];
            if (m == null || !m.IsChasing(playerHealth)) continue;
            Vector2 p;
            if (RadarPoint(m.transform.position, c, radius, out p))
                Fill(new Rect(p.x - 3 * s, p.y - 3 * s, 6 * s, 6 * s));
        }

        GUI.color = previous;
    }

    /// <summary>
    /// Radar warning receiver: a round scope above the radar, nose at the top.
    /// Only the direction of a threat is shown, not its distance.
    /// A = fighter attacking us (yellow when about to launch), S = SAM radar tracking us,
    /// M (inner ring, flashing red) = missile guiding on us.
    /// </summary>
    void DrawRwr()
    {
        if (aircraft.Crashed || playerHealth == null) return;

        float size = 110 * s, r = size * 0.5f;
        Rect area = new Rect(Screen.width - size - 20 * s, Screen.height - 274 * s - size, size, size);
        Vector2 c = area.center;

        if (discTexture == null) discTexture = MakeRing(128, -1f);
        if (thinRingTexture == null) thinRingTexture = MakeRing(128, 0.94f);

        Color previous = GUI.color;
        Color caution = new Color(1f, 0.85f, 0.2f);
        Color danger = new Color(1f, 0.25f, 0.2f);

        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.DrawTexture(area, discTexture);
        GUI.color = hudColor;
        GUI.DrawTexture(area, thinRingTexture);
        Fill(new Rect(c.x - s, c.y - 5 * s, 2 * s, 10 * s));
        Fill(new Rect(c.x - 4 * s, c.y - s, 8 * s, 2 * s));
        GUI.Label(new Rect(area.x - 50 * s, area.y, 46 * s, 18 * s), "RWR", hudRight);

        for (int i = 0; i < AiPilot.Active.Count; i++)
        {
            AiPilot pilot = AiPilot.Active[i];
            if (pilot == null || pilot.Target != playerHealth) continue;
            GUI.color = pilot.Locking ? caution : hudColor;
            RwrSymbol(c, r * 0.72f, pilot.transform.position, "A");
        }

        GUI.color = caution;
        for (int i = 0; i < SamSite.Active.Count; i++)
        {
            SamSite site = SamSite.Active[i];
            if (site != null && site.Tracking) RwrSymbol(c, r * 0.72f, site.transform.position, "S");
        }

        // Flashes, on real time so that it still reads correctly in slow motion or pause.
        if (Mathf.Repeat(Time.unscaledTime * 4f, 1f) < 0.6f)
        {
            GUI.color = danger;
            for (int i = 0; i < Missile.Active.Count; i++)
            {
                Missile m = Missile.Active[i];
                if (m != null && m.IsChasing(playerHealth)) RwrSymbol(c, r * 0.36f, m.transform.position, "M");
            }
        }

        GUI.color = previous;
    }

    /// <summary>Draws a letter on the RWR scope in the direction of a world position.</summary>
    void RwrSymbol(Vector2 center, float radius, Vector3 world, string symbol)
    {
        Vector3 rel = world - aircraft.transform.position;
        float bearing = Mathf.Atan2(rel.x, rel.z) - Heading() * Mathf.Deg2Rad; // clockwise from the nose
        Vector2 p = new Vector2(center.x + Mathf.Sin(bearing) * radius, center.y - Mathf.Cos(bearing) * radius);
        GUI.Label(new Rect(p.x - 10 * s, p.y - 9 * s, 20 * s, 18 * s), symbol, hudCenter);
    }

    /// <summary>Recent radio messages, on the left; each fades out after a few seconds.</summary>
    void DrawRadio(bool cockpit)
    {
        if (Radio.Log.Count == 0) return;

        Color previous = GUI.color;
        // In the cockpit the HUD tapes start at 320 px: keep to the left of them, wrapping onto a second line.
        if (radioStyle == null) radioStyle = new GUIStyle(hudLeft) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        radioStyle.fontSize = hudLeft.fontSize;
        float lineH = (cockpit ? 38 : 20) * s;
        float width = (cockpit ? 290 : 560) * s;
        float y = Screen.height * (cockpit ? 0.36f : 0.62f);
        for (int i = 0; i < Radio.Log.Count; i++)
        {
            Radio.Message message = Radio.Log[i];
            float age = Time.time - message.time;
            if (age < 0f || age > Radio.DisplayTime) continue;
            float alpha = Mathf.Clamp01(Radio.DisplayTime - age); // fades over the last second
            GUI.color = new Color(hudColor.r, hudColor.g, hudColor.b, hudColor.a * alpha);
            GUI.Label(new Rect(20 * s, y, width, lineH), message.text, radioStyle);
            y += lineH;
        }
        GUI.color = previous;
    }

    /// <summary>Messages from the carrier deck and the ground crew and, near the tanker, contact guidance.</summary>
    void DrawRefuelling()
    {
        if (aircraft.Crashed) return;

        string message = null;
        Carrier ship = Carrier.Current;
        if (ship != null && ship.Busy && ship.Status != null)
        {
            message = ship.Status;      // catapult and wires come first
        }
        else if (service != null && service.Status != null)
        {
            message = service.Status;
        }
        else if (ship != null && ship.Status != null)
        {
            message = ship.Status;
        }
        else
        {
            Tanker tanker = Tanker.Current;
            if (tanker != null && tanker.InPreContact)
            {
                int percent = Mathf.RoundToInt(aircraft.Fuel / Mathf.Max(1f, aircraft.fuelCapacity) * 100f);
                if (tanker.Connected)
                    message = "CONTACT - TAKING FUEL  " + percent + "%";
                else if (aircraft.Fuel >= aircraft.fuelCapacity - 0.5f)
                    message = "TANKS FULL";
                else
                    message = "BASKET " + tanker.Distance.ToString("0") + " m   CLOSURE " +
                              tanker.Closure.ToString("0") + " m/s   (< " + tanker.connectDistance.ToString("0") +
                              " m, < " + tanker.maxClosure.ToString("0") + " m/s)";
            }
        }
        if (message == null) return;

        Color previous = GUI.color;
        GUI.color = hudColor;
        GUI.Label(new Rect(0, Screen.height * 0.065f, Screen.width, 30 * s), message, hudBig); // clear of the heading tape
        GUI.color = previous;
    }

    /// <summary>
    /// Landing guidance, shown in the air with the gear down. Two needles in a box:
    /// the vertical one is the runway centreline, the horizontal one a 3 degree glide path.
    /// Fly toward the needles; both centred = on course, on glide path.
    /// The approach end is whichever end of the runway the aircraft is nearer to.
    /// </summary>
    void DrawIls(bool cockpit)
    {
        if (mission == null || aircraft.Crashed || aircraft.Grounded || !aircraft.GearDown) return;

        Vector3 pos = aircraft.transform.position;
        Vector3 runway = mission.runwayCenter;

        // The runway lies along z. South of its middle -> land heading north (+z), and vice versa.
        float direction = pos.z < runway.z ? 1f : -1f;
        float touchdownFromCentre = mission.runwayLength * 0.5f - 300f;
        float surface = runway.y + TerrainBuilder.RunwaySurfaceOffset;

        // A carrier, if it is the nearer of the two: always landed on from astern (it steams north), aiming at the wires.
        Carrier ship = Carrier.Current;
        if (ship != null && (ship.transform.position - pos).sqrMagnitude < (runway - pos).sqrMagnitude)
        {
            runway = ship.transform.position;
            direction = 1f;
            touchdownFromCentre = Carrier.TouchdownAft;
            surface = ship.transform.position.y + Carrier.DeckHeight;
        }
        float touchdownZ = runway.z - direction * touchdownFromCentre;
        float toGo = (touchdownZ - pos.z) * direction;      // distance still to fly, along the runway axis
        if (toGo < 50f || toGo > 25000f) return;
        // Flying away from the runway (e.g. just after take-off): no guidance.
        if (Vector3.Dot(aircraft.transform.forward, new Vector3(0f, 0f, direction)) < 0f) return;

        float right = (pos.x - runway.x) * direction;       // + = right of the centreline
        float height = pos.y - (surface + AircraftFactory.WheelBottom);
        float courseError = Mathf.Atan2(right, toGo) * Mathf.Rad2Deg;
        float glideError = Mathf.Atan2(height, toGo) * Mathf.Rad2Deg - 3f;   // + = above the glide path
        if (Mathf.Abs(courseError) > 30f) return;

        Color previous = GUI.color;
        GUI.color = hudColor;

        float half = 55 * s, t = 2 * s;
        // Higher up in the cockpit view, to stay clear of the instrument panel.
        Vector2 c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f + (cockpit ? 135f : 210f) * s);
        Rect box = new Rect(c.x - half, c.y - half, half * 2f, half * 2f);
        Outline(box, t);
        Fill(new Rect(c.x - 4 * s, c.y - 4 * s, 8 * s, 8 * s)); // where the needles should cross

        // Needles show where the path is: right of course -> needle to the left; too high -> needle low.
        float needleX = c.x - Mathf.Clamp(courseError / 2.5f, -1f, 1f) * half;
        float needleY = c.y + Mathf.Clamp(glideError / 0.7f, -1f, 1f) * half;
        Fill(new Rect(needleX - t * 0.5f, box.y, t, box.height));
        Fill(new Rect(box.x, needleY - t * 0.5f, box.width, t));

        GUI.Label(new Rect(c.x - 100 * s, box.y - 22 * s, 200 * s, 18 * s),
            "ILS  " + (toGo / 1000f).ToString("0.0") + " km", hudCenter);

        GUI.color = previous;
    }

    /// <summary>Scope range: wider while the medium-range radar missile is selected.</summary>
    float ScopeRange()
    {
        bool longRange = weapons != null && weapons.SelectedWeapon == WeaponSystem.Mode.RadarMissile;
        return longRange ? Mathf.Max(radarRange, weapons.radarLockRange * 1.25f) : radarRange;
    }

    /// <summary>World position to a point on the radar scope. False if it is outside the scope.</summary>
    bool RadarPoint(Vector3 world, Vector2 center, float radius, out Vector2 point)
    {
        Vector3 rel = world - aircraft.transform.position;
        float heading = Heading() * Mathf.Deg2Rad;
        // Rotate so that the aircraft's heading is "up" on the scope.
        float right = rel.x * Mathf.Cos(heading) - rel.z * Mathf.Sin(heading);
        float ahead = rel.x * Mathf.Sin(heading) + rel.z * Mathf.Cos(heading);
        float range = ScopeRange();
        point = new Vector2(center.x + right / range * radius, center.y - ahead / range * radius);
        return Mathf.Abs(right) < range && Mathf.Abs(ahead) < range;
    }

    // ------------------------------------------------------------------ air-to-ground

    /// <summary>
    /// With bombs or rockets selected: a pipper on the spot where one released now would land,
    /// joined by a line to the flight path marker. Put the pipper on the target and release.
    /// </summary>
    void DrawImpactPipper()
    {
        if (weapons == null || !weapons.HasImpactPoint) return; // only set with bombs or rockets selected

        Vector3 p = cam.WorldToScreenPoint(weapons.ImpactPoint);
        if (p.z <= 0f) return;
        Vector2 c = new Vector2(p.x, Screen.height - p.y);
        if (c.x < 0f || c.x > Screen.width || c.y < 0f || c.y > Screen.height) return;

        Color previous = GUI.color;
        GUI.color = hudColor;

        if (ringTexture == null) ringTexture = MakeRing(64, 0.78f);
        float r = 14 * s;
        GUI.DrawTexture(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), ringTexture);
        Fill(new Rect(c.x - 1.5f * s, c.y - 1.5f * s, 3 * s, 3 * s));

        // Fall line from where the aircraft is going to where the weapon will land.
        if (aircraft.Speed > 5f)
        {
            Vector3 v;
            if (Project(cam.transform.position, aircraft.WorldVelocity.normalized, out v))
                DrawLine(new Vector2(v.x, v.y), c, 2 * s, r);
        }

        float range = (weapons.ImpactPoint - aircraft.transform.position).magnitude;
        string name = weapons.SelectedWeapon == WeaponSystem.Mode.Bomb ? "BMB " : "RKT ";
        GUI.Label(new Rect(c.x - 80 * s, c.y + r + 2 * s, 160 * s, 18 * s),
            name + (range / 1000f).ToString("0.0") + " km", hudCenter);

        GUI.color = previous;
    }

    /// <summary>A straight line from a to b, stopping <paramref name="shortenEnd"/> pixels short of b.</summary>
    void DrawLine(Vector2 a, Vector2 b, float thickness, float shortenEnd)
    {
        Vector2 d = b - a;
        float length = d.magnitude - shortenEnd;
        if (length <= 1f) return;

        Matrix4x4 saved = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        Fill(new Rect(a.x, a.y - thickness * 0.5f, length, thickness));
        GUI.matrix = saved;
    }

    // ------------------------------------------------------------------ instrument panel

    /// <summary>
    /// Cockpit view only: a panel across the bottom of the screen with an airspeed indicator,
    /// attitude indicator, altimeter, compass, engine and fuel gauges, and a status read-out.
    /// </summary>
    void DrawInstrumentPanel()
    {
        Color previous = GUI.color;

        float top = Screen.height * 0.78f;
        float height = Screen.height - top;
        GUI.color = new Color(0.09f, 0.1f, 0.11f, 1f);
        Fill(new Rect(0f, top, Screen.width, height));
        GUI.color = new Color(0.3f, 0.32f, 0.34f, 1f);
        Fill(new Rect(0f, top, Screen.width, 3 * s));

        float r = height * 0.38f;
        float cy = top + height * 0.46f;
        float spacing = r * 2.45f;
        float cx = Screen.width * 0.5f - spacing * 2.5f;

        // Airspeed: 0 - 1500 km/h over 270 degrees.
        DrawDial(new Vector2(cx, cy), r, "KM/H", SpeedKmh() / 1500f, -135f, 135f, SpeedKmh().ToString("0"));
        cx += spacing;

        DrawAttitude(new Vector2(cx, cy), r);
        cx += spacing;

        // Altimeter: the needle goes round once per 1000 m; the number is the full altitude.
        DrawDial(new Vector2(cx, cy), r, "ALT M", Mathf.Repeat(Altitude(), 1000f) / 1000f, 0f, 360f, Altitude().ToString("0"));
        cx += spacing;

        // Compass: the needle points to north.
        float heading = Heading();
        DrawDial(new Vector2(cx, cy), r, "HDG  N^", Mathf.Repeat(-heading, 360f) / 360f, 0f, 360f, heading.ToString("000"));
        cx += spacing;

        DrawDial(new Vector2(cx, cy), r, aircraft.Afterburner ? "RPM  AB" : "RPM %", aircraft.EngineLevel,
            -135f, 135f, (aircraft.EngineLevel * 100f).ToString("0"));
        cx += spacing;

        DrawDial(new Vector2(cx, cy), r, "FUEL KG", aircraft.Fuel / Mathf.Max(1f, aircraft.fuelCapacity),
            -135f, 135f, aircraft.Fuel.ToString("0"));

        // Status read-out on the left of the panel.
        GUI.color = hudColor;
        float x = 20 * s, y = top + 10 * s, lineH = 18 * s;
        foreach (string line in StatusLines())
        {
            if (line.Length == 0) continue;
            GUI.Label(new Rect(x, y, 300 * s, lineH), line, hudLeft); y += lineH;
        }

        GUI.color = previous;
    }

    /// <summary>A round gauge: black face, tick marks, one needle, a caption and the value as a number.</summary>
    /// <param name="fraction">0..1 position of the needle between the two angles.</param>
    /// <param name="fromAngle">Needle angle at 0, in degrees clockwise from straight up.</param>
    void DrawDial(Vector2 c, float r, string caption, float fraction, float fromAngle, float toAngle, string valueText)
    {
        if (discTexture == null) discTexture = MakeRing(128, -1f);     // inner radius below zero = solid disc
        if (bezelTexture == null) bezelTexture = MakeRing(128, 0.92f);
        float t = 2 * s;
        Rect face = new Rect(c.x - r, c.y - r, r * 2f, r * 2f);

        GUI.color = new Color(0.02f, 0.02f, 0.025f, 1f);
        GUI.DrawTexture(face, discTexture);
        GUI.color = new Color(0.55f, 0.57f, 0.6f, 1f);
        GUI.DrawTexture(face, bezelTexture);

        // Tick marks.
        GUI.color = new Color(0.85f, 0.85f, 0.85f, 1f);
        bool fullCircle = toAngle - fromAngle >= 359f;
        int ticks = fullCircle ? 10 : 11;
        for (int i = 0; i < ticks; i++)
        {
            float k = fullCircle ? i / (float)ticks : i / (float)(ticks - 1);
            Matrix4x4 saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Lerp(fromAngle, toAngle, k), c);
            Fill(new Rect(c.x - t * 0.5f, c.y - r * 0.88f, t, r * 0.13f));
            GUI.matrix = saved;
        }

        GUI.Label(new Rect(c.x - r, c.y - r * 0.55f, r * 2f, 18 * s), caption, hudCenter);
        GUI.Label(new Rect(c.x - r, c.y + r * 0.25f, r * 2f, 22 * s), valueText, hudBig);

        // Needle.
        GUI.color = Color.white;
        Matrix4x4 beforeNeedle = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Lerp(fromAngle, toAngle, Mathf.Clamp01(fraction)), c);
        Fill(new Rect(c.x - t * 0.75f, c.y - r * 0.8f, t * 1.5f, r * 0.8f));
        GUI.matrix = beforeNeedle;
        Fill(new Rect(c.x - 3 * s, c.y - 3 * s, 6 * s, 6 * s)); // hub
    }

    /// <summary>
    /// Attitude indicator (artificial horizon): blue sky over brown ground, tilting and sliding with
    /// the aircraft's bank and pitch, behind a fixed yellow aircraft symbol.
    /// Drawn as vertical strips, so it needs neither rotation nor clipping.
    /// </summary>
    void DrawAttitude(Vector2 c, float r)
    {
        Transform a = aircraft.transform;
        float pitch = Mathf.Asin(Mathf.Clamp(a.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float bank = Mathf.Atan2(-a.right.y, a.up.y);       // radians, + = right wing low
        float pixelsPerDegree = r / 30f;                    // 30 degrees of pitch from centre to edge

        // The ground lies on the side this unit vector points to (GUI coordinates, y down).
        // Level: straight down. Banked right: down and to the right, so the horizon rises on the right.
        float nx = Mathf.Sin(bank), ny = Mathf.Cos(bank);
        // Nose up -> the horizon moves toward the ground side.
        float offset = pitch * pixelsPerDegree;

        Color sky = new Color(0.25f, 0.5f, 0.85f, 1f);
        Color ground = new Color(0.45f, 0.3f, 0.15f, 1f);

        float strip = Mathf.Max(2f, 3f * s);
        float top = c.y - r, bottom = c.y + r;
        for (float x = c.x - r; x < c.x + r; x += strip)
        {
            float width = Mathf.Min(strip, c.x + r - x);
            float dx = x + width * 0.5f - c.x;

            // A point (dx, dy) from the centre is ground when nx*dx + ny*dy > offset.
            if (Mathf.Abs(ny) < 0.001f)
            {
                GUI.color = nx * dx > offset ? ground : sky;
                Fill(new Rect(x, top, width, bottom - top));
                continue;
            }

            float boundary = Mathf.Clamp(c.y + (offset - nx * dx) / ny, top, bottom);
            bool groundBelow = ny > 0f;
            GUI.color = groundBelow ? sky : ground;
            Fill(new Rect(x, top, width, boundary - top));
            GUI.color = groundBelow ? ground : sky;
            Fill(new Rect(x, boundary, width, bottom - boundary));
        }

        // Fixed aircraft symbol and frame.
        float t = 2 * s;
        GUI.color = new Color(1f, 0.85f, 0.1f, 1f);
        Fill(new Rect(c.x - r * 0.6f, c.y - t, r * 0.4f, t * 2f));
        Fill(new Rect(c.x + r * 0.2f, c.y - t, r * 0.4f, t * 2f));
        Fill(new Rect(c.x - t, c.y - t, t * 2f, t * 2f));
        GUI.color = new Color(0.55f, 0.57f, 0.6f, 1f);
        Outline(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), 3 * s);
    }

    // ------------------------------------------------------------------ helpers

    float SpeedKmh() { return aircraft.Speed * 3.6f; }
    float Altitude() { return aircraft.transform.position.y; }

    float Heading()
    {
        Vector3 f = aircraft.transform.forward;
        if (f.x * f.x + f.z * f.z < 0.0001f) return aircraft.transform.eulerAngles.y;
        return Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
    }

    /// <summary>Projects a world direction to GUI coordinates (y down). False if it is behind the camera.</summary>
    bool Project(Vector3 eye, Vector3 direction, out Vector3 gui)
    {
        Vector3 p = cam.WorldToScreenPoint(eye + direction * 1000f);
        gui = new Vector3(p.x, Screen.height - p.y, p.z);
        return p.z > 0f;
    }

    static void Fill(Rect r)
    {
        GUI.DrawTexture(r, Texture2D.whiteTexture);
    }

    static void Outline(Rect r, float t)
    {
        Fill(new Rect(r.x, r.y, r.width, t));
        Fill(new Rect(r.x, r.yMax - t, r.width, t));
        Fill(new Rect(r.x, r.y, t, r.height));
        Fill(new Rect(r.xMax - t, r.y, t, r.height));
    }

    static Texture2D MakeRing(int size, float innerRadius)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        Color[] pixels = new Color[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                // Soft edges: opaque between innerRadius and 1.
                float a = Mathf.Clamp01((d - innerRadius) * 12f) * Mathf.Clamp01((1f - d) * 12f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }
}
