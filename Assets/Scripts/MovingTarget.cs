using UnityEngine;

/// <summary>
/// Drives a target back and forth between two points at a steady speed:
/// vehicles follow the terrain, ships stay at a fixed height.
/// </summary>
public class MovingTarget : MonoBehaviour
{
    public Vector3 pointA;
    public Vector3 pointB;
    public float speed = 15f;             // m/s
    [Tooltip("How far along the route this one starts (metres). Spaces out a convoy.")]
    public float startOffset;
    [Tooltip("On: height comes from the terrain. Off: stays at pointA's height (ships).")]
    public bool followTerrain = true;

    Damageable damageable;
    float travelled;

    void Start()
    {
        damageable = GetComponent<Damageable>();
        travelled = startOffset;
        Place();
    }

    void Update()
    {
        travelled += speed * Time.deltaTime;
        Place();
    }

    void Place()
    {
        Vector3 route = pointB - pointA;
        route.y = 0f;
        float length = route.magnitude;
        if (length < 1f) return;
        Vector3 direction = route / length;

        // Out along the route, then back again.
        float along = Mathf.PingPong(travelled, length);
        bool outbound = Mathf.Repeat(travelled, length * 2f) < length;
        Vector3 heading = outbound ? direction : -direction;

        Vector3 position = pointA + direction * along;
        position.y = followTerrain
            ? Mathf.Max(TerrainBuilder.SurfaceHeightAt(position.x, position.z), 0f)
            : pointA.y;

        transform.SetPositionAndRotation(position, Quaternion.LookRotation(heading));
        if (damageable != null) damageable.velocity = heading * speed;
    }
}
