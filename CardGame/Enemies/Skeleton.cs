using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Alternates a solid attack and raising its shield.</summary>
public class Skeleton : Enemy
{
    public override string Name => "Skeleton";
    public override int MinHp => 30;
    public override int MaxHpRoll => 34;

    public override void ChooseIntent(Random rng)
    {
        IntentHits = 1;
        if (Turn % 2 == 0)
        {
            Intent = IntentKind.Attack;
            IntentValue = 8;
        }
        else
        {
            Intent = IntentKind.Defend;
            IntentValue = 7;
        }
    }

    public override void ExecuteIntent()
    {
        if (Intent == IntentKind.Attack)
            Gameplay.EnemyAttack(this, IntentValue);
        else
            Gameplay.EnemyBlock(this, IntentValue);
    }

    public override void DrawBody(Vector2 c)
    {
        var bone = Tint(new Color(225, 220, 200, 255));
        var hole = Tint(new Color(30, 25, 30, 255));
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
        Raylib.DrawCircleV(new Vector2(c.X - 10, c.Y - 47), 2, Tint(new Color(255, 80, 60, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 10, c.Y - 47), 2, Tint(new Color(255, 80, 60, 255)));
        // Shield, raised higher when defending
        float shieldY = Intent == IntentKind.Defend ? c.Y - 10 : c.Y + 15;
        Raylib.DrawRectangle((int)c.X - 62, (int)shieldY, 34, 46, Tint(new Color(120, 80, 45, 255)));
        Raylib.DrawRectangleLines((int)c.X - 62, (int)shieldY, 34, 46, Tint(new Color(170, 170, 180, 255)));
    }
}
