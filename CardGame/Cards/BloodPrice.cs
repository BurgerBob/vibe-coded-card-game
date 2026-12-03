namespace CardGame;

public class BloodPrice : Card
{
    public override string Name => "Blood Price";
    public override int Cost => 0;
    public override CardKind Kind => CardKind.Skill;
    public override CardTarget Target => CardTarget.None;
    public override string Description => "Lose 3 HP. Gain 2 Energy.";

    public override void Play(Enemy? target)
    {
        Gameplay.LoseHp(3);
        Gameplay.GainEnergy(2);
    }
}
