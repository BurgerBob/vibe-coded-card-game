namespace CardGame;

public class QuickBreath : Card
{
    public override string Name => "Quick Breath";
    public override int Cost => 0;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Gain 1 Energy. Draw 1 card.";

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
    public override ElmEffect[] ElmEffects => [new ElmEffect.GainEnergy(1), new ElmEffect.Draw()];
}
