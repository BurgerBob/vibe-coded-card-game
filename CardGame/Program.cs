using System.Numerics;
using CardGame;
using Raylib_cs;

// Which gameplay implementation runs at startup. Both are always compiled;
// F1 switches between them while playing (starts a new run).
//   false: Gameplay.cs              (state machine: big State enum)
//   true:  Gameplay_Await_Async.cs  (async / await)
const bool StartWithAsync = false;

Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint | ConfigFlags.ResizableWindow);
Raylib.InitWindow(Game.ScreenW, Game.ScreenH, "Vibe Coded Card Game");
Raylib.SetWindowMinSize(Game.ScreenW / 4, Game.ScreenH / 4);
Raylib.SetExitKey(KeyboardKey.Null); // Escape cancels targeting instead of quitting
Raylib.SetTargetFPS(60);
Visuals.LoadFont();

bool useAsync = StartWithAsync;
InitGameplay();

while (!Raylib.WindowShouldClose())
{
    // F1: switch gameplay implementation
    if (Raylib.IsKeyPressed(KeyboardKey.F1))
    {
        useAsync = !useAsync;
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

    float dt = Math.Min(Raylib.GetFrameTime(), 1f / 20f);
    Game.Time += dt;
    if (useAsync)
        GameplayAsync.Update(dt);
    else
        Gameplay.Update(dt);

    Raylib.BeginDrawing();
    Raylib.ClearBackground(Color.Black);
    Raylib.BeginScissorMode((int)offset.X, (int)offset.Y, (int)MathF.Ceiling(Game.ScreenW * scale), (int)MathF.Ceiling(Game.ScreenH * scale));
    if (useAsync)
        GameplayAsync.Draw();
    else
        Gameplay.Draw();
    Visuals.BeginScreen();
    Visuals.DrawImplementationLabel(useAsync ? "async / await" : "state machine");
    Visuals.EndScreen();
    Raylib.EndScissorMode();
    Raylib.EndDrawing();
}

Raylib.CloseWindow();

void InitGameplay()
{
    if (useAsync)
        GameplayAsync.Init();
    else
        Gameplay.Init();
}
