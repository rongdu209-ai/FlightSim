using UnityEngine;

/// <summary>
/// Attach this to one empty GameObject in an otherwise empty scene and press Play.
/// It builds the island, the runway, the sea, the player's jet, the camera rig, the HUD
/// and the mission menu at runtime. Hostile forces are spawned when a mission is started.
/// The jet starts parked at the north end of the runway, facing south toward the sea.
/// </summary>
public class FlightGameBootstrap : MonoBehaviour
{
    [Header("World")]
    public float islandSize = 16000f;
    public float islandHeight = 1100f;
    [Range(65, 513)] public int terrainResolution = 257;
    public int seed = 12345;

    [Header("Runway")]
    public float runwayElevation = 30f;
    public float runwayLength = 2500f;
    public float runwayWidth = 50f;

    void Awake()
    {
        // Runway near the south coast, running north-south.
        Vector3 runwayCenter = new Vector3(0f, runwayElevation, -islandSize * 0.3f);

        TerrainBuilder.BuildIsland(islandSize, islandHeight, terrainResolution, seed, runwayCenter, runwayLength);
        TerrainBuilder.BuildRunway(runwayCenter, runwayLength, runwayWidth);
        SceneryBuilder.Build(islandSize, runwayCenter, runwayLength, seed);
        TerrainBuilder.BuildSea(islandSize * 6f);

        // Parked at the north end, facing south: the take-off run heads out over the sea.
        Vector3 start = new Vector3(
            runwayCenter.x,
            runwayElevation + TerrainBuilder.RunwaySurfaceOffset + AircraftFactory.WheelBottom + 0.05f,
            runwayCenter.z + runwayLength * 0.5f - 80f);
        AircraftController aircraft = BuildPlayer(start, Quaternion.Euler(0f, 180f, 0f));

        Camera cam = Camera.main;
        if (cam == null)
        {
            GameObject camObject = new GameObject("Main Camera");
            camObject.tag = "MainCamera";
            cam = camObject.AddComponent<Camera>();
            camObject.AddComponent<AudioListener>();
        }
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = islandSize * 1.5f;
        ChaseCamera chase = cam.GetComponent<ChaseCamera>();
        if (chase == null) chase = cam.gameObject.AddComponent<ChaseCamera>();
        chase.target = aircraft.transform;
        chase.weapons = aircraft.GetComponent<WeaponSystem>();
        chase.distance = 26f;
        chase.height = 6f;
        chase.lookAhead = 25f;
        chase.cockpitOffset = new Vector3(0f, 0.95f, 2.9f); // inside the canopy, looking over the nose

        // Sound lives on the camera, next to the AudioListener.
        FlightAudio flightAudio = cam.GetComponent<FlightAudio>();
        if (flightAudio == null) flightAudio = cam.gameObject.AddComponent<FlightAudio>();
        flightAudio.aircraft = aircraft;
        flightAudio.weapons = aircraft.GetComponent<WeaponSystem>();

        MissionManager mission = gameObject.AddComponent<MissionManager>();
        mission.player = aircraft;
        mission.islandSize = islandSize;
        mission.runwayCenter = runwayCenter;
        mission.runwayLength = runwayLength;
        mission.seed = seed;

        // Mission and difficulty are chosen in a menu that opens at start-up (Esc reopens it).
        EnvironmentController environment = gameObject.AddComponent<EnvironmentController>();
        environment.cam = cam;
        environment.islandSize = islandSize;

        MissionMenu menu = gameObject.AddComponent<MissionMenu>();
        menu.mission = mission;
        menu.environment = environment;

        FlightHUD hud = gameObject.AddComponent<FlightHUD>();
        hud.aircraft = aircraft;
        hud.view = chase;
        hud.weapons = aircraft.GetComponent<WeaponSystem>();
        hud.mission = mission;
        hud.service = aircraft.GetComponent<GroundService>();

        if (GameObject.Find("Directional Light") == null)
        {
            GameObject lightObject = new GameObject("Directional Light");
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            lightObject.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
        }

        // Sun, sky and fog. Done last so the directional light above exists. Default: clear day.
        environment.Apply(0, 0);
    }

    static AircraftController BuildPlayer(Vector3 position, Quaternion rotation)
    {
        GameObject root = new GameObject("Player Aircraft");
        root.transform.SetPositionAndRotation(position, rotation);

        AircraftFactory.BuildVisual(root, new Color(0.62f, 0.66f, 0.7f), new Color(0.2f, 0.3f, 0.45f));
        AircraftFactory.AddAirframeColliders(root);
        GameObject[] gear = AircraftFactory.AddLandingGear(root);

        Rigidbody rb = root.AddComponent<Rigidbody>();
        rb.centerOfMass = new Vector3(0f, -0.1f, 0f);

        root.AddComponent<AircraftInput>();
        AircraftController aircraft = root.AddComponent<AircraftController>();
        aircraft.gearObjects = gear;
        aircraft.afterburnerFlame = AircraftFactory.AddAfterburnerFlame(root);
        aircraft.damageSmoke = AircraftFactory.AddSmokeTrail(root);

        Damageable damageable = root.AddComponent<Damageable>();
        damageable.Init(0, 100f, "PLAYER", true);
        damageable.destroyOnDeath = false; // the player respawns instead

        root.AddComponent<WeaponSystem>();
        root.AddComponent<GroundService>();
        return aircraft;
    }
}
