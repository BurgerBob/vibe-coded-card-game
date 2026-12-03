using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Gives Strength to every enemy, then attacks, and so on.</summary>
public class Shaman : Enemy
{
    public override string Name => "Shaman";
    public override int MinHp => 18;
    public override int MaxHpRoll => 22;

    public override void ChooseIntent(Random rng)
    {
        IntentHits = 1;
        if (Turn % 2 == 0)
        {
            Intent = IntentKind.Buff;
            IntentValue = 2;
        }
        else
        {
            Intent = IntentKind.Attack;
            IntentValue = 5;
        }
    }

    public override void ExecuteIntent()
    {
        if (Intent == IntentKind.Buff)
            Gameplay.BuffAllEnemies(StatusKind.Strength, IntentValue);
        else
            Gameplay.EnemyAttack(this, IntentValue);
    }

    public override void DrawBody(Vector2 c)
    {
        float glow = 0.6f + 0.4f * MathF.Sin(Gameplay.Time * 4f);
        // Staff
        Raylib.DrawLineEx(new Vector2(c.X + 42, c.Y + 72), new Vector2(c.X + 48, c.Y - 60), 5, Tint(new Color(110, 75, 40, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 48, c.Y - 66), 14 * glow, Tint(new Color(120, 255, 160, 90)));
        Raylib.DrawCircleV(new Vector2(c.X + 48, c.Y - 66), 7, Tint(new Color(150, 255, 180, 255)));
        // Robe
        Raylib.DrawTriangle(new Vector2(c.X, c.Y - 30), new Vector2(c.X - 42, c.Y + 72), new Vector2(c.X + 42, c.Y + 72), Tint(new Color(190, 80, 50, 255)));
        Raylib.DrawTriangle(new Vector2(c.X, c.Y - 10), new Vector2(c.X - 20, c.Y + 72), new Vector2(c.X + 20, c.Y + 72), Tint(new Color(230, 170, 60, 255)));
        // Head and mask
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 42), 22, Tint(new Color(140, 100, 70, 255)));
        Raylib.DrawRectangle((int)c.X - 16, (int)c.Y - 54, 32, 26, Tint(new Color(235, 225, 200, 255)));
        Raylib.DrawRectangle((int)c.X - 11, (int)c.Y - 47, 7, 5, Tint(Color.Black));
        Raylib.DrawRectangle((int)c.X + 4, (int)c.Y - 47, 7, 5, Tint(Color.Black));
        // Feathers
        Raylib.DrawTriangle(new Vector2(c.X - 8, c.Y - 62), new Vector2(c.X - 18, c.Y - 90), new Vector2(c.X - 2, c.Y - 64), Tint(new Color(80, 200, 220, 255)));
        Raylib.DrawTriangle(new Vector2(c.X + 2, c.Y - 64), new Vector2(c.X + 18, c.Y - 92), new Vector2(c.X + 10, c.Y - 62), Tint(new Color(220, 70, 120, 255)));
    }
}
