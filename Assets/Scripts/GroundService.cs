using UnityEngine;

/// <summary>
/// Turn-round on the ground: park (stopped, throttle at idle) and the ground crew refuels the aircraft,
/// then rearms and repairs it.
/// </summary>
[RequireComponent(typeof(AircraftController))]
public class GroundService : MonoBehaviour
{
    [Tooltip("Seconds parked before the crew starts.")]
    public float startDelay = 3f;
    [Tooltip("Seconds parked before weapons are reloaded and damage is repaired.")]
    public float rearmDelay = 10f;
    public float refuelRate = 120f;       // kg/s

    /// <summary>What the crew is doing, for the HUD; null when nothing is happening.</summary>
    public string Status { get; private set; }

    AircraftController aircraft;
    WeaponSystem weapons;
    Damageable health;
    float parkedTime;
    bool turnedRound;

    void Awake()
    {
        aircraft = GetComponent<AircraftController>();
    }

    void Start()
    {
        weapons = GetComponent<WeaponSystem>();
        health = GetComponent<Damageable>();
    }

    // Refuelling starts below 97% (so the fuel burnt idling before take-off does not call the crew out)
    // and then carries on until the tanks are full.
    bool fuelling;
    bool NeedsFuel
    {
        get
        {
            if (!fuelling && aircraft.Fuel < aircraft.fuelCapacity * 0.97f) fuelling = true;
            if (fuelling && aircraft.Fuel >= aircraft.fuelCapacity - 0.5f) fuelling = false;
            return fuelling;
        }
    }

    bool NeedsTurnRound
    {
        get
        {
            return (weapons != null && !weapons.FullyArmed)
                || aircraft.Failures != AircraftController.Failure.None
                || (health != null && health.Health < health.maxHealth);
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        bool parked = !aircraft.Crashed && aircraft.Grounded && aircraft.GroundSpeed < 1f && aircraft.Throttle < 0.1f;
        if (!parked)
        {
            parkedTime = 0f;
            turnedRound = false;
            fuelling = false;
            Status = null;
            return;
        }

        // Something was used or damaged after the crew finished, still parked: go again.
        if (turnedRound && NeedsTurnRound)
        {
            turnedRound = false;
            parkedTime = startDelay;
        }

        if (!NeedsFuel && (turnedRound || !NeedsTurnRound))
        {
            // Nothing to do. Say so only if the crew actually worked during this stop.
            Status = turnedRound ? "SERVICE COMPLETE" : null;
            return;
        }

        parkedTime += dt;
        if (parkedTime < startDelay)
        {
            Status = "GROUND CREW STANDING BY";
            return;
        }

        if (NeedsFuel) aircraft.AddFuel(refuelRate * dt);

        if (!turnedRound && NeedsTurnRound)
        {
            if (parkedTime >= rearmDelay)
            {
                if (weapons != null) weapons.Rearm();
                aircraft.Repair();
                if (health != null) health.Restore();
                turnedRound = true;
            }
            else
            {
                Status = "REARMING  " + Mathf.CeilToInt(rearmDelay - parkedTime) + " s   FUEL " + FuelPercent() + "%";
                return;
            }
        }
        else
        {
            turnedRound = true;
        }

        Status = NeedsFuel ? "REFUELLING  " + FuelPercent() + "%" : "SERVICE COMPLETE";
    }

    int FuelPercent()
    {
        return Mathf.RoundToInt(aircraft.Fuel / Mathf.Max(1f, aircraft.fuelCapacity) * 100f);
    }
}
