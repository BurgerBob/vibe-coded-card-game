using System.Numerics;
using Raylib_cs;

namespace CardGame;

public class FloatingText
{
    public Vector2 Pos;
    public string Text = "";
    public Color Color;
    public float Size;
    public float Time;
    public float Life = 1.1f;
}

/// <summary>
/// Drawing shared by both gameplay implementations. Pure functions: they
/// draw what they are given and keep no game state.
/// </summary>
public static class Visuals
{
    // ---- Layout ---------------------------------------------------------
    public const int ScreenW = Game.ScreenW, ScreenH = Game.ScreenH;
    public const float CardW = 140, CardH = 190, HoverScale = 1.25f;
    public static readonly Vector2 PlayerHome = new(260, 330);
    public static readonly Vector2 DrawPilePos = new(70, 640);
    public static readonly Vector2 DiscardPilePos = new(1210, 640);
    public static readonly Vector2 PlayPos = new(640, 320);
    public static readonly Vector2 EnergyPos = new(120, 520);
    public static readonly Rectangle EndTurnButton = new(1070, 505, 160, 52);
    static readonly Color Background = new(28, 24, 38, 255);

    // ---- Window fit (set by Program each frame) ---------------------------
    public static float ViewScale = 1f;
    public static Vector2 ViewOffset = Vector2.Zero;

    static Font font;

    public static void LoadFont()
    {
        // A nicer font if Windows has it, else raylib's default font.
        const string fontPath = "C:/Windows/Fonts/segoeuib.ttf";
        font = File.Exists(fontPath) ? Raylib.LoadFontEx(fontPath, 64, null, 0) : Raylib.GetFontDefault();
        Raylib.SetTextureFilter(font.Texture, TextureFilter.Bilinear);
    }

    // ---- Math -------------------------------------------------------------

    public static float Damp(float a, float b, float speed, float dt) => a + (b - a) * (1 - MathF.Exp(-speed * dt));
    public static Vector2 Damp(Vector2 a, Vector2 b, float speed, float dt) => a + (b - a) * (1 - MathF.Exp(-speed * dt));
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static float EaseOutBack(float t) { t = Math.Clamp(t, 0, 1); const float c = 1.7f; return 1 + (c + 1) * MathF.Pow(t - 1, 3) + c * MathF.Pow(t - 1, 2); }
    public static float EaseInOut(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    public static float EaseOut(float t) { t = Math.Clamp(t, 0, 1); return 1 - (1 - t) * (1 - t); }
    public static float EaseIn(float t) { t = Math.Clamp(t, 0, 1); return t * t; }

    public static Vector2 Rotate(Vector2 v, float deg)
    {
        float r = deg * MathF.PI / 180f;
        float cs = MathF.Cos(r), sn = MathF.Sin(r);
        return new Vector2(v.X * cs - v.Y * sn, v.X * sn + v.Y * cs);
    }

    public static Vector2 Bezier(Vector2 a, Vector2 c, Vector2 b, float t)
    {
        float u = 1 - t;
        return u * u * a + 2 * u * t * c + t * t * b;
    }

    // ---- Hand layout and hit tests ----------------------------------------

    public static (Vector2 pos, float rot) HandLayout(int i, int n)
    {
        float spacing = Math.Min(CardW + 8, 780f / Math.Max(1, n));
        float off = i - (n - 1) / 2f;
        return (new Vector2(640 + off * spacing, 622 + off * off * 3f), off * 3.5f);
    }

    /// <summary>Index of the hand card under the mouse, or -1. The rightmost card wins (it is drawn on top).</summary>
    public static int HandCardAt(Vector2 mouse, int handCount)
    {
        for (int i = handCount - 1; i >= 0; i--)
        {
            var (p, _) = HandLayout(i, handCount);
            var r = new Rectangle(p.X - CardW / 2, p.Y - CardH / 2 - 20, CardW, CardH + 20);
            if (Raylib.CheckCollisionPointRec(mouse, r))
                return i;
        }
        return -1;
    }

    public static Enemy? EnemyAt(Vector2 mouse, List<Enemy> enemies)
    {
        Enemy? found = null;
        foreach (var e in enemies)
        {
            if (e.Dead) continue;
            var r = new Rectangle(e.Home.X - 75, e.Home.Y - 100, 150, 190);
            if (Raylib.CheckCollisionPointRec(mouse, r))
                found = e;
        }
        return found;
    }

    /// <summary>Hand cards glide to their slot; the raised one (hovered or selected) goes up and grows.</summary>
    public static void AnimateHand(List<Card> hand, int raised, float dt)
    {
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            var (p, rot) = HandLayout(i, hand.Count);
            float scale = 1f;
            if (i == raised)
            {
                p.Y = ScreenH - CardH * HoverScale / 2 - 12;
                rot = 0;
                scale = HoverScale;
            }
            c.Pos = Damp(c.Pos, p, 14, dt);
            c.Rot = Damp(c.Rot, rot, 14, dt);
            c.Scale = Damp(c.Scale, scale, 14, dt);
            c.Shake = Math.Max(0, c.Shake - dt * 2.5f);
        }
    }

