using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Alternates a sticky hit that applies Weak and a plain attack.</summary>
public class Slime : Enemy
{
    public override string Name => "Slime";
    public override int MinHp => 26;
    public override int MaxHpRoll => 30;

    public override Intent NextIntent(int turn, Random rng) =>
        turn % 2 == 0 ? new Intent(IntentKind.AttackDebuff, 4) : new Intent(IntentKind.Attack, 7);

    public override void DrawBody(Vector2 c, in EnemyLook look)
    {
        float squish = MathF.Sin(Game.Time * 3f) * 4f;
        var body = look.Tint(new Color(150, 90, 200, 230));
        Raylib.DrawEllipse((int)c.X, (int)(c.Y + 35), 62 + squish, 38 - squish * 0.5f, body);
        Raylib.DrawCircleV(new Vector2(c.X, c.Y + 12 + squish * 0.5f), 42 - squish * 0.3f, body);
        Raylib.DrawCircleV(new Vector2(c.X - 16, c.Y - 4), 10, look.Tint(new Color(220, 190, 250, 160)));
        // Eyes
        Raylib.DrawCircleV(new Vector2(c.X - 15, c.Y + 12), 9, look.Tint(Color.White));
        Raylib.DrawCircleV(new Vector2(c.X + 15, c.Y + 12), 9, look.Tint(Color.White));
        Raylib.DrawCircleV(new Vector2(c.X - 17, c.Y + 14), 4, look.Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X + 13, c.Y + 14), 4, look.Tint(Color.Black));
    }

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmIntentOps(Intent intent) => intent.Kind == IntentKind.AttackDebuff
        ? new[] { Gameplay.Op.HitPlayer(intent.Value), Gameplay.Op.WeakPlayer(1) }
        : new[] { Gameplay.Op.HitPlayer(intent.Value) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task ActAsync(GameplayAsync.IntentFx fx, Intent intent)
    {
        // AttackDebuff: a sticky hit, then Weak. Attack: a plain hit.
        await fx.HitPlayer(intent.Value);
        if (intent.Kind == IntentKind.AttackDebuff)
            await fx.WeakenPlayer(1);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What each intent does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator IntentRoutine(GameplayYield.Foe self, Intent intent)
    {
        yield return GameplayYield.HitPlayer(self, intent.Value);
        if (intent.Kind == IntentKind.AttackDebuff)
            yield return GameplayYield.Apply(GameplayYield.Hero, StatusKind.Weak, 1, self);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackIntent(StateStack.Foe self, Intent intent) => intent.Kind switch
    {
        IntentKind.AttackDebuff => new StateStack.State[] { new StateStack.HitPlayer(self, intent.Value), new StateStack.DebuffPlayer(self, StatusKind.Weak, 1) },
        _ => new StateStack.State[] { new StateStack.HitPlayer(self, intent.Value) },
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildIntentTree() => BT.Selector(
        BT.Sequence(BT.IntentIs(IntentKind.AttackDebuff), BT.HitPlayer(), BT.ApplyToPlayer(StatusKind.Weak, 1)),
        BT.Sequence(BT.IntentIs(IntentKind.Attack), BT.HitPlayer()));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmIntent(Intent intent) => intent.Kind switch
    {
        IntentKind.AttackDebuff => [new ElmEffect.Hit(intent.Value, ElmTo.Target), new ElmEffect.Apply(StatusKind.Weak, 1, ElmTo.Target)],
        _ => [new ElmEffect.Hit(intent.Value, ElmTo.Target)],
    };

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool ActImmediate(Intent intent) => intent.Kind == IntentKind.AttackDebuff
        ? GameplayImmediate.Hit(intent.Value) && GameplayImmediate.Apply(StatusKind.Weak, 1)
        : GameplayImmediate.Hit(intent.Value);
}
