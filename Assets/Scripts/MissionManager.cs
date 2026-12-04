using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Holds the list of missions, spawns the hostile forces for the chosen one and tracks progress:
/// destroy every objective, then return to base and land.
/// </summary>
public class MissionManager : MonoBehaviour
{
    public enum State { NotStarted, InProgress, ReturnToBase, Success }

    public struct MissionDefinition
    {
        public string name;
        public string description;
        public int fighters;
        public int groundTargets;
        public int samSites;
        public int vehicles;
        public int ships;

        public MissionDefinition(string name, string description,
            int fighters, int groundTargets, int samSites, int vehicles, int ships)
        {
            this.name = name;
            this.description = description;
            this.fighters = fighters;
            this.groundTargets = groundTargets;
            this.samSites = samSites;
            this.vehicles = vehicles;
            this.ships = ships;
        }
    }

    public static readonly MissionDefinition[] Missions =
    {
        new MissionDefinition("FREE FLIGHT", "No hostiles. Practise take-off, landing and handling.", 0, 0, 0, 0, 0),
        new MissionDefinition("AIR PATROL", "Two hostile fighters are patrolling the north of the island. Shoot them down.", 2, 0, 0, 0, 0),
        new MissionDefinition("STRIKE", "Destroy three ground sites, a convoy of three trucks and the two SAM sites defending them.", 0, 3, 2, 3, 0),
        new MissionDefinition("FULL ASSAULT", "Three fighters, three ground sites, two SAM sites, a convoy and a ship off the east coast.", 3, 3, 2, 3, 1),
    };

    public static readonly string[] DifficultyNames = { "EASY", "NORMAL", "HARD" };

    public const int PlayerTeam = 0;
    public const int EnemyTeam = 1;

    public AircraftController player;
    public float islandSize = 16000f;
    public Vector3 runwayCenter;
    public float runwayLength = 2500f;
    public int seed = 12345;

    public State CurrentState { get; private set; }
    public string MissionName { get; private set; }
    public int AircraftTotal { get; private set; }
    public int AircraftAlive { get; private set; }
    public int GroundTotal { get; private set; }
    public int GroundAlive { get; private set; }
    public bool HasObjectives { get { return AircraftTotal + GroundTotal > 0; } }
    /// <summary>Lines of the mission debrief; set when the mission succeeds, null before that.</summary>
    public string[] Debrief { get; private set; }

    GameObject wingman, tanker;
    int missionIndex, difficultyIndex;
    float startTime;

    /// <summary>Removes whatever the previous mission left behind and starts the chosen one.</summary>
    /// <param name="difficulty">0 = easy, 1 = normal, 2 = hard.</param>
    /// <param name="withWingman">Adds a friendly AI aircraft.</param>
    public void Begin(int missionIndex, int difficulty, bool withWingman)
    {
        ClearHostiles();

        MissionDefinition mission = Missions[Mathf.Clamp(missionIndex, 0, Missions.Length - 1)];
        float skill = Mathf.Clamp(difficulty, 0, 2) * 0.5f;

        missionIndex = Mathf.Clamp(missionIndex, 0, Missions.Length - 1);
        this.missionIndex = missionIndex;
        difficultyIndex = Mathf.Clamp(difficulty, 0, 2);
        startTime = Time.time;
        Debrief = null;

        MissionName = mission.name;
        AircraftTotal = AircraftAlive = 0;
        GroundTotal = GroundAlive = 0;
        CurrentState = State.InProgress;
        airborneSinceRtb = false;

        if (player != null) player.Respawn();
        CombatStats.Reset(player != null ? player.transform : null);

        if (withWingman) SpawnWingman();
        SpawnTanker();
        SpawnEnemyAircraft(mission.fighters, skill);
        SpawnGroundTargets(mission.groundTargets, mission.samSites, skill);
        SpawnConvoy(mission.vehicles);
        SpawnShips(mission.ships);
    }

