namespace CardGame;

public class Sweep : Card
{
    public override string Name => "Sweep";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Deal 8 damage to ALL enemies.";

    public override void Play(Enemy? target)
    {
        Gameplay.AttackAll(8);
    }
}
