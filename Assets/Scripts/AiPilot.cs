using UnityEngine;

/// <summary>
/// AI pilot. The aircraft itself is a normal AircraftController (same flight model as the player);
/// this script only works the stick and throttle through AircraftInput.SetControls.
///
/// It attacks the nearest airborne aircraft of another team with gun and missiles, drops flares
/// when a missile is chasing it, and avoids the terrain. When there is nothing to attack:
///  - with a leader set (a wingman) it flies formation on the leader;
///  - otherwise (a hostile, or a wingman whose leader is on the ground) it patrols its waypoints.
/// </summary>
[RequireComponent(typeof(AircraftController))]
[RequireComponent(typeof(Damageable))]
public class AiPilot : MonoBehaviour
{
    [Tooltip("Formation leader. Set for a wingman; leave empty for a hostile.")]
    public AircraftController leader;
    [Tooltip("Formation slot in the leader's local space (x = right, y = up, z = forward).")]
    public Vector3 formationOffset = new Vector3(60f, 5f, -60f);
    public Vector3[] waypoints;
    [Tooltip("Never attacks: just flies its waypoints (a tanker).")]
    public bool passive;

    public enum Order { EngageAtWill, AttackTarget, Rejoin }
    [Tooltip("Wingman orders: attack anything in range, attack one given aircraft, or hold fire and stay in formation.")]
    public Order order = Order.EngageAtWill;
    [Tooltip("The aircraft to attack under Order.AttackTarget.")]
    public Damageable orderedTarget;

    /// <summary>Every AI pilot in the scene.</summary>
    public static readonly System.Collections.Generic.List<AiPilot> Active = new System.Collections.Generic.List<AiPilot>();

    /// <summary>What this pilot is attacking, or null.</summary>
    public Damageable Target { get { return target; } }
    /// <summary>True while this pilot is holding its target in the missile envelope, about to launch.</summary>
    public bool Locking
    {
        get { return target != null && missileLockTimer > 0f && Time.time >= nextMissileTime - missileLockTime; }
    }

    /// <summary>True if any pilot is about to launch a missile at <paramref name="who"/>.</summary>
    public static bool AnyLocking(Damageable who)
    {
        if (who == null) return false;
        for (int i = 0; i < Active.Count; i++)
            if (Active[i] != null && Active[i].target == who && Active[i].Locking) return true;
        return false;
    }

