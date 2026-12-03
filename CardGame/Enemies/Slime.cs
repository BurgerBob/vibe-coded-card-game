using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>Alternates a sticky hit that applies Weak and a plain attack.</summary>
public class Slime : Enemy
{
    public override string Name => "Slime";
    public override int MinHp => 26;
    public override int MaxHpRoll => 30;

    public override void ChooseIntent(Random rng)
    {
        IntentHits = 1;
        if (Turn % 2 == 0)
        {
            Intent = IntentKind.AttackDebuff;
            IntentValue = 4;
        }
        else
        {
            Intent = IntentKind.Attack;
            IntentValue = 7;
        }
    }

    public override void ExecuteIntent()
    {
        Gameplay.EnemyAttack(this, IntentValue);
        if (Intent == IntentKind.AttackDebuff)
            Gameplay.ApplyToPlayer(StatusKind.Weak, 1);
    }

    public override void DrawBody(Vector2 c)
    {
        float squish = MathF.Sin(Gameplay.Time * 3f) * 4f;
        var body = Tint(new Color(150, 90, 200, 230));
        Raylib.DrawEllipse((int)c.X, (int)(c.Y + 35), 62 + squish, 38 - squish * 0.5f, body);
        Raylib.DrawCircleV(new Vector2(c.X, c.Y + 12 + squish * 0.5f), 42 - squish * 0.3f, body);
        Raylib.DrawCircleV(new Vector2(c.X - 16, c.Y - 4), 10, Tint(new Color(220, 190, 250, 160)));
        // Eyes
        Raylib.DrawCircleV(new Vector2(c.X - 15, c.Y + 12), 9, Tint(Color.White));
        Raylib.DrawCircleV(new Vector2(c.X + 15, c.Y + 12), 9, Tint(Color.White));
        Raylib.DrawCircleV(new Vector2(c.X - 17, c.Y + 14), 4, Tint(Color.Black));
        Raylib.DrawCircleV(new Vector2(c.X + 13, c.Y + 14), 4, Tint(Color.Black));
    }
}
