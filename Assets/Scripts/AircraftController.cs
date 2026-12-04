using UnityEngine;

/// <summary>
/// Jet flight model on top of a Rigidbody:
/// lift (with stall), parasitic / induced / transonic drag, side force,
/// an engine with spool-up lag and afterburner, air density falling with altitude,
/// flaps, retractable gear, airbrake, a G limiter, control torques that scale with
/// dynamic pressure, and weathervane stability.
/// Wheels are frictionless SphereColliders; rolling resistance, brakes, tyre grip and
/// ground steering are applied here as forces while a wheel touches the ground.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(AircraftInput))]
public class AircraftController : MonoBehaviour
{
    /// <summary>Systems that battle damage can knock out. Cleared on respawn.</summary>
    [System.Flags]
    public enum Failure
    {
        None = 0,
        Engine = 1,       // thrust halved
        Controls = 2,     // stick and rudder much less effective
        FuelLeak = 4,     // fuel drains away
        Gear = 8,         // the gear cannot be moved
        Hydraulics = 16,  // no flaps, no airbrake
    }

    public const float SeaLevelDensity = 1.225f;  // kg/m^3
    public const float SpeedOfSound = 340f;       // m/s (kept constant for simplicity)

    [Header("Airframe")]
    public float mass = 9000f;            // kg
    public float wingArea = 28f;          // m^2

    [Header("Engine")]
    public float militaryThrust = 60000f;     // N at sea level, dry
    public float afterburnerThrust = 100000f; // N at sea level, wet
    [Tooltip("Throttle position above which the afterburner lights.")]
    [Range(0.5f, 1f)] public float afterburnerDetent = 0.9f;
    [Tooltip("How fast the engine follows the throttle (fraction per second).")]
    public float spoolRate = 0.35f;
    [Tooltip("Throttle change per second while the throttle key is held.")]
    public float throttleRate = 0.5f;

    [Header("Fuel")]
    public float fuelCapacity = 3000f;        // kg
    [Tooltip("Fuel flow in kg/s at idle, at full dry thrust, and in full afterburner.")]
    public float idleFuelFlow = 0.3f;
    public float militaryFuelFlow = 2f;
    public float afterburnerFuelFlow = 8f;
    [Tooltip("Never runs dry. Used for AI aircraft.")]
    public bool infiniteFuel;

    [Header("Lift / drag")]
    [Tooltip("Lift coefficient at zero angle of attack.")]
    public float liftAtZeroAoA = 0.1f;
    [Tooltip("Lift coefficient gained per radian of angle of attack.")]
    public float liftSlope = 4.5f;
    [Tooltip("Angle of attack (degrees) beyond which the wing stalls.")]
    public float stallAngle = 20f;
    public float parasiticDrag = 0.02f;
    public float inducedDrag = 0.08f;
    [Tooltip("Extra parasitic drag (as a multiple) once fully supersonic.")]
    public float transonicDragRise = 1.5f;
    public float sideForce = 1.0f;

    [Header("Flaps / gear / airbrake")]
    public float flapLift = 0.4f;
    public float flapDrag = 0.03f;
    public float gearDrag = 0.02f;
    public float airbrakeDrag = 0.06f;

    [Header("Controls (angular acceleration, rad/s^2 at full authority)")]
    public float pitchPower = 1.2f;
    public float rollPower = 4f;
    public float yawPower = 0.5f;
    [Tooltip("Airspeed (m/s, sea level) at which the controls reach full authority.")]
    public float fullAuthoritySpeed = 90f;
    public float pitchStability = 3f;
    public float yawStability = 3f;
    public float angularDamping = 2f;
    [Tooltip("The G limiter fades out pitch input as the load factor approaches this.")]
    public float maxG = 9f;
    public float minG = -3f;

    [Header("Ground handling")]
    [Tooltip("Touching down with more sink rate than this (m/s) is a crash.")]
    public float maxTouchdownSink = 6f;
    public float rollingResistance = 0.2f;   // m/s^2
    public float brakeDeceleration = 5f;     // m/s^2
    [Tooltip("Maximum sideways acceleration the tyres can provide (m/s^2).")]
    public float tireGrip = 8f;
    [Tooltip("Yaw acceleration from rudder input while taxiing (rad/s^2).")]
    public float groundSteering = 0.6f;
    [Tooltip("Wheels and struts: hidden and disabled while the gear is up.")]
    public GameObject[] gearObjects;
    [Tooltip("Shown only while the afterburner is lit.")]
    public GameObject afterburnerFlame;
    [Tooltip("Smoke trail that starts when the aircraft is badly damaged.")]
    public TrailRenderer damageSmoke;

