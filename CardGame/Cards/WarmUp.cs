namespace CardGame;

public class WarmUp : Card
{
    public override string Name => "Warm Up";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Gain 2 Strength.";

    public override void Play(Enemy? target)
    {
        Gameplay.ApplyToPlayer(StatusKind.Strength, 2);
    }
}
