namespace CardGame;

public class RingingBlow : Card
{
    public override string Name => "Ringing Blow";
    public override int Cost => 2;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 8 damage. Apply 2 Vulnerable.";

    public override void Play(Enemy? target)
    {
        Game.AttackEnemy(target!, 8);
        Game.ApplyToEnemy(target!, StatusKind.Vulnerable, 2);
    }
}
