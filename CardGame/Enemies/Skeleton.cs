using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Alternates a solid attack and raising its shield.</summary>
public class Skeleton : Enemy
{
    public override string Name => "Skeleton";
    public override int MinHp => 30;
    public override int MaxHpRoll => 34;

    public override Intent NextIntent(int turn, Random rng) =>
        turn % 2 == 0 ? new Intent(IntentKind.Attack, 8) : new Intent(IntentKind.Defend, 7);

    public override void DrawBody(Vector2 c, in EnemyLook look)
    {
        var bone = look.Tint(new Color(225, 220, 200, 255));
        var hole = look.Tint(new Color(30, 25, 30, 255));
        // Spine and ribs
        Raylib.DrawLineEx(new Vector2(c.X, c.Y - 20), new Vector2(c.X, c.Y + 60), 6, bone);
        for (int i = 0; i < 4; i++)
        {
            float y = c.Y - 5 + i * 13;
            Raylib.DrawLineEx(new Vector2(c.X - 24 + i * 2, y), new Vector2(c.X + 24 - i * 2, y), 5, bone);
        }
        // Legs
        Raylib.DrawLineEx(new Vector2(c.X, c.Y + 60), new Vector2(c.X - 18, c.Y + 72), 5, bone);
        Raylib.DrawLineEx(new Vector2(c.X, c.Y + 60), new Vector2(c.X + 18, c.Y + 72), 5, bone);
        // Skull
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 45), 25, bone);
        Raylib.DrawRectangle((int)c.X - 14, (int)c.Y - 30, 28, 14, bone);
        Raylib.DrawCircleV(new Vector2(c.X - 10, c.Y - 47), 7, hole);
        Raylib.DrawCircleV(new Vector2(c.X + 10, c.Y - 47), 7, hole);
        Raylib.DrawCircleV(new Vector2(c.X - 10, c.Y - 47), 2, look.Tint(new Color(255, 80, 60, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 10, c.Y - 47), 2, look.Tint(new Color(255, 80, 60, 255)));
        // Shield, raised higher when defending
        float shieldY = look.Intent.Kind == IntentKind.Defend ? c.Y - 10 : c.Y + 15;
        Raylib.DrawRectangle((int)c.X - 62, (int)shieldY, 34, 46, look.Tint(new Color(120, 80, 45, 255)));
        Raylib.DrawRectangleLines((int)c.X - 62, (int)shieldY, 34, 46, look.Tint(new Color(170, 170, 180, 255)));
    }

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmIntentOps(Intent intent) => intent.Kind == IntentKind.Defend
        ? new[] { Gameplay.Op.EnemyBlock(intent.Value) }
        : new[] { Gameplay.Op.HitPlayer(intent.Value) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task ActAsync(GameplayAsync.IntentFx fx, Intent intent)
    {
        if (intent.Kind == IntentKind.Defend)
            await fx.Defend(intent.Value);
        else
            await fx.HitPlayer(intent.Value);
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

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackIntent(StateStack.Foe self, Intent intent) => intent.Kind switch
    {
        IntentKind.Defend => new StateStack.State[] { new StateStack.EnemyBlock(self, intent.Value) },
        _ => new StateStack.State[] { new StateStack.HitPlayer(self, intent.Value) },
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildIntentTree() => BT.Selector(
        BT.Sequence(BT.IntentIs(IntentKind.Attack), BT.HitPlayer()),
        BT.Sequence(BT.IntentIs(IntentKind.Defend), BT.DefendSelf()));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmIntent(Intent intent) => intent.Kind switch
    {
        IntentKind.Defend => [new ElmEffect.Block(intent.Value)],
        _ => [new ElmEffect.Hit(intent.Value, ElmTo.Target)],
    };

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool ActImmediate(Intent intent) => intent.Kind == IntentKind.Defend
        ? GameplayImmediate.Block(intent.Value)
        : GameplayImmediate.Hit(intent.Value);
}
