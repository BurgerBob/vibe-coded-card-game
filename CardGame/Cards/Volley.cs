namespace CardGame;

public class Volley : Card
{
    public override string Name => "Volley";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Deal 3 damage to a random enemy 3 times.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects =>
        new[] { Gameplay.Op.DealRandom(3), Gameplay.Op.DealRandom(3), Gameplay.Op.DealRandom(3) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        for (int i = 0; i < 3; i++)
            await fx.DealRandom(3);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        for (int i = 0; i < 3; i++)
            yield return GameplayYield.HitRandom(3); // the enemy is picked when this hit starts
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.HitRandomEnemy(3),
        new StateStack.HitRandomEnemy(3),
        new StateStack.HitRandomEnemy(3),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() => BT.Repeat(3, BT.DealToRandom(3));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects =>
        [.. Enumerable.Repeat<ElmEffect>(new ElmEffect.Hit(3, ElmTo.RandomEnemy), 3)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate()
    {
        for (int i = 0; i < 3; i++)
            if (!GameplayImmediate.HitRandom(3)) // the enemy is picked when this hit starts
                return false;
        return true;
    }
}
