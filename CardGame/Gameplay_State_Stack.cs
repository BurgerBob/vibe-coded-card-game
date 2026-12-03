namespace CardGame;

/// <summary>StateStack implementation of SPEC.md. Not written yet.</summary>
public static class GameplayStateStack
{
    public static void Init() { }

    public static void Update(float dt) { }

    public static void Draw()
    {
        Visuals.BeginScreen();
        Visuals.DrawBackground();
        Visuals.DrawDebugLine("StateStack: not written yet");
        Visuals.EndScreen();
    }
}
