using System.Numerics;
using Raylib_cs;

namespace CardGame;

public enum IntentKind { Attack, AttackDebuff, Defend, Buff, Charge }

/// <summary>
/// Base class of every enemy. Each turn the enemy picks an intent
/// (shown above its head), then executes it on its turn by queuing
/// actions through the Game helpers.
/// </summary>
public abstract class Enemy
{
    public abstract string Name { get; }
    public abstract int MinHp { get; }
    public abstract int MaxHpRoll { get; }

    /// <summary>Picks the next intent. Called at spawn and after each enemy turn.</summary>
    public abstract void ChooseIntent(Random rng);

    /// <summary>Queues the actions of the current intent.</summary>
    public abstract void ExecuteIntent();

    /// <summary>Draws the enemy body around center. Use Tint() on every color.</summary>
    public abstract void DrawBody(Vector2 center);

    // Game state
    public int Hp, MaxHp, Block, Strength, Weak, Vulnerable, Turn;
    public bool Dead;
    public IntentKind Intent;
    public int IntentValue;
    public int IntentHits = 1;

    // Visual state, animated by the active gameplay implementation
    public Vector2 Home;
    public float DisplayHp, Flash, HitShake, LungeT, SpawnT, SpawnDelay, DeathT, IntentPop;

    public bool IsAttacking => Intent is IntentKind.Attack or IntentKind.AttackDebuff;

    public void Init(Random rng, Vector2 home, float spawnDelay)
    {
        MaxHp = rng.Next(MinHp, MaxHpRoll + 1);
        Hp = MaxHp;
        DisplayHp = MaxHp;
        Home = home;
        SpawnDelay = spawnDelay;
        Turn = 0;
        ChooseIntent(rng);
    }

    /// <summary>Applies the hit flash (white) and spawn / death fade to a color.</summary>
    public Color Tint(Color c)
    {
        float f = Math.Clamp(Flash, 0f, 1f);
        float alpha = Math.Clamp(SpawnT, 0f, 1f) * (1f - Math.Clamp(DeathT, 0f, 1f));
        return new Color(
            (byte)(c.R + (255 - c.R) * f),
            (byte)(c.G + (255 - c.G) * f),
            (byte)(c.B + (255 - c.B) * f),
            (byte)(c.A * alpha));
    }

    /// <summary>Every enemy type. Each combat spawns 2 or 3 of them at random.</summary>
    public static readonly Func<Enemy>[] All =
    {
        () => new Goblin(),
        () => new Slime(),
        () => new Skeleton(),
        () => new Shaman(),
        () => new Brute(),
    };
}
