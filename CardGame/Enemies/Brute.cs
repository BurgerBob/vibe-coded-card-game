using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Slow and dangerous: charges for one turn, then smashes hard.</summary>
public class Brute : Enemy
{
    public override string Name => "Brute";
    public override int MinHp => 40;
    public override int MaxHpRoll => 44;

    public override void ChooseIntent(Random rng)
    {
        IntentHits = 1;
        if (Turn % 2 == 0)
        {
            Intent = IntentKind.Charge;
            IntentValue = 0;
        }
        else
        {
            Intent = IntentKind.Attack;
            IntentValue = 18;
        }
    }

    public override void ExecuteIntent()
    {
        if (Intent == IntentKind.Charge)
            Gameplay.Say(this, "Grrr...");
        else
            Gameplay.EnemyAttack(this, IntentValue);
    }

    public override void DrawBody(Vector2 c)
    {
        var skin = Tint(new Color(150, 110, 90, 255));
        // Red aura while charging
        if (Intent == IntentKind.Charge && !Dead)
        {
            float pulse = 0.5f + 0.5f * MathF.Sin(Gameplay.Time * 6f);
            Raylib.DrawCircleV(c, 80 + pulse * 10, Tint(new Color(255, 40, 30, (int)(40 + pulse * 40))));
        }
        // Arms
        Raylib.DrawCircleV(new Vector2(c.X - 62, c.Y + 5), 22, skin);
        Raylib.DrawCircleV(new Vector2(c.X + 62, c.Y + 5), 22, skin);
        Raylib.DrawCircleV(new Vector2(c.X - 66, c.Y + 40), 18, skin);
        Raylib.DrawCircleV(new Vector2(c.X + 66, c.Y + 40), 18, skin);
        // Torso
        Raylib.DrawRectangleRounded(new Rectangle(c.X - 52, c.Y - 30, 104, 100), 0.4f, 8, Tint(new Color(110, 75, 55, 255)));
        Raylib.DrawRectangle((int)c.X - 52, (int)c.Y + 35, 104, 12, Tint(new Color(60, 40, 30, 255)));
        // Head
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 50), 28, skin);
        Raylib.DrawLineEx(new Vector2(c.X - 18, c.Y - 62), new Vector2(c.X - 4, c.Y - 56), 4, Tint(Color.Black));
        Raylib.DrawLineEx(new Vector2(c.X + 18, c.Y - 62), new Vector2(c.X + 4, c.Y - 56), 4, Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X - 10, c.Y - 50), 4, Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X + 10, c.Y - 50), 4, Tint(Color.Black));
        Raylib.DrawRectangle((int)c.X - 12, (int)c.Y - 36, 24, 5, Tint(new Color(70, 30, 30, 255)));
    }
}
