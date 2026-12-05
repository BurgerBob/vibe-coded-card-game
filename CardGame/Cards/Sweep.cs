namespace CardGame;

public class Sweep : Card
{
    public override string Name => "Sweep";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Deal 8 damage to ALL enemies.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.DealAll(8) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.DealAll(8);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        yield return GameplayYield.HitAll(8);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.HitAllEnemies(8),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() => BT.DealToAll(8);

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects => [new ElmEffect.Hit(8, ElmTo.EveryEnemy)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate() => GameplayImmediate.HitAll(8);
}
