using UnityEngine;

/// <summary>
/// Decoy: a flare (against heat-seeking missiles) or a chaff cloud (against radar-guided ones).
/// When dropped, every missile of the matching kind that is chasing the aircraft
/// that dropped it has a chance of switching to the decoy instead.
/// </summary>
public class Flare : MonoBehaviour
{
    /// <summary>Chance that one flare fools one missile.</summary>
    public const float DecoyChance = 0.3f;

    static Material material, chaffMaterial;

    Vector3 velocity;
    float life = 4f;
    float growth;

    public static void Drop(Vector3 position, Vector3 velocity, Damageable owner, bool chaff)
    {
        if (material == null) material = FlightMaterials.CreateUnlit(new Color(1f, 0.95f, 0.7f));
        if (chaffMaterial == null) chaffMaterial = FlightMaterials.CreateUnlit(new Color(0.75f, 0.78f, 0.8f));

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = chaff ? "Chaff" : "Flare";
        DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = chaff ? chaffMaterial : material;
        go.transform.position = position;
        go.transform.localScale = Vector3.one * 2f;
        Flare decoy = go.AddComponent<Flare>();
        decoy.velocity = velocity;
        decoy.growth = chaff ? 4f : 0f; // a chaff cloud blooms; a flare stays a point

        for (int i = Missile.Active.Count - 1; i >= 0; i--)
        {
            Missile missile = Missile.Active[i];
            if (missile != null && missile.radarGuided == chaff && missile.IsChasing(owner)
                && UnityEngine.Random.value < DecoyChance)
                missile.Decoy(go.transform);
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        velocity += Physics.gravity * (0.5f * dt);     // falls slowly
        velocity *= Mathf.Clamp01(1f - 0.8f * dt);     // and slows down quickly
        transform.position += velocity * dt;
        if (growth > 0f) transform.localScale += Vector3.one * (growth * dt);

        life -= dt;
        if (life <= 0f) Destroy(gameObject);
    }
}
