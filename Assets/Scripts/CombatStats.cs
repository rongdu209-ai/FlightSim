using UnityEngine;

/// <summary>Counters for the mission debrief. Only the player's own actions are counted.</summary>
public static class CombatStats
{
    /// <summary>The player's aircraft; weapons compare their owner against this.</summary>
    public static Transform Player;

    public static int GunShots, GunHits;
    public static int MissilesFired, MissileHits;
    public static int BombsDropped, RocketsFired;
    public static int AircraftLost, Ejections;
    public static float DamageTaken;

    public static void Reset(Transform player)
    {
        Player = player;
        GunShots = GunHits = 0;
        MissilesFired = MissileHits = 0;
        BombsDropped = RocketsFired = 0;
        AircraftLost = Ejections = 0;
        DamageTaken = 0f;
    }

    public static bool IsPlayer(Transform owner)
    {
        return Player != null && owner == Player;
    }
}
