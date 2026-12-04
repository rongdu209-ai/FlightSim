using UnityEngine;

/// <summary>
/// An aircraft carrier steaming north at a steady speed. The deck runs along the ship's z axis.
///  - Catapult: stop on the catapult (bow half of the deck) and the shuttle holds the aircraft;
///    run the engine up and it is launched.
///  - Arrestor wires: touch down on the aft part of the deck with the gear (and hook) down
///    and the wires stop the aircraft. Touching down beyond the wires is a bolter: go around.
/// While this exists it is also the player's spawn point.
/// </summary>
public class Carrier : MonoBehaviour
{
    /// <summary>The carrier of the running mission, or null.</summary>
    public static Carrier Current { get; private set; }

    public const float DeckHeight = 20f;   // deck surface above the ship's origin (sea level)
    public const float DeckLength = 300f;
    public const float DeckWidth = 60f;
    /// <summary>Where the ILS aims: the middle of the wires, as a distance aft of the ship's origin.</summary>
    public const float TouchdownAft = 90f;

    public AircraftController player;
    public float speed = 8f;                    // m/s
    [Tooltip("Catapult start, as a distance forward of the ship's origin.")]
    public float catapultStart = 40f;
    public float catapultStroke = 95f;
    public float catapultAcceleration = 33f;    // m/s^2
    [Tooltip("The wires catch an aircraft touching down between these distances aft of the ship's origin.")]
    public float wiresFrom = 55f, wiresTo = 125f;
    public float arrestDeceleration = 30f;      // m/s^2

    /// <summary>Catapult / deck message for the HUD, or null.</summary>
    public string Status { get; private set; }
    public Vector3 Velocity { get { return transform.forward * speed; } }
    /// <summary>True while the catapult or the wires have hold of the aircraft.</summary>
    public bool Busy { get { return state != State.Idle; } }

    enum State { Idle, Holding, Launching, Arresting }

    Rigidbody body;
    State state;
    float stateTime;
    bool wasOnDeck;
    float offDeckTime;

    /// <summary>Builds the ship at sea level, heading north.</summary>
    public static Carrier Build(Vector3 position, AircraftController player)
    {
        GameObject root = new GameObject("Carrier");
        root.transform.position = new Vector3(position.x, 0f, position.z);

        Material hull = FlightMaterials.Create(new Color(0.33f, 0.36f, 0.4f), 0.3f);
        Material dark = FlightMaterials.Create(new Color(0.12f, 0.12f, 0.13f), 0.2f);
        Material white = FlightMaterials.CreateUnlit(new Color(0.95f, 0.95f, 0.9f));

        // Hull and island keep their BoxColliders; the markings are visual only.
        Part(root, "Hull", hull, new Vector3(0f, DeckHeight * 0.5f - 3f, 0f), new Vector3(DeckWidth, DeckHeight + 6f, DeckLength), true);
        Part(root, "Island", hull, new Vector3(24f, DeckHeight + 13f, -20f), new Vector3(10f, 26f, 45f), true);
        Part(root, "Mast", dark, new Vector3(24f, DeckHeight + 33f, -20f), new Vector3(2f, 14f, 2f), false);

        float y = DeckHeight + 0.03f;
        Part(root, "Centreline", white, new Vector3(0f, y, 0f), new Vector3(0.8f, 0.05f, DeckLength - 20f), false);

        Carrier carrier = root.AddComponent<Carrier>();
        carrier.player = player;
        if (player != null) player.Respawned += carrier.OnPlayerRespawned;

        Part(root, "Catapult", dark, new Vector3(0f, y + 0.02f, carrier.catapultStart + carrier.catapultStroke * 0.5f),
            new Vector3(1.6f, 0.05f, carrier.catapultStroke), false);
        for (int i = 0; i < 3; i++)
        {
            float aft = Mathf.Lerp(carrier.wiresFrom + 10f, carrier.wiresTo - 10f, i / 2f);
            Part(root, "Wire " + (i + 1), dark, new Vector3(0f, y + 0.05f, -aft), new Vector3(40f, 0.12f, 0.4f), false);
        }

        // Kinematic: moved by this script, pushes the aircraft's wheels but is not pushed back.
        Rigidbody rb = root.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        carrier.body = rb;

        carrier.UpdateSpawn();
        return carrier;
    }