    // ---- Frame --------------------------------------------------------------

    /// <summary>Starts drawing the game world (scaled to the window, with screen shake).</summary>
    public static void BeginWorld(float screenShake)
    {
        var shake = new Vector2(
            (float)(Game.Rng.NextDouble() * 2 - 1) * screenShake,
            (float)(Game.Rng.NextDouble() * 2 - 1) * screenShake);
        Raylib.BeginMode2D(new Camera2D { Offset = ViewOffset + shake * ViewScale, Target = Vector2.Zero, Rotation = 0, Zoom = ViewScale });
    }

    public static void EndWorld() => Raylib.EndMode2D();

    /// <summary>Starts drawing screen overlays (scaled to the window, no shake).</summary>
    public static void BeginScreen() =>
        Raylib.BeginMode2D(new Camera2D { Offset = ViewOffset, Target = Vector2.Zero, Rotation = 0, Zoom = ViewScale });

    public static void EndScreen() => Raylib.EndMode2D();

    // ---- Scene --------------------------------------------------------------

    public static void DrawBackground()
    {
        // Larger than the screen so the screen shake never shows the edges.
        Raylib.DrawRectangle(-50, -50, ScreenW + 100, ScreenH + 100, Background);
        Raylib.DrawRectangleGradientV(-50, -50, ScreenW + 100, 470, new Color(40, 34, 60, 255), new Color(70, 50, 70, 255));
        Raylib.DrawRectangleGradientV(-50, 420, ScreenW + 100, 350, new Color(50, 38, 45, 255), new Color(25, 20, 28, 255));
        for (int i = 0; i < 7; i++)
        {
            float x = 60 + i * 195;
            Raylib.DrawRectangle((int)x, 90, 40, 330, new Color(55, 46, 75, 255));
            Raylib.DrawRectangle((int)x - 8, 80, 56, 16, new Color(62, 52, 85, 255));
        }
        Raylib.DrawRectangle(-50, 418, ScreenW + 100, 4, new Color(90, 70, 90, 255));
    }

    static void DrawShadow(Vector2 home, float alpha, float width = 60)
    {
        Raylib.DrawEllipse((int)home.X, (int)home.Y + 78, width, 12, Raylib.Fade(Color.Black, 0.35f * alpha));
    }

