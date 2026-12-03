namespace CardGame;

public enum CardKind { Attack, Skill }

public enum CardTarget { None, Enemy }

/// <summary>
/// Base class of every card: what the card is (SPEC.md section 6). What it
/// does is written once per gameplay implementation, each in its own region
/// below and in every card file, in the style of that implementation.
/// </summary>
public abstract class Card
{
    public abstract string Name { get; }
    public abstract int Cost { get; }
    public abstract string Description { get; }
    public virtual CardKind Kind => CardKind.Skill;
    public virtual CardTarget Target => CardTarget.None;

    /// <summary>Every card of the game. The deck is drawn from this list.</summary>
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
        () => new Fling(),
    };

    // ===== StateMachine (Gameplay.cs) =====
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    /// <summary>AwaitAsync: what the card does, as an async method that reads like its text.
    /// Each fx call resolves one effect, with its feedback and pause; the combat's
    /// CancellationToken (inside fx) stops the card as soon as the combat ends.</summary>
    public abstract Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target);

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
