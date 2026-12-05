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
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.Deal(target, 4);
        await fx.Apply(target, StatusKind.Weak, 2);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        yield return GameplayYield.Hit(target!, 4);
        yield return GameplayYield.Apply(target!, StatusKind.Weak, 2);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.HitEnemy(target!, 4),
        new StateStack.DebuffEnemy(target!, StatusKind.Weak, 2),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() =>
        BT.Sequence(BT.Deal(4), BT.Apply(StatusKind.Weak, 2));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects =>
        [new ElmEffect.Hit(4, ElmTo.Target), new ElmEffect.Apply(StatusKind.Weak, 2, ElmTo.Target)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate() => GameplayImmediate.Hit(4) && GameplayImmediate.Apply(StatusKind.Weak, 2);
}
