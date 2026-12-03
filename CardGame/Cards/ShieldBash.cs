namespace CardGame;

public class ShieldBash : Card
{
    public override string Name => "Shield Bash";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Gain 5 Block. Deal 5 damage.";

    public override void Play(Enemy? target)
    {
        Gameplay.GainBlock(5);
        Gameplay.AttackEnemy(target!, 5);
    }
}
