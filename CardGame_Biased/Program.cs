using System.Numerics;
using CardGame;
using Raylib_cs;

// Which gameplay implementation runs at startup. All of them are always
// compiled; F1 goes to the next one while playing (starts a new run).
//   Implementation.StateMachine   Gameplay.cs                (big State enum)
//   Implementation.AwaitAsync     Gameplay_Await_Async.cs    (async / await)
//   Implementation.IteratorYield  Gameplay_Iterator_Yield.cs (iterators, yield return)
//   Implementation.StateStack     Gameplay_State_Stack.cs    (pushdown automaton: a stack of state objects)
//   Implementation.BehaviorTree   Gameplay_Behavior_Tree.cs  (behavior tree: the sequence as data)
//   Implementation.Elm            Gameplay_Elm.cs            (Elm architecture: immutable model, pure update)
const Implementation StartWith = Implementation.StateMachine;

Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint | ConfigFlags.ResizableWindow);
Raylib.InitWindow(Game.ScreenW, Game.ScreenH, "Vibe Coded Card Game (biased)");
Raylib.SetWindowMinSize(Game.ScreenW / 4, Game.ScreenH / 4);
Raylib.SetExitKey(KeyboardKey.Null); // Escape cancels targeting instead of quitting
Raylib.SetTargetFPS(60);
Visuals.LoadFont();

var impl = StartWith;
InitGameplay();

while (!Raylib.WindowShouldClose())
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

    float dt = Math.Min(Raylib.GetFrameTime(), 1f / 20f);
    Game.Time += dt;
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
        Implementation.AwaitAsync => "async / await",
        Implementation.IteratorYield => "iterators / yield",
        Implementation.StateStack => "state stack",
        Implementation.BehaviorTree => "behavior tree",
        Implementation.Elm => "Elm architecture",
        _ => "state machine",
    });
    Visuals.EndScreen();
    Raylib.EndScissorMode();
    Raylib.EndDrawing();
}

Raylib.CloseWindow();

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

enum Implementation { StateMachine, AwaitAsync, IteratorYield, StateStack, BehaviorTree, Elm }
