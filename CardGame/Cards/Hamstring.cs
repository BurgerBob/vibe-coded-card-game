namespace CardGame;

public class Hamstring : Card
{
    public override string Name => "Hamstring";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.Enemy;
    public override string Description => "Deal 4 damage. Apply 2 Weak.";

    public override void Play(Enemy? target)
    {
        Gameplay.AttackEnemy(target!, 4);
        Gameplay.ApplyToEnemy(target!, StatusKind.Weak, 2);
    }
}
