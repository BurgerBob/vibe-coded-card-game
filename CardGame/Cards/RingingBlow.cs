namespace CardGame;

public class RingingBlow : Card
{
    public override string Name => "Ringing Blow";
    public override int Cost => 2;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 8 damage. Apply 2 Vulnerable.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.Deal(8), Gameplay.Op.Vulnerable(2) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() =>
        BT.Sequence(BT.Deal(8), BT.Apply(StatusKind.Vulnerable, 2));

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
