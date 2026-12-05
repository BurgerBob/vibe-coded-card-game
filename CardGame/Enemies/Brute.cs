using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Slow and dangerous: charges for one turn, then smashes hard.</summary>
public class Brute : Enemy
{
    public override string Name => "Brute";
    public override int MinHp => 40;
    public override int MaxHpRoll => 44;

    public override Intent NextIntent(int turn, Random rng) =>
        turn % 2 == 0 ? new Intent(IntentKind.Charge, 0) : new Intent(IntentKind.Attack, 18);

    public override void DrawBody(Vector2 c, in EnemyLook look)
    {
        var skin = look.Tint(new Color(150, 110, 90, 255));
        // Red aura while charging
        if (look.Intent.Kind == IntentKind.Charge && !look.Dead)
        {
            float pulse = 0.5f + 0.5f * MathF.Sin(Game.Time * 6f);
            Raylib.DrawCircleV(c, 80 + pulse * 10, look.Tint(new Color(255, 40, 30, (int)(40 + pulse * 40))));
        }
        // Arms
        Raylib.DrawCircleV(new Vector2(c.X - 62, c.Y + 5), 22, skin);
        Raylib.DrawCircleV(new Vector2(c.X + 62, c.Y + 5), 22, skin);
        Raylib.DrawCircleV(new Vector2(c.X - 66, c.Y + 40), 18, skin);
        Raylib.DrawCircleV(new Vector2(c.X + 66, c.Y + 40), 18, skin);
        // Torso
        Raylib.DrawRectangleRounded(new Rectangle(c.X - 52, c.Y - 30, 104, 100), 0.4f, 8, look.Tint(new Color(110, 75, 55, 255)));
        Raylib.DrawRectangle((int)c.X - 52, (int)c.Y + 35, 104, 12, look.Tint(new Color(60, 40, 30, 255)));
        // Head
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 50), 28, skin);
        Raylib.DrawLineEx(new Vector2(c.X - 18, c.Y - 62), new Vector2(c.X - 4, c.Y - 56), 4, look.Tint(Color.Black));
        Raylib.DrawLineEx(new Vector2(c.X + 18, c.Y - 62), new Vector2(c.X + 4, c.Y - 56), 4, look.Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X - 10, c.Y - 50), 4, look.Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X + 10, c.Y - 50), 4, look.Tint(Color.Black));
        Raylib.DrawRectangle((int)c.X - 12, (int)c.Y - 36, 24, 5, look.Tint(new Color(70, 30, 30, 255)));
    }

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmIntentOps(Intent intent) => intent.Kind == IntentKind.Charge
        ? new[] { Gameplay.Op.Shout("Grrr...") }
        : new[] { Gameplay.Op.HitPlayer(intent.Value) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task ActAsync(GameplayAsync.IntentFx fx, Intent intent)
    {
        if (intent.Kind == IntentKind.Charge)
            await fx.Shout("Grrr...");
        else
            await fx.HitPlayer(intent.Value);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What each intent does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator IntentRoutine(GameplayYield.Foe self, Intent intent)
    {
        if (intent.Kind == IntentKind.Charge)
            yield return GameplayYield.Shout(self, "Grrr...");
        else
            yield return GameplayYield.HitPlayer(self, intent.Value);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackIntent(StateStack.Foe self, Intent intent) => intent.Kind switch
    {
        IntentKind.Charge => new StateStack.State[] { new StateStack.Shout(self, "Grrr...") },
        _ => new StateStack.State[] { new StateStack.HitPlayer(self, intent.Value) },
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildIntentTree() => BT.Selector(
        BT.Sequence(BT.IntentIs(IntentKind.Charge), BT.Shout("Grrr...")),
        BT.Sequence(BT.IntentIs(IntentKind.Attack), BT.HitPlayer()));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmIntent(Intent intent) => intent.Kind switch
    {
        IntentKind.Charge => [new ElmEffect.Shout("Grrr...")],
        _ => [new ElmEffect.Hit(intent.Value, ElmTo.Target)],
    };

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool ActImmediate(Intent intent) => intent.Kind == IntentKind.Charge
        ? GameplayImmediate.Shout("Grrr...")
        : GameplayImmediate.Hit(intent.Value);
}
