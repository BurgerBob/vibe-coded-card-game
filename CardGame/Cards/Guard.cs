namespace CardGame;

public class Guard : Card
{
    public override string Name => "Guard";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Gain 5 Block.";

    public override void Play(Enemy? target)
    {
        Gameplay.GainBlock(5);
    }
}