    public static void DrawPlayer(int hp, int maxHp, float displayHp, int block, int strength, int weak, int vulnerable,
                                  float flash, float hitShake, float lungeT)
    {
        float lunge = lungeT > 0 ? MathF.Sin(lungeT * MathF.PI) * 55 : 0;
        float shake = MathF.Sin(Game.Time * 60) * hitShake * 7;
        float bob = MathF.Sin(Game.Time * 2) * 3;
        var c = PlayerHome + new Vector2(lunge + shake, bob);
        DrawShadow(PlayerHome, 1);

        Color Tint(Color col)
        {
            float f = Math.Clamp(flash, 0, 1);
            if (hp <= 0) col = new Color((byte)(col.R / 2), (byte)(col.G / 2), (byte)(col.B / 2), col.A);
            return new Color((byte)(col.R + (255 - col.R) * f), (byte)(col.G * (1 - f * 0.6f)), (byte)(col.B * (1 - f * 0.6f)), col.A);
        }

        // Cape
        Raylib.DrawTriangle(new Vector2(c.X - 10, c.Y - 30), new Vector2(c.X - 45, c.Y + 60), new Vector2(c.X + 5, c.Y + 50), Tint(new Color(150, 40, 50, 255)));
        // Legs
        Raylib.DrawRectangle((int)c.X - 20, (int)c.Y + 30, 14, 45, Tint(new Color(60, 60, 80, 255)));
        Raylib.DrawRectangle((int)c.X + 4, (int)c.Y + 30, 14, 45, Tint(new Color(60, 60, 80, 255)));
        // Body
        Raylib.DrawRectangleRounded(new Rectangle(c.X - 28, c.Y - 35, 56, 72), 0.3f, 6, Tint(new Color(70, 110, 180, 255)));
        Raylib.DrawRectangle((int)c.X - 28, (int)c.Y + 15, 56, 8, Tint(new Color(110, 80, 40, 255)));
        // Head
        Raylib.DrawCircleV(new Vector2(c.X, c.Y - 55), 22, Tint(new Color(235, 195, 160, 255)));
        Raylib.DrawCircleV(new Vector2(c.X + 8, c.Y - 57), 3, Tint(Color.Black));
        Raylib.DrawRectangle((int)c.X - 24, (int)c.Y - 80, 48, 16, Tint(new Color(110, 70, 40, 255)));
        // Sword
        float swing = lungeT > 0 ? MathF.Sin(lungeT * MathF.PI) * 1.2f : 0;
        var hilt = new Vector2(c.X + 34, c.Y);
        var tip = hilt + new Vector2(MathF.Sin(0.5f + swing) * 75, -MathF.Cos(0.5f + swing) * 75);
        Raylib.DrawLineEx(hilt, tip, 6, Tint(new Color(210, 215, 230, 255)));
        Raylib.DrawCircleV(hilt, 6, Tint(new Color(200, 160, 60, 255)));

        DrawHealthBar(new Vector2(PlayerHome.X, PlayerHome.Y + 100), hp, maxHp, displayHp, block, 1);
        DrawStatuses(new Vector2(PlayerHome.X, PlayerHome.Y + 128), strength, weak, vulnerable, 1);
    }

    /// <param name="intentDamage">Damage of the intent after Strength / Weak / Vulnerable (attacks only).</param>
    public static void DrawEnemy(Enemy e, int index, bool targeted, int intentDamage)
    {
        if (e.DeathT >= 1) return;
        float alpha = Math.Clamp(e.SpawnT, 0, 1) * (1 - e.DeathT);
        float drop = (1 - EaseOutBack(e.SpawnT)) * -80;
        float lungeAmount = e.LungeT > 0 ? MathF.Sin(e.LungeT * MathF.PI) : 0;
        var lunge = e.IsAttacking ? new Vector2(-70 * lungeAmount, 0) : new Vector2(0, -25 * lungeAmount);
        float shake = MathF.Sin(Game.Time * 60) * e.HitShake * 9;
        float bob = MathF.Sin(Game.Time * 2.2f + index * 1.7f) * 4;
        var center = e.Home + new Vector2(shake, drop + bob + e.DeathT * 30) + lunge;

        DrawShadow(e.Home, alpha * Math.Clamp(e.SpawnT, 0, 1));

        // Targeting reticle
        if (targeted)
        {
            float pulse = 1 + MathF.Sin(Game.Time * 8) * 0.05f;
            float w = 80 * pulse, h = 100 * pulse;
            var col = new Color(255, 90, 80, 255);
            foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            {
                var corner = new Vector2(e.Home.X + sx * w, e.Home.Y + sy * h);
                Raylib.DrawLineEx(corner, corner - new Vector2(sx * 22, 0), 4, col);
                Raylib.DrawLineEx(corner, corner - new Vector2(0, sy * 22), 4, col);
            }
        }

        e.DrawBody(center);

        if (e.Dead) return;
        DrawText(e.Name, e.Home + new Vector2(0, 88), 20, Raylib.Fade(Color.White, alpha * 0.8f));
        DrawHealthBar(e.Home + new Vector2(0, 112), e.Hp, e.MaxHp, e.DisplayHp, e.Block, alpha);
        DrawStatuses(e.Home + new Vector2(0, 140), e.Strength, e.Weak, e.Vulnerable, alpha);
        DrawIntent(e, alpha, intentDamage);
    }

