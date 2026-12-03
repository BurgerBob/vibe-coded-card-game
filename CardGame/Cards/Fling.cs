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
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() =>
        BT.Sequence(BT.ChooseCardToDiscard(), BT.DealPerFlungCost(5));

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