    static void Part(GameObject root, string name, Material material, Vector3 localPosition, Vector3 size, bool solid)
    {
        GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = name;
        if (!solid) DestroyImmediate(part.GetComponent<Collider>());
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = size;
        part.GetComponent<Renderer>().sharedMaterial = material;
    }

    void OnEnable()
    {
        Current = this;
    }

    void OnDisable()
    {
        if (Current == this) Current = null;
        if (player != null) player.Respawned -= OnPlayerRespawned;
    }

    /// <summary>The aircraft was put back on the catapult: let go of whatever the catapult or wires were doing.</summary>
    void OnPlayerRespawned()
    {
        SetState(State.Idle);
        wasOnDeck = false;
        offDeckTime = 0f;
    }

    /// <summary>The player respawns on the catapult, moving with the ship.</summary>
    void UpdateSpawn()
    {
        if (player == null) return;
        Vector3 local = new Vector3(0f, DeckHeight + AircraftFactory.WheelBottom + 0.05f, catapultStart);
        player.SetSpawn(transform.TransformPoint(local), transform.rotation, Velocity);
    }

    void SetState(State next)
    {
        state = next;
        stateTime = 0f;
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        if (body != null) body.MovePosition(body.position + Velocity * dt);
        UpdateSpawn();

        Status = null;
        if (player == null || player.Crashed)
        {
            SetState(State.Idle);
            wasOnDeck = false;
            return;
        }

        Vector3 local = transform.InverseTransformPoint(player.transform.position);
        Vector3 relative = player.WorldVelocity - Velocity;
        Vector3 forward = transform.forward;
        float forwardSpeed = Vector3.Dot(relative, forward);
        bool onDeck = player.Grounded && Mathf.Abs(local.x) < DeckWidth * 0.5f && Mathf.Abs(local.z) < DeckLength * 0.5f;
        // A touchdown is a return to the deck after real time in the air, not a wheel skipping.
        bool touchedDown = onDeck && !wasOnDeck && offDeckTime > 2f;
        offDeckTime = onDeck ? 0f : offDeckTime + dt;
        wasOnDeck = onDeck;
        stateTime += dt;

        switch (state)
        {
            case State.Idle:
                if (!onDeck) break;
                if (Mathf.Abs(local.x) < 6f && Mathf.Abs(local.z - catapultStart) < 10f && Mathf.Abs(forwardSpeed) < 3f
                    && player.Throttle < 0.5f) // hooks up at low power only, so rolling in at full power is not a launch
                {
                    SetState(State.Holding);
                }
                else if (player.GearDown && forwardSpeed > 15f && -local.z > wiresFrom && -local.z < wiresTo)
                {
                    SetState(State.Arresting);
                }
                else if (touchedDown && forwardSpeed > 30f && -local.z <= wiresFrom)
                {
                    Radio.Say("CARRIER", "Bolter! Bolter! Full power, go around.");
                }
                else if (relative.magnitude < 3f)
                {
                    Status = "TAXI FORWARD TO THE CATAPULT TO LAUNCH";
                }
                break;

            case State.Holding:
                if (!onDeck || Mathf.Abs(local.z - catapultStart) > 14f)
                {
                    SetState(State.Idle);
                    break;
                }
                // The shuttle holds the aircraft against the engine: cancel any movement along or across the deck.
                Vector3 slide = new Vector3(relative.x, 0f, relative.z);
                player.Accelerate(Vector3.ClampMagnitude(-slide / dt * 0.5f, 60f)); // half: the tyres cancel the rest
                Status = "ON CATAPULT - THROTTLE UP TO LAUNCH";
                if (player.Throttle > 0.9f && player.EngineLevel > 0.85f)
                {
                    SetState(State.Launching);
                    Radio.Say("CARRIER", "Launch!");
                }
                break;

            case State.Launching:
                player.Accelerate(forward * catapultAcceleration);
                Status = "CATAPULT LAUNCH";
                if (local.z > catapultStart + catapultStroke || stateTime > 4f) SetState(State.Idle);
                break;

            case State.Arresting:
                if (forwardSpeed < 0.5f || (!onDeck && stateTime > 1f))
                {
                    if (forwardSpeed < 0.5f) Radio.Say("CARRIER", "Trapped. Welcome aboard.");
                    SetState(State.Idle);
                    break;
                }
                player.Accelerate(-forward * Mathf.Min(arrestDeceleration, forwardSpeed / dt));
                Status = "ARRESTED";
                break;
        }
    }
}
