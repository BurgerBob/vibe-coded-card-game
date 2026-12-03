using System.Numerics;
using System.Reflection;
using System.Text;
using NLua;
using Raylib_cs;

namespace CardGame;

/// <summary>
/// Runs a gameplay implementation written in Lua (NLua, Lua 5.4). Each Lua
/// style is a folder CardGame/Lua/&lt;style&gt;/ whose main.lua returns a table
/// with init(), update(dt), draw(). The script sees only the global table
/// `game` (LuaApi below: the same neutral shared code as the C# styles) and
/// the standard Lua libraries. See Lua/API.md.
/// </summary>
public static class GameplayLua
{
    /// <summary>Fling and Bramble (SPEC.md section 11) are in the catalog given to Lua.</summary>
    public const bool IncludeChallenge = false;

    static Lua? lua;
    static LuaFunction? update, draw;
    static string style = "";

    public static void Init(string styleFolder)
    {
        style = styleFolder;
        Load();
    }

    /// <summary>Reloads the scripts from disk and starts a new run (F2).</summary>
    public static void Reload() => Load();

    static void Load()
    {
        lua?.Dispose();
        lua = new Lua();
        lua.State.Encoding = Encoding.UTF8;
        string root = LuaRoot();
        string dir = Path.Combine(root, style);
        if (!File.Exists(Path.Combine(dir, "main.lua")))
            throw new FileNotFoundException($"Lua style not found: {style}/main.lua");

        LuaApi.Register(lua);
        // require("x") loads <style>/x.lua: each style sees only its own folder.
        lua["package.path"] = Path.Combine(dir, "?.lua").Replace('\\', '/');
        lua.DoString($"math.randomseed({Game.Rng.Next()}, {Game.Rng.Next()})", "seed");
        lua.DoString("""
            local main = require("main")
            assert(type(main) == "table", "main.lua must return a table")
            local function run(f, ...)
                if not f then return end
                local ok, err = xpcall(f, debug.traceback, ...)
                if not ok then error(err, 0) end
            end
            function __cg_update(dt) run(main.update, dt) end
            function __cg_draw() run(main.draw) end
            run(main.init)
            """, "runner");
        update = (LuaFunction)lua["__cg_update"];
        draw = (LuaFunction)lua["__cg_draw"];
    }

    public static void Update(float dt) => update!.Call((double)dt);

    public static void Draw() => draw!.Call();

    /// <summary>
    /// CardGame/Lua. During development (bin/Debug/net8.0 under the project)
    /// the project's own folder is used, so F2 picks up edits at once;
    /// otherwise the copy next to the executable.
    /// </summary>
    static string LuaRoot()
    {
        string bin = AppContext.BaseDirectory;
        string source = Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "Lua"));
        if (File.Exists(Path.Combine(source, "API.md")))
            return source;
        return Path.Combine(bin, "Lua");
    }
}

/// <summary>
/// The `game` table seen by the Lua scripts: Rules, Input, Visuals, time and
/// the card / enemy catalog. Thin wrappers only: numbers in, numbers out
/// (several results as several return values; counts and indices as Lua
/// integers), 1-based indices, no game
/// logic. Documented in Lua/API.md.
/// </summary>
static class LuaApi
{
    static readonly Card[] cards = Card.All.Select(f => f())
        .Where(c => GameplayLua.IncludeChallenge || c is not Fling).ToArray();
    static readonly Enemy[] enemies = Enemy.All.Select(f => f())
        .Where(e => GameplayLua.IncludeChallenge || e is not Bramble).ToArray();

    public static void Register(Lua lua)
    {
        lua.NewTable("game");
        foreach (var m in typeof(LuaApi).GetMethods(BindingFlags.Public | BindingFlags.Static))
            if (m.Name != nameof(Register))
                lua.RegisterFunction("game." + ToSnake(m.Name), m);

        lua.DoString(Constants(), "constants");
    }

