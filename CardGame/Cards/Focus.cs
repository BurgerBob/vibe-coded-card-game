namespace CardGame;

public class Focus : Card
{
    public override string Name => "Focus";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Draw 2 cards.";

    public override void Play(Enemy? target)
    {
        Gameplay.DrawCards(2);
    }
}
