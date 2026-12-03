namespace CardGame;

public class Focus : Card
{
    public override string Name => "Focus";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Draw 2 cards.";

    // ===== StateMachine (Gameplay.cs) =====
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.Draw();
        await fx.Draw();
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
