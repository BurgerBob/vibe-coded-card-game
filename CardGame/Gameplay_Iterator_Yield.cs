namespace CardGame;

/// <summary>IteratorYield implementation of SPEC.md. Not written yet.</summary>
public static class GameplayYield
{
    public static void Init() { }

    public static void Update(float dt) { }

    public static void Draw()
    {
        Visuals.BeginScreen();
        Visuals.DrawBackground();
        Visuals.DrawDebugLine("IteratorYield: not written yet");
        Visuals.EndScreen();
    }
}
