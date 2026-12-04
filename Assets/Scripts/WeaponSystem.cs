using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The player's weapons: a gun, plus one selected store at a time (guided missiles, bombs or rockets),
/// target selection, missile lock, impact prediction for bombs and rockets, and decoys (flares and chaff).
/// Rearms whenever the aircraft respawns.
/// </summary>
[RequireComponent(typeof(AircraftController))]
public class WeaponSystem : MonoBehaviour
{
    public enum Mode { Missile, RadarMissile, Bomb, Rocket }

    [Header("Gun")]
    public int maxGunAmmo = 500;
    public float gunFireRate = 25f;       // rounds per second
    public float gunDamage = 12f;
    public float muzzleVelocity = 1000f;  // m/s
    public float gunSpread = 0.15f;       // degrees
    public Vector3 muzzleOffset = new Vector3(0f, 0f, 9f);

    [Header("Missiles")]
    public int maxMissiles = 4;
    [Tooltip("The target must be within this angle of the nose to lock (degrees).")]
    public float lockAngle = 25f;
    public float lockRange = 9000f;
    public float lockTime = 1.5f;

    [Header("Radar missiles (medium range, aircraft only)")]
    public int maxRadarMissiles = 2;
    public float radarLockAngle = 30f;
    public float radarLockRange = 20000f;
    public float radarLockTime = 2.5f;

    [Header("Bombs")]
    public int maxBombs = 6;
    public float bombBlastRadius = 70f;
    public float bombDamage = 160f;

    [Header("Rockets")]
    public int maxRockets = 14;
    public float rocketSpeed = 500f;      // m/s added to the aircraft's own speed
    public float rocketBlastRadius = 25f;
    public float rocketDamage = 50f;

    [Header("Countermeasures")]
    public int maxFlares = 30;
    public int maxChaff = 30;
    [Tooltip("Chance that one chaff bundle makes a tracking SAM radar lose its track.")]
    public float chaffBreakLockChance = 0.5f;

    public Mode SelectedWeapon { get; private set; }
    public int GunAmmo { get; private set; }
    public int Missiles { get; private set; }
    public int RadarMissiles { get; private set; }
    public int Bombs { get; private set; }
    public int Rockets { get; private set; }
    public int Flares { get; private set; }
    public int Chaff { get; private set; }
    /// <summary>True when nothing has been used since the last rearm.</summary>
    public bool FullyArmed
    {
        get
        {
            return GunAmmo >= maxGunAmmo && Missiles >= maxMissiles && RadarMissiles >= maxRadarMissiles && Bombs >= maxBombs
                && Rockets >= maxRockets && Flares >= maxFlares && Chaff >= maxChaff;
        }
    }
    public Damageable Target { get; private set; }
    public bool Locked { get; private set; }
    /// <summary>0..1 while the seeker is acquiring the target.</summary>
    public float LockProgress { get; private set; }
    /// <summary>True when a bomb or rocket released now would hit something; see ImpactPoint.</summary>
    public bool HasImpactPoint { get; private set; }
    public Vector3 ImpactPoint { get; private set; }

    static readonly Vector3 BombRack = new Vector3(0f, -1.2f, 0f);

    AircraftController aircraft;
    AircraftInput input;
    Damageable self;
    float nextShotTime;
    float lockTimer;
    int nextRailSide = 1;
    int resumeFrame;
    readonly List<Damageable> candidates = new List<Damageable>();

    void Awake()
    {
        aircraft = GetComponent<AircraftController>();
        input = GetComponent<AircraftInput>();
        aircraft.Respawned += Rearm;
        Rearm();
    }

    void Start()
    {
        self = GetComponent<Damageable>();
    }

    public void Rearm()
    {
        GunAmmo = maxGunAmmo;
        Missiles = maxMissiles;
        RadarMissiles = maxRadarMissiles;
        Bombs = maxBombs;
        Rockets = maxRockets;
        Flares = maxFlares;
        Chaff = maxChaff;
        Locked = false;
        lockTimer = 0f;
        LockProgress = 0f;
        HasImpactPoint = false;
    }