    /// <summary>Adds a hostile ground or sea target to the objectives.</summary>
    Damageable RegisterGroundTarget(GameObject root, float health, string displayName, float explosionSize)
    {
        Damageable damageable = root.AddComponent<Damageable>();
        damageable.Init(EnemyTeam, health, displayName, false);
        damageable.explosionSize = explosionSize;
        damageable.Died += OnTargetDied;
        GroundTotal++;
        GroundAlive++;
        return damageable;
    }

    /// <summary>Trucks driving back and forth along a stretch of dry land.</summary>
    void SpawnConvoy(int count)
    {
        if (count <= 0) return;
        System.Random rng = new System.Random(seed + 2);
        Material paint = FlightMaterials.Create(new Color(0.32f, 0.36f, 0.24f), 0.2f);

        // Find a 1.8 km route that stays on land the whole way.
        Vector3 from = Vector3.zero, to = Vector3.zero;
        bool found = false;
        for (int attempt = 0; attempt < 2000 && !found; attempt++)
        {
            float x = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.6f;
            float z = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.6f;
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            if (new Vector2(x - runwayCenter.x, z - runwayCenter.z).magnitude < 3500f) continue;

            from = new Vector3(x, 0f, z);
            to = from + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * 1800f;
            found = true;
            for (int k = 0; k <= 12 && found; k++)
            {
                Vector3 p = Vector3.Lerp(from, to, k / 12f);
                float h = TerrainBuilder.HeightAt(p.x, p.z);
                if (h < 10f || h > 300f) found = false;
            }
        }
        if (!found) return;

        for (int i = 0; i < count; i++)
        {
            GameObject root = new GameObject("Truck " + (i + 1));
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube); // keeps its BoxCollider
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 1.6f, 0f);
            body.transform.localScale = new Vector3(3.2f, 3.2f, 8f);
            body.GetComponent<Renderer>().sharedMaterial = paint;

            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            RegisterGroundTarget(root, 30f, "TRUCK", 25f);

