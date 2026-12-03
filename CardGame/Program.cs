using System.Numerics;
using CardGame;
using Raylib_cs;

// Which gameplay implementation runs at startup. All of them are always
// compiled; F1 goes to the next one while playing (starts a new run).
// Each one implements SPEC.md in its own style:
//   Implementation.StateMachine  Gameplay.cs                 (state machine)
//   Implementation.AwaitAsync    Gameplay_Await_Async.cs     (async / await)
//   Implementation.IteratorYield Gameplay_Iterator_Yield.cs  (iterators / yield)
//   Implementation.StateStack    Gameplay_State_Stack.cs     (state stack)
//   Implementation.BehaviorTree  Gameplay_Behavior_Tree.cs   (behavior tree)
//   Implementation.Elm           Gameplay_Elm.cs             (Elm architecture)
const Implementation StartWith = Implementation.StateMachine;

// Test bot: with the environment variable CG_BOT=<seconds>, a bot clicks at
// random for that many seconds of game time (fixed 1/20 s steps, as fast as
// possible), takes a screenshot every 5 s and writes bot.log in the current
// folder. CG_IMPL=<name> picks the implementation, CG_SEED=<n> the bot's seed.
// Exit code 1 if the implementation threw an exception.
int botSeconds = int.TryParse(Environment.GetEnvironmentVariable("CG_BOT"), out var bs) ? bs : 0;
bool bot = botSeconds > 0;
var impl = Enum.TryParse<Implementation>(Environment.GetEnvironmentVariable("CG_IMPL"), out var chosen) ? chosen : StartWith;

Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint | ConfigFlags.ResizableWindow);
if (bot)
    Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint);
Raylib.InitWindow(Game.ScreenW, Game.ScreenH, "Vibe Coded Card Game");
Raylib.SetWindowMinSize(Game.ScreenW / 4, Game.ScreenH / 4);
Raylib.SetExitKey(KeyboardKey.Null); // Escape cancels targeting instead of quitting
Raylib.SetTargetFPS(bot ? 0 : 60);
Visuals.LoadFont();

var botLog = bot ? new StreamWriter("bot.log") { AutoFlush = true } : null;
var botRng = new Random(int.TryParse(Environment.GetEnvironmentVariable("CG_SEED"), out var seed) ? seed : 1);
var botMouse = new Vector2(640, 360);
float botTime = 0, botNextAction = 0, botNextShot = 0;
int frames = 0;
botLog?.WriteLine($"bot: {impl}, {botSeconds} s");

InitGameplay();