    int Team { get { return self != null ? self.team : 0; } }

    Vector3 RocketVelocity { get { return aircraft.WorldVelocity + transform.forward * rocketSpeed; } }

    void Update()
    {
        // Paused (the mission menu is open). Also skip the frame the game resumes on,
        // so the Enter that starts the mission does not release a weapon.
        if (Time.timeScale == 0f)
        {
            resumeFrame = Time.frameCount + 1;
            return;
        }
        if (Time.frameCount <= resumeFrame) return;

        if (aircraft.Crashed)
        {
            Locked = false;
            lockTimer = 0f;
            LockProgress = 0f;
            HasImpactPoint = false;
            return;
        }

        if (input.CycleWeaponPressed)
        {
            SelectedWeapon = (Mode)(((int)SelectedWeapon + 1) % 4);
            lockTimer = 0f; // each kind of missile has to acquire the target itself
        }

        if (Target != null && Target.IsDead) Target = null;
        if (Target == null || input.NextTargetPressed)
        {
            Damageable previous = Target;
            Target = PickTarget(previous);
            if (Target != previous) lockTimer = 0f;
        }

        UpdateLock();

        if (input.FireGun && GunAmmo > 0 && Time.time >= nextShotTime)
        {
            nextShotTime = Time.time + 1f / gunFireRate;
            GunAmmo--;
            CombatStats.GunShots++;
            Quaternion spread = Quaternion.Euler(
                UnityEngine.Random.Range(-gunSpread, gunSpread),
                UnityEngine.Random.Range(-gunSpread, gunSpread), 0f);
            Vector3 direction = transform.rotation * spread * Vector3.forward;
            Bullet.Fire(transform.TransformPoint(muzzleOffset),
                aircraft.WorldVelocity + direction * muzzleVelocity, gunDamage, transform, Team);
            FlightAudio.Play(FlightAudio.Sound.Gun, transform.position);
        }

        if (input.FireMissilePressed) ReleaseSelected();

        if (input.ReleaseFlarePressed && Flares > 0)
        {
            Flares--;
            // Ejected downwards and backwards from under the tail.
            Vector3 ejection = aircraft.WorldVelocity - transform.up * 25f - transform.forward * 20f;
            Flare.Drop(transform.TransformPoint(new Vector3(0f, -1f, -6f)), ejection, self, false);
        }

        if (input.ReleaseChaffPressed && Chaff > 0)
        {
            Chaff--;
            Vector3 ejection = aircraft.WorldVelocity - transform.up * 25f - transform.forward * 20f;
            Flare.Drop(transform.TransformPoint(new Vector3(0f, -1f, -6f)), ejection, self, true);
            // Chaff also clutters the radars on the ground: a tracking site may have to start over.
            for (int i = 0; i < SamSite.Active.Count; i++)
            {
                SamSite site = SamSite.Active[i];
                if (site != null && site.Tracking && UnityEngine.Random.value < chaffBreakLockChance) site.BreakLock();
            }
        }

        // Where would a bomb / rocket released right now land? (For the HUD's impact pipper.)
        Vector3 impact = Vector3.zero;
        bool hasImpact = false;
        if (!aircraft.Grounded)
        {
            if (SelectedWeapon == Mode.Bomb && Bombs > 0)
                hasImpact = Bomb.PredictImpact(transform.TransformPoint(BombRack), aircraft.WorldVelocity, transform, out impact);
            else if (SelectedWeapon == Mode.Rocket && Rockets > 0)
                hasImpact = Bomb.PredictImpact(transform.TransformPoint(BombRack), RocketVelocity, transform, out impact);
        }
        HasImpactPoint = hasImpact;
        ImpactPoint = impact;
    }

