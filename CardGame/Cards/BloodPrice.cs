namespace CardGame;

public class BloodPrice : Card
{
    public override string Name => "Blood Price";
    public override int Cost => 0;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Lose 3 HP. Gain 2 Energy.";

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmEffects => new[] { Gameplay.Op.LoseHp(3), Gameplay.Op.Energy(2) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task PlayAsync(GameplayAsync.CardFx fx, GameplayAsync.Foe? target)
    {
        await fx.LoseHp(3);
        await fx.GainEnergy(2);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        yield return GameplayYield.LoseHp(3);
        yield return GameplayYield.GainEnergy(2);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackEffects(StateStack.Foe? target) => new StateStack.State[]
    {
        new StateStack.LoseHp(3),
        new StateStack.GainEnergy(2),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildEffectTree() => BT.Sequence(BT.LoseHp(3), BT.GainEnergy(2));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmEffects => [new ElmEffect.LoseHp(3), new ElmEffect.GainEnergy(2)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool PlayImmediate() => GameplayImmediate.LoseHp(3) && GameplayImmediate.GainEnergy(2);
}
