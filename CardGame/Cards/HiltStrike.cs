namespace CardGame;

public class HiltStrike : Card
{
    public override string Name => "Hilt Strike";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 9 damage. Draw 1 card.";

    public override void Play(Enemy? target)
    {
        Gameplay.AttackEnemy(target!, 9);
        Gameplay.DrawCards(1);
    }
}
