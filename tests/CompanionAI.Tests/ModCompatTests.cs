using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.3 mod compatibility: the numbers behind the effects other mods bring.</summary>
    public sealed class ModCompatTests
    {
        [Theory]
        [InlineData(6, 6)]
        [InlineData(7, 6)]     // a tie with a d6 stays a d6
        [InlineData(9, 8)]
        [InlineData(20, 12)]
        [InlineData(1, 2)]
        public void ForgedDiceSnapToARealDie(int sides, int die) => Assert.Equal(die, ForgedRules.SnapDie(sides));

        [Fact]
        public void ForgedSpellDiceGrowWithTheCasterAndStopAtSixty()
        {
            var low = ForgedRules.SpellDice(false, 2, 1, 0, 6, 1, 5, 0, 4);
            Assert.Equal(2 + 5 + 1 + 1 + 2, low.Dice);
            Assert.Equal(6, low.Bonus);                                  // Charisma one and a half times
            Assert.Equal(11 * 3.5f + 6f, low.Average, 3);
            Assert.Equal(60, ForgedRules.SpellDice(false, 10, 4, 2, 10, 9, 20, 10, 12).Dice);
            Assert.Equal(1 + 2 + 1 + 1, ForgedRules.SpellDice(true, 1, 0, 0, 6, 0, 4, 0, 3).Dice);
            Assert.Equal(0f, default(ForgedRoll).Average);
        }

        [Fact]
        public void AStormReachesOneUnitWithOnlySomeOfItsBlasts()
        {
            float hits = ForgedRules.MeteorHits(6, 30);
            Assert.InRange(hits, 0.5f, 2f);
            Assert.Equal(12f, ForgedRules.MeteorHits(40, 5), 3);         // a small circle: each blast covers it
        }

        [Fact]
        public void ForgedDominationNeedsALevelWithinTwo()
        {
            Assert.True(ForgedRules.DominationHolds(12, 10, 10));
            Assert.False(ForgedRules.DominationHolds(13, 10, 10));
            Assert.False(ForgedRules.DominationHolds(5, 13, 10));
        }

        [Fact]
        public void EvasionCountsOnlyWhatItAdds()
        {
            Assert.Equal(0f, BuffExtraRules.EvasionPerRound(20f, true, false, false));
            Assert.Equal(0f, BuffExtraRules.EvasionPerRound(20f, false, true, true));
            Assert.True(BuffExtraRules.EvasionPerRound(20f, false, false, true) > BuffExtraRules.EvasionPerRound(20f, false, false, false));
            Assert.True(BuffExtraRules.EvasionPerRound(20f, false, false, false) > 0f);
        }

        [Fact]
        public void PounceNeedsAGapACurrentChargeCanCross()
        {
            Assert.Equal(20f, BuffExtraRules.PounceOnce(30f, 10f, 5f, 9f, false, false), 3);
            Assert.Equal(0f, BuffExtraRules.PounceOnce(30f, 10f, 0f, 9f, false, false));    // already there
            Assert.Equal(0f, BuffExtraRules.PounceOnce(30f, 10f, 20f, 9f, false, false));   // too far
            Assert.Equal(0f, BuffExtraRules.PounceOnce(30f, 10f, 5f, 9f, false, true));     // has it
            Assert.Equal(0f, BuffExtraRules.PounceOnce(30f, 10f, 5f, 9f, true, false));     // an archer
        }

        [Fact]
        public void ReflectedDamageFollowsLevelAndUpgrade()
        {
            Assert.Equal(5f, BuffExtraRules.Reflected(20f, 10, false), 3);
            Assert.Equal(10f, BuffExtraRules.Reflected(20f, 15, false), 3);
            Assert.Equal(15f, BuffExtraRules.Reflected(20f, 15, true), 3);
            Assert.Equal(0f, BuffExtraRules.Reflected(-5f, 15, true));
        }

        [Fact]
        public void BiggerSpellDiceAreAShareOfASixSidedDie()
        {
            Assert.Equal(11f / 7f - 1f, BuffExtraRules.SpellDiceGain(10, 1f), 4);
            Assert.True(BuffExtraRules.SpellDiceGain(6, 1f) > 0f);
            Assert.Equal(0f, BuffExtraRules.SpellDiceGain(4, 0f));
        }

        [Fact]
        public void TimeOutCanCostMoreThanItSaves()
        {
            Assert.True(BuffExtraRules.TimeOutWorth(10f, 30f) < 0f);
            Assert.True(BuffExtraRules.TimeOutWorth(60f, 30f) > 0f);
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(3, 1)]
        [InlineData(7, 2)]
        [InlineData(19, 5)]
        [InlineData(40, 5)]
        public void PsionicStepsFollowTheClassLevel(int level, int step) => Assert.Equal(step, BuffExtraRules.PsionicStep(level));

        [Theory]
        [InlineData(RangePreference.Mixed, true, true)]
        [InlineData(RangePreference.Mixed, false, true)]
        [InlineData(RangePreference.Ranged, false, true)]    // a sword in hand: draw the bow
        [InlineData(RangePreference.Ranged, true, false)]
        [InlineData(RangePreference.Melee, true, true)]
        [InlineData(RangePreference.Melee, false, false)]
        public void AWeaponSetIsSwitchedOnlyTowardsThePreference(RangePreference preference, bool currentRanged, bool offered) =>
            Assert.Equal(offered, WeaponSetRules.Offered(preference, currentRanged));
    }
}