while (!Raylib.WindowShouldClose() && (!bot || botTime < botSeconds))
{
    // F1: next gameplay implementation
    if (Raylib.IsKeyPressed(KeyboardKey.F1))
    {
        impl = (Implementation)(((int)impl + 1) % Enum.GetValues<Implementation>().Length);
        InitGameplay();
    }

    // F11: borderless fullscreen on / off
    if (Raylib.IsKeyPressed(KeyboardKey.F11))
        Raylib.ToggleBorderlessWindowed();

    // Fit the fixed virtual resolution in the window, keeping its aspect ratio (black bars).
    int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
    float scale = Math.Min((float)w / Game.ScreenW, (float)h / Game.ScreenH);
    var offset = new Vector2(
        MathF.Floor((w - Game.ScreenW * scale) / 2),
        MathF.Floor((h - Game.ScreenH * scale) / 2));
    Visuals.ViewScale = scale;
    Visuals.ViewOffset = offset;
    // GetMousePosition() then returns virtual coordinates: (mouse + offset) * scale
    Raylib.SetMouseOffset(-(int)offset.X, -(int)offset.Y);
    Raylib.SetMouseScale(1 / scale, 1 / scale);

    float dt = bot ? 1f / 20f : Math.Min(Raylib.GetFrameTime(), 1f / 20f);
    if (bot)
        BotInput();
    else
        Input.Poll();
    Game.Time += dt;

    try
    {
        switch (impl)
        {
        case Implementation.StateMachine: Gameplay.Update(dt); break;
        case Implementation.AwaitAsync: GameplayAsync.Update(dt); break;
        case Implementation.IteratorYield: GameplayYield.Update(dt); break;
        case Implementation.StateStack: GameplayStateStack.Update(dt); break;
        case Implementation.BehaviorTree: GameplayTree.Update(dt); break;
        case Implementation.Elm: GameplayElm.Update(dt); break;
        }

        Raylib.BeginDrawing();
        Raylib.ClearBackground(Color.Black);
        Raylib.BeginScissorMode((int)offset.X, (int)offset.Y, (int)MathF.Ceiling(Game.ScreenW * scale), (int)MathF.Ceiling(Game.ScreenH * scale));
        switch (impl)
        {
        case Implementation.StateMachine: Gameplay.Draw(); break;
        case Implementation.AwaitAsync: GameplayAsync.Draw(); break;
        case Implementation.IteratorYield: GameplayYield.Draw(); break;
        case Implementation.StateStack: GameplayStateStack.Draw(); break;
        case Implementation.BehaviorTree: GameplayTree.Draw(); break;
        case Implementation.Elm: GameplayElm.Draw(); break;
        }
        Visuals.BeginScreen();
        Visuals.DrawImplementationLabel(impl switch
        {
        Implementation.StateMachine => "state machine",
        Implementation.AwaitAsync => "async / await",
        Implementation.IteratorYield => "iterators / yield",
        Implementation.StateStack => "state stack",
        Implementation.BehaviorTree => "behavior tree",
        Implementation.Elm => "Elm architecture",
            _ => "",
        });
        Visuals.EndScreen();
        Raylib.EndScissorMode();
        Raylib.EndDrawing();
    }
    catch (Exception ex) when (bot)
    {
        botLog!.WriteLine($"EXCEPTION at {botTime:F2} s: {ex}");
        Raylib.CloseWindow();
        return 1;
    }

    frames++;
    if (bot && botTime >= botNextShot)
    {
        string file = $"{impl}_{(int)botTime:000}.png";
        Raylib.TakeScreenshot(file);
        botNextShot += 5;
    }
    botTime += dt;
}

botLog?.WriteLine($"OK, {frames} frames, {botTime:F1} s");
Raylib.CloseWindow();
return 0;

void InitGameplay()
{
    switch (impl)
    {
        case Implementation.StateMachine: Gameplay.Init(); break;
        case Implementation.AwaitAsync: GameplayAsync.Init(); break;
        case Implementation.IteratorYield: GameplayYield.Init(); break;
        case Implementation.StateStack: GameplayStateStack.Init(); break;
        case Implementation.BehaviorTree: GameplayTree.Init(); break;
        case Implementation.Elm: GameplayElm.Init(); break;
    }
}

// One random action every 0.25 s: click a hand card slot, an enemy, End
// Turn, anywhere; right click; keys E, Escape, Z. The mouse stays where it
// was in between, so hovering works.
void BotInput()
{
    bool left = false, right = false;
    KeyboardKey? key = null;
    if (botTime >= botNextAction)
    {
        botNextAction = botTime + 0.25f;
        double r = botRng.NextDouble();
        if (r < 0.40)
        {
            int n = botRng.Next(1, 8);
            botMouse = Visuals.HandLayout(botRng.Next(n), n).pos - new Vector2(0, 20);
            left = true;
        }
        else if (r < 0.65)
        {
            var homes = Visuals.EnemyHomes(botRng.Next(2, 4));
            botMouse = homes[botRng.Next(homes.Length)];
            left = true;
        }
        else if (r < 0.80)
        {
            var b = Visuals.EndTurnButton;
            botMouse = new Vector2(b.X + b.Width / 2, b.Y + b.Height / 2);
            left = true;
        }
        else if (r < 0.88)
        {
            botMouse = new Vector2(botRng.Next(Game.ScreenW), botRng.Next(Game.ScreenH));
            left = true;
        }
        else if (r < 0.93)
        {
            botMouse = new Vector2(botRng.Next(Game.ScreenW), botRng.Next(Game.ScreenH));
            right = true;
        }
        else if (r < 0.96) key = KeyboardKey.E;
        else if (r < 0.98) key = KeyboardKey.Escape;
        else key = KeyboardKey.Z;
    }
    Input.Set(botMouse, left, right, key);
}

enum Implementation { StateMachine, AwaitAsync, IteratorYield, StateStack, BehaviorTree, Elm }
