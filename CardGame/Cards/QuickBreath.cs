namespace CardGame;

public class QuickBreath : Card
{
    public override string Name => "Quick Breath";
    public override int Cost => 0;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Gain 1 Energy. Draw 1 card.";

    public override void Play(Enemy? target)
    {
        Game.GainEnergy(1);
        Game.DrawCards(1);
    }
}
