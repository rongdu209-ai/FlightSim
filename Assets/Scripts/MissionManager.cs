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
        /// <summary>The player flies from an aircraft carrier instead of the runway.</summary>
        public bool carrier;

        public MissionDefinition(string name, string description,
            int fighters, int groundTargets, int samSites, int vehicles, int ships, bool carrier)
        {
            this.carrier = carrier;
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
        new MissionDefinition("FREE FLIGHT", "No hostiles. Practise take-off, landing and handling.", 0, 0, 0, 0, 0, false),
        new MissionDefinition("AIR PATROL", "Two hostile fighters are patrolling the north of the island. Shoot them down.", 2, 0, 0, 0, 0, false),
        new MissionDefinition("STRIKE", "Destroy three ground sites, a convoy of three trucks and the two SAM sites defending them.", 0, 3, 2, 3, 0, false),
        new MissionDefinition("CARRIER STRIKE", "Launch from the carrier west of the island, destroy two fighters and the ship off the east coast, and trap back aboard.", 2, 0, 0, 0, 1, true),
        new MissionDefinition("FULL ASSAULT", "Three fighters, three ground sites, two SAM sites, a convoy and a ship off the east coast.", 3, 3, 2, 3, 1, false),
    };

    // ------------------------------------------------------------------ campaign

    const string UnlockedPref = "FlightSim.Campaign.Unlocked";
    const string UnlockAllPref = "FlightSim.Campaign.UnlockAll";
    const string BestRatingPref = "FlightSim.Campaign.BestRating.";
    static readonly string[] RatingNames = { "-", "C", "B", "A", "S" };

    /// <summary>Index of the last mission the campaign has opened. Completing a mission opens the next one.</summary>
    public static int Unlocked
    {
        get { return Mathf.Clamp(PlayerPrefs.GetInt(UnlockedPref, 1), 1, Missions.Length - 1); }
    }

    /// <summary>Menu option: every mission can be flown regardless of campaign progress.</summary>
    public static bool UnlockAll
    {
        get { return PlayerPrefs.GetInt(UnlockAllPref, 0) != 0; }
        set { PlayerPrefs.SetInt(UnlockAllPref, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public static bool IsUnlocked(int mission)
    {
        return UnlockAll || mission <= Unlocked;
    }

    /// <summary>Best rating achieved on a mission ("S".."C"), or "-" if it has not been completed.</summary>
    public static string BestRating(int mission)
    {
        return RatingNames[Mathf.Clamp(PlayerPrefs.GetInt(BestRatingPref + mission, 0), 0, RatingNames.Length - 1)];
    }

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

    GameObject wingman, tanker, carrier;
    AiPilot wingmanPilot;
    WeaponSystem playerWeapons;
    AircraftInput playerInput;
    Vector3 runwaySpawnPosition;
    Quaternion runwaySpawnRotation;
    bool landingCleared, approachArmed;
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

        Radio.Clear();
        landingCleared = false;
        approachArmed = false;
        if (player != null)
        {
            if (mission.carrier)
            {
                // West of the island, steaming north. Building it also moves the player's spawn to its catapult.
                carrier = Carrier.Build(new Vector3(-islandSize * 0.5f - 2500f, 0f, -islandSize * 0.125f), player).gameObject;
                Radio.Say("CARRIER", "You are on the catapult. Throttle up to launch.");
            }
            else
            {
                player.SetSpawn(runwaySpawnPosition, runwaySpawnRotation, Vector3.zero);
                Radio.Say("TOWER", "Cleared for take-off.");
            }
            player.Respawn();
        }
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

        string key = "FlightSim.BestTime." + MissionName + "." + difficultyIndex; // by name: survives reordering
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

        // Campaign: remember the best rating, and open the next mission.
        int rank = score >= 90f ? 4 : score >= 70f ? 3 : score >= 50f ? 2 : 1;
        if (rank > PlayerPrefs.GetInt(BestRatingPref + missionIndex, 0)) PlayerPrefs.SetInt(BestRatingPref + missionIndex, rank);
        string campaign = "CAMPAIGN        COMPLETE";
        if (missionIndex + 1 < Missions.Length)
        {
            bool opened = missionIndex == Unlocked; // flown out of order with the locks off: opens nothing
            if (opened) PlayerPrefs.SetInt(UnlockedPref, missionIndex + 1);
            campaign = (opened ? "UNLOCKED        " : "NEXT            ") + Missions[missionIndex + 1].name;
        }
        PlayerPrefs.Save();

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
            "RATING          " + rating + "   (BEST " + BestRating(missionIndex) + ")",
            campaign,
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
        if (carrier != null)
        {
            carrier.SetActive(false);
            Destroy(carrier);
            carrier = null;
        }
        wingmanPilot = null;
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
        if (player == null) return;
        player.Respawned += OnPlayerRespawned;
        playerWeapons = player.GetComponent<WeaponSystem>();
        playerInput = player.GetComponent<AircraftInput>();
        // The player is still parked where the bootstrap put it: that is the runway spawn point.
        runwaySpawnPosition = player.transform.position;
        runwaySpawnRotation = player.transform.rotation;
    }

    void OnPlayerRespawned()
    {
        airborneSinceRtb = false;
    }

    void Update()
    {
        if (player == null || CurrentState == State.NotStarted || Time.timeScale == 0f) return;

        UpdateWingmanOrders();
        UpdateLandingClearance();

        if (CurrentState != State.ReturnToBase) return;
        if (player.Crashed)
        {
            airborneSinceRtb = false;
            return;
        }
        if (!player.Grounded && player.transform.position.y > runwayCenter.y + 30f) airborneSinceRtb = true;
        if (airborneSinceRtb && player.Grounded && player.GroundSpeed < 3f)
        {
            CurrentState = State.Success;
            BuildDebrief();
        }
    }

    /// <summary>The wingman-order key steps through: engage at will -> attack my target -> rejoin.</summary>
    void UpdateWingmanOrders()
    {
        if (playerInput == null || !playerInput.WingmanOrderPressed) return;
        if (wingmanPilot == null)
        {
            Radio.Say("RADIO", "No wingman on this flight.");
            return;
        }

        AiPilot.Order next = (AiPilot.Order)(((int)wingmanPilot.order + 1) % 3);
        Damageable target = playerWeapons != null ? playerWeapons.Target : null;
        if (next == AiPilot.Order.AttackTarget && (target == null || !target.isAircraft))
        {
            // Nothing suitable selected (the wingman only fights aircraft): skip to the next order.
            next = AiPilot.Order.Rejoin;
        }

        wingmanPilot.SetOrder(next, next == AiPilot.Order.AttackTarget ? target : null);
        switch (next)
        {
            case AiPilot.Order.EngageAtWill: Radio.Say("TWO", "Engaging at will."); break;
            case AiPilot.Order.AttackTarget: Radio.Say("TWO", "Attacking your target."); break;
            default: Radio.Say("TWO", "Rejoining. Weapons hold."); break;
        }
    }

    /// <summary>Gear down near the base (or the carrier): one landing clearance per approach.</summary>
    void UpdateLandingClearance()
    {
        // An approach starts when the gear comes down after having been up in the air,
        // so the take-off (gear still down) and a bounce on landing do not ask for clearance again.
        if (player.Crashed || player.Grounded)
        {
            landingCleared = false;
            approachArmed = false;
            return;
        }
        if (!player.GearDown)
        {
            approachArmed = true;
            landingCleared = false;
            return;
        }
        if (!approachArmed || landingCleared) return;

        Vector3 position = player.transform.position;
        Carrier ship = Carrier.Current;
        if (ship != null && (ship.transform.position - position).magnitude < 7000f)
        {
            landingCleared = true;
            Radio.Say("CARRIER", "Cleared to land. Approach from astern, heading north.");
        }
        else if ((runwayCenter - position).magnitude < 7000f)
        {
            landingCleared = true;
            Radio.Say("TOWER", "Cleared to land.");
        }
    }

    void OnTargetDied(Damageable target)
    {
        if (target.isAircraft) AircraftAlive--;
        else GroundAlive--;

        if (target.isAircraft)
            Radio.Say("AWACS", "Splash one. " + Mathf.Max(0, AircraftAlive) + " bandit" + (AircraftAlive == 1 ? "" : "s") + " left.");
        else
            Radio.Say("AWACS", target.displayName + " destroyed.");

        if (CurrentState == State.InProgress && AircraftAlive <= 0 && GroundAlive <= 0)
        {
            CurrentState = State.ReturnToBase;
            Radio.Say("AWACS", "All targets destroyed. Return to base.");
        }
    }

    void OnWingmanDied(Damageable who)
    {
        Radio.Say("TWO", "I'm hit! Ejecting!");
        wingmanPilot = null;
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
        wingmanPilot = pilot;
        pilot.GetComponent<Damageable>().Died += OnWingmanDied;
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
