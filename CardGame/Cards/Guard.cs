namespace CardGame;

public class Guard : Card
{
    public override string Name => "Guard";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Gain 5 Block.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.Block(5) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.GainBlock(5);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        yield return GameplayYield.GainBlock(GameplayYield.Hero, 5);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.GainBlock(5),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() => BT.Block(5);

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects => [new ElmEffect.Block(5)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate() => GameplayImmediate.Block(5);
}