            MovingTarget mover = root.AddComponent<MovingTarget>();
            mover.pointA = from;
            mover.pointB = to;
            mover.speed = 15f;
            mover.startOffset = i * 45f;
            mover.followTerrain = true;
        }
    }

    /// <summary>Ships steaming north and south off the east coast.</summary>
    void SpawnShips(int count)
    {
        Material hullPaint = FlightMaterials.Create(new Color(0.4f, 0.42f, 0.45f), 0.3f);
        for (int i = 0; i < count; i++)
        {
            GameObject root = new GameObject("Ship " + (i + 1));
            GameObject hull = GameObject.CreatePrimitive(PrimitiveType.Cube); // keeps its BoxCollider
            hull.transform.SetParent(root.transform, false);
            hull.transform.localPosition = new Vector3(0f, 3f, 0f);
            hull.transform.localScale = new Vector3(14f, 10f, 90f);
            hull.GetComponent<Renderer>().sharedMaterial = hullPaint;

            GameObject bridge = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(bridge.GetComponent<Collider>());
            bridge.transform.SetParent(root.transform, false);
            bridge.transform.localPosition = new Vector3(0f, 14f, -10f);
            bridge.transform.localScale = new Vector3(10f, 12f, 22f);
            bridge.GetComponent<Renderer>().sharedMaterial = hullPaint;

            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            RegisterGroundTarget(root, 250f, "SHIP", 80f);

            // Well outside the island (its radius is half its size), each ship on its own lane.
            float x = islandSize * (0.56f + 0.04f * i);
            MovingTarget mover = root.AddComponent<MovingTarget>();
            mover.pointA = new Vector3(x, 0f, -islandSize * 0.2f);
            mover.pointB = new Vector3(x, 0f, islandSize * 0.2f);
            mover.speed = 12f;
            mover.followTerrain = false;
        }
    }

    static string Clock(float seconds)
    {
        int total = Mathf.Max(0, Mathf.RoundToInt(seconds));
        return (total / 60) + ":" + (total % 60).ToString("00");
    }

    static string Ratio(int hits, int shots)
    {
        string text = hits + " / " + shots;
        if (shots > 0) text += "  (" + Mathf.RoundToInt(100f * hits / shots) + "%)";
        return text;
    }

    /// <summary>Works out the debrief, and keeps the best time per mission and difficulty.</summary>
    void BuildDebrief()
    {
        float elapsed = Time.time - startTime;

        string key = "FlightSim.BestTime." + missionIndex + "." + difficultyIndex;
        float best = PlayerPrefs.GetFloat(key, 0f);
        bool newBest = best <= 0f || elapsed < best;
        if (newBest)
        {
            PlayerPrefs.SetFloat(key, elapsed);
            PlayerPrefs.Save();
        }

        float sink = player != null ? player.LastTouchdownSink : 0f;
        string landing = sink < 1.5f ? "SMOOTH" : sink < 3f ? "GOOD" : "HARD";

        // Rating: lose points for aircraft lost, damage taken and a hard landing.
        float score = 100f - 25f * CombatStats.AircraftLost - 0.2f * CombatStats.DamageTaken - (sink >= 3f ? 10f : 0f);
        string rating = score >= 90f ? "S" : score >= 70f ? "A" : score >= 50f ? "B" : "C";

        Debrief = new[]
        {
            MissionName + "  -  " + DifficultyNames[difficultyIndex],
            "TIME            " + Clock(elapsed) + (newBest ? "   NEW BEST" : "   BEST " + Clock(best)),
            "TARGETS         " + (AircraftTotal + GroundTotal) + " DESTROYED",
            "GUN HITS        " + Ratio(CombatStats.GunHits, CombatStats.GunShots),
            "MISSILE HITS    " + Ratio(CombatStats.MissileHits, CombatStats.MissilesFired),
            "BOMBS / ROCKETS " + CombatStats.BombsDropped + " / " + CombatStats.RocketsFired,
            "AIRCRAFT LOST   " + CombatStats.AircraftLost + "   (EJECTED " + CombatStats.Ejections + ")",
            "DAMAGE TAKEN    " + CombatStats.DamageTaken.ToString("0"),
            "LANDING         " + landing + "  (" + sink.ToString("0.0") + " m/s)",
            "RATING          " + rating,
        };
    }

    void ClearHostiles()
    {
        // Copies: destroying things changes the live lists.
        foreach (Damageable d in new List<Damageable>(Damageable.All))
        {
            if (d == null || d.team != EnemyTeam) continue;
            d.gameObject.SetActive(false);
            Destroy(d.gameObject);
        }
        if (wingman != null)
        {
            wingman.SetActive(false);
            Destroy(wingman);
            wingman = null;
        }
        if (tanker != null)
        {
            tanker.SetActive(false);
            Destroy(tanker);
            tanker = null;
        }
        foreach (Missile m in new List<Missile>(Missile.Active))
        {
            if (m == null) continue;
            m.gameObject.SetActive(false);
            Destroy(m.gameObject);
        }
    }

    // Set once the player has actually been flying after the objectives were completed,
    // so that a respawn on the runway does not count as "landed".
    bool airborneSinceRtb;

    void Start()
    {
        if (player != null) player.Respawned += OnPlayerRespawned;
    }

    void OnPlayerRespawned()
    {
        airborneSinceRtb = false;
    }

    void Update()
    {
        if (CurrentState != State.ReturnToBase || player == null) return;
        if (player.Crashed)
        {
            airborneSinceRtb = false;
            return;
        }
        if (!player.Grounded && player.transform.position.y > runwayCenter.y + 30f) airborneSinceRtb = true;
        if (airborneSinceRtb && player.Grounded && player.Speed < 3f)
        {
            CurrentState = State.Success;
            BuildDebrief();
        }
    }

    void OnTargetDied(Damageable target)
    {
        if (target.isAircraft) AircraftAlive--;
        else GroundAlive--;

        if (CurrentState == State.InProgress && AircraftAlive <= 0 && GroundAlive <= 0)
            CurrentState = State.ReturnToBase;
    }

    /// <summary>
    /// Builds an AI-flown jet: same airframe and flight model as the player, with an AiPilot at the controls.
    /// It starts in the air at cruise speed with the gear up, and a crash is final.
    /// </summary>
    AiPilot SpawnAiAircraft(string objectName, string displayName, int team, Color body, Color accent,
        Vector3 position, Vector3[] waypoints, float skill)
    {
        GameObject root = new GameObject(objectName);
        root.transform.position = position;
        root.transform.rotation = Quaternion.LookRotation(waypoints[0] - position);

        AircraftFactory.BuildVisual(root, body, accent);
        AircraftFactory.AddAirframeColliders(root);
        root.AddComponent<Rigidbody>();

        AircraftInput controls = root.AddComponent<AircraftInput>();
        controls.aiControlled = true;

        AircraftController aircraft = root.AddComponent<AircraftController>();
        aircraft.respawnOnCrash = false;
        aircraft.infiniteFuel = true;
        aircraft.spawnGearDown = false;
        aircraft.spawnSpeed = 220f;
        aircraft.spawnThrottle = 0.8f;
        aircraft.afterburnerFlame = AircraftFactory.AddAfterburnerFlame(root);
        aircraft.damageSmoke = AircraftFactory.AddSmokeTrail(root);

        Damageable damageable = root.AddComponent<Damageable>();
        damageable.Init(team, 100f, displayName, true);

        AiPilot pilot = root.AddComponent<AiPilot>();
        pilot.waypoints = waypoints;
        pilot.ApplySkill(skill);
        return pilot;
    }

    /// <summary>A square circuit of four waypoints; the aircraft starts at one corner and flies to the next.</summary>
    static Vector3[] Circuit(Vector3 center, float halfSize, float altitude, int startCorner, out Vector3 start)
    {
        Vector3[] corners =
        {
            center + new Vector3(-halfSize, altitude, -halfSize),
            center + new Vector3(-halfSize, altitude, halfSize),
            center + new Vector3(halfSize, altitude, halfSize),
            center + new Vector3(halfSize, altitude, -halfSize),
        };
        startCorner %= corners.Length;
        start = corners[startCorner];
        Vector3[] waypoints = new Vector3[corners.Length];
        for (int k = 0; k < corners.Length; k++)
            waypoints[k] = corners[(startCorner + 1 + k) % corners.Length];
        return waypoints;
    }

    /// <summary>Hostile jets patrolling over the north of the island, well clear of the runway.</summary>
    void SpawnEnemyAircraft(int count, float skill)
    {
        Vector3 patrolCenter = new Vector3(0f, 0f, islandSize * 0.35f);
        for (int i = 0; i < count; i++)
        {
            Vector3 start;
            Vector3[] waypoints = Circuit(patrolCenter, islandSize * 0.15f, 1800f + 350f * i, i, out start);

            AiPilot pilot = SpawnAiAircraft("Bandit " + (i + 1), "BANDIT", EnemyTeam,
                new Color(0.35f, 0.38f, 0.4f), new Color(0.55f, 0.1f, 0.1f), start, waypoints, skill);
            pilot.GetComponent<Damageable>().Died += OnTargetDied;

            AircraftTotal++;
            AircraftAlive++;
        }
    }

    /// <summary>
    /// A friendly jet. It is already airborne, circling over the base; once the player is flying it
    /// joins up in formation, and it attacks hostile aircraft that come within range.
    /// </summary>
    void SpawnWingman()
    {
        Vector3 start;
        Vector3 overBase = new Vector3(runwayCenter.x, 0f, runwayCenter.z);
        Vector3[] waypoints = Circuit(overBase, 2500f, runwayCenter.y + 1500f, 0, out start);

        AiPilot pilot = SpawnAiAircraft("Wingman", "WINGMAN", PlayerTeam,
            new Color(0.62f, 0.66f, 0.7f), new Color(0.2f, 0.45f, 0.3f), start, waypoints, 0.6f);
        pilot.leader = player;
        wingman = pilot.gameObject;
    }

    /// <summary>
    /// A friendly tanker flying a long east-west racetrack over the sea south of the island,
    /// out of reach of the hostile patrol. It never fights.
    /// </summary>
    void SpawnTanker()
    {
        float altitude = 2500f;
        float north = -islandSize * 0.5f, south = north - 5000f, halfLength = 7000f;
        Vector3 start = new Vector3(-halfLength, altitude, north);
        Vector3[] waypoints =
        {
            new Vector3(halfLength, altitude, north),
            new Vector3(halfLength, altitude, south),
            new Vector3(-halfLength, altitude, south),
            start,
        };

        AiPilot pilot = SpawnAiAircraft("Tanker", "TANKER", PlayerTeam,
            new Color(0.8f, 0.8f, 0.78f), new Color(0.85f, 0.5f, 0.1f), start, waypoints, 0.5f);
        pilot.passive = true;
        pilot.maxPull = 0.3f; // gentle turns, so a receiver can stay on the hose
        pilot.cruiseSpeed = 180f;
        tanker = pilot.gameObject;
        Tanker.Attach(tanker, player);
    }

    /// <summary>
    /// Static sites placed on dry, not-too-high land away from the runway.
    /// The first <paramref name="samSites"/> of them are SAM sites that shoot back.
    /// </summary>
    void SpawnGroundTargets(int plainSites, int samSites, float skill)
    {
        System.Random rng = new System.Random(seed + 1);
        Material bunker = FlightMaterials.Create(new Color(0.45f, 0.12f, 0.1f), 0.2f);
        Material samBase = FlightMaterials.Create(new Color(0.3f, 0.35f, 0.25f), 0.2f);
        Material metal = FlightMaterials.Create(new Color(0.8f, 0.8f, 0.8f), 0.4f);

        int wanted = plainSites + samSites;
        int placed = 0;
        for (int attempt = 0; attempt < 1000 && placed < wanted; attempt++)
        {
            float x = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.6f;
            float z = ((float)rng.NextDouble() - 0.5f) * islandSize * 0.6f;
            float height = TerrainBuilder.HeightAt(x, z);
            if (height < 25f || height > 350f) continue;
            if (new Vector2(x - runwayCenter.x, z - runwayCenter.z).magnitude < 3500f) continue;

            bool isSam = placed < samSites;
            GameObject root = new GameObject((isSam ? "SAM Site " : "Ground Target ") + (placed + 1));
            root.transform.position = new Vector3(x, height, z);

            // Sunk a little into the ground so it never floats on a slope.
            GameObject building = GameObject.CreatePrimitive(PrimitiveType.Cube); // keeps its BoxCollider
            building.transform.SetParent(root.transform, false);
            building.transform.localPosition = new Vector3(0f, 2f, 0f);
            building.transform.localScale = new Vector3(24f, 14f, 24f);
            building.GetComponent<Renderer>().sharedMaterial = isSam ? samBase : bunker;

            // A mast on plain sites; a tilted launch rail on SAM sites.
            GameObject top = GameObject.CreatePrimitive(isSam ? PrimitiveType.Cube : PrimitiveType.Cylinder);
            DestroyImmediate(top.GetComponent<Collider>());
            top.transform.SetParent(root.transform, false);
            if (isSam)
            {
                top.transform.localPosition = new Vector3(0f, 16f, 0f);
                top.transform.localEulerAngles = new Vector3(-40f, 0f, 0f);
                top.transform.localScale = new Vector3(3f, 3f, 20f);
            }
            else
            {
                top.transform.localPosition = new Vector3(0f, 19f, 0f);
                top.transform.localScale = new Vector3(1.5f, 10f, 1.5f);
            }
            top.GetComponent<Renderer>().sharedMaterial = metal;

            RegisterGroundTarget(root, isSam ? 80f : 60f, isSam ? "SAM" : "SITE", 60f);

            if (isSam)
            {
                SamSite sam = root.AddComponent<SamSite>();
                sam.player = player;
                sam.ApplySkill(skill);
            }

            placed++;
        }
    }
}