    // ---- Constants and catalog (built once, as Lua source) ----------------

    static string Constants()
    {
        var sb = new StringBuilder();
        string V(Vector2 v) => $"{{x={F(v.X)}, y={F(v.Y)}}}";
        sb.AppendLine($"game.screen_w, game.screen_h = {Game.ScreenW}, {Game.ScreenH}");
        sb.AppendLine($"game.rules = {{start_hp={Rules.StartHp}, deck_size={Rules.DeckSize}, hand_size={Rules.HandSize}, max_hand={Rules.MaxHand}, max_energy={Rules.MaxEnergy}}}");
        sb.AppendLine($"game.card_w, game.card_h, game.hover_scale = {F(Visuals.CardW)}, {F(Visuals.CardH)}, {F(Visuals.HoverScale)}");
        sb.AppendLine($"game.player_home = {V(Visuals.PlayerHome)}");
        sb.AppendLine($"game.draw_pile_pos = {V(Visuals.DrawPilePos)}");
        sb.AppendLine($"game.discard_pile_pos = {V(Visuals.DiscardPilePos)}");
        sb.AppendLine($"game.play_pos = {V(Visuals.PlayPos)}");
        sb.AppendLine($"game.energy_pos = {V(Visuals.EnergyPos)}");
        var b = Visuals.EndTurnButton;
        sb.AppendLine($"game.end_turn_button = {{x={F(b.X)}, y={F(b.Y)}, w={F(b.Width)}, h={F(b.Height)}}}");
        sb.AppendLine("game.cards = {");
        foreach (var c in cards)
            sb.AppendLine($"  {{name={Q(c.Name)}, cost={c.Cost}, kind={Q(c.Kind.ToString())}, target={Q(c.Target.ToString())}, description={Q(c.Description)}}},");
        sb.AppendLine("}");
        sb.AppendLine("game.enemies = {");
        foreach (var e in enemies)
            sb.AppendLine($"  {{name={Q(e.Name)}, min_hp={e.MinHp}, max_hp={e.MaxHpRoll}" +
                          (GameplayLua.IncludeChallenge ? $", thorns={(e is Bramble ? Bramble.Thorns : 0)}" : "") + "},");
        sb.AppendLine("}");
        sb.AppendLine("for i, c in ipairs(game.cards) do c.id = i end");
        sb.AppendLine("for i, e in ipairs(game.enemies) do e.id = i end");
        return sb.ToString();
    }

    static string F(float f) => f.ToString(System.Globalization.CultureInfo.InvariantCulture);
    static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    static string ToSnake(string name)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    static Color Col(double r, double g, double b, double a) =>
        new((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255), (byte)Math.Clamp(a, 0, 255));

    static Card CardOf(double id) => cards[(int)id - 1];
    static Enemy EnemyOf(double id) => enemies[(int)id - 1];

    // ---- Rules, time, enemies ---------------------------------------------

    public static long Damage(double baseDamage, double attackerStrength, bool attackerWeak, bool defenderVulnerable) =>
        Rules.Damage((int)baseDamage, (int)attackerStrength, attackerWeak, defenderVulnerable);

    public static double Time() => Game.Time;

    /// <summary>Returns kind ("Attack", "AttackDebuff", "Defend", "Buff", "Charge"), value, hits.
    /// seed: any integer; the same seed gives the same intent.</summary>
    public static string NextIntent(double enemyId, double turn, double seed, out long value, out long hits)
    {
        var i = EnemyOf(enemyId).NextIntent((int)turn, new Random(unchecked((int)(long)seed)));
        value = i.Value;
        hits = i.Hits;
        return i.Kind.ToString();
    }

    // ---- Input ----------------------------------------------------------------

    public static double Mouse(out double y) { y = Input.Mouse.Y; return Input.Mouse.X; }
    public static bool LeftPressed() => Input.LeftPressed;
    public static bool RightPressed() => Input.RightPressed;

