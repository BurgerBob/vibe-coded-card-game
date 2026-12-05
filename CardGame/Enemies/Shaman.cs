using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Gives Strength to every enemy, then attacks, and so on.</summary>
public class Shaman : Enemy
{
    public override string Name => "Shaman";
    public override int MinHp => 18;
    public override int MaxHpRoll => 22;

    public override Intent NextIntent(int turn, Random rng) =>
        turn % 2 == 0 ? new Intent(IntentKind.Buff, 2) : new Intent(IntentKind.Attack, 5);

    public override void DrawBody(Vector2 c, in EnemyLook look)
    {
        float glow = 0.6f + 0.4f * MathF.Sin(Game.Time * 4f);
        // Staff
        Raylib.DrawLineEx(new Vector2(c.X + 42, c.Y + 72), new Vector2(c.X + 48, c.Y - 60), 5, look.Tint(new Color(110, 75, 40, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 48, c.Y - 66), 14 * glow, look.Tint(new Color(120, 255, 160, 90)));
        Raylib.DrawCircleV(new Vector2(c.X + 48, c.Y - 66), 7, look.Tint(new Color(150, 255, 180, 255)));
        // Robe
        Raylib.DrawTriangle(new Vector2(c.X, c.Y - 30), new Vector2(c.X - 42, c.Y + 72), new Vector2(c.X + 42, c.Y + 72), look.Tint(new Color(190, 80, 50, 255)));
        Raylib.DrawTriangle(new Vector2(c.X, c.Y - 10), new Vector2(c.X - 20, c.Y + 72), new Vector2(c.X + 20, c.Y + 72), look.Tint(new Color(230, 170, 60, 255)));
        // Head and mask
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 42), 22, look.Tint(new Color(140, 100, 70, 255)));
        Raylib.DrawRectangle((int)c.X - 16, (int)c.Y - 54, 32, 26, look.Tint(new Color(235, 225, 200, 255)));
        Raylib.DrawRectangle((int)c.X - 11, (int)c.Y - 47, 7, 5, look.Tint(Color.Black));
        Raylib.DrawRectangle((int)c.X + 4, (int)c.Y - 47, 7, 5, look.Tint(Color.Black));
        // Feathers
        Raylib.DrawTriangle(new Vector2(c.X - 8, c.Y - 62), new Vector2(c.X - 18, c.Y - 90), new Vector2(c.X - 2, c.Y - 64), look.Tint(new Color(80, 200, 220, 255)));
        Raylib.DrawTriangle(new Vector2(c.X + 2, c.Y - 64), new Vector2(c.X + 18, c.Y - 92), new Vector2(c.X + 10, c.Y - 62), look.Tint(new Color(220, 70, 120, 255)));
    }

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmIntentOps(Intent intent) => intent.Kind == IntentKind.Buff
        ? new[] { Gameplay.Op.BuffAllEnemies(intent.Value) }
        : new[] { Gameplay.Op.HitPlayer(intent.Value) };

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task ActAsync(GameplayAsync.IntentFx fx, Intent intent)
    {
        if (intent.Kind == IntentKind.Buff)
            await fx.BuffAllies(intent.Value);
        else
            await fx.HitPlayer(intent.Value);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What each intent does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator IntentRoutine(GameplayYield.Foe self, Intent intent)
    {
        if (intent.Kind == IntentKind.Buff)
            yield return GameplayYield.ApplyToAllFoes(StatusKind.Strength, intent.Value, self);
        else
            yield return GameplayYield.HitPlayer(self, intent.Value);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackIntent(StateStack.Foe self, Intent intent) => intent.Kind switch
    {
        IntentKind.Buff => new StateStack.State[] { new StateStack.BuffEnemies(self, intent.Value) },
        _ => new StateStack.State[] { new StateStack.HitPlayer(self, intent.Value) },
    };

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildIntentTree() => BT.Selector(
        BT.Sequence(BT.IntentIs(IntentKind.Buff), BT.BuffAllEnemies()),
        BT.Sequence(BT.IntentIs(IntentKind.Attack), BT.HitPlayer()));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmIntent(Intent intent) => intent.Kind switch
    {
        IntentKind.Buff => [new ElmEffect.Apply(StatusKind.Strength, intent.Value, ElmTo.EveryEnemy)],
        _ => [new ElmEffect.Hit(intent.Value, ElmTo.Target)],
    };

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool ActImmediate(Intent intent) => intent.Kind == IntentKind.Buff
        ? GameplayImmediate.GainAllEnemies(StatusKind.Strength, intent.Value)
        : GameplayImmediate.Hit(intent.Value);
}
