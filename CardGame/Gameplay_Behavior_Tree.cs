namespace CardGame;

/// <summary>BehaviorTree implementation of SPEC.md. Not written yet.</summary>
public static class GameplayTree
{
    public static void Init() { }

    public static void Update(float dt) { }

    public static void Draw()
    {
        Visuals.BeginScreen();
        Visuals.DrawBackground();
        Visuals.DrawDebugLine("BehaviorTree: not written yet");
        Visuals.EndScreen();
    }
}