    static void DrawIntent(Enemy e, float alpha, int damage)
    {
        var pos = e.Home + new Vector2(0, -125 + MathF.Sin(Game.Time * 3 + e.Home.X) * 5);
        float scale = 1 + e.IntentPop * 0.5f;
        string text;
        Color col;
        switch (e.Intent)
        {
            case IntentKind.Attack:
                text = e.IntentHits > 1 ? $"ATK {damage}x{e.IntentHits}" : $"ATK {damage}";
                col = new Color(220, 60, 60, 255);
                break;
            case IntentKind.AttackDebuff:
                text = $"ATK {damage} +Weak";
                col = new Color(190, 70, 160, 255);
                break;
            case IntentKind.Defend:
                text = $"DEF {e.IntentValue}";
                col = new Color(70, 130, 220, 255);
                break;
            case IntentKind.Buff:
                text = $"BUFF +{e.IntentValue} STR";
                col = new Color(70, 170, 90, 255);
                break;
            default:
                text = "Charging...";
                col = new Color(200, 160, 40, 255);
                break;
        }
        float size = 20 * scale;
        var ts = Raylib.MeasureTextEx(font, text, size, 1);
        var r = new Rectangle(pos.X - ts.X / 2 - 10, pos.Y - ts.Y / 2 - 4, ts.X + 20, ts.Y + 8);
        Raylib.DrawRectangleRounded(r, 0.5f, 8, Raylib.Fade(col, alpha));
        DrawText(text, pos, size, Raylib.Fade(Color.White, alpha));
    }

    public static void DrawHealthBar(Vector2 center, int hp, int max, float displayHp, int block, float alpha)
    {
        const float w = 140, h = 16;
        var r = new Rectangle(center.X - w / 2, center.Y - h / 2, w, h);
        var outline = block > 0 ? new Color(110, 170, 255, 255) : new Color(15, 10, 15, 255);
        Raylib.DrawRectangleRounded(new Rectangle(r.X - 3, r.Y - 3, w + 6, h + 6), 0.5f, 6, Raylib.Fade(outline, alpha));
        Raylib.DrawRectangleRounded(r, 0.5f, 6, Raylib.Fade(new Color(50, 20, 25, 255), alpha));
        float lag = Math.Clamp(displayHp / max, 0, 1);
        float real = Math.Clamp((float)hp / max, 0, 1);
        if (lag > 0.01f)
            Raylib.DrawRectangleRounded(new Rectangle(r.X, r.Y, w * lag, h), 0.5f, 6, Raylib.Fade(new Color(250, 220, 120, 255), alpha));
        if (real > 0.01f)
            Raylib.DrawRectangleRounded(new Rectangle(r.X, r.Y, w * real, h), 0.5f, 6, Raylib.Fade(new Color(200, 40, 50, 255), alpha));
        DrawText($"{hp}/{max}", center, 16, Raylib.Fade(Color.White, alpha));
        if (block > 0)
        {
            var b = new Vector2(r.X - 14, center.Y);
            Raylib.DrawCircleV(b, 16, Raylib.Fade(new Color(60, 110, 200, 255), alpha));
            Raylib.DrawCircleLinesV(b, 16, Raylib.Fade(new Color(180, 210, 255, 255), alpha));
            DrawText(block.ToString(), b, 18, Raylib.Fade(Color.White, alpha));
        }
    }

