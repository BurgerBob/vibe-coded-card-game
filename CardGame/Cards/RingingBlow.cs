namespace CardGame;

public class RingingBlow : Card
{
    public override string Name => "Ringing Blow";
    public override int Cost => 2;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 8 damage. Apply 2 Vulnerable.";

    // ===== StateMachine (Gameplay.cs) =====
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects =>
        [new ElmEffect.Hit(8, ElmTo.Target), new ElmEffect.Apply(StatusKind.Vulnerable, 2, ElmTo.Target)];
}
