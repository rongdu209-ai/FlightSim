using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Guided missile: heat seeking (air-to-air) or radar guided (SAM). It accelerates off the rail, then steers toward the
/// predicted intercept point within its G limit. It goes ballistic if the target
/// leaves its seeker cone, can be lured away by a flare (or chaff, if radar guided), and detonates on a near miss or a direct hit.
/// </summary>
public class Missile : MonoBehaviour
{
    /// <summary>Every missile currently in flight.</summary>
    public static readonly List<Missile> Active = new List<Missile>();

    public float acceleration = 300f;     // m/s^2 while the motor burns
    public float burnTime = 3f;
    public float maxG = 30f;
    public float seekerCone = 70f;        // degrees off the missile's nose
    public float proximityFuse = 20f;     // metres
    public float damage = 120f;
    public float lifetime = 20f;
    [Tooltip("Radar guided (SAM): fooled by chaff. Otherwise heat seeking: fooled by flares.")]
    public bool radarGuided;

    static Material bodyMaterial, trailMaterial;

    Damageable target;
    Transform decoy;      // a flare that has captured the seeker
    bool decoyed;
    Vector3 velocity;
    Transform owner;
    int team;
    float age;
    bool tracking = true;

    public static Missile Launch(Vector3 position, Vector3 initialVelocity, Vector3 forward,
        Damageable target, Transform owner, int team)
    {
        if (bodyMaterial == null) bodyMaterial = FlightMaterials.Create(new Color(0.9f, 0.9f, 0.9f), 0.4f);
        if (trailMaterial == null) trailMaterial = FlightMaterials.CreateUnlit(new Color(0.9f, 0.9f, 0.9f));

        GameObject go = new GameObject("Missile");
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(forward);

        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        DestroyImmediate(body.GetComponent<Collider>());
        body.transform.SetParent(go.transform, false);
        body.transform.localEulerAngles = new Vector3(90f, 0f, 0f);
        body.transform.localScale = new Vector3(0.25f, 1.5f, 0.25f);
        body.GetComponent<Renderer>().sharedMaterial = bodyMaterial;

        TrailRenderer trail = go.AddComponent<TrailRenderer>();
        trail.time = 2f;
        trail.startWidth = 1.2f;
        trail.endWidth = 0f;
        trail.sharedMaterial = trailMaterial;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        Missile missile = go.AddComponent<Missile>();
        missile.target = target;
        missile.owner = owner;
        missile.team = team;
        // Start with the launcher's speed, but pointing where the launcher points.
        missile.velocity = forward.normalized * Mathf.Max(initialVelocity.magnitude, 50f);

        FlightAudio.Play(FlightAudio.Sound.MissileLaunch, position);
        return missile;
    }

    void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
    }

    void OnDisable()
    {
        Active.Remove(this);
    }

    /// <summary>True while this missile is guiding on <paramref name="d"/> (and has not been decoyed).</summary>
    public bool IsChasing(Damageable d)
    {
        return tracking && !decoyed && d != null && target == d;
    }

    /// <summary>True if a missile of the given kind is guiding on <paramref name="who"/>.</summary>
    public static bool AnyChasing(Damageable who, bool radar)
    {
        if (who == null) return false;
        for (int i = 0; i < Active.Count; i++)
        {
            Missile m = Active[i];
            if (m != null && m.radarGuided == radar && m.IsChasing(who)) return true;
        }
        return false;
    }

    /// <summary>The seeker switches to a flare. Once fooled it never reacquires the aircraft.</summary>
    public void Decoy(Transform flare)
    {
        decoyed = true;
        decoy = flare;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        age += dt;
        if (age > lifetime)
        {
            Detonate(null);
            return;
        }

        float speed = velocity.magnitude;
        if (age < burnTime) speed += acceleration * dt;
        else speed = Mathf.Max(speed - 20f * dt, 150f); // coasting: bleeding energy
        Vector3 direction = velocity.normalized;

        // What the seeker is looking at: the flare if decoyed, otherwise the target.
        bool hasAimPoint = false;
        Vector3 aimPosition = Vector3.zero, aimVelocity = Vector3.zero;
        if (tracking)
        {
            if (decoyed)
            {
                if (decoy != null)
                {
                    hasAimPoint = true;
                    aimPosition = decoy.position;
                }
                else
                {
                    tracking = false; // the flare burnt out: nothing left to follow
                }
            }
            else if (target != null && !target.IsDead)
            {
                hasAimPoint = true;
                aimPosition = target.transform.position;
                aimVelocity = target.velocity;
            }
        }

        if (hasAimPoint)
        {
            Vector3 toAim = aimPosition - transform.position;
            float distance = toAim.magnitude;

            // Swept by the closing speed, so a fast missile cannot step over the target between two frames.
            if (distance < proximityFuse + (velocity - aimVelocity).magnitude * dt)
            {
                Detonate(decoyed ? null : target);
                return;
            }

            if (Vector3.Angle(direction, toAim) > seekerCone)
            {
                tracking = false; // lost it
            }
            else
            {
                // Aim at where the target will be when we get there.
                float timeToGo = distance / Mathf.Max(speed, 100f);
                Vector3 aim = (toAim + aimVelocity * timeToGo).normalized;
                float maxTurn = maxG * 9.81f / Mathf.Max(speed, 100f); // rad/s
                direction = Vector3.RotateTowards(direction, aim, maxTurn * dt, 0f);
            }
        }

        velocity = direction * speed;
        Vector3 step = velocity * dt;

        RaycastHit hit;
        if (Physics.Raycast(transform.position, direction, out hit, step.magnitude, ~0, QueryTriggerInteraction.Ignore))
        {
            bool ownShip = owner != null && hit.transform.IsChildOf(owner);
            if (!ownShip)
            {
                transform.position = hit.point;
                Detonate(hit.collider.GetComponentInParent<Damageable>());
                return;
            }
        }

        transform.position += step;
        transform.rotation = Quaternion.LookRotation(direction);
    }

    void Detonate(Damageable victim)
    {
        if (victim != null && victim.team != team)
        {
            if (CombatStats.IsPlayer(owner)) CombatStats.MissileHits++;
            victim.ApplyDamage(damage);
        }
        Explosion.Spawn(transform.position, 15f);
        Destroy(gameObject);
    }
}