    public static void DrawStatuses(Vector2 center, int strength, int weak, int vulnerable, float alpha)
    {
        var tags = new List<(string, Color)>();
        if (strength != 0) tags.Add(($"STR {strength}", StatusColor(StatusKind.Strength)));
        if (weak > 0) tags.Add(($"WEAK {weak}", StatusColor(StatusKind.Weak)));
        if (vulnerable > 0) tags.Add(($"VULN {vulnerable}", StatusColor(StatusKind.Vulnerable)));
        if (tags.Count == 0) return;
        const float size = 15;
        float total = tags.Sum(t => Raylib.MeasureTextEx(font, t.Item1, size, 1).X + 14) + (tags.Count - 1) * 4;
        float x = center.X - total / 2;
        foreach (var (text, col) in tags)
        {
            float tw = Raylib.MeasureTextEx(font, text, size, 1).X + 14;
            Raylib.DrawRectangleRounded(new Rectangle(x, center.Y - 10, tw, 20), 0.5f, 6, Raylib.Fade(col, alpha));
            DrawText(text, new Vector2(x + tw / 2, center.Y), size, Raylib.Fade(Color.White, alpha));
            x += tw + 4;
        }
    }

    public static Color StatusColor(StatusKind s) => s switch
    {
        StatusKind.Strength => new Color(200, 70, 60, 255),
        StatusKind.Weak => new Color(120, 90, 170, 255),
        _ => new Color(200, 120, 40, 255),
    };

    // ---- HUD ----------------------------------------------------------------

    public static void DrawPiles(int drawCount, int discardCount, float drawPulse, float discardPulse)
    {
        DrawPile(DrawPilePos, drawCount, "Draw", new Color(60, 80, 140, 255), drawPulse);
        DrawPile(DiscardPilePos, discardCount, "Discard", new Color(90, 70, 80, 255), discardPulse);
    }

    static void DrawPile(Vector2 pos, int count, string label, Color col, float pulse)
    {
        float s = 1 + pulse * 0.15f;
        float w = 62 * s, h = 84 * s;
        for (int i = 2; i >= 0; i--)
        {
            var r = new Rectangle(pos.X - w / 2 + i * 3, pos.Y - h / 2 - i * 3, w, h);
            Raylib.DrawRectangleRounded(r, 0.15f, 6, new Color(20, 15, 25, 255));
            Raylib.DrawRectangleRounded(new Rectangle(r.X + 3, r.Y + 3, w - 6, h - 6), 0.15f, 6, col);
        }
        DrawText(Math.Max(0, count).ToString(), pos, 30 * s, Color.White);
        DrawText(label, pos + new Vector2(0, 58), 18, new Color(220, 210, 230, 255));
    }

    public static void DrawEnergy(int energy, int maxEnergy, float pulse)
    {
        float s = 1 + pulse * 0.25f;
        float glow = 0.5f + 0.5f * MathF.Sin(Game.Time * 3);
        Raylib.DrawCircleV(EnergyPos, 44 * s, new Color(255, 170, 50, (int)(30 + glow * 30)));
        Raylib.DrawCircleV(EnergyPos, 36 * s, new Color(60, 30, 20, 255));
        Raylib.DrawCircleV(EnergyPos, 32 * s, energy > 0 ? new Color(240, 140, 40, 255) : new Color(110, 80, 60, 255));
        DrawText($"{energy}/{maxEnergy}", EnergyPos, 30 * s, Color.White);
    }

