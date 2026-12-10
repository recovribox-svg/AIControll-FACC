using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ M4 follow-up: Kalavakus' Enslave Soul, read as a soul bond.</summary>
    public sealed class SoulBondRulesTests
    {
        [Theory]
        [InlineData(0.65f, -6, 0.46154f)]   // hits on 8+: on 14+ after -6
        [InlineData(0.30f, -6, 0.8333f)]   // only a natural 20 is left
        [InlineData(0.05f, -6, 0f)]        // a natural 20 always hits
        [InlineData(0.65f, 0, 0f)]
        [InlineData(0f, -6, 0f)]
        public void PreventedShare_DTwentyFaces(float hit, int penalty, float share) =>
            Assert.Equal(share, SoulBondRules.PreventedShare(hit, penalty), 3);

        [Fact]
        public void GuardPerRound_OnlyTheAttacksTheCasterDraws()
        {
            float engaged = SoulBondRules.GuardPerRound(20f, 0.65f, -6, 1f);
            float apart = SoulBondRules.GuardPerRound(20f, 0.65f, -6, 0.25f);
            Assert.Equal(20f * 0.46154f, engaged, 2);
            Assert.Equal(engaged / 4f, apart, 3);
            Assert.Equal(0f, SoulBondRules.GuardPerRound(float.NaN, 0.65f, -6, 1f));
        }

        [Fact]
        public void Value_FailedSaveBindsPassedSaveStaggers()
        {
            float value = SoulBondRules.Value(0.6f, 0.4f, 5f, 3f, 2f, 0f, 10f, 4f);
            Assert.Equal(0.6f * (15f + 2f + 0.5f * 10f) + 0.4f * 4f, value, 3);
        }

        [Fact]
        public void Value_ReleaseNowCountsInFull()
        {
            Assert.Equal(0.5f * 12f, SoulBondRules.Value(0.5f, 0f, 0f, 3f, 0f, 12f, 0f, 0f), 3);
            Assert.Equal(0f, SoulBondRules.Value(float.NaN, float.NaN, -1f, 3f, -2f, float.NaN, -3f, -4f));
        }
    }
}
