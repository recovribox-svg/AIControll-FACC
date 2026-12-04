using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class V0580ReviewTests
    {
        [Fact]
        public void ExpectedDispelCountMatchesEmptyAndUnlimitedCases()
        {
            Assert.Equal(0f, ValueModel.ExpectedDispelCount(null, 1, false), 4);
            Assert.Equal(0f, ValueModel.ExpectedDispelCount(Array.Empty<float>(), 0, false), 4);

            // Corrupt Magic / Greater unlimited dispel (stopAfter == 0): sum of clamped probabilities
            float[] chances = { 0.8f, 0.5f, 0.25f };
            Assert.Equal(1.55f, ValueModel.ExpectedDispelCount(chances, 0, false), 4);
            Assert.Equal(1.55f, ValueModel.ExpectedDispelCount(chances, 3, true), 4);
            Assert.Equal(1.2f, ValueModel.ExpectedDispelCount(new[] { 1.4f, -0.3f, 0.2f }, 0, false), 4);
        }

        [Fact]
        public void ExpectedDispelCountModelsIndependentAndOneRollStopAfterCaps()
        {
            // stopAfter == 1 on [0.5, 0.5]:
            // - independent rolls: 1 - (0.5 * 0.5) = 0.75
            // - OneRollForAll: P(max >= 0.5) = 0.5
            float[] equalHalf = { 0.5f, 0.5f };
            Assert.Equal(0.75f, ValueModel.ExpectedDispelCount(equalHalf, 1, oneRollForAll: false), 4);
            Assert.Equal(0.50f, ValueModel.ExpectedDispelCount(equalHalf, 1, oneRollForAll: true), 4);

            // stopAfter == 2 on [0.8, 0.5, 0.4] under OneRollForAll matches direct 20-outcome enumeration
            float[] chances = { 0.8f, 0.5f, 0.4f };
            float independent = ValueModel.ExpectedDispelCount(chances, 2, false);
            float oneRoll = ValueModel.ExpectedDispelCount(chances, 2, true);
            // Independent: P(>=1) + P(>=2); always in (0, 2]
            Assert.True(independent > 1.2f && independent < 1.8f);
            // OneRollForAll on [0.8, 0.5, 0.4] with stopAfter=2: outcomes in [0, 0.5) hit >=2 -> 0.5 * 2 + (0.8 - 0.5) * 1 = 1.3
            Assert.Equal(1.3f, oneRoll, 4);
        }

        [Theory]
        [InlineData(18f, false, 0.5f, 18f)]
        [InlineData(18f, true, 0.5f, 9f)]
        [InlineData(18f, true, 1.5f, 18f)]
        [InlineData(0f, true, 0.5f, 0f)]
        [InlineData(-4f, true, 0.5f, 0f)]
        [InlineData(float.NaN, true, 0.5f, 0f)]
        [InlineData(float.PositiveInfinity, true, 0.5f, 0f)]
        [InlineData(18f, true, float.NaN, 18f)]
        [InlineData(18f, true, 0f, 18f)]
        public void EffectiveMoveRangeAppliesPendingMobilityFactorSafely(
            float rawMoveRange, bool armedNotStarted, float speedFactor, float expected)
        {
            Assert.Equal(expected, ToggleLockRules.EffectiveMoveRange(rawMoveRange, armedNotStarted, speedFactor), 4);
        }

        [Theory]
        // ★ v0.5.80 review2: the real path at Mobility's speed. The Cambion Bard's 10.9 m walk on a 13.5 m move: no.
        [InlineData(10.9f, 13.5f, 0.5f, false)]
        [InlineData(6.5f, 13.5f, 0.5f, true)]
        [InlineData(7.0f, 13.5f, 0.5f, true)]    // within the dispatcher's 0.3 m slack
        [InlineData(7.1f, 13.5f, 0.5f, false)]
        // A Trickster's fast Mobility keeps full speed.
        [InlineData(10.9f, 13.5f, 1.5f, true)]
        [InlineData(0f, 13.5f, 0.5f, true)]      // no walk
        // Unread values fail closed.
        [InlineData(float.NaN, 13.5f, 0.5f, false)]
        [InlineData(5f, float.NaN, 0.5f, false)]
        [InlineData(5f, 0f, 0.5f, false)]
        [InlineData(-1f, 13.5f, 0.5f, false)]
        public void MobilityWalkFitsReadsTheRealPathAtMobilitySpeed(float pathLength, float moveRange, float speedFactor, bool expected)
        {
            Assert.Equal(expected, ToggleLockRules.MobilityWalkFits(pathLength, moveRange, speedFactor));
        }
    }
}
