using CardGame;
using Raylib_cs;

Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint);
Raylib.InitWindow(Gameplay.ScreenW, Gameplay.ScreenH, "Vibe Coded Card Game");
Raylib.SetExitKey(KeyboardKey.Null); // Escape cancels targeting instead of quitting
Raylib.SetTargetFPS(60);

Gameplay.Init();

while (!Raylib.WindowShouldClose())
{
    float dt = Math.Min(Raylib.GetFrameTime(), 1f / 20f);
    Gameplay.Update(dt);

    Raylib.BeginDrawing();
    Gameplay.Draw();
    Raylib.EndDrawing();
}

Raylib.CloseWindow();