    /// <param name="glow">Pulse to tell the player nothing else can be played.</param>
    public static void DrawEndTurnButton(bool enabled, bool hovered, bool glow)
    {
        var r = EndTurnButton;
        if (hovered)
            r = new Rectangle(r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8);
        if (glow)
        {
            float g = 0.5f + 0.5f * MathF.Sin(Game.Time * 6);
            Raylib.DrawRectangleRounded(new Rectangle(r.X - 8, r.Y - 8, r.Width + 16, r.Height + 16), 0.4f, 8, new Color(255, 220, 100, (int)(40 + g * 80)));
        }
        Raylib.DrawRectangleRounded(new Rectangle(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6), 0.4f, 8, new Color(20, 15, 20, 255));
        var col = !enabled ? new Color(90, 85, 90, 255) : hovered ? new Color(240, 190, 80, 255) : new Color(200, 150, 50, 255);
        Raylib.DrawRectangleRounded(r, 0.4f, 8, col);
        DrawText("End Turn", new Vector2(r.X + r.Width / 2, r.Y + r.Height / 2), 26, enabled ? Color.White : new Color(170, 165, 170, 255));
        DrawText("(E)", new Vector2(r.X + r.Width / 2, r.Y + r.Height + 14), 15, new Color(180, 170, 190, 255));
    }

