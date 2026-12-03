namespace CardGame;

public class Bulwark : Card
{
    public override string Name => "Bulwark";
    public override int Cost => 2;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Gain 12 Block.";

    public override void Play(Enemy? target)
    {
        Gameplay.GainBlock(12);
    }
}
