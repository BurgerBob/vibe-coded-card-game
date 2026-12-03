using System.Numerics;

namespace CardGame;

public enum CardKind { Attack, Skill }

public enum CardTarget { None, Enemy }

/// <summary>
/// Base class of every card. A card never changes the game state directly:
/// Play() queues actions through the Game helpers, and the active gameplay resolves
/// them one by one with their animations.
/// </summary>
public abstract class Card
{
    public abstract string Name { get; }
    public abstract int Cost { get; }
    public abstract string Description { get; }
    public virtual CardKind Kind => CardKind.Skill;
    public virtual CardTarget Target => CardTarget.None;

    /// <summary>Queues the card's effects. target is null unless Target == Enemy.</summary>
    public abstract void Play(Enemy? target);

    // Visual state, animated by the active gameplay implementation.
    public Vector2 Pos;
    public float Rot;
    public float Scale = 1f;
    public float Shake;

    /// <summary>Every card of the game. The starting deck is drawn from this list.</summary>
    public static readonly Func<Card>[] All =
    {
        () => new Strike(),
        () => new Guard(),
        () => new RingingBlow(),
        () => new Sweep(),
        () => new ShieldBash(),
        () => new HiltStrike(),
        () => new TwinCut(),
        () => new Bulwark(),
        () => new Focus(),
        () => new QuickBreath(),
        () => new Hamstring(),
        () => new HeavyBlow(),
        () => new WarmUp(),
        () => new BloodPrice(),
        () => new Volley(),
    };
}
