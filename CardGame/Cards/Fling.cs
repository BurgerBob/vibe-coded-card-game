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
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
