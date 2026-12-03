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
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    /// <summary>The card's effects, as a coroutine run by GameplayYield: each
    /// `yield return` is one effect that resolves (with its pause) before the next.
    /// target is the chosen enemy for Target == Enemy cards, else null.</summary>
    public abstract System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target);

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