    [Header("Battle damage")]
    [Tooltip("Chance of a system failure per point of damage taken (0.03 = a 30-damage hit fails something 90% of the time).")]
    public float failureChancePerDamage = 0.03f;
    public float fuelLeakRate = 12f;      // kg/s

    [Header("Spawn")]
    public float spawnSpeed = 0f;         // m/s (0 = parked on the runway)
    public float spawnThrottle = 0f;
    public bool spawnGearDown = true;
    [Tooltip("On: the aircraft is put back at its spawn point after a crash (the player). " +
             "Off: a crash destroys it for good (AI aircraft).")]
    public bool respawnOnCrash = true;
    public float respawnDelay = 3f;

    public float Throttle { get; private set; }
    /// <summary>Engine output 0..1, lagging behind the throttle.</summary>
    public float EngineLevel { get; private set; }
    public bool Afterburner { get; private set; }
    public float Fuel { get; private set; }             // kg
    public float Speed { get; private set; }            // m/s
    public float Mach { get; private set; }
    public float VerticalSpeed { get; private set; }    // m/s
    public float AngleOfAttack { get; private set; }    // degrees
    /// <summary>Load factor along the aircraft's up axis (1 = level flight).</summary>
    public float GForce { get; private set; }
    public bool Stalled { get; private set; }
    /// <summary>True while at least one wheel is touching the ground.</summary>
    public bool Grounded { get; private set; }
    public bool GearDown { get; private set; }
    public bool FlapsDown { get; private set; }
    public bool AirbrakeOut { get; private set; }
    public bool Crashed { get; private set; }
    /// <summary>True if the last loss of the aircraft was the pilot ejecting.</summary>
    public bool Ejected { get; private set; }
    public Failure Failures { get; private set; }
    /// <summary>Sink rate (m/s) of the most recent touchdown.</summary>
    public float LastTouchdownSink { get; private set; }
    float airborneTime;
    public Vector3 WorldVelocity { get { return Velocity; } }

    /// <summary>Raised every time the aircraft is put back on the runway.</summary>
    public event System.Action Respawned;

    Rigidbody rb;
    AircraftInput input;
    Damageable damageable;
    Vector3 spawnPosition;
    Quaternion spawnRotation;
    Vector3 spawnBaseVelocity;      // velocity of whatever the spawn point stands on (a carrier deck)
    bool spawnSet;
    Vector3 contactGroundVelocity;  // set by collision callbacks, consumed in FixedUpdate

    /// <summary>Velocity of the surface the wheels are on: zero on land, the ship's velocity on a carrier deck.</summary>
    public Vector3 GroundVelocity { get; private set; }
    /// <summary>Speed over the surface the wheels are on (m/s); the airspeed when airborne.</summary>
    public float GroundSpeed { get { return Grounded ? (Velocity - GroundVelocity).magnitude : Speed; } }

    /// <summary>Moves the place where the aircraft respawns.</summary>
    public void SetSpawn(Vector3 position, Quaternion rotation, Vector3 baseVelocity)
    {
        spawnPosition = position;
        spawnRotation = rotation;
        spawnBaseVelocity = baseVelocity;
        spawnSet = true;
    }

    /// <summary>An outside push (catapult, arrestor wire), as a world-space acceleration for this physics step.</summary>
    public void Accelerate(Vector3 worldAcceleration)
    {
        if (Crashed) return;
        rb.AddForce(worldAcceleration, ForceMode.Acceleration);
    }
    float crashTime;
    Vector3 lastVelocity;
    bool wheelContact;   // set by collision callbacks, consumed in FixedUpdate

    Vector3 Velocity
    {
#if UNITY_6000_0_OR_NEWER
        get { return rb.linearVelocity; }
        set { rb.linearVelocity = value; }
#else
        get { return rb.velocity; }
        set { rb.velocity = value; }
#endif
    }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        input = GetComponent<AircraftInput>();

