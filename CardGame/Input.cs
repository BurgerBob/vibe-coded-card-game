using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>
/// Input of the current frame. Implementations read input only here, never
/// through raylib: Program fills it from raylib each frame, or the test bot
/// fills it instead. The mouse is in virtual coordinates (1280 x 720).
/// </summary>
public static class Input
{
    public static Vector2 Mouse;
    public static bool LeftPressed, RightPressed;
    static readonly HashSet<KeyboardKey> keys = new();

    public static bool KeyPressed(KeyboardKey key) => keys.Contains(key);

    static readonly KeyboardKey[] watched = { KeyboardKey.E, KeyboardKey.Escape, KeyboardKey.Z };

    /// <summary>Reads the real mouse and keyboard (called by Program).</summary>
    public static void Poll()
    {
        Mouse = Raylib.GetMousePosition();
        LeftPressed = Raylib.IsMouseButtonPressed(MouseButton.Left);
        RightPressed = Raylib.IsMouseButtonPressed(MouseButton.Right);
        keys.Clear();
        foreach (var k in watched)
            if (Raylib.IsKeyPressed(k))
                keys.Add(k);
    }

    /// <summary>Sets the input of this frame by hand (test bot).</summary>
    public static void Set(Vector2 mouse, bool left, bool right, KeyboardKey? key)
    {
        Mouse = mouse;
        LeftPressed = left;
        RightPressed = right;
        keys.Clear();
        if (key is KeyboardKey k)
            keys.Add(k);
    }
}
