using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Anything that can be targeted and destroyed: the player, enemy aircraft, ground targets.
/// All live instances are listed in <see cref="All"/> so weapons and the HUD can find them.
/// </summary>
public class Damageable : MonoBehaviour
{
    public static readonly List<Damageable> All = new List<Damageable>();

    public int team;
    public string displayName = "TGT";
    public bool isAircraft;
    public float maxHealth = 100f;
    [Tooltip("Destroy the GameObject on death. Off for the player, who respawns instead.")]
    public bool destroyOnDeath = true;
    public float explosionSize = 30f;

    /// <summary>Kept up to date by whatever moves this object; used for lead and closure rate.</summary>
    [HideInInspector] public Vector3 velocity;

    public float Health { get; private set; }
    public bool IsDead { get; private set; }

    public event System.Action<Damageable> Died;
    /// <summary>Raised on every hit, with the health actually lost.</summary>
    public event System.Action<float> Damaged;

    public void Init(int team, float health, string displayName, bool isAircraft)
    {
        this.team = team;
        this.displayName = displayName;
        this.isAircraft = isAircraft;
        maxHealth = health;
        Health = health;
        IsDead = false;
    }

    void Awake()
    {
        Health = maxHealth;
    }

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
    }

    public void Restore()
    {
        Health = maxHealth;
        IsDead = false;
    }

    public void ApplyDamage(float amount)
    {
        if (IsDead) return;
        amount = Mathf.Min(amount, Health);
        Health -= amount;
        if (Damaged != null) Damaged(amount);
        if (Health > 0f) return;

        Health = 0f;
        IsDead = true;
        if (destroyOnDeath) Explosion.Spawn(transform.position, explosionSize);
        if (Died != null) Died(this);
        if (destroyOnDeath) Destroy(gameObject);
    }
}
