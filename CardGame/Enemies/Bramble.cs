using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Challenge enemy (SPEC.md section 11): Thorns 3, each hit it takes hurts the player back.</summary>
public class Bramble : Enemy
{
    public override string Name => "Bramble";
    public override int MinHp => 28;
    public override int MaxHpRoll => 32;

    /// <summary>Damage of the thorns hit, after each player hit on the Bramble.</summary>
    public const int Thorns = 3;

    public override Intent NextIntent(int turn, Random rng) =>
        turn % 2 == 0 ? new Intent(IntentKind.Defend, 6) : new Intent(IntentKind.Attack, 6);

    public override void DrawBody(Vector2 c, in EnemyLook look)
    {
        var leaf = look.Tint(new Color(70, 120, 60, 255));
        var dark = look.Tint(new Color(40, 75, 40, 255));
        var thorn = look.Tint(new Color(220, 210, 170, 255));
        // Thorns all around
        for (int i = 0; i < 14; i++)
        {
            float a = i / 14f * MathF.PI * 2 + MathF.Sin(Game.Time * 1.5f) * 0.05f;
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            var side = new Vector2(-dir.Y, dir.X);
            var basePos = c + new Vector2(0, 10) + dir * 50;
            Raylib.DrawTriangle(basePos + dir * 22, basePos + side * 7, basePos - side * 7, thorn);
            Raylib.DrawTriangle(basePos + dir * 22, basePos - side * 7, basePos + side * 7, thorn);
        }
        // Bush
        Raylib.DrawCircleV(c + new Vector2(0, 10), 55, dark);
        Raylib.DrawCircleV(c + new Vector2(-22, 0), 32, leaf);
        Raylib.DrawCircleV(c + new Vector2(22, 4), 30, leaf);
        Raylib.DrawCircleV(c + new Vector2(0, 30), 34, leaf);
        // Eyes
        Raylib.DrawCircleV(c + new Vector2(-14, 2), 6, look.Tint(new Color(250, 90, 60, 255)));
        Raylib.DrawCircleV(c + new Vector2(14, 2), 6, look.Tint(new Color(250, 90, 60, 255)));
    }

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmIntentOps(Intent intent) => intent.Kind == IntentKind.Defend
        ? new[] { Gameplay.Op.EnemyBlock(intent.Value) }
        : new[] { Gameplay.Op.HitPlayer(intent.Value) };

    // Thorns: after each player hit on it, the player takes a thorns hit.
    public override Gameplay.Op[] FsmOnHitOps => new[] { Gameplay.Op.Thorns(Thorns) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task ActAsync(GameplayAsync.IntentFx fx, Intent intent)
    {
        if (intent.Kind == IntentKind.Defend)
            await fx.Defend(intent.Value);
        else
            await fx.HitPlayer(intent.Value);
    }

    // Thorns: pricks the player back after each of their hits.
    public override async Task OnPlayerHitAsync(GameplayAsync.IntentFx fx)
    {
        await fx.Thorns(Thorns);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What each intent does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator IntentRoutine(GameplayYield.Foe self, Intent intent)
    {
        if (intent.Kind == IntentKind.Defend)
            yield return GameplayYield.GainBlock(self, intent.Value);
        else
            yield return GameplayYield.HitPlayer(self, intent.Value);
    }

    // Thorns: after each player hit on it, the player takes a thorns hit.
    public override System.Collections.IEnumerator HitReactionRoutine(GameplayYield.Foe self)
    {
        yield return GameplayYield.ThornsHit(Thorns);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackIntent(StateStack.Foe self, Intent intent) => intent.Kind switch
    {
        IntentKind.Defend => new StateStack.State[] { new StateStack.EnemyBlock(self, intent.Value) },
        _ => new StateStack.State[] { new StateStack.HitPlayer(self, intent.Value) },
    };

    public override StateStack.State[] StackOnHit(StateStack.Foe self) => new StateStack.State[]
    {
        new StateStack.ThornsHit(self, Thorns),
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildIntentTree() => BT.Selector(
        BT.Sequence(BT.IntentIs(IntentKind.Defend), BT.DefendSelf()),
        BT.Sequence(BT.IntentIs(IntentKind.Attack), BT.HitPlayer()));

    /// <summary>Thorns: after each player hit on it, the player takes a thorns hit.</summary>
    public override BT.Node BuildHitReactionTree() => BT.ThornsOnPlayer(Thorns);

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmIntent(Intent intent) => intent.Kind switch
    {
        IntentKind.Defend => [new ElmEffect.Block(intent.Value)],
        _ => [new ElmEffect.Hit(intent.Value, ElmTo.Target)],
    };
    public override ElmEffect[] ElmWhenHit => [new ElmEffect.Thorns(Thorns)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool ActImmediate(Intent intent) => intent.Kind == IntentKind.Defend
        ? GameplayImmediate.Block(intent.Value)
        : GameplayImmediate.Hit(intent.Value);

    // Thorns: after each player hit on it, the player takes a thorns hit.
    public override bool OnHitImmediate() => GameplayImmediate.Thorns(Thorns);
}
