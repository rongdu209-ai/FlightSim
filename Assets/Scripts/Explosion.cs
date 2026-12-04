using UnityEngine;

/// <summary>A fireball that swells and then shrinks away. Purely visual.</summary>
public class Explosion : MonoBehaviour
{
    const float Duration = 1.2f;
    static Material material;

    float age;
    float maxSize;

    public static void Spawn(Vector3 position, float size)
    {
        if (material == null) material = FlightMaterials.CreateUnlit(new Color(1f, 0.55f, 0.1f));

        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "Explosion";
        // Spawn can be reached from a collision callback (a crash), where DestroyImmediate is not allowed.
        Collider collider = go.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        go.GetComponent<Renderer>().sharedMaterial = material;
        go.transform.position = position;
        go.transform.localScale = Vector3.one * (size * 0.1f);
        go.AddComponent<Explosion>().maxSize = size;
        FlightAudio.Play(FlightAudio.Sound.Explosion, position);
    }

    void Update()
    {
        age += Time.deltaTime;
        float k = age / Duration;
        if (k >= 1f)
        {
            Destroy(gameObject);
            return;
        }
        float scale = k < 0.25f ? Mathf.Lerp(0.1f, 1f, k / 0.25f) : Mathf.Lerp(1f, 0f, (k - 0.25f) / 0.75f);
        transform.localScale = Vector3.one * (maxSize * scale);
    }
}
