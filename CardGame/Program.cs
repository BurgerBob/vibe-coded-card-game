using System.Numerics;
using CardGame;
using Raylib_cs;

Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint | ConfigFlags.ResizableWindow);
Raylib.InitWindow(Gameplay.ScreenW, Gameplay.ScreenH, "Vibe Coded Card Game");
Raylib.SetWindowMinSize(Gameplay.ScreenW / 4, Gameplay.ScreenH / 4);
Raylib.SetExitKey(KeyboardKey.Null); // Escape cancels targeting instead of quitting
Raylib.SetTargetFPS(60);

Gameplay.Init();

while (!Raylib.WindowShouldClose())
{
    // F11: borderless fullscreen on / off
    if (Raylib.IsKeyPressed(KeyboardKey.F11))
        Raylib.ToggleBorderlessWindowed();

    // Fit the fixed virtual resolution in the window, keeping its aspect ratio (black bars).
    int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
    float scale = Math.Min((float)w / Gameplay.ScreenW, (float)h / Gameplay.ScreenH);
    var offset = new Vector2(
        MathF.Floor((w - Gameplay.ScreenW * scale) / 2),
        MathF.Floor((h - Gameplay.ScreenH * scale) / 2));
    Gameplay.viewScale = scale;
    Gameplay.viewOffset = offset;
    // GetMousePosition() then returns virtual coordinates: (mouse + offset) * scale
    Raylib.SetMouseOffset(-(int)offset.X, -(int)offset.Y);
    Raylib.SetMouseScale(1 / scale, 1 / scale);

    float dt = Math.Min(Raylib.GetFrameTime(), 1f / 20f);
    Gameplay.Update(dt);

    Raylib.BeginDrawing();
    Raylib.ClearBackground(Color.Black);
    Raylib.BeginScissorMode((int)offset.X, (int)offset.Y, (int)MathF.Ceiling(Gameplay.ScreenW * scale), (int)MathF.Ceiling(Gameplay.ScreenH * scale));
    Gameplay.Draw();
    Raylib.EndScissorMode();
    Raylib.EndDrawing();
}

Raylib.CloseWindow();
