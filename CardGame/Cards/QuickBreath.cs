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
        Gameplay.GainEnergy(1);
        Gameplay.DrawCards(1);
    }
}
