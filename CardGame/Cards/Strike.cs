namespace CardGame;

public class Strike : Card
{
    public override string Name => "Strike";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 6 damage.";

    public override void Play(Enemy? target)
    {
        Gameplay.AttackEnemy(target!, 6);
    }
}
