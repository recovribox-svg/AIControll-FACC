using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class SwarmEscapeTests
    {
        [Fact]
        public void HealthyMoveOnlyActor_CanPreventNonlethalHpInsteadOfEndingItsTurn()
            => Assert.Equal(0.9f, ValueModel.SwarmEscapeGain(0f, 0f, 20f, 3.5f, 0.5f, 1f), 4);

        [Fact]
        public void NoKnownDirectHp_PreservesExistingDropOnlyValue()
            => Assert.Equal(4.8f, ValueModel.SwarmEscapeGain(0.3f, 0.1f, 40f, 0f, 0f, 0.6f), 4);

        [Fact]
        public void HpReserveAndProductivity_AreSeparate_DropDifferenceCountedOnce()
            => Assert.Equal(9f, ValueModel.SwarmEscapeGain(0.4f, 0.1f, 20f, 10f, 0f, 1f), 4);

        [Fact]
        public void MoreDangerousDestination_KeepsItsNegativeSurvivalValue()
            => Assert.Equal(-3f, ValueModel.SwarmEscapeGain(0.1f, 0.4f, 20f, 10f, 0f, 1f), 4);

        [Fact]
        public void EnteringAnotherSwarm_CannotCreateAnHpSaving()
            => Assert.Equal(0f, ValueModel.SwarmEscapeGain(0f, 0f, 20f, 8f, 10f, 1f));

        [Fact]
        public void SameExposureOrImmuneRecipient_GetsNoHpReserve()
        {
            Assert.Equal(0f, ValueModel.SwarmEscapeGain(0f, 0f, 20f, 8f, 8f, 1f));
            Assert.Equal(0f, ValueModel.SwarmEscapeGain(0f, 0f, 20f, 0f, 0f, 1f));
        }

        [Fact]
        public void ExistingRoleTolerance_AppliesToBothBenefits()
            => Assert.Equal(5.4f, ValueModel.SwarmEscapeGain(0.4f, 0.1f, 20f, 10f, 0f, 0.6f), 4);

        [Fact]
        public void UnknownHpQuote_RetainsOnlyExistingSurvivalValue()
        {
            Assert.Equal(6f, ValueModel.SwarmEscapeGain(0.4f, 0.1f, 20f, float.NaN, 0f, 1f), 4);
            Assert.Equal(6f, ValueModel.SwarmEscapeGain(0.4f, 0.1f, 20f, 5f, float.PositiveInfinity, 1f), 4);
        }

        [Fact]
        public void ReserveUsesTheExistingPreventionPolicy()
            => Assert.Equal(ValueModel.PreventionValue(3f, 1f, 1000f, 3f, 0f),
                ValueModel.SwarmEscapeGain(0f, 0f, 0f, 3f, 0f, 1f), 4);

        /// <summary>★ v0.8.0 review2 (review1 playtest): Seelah, nauseated in a Tick Swarm, about to drop inside and at the
        /// way out (danger 300 against ~100): the drop difference was 0 and so was the escape; she stood still and died.</summary>
        [Fact]
        public void SaturatedDropChances_PriceTheDangerAvoided()
        {
            float gain = ValueModel.SwarmEscapeGain(1f, 1f, 40f, 0f, 0f, 1f, 300f, 100f);
            Assert.Equal(40f, gain, 3);   // 200 x 0.3 = 60, at most the unit's worth
            Assert.Equal(15f, ValueModel.SwarmEscapeGain(1f, 1f, 40f, 0f, 0f, 1f, 150f, 100f), 3);
            Assert.True(ValueModel.SwarmEscapeGain(1f, 1f, 40f, 0f, 0f, 1f, 100f, 150f) == 0f);   // no gain walking into more
        }

        [Fact]
        public void SaturatedReserve_RampsInAndDoesNotStackWithDirectHp()
        {
            Assert.Equal(0f, ValueModel.SaturatedEscapeReserve(0.8f, 0.9f, 40f, 300f, 100f), 3);       // not saturated
            Assert.Equal(20f, ValueModel.SaturatedEscapeReserve(0.875f, 0.99f, 40f, 300f, 100f), 3);   // half way
            Assert.Equal(0f, ValueModel.SaturatedEscapeReserve(1f, 1f, 40f, float.NaN, 100f), 3);
            // the larger of the two reserves, not both: direct 50 x 0.3 = 15 < saturated 30
            Assert.Equal(30f, ValueModel.SwarmEscapeGain(1f, 1f, 40f, 50f, 0f, 1f, 200f, 100f), 3);
            // without the dangers the earlier value stays
            Assert.Equal(15f, ValueModel.SwarmEscapeGain(1f, 1f, 40f, 50f, 0f, 1f), 3);
        }
    }
}