    /// <summary>key: "E", "Escape" or "Z".</summary>
    public static bool KeyPressed(string key) => key switch
    {
        "E" => Input.KeyPressed(KeyboardKey.E),
        "Escape" => Input.KeyPressed(KeyboardKey.Escape),
        "Z" => Input.KeyPressed(KeyboardKey.Z),
        _ => throw new ArgumentException($"game.key_pressed: unknown key {key}"),
    };

    // ---- Layout and maths -----------------------------------------------------

    public static double HandLayout(double i, double n, out double y, out double rot)
    {
        var (p, r) = Visuals.HandLayout((int)i - 1, (int)n);
        y = p.Y; rot = r;
        return p.X;
    }

    public static double RaisedLayout(double i, double n, out double y, out double rot, out double scale)
    {
        var (p, r, s) = Visuals.RaisedLayout((int)i - 1, (int)n);
        y = p.Y; rot = r; scale = s;
        return p.X;
    }

    /// <summary>Index (1..n) of the hand card under the mouse, or nil.</summary>
    public static object? HandCardAt(double mx, double my, double n)
    {
        int i = Visuals.HandCardAt(new Vector2((float)mx, (float)my), (int)n);
        return i < 0 ? null : (long)(i + 1);
    }

    /// <summary>x1, y1, x2, y2[, x3, y3] for 2 or 3 enemies.</summary>
    public static double EnemyHomes(double count, out double y1, out double x2, out double y2, out double? x3, out double? y3)
    {
        var h = Visuals.EnemyHomes((int)count);
        y1 = h[0].Y; x2 = h[1].X; y2 = h[1].Y;
        x3 = h.Length > 2 ? h[2].X : null;
        y3 = h.Length > 2 ? h[2].Y : null;
        return h[0].X;
    }

    public static bool EnemyHitTest(double mx, double my, double homeX, double homeY) =>
        Visuals.EnemyHitTest(new Vector2((float)mx, (float)my), new Vector2((float)homeX, (float)homeY));

    public static double Damp(double a, double b, double speed, double dt) => Visuals.Damp((float)a, (float)b, (float)speed, (float)dt);
    public static double Lerp(double a, double b, double t) => Visuals.Lerp((float)a, (float)b, (float)t);
    public static double EaseOutBack(double t) => Visuals.EaseOutBack((float)t);
    public static double EaseInOut(double t) => Visuals.EaseInOut((float)t);
    public static double EaseOut(double t) => Visuals.EaseOut((float)t);
    public static double EaseIn(double t) => Visuals.EaseIn((float)t);

    public static double Bezier(double ax, double ay, double cx, double cy, double bx, double by, double t, out double y)
    {
        var p = Visuals.Bezier(new((float)ax, (float)ay), new((float)cx, (float)cy), new((float)bx, (float)by), (float)t);
        y = p.Y;
        return p.X;
    }

    public static double Rotate(double x, double y, double deg, out double ry)
    {
        var p = Visuals.Rotate(new((float)x, (float)y), (float)deg);
        ry = p.Y;
        return p.X;
    }

    // ---- Drawing ----------------------------------------------------------------

    public static void BeginWorld(double screenShake) => Visuals.BeginWorld((float)screenShake);
    public static void EndWorld() => Visuals.EndWorld();
    public static void BeginScreen() => Visuals.BeginScreen();
    public static void EndScreen() => Visuals.EndScreen();
    public static void DrawBackground() => Visuals.DrawBackground();

    public static void DrawPlayer(double hp, double maxHp, double displayHp, double block, double strength, double weak,
                                  double vulnerable, double flash, double hitShake, double lungeT) =>
        Visuals.DrawPlayer((int)hp, (int)maxHp, (float)displayHp, (int)block, (int)strength, (int)weak, (int)vulnerable,
                           (float)flash, (float)hitShake, (float)lungeT);

