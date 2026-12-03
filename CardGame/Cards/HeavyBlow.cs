namespace CardGame;

public class HeavyBlow : Card
{
    public override string Name => "Heavy Blow";
    public override int Cost => 2;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 14 damage.";

    public override void Play(Enemy? target)
    {
        Gameplay.AttackEnemy(target!, 14);
    }
}
