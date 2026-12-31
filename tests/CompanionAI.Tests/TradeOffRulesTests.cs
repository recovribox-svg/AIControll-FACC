using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.6 review2 (foundational valuation): effects that take something from their bearer for what they give.</summary>
    public class TradeOffRulesTests
    {
        [Fact]
        public void CertainConfirmation_TurnsEveryThreatIntoACritical()
        {
            // Hits on 60 %, threatens on 10 %, x2: a sixth of the hits threaten, 40 % of those were not confirmed.
            Assert.Equal(0.1f / 0.6f * 0.4f, TradeOffRules.ConfirmShare(0.6f, 0.1f, 2f, TradeOffRules.Certain), 4);
            Assert.Equal(2f * TradeOffRules.ConfirmShare(0.6f, 0.1f, 2f, TradeOffRules.Certain),
                         TradeOffRules.ConfirmShare(0.6f, 0.1f, 3f, TradeOffRules.Certain), 4);
        }

        [Fact]
        public void AConfirmationBonus_IsFivePerCentAPoint_AndCanBeAPenalty()
        {
            float four = TradeOffRules.ConfirmShare(0.5f, 0.1f, 2f, 4f);
            Assert.Equal(0.1f / 0.5f * 0.2f, four, 4);
            Assert.Equal(-four, TradeOffRules.ConfirmShare(0.5f, 0.1f, 2f, -4f), 4);
        }

        [Theory]
        [InlineData(0f, 0.1f, 2f, 4f)]
        [InlineData(0.5f, 0f, 2f, 4f)]
        [InlineData(0.5f, 0.1f, 1f, 4f)]
        [InlineData(0.5f, 0.1f, 2f, float.NaN)]
        public void NothingToConfirm_IsWorthNothing(float hit, float threat, float multiplier, float bonus) =>
            Assert.Equal(0f, TradeOffRules.ConfirmShare(hit, threat, multiplier, bonus));

        [Fact]
        public void AVulnerability_CostsHalfOfThatEnergyOnly()
        {
            Assert.Equal(3f, TradeOffRules.VulnerabilityPerRound(20f, 0.3f), 4);
            Assert.Equal(0f, TradeOffRules.VulnerabilityPerRound(20f, 0f));
            Assert.Equal(0f, TradeOffRules.VulnerabilityPerRound(0f, 1f));
        }

        [Fact]
        public void DamageMoreAHit_CountsTheHitsTaken()
        {
            Assert.Equal(10f, TradeOffRules.MoreTakenPerRound(20f, 8f, 4f), 4);
            Assert.Equal(0f, TradeOffRules.MoreTakenPerRound(0f, 8f, 4f));
            Assert.Equal(-10f, TradeOffRules.MoreTakenPerRound(20f, 8f, -4f), 4);
        }

        [Fact]
        public void DaringAttackers_IsBoundByTheirAttacksAndByItsOwnOpportunities()
        {
            Assert.Equal(5f, TradeOffRules.DaredAttacks(20f, 8f, 0.5f, 9), 4);   // 2.5 hits a round at 50 %: five attacks
            Assert.Equal(1f, TradeOffRules.DaredAttacks(20f, 8f, 0.5f, 1), 4);
            Assert.Equal(0f, TradeOffRules.DaredAttacks(0f, 8f, 0.5f, 3));       // nobody attacks it
            Assert.Equal(0f, TradeOffRules.DaredAttacks(20f, 8f, 0.5f, 0));
        }

        [Fact]
        public void Incorporeality_HalvesOnce()
        {
            Assert.Equal(10f, TradeOffRules.IncorporealPerRound(20f, false));
            Assert.Equal(0f, TradeOffRules.IncorporealPerRound(20f, true));
        }

        [Theory]
        [InlineData(5f, 1f, 0f)]      // it gives more than it costs
        [InlineData(-0.9f, 1f, 0f)]   // near enough to nothing: it would only go back and forth
        [InlineData(-6f, 1f, 6f)]
        [InlineData(-6f, 0.5f, 3f)]   // it runs on for a while
        [InlineData(-6f, 0f, 0f)]     // the fight is over before it stops
        public void AToggleGoesOff_OnlyForAClearLossThatStopsInTime(float net, float lateShare, float worth) =>
            Assert.Equal(worth, TradeOffRules.SwitchOffWorth(net, lateShare), 4);
    }
}
