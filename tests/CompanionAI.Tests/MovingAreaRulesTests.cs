using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.6.0 review6 (items2 playtest): the rounds a drifting area (Cloudkill) covers a unit standing still.</summary>
    public sealed class MovingAreaRulesTests
    {
        // Cloudkill: radius 20 ft (6.096 m), 10 ft (3.048 m) a round.
        private const float R = 6.096f, V = 3.048f;

        [Fact]
        public void UnitAtTheCentre_StaysTwoRounds()
        {
            Assert.Equal(2f, MovingAreaRules.StayRounds(0f, 0f, 0f, 1f, V, R, 10f), 3);
        }

        [Fact]
        public void UnitAtTheLeadingEdge_StaysFourRounds_TrailingEdgeNone()
        {
            Assert.Equal(4f, MovingAreaRules.StayRounds(0f, R, 0f, 1f, V, R, 10f), 3);
            Assert.Equal(0f, MovingAreaRules.StayRounds(0f, -R, 0f, 1f, V, R, 10f), 3);
        }

        [Fact]
        public void UnitAheadOutside_IsReachedLater_UnitBesideThePathNever()
        {
            // 2R ahead: reached after R/V rounds, left after 3R/V: still 4 rounds inside.
            Assert.Equal(4f, MovingAreaRules.StayRounds(0f, 2f * R, 0f, 1f, V, R, 10f), 3);
            Assert.Equal(0f, MovingAreaRules.StayRounds(2f * R, 0f, 0f, 1f, V, R, 10f), 3);
            Assert.Equal(0f, MovingAreaRules.StayRounds(0f, -2f * R, 0f, 1f, V, R, 10f), 3);
        }

        [Fact]
        public void Cap_AndStillArea()
        {
            Assert.Equal(1.5f, MovingAreaRules.StayRounds(0f, R, 0f, 1f, V, R, 1.5f), 3);
            Assert.Equal(7f, MovingAreaRules.StayRounds(1f, 1f, 0f, 0f, V, R, 7f), 3);   // no direction: does not move
            Assert.Equal(7f, MovingAreaRules.StayRounds(1f, 1f, 0f, 1f, 0f, R, 7f), 3);  // no speed
            Assert.Equal(0f, MovingAreaRules.StayRounds(2f * R, 0f, 0f, 0f, 0f, R, 7f), 3);
            Assert.Equal(0f, MovingAreaRules.StayRounds(0f, 0f, 0f, 1f, V, R, 0f), 3);
        }

        [Fact]
        public void DirectionIsNormalised()
        {
            Assert.Equal(MovingAreaRules.StayRounds(1f, 2f, 0f, 1f, V, R, 10f),
                         MovingAreaRules.StayRounds(1f, 2f, 0f, 7f, V, R, 10f), 3);
        }

        [Theory]
        [InlineData(0f, 0f, 0f, 5f, 0f)]
        [InlineData(0f, 0f, 5f, 0f, 90f)]
        [InlineData(0f, 0f, 0f, -5f, 180f)]
        [InlineData(0f, 0f, -5f, 0f, 270f)]
        [InlineData(1f, 1f, 1f, 1f, 0f)]
        public void YawTowards_MatchesTheGamesForwardRotation(float fx, float fz, float tx, float tz, float expected)
        {
            Assert.Equal(expected, MovingAreaRules.YawTowards(fx, fz, tx, tz), 3);
        }
    }
}
