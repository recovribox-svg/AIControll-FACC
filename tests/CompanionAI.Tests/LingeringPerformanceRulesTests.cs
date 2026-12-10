using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.9.0 M4.1: Lingering Performance - a song switched off right after it starts lingers two rounds for free.</summary>
    public sealed class LingeringPerformanceRulesTests
    {
        [Theory]
        [InlineData(true, false, 40f, 5f, true)]    // swift or free restart: always worth the rounds it saves
        [InlineData(false, true, 4f, 6f, true)]     // a move action only while the song would not last the fight
        [InlineData(false, true, 12f, 6f, false)]   // enough rounds for the fight: the move action is worth more
        [InlineData(false, false, 1f, 6f, false)]   // a standard action every third round: never
        [InlineData(false, true, float.NaN, 6f, false)]
        public void PulseAllowed_WeighsTheRestartAction(bool cheap, bool move, float roundsLeft, float expected, bool allowed) =>
            Assert.Equal(allowed, LingeringPerformanceRules.PulseAllowed(cheap, move, roundsLeft, expected));

        [Theory]
        [InlineData(12f, false)]    // just stopped: two rounds of song left
        [InlineData(6f, false)]     // a round left (turn-based: the bard's next turn is when it runs out)
        [InlineData(1.2f, true)]    // about to run out: start it again now
        [InlineData(0f, true)]
        [InlineData(-1f, false)]    // no linger
        [InlineData(float.NaN, false)]
        public void RestartDue_OnlyAsTheLingerRunsOut(float left, bool due) =>
            Assert.Equal(due, LingeringPerformanceRules.RestartDue(left));

        [Fact]
        public void RoundsCovered_TriplesWithTheLinger()
        {
            Assert.Equal(8f, LingeringPerformanceRules.RoundsCovered(8, 1, lingering: false));
            Assert.Equal(24f, LingeringPerformanceRules.RoundsCovered(8, 1, lingering: true));
            Assert.Equal(4f, LingeringPerformanceRules.RoundsCovered(9, 2, lingering: false));
            Assert.Equal(0f, LingeringPerformanceRules.RoundsCovered(0, 1, lingering: true));
            Assert.Equal(0f, LingeringPerformanceRules.RoundsCovered(5, 0, lingering: true));
        }
    }
}
