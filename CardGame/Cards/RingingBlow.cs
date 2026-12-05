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
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.Deal(target, 8);
        await fx.Apply(target, StatusKind.Vulnerable, 2);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        yield return GameplayYield.Hit(target!, 8);
        yield return GameplayYield.Apply(target!, StatusKind.Vulnerable, 2);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.HitEnemy(target!, 8),
        new StateStack.DebuffEnemy(target!, StatusKind.Vulnerable, 2),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() =>
        BT.Sequence(BT.Deal(8), BT.Apply(StatusKind.Vulnerable, 2));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects =>
        [new ElmEffect.Hit(8, ElmTo.Target), new ElmEffect.Apply(StatusKind.Vulnerable, 2, ElmTo.Target)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate() => GameplayImmediate.Hit(8) && GameplayImmediate.Apply(StatusKind.Vulnerable, 2);
}
