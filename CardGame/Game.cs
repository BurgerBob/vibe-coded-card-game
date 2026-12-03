namespace CardGame;

public enum StatusKind { Vulnerable, Weak, Strength }

/// <summary>Globals shared by every implementation.</summary>
public static class Game
{
    /// <summary>Virtual resolution: the game is always drawn at this size, then scaled to the window.</summary>
    public const int ScreenW = 1280, ScreenH = 720;

    public static readonly Random Rng = new();

    /// <summary>Seconds since start, for idle animations. Advanced by Program.</summary>
    public static float Time;
}

/// <summary>Rules and numbers of SPEC.md that are plain values or formulas.</summary>
public static class Rules
{
    public const int StartHp = 70, DeckSize = 12, HandSize = 5, MaxHand = 10, MaxEnergy = 3;

    /// <summary>Damage of one hit, before Block (SPEC.md section 4).</summary>
    public static int Damage(int baseDamage, int attackerStrength, bool attackerWeak, bool defenderVulnerable)
    {
        float d = baseDamage + attackerStrength;
        if (attackerWeak) d *= 0.75f;
        if (defenderVulnerable) d *= 1.5f;
        return Math.Max(0, (int)d);
    }
}