    /// <summary>look: a table with the fields of EnemyLook in snake_case (see API.md).</summary>
    public static void DrawEnemy(double enemyId, LuaTable look)
    {
        double N(string k) => look[k] is double d ? d : look[k] is long l ? l : 0;
        bool B(string k) => look[k] is true;
        IntentKind kind = Enum.TryParse<IntentKind>(look["intent_kind"] as string, out var ik) ? ik : IntentKind.Charge;
        var e = new EnemyLook
        {
            Home = new Vector2((float)N("x"), (float)N("y")),
            Index = (int)N("index") - 1,
            Hp = (int)N("hp"), MaxHp = (int)N("max_hp"), Block = (int)N("block"),
            Strength = (int)N("strength"), Weak = (int)N("weak"), Vulnerable = (int)N("vulnerable"),
            DisplayHp = (float)N("display_hp"),
            Intent = new Intent(kind, (int)N("intent_value"), Math.Max(1, (int)N("intent_hits"))),
            IntentDamage = (int)N("intent_damage"),
            IntentPop = (float)N("intent_pop"),
            Flash = (float)N("flash"),
            HitShake = (float)N("hit_shake"),
            LungeT = (float)N("lunge_t"),
            SpawnT = (float)N("spawn_t"),
            DeathT = (float)N("death_t"),
            Dead = B("dead"),
            Targeted = B("targeted"),
        };
        Visuals.DrawEnemy(EnemyOf(enemyId), e);
    }

    public static void DrawPiles(double drawCount, double discardCount, double drawPulse, double discardPulse) =>
        Visuals.DrawPiles((int)drawCount, (int)discardCount, (float)drawPulse, (float)discardPulse);

    public static void DrawEnergy(double energy, double maxEnergy, double pulse) =>
        Visuals.DrawEnergy((int)energy, (int)maxEnergy, (float)pulse);

    public static void DrawEndTurnButton(bool enabled, bool hovered, bool glow) =>
        Visuals.DrawEndTurnButton(enabled, hovered, glow);

    public static void DrawTopInfo(double combat, double turn, double deckSize, bool targeting) =>
        Visuals.DrawTopInfo((int)combat, (int)turn, (int)deckSize, targeting);

    public static void DrawCard(double cardId, double x, double y, double rot, double scale, double shake, double alpha,
                                bool glow, double energy) =>
        Visuals.DrawCard(CardOf(cardId), new Vector2((float)x, (float)y), (float)rot, (float)scale, (float)shake,
                         (float)alpha, glow, (int)energy);

    public static void DrawTargetingArrow(double sx, double sy, double ex, double ey, bool onEnemy) =>
        Visuals.DrawTargetingArrow(new((float)sx, (float)sy), new((float)ex, (float)ey), onEnemy);

    public static void DrawFloatingText(double x, double y, string text, double r, double g, double b, double size,
                                        double age, double life) =>
        Visuals.DrawFloatingText(new((float)x, (float)y), text, Col(r, g, b, 255), (float)size, (float)age,
                                 life > 0 ? (float)life : 1.1f);

    public static void DrawDebugLine(string text) => Visuals.DrawDebugLine(text);
    public static void DrawBanner(string text, double progress) => Visuals.DrawBanner(text, (float)progress);
    public static void DrawEndScreen(bool win, double t) => Visuals.DrawEndScreen(win, (float)t);
    public static void DrawFade(double alpha) => Visuals.DrawFade((float)alpha);

    public static void DrawText(string text, double x, double y, double size, double r, double g, double b, double a) =>
        Visuals.DrawText(text, new((float)x, (float)y), (float)size, Col(r, g, b, a));

    public static void DrawTextLeft(string text, double x, double y, double size, double r, double g, double b, double a) =>
        Visuals.DrawTextLeft(text, new((float)x, (float)y), (float)size, Col(r, g, b, a));
}
