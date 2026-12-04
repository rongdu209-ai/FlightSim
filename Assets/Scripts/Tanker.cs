using UnityEngine;

/// <summary>
/// Air-to-air refuelling. Sits on a friendly AI aircraft that flies a long racetrack at a steady speed
/// and trails a hose with a basket. The player takes fuel by holding the nose close to the basket
/// with little closing speed.
/// </summary>
public class Tanker : MonoBehaviour
{
    /// <summary>The tanker of the running mission, or null.</summary>
    public static Tanker Current { get; private set; }

    public AircraftController receiver;
    [Tooltip("Basket position in the tanker's local space.")]
    public Vector3 basketOffset = new Vector3(0f, -6f, -34f);
    [Tooltip("Refuelling probe position in the receiver's local space.")]
    public Vector3 probeOffset = new Vector3(0f, 0.5f, 5.5f);
    [Tooltip("The probe must come this close to the basket to connect (metres).")]
    public float connectDistance = 15f;
    [Tooltip("Once connected, the hose holds out to this distance (metres).")]
    public float disconnectDistance = 28f;
    [Tooltip("No contact above this relative speed (m/s).")]
    public float maxClosure = 20f;
    public float transferRate = 80f;      // kg/s

    /// <summary>True while fuel is flowing.</summary>
    public bool Connected { get; private set; }
    /// <summary>Probe to basket, in metres.</summary>
    public float Distance { get; private set; }
    /// <summary>Speed relative to the tanker, in m/s.</summary>
    public float Closure { get; private set; }
    /// <summary>True when the receiver is close enough for the HUD to show contact guidance.</summary>
    public bool InPreContact { get { return Distance < 600f; } }

    AircraftController self;

    /// <summary>Adds the hose and basket to an aircraft and makes it the mission's tanker.</summary>
    public static Tanker Attach(GameObject aircraft, AircraftController receiver)
    {
        Tanker tanker = aircraft.AddComponent<Tanker>();
        tanker.receiver = receiver;

        Material hoseMaterial = FlightMaterials.Create(new Color(0.08f, 0.08f, 0.08f), 0.3f);
        Material basketMaterial = FlightMaterials.Create(new Color(0.9f, 0.9f, 0.85f), 0.3f);

        // The hose runs from under the tail to the basket.
        Vector3 from = new Vector3(0f, -0.6f, -6f);
        Vector3 to = tanker.basketOffset;
        GameObject hose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        hose.name = "Hose";
        DestroyImmediate(hose.GetComponent<Collider>());
        hose.transform.SetParent(aircraft.transform, false);
        hose.transform.localPosition = (from + to) * 0.5f;
        hose.transform.localRotation = Quaternion.LookRotation(to - from);
        hose.transform.localScale = new Vector3(0.15f, 0.15f, (to - from).magnitude);
        hose.GetComponent<Renderer>().sharedMaterial = hoseMaterial;

        GameObject basket = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        basket.name = "Basket";
        DestroyImmediate(basket.GetComponent<Collider>());
        basket.transform.SetParent(aircraft.transform, false);
        basket.transform.localPosition = to;
        basket.transform.localScale = new Vector3(1.4f, 1.4f, 0.8f);
        basket.GetComponent<Renderer>().sharedMaterial = basketMaterial;

        return tanker;
    }

    void Awake()
    {
        self = GetComponent<AircraftController>();
        Distance = float.MaxValue;
    }

    void OnEnable()
    {
        Current = this;
    }

    void OnDisable()
    {
        if (Current == this) Current = null;
        Connected = false;
    }

    void Update()
    {
        if (receiver == null || self == null || self.Crashed || receiver.Crashed || receiver.Grounded)
        {
            Connected = false;
            Distance = float.MaxValue;
            return;
        }

        Vector3 basket = transform.TransformPoint(basketOffset);
        Vector3 probe = receiver.transform.TransformPoint(probeOffset);
        Distance = (basket - probe).magnitude;
        Closure = (receiver.WorldVelocity - self.WorldVelocity).magnitude;

        bool full = receiver.Fuel >= receiver.fuelCapacity - 0.5f;
        bool wasConnected = Connected;
        if (Connected)
            Connected = Distance < disconnectDistance && Closure < maxClosure * 1.5f && !full;
        else
            // Needs a real deficit to connect, so a full receiver sitting in the basket does not reconnect over and over.
            Connected = Distance < connectDistance && Closure < maxClosure && receiver.Fuel < receiver.fuelCapacity * 0.97f;

        if (Connected && !wasConnected) Radio.Say("TANKER", "Contact. Taking fuel.");
        else if (!Connected && wasConnected) Radio.Say("TANKER", full ? "Tanks full. Disconnect." : "Disconnect.");

        if (Connected) receiver.AddFuel(transferRate * Time.deltaTime);
    }
}
