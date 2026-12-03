namespace CardGame;

public class TwinCut : Card
{
    public override string Name => "Twin Cut";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 5 damage twice.";

    public override void Play(Enemy? target)
    {
        Gameplay.AttackEnemy(target!, 5);
        Gameplay.AttackEnemy(target!, 5);
    }
}
