using UnityEngine;

/// <summary>
/// Camera rig. The view key (V) cycles three views:
///  - Chase:   third person, trailing behind the aircraft;
///  - Cockpit: the pilot's eye, locked to the aircraft's attitude;
///  - Flyby:   a fixed point ahead of the aircraft that watches it pass.
/// Holding the look button (right mouse) turns the head / orbits the chase camera; releasing it re-centres.
/// In the cockpit, the padlock key (P) keeps the eyes on the selected target.
/// </summary>
public class ChaseCamera : MonoBehaviour
{
    public enum Mode { Chase, Cockpit, Flyby }

    public Transform target;
    [Tooltip("Supplies the selected target for the padlock view.")]
    public WeaponSystem weapons;
    public Mode mode = Mode.Chase;

    [Header("Chase view")]
    public float distance = 14f;
    public float height = 4f;
    public float lookAhead = 12f;
    public float positionSmoothTime = 0.15f;
    public float rotationSpeed = 6f;

    [Header("Cockpit view")]
    [Tooltip("Pilot's eye position in the aircraft's local space.")]
    public Vector3 cockpitOffset = new Vector3(0f, 0.8f, 0.9f);

    [Header("Flyby view")]
    public float flybyFieldOfView = 25f;

    /// <summary>True in the cockpit view.</summary>
    public bool IsCockpit { get { return mode == Mode.Cockpit; } }
    /// <summary>True while the pilot's head is turned away from the nose (mouse look or padlock).</summary>
    public bool LookingAway { get { return Padlock || Mathf.Abs(lookYaw) > 6f || Mathf.Abs(lookPitch) > 6f; } }
    public bool Padlock { get; private set; }

    Camera cam;
    AircraftInput input;
    AircraftController aircraft;
    Vector3 velocity;
    float defaultFieldOfView = 60f;
    float lookYaw, lookPitch;     // degrees; yaw + = right, pitch + = up
    Vector3 flybyPoint;

    void Awake()
    {
        cam = GetComponent<Camera>();
        if (cam != null) defaultFieldOfView = cam.fieldOfView;
    }

    void Start()
    {
        if (target == null) return;
        SnapToChase();
    }

    void LateUpdate()
    {
        if (target == null) return;
        if (input == null) input = target.GetComponent<AircraftInput>();
        if (aircraft == null)
        {
            aircraft = target.GetComponent<AircraftController>();
            if (aircraft != null) aircraft.Respawned += OnRespawned;
        }

        float dt = Time.deltaTime;
        if (dt <= 0f) return; // paused (mission menu): hold the camera still

        if (input != null)
        {
            if (input.ToggleViewPressed)
            {
                mode = (Mode)(((int)mode + 1) % 3);
                Padlock = false;
                lookYaw = lookPitch = 0f;
                if (mode == Mode.Chase) SnapToChase();
                if (mode == Mode.Flyby) PlaceFlyby();
                if (cam != null) cam.fieldOfView = mode == Mode.Flyby ? flybyFieldOfView : defaultFieldOfView;
            }
            if (input.PadlockPressed && mode == Mode.Cockpit) Padlock = !Padlock;

            if (input.LookHeld)
            {
                lookYaw = Mathf.Clamp(lookYaw + input.LookDelta.x, -150f, 150f);
                lookPitch = Mathf.Clamp(lookPitch + input.LookDelta.y, -60f, 80f);
            }
            else
            {
                lookYaw = Mathf.MoveTowards(lookYaw, 0f, 300f * dt);
                lookPitch = Mathf.MoveTowards(lookPitch, 0f, 300f * dt);
            }
        }

        switch (mode)
        {
            case Mode.Cockpit: UpdateCockpit(); break;
            case Mode.Flyby: UpdateFlyby(); break;
            default: UpdateChase(dt); break;
        }
    }

    void UpdateCockpit()
    {
        Vector3 eye = target.TransformPoint(cockpitOffset);
        Quaternion rotation;

        Damageable padlockTarget = Padlock && weapons != null ? weapons.Target : null;
        if (padlockTarget != null && (padlockTarget.transform.position - eye).sqrMagnitude > 1f)
        {
            // Eyes on the target, head upright relative to the cockpit.
            rotation = Quaternion.LookRotation(padlockTarget.transform.position - eye, target.up);
        }
        else
        {
            Padlock = false; // nothing to look at
            rotation = target.rotation * Quaternion.Euler(-lookPitch, lookYaw, 0f);
        }
        transform.SetPositionAndRotation(eye, rotation);
    }

    void OnDestroy()
    {
        if (aircraft != null) aircraft.Respawned -= OnRespawned;
    }

    // The aircraft teleported back to the runway: follow at once instead of gliding across the map.
    void OnRespawned()
    {
        lookYaw = lookPitch = 0f;
        Padlock = false;
        if (mode == Mode.Flyby) PlaceFlyby();
        else if (mode == Mode.Chase) SnapToChase();
    }

    void UpdateChase(float dt)
    {
        transform.position = Vector3.SmoothDamp(transform.position, DesiredChasePosition(), ref velocity, positionSmoothTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, DesiredChaseRotation(), rotationSpeed * dt);
    }

    void UpdateFlyby()
    {
        Vector3 toAircraft = target.position - flybyPoint;
        Vector3 travel = TravelDirection();
        // Move on once the aircraft has gone well past, or has turned away and left.
        if (Vector3.Dot(toAircraft, travel) > 400f || toAircraft.magnitude > 1500f)
        {
            PlaceFlyby();
            toAircraft = target.position - flybyPoint;
        }
        transform.position = flybyPoint;
        if (toAircraft.sqrMagnitude > 1f) transform.rotation = Quaternion.LookRotation(toAircraft, Vector3.up);
    }

    Vector3 TravelDirection()
    {
        if (aircraft != null && aircraft.Speed > 5f) return aircraft.WorldVelocity.normalized;
        return target.forward;
    }

    /// <summary>Picks a spot ahead of the aircraft and a little to the side, never below the ground.</summary>
    void PlaceFlyby()
    {
        float speed = aircraft != null ? aircraft.Speed : 0f;
        float lead = Mathf.Clamp(speed * 2.5f, 120f, 700f);
        Vector3 point = target.position + TravelDirection() * lead + target.right * 45f - Vector3.up * 8f;
        float ground = Mathf.Max(TerrainBuilder.SurfaceHeightAt(point.x, point.z), 0f);
        point.y = Mathf.Max(point.y, ground + 4f);
        flybyPoint = point;
    }

    void SnapToChase()
    {
        velocity = Vector3.zero;
        transform.position = DesiredChasePosition();
        transform.rotation = DesiredChaseRotation();
    }

    Vector3 DesiredChasePosition()
    {
        // Mouse look swings the camera around the aircraft (yaw) and raises or lowers it (pitch).
        Vector3 back = Quaternion.AngleAxis(lookYaw, Vector3.up) * (-target.forward * distance);
        return target.position + back + Vector3.up * Mathf.Max(height - lookPitch * 0.25f, 1f);
    }

    Quaternion DesiredChaseRotation()
    {
        // Looking around: watch the aircraft itself rather than the point ahead of it.
        bool looking = Mathf.Abs(lookYaw) > 1f || Mathf.Abs(lookPitch) > 1f;
        Vector3 lookPoint = target.position + (looking ? Vector3.zero : target.forward * lookAhead);
        Vector3 dir = lookPoint - transform.position;
        if (dir.sqrMagnitude < 0.001f) return transform.rotation;
        return Quaternion.LookRotation(dir, Vector3.up);
    }
}
