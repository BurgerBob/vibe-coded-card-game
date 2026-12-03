namespace CardGame;

public class Volley : Card
{
    public override string Name => "Volley";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Deal 3 damage to a random enemy 3 times.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects =>
        new[] { Gameplay.Op.DealRandom(3), Gameplay.Op.DealRandom(3), Gameplay.Op.DealRandom(3) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() => BT.Repeat(3, BT.DealToRandom(3));

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
