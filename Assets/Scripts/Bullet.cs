using UnityEngine;

/// <summary>
/// A gun round shown as a tracer. It has no collider: every frame it ray-casts along
/// the distance it is about to travel, so fast rounds cannot tunnel through targets.
/// </summary>
public class Bullet : MonoBehaviour
{
    static Material material;

    Vector3 velocity;
    float damage;
    float life = 2.5f;
    Transform owner;
    int team;

    public static void Fire(Vector3 position, Vector3 velocity, float damage, Transform owner, int team)
    {
        if (material == null) material = FlightMaterials.CreateUnlit(new Color(1f, 0.9f, 0.4f));

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "Bullet";
        DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = material;
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(velocity);
        go.transform.localScale = new Vector3(0.2f, 0.2f, 8f);

        Bullet bullet = go.AddComponent<Bullet>();
        bullet.velocity = velocity;
        bullet.damage = damage;
        bullet.owner = owner;
        bullet.team = team;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        Vector3 step = velocity * dt;
        float distance = step.magnitude;

        RaycastHit hit;
        if (distance > 0.0001f &&
            Physics.Raycast(transform.position, step / distance, out hit, distance, ~0, QueryTriggerInteraction.Ignore))
        {
            bool ownShip = owner != null && hit.transform.IsChildOf(owner);
            if (!ownShip)
            {
                Damageable target = hit.collider.GetComponentInParent<Damageable>();
                if (target != null && target.team != team)
                {
                    if (CombatStats.IsPlayer(owner)) CombatStats.GunHits++;
                    target.ApplyDamage(damage);
                }
                Destroy(gameObject);
                return;
            }
        }

        transform.position += step;
        velocity += Physics.gravity * dt;
        if (velocity.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(velocity);

        life -= dt;
        if (life <= 0f) Destroy(gameObject);
    }
}
