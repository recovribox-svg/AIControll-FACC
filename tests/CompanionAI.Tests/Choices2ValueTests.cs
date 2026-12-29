using CompanionAI_Pathfinder.Tactics;
using Xunit;

/// <summary>★ v1.0.4 choices2: fight length, damage to a last enemy, teleports and what a spell slot is kept for.</summary>
public class Choices2ValueTests
{
    [Fact]
    public void RecentRoundsSetThePaceOfAStalledFight()
    {
        // Turn-based fight 2 of the choices1 log: strong opening rounds, then a lone demon that takes about nine a round.
        float dealt = 0f, rounds = 0f, prior = 1f;
        foreach (float round in new[] { 300f, 260f, 200f, 120f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f })
        {
            dealt = dealt * ValueModel.RoundMemory + round;
            rounds = rounds * ValueModel.RoundMemory + 1f;
            prior *= ValueModel.RoundMemory;
        }
        float now = ValueModel.PartyDamagePerRound(100f, dealt, rounds, prior);
        float average = ValueModel.PartyDamagePerRound(100f, 952f, 12f);
        Assert.True(now < average * 0.5f, $"{now} against {average}");
        Assert.True(ValueModel.ExpectedRounds(75f, now) > ValueModel.ExpectedRounds(75f, average));
    }

    [Fact]
    public void AnEvenPaceIsUnchanged()
    {
        float dealt = 0f, rounds = 0f, prior = 1f;
        for (int i = 0; i < 20; i++) { dealt = dealt * ValueModel.RoundMemory + 30f; rounds = rounds * ValueModel.RoundMemory + 1f; prior *= ValueModel.RoundMemory; }
        Assert.Equal(30f, ValueModel.PartyDamagePerRound(20f, dealt, rounds, prior), 1);
    }

    [Theory]
    [InlineData(5, 6f, 0.25f)]
    [InlineData(1, 1.2f, 0.25f)]
    [InlineData(1, 4f, 3f)]
    [InlineData(2, 4f, 1.5f)]
    [InlineData(0, 6f, 0.25f)]
    public void ProgressCountsTheRoundsALastEnemyStillCosts(int active, float rounds, float share) =>
        Assert.Equal(share, ValueModel.ProgressShare(active, rounds), 3);

    [Fact]
    public void InAStalledFightDamageBeatsAOneRoundStun()
    {
        const float worth = 37f, hp = 75f;   // CR 11
        float progress = ValueModel.ProgressShare(1, 6f);
        float damage = ValueModel.DamageValue(9f, hp, worth, 0f, progress);
        Assert.True(damage > 0.35f * worth, $"{damage}");
        Assert.True(ValueModel.DamageValue(9f, hp, worth, 0f) < 0.35f * worth);
    }

    [Fact]
    public void AKillIsNeverWorthLessThanProgress()
    {
        float last = 0f;
        for (float kill = 0f; kill <= 1f; kill += 0.1f)
        {
            float value = ValueModel.DamageValue(50f, 60f, 30f, kill, 5f);
            Assert.True(value >= last);
            last = value;
        }
        Assert.Equal(ValueModel.DamageValue(20f, 60f, 30f, 0.2f), ValueModel.DamageValue(20f, 60f, 30f, 0.2f, 0.25f));
    }

    [Theory]
    [InlineData(-1f, 9f, 0.5f, false, 0f)]
    [InlineData(17f, 9f, 0.5f, false, 0f)]    // both moves this turn reach it
    [InlineData(24f, 9f, 0.4f, false, 0.6f)]  // a move and one attack next turn
    [InlineData(30f, 9f, 0.4f, false, 1f)]
    [InlineData(45f, 9f, 0.4f, false, 1.6f)]
    [InlineData(27f, 9f, 0.4f, true, 0.5f)]
    public void WalkingLosesTheAttacksATeleportKeeps(float beyond, float move, float single, bool realTime, float lost) =>
        Assert.Equal(lost, ValueModel.WalkAttackLoss(beyond, move, single, realTime), 3);

    [Fact]
    public void ATeleportArrivalPaysByTheRoundsItSaves()
    {
        Assert.Equal(0f, ValueModel.TeleportArrivalWorth(40f, 0f, 0f, 0f, 5f));                       // a walk does the same
        Assert.Equal(0f, ValueModel.TeleportArrivalWorth(40f, 0f, float.PositiveInfinity, 0f, 1f));   // the fight ends first
        Assert.Equal(40f, ValueModel.TeleportArrivalWorth(40f, 0f, float.PositiveInfinity, 0f, 6f), 3);
        Assert.Equal(20f, ValueModel.TeleportArrivalWorth(40f, 0f, 1f, 0f, 6f), 3);
        Assert.Equal(0f, ValueModel.TeleportArrivalWorth(40f, 45f, float.PositiveInfinity, 0f, 6f));  // better where it stands
        Assert.True(ValueModel.TeleportArrivalWorth(40f, 0f, 1f, 12f, 6f) > 20f);                     // and the walk's risk
    }

    [Fact]
    public void PressureCountsTheRoundsToCome()
    {
        // Orvath at 38 % of his HP, one enemy on him for nine a round: 3 % this round, most of the danger later.
        float oneRound = RiskMath.RoundDropChance(31f, 9f) * 43f * 3f;
        float relief = ValueModel.PressureRelief(31f, 9f, 0f, 43f, 6f);
        Assert.True(relief > 2f * oneRound, $"{relief} against {oneRound}");
        Assert.Equal(0f, ValueModel.PressureRelief(31f, 9f, 9f, 43f, 6f));
        Assert.Equal(0f, ValueModel.PressureRelief(31f, 0f, 0f, 43f, 6f));
        Assert.True(relief < 43f * 3f);
        Assert.True(ValueModel.PressureRelief(300f, 9f, 0f, 43f, 6f) < 0.5f);                         // a healthy unit: nothing
    }

    [Fact]
    public void AnEasyFightKeepsTheHighSlotsMost()
    {
        float low = ValueModel.SpellSlotDiscount(0.1f, 1f, 1, 9), mid = ValueModel.SpellSlotDiscount(0.1f, 1f, 5, 9),
              high = ValueModel.SpellSlotDiscount(0.1f, 1f, 9, 9);
        Assert.True(low < mid && mid < high);
        Assert.Equal(ValueModel.LimitedUseDiscount(0.1f), mid, 3);
        Assert.Equal(ValueModel.LimitedUseDiscount(0.1f), ValueModel.SpellSlotDiscount(0.1f, 1f, 1, 1), 3);
        Assert.Equal(0f, ValueModel.SpellSlotDiscount(1f, ValueModel.ConservativeRestraint, 9, 9));
        Assert.Equal(0f, ValueModel.SpellSlotDiscount(0.1f, 0f, 9, 9));
        Assert.InRange(ValueModel.SpellSlotDiscount(0.1f, ValueModel.ConservativeRestraint, 9, 9), high, 0.8f);
    }

    [Theory]
    [InlineData(0.1f, 1f, 0.1f)]
    [InlineData(0.1f, 6f, 1f)]
    [InlineData(0.1f, 3f, 0.4f)]
    [InlineData(1.5f, 6f, 1.5f)]
    [InlineData(0.3f, float.NaN, 0.3f)]
    public void AFightNobodyCanFinishIsNotAnEasyOne(float difficulty, float rounds, float expected) =>
        Assert.Equal(expected, ValueModel.RestraintDifficulty(difficulty, rounds), 3);
}
