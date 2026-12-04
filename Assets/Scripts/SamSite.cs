using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Surface-to-air missile site. It tracks the player when they are in range and in line of sight
/// (terrain blocks it), and launches after holding the track for a while.
/// Hiding behind a ridge, staying out of range, chaff, or destroying the site all defeat it.
/// </summary>
[RequireComponent(typeof(Damageable))]
public class SamSite : MonoBehaviour
{
    /// <summary>Every live site, so the HUD can show a tracking warning.</summary>
    public static readonly List<SamSite> Active = new List<SamSite>();

    public AircraftController player;
    public float range = 6000f;
    public float lockTime = 4f;
    public float cooldown = 12f;
    public int missiles = 4;
    public float missileDamage = 70f;
    [Tooltip("Height of the launcher above the site's origin (metres).")]
    public float launcherHeight = 26f;

    /// <summary>True while the site's radar is holding the player.</summary>
    public bool Tracking { get; private set; }

    Damageable self;
    Damageable playerDamageable;
    float trackTimer;
    float nextLaunchTime;

    void Awake()
    {
        self = GetComponent<Damageable>();
    }

    void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
    }

    void OnDisable()
    {
        Active.Remove(this);
    }

    /// <summary>0 = easy, 0.5 = normal, 1 = hard.</summary>
    public void ApplySkill(float skill)
    {
        lockTime = Mathf.Lerp(6f, 2.5f, skill);
        cooldown = Mathf.Lerp(18f, 8f, skill);
        range = Mathf.Lerp(5000f, 7500f, skill);
        missiles = Mathf.RoundToInt(Mathf.Lerp(2f, 6f, skill));
    }

    /// <summary>True if any site is currently tracking the player.</summary>
    public static bool AnyTracking()
    {
        for (int i = 0; i < Active.Count; i++)
            if (Active[i] != null && Active[i].Tracking) return true;
        return false;
    }

    /// <summary>Chaff has confused the radar: the site has to build its track again from the start.</summary>
    public void BreakLock()
    {
        trackTimer = 0f;
    }

    void Update()
    {
        Tracking = false;
        if (player == null || player.Crashed || player.Grounded || missiles <= 0)
        {
            trackTimer = 0f;
            return;
        }

        Vector3 launcher = transform.position + Vector3.up * launcherHeight;
        Vector3 toPlayer = player.transform.position - launcher;
        float distance = toPlayer.magnitude;

        bool visible = distance < range;
        if (visible)
        {
            // Terrain masking: anything between the launcher and the player that is not the player blocks the radar.
            RaycastHit hit;
            if (Physics.Raycast(launcher, toPlayer / distance, out hit, distance, ~0, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(player.transform))
            {
                visible = false;
            }
        }

        if (!visible)
        {
            trackTimer = 0f;
            return;
        }

        Tracking = true;
        trackTimer += Time.deltaTime;
        if (trackTimer < lockTime || Time.time < nextLaunchTime) return;

        if (playerDamageable == null) playerDamageable = player.GetComponent<Damageable>();
        if (playerDamageable == null) return;

        missiles--;
        nextLaunchTime = Time.time + cooldown;
        // Launched upwards, toward the player; the motor accelerates it from a standing start.
        Vector3 launchDirection = (toPlayer.normalized + Vector3.up * 0.5f).normalized;
        Missile missile = Missile.Launch(launcher, Vector3.zero, launchDirection, playerDamageable, transform, self.team);
        missile.damage = missileDamage;
        missile.radarGuided = true;
        Radio.Say("WARNING", "SAM launch!");
    }
}
