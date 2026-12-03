namespace CardGame;

public class HiltStrike : Card
{
    public override string Name => "Hilt Strike";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 9 damage. Draw 1 card.";

    // ===== StateMachine (Gameplay.cs) =====
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // (IteratorYield: nothing yet)

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.HitEnemy(target!, 9),
        new StateStack.DrawCard(),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
