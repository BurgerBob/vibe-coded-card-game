namespace CardGame;

/// <summary>AwaitAsync implementation of SPEC.md. Not written yet.</summary>
public static class GameplayAsync
{
    public static void Init() { }

    public static void Update(float dt) { }

    public static void Draw()
    {
        Visuals.BeginScreen();
        Visuals.DrawBackground();
        Visuals.DrawDebugLine("AwaitAsync: not written yet");
        Visuals.EndScreen();
    }
}
