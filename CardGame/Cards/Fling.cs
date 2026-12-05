namespace CardGame;

/// <summary>Challenge card (SPEC.md section 11): asks the player to choose a card in the middle of its effect.</summary>
public class Fling : Card
{
    public override string Name => "Fling";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Discard a card. Deal 5 damage per Energy it costs.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.ChooseDiscard(), Gameplay.Op.DealPerChosenCost(5) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        // The player's choice is just another awaited effect.
        Card? discarded = await fx.ChooseAndDiscard();
        await fx.Deal(target, 5 * (discarded?.Cost ?? 0));
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    // The player's choice is just one more routine to wait for.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        var discarded = new GameplayYield.Box<Card?>();
        yield return GameplayYield.ChooseCardToDiscard(discarded);
        yield return GameplayYield.Hit(target!, 5 * (discarded.Value?.Cost ?? 0));
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.ChooseDiscard(chosen => new StateStack.State[]
        {
            new StateStack.HitEnemy(target!, 5 * (chosen?.Cost ?? 0)),
        }),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() =>
        BT.Sequence(BT.ChooseCardToDiscard(), BT.DealPerFlungCost(5));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects =>
        [new ElmEffect.DiscardChosen(chosen => [new ElmEffect.Hit(5 * (chosen?.Cost ?? 0), ElmTo.Target)])];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    // The player's choice is one more step: `chosen` is known once it is done.
    public override bool PlayImmediate() =>
        GameplayImmediate.ChooseDiscard(out var chosen) && GameplayImmediate.Hit(5 * (chosen?.Cost ?? 0));
}
