using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class V060Review5Tests
    {
        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        public void VetoPermanentAfflictionOnCompanion_VetoesOnlyNonSummonCompanionWithAffliction(
            bool isNonSummonCompanion, bool appliesPermanentAffliction, bool expectedVeto)
        {
            Assert.Equal(expectedVeto,
                TurnedAllyRules.VetoPermanentAfflictionOnCompanion(isNonSummonCompanion, appliesPermanentAffliction));
        }

        [Fact]
        public void TurnedAllyStatDamageCost_SubLethalPenalizesTwiceExpectedHpEquivalent()
        {
            Assert.Equal(20f, TurnedAllyRules.TurnedAllyStatDamageCost(10f, 50f, 100f), 3);
        }

        [Fact]
        public void TurnedAllyStatDamageCost_LethalIncludesAllyWorthOnce()
        {
            // At hpLeft <= expectedStatDamageHpEquivalent: min(expected, hp) * 2 + worth = 40 * 2 + 100 = 180.
            Assert.Equal(180f, TurnedAllyRules.TurnedAllyStatDamageCost(40f, 40f, 100f), 3);
            Assert.Equal(180f, TurnedAllyRules.TurnedAllyStatDamageCost(60f, 40f, 100f), 3);
        }

        [Theory]
        [InlineData(0f, 40f, 100f)]
        [InlineData(-5f, 40f, 100f)]
        [InlineData(float.NaN, 40f, 100f)]
        [InlineData(float.PositiveInfinity, 40f, 100f)]
        [InlineData(float.NegativeInfinity, 40f, 100f)]
        public void TurnedAllyStatDamageCost_ZeroNegativeAndNonFiniteReturnZero(
            float expectedStatDamage, float hpLeft, float allyWorth)
        {
            Assert.Equal(0f, TurnedAllyRules.TurnedAllyStatDamageCost(expectedStatDamage, hpLeft, allyWorth), 3);
        }
    }
}
