namespace CardGame;

public class Hamstring : Card
{
    public override string Name => "Hamstring";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 4 damage. Apply 2 Weak.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.Deal(4), Gameplay.Op.Weak(2) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() =>
        BT.Sequence(BT.Deal(4), BT.Apply(StatusKind.Weak, 2));

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
