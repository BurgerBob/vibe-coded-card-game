using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Weak but steady attacker. Every third turn, stabs twice.</summary>
public class Goblin : Enemy
{
    public override string Name => "Goblin";
    public override int MinHp => 20;
    public override int MaxHpRoll => 24;

    public override Intent NextIntent(int turn, Random rng) =>
        turn % 3 == 2 ? new Intent(IntentKind.Attack, 3, 2) : new Intent(IntentKind.Attack, rng.Next(5, 8));

    public override void DrawBody(Vector2 c, in EnemyLook look)
    {
        var skin = look.Tint(new Color(110, 170, 70, 255));
        var dark = look.Tint(new Color(60, 100, 40, 255));
        // Ears
        Raylib.DrawTriangle(new Vector2(c.X - 22, c.Y - 45), new Vector2(c.X - 55, c.Y - 60), new Vector2(c.X - 25, c.Y - 30), skin);
        Raylib.DrawTriangle(new Vector2(c.X + 22, c.Y - 45), new Vector2(c.X + 25, c.Y - 30), new Vector2(c.X + 55, c.Y - 60), skin);
        // Body and head
        Raylib.DrawEllipse((int)c.X, (int)c.Y + 25, 34, 42, look.Tint(new Color(120, 80, 50, 255)));
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 35), 28, skin);
        // Eyes
        Raylib.DrawCircleV(new Vector2(c.X - 10, c.Y - 38), 6, look.Tint(new Color(250, 220, 60, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 10, c.Y - 38), 6, look.Tint(new Color(250, 220, 60, 255)));
        Raylib.DrawCircleV(new Vector2(c.X - 11, c.Y - 38), 2.5f, look.Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X + 9, c.Y - 38), 2.5f, look.Tint(Color.Black));
        Raylib.DrawLineEx(new Vector2(c.X - 10, c.Y - 22), new Vector2(c.X + 10, c.Y - 22), 3, dark);
        // Dagger
        Raylib.DrawLineEx(new Vector2(c.X - 35, c.Y + 20), new Vector2(c.X - 60, c.Y - 10), 5, look.Tint(new Color(200, 200, 210, 255)));
        Raylib.DrawLineEx(new Vector2(c.X - 30, c.Y + 26), new Vector2(c.X - 38, c.Y + 16), 7, look.Tint(new Color(90, 60, 30, 255)));
    }

    // ===== StateMachine (Gameplay.cs) =====
    public override Gameplay.Op[] FsmIntentOps(Intent intent) =>
        Enumerable.Repeat(Gameplay.Op.HitPlayer(intent.Value), intent.Hits).ToArray();

    // ===== AwaitAsync (Gameplay_Await_Async.cs) =====
    public override async Task ActAsync(GameplayAsync.IntentFx fx, Intent intent)
    {
        // Attack (Value, Hits): stab Hits times
        for (int i = 0; i < intent.Hits; i++)
            await fx.HitPlayer(intent.Value);
    }

    // ===== IteratorYield (Gameplay_Iterator_Yield.cs) =====
    // What each intent does: a coroutine, one `yield return` per effect.
    public override System.Collections.IEnumerator IntentRoutine(GameplayYield.Foe self, Intent intent)
    {
        for (int i = 0; i < intent.Hits; i++)
            yield return GameplayYield.HitPlayer(self, intent.Value);
    }

    // ===== StateStack (Gameplay_State_Stack.cs) =====
    public override StateStack.State[] StackIntent(StateStack.Foe self, Intent intent) =>
        Enumerable.Range(0, intent.Hits).Select(_ => (StateStack.State)new StateStack.HitPlayer(self, intent.Value)).ToArray();

    // ===== BehaviorTree (Gameplay_Behavior_Tree.cs) =====
    public override BT.Node BuildIntentTree() =>
        BT.Sequence(BT.IntentIs(IntentKind.Attack), BT.Repeat(BT.IntentHits, BT.HitPlayer()));

    // ===== Elm (Gameplay_Elm.cs) =====
    public override ElmEffect[] ElmIntent(Intent intent) =>
        [.. Enumerable.Repeat<ElmEffect>(new ElmEffect.Hit(intent.Value, ElmTo.Target), intent.Hits)];

    // ===== Immediate (Gameplay_Immediate.cs) =====
    public override bool ActImmediate(Intent intent)
    {
        for (int i = 0; i < intent.Hits; i++)
            if (!GameplayImmediate.Hit(intent.Value))
                return false;
        return true;
    }
}