    public static void DrawTopInfo(int combat, int turn, int deckSize, bool targeting)
    {
        DrawTextLeft($"Combat {combat}   Turn {Math.Max(1, turn)}   Deck {deckSize}", new Vector2(16, 12), 20, new Color(210, 200, 220, 255));
        if (targeting)
            DrawText("Click an enemy  -  right click to cancel", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
    }

    /// <summary>Small label in the top right corner: which gameplay implementation runs.</summary>
    public static void DrawImplementationLabel(string name)
    {
        string text = $"{name}  (F1 to switch)";
        var ts = Raylib.MeasureTextEx(font, text, 16, 1);
        DrawTextLeft(text, new Vector2(ScreenW - ts.X - 16, 14), 16, new Color(170, 160, 190, 255));
    }

    // ---- Cards --------------------------------------------------------------

    /// <summary>Draws the hand (raised card last, on top) and the cards flying to the discard pile.</summary>
    public static void DrawHand(List<Card> hand, int raised, IEnumerable<Card> flying, Func<Card, bool> playable, int energy)
    {
        foreach (var c in flying)
            DrawCard(c, 1, false, energy);
        for (int i = 0; i < hand.Count; i++)
            if (i != raised)
                DrawCard(hand[i], 1, playable(hand[i]), energy);
        if (raised >= 0 && raised < hand.Count)
            DrawCard(hand[raised], 1, playable(hand[raised]), energy);
    }

    /// <summary>Draws a rectangle of size (w, h) whose center is at local offset (lx, ly) from the card center, rotated with the card.</summary>
    static void CardRect(Vector2 pos, float rot, float lx, float ly, float w, float h, Color col)
    {
        Raylib.DrawRectanglePro(new Rectangle(pos.X, pos.Y, w, h), new Vector2(w / 2 - lx, h / 2 - ly), rot, col);
    }

    static void CardText(Vector2 pos, float rot, float lx, float ly, string text, float size, Color col)
    {
        var ts = Raylib.MeasureTextEx(font, text, size, 1);
        Raylib.DrawTextPro(font, text, pos, new Vector2(ts.X / 2 - lx, ts.Y / 2 - ly), rot, size, 1, col);
    }

    public static void DrawCard(Card c, float alpha, bool glow, int energy)
    {
        float s = c.Scale;
        float rot = c.Rot;
        var pos = c.Pos + new Vector2(MathF.Sin(Game.Time * 70) * c.Shake * 10, 0);
        float w = CardW * s, h = CardH * s;
        bool attack = c.Kind == CardKind.Attack;
        var frame = attack ? new Color(150, 50, 45, 255) : new Color(45, 85, 150, 255);
        var inner = attack ? new Color(90, 35, 35, 255) : new Color(30, 50, 90, 255);
        Color F(Color col) => Raylib.Fade(col, alpha * col.A / 255f);

        // Shadow and glow
        CardRect(pos + new Vector2(5, 8), rot, 0, 0, w, h, F(new Color(0, 0, 0, 90)));
        if (glow)
        {
            float g = 0.6f + 0.4f * MathF.Sin(Game.Time * 5);
            CardRect(pos, rot, 0, 0, w + 10 * s, h + 10 * s, F(new Color(120, 255, 150, (int)(90 + 80 * g))));
        }
        // Body
        CardRect(pos, rot, 0, 0, w, h, F(new Color(25, 20, 25, 255)));
        CardRect(pos, rot, 0, 0, w - 6 * s, h - 6 * s, F(frame));
        CardRect(pos, rot, 0, h * 0.24f, w - 18 * s, h * 0.42f, F(new Color(240, 230, 210, 255)));
        // Art
        CardRect(pos, rot, 0, -h * 0.14f, w - 22 * s, h * 0.3f, F(inner));
        DrawCardIcon(pos, rot, new Vector2(0, -h * 0.14f), s, attack, alpha);
        // Name
        CardText(pos, rot, 0, -h * 0.39f, c.Name, 17 * s, F(Color.White));
        // Type
        CardRect(pos, rot, 0, h * 0.02f, w * 0.5f, 16 * s, F(new Color(20, 15, 20, 200)));
        CardText(pos, rot, 0, h * 0.02f, attack ? "Attack" : "Skill", 12 * s, F(new Color(230, 220, 200, 255)));
        // Description, word-wrapped
        var lines = Wrap(c.Description, 14 * s, w - 26 * s);
        float lineH = 16 * s;
        float startY = h * 0.26f - (lines.Count - 1) * lineH / 2;
        for (int i = 0; i < lines.Count; i++)
            CardText(pos, rot, 0, startY + i * lineH, lines[i], 14 * s, F(new Color(40, 30, 30, 255)));
        // Cost
        var costPos = pos + Rotate(new Vector2(-w / 2 + 12 * s, -h / 2 + 12 * s), rot);
        Raylib.DrawCircleV(costPos, 16 * s, F(new Color(25, 20, 25, 255)));
        Raylib.DrawCircleV(costPos, 13 * s, F(new Color(240, 150, 40, 255)));
        var costCol = c.Cost > energy ? new Color(255, 90, 90, 255) : Color.White;
        DrawText(c.Cost.ToString(), costPos, 20 * s, F(costCol));
    }

    static void DrawCardIcon(Vector2 pos, float rot, Vector2 local, float s, bool attack, float alpha)
    {
        Vector2 P(float x, float y) => pos + Rotate(local + new Vector2(x * s, y * s), rot);
        var light = Raylib.Fade(new Color(230, 230, 240, 255), alpha);
        var gold = Raylib.Fade(new Color(220, 170, 60, 255), alpha);
        if (attack)
        {
            // Crossed swords
            Raylib.DrawLineEx(P(-20, 20), P(20, -20), 5 * s, light);
            Raylib.DrawLineEx(P(20, 20), P(-20, -20), 5 * s, light);
            Raylib.DrawLineEx(P(-24, 10), P(-10, 24), 5 * s, gold);
            Raylib.DrawLineEx(P(24, 10), P(10, 24), 5 * s, gold);
        }
        else
        {
            // Shield
            Raylib.DrawCircleV(P(0, -4), 20 * s, light);
            Raylib.DrawTriangle(P(-20, -2), P(0, 24), P(20, -2), light);
            Raylib.DrawCircleV(P(0, -2), 8 * s, gold);
        }
    }

    static List<string> Wrap(string text, float size, float maxWidth)
    {
        var lines = new List<string>();
        string current = "";
        foreach (var word in text.Split(' '))
        {
            string attempt = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && Raylib.MeasureTextEx(font, attempt, size, 1).X > maxWidth)
            {
                lines.Add(current);
                current = word;
            }
            else
                current = attempt;
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    public static void DrawTargetingArrow(Vector2 start, Vector2 end, bool onEnemy)
    {
        var control = new Vector2((start.X + end.X) / 2, Math.Min(start.Y, end.Y) - 140);
        var col = onEnemy ? new Color(255, 80, 70, 255) : new Color(240, 230, 220, 255);
        const int dots = 18;
        for (int i = 0; i < dots; i++)
        {
            float t = (i + (Game.Time * 3 % 1)) / dots;
            var p = Bezier(start, control, end, t);
            Raylib.DrawCircleV(p, 3 + t * 6, Raylib.Fade(col, 0.5f + t * 0.5f));
        }
        var d = end - Bezier(start, control, end, 0.95f);
        if (d.LengthSquared() < 0.01f) return;
        var dir = Vector2.Normalize(d);
        var side = new Vector2(-dir.Y, dir.X);
        var tip = end + dir * 10;
        var a = end - dir * 18 + side * 14;
        var b = end - dir * 18 - side * 14;
        Raylib.DrawTriangle(tip, a, b, col);
        Raylib.DrawTriangle(tip, b, a, col);
    }

    // ---- Effects ------------------------------------------------------------

    public static void DrawFloatingText(FloatingText t)
    {
        float k = t.Time / t.Life;
        float alpha = 1 - k * k;
        float pop = 1 + 0.6f * Math.Max(0, 1 - t.Time * 7);
        DrawText(t.Text, t.Pos + new Vector2(2, 3), t.Size * pop, Raylib.Fade(Color.Black, alpha * 0.7f));
        DrawText(t.Text, t.Pos, t.Size * pop, Raylib.Fade(t.Color, alpha));
    }

    /// <summary>Turn banner. progress goes from 0 to 1 over its life: slides in, holds, slides out.</summary>
    public static void DrawBanner(string text, float progress)
    {
        if (progress <= 0 || progress >= 1) return;
        float p = progress;
        float slide = p < 0.2f ? (1 - EaseInOut(p / 0.2f)) * -500 : p > 0.8f ? EaseInOut((p - 0.8f) / 0.2f) * 500 : 0;
        float alpha = p < 0.2f ? p / 0.2f : p > 0.8f ? 1 - (p - 0.8f) / 0.2f : 1;
        Raylib.DrawRectangleGradientH(0, 215, ScreenW / 2, 90, Raylib.Fade(Color.Black, 0), Raylib.Fade(Color.Black, 0.7f * alpha));
        Raylib.DrawRectangleGradientH(ScreenW / 2, 215, ScreenW / 2, 90, Raylib.Fade(Color.Black, 0.7f * alpha), Raylib.Fade(Color.Black, 0));
        DrawText(text, new Vector2(640 + slide, 260), 56, Raylib.Fade(Color.White, alpha));
    }

    /// <summary>Victory / defeat screen. t = seconds since it appeared.</summary>
    public static void DrawEndScreen(bool win, float t)
    {
        Raylib.DrawRectangle(0, 0, ScreenW, ScreenH, Raylib.Fade(Color.Black, Math.Min(t * 1.5f, 0.65f)));
        float s = EaseOutBack(Math.Min(t / 0.5f, 1));
        var col = win ? new Color(255, 215, 90, 255) : new Color(230, 60, 60, 255);
        DrawText(win ? "VICTORY" : "DEFEAT", new Vector2(640 + 3, 300 + 4), 96 * s, Raylib.Fade(Color.Black, 0.6f));
        DrawText(win ? "VICTORY" : "DEFEAT", new Vector2(640, 300), 96 * s, col);
        if (t >= 1.0f)
        {
            float blink = 0.6f + 0.4f * MathF.Sin(Game.Time * 4);
            string sub = win ? "Click to fight the next combat" : "Click to start a new run";
            DrawText(sub, new Vector2(640, 400), 28, Raylib.Fade(Color.White, blink));
        }
    }

    public static void DrawFade(float alpha)
    {
        if (alpha > 0)
            Raylib.DrawRectangle(-50, -50, ScreenW + 100, ScreenH + 100, Raylib.Fade(Color.Black, Math.Min(alpha, 1)));
    }

    // ---- Text ---------------------------------------------------------------

    public static void DrawText(string text, Vector2 center, float size, Color col)
    {
        var ts = Raylib.MeasureTextEx(font, text, size, 1);
        Raylib.DrawTextEx(font, text, center - ts / 2, size, 1, col);
    }

    public static void DrawTextLeft(string text, Vector2 pos, float size, Color col)
    {
        Raylib.DrawTextEx(font, text, pos, size, 1, col);
    }
}
