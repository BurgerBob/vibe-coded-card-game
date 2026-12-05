namespace CardGame;

public class HiltStrike : Card
{
    public override string Name => "Hilt Strike";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 9 damage. Draw 1 card.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.Deal(9), Gameplay.Op.Draw() };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.Deal(target, 9);
        await fx.Draw();
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        yield return GameplayYield.Hit(target!, 9);
        yield return GameplayYield.DrawCard();
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.HitEnemy(target!, 9),
        new StateStack.DrawCard(),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() => BT.Sequence(BT.Deal(9), BT.Draw());

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects => [new ElmEffect.Hit(9, ElmTo.Target), new ElmEffect.Draw()];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate() => GameplayImmediate.Hit(9) && GameplayImmediate.DrawCard();
}
