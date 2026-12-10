using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.9.0 M4.1: metamagic rods switched on for the one cast they improve.</summary>
    public sealed class MetamagicRodRulesTests
    {
        [Fact]
        public void Worth_TakesTheEasyFightRestraintOfADailyResource()
        {
            // A hard fight spends the charge at full worth; an easy one at the floor share of a daily resource.
            Assert.Equal(10f, MetamagicRodRules.Worth(10f, 1f), 4);
            Assert.Equal(10f * ValueModel.MinLimitedUseShare, MetamagicRodRules.Worth(10f, 0f), 4);
            Assert.True(MetamagicRodRules.Worth(10f, 0.5f) > MetamagicRodRules.Worth(10f, 0f));
        }

        [Fact]
        public void Worth_IsNothingWithoutAGain()
        {
            Assert.Equal(0f, MetamagicRodRules.Worth(0f, 1f));
            Assert.Equal(0f, MetamagicRodRules.Worth(-3f, 1f));
            Assert.Equal(0f, MetamagicRodRules.Worth(float.NaN, 1f));
        }

        [Theory]
        [InlineData(0.9f, 5f, false)]     // under a point: never worth a charge
        [InlineData(1.2f, 10f, true)]     // a point, and over 8 % of a small cast
        [InlineData(3f, 50f, false)]      // 6 % of a big cast: not worth a charge
        [InlineData(4.5f, 50f, true)]     // 9 % of it
        [InlineData(float.NaN, 10f, false)]
        public void Pays_NeedsAPointAndAShareOfTheCast(float worth, float cast, bool pays) =>
            Assert.Equal(pays, MetamagicRodRules.Pays(worth, cast));

        [Theory]
        [InlineData(0L, 1, 1, true)]      // no rod on: the rod fits its group of one
        [InlineData(1L, 1, 1, false)]     // the player's rod is on: the game would switch it off - never
        [InlineData(1L, 1, 2, true)]      // a group widened to two by a feature
        [InlineData(0L, ToggleLockRules.NoManualOn, 1, false)]
        public void FitsGroup_NeverPushesAnotherRodOff(long on, int weight, int size, bool fits) =>
            Assert.Equal(fits, MetamagicRodRules.FitsGroup(on, weight, size));

        [Theory]
        [InlineData(true, true, false, true)]    // the AI's rod, still on, not for this action: off
        [InlineData(true, true, true, false)]    // the AI's rod for the cast about to be issued: kept
        [InlineData(false, true, false, false)]  // the player's rod (or one the game put on): never touched
        [InlineData(true, false, false, false)]  // already off
        public void SwitchOff_OnlyTheAisOwnRodNotForTheNextAction(bool ai, bool on, bool paired, bool off) =>
            Assert.Equal(off, MetamagicRodRules.SwitchOff(ai, on, paired));
    
        // ★ M4 follow-up: Selective, Reach and Bolstered rods priced on the cast as the rod makes it.
        [Fact]
        public void WithRodValue_AFireballRefusedForItsAlliesIsWorthWhatTheRodAdds()
        {
            float value = MetamagicRodRules.WithRodValue(0f, 30f, 1f, out float worth);
            Assert.Equal(30f, worth, 3);
            Assert.Equal(30f, value, 3);
        }

        [Fact]
        public void WithRodValue_TakesTheChargesRestraintOnTheGainOnly()
        {
            float value = MetamagicRodRules.WithRodValue(20f, 30f, 0f, out float worth);
            Assert.Equal(10f * ValueModel.MinLimitedUseShare, worth, 3);
            Assert.Equal(20f + worth, value, 3);
        }

        [Theory]
        [InlineData(30f, 30.5f)]   // half a point: no charge for that
        [InlineData(30f, 29f)]     // worse with the rod
        [InlineData(float.NaN, 10f)]
        public void WithRodValue_NothingWhenTheRodDoesNotPay(float plain, float withRod)
        {
            Assert.Equal(-1f, MetamagicRodRules.WithRodValue(plain, withRod, 1f, out float worth));
            Assert.Equal(0f, worth);
        }

        [Theory]
        [InlineData(10, 20)]   // Fireball at caster level 10: +20
        [InlineData(1, 2)]
        [InlineData(0, 0)]
        [InlineData(-1, 0)]
        public void BolsteredBonus_TwoPerDie(int dice, int bonus) => Assert.Equal(bonus, MetamagicRodRules.BolsteredBonus(dice));

        [Theory]
        [InlineData(1.5f, 0.5f, true)]
        [InlineData(2.0f, 0.5f, true)]
        [InlineData(2.1f, 0.5f, false)]
        [InlineData(float.NaN, 0.5f, false)]
        public void WithinBolsteredSplash_FiveFeetToTheBody(float distance, float body, bool within) =>
            Assert.Equal(within, MetamagicRodRules.WithinBolsteredSplash(distance, body));

        [Theory]
        [InlineData(0, true)]    // Touch -> Close
        [InlineData(1, true)]    // Close -> Medium
        [InlineData(2, true)]    // Medium -> Long
        [InlineData(3, false)]   // Long
        [InlineData(4, false)]   // Projectile
        [InlineData(6, false)]   // Personal
        public void ReachExtends_TouchCloseAndMediumOnly(int range, bool extends) =>
            Assert.Equal(extends, MetamagicRodRules.ReachExtends(range));
    }
}
