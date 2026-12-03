namespace CardGame;

/// <summary>Challenge card (SPEC.md section 11): asks the player to choose a card in the middle of its effect.</summary>
public class Fling : Card
{
    public override string Name => "Fling";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Discard a card. Deal 5 damage per Energy it costs.";

    // ===== StateMachine (Gameplay.cs) =====
    // (StateMachine: nothing yet)

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    // (AwaitAsync: nothing yet)

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What the card does: a coroutine, one `yield return` per effect.
    // The player's choice is just one more routine to wait for.
    public override System.Collections.IEnumerator PlayRoutine(GameplayYield.Foe? target)
    {
        var discarded = new GameplayYield.Box<Card?>();
        yield return GameplayYield.ChooseCardToDiscard(discarded);
        yield return GameplayYield.Hit(target!, 5 * (discarded.Value?.Cost ?? 0));
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    // (StateStack: nothing yet)

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    // (BehaviorTree: nothing yet)

    // ===== Elm (Gameplay_Elm.cs) =====
    // (Elm: nothing yet)
}
