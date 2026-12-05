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
    // The effects of the card, as data: a list of opcodes that the state
    // machine resolves one by one in its CardEffect state.
    public abstract Gameplay.Op[] FsmEffects { get; }

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    /// <summary>AwaitAsync: what the card does, as an async method that reads like its text.
    /// Each fx call resolves one effect, with its feedback and pause; the combat's
    /// CancellationToken (inside fx) stops the card as soon as the combat ends.</summary>
    public abstract Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target);

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    /// <summary>The card's effects, as a coroutine run by GameplayYield: each
    /// `yield return` is one effect that resolves (with its pause) before the next.
    /// target is the chosen enemy for Target == Enemy cards, else null.</summary>
    public abstract System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target);

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    /// <summary>StateStack: the effect states this card pushes, in order, when it is played.
    /// target: the chosen enemy (only for Target == Enemy).</summary>
    public abstract StateStack.State[] StackEffects(StateStack.Foe? target);

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    /// <summary>BehaviorTree: what the card does, as a behavior subtree made of
    /// the BT vocabulary (BT.Deal, BT.Block, BT.Draw...). Built once per card and
    /// ticked by GameplayTree each time the card is played; its leaves read the
    /// target from the blackboard, so the same subtree serves every play.</summary>
    public abstract BT.Node BuildEffectTree();

    // ===== Elm (Gameplay_Elm.cs) =====
    /// <summary>Elm: what the card does, as plain data. GameplayElm's pure update
    /// resolves these effects one by one, in order.</summary>
    public abstract ElmEffect[] ElmEffects { get; }

    // ===== Immediate (Gameplay_Immediate.cs) =====
    /// <summary>Immediate: what the card does, called every frame from the top
    /// until it returns true. Each effect (GameplayImmediate.Hit, Block...) is a
    /// step that remembers it is done; `&&` stops at the first unfinished one.</summary>
    public abstract bool PlayImmediate();
}