    void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
    }

    void OnDisable()
    {
        Active.Remove(this);
    }

    [Header("Flight")]
    public float cruiseSpeed = 220f;      // m/s
    [Tooltip("Below this speed the pilot stops manoeuvring and accelerates.")]
    public float minSpeed = 110f;
    public float minHeightAboveGround = 500f;
    [Tooltip("The pilot eases off the stick as the angle of attack approaches this (degrees).")]
    public float maxAoA = 15f;
    [Tooltip("How hard the pilot is willing to pull (1 = full stick).")]
    [Range(0.3f, 1f)] public float maxPull = 1f;

    [Header("Combat")]
    public float engageRange = 6000f;
    public float disengageRange = 11000f;
    public float gunRange = 900f;
    public float gunFireRate = 10f;
    public float gunDamage = 5f;
    public float gunSpread = 0.6f;        // degrees
    public float muzzleVelocity = 900f;

    [Header("Missiles")]
    public int missiles = 2;
    public float missileMinRange = 1500f;
    public float missileMaxRange = 6000f;
    [Tooltip("The target must stay within this angle of the nose for missileLockTime seconds.")]
    public float missileLockAngle = 20f;
    public float missileLockTime = 2.5f;
    public float missileCooldown = 20f;
    public float missileDamage = 70f;

    [Header("Countermeasures")]
    public int flares = 8;
    public float flareInterval = 1.2f;

    AircraftController aircraft;
    AircraftInput controls;
    Rigidbody body;
    Damageable self;
    Damageable target;
    AircraftController targetAircraft;
    float nextTargetScan;
    int waypointIndex;
    float nextShotTime;
    float missileLockTimer;
    float nextMissileTime;
    float nextFlareTime;

    void Awake()
    {
        aircraft = GetComponent<AircraftController>();
        controls = GetComponent<AircraftInput>();
        body = GetComponent<Rigidbody>();
        self = GetComponent<Damageable>();
    }

    /// <summary>0 = easy, 0.5 = normal, 1 = hard.</summary>
    public void ApplySkill(float skill)
    {
        gunSpread = Mathf.Lerp(1.4f, 0.35f, skill);
        gunDamage = Mathf.Lerp(3f, 7f, skill);
        missiles = Mathf.RoundToInt(Mathf.Lerp(0f, 3f, skill) + 0.01f); // 0 / 2 / 3
        missileLockTime = Mathf.Lerp(4f, 1.8f, skill);
        maxPull = Mathf.Lerp(0.6f, 1f, skill);
        engageRange = Mathf.Lerp(4500f, 7000f, skill);
    }

    /// <summary>
    /// Nearest airborne aircraft of another team. A new target must be inside engageRange;
    /// the current one is kept until it is beyond disengageRange. Aircraft on the ground are left alone.
    /// </summary>
    /// <summary>Gives new orders, effective at once (not at the next target scan).</summary>
    public void SetOrder(Order newOrder, Damageable newTarget)
    {
        order = newOrder;
        orderedTarget = newTarget;
        target = null;
        targetAircraft = null;
        missileLockTimer = 0f;
        nextTargetScan = 0f;
    }

    Damageable FindTarget(Vector3 position)
    {
        if (order == Order.Rejoin) return null;
        if (order == Order.AttackTarget && orderedTarget != null && !orderedTarget.IsDead && orderedTarget.isAircraft)
        {
            // An ordered target is attacked at any range, as long as it is flying.
            AircraftController ordered = orderedTarget.GetComponent<AircraftController>();
            if (ordered == null || (!ordered.Crashed && !ordered.Grounded)) return orderedTarget;
        }

        Damageable best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < Damageable.All.Count; i++)
        {
            Damageable d = Damageable.All[i];
            if (d == null || d == self || d.IsDead || !d.isAircraft || d.team == self.team) continue;

            AircraftController other = d.GetComponent<AircraftController>();
            if (other != null && (other.Crashed || other.Grounded)) continue;

            float distance = (d.transform.position - position).magnitude;
            if (distance > (d == target ? disengageRange : engageRange)) continue;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = d;
            }
        }
        return best;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || aircraft.Crashed) return;

        Vector3 position = transform.position;
        Vector3 forward = transform.forward;
        Vector3 velocity = aircraft.WorldVelocity;

        // Pick (or drop) a target a couple of times per second.
        if (Time.time >= nextTargetScan)
        {
            nextTargetScan = Time.time + 0.5f;
            target = passive ? null : FindTarget(position);
            targetAircraft = target != null ? target.GetComponent<AircraftController>() : null;
        }
        if (target != null && (target.IsDead ||
            (targetAircraft != null && (targetAircraft.Crashed || targetAircraft.Grounded))))
        {
            target = null;
        }
        bool engaging = target != null;

        Vector3 toTarget = Vector3.zero;
        float targetDistance = float.MaxValue;
        Vector3 desired = forward;
        Vector3 aimVector = Vector3.zero;
        float targetSpeed = cruiseSpeed;

        bool leaderFlying = leader != null && !leader.Crashed && !leader.Grounded && leader.Speed > 130f;

        if (engaging)
        {
            toTarget = target.transform.position - position;
            targetDistance = toTarget.magnitude;
            // Aim ahead of the target by the bullet's time of flight.
            aimVector = toTarget + (target.velocity - velocity) * (targetDistance / muzzleVelocity);
            desired = targetDistance < 300f
                ? (forward + Vector3.up * 0.4f).normalized   // too close: pull away instead of ramming
                : aimVector.normalized;
            targetSpeed = cruiseSpeed + 40f;
        }
        else if (leaderFlying)
        {
            // Formation: steer for a point a little ahead of the slot, and match the leader's speed,
            // faster when behind the slot and slower when ahead of it.
            Vector3 slot = leader.transform.TransformPoint(formationOffset);
            Vector3 goal = slot + leader.WorldVelocity * 1.5f;
            desired = (goal - position).normalized;
            float behind = Vector3.Dot(slot - position, forward);
            targetSpeed = leader.Speed + Mathf.Clamp(behind * 0.15f, -30f, 50f);
        }
        else if (waypoints != null && waypoints.Length > 0)
        {
            Vector3 toWaypoint = waypoints[waypointIndex] - position;
            if (toWaypoint.magnitude < 1200f) waypointIndex = (waypointIndex + 1) % waypoints.Length;
            desired = toWaypoint.normalized;
        }

        // Too slow to manoeuvre: unload, nose slightly down, full power.
        bool slow = aircraft.Speed < minSpeed;
        if (slow)
        {
            Vector3 flat = new Vector3(forward.x, 0f, forward.z);
            desired = (flat.normalized - Vector3.up * 0.15f).normalized;
            targetSpeed = cruiseSpeed + 100f;
        }

        // Terrain avoidance beats everything: too low, or ground ahead -> level the turn and climb.
        RaycastHit hit;
        // (The sea has a collider too, so the downward ray covers flight over water.)
        bool tooLow = position.y < 150f ||
            (Physics.Raycast(position, Vector3.down, out hit, minHeightAboveGround, ~0, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(transform)
                && hit.collider.GetComponentInParent<Damageable>() == null); // another aircraft below is not the ground
        bool groundAhead =
            Physics.Raycast(position + forward * 20f, velocity.normalized, out hit, Mathf.Max(aircraft.Speed, 100f) * 8f,
                ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<Damageable>() == null;
        if (tooLow || groundAhead)
        {
            Vector3 flat = new Vector3(desired.x, 0f, desired.z);
            if (flat.sqrMagnitude < 0.01f) flat = new Vector3(forward.x, 0f, forward.z);
            desired = (flat.normalized + Vector3.up * (slow ? 0.25f : 0.7f)).normalized;
        }

        Fly(desired, targetSpeed);

        if (engaging && targetDistance < gunRange && Time.time >= nextShotTime &&
            Vector3.Angle(forward, aimVector) < 2.5f)
        {
            nextShotTime = Time.time + 1f / gunFireRate;
            Quaternion spread = Quaternion.Euler(
                UnityEngine.Random.Range(-gunSpread, gunSpread),
                UnityEngine.Random.Range(-gunSpread, gunSpread), 0f);
            Vector3 fireDirection = transform.rotation * spread * Vector3.forward;
            Bullet.Fire(position + forward * 10f, velocity + fireDirection * muzzleVelocity,
                gunDamage, transform, self.team);
            FlightAudio.Play(FlightAudio.Sound.Gun, position);
        }

        // Missile: needs the target held near the nose for a while, at medium range.
        bool missileEnvelope = engaging && missiles > 0 &&
            targetDistance > missileMinRange && targetDistance < missileMaxRange &&
            Vector3.Angle(forward, toTarget) < missileLockAngle;
        missileLockTimer = missileEnvelope ? missileLockTimer + dt : 0f;
        if (missileEnvelope && missileLockTimer >= missileLockTime && Time.time >= nextMissileTime)
        {
            missiles--;
            missileLockTimer = 0f;
            nextMissileTime = Time.time + missileCooldown;
            Missile missile = Missile.Launch(position + forward * 12f - transform.up * 1.5f,
                velocity, forward, target, transform, self.team);
            missile.damage = missileDamage;
            if (self.team == MissionManager.PlayerTeam) Radio.Say("TWO", "Fox two.");
        }

        // Flares while a missile is chasing us.
        // Decoys while a missile is chasing us: chaff against radar guidance, flares against heat seekers.
        if (flares > 0 && Time.time >= nextFlareTime)
        {
            bool radarThreat = Missile.AnyChasing(self, true);
            bool heatThreat = Missile.AnyChasing(self, false);
            if (radarThreat || heatThreat)
            {
                flares--;
                nextFlareTime = Time.time + flareInterval;
                bool chaff = radarThreat && (!heatThreat || UnityEngine.Random.value < 0.5f);
                Flare.Drop(position - forward * 8f, velocity - transform.up * 25f, self, chaff);
            }
        }
    }

    /// <summary>
    /// Turns "I want to go that way" into stick and throttle.
    /// Big changes of direction: roll until the target direction is straight above the canopy, then pull.
    /// Small corrections: keep the wings level and use pitch and rudder.
    /// </summary>
    void Fly(Vector3 desired, float targetSpeed)
    {
        Vector3 local = transform.InverseTransformDirection(desired);
        float offAngle = Vector3.Angle(Vector3.forward, local);

        // Current bank, in radians, positive with the right wing low.
        float bank = Mathf.Atan2(-transform.right.y, transform.up.y);
        // Roll rate to the right (a right roll is a negative rotation about z).
        float rollRateRight = -transform.InverseTransformDirection(body.angularVelocity).z;

        float pursuitRoll = Mathf.Atan2(local.x, local.y);   // roll needed to put the target above the canopy
        float levelRoll = -bank;                             // roll needed to level the wings
        float manoeuvre = Mathf.InverseLerp(3f, 12f, offAngle);
        float rollError = Mathf.Lerp(levelRoll, pursuitRoll, manoeuvre);
        float roll = Mathf.Clamp(rollError * 2.5f - rollRateRight * 0.4f, -1f, 1f);

        // Pull toward the target; never push hard (roll and pull instead).
        float pitchError = Mathf.Atan2(local.y, local.z);
        float pitch = Mathf.Clamp(pitchError * 3f, -0.3f, 1f) * maxPull;
        if (manoeuvre > 0.5f && Mathf.Abs(pursuitRoll) > 60f * Mathf.Deg2Rad) pitch *= 0.3f; // roll first
        if (pitch > 0f) pitch *= Mathf.Clamp01((maxAoA - aircraft.AngleOfAttack) / 4f);      // stay out of the stall

        float yaw = offAngle < 15f ? Mathf.Clamp(Mathf.Atan2(local.x, local.z) * 1.5f, -1f, 1f) : 0f;

        // Throttle toward the wanted speed; airbrake when well over it (formation keeping).
        float speedError = targetSpeed - aircraft.Speed;
        // SetControls takes a throttle *rate*, so work out the lever position wanted and move toward it.
        float wantedLever = Mathf.Clamp01(0.7f + speedError / 40f);
        float throttle = Mathf.Clamp((wantedLever - aircraft.Throttle) * 4f, -1f, 1f);
        controls.SetControls(pitch, roll, yaw, throttle, speedError < -25f);
    }
}
