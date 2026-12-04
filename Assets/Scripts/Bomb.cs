using UnityEngine;

/// <summary>
/// Unguided air-to-ground ordnance: free-fall bombs and rockets. Both fly a pure ballistic path
/// (a rocket simply starts much faster), so the HUD can predict exactly where they will land.
/// On impact everything of another team inside the blast radius takes damage.
/// </summary>
public class Bomb : MonoBehaviour
{
    static Material material;

    Vector3 velocity;
    float blastRadius;
    float damage;
    Transform owner;
    int team;
    float life = 40f;

    public static void Drop(Vector3 position, Vector3 velocity, float blastRadius, float damage,
        Transform owner, int team, bool rocket)
    {
        if (material == null) material = FlightMaterials.Create(new Color(0.25f, 0.28f, 0.25f), 0.3f);

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = rocket ? "Rocket" : "Bomb";
        DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = material;
        go.transform.position = position;
        go.transform.localScale = rocket ? new Vector3(0.2f, 1.2f, 0.2f) : new Vector3(0.5f, 1.3f, 0.5f);

        Bomb bomb = go.AddComponent<Bomb>();
        bomb.velocity = velocity;
        bomb.blastRadius = blastRadius;
        bomb.damage = damage;
        bomb.owner = owner;
        bomb.team = team;
        bomb.Align();

        if (rocket) FlightAudio.Play(FlightAudio.Sound.MissileLaunch, position);
    }

    /// <summary>
    /// Where ordnance released now, at this position and velocity, would hit. Uses the same
    /// stepping as the real thing. False if it would not hit anything within 30 seconds.
    /// </summary>
    public static bool PredictImpact(Vector3 position, Vector3 velocity, Transform owner, out Vector3 impact)
    {
        const float step = 0.15f;
        Vector3 gravity = Physics.gravity;
        for (int i = 0; i < 200; i++)
        {
            Vector3 next = position + velocity * step + gravity * (0.5f * step * step);
            Vector3 delta = next - position;
            float distance = delta.magnitude;
            RaycastHit hit;
            if (distance > 0.0001f &&
                Physics.Raycast(position, delta / distance, out hit, distance, ~0, QueryTriggerInteraction.Ignore) &&
                !(owner != null && hit.transform.IsChildOf(owner)))
            {
                impact = hit.point;
                return true;
            }
            position = next;
            velocity += gravity * step;
        }
        impact = position;
        return false;
    }

    // A capsule's long axis is y: point it along the direction of travel.
    void Align()
    {
        if (velocity.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(velocity) * Quaternion.Euler(90f, 0f, 0f);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 delta = velocity * dt + Physics.gravity * (0.5f * dt * dt);
        float distance = delta.magnitude;

        RaycastHit hit;
        if (distance > 0.0001f &&
            Physics.Raycast(transform.position, delta / distance, out hit, distance, ~0, QueryTriggerInteraction.Ignore) &&
            !(owner != null && hit.transform.IsChildOf(owner)))
        {
            Explode(hit.point);
            return;
        }

        transform.position += delta;
        velocity += Physics.gravity * dt;
        Align();

        life -= dt;
        if (life <= 0f) Destroy(gameObject);
    }

    void Explode(Vector3 point)
    {
        // Full damage inside 40% of the radius, fading to nothing at the edge.
        float inner = blastRadius * 0.4f;
        for (int i = Damageable.All.Count - 1; i >= 0; i--)
        {
            Damageable d = Damageable.All[i];
            if (d == null || d.IsDead || d.team == team) continue;
            // Measure to the nearest collider surface, not the pivot: a hit on the bow of a long ship still counts.
            float distance = (d.transform.position - point).magnitude;
            Collider[] colliders = d.GetComponentsInChildren<Collider>();
            for (int c = 0; c < colliders.Length; c++)
            {
                Collider col = colliders[c];
                if (!col.enabled || col is MeshCollider) continue; // ClosestPoint needs a primitive collider
                distance = Mathf.Min(distance, (col.ClosestPoint(point) - point).magnitude);
            }
            if (distance >= blastRadius) continue;
            d.ApplyDamage(damage * Mathf.Clamp01(1f - (distance - inner) / (blastRadius - inner)));
        }
        Explosion.Spawn(point, blastRadius * 1.2f);
        Destroy(gameObject);
    }
}
