namespace CardGame;

/// <summary>StateMachine implementation of SPEC.md. Not written yet.</summary>
public static class Gameplay
{
    public static void Init() { }

    public static void Update(float dt) { }

    public static void Draw()
    {
        Visuals.BeginScreen();
        Visuals.DrawBackground();
        Visuals.DrawDebugLine("StateMachine: not written yet");
        Visuals.EndScreen();
    }
}
