namespace CardGame;

public class Volley : Card
{
    public override string Name => "Volley";
    public override int Cost => 1;
    public override CardKind Kind => CardKind.Attack;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Deal 3 damage to a random enemy 3 times.";

    public override void Play(Enemy? target)
    {
        for (int i = 0; i < 3; i++)
            Gameplay.AttackRandom(3);
    }
}
