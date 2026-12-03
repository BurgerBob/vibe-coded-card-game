namespace CardGame;

/// <summary>Elm implementation of SPEC.md. Not written yet.</summary>
public static class GameplayElm
{
    public static void Init() { }

    public static void Update(float dt) { }

    public static void Draw()
    {
        Visuals.BeginScreen();
        Visuals.DrawBackground();
        Visuals.DrawDebugLine("Elm: not written yet");
        Visuals.EndScreen();
    }
}