        rb.mass = mass;
        rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        // Never sleep: a sleeping body gets no OnCollisionStay, so a parked aircraft would stop reporting Grounded.
        rb.sleepThreshold = 0f;
#if UNITY_6000_0_OR_NEWER
        rb.linearDamping = 0f;
        rb.angularDamping = angularDamping;
#else
        rb.drag = 0f;
        rb.angularDrag = angularDamping;
#endif
    }

    void Start()
    {
        damageable = GetComponent<Damageable>();
        if (damageable != null)
        {
            damageable.Died += OnDestroyedByDamage;
            damageable.Damaged += OnDamaged;
        }

        if (!spawnSet)
        {
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
        }
        Respawn();
    }

    void OnDestroyedByDamage(Damageable d)
    {
        Crash();
    }

    /// <summary>Takes on fuel (ground crew or tanker).</summary>
    public void AddFuel(float kg)
    {
        Fuel = Mathf.Min(fuelCapacity, Fuel + Mathf.Max(0f, kg));
    }

    /// <summary>Clears every system failure.</summary>
    public void Repair()
    {
        Failures = Failure.None;
    }

    bool Has(Failure failure)
    {
        return (Failures & failure) != 0;
    }

    /// <summary>Every hit may knock out one system; bigger hits are more likely to.</summary>
    void OnDamaged(float amount)
    {
        if (Crashed) return;
        if (respawnOnCrash) CombatStats.DamageTaken += amount; // only the player respawns

        if (UnityEngine.Random.value < amount * failureChancePerDamage)
        {
            Failure[] systems = { Failure.Engine, Failure.Controls, Failure.FuelLeak, Failure.Gear, Failure.Hydraulics };
            Failures |= systems[UnityEngine.Random.Range(0, systems.Length)];
            if (Has(Failure.Hydraulics)) FlapsDown = false;
        }
    }

    void Update()
    {
        if (afterburnerFlame != null && afterburnerFlame.activeSelf != Afterburner)
            afterburnerFlame.SetActive(Afterburner);

        // Trail smoke once more than half the health is gone.
        if (damageSmoke != null)
        {
            bool smoking = !Crashed && damageable != null && damageable.Health < damageable.maxHealth * 0.5f;
            if (damageSmoke.emitting != smoking) damageSmoke.emitting = smoking;
        }

        if (respawnOnCrash && (input.ResetPressed || (Crashed && Time.time - crashTime > respawnDelay)))
        {
            Respawn();
            return;
        }
        // Paused (the mission menu is open): ignore key presses meant for the menu.
        if (Crashed || Time.timeScale == 0f) return;

        if (input.EjectPressed && respawnOnCrash)
        {
            Ejected = true;
            CombatStats.Ejections++;
            Crash();
            return;
        }

        if (input.ToggleFlapsPressed && !Has(Failure.Hydraulics)) FlapsDown = !FlapsDown;
        // The gear can only be moved in the air: retracting it on the ground would drop the airframe.
        if (input.ToggleGearPressed && !Grounded && !Has(Failure.Gear)) SetGear(!GearDown);
    }

    void SetGear(bool down)
    {
        GearDown = down;
        if (gearObjects == null) return;
        for (int i = 0; i < gearObjects.Length; i++)
            if (gearObjects[i] != null) gearObjects[i].SetActive(down);
    }

    void FixedUpdate()
    {
        if (Crashed) return;
        float dt = Time.fixedDeltaTime;

        Grounded = wheelContact;
        wheelContact = false;
        GroundVelocity = Grounded ? contactGroundVelocity : Vector3.zero;
        if (!Grounded) airborneTime += dt;

        // Load factor: what the pilot feels = acceleration minus gravity, along the aircraft's up axis.
        Vector3 acceleration = (Velocity - lastVelocity) / dt;
        lastVelocity = Velocity;
        float g = Vector3.Dot(acceleration - Physics.gravity, transform.up) / 9.81f;
        GForce = Mathf.Lerp(GForce, g, 0.2f);

        // Engine: follows the throttle with a lag; the afterburner lights past the detent.
        Throttle = Mathf.Clamp01(Throttle + input.ThrottleAxis * throttleRate * dt);
        bool hasFuel = infiniteFuel || Fuel > 0f;
        EngineLevel = Mathf.MoveTowards(EngineLevel, hasFuel ? Throttle : 0f, spoolRate * dt); // flames out when dry
        Afterburner = EngineLevel > afterburnerDetent;

        if (!infiniteFuel)
        {
            float flow = Afterburner
                ? Mathf.Lerp(militaryFuelFlow, afterburnerFuelFlow, Mathf.InverseLerp(afterburnerDetent, 1f, EngineLevel))
                : Mathf.Lerp(idleFuelFlow, militaryFuelFlow, EngineLevel / afterburnerDetent);
            if (Has(Failure.FuelLeak)) flow += fuelLeakRate;
            Fuel = Mathf.Max(0f, Fuel - flow * dt);
        }

        // Thinner air higher up: less lift and drag, and less thrust.
        float altitude = Mathf.Max(0f, transform.position.y);
        float density = SeaLevelDensity * Mathf.Exp(-altitude / 8500f);
        float densityRatio = density / SeaLevelDensity;

        float thrustNewtons = Afterburner
            ? Mathf.Lerp(militaryThrust, afterburnerThrust, Mathf.InverseLerp(afterburnerDetent, 1f, EngineLevel))
            : militaryThrust * (EngineLevel / afterburnerDetent);
        thrustNewtons *= Mathf.Pow(densityRatio, 0.7f);
        if (Has(Failure.Engine)) thrustNewtons *= 0.5f;

        // Velocity in the aircraft's own frame: x = right, y = up, z = forward.
        Vector3 localVel = transform.InverseTransformDirection(Velocity);
        float speed = localVel.magnitude;
        float mach = speed / SpeedOfSound;
        float dynamicPressure = 0.5f * density * speed * speed;

        float aoa = 0f, slip = 0f;
        if (speed > 1f)
        {
            aoa = Mathf.Atan2(-localVel.y, localVel.z);
            slip = Mathf.Atan2(localVel.x, localVel.z);
        }

        // Lift coefficient: linear up to the stall angle, then it collapses.
        float clZero = liftAtZeroAoA + (FlapsDown ? flapLift : 0f);
        float aoaDeg = aoa * Mathf.Rad2Deg;
        float cl;
        bool stalled = Mathf.Abs(aoaDeg) > stallAngle;
        if (!stalled)
        {
            cl = clZero + liftSlope * aoa;
        }
        else
        {
            float maxCl = clZero + liftSlope * stallAngle * Mathf.Deg2Rad;
            float past = Mathf.InverseLerp(stallAngle, stallAngle + 15f, Mathf.Abs(aoaDeg));
            cl = Mathf.Sign(aoa) * maxCl * Mathf.Lerp(1f, 0.4f, past);
        }

        // Lift acts perpendicular to the airflow, in the aircraft's pitch plane.
        Vector3 flowYZ = new Vector3(0f, localVel.y, localVel.z);
        Vector3 liftDir = flowYZ.sqrMagnitude > 0.01f
            ? Vector3.Cross(flowYZ.normalized, Vector3.right)
            : Vector3.up;
        Vector3 lift = liftDir * (dynamicPressure * wingArea * cl);

        AirbrakeOut = input.Brake && !Has(Failure.Hydraulics);
        float cd = parasiticDrag * (1f + transonicDragRise * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.85f, 1.1f, mach)))
                 + inducedDrag * cl * cl
                 + (FlapsDown ? flapDrag : 0f)
                 + (GearDown ? gearDrag : 0f)
                 + (AirbrakeOut ? airbrakeDrag : 0f);
        Vector3 drag = speed > 0.01f
            ? -localVel.normalized * (dynamicPressure * wingArea * cd)
            : Vector3.zero;

        Vector3 side = Vector3.right * (-Mathf.Clamp(slip, -0.5f, 0.5f) * dynamicPressure * wingArea * sideForce);
        Vector3 thrust = Vector3.forward * thrustNewtons;

        rb.AddRelativeForce(lift + drag + side + thrust);

        // Control surfaces only work when air is flowing over them.
        float refPressure = 0.5f * SeaLevelDensity * fullAuthoritySpeed * fullAuthoritySpeed;
        float authority = Mathf.Clamp(dynamicPressure / refPressure, 0f, 1.5f);

        // G limiter: fade out the pull (or push) as the load factor nears the limit.
        float pitchCommand = input.Pitch;
        if (pitchCommand > 0f) pitchCommand *= Mathf.Clamp01((maxG - GForce) / 2f);
        else if (pitchCommand < 0f) pitchCommand *= Mathf.Clamp01((GForce - minG) / 2f);

        // Unity axes: +x rotation = nose down, +y = nose right, +z = roll left.
        // Damaged controls respond weakly; the airframe's natural stability is unaffected.
        float control = Has(Failure.Controls) ? 0.4f : 1f;
        Vector3 torque = new Vector3(
            -pitchCommand * pitchPower * control + Mathf.Clamp(aoa, -0.6f, 0.6f) * pitchStability,
            input.Yaw * yawPower * control + Mathf.Clamp(slip, -0.6f, 0.6f) * yawStability,
            -input.Roll * rollPower * control);
        rb.AddRelativeTorque(torque * authority, ForceMode.Acceleration);

        if (Grounded)
        {
            // Rolling resistance + brakes: never more than what stops the aircraft this step.
            // Measured against the surface under the wheels, which moves if it is a carrier deck.
            Vector3 groundVel = transform.InverseTransformDirection(Velocity - GroundVelocity);
            float decel = rollingResistance + (input.Brake ? brakeDeceleration : 0f);
            float longitudinal = -Mathf.Sign(groundVel.z) * Mathf.Min(decel, Mathf.Abs(groundVel.z) / dt);

            // Tyres resist sliding sideways.
            float lateral = Mathf.Clamp(-groundVel.x / dt, -tireGrip, tireGrip);

            rb.AddRelativeForce(new Vector3(lateral, 0f, longitudinal), ForceMode.Acceleration);

            // Nose-wheel steering: needs some roll speed, fades in over the first 5 m/s.
            float steer = input.Yaw * groundSteering * Mathf.Clamp(groundVel.z / 5f, -1f, 1f);
            rb.AddRelativeTorque(new Vector3(0f, steer, 0f), ForceMode.Acceleration);
        }

        Speed = speed;
        Mach = mach;
        VerticalSpeed = Velocity.y;
        AngleOfAttack = aoaDeg;
        Stalled = stalled && speed > 5f && !Grounded;
        if (damageable != null) damageable.velocity = Velocity;
    }

    void OnCollisionEnter(Collision collision)
    {
        EvaluateContact(collision, true);
    }

    void OnCollisionStay(Collision collision)
    {
        EvaluateContact(collision, false);
    }

    /// <summary>
    /// Wheels (SphereColliders) may touch the ground gently; anything else is a crash:
    /// the airframe touching something, a hard touchdown, or ditching in the sea.
    /// </summary>
    void EvaluateContact(Collision collision, bool entering)
    {
        if (Crashed) return;

        if (collision.gameObject.name == "Sea")
        {
            Crash();
            return;
        }

        int count = collision.contactCount;
        float sink = 0f;
        for (int i = 0; i < count; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            if (!(contact.thisCollider is SphereCollider))
            {
                Crash();
                return;
            }
            if (entering)
            {
                sink = Mathf.Max(sink, Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal)));
                if (sink > maxTouchdownSink)
                {
                    Crash();
                    return;
                }
            }
        }
        if (count > 0)
        {
            // First wheel contact after flying: remember how hard the touchdown was.
            // A bounce or skip (briefly airborne) keeps the hardest sink of the same landing.
            if (entering && !Grounded)
            {
                LastTouchdownSink = airborneTime > 2f ? sink : Mathf.Max(LastTouchdownSink, sink);
                airborneTime = 0f;
            }
            wheelContact = true;
            Carrier deck = collision.gameObject.GetComponentInParent<Carrier>();
            contactGroundVelocity = deck != null ? deck.Velocity : Vector3.zero;
        }
    }

    public void Crash()
    {
        if (Crashed) return;
        Crashed = true;
        Grounded = false;
        wheelContact = false;
        crashTime = Time.time;
        Velocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.isKinematic = true;
        Speed = 0f;
        Mach = 0f;
        VerticalSpeed = 0f;
        Afterburner = false;
        if (damageable != null) damageable.velocity = Vector3.zero;

        if (damageSmoke != null) damageSmoke.emitting = false;

        if (respawnOnCrash)
        {
            CombatStats.AircraftLost++;
            Explosion.Spawn(transform.position, 30f);
        }
        else if (damageable != null && !damageable.IsDead)
        {
            // No respawn: flying into something is fatal. Damageable makes the explosion and removes the object.
            damageable.ApplyDamage(float.MaxValue);
        }
    }

    public void Respawn()
    {
        rb.isKinematic = false;
        transform.SetPositionAndRotation(spawnPosition, spawnRotation);
        rb.position = spawnPosition;
        rb.rotation = spawnRotation;
        Velocity = spawnRotation * Vector3.forward * spawnSpeed + spawnBaseVelocity;
        rb.angularVelocity = Vector3.zero;
        lastVelocity = Velocity;
        GForce = 1f;
        Throttle = spawnThrottle;
        EngineLevel = spawnThrottle;
        Afterburner = false;
        FlapsDown = false;
        Fuel = fuelCapacity;
        SetGear(spawnGearDown);
        Crashed = false;
        Ejected = false;
        Failures = Failure.None;
        Stalled = false;
        Grounded = false;
        wheelContact = false;
        GroundVelocity = Vector3.zero;
        airborneTime = 0f;
        LastTouchdownSink = 0f;
        if (damageSmoke != null) damageSmoke.Clear();
        if (damageable != null) damageable.Restore();
        if (Respawned != null) Respawned();
    }
}
