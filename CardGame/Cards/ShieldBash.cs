namespace CardGame;

public class ShieldBash : Card
{
    public override string Name => "Shield Bash";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Gain 5 Block. Deal 5 damage.";

    // ===== StateMachine (Gameplay.cs) =====
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.GainBlock(5),
        new StateStack.HitEnemy(target!, 5),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
