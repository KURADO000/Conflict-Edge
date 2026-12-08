using UnityEngine;

/// <summary>
/// Stores confirmed health damage for the current scene run.
/// Health reports actual health removed, so overkill is not counted.
/// </summary>
public static class MatchCombatStatistics
{
    public static long DamageDealt { get; private set; }
    public static long DamageTaken { get; private set; }

    public static void BeginRun()
    {
        DamageDealt = 0;
        DamageTaken = 0;
    }

    public static void RecordDamageDealt(int amount)
    {
        if (amount > 0)
        {
            DamageDealt += amount;
        }
    }

    public static void RecordDamageTaken(int amount)
    {
        if (amount > 0)
        {
            DamageTaken += amount;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ResetForNewRun()
    {
        BeginRun();
    }
}
