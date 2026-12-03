namespace CardGame;

public enum StatusKind { Vulnerable, Weak, Strength }

public enum ActionType
{
    DamageEnemy, DamageAllEnemies, DamageRandomEnemy, DamagePlayer,
    PlayerBlock, EnemyBlock, DrawCard, GainEnergy, LoseHp,
    StatusEnemy, StatusAllEnemies, StatusPlayer, Say,
}

/// <summary>One step of the action queue. Cards and enemies only create these.</summary>
public struct GameAction
{
    public ActionType Type;
    public Enemy? Target;
    public Enemy? Source;
    public int Amount;
    public StatusKind Status;
    public string? Text;
}

/// <summary>
/// What cards and enemies can do, shared by both gameplay implementations
/// (Gameplay.cs and Gameplay_Await_Async.cs). Cards and enemies only queue
/// actions here; the active implementation resolves them with its animations.
/// </summary>
public static class Game
{
    /// <summary>Virtual resolution: the game is always drawn at this size, then scaled to the window.</summary>
    public const int ScreenW = 1280, ScreenH = 720;

    public static readonly Random Rng = new();

    /// <summary>Seconds since start, for idle animations.</summary>
    public static float Time;

    /// <summary>Actions waiting to be resolved by the active gameplay implementation.</summary>
    public static readonly Queue<GameAction> Actions = new();

    static void Enqueue(ActionType type, int amount = 0, Enemy? target = null, Enemy? source = null,
                        StatusKind status = StatusKind.Strength, string? text = null)
    {
        Actions.Enqueue(new GameAction
        {
            Type = type, Amount = amount, Target = target, Source = source, Status = status, Text = text,
        });
    }

    // Player side
    public static void AttackEnemy(Enemy target, int damage) => Enqueue(ActionType.DamageEnemy, damage, target);
    public static void AttackAll(int damage) => Enqueue(ActionType.DamageAllEnemies, damage);
    public static void AttackRandom(int damage) => Enqueue(ActionType.DamageRandomEnemy, damage);
    public static void GainBlock(int amount) => Enqueue(ActionType.PlayerBlock, amount);
    public static void DrawCards(int count) { for (int i = 0; i < count; i++) Enqueue(ActionType.DrawCard); }
    public static void GainEnergy(int amount) => Enqueue(ActionType.GainEnergy, amount);
    public static void LoseHp(int amount) => Enqueue(ActionType.LoseHp, amount);
    public static void ApplyToEnemy(Enemy target, StatusKind status, int amount) => Enqueue(ActionType.StatusEnemy, amount, target, status: status);
    public static void ApplyToPlayer(StatusKind status, int amount) => Enqueue(ActionType.StatusPlayer, amount, status: status);

    // Enemy side
    public static void EnemyAttack(Enemy source, int damage) => Enqueue(ActionType.DamagePlayer, damage, source: source);
    public static void EnemyBlock(Enemy source, int amount) => Enqueue(ActionType.EnemyBlock, amount, source: source);
    public static void BuffAllEnemies(StatusKind status, int amount) => Enqueue(ActionType.StatusAllEnemies, amount, status: status);
    public static void Say(Enemy source, string text) => Enqueue(ActionType.Say, source: source, text: text);
}