    void ReleaseSelected()
    {
        switch (SelectedWeapon)
        {
            case Mode.Missile:
                if (Locked && Missiles > 0 && Target != null)
                {
                    Missiles--;
                    CombatStats.MissilesFired++;
                    Vector3 rail = transform.TransformPoint(new Vector3(3f * nextRailSide, -0.7f, 0f));
                    nextRailSide = -nextRailSide;
                    Missile.Launch(rail, aircraft.WorldVelocity, transform.forward, Target, transform, Team);
                }
                break;

            case Mode.RadarMissile:
                if (Locked && RadarMissiles > 0 && Target != null)
                {
                    RadarMissiles--;
                    CombatStats.MissilesFired++;
                    Vector3 pylon = transform.TransformPoint(new Vector3(1.5f * nextRailSide, -1f, 0f));
                    nextRailSide = -nextRailSide;
                    // Bigger motor and its own radar: longer reach, defeated by chaff instead of flares.
                    Missile radarMissile = Missile.Launch(pylon, aircraft.WorldVelocity, transform.forward, Target, transform, Team);
                    radarMissile.radarGuided = true;
                    radarMissile.burnTime = 6f;
                    radarMissile.acceleration = 200f;
                    radarMissile.lifetime = 40f;
                    radarMissile.seekerCone = 60f;
                }
                break;

            case Mode.Bomb:
                if (Bombs > 0 && !aircraft.Grounded)
                {
                    Bombs--;
                    CombatStats.BombsDropped++;
                    Bomb.Drop(transform.TransformPoint(BombRack), aircraft.WorldVelocity,
                        bombBlastRadius, bombDamage, transform, Team, false);
                }
                break;

            case Mode.Rocket:
                if (Rockets > 0 && !aircraft.Grounded)
                {
                    Rockets--;
                    CombatStats.RocketsFired++;
                    // Starts from the same point the prediction uses, so it lands on the pipper.
                    Bomb.Drop(transform.TransformPoint(BombRack), RocketVelocity,
                        rocketBlastRadius, rocketDamage, transform, Team, true);
                }
                break;
        }
    }

    void UpdateLock()
    {
        bool inEnvelope = false;
        float timeNeeded = lockTime;
        if (SelectedWeapon == Mode.Missile && Target != null && Missiles > 0)
        {
            Vector3 toTarget = Target.transform.position - transform.position;
            inEnvelope = toTarget.magnitude < lockRange && Vector3.Angle(transform.forward, toTarget) < lockAngle;
        }
        else if (SelectedWeapon == Mode.RadarMissile && Target != null && RadarMissiles > 0 && Target.isAircraft)
        {
            Vector3 toTarget = Target.transform.position - transform.position;
            inEnvelope = toTarget.magnitude < radarLockRange && Vector3.Angle(transform.forward, toTarget) < radarLockAngle;
            timeNeeded = radarLockTime;
        }
        lockTimer = inEnvelope ? lockTimer + Time.deltaTime : 0f;
        LockProgress = Mathf.Clamp01(lockTimer / timeNeeded);
        Locked = inEnvelope && lockTimer >= timeNeeded;
    }

    /// <summary>
    /// Hostiles sorted by how close they are to the nose. With no current target the first is chosen;
    /// otherwise the one after the current target, wrapping around.
    /// </summary>
    Damageable PickTarget(Damageable current)
    {
        candidates.Clear();
        int team = Team;
        for (int i = 0; i < Damageable.All.Count; i++)
        {
            Damageable d = Damageable.All[i];
            if (d != null && !d.IsDead && d.team != team) candidates.Add(d);
        }
        if (candidates.Count == 0) return null;

        Vector3 position = transform.position;
        Vector3 forward = transform.forward;
        candidates.Sort((a, b) =>
            Vector3.Angle(forward, a.transform.position - position)
                .CompareTo(Vector3.Angle(forward, b.transform.position - position)));

        int index = current != null ? candidates.IndexOf(current) : -1;
        return candidates[(index + 1) % candidates.Count];
    }
}
