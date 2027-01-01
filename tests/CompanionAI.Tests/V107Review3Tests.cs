using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    // v1.0.7 review3 (v1.0.7 review2 playtest): what a confused or held ally still does for its side.
    public class V107Review3Tests
    {
        [Theory]
        [InlineData(0.75f, 3f, 3f, 0.25f)]      // confused for the whole fight: it acts normally one time in four
        [InlineData(0.75f, 1f, 3f, 0.75f)]      // for one round of three
        [InlineData(1f, 10f, 3f, 0f)]           // held past the end of the fight
        [InlineData(1f, 1f, 4f, 0.75f)]
        [InlineData(2f, 4f, 4f, 0f)]            // never below nothing
        [InlineData(0f, 3f, 3f, 1f)]
        [InlineData(1f, 0f, 3f, 1f)]            // it ends now
        [InlineData(1f, 3f, 0f, 1f)]            // no round left to lose
        public void AnAllyActsForTheRoundsNothingTakesFromIt(float lost, float left, float horizon, float share) =>
            Assert.Equal(share, ValueModel.ActsShare(lost, left, horizon), 3);

        [Fact]
        public void UnreadNumbersTakeNothing()
        {
            Assert.Equal(1f, ValueModel.ActsShare(float.NaN, 2f, 3f));
            Assert.Equal(1f, ValueModel.ActsShare(1f, float.NaN, 3f));
            Assert.Equal(1f, ValueModel.ActsShare(1f, 2f, float.NaN));
        }

        // An aura that travels with an enemy (a Vescavor's gibber): not entered lightly, and not kept out of all fight.
        [Theory]
        [InlineData(0, 1f)]
        [InlineData(1, 0.5f)]
        [InlineData(2, 0f)]
        [InlineData(7, 0f)]
        public void EachRoundLostOutsideMakesKeepingOutWorthLess(int rounds, float share) => Assert.Equal(share, AuraRules.Patience(rounds));

        [Theory]
        [InlineData(0.15f, 30f, true, true, 4.5f)]     // the Vrock: fails six in ten, one confused round in four, Camellia beside it
        [InlineData(0.15f, 30f, true, false, 2.25f)]   // the enemy is nearest where it was going
        [InlineData(0.15f, 30f, false, false, 0f)]
        [InlineData(0f, 30f, true, true, 0f)]          // immune
        [InlineData(0.15f, 0f, true, true, 0f)]
        public void AConfusedUnitMayStrikeItsOwnSide(float turn, float attack, bool here, bool there, float harm) =>
            Assert.Equal(harm, AuraRules.OwnSideHarm(turn, attack, here, there), 3);

        /// <summary>A unit beside a gibber (half a metre from its edge), its bearer walking 9 m a move: what the walk's action is
        /// worth after the chance to lose it, the round inside and its own side's harm.</summary>
        private static float Walk(float action, float fail, float metresOut, int keptOut)
        {
            const float worth = 30f;
            float avoided = AuraRules.AvoidedShare(metresOut, 9f, true) * AuraRules.Patience(keptOut);
            return action * (1f - fail) - AuraRules.DangerLevel(fail / 3f, 0f) * avoided * worth / 3f * 2f;
        }

        [Fact]
        public void ItIsEnteredByTheImmuneByTheLikelyAndByThoseWithNothingBetter()
        {
            Assert.Equal(11.9f, Walk(11.9f, 0f, 6f, 0), 3);               // immune, or its save passed earlier: nothing changes
            Assert.True(Walk(11.9f, 0.6f, 0.5f, 0) < 10.1f);              // the Vrock had a Stunning Screech worth 10.1 where it stood
            Assert.True(Walk(11.9f, 0.6f, 0.5f, 0) > 0.5f);               // with nothing else to do it still goes in
            Assert.True(Walk(8f, 0.6f, 6f, 0) < 0.5f);                    // further off it waits for the bearer once
            Assert.True(Walk(8f, 0.6f, 6f, 1) > 0.5f);                    // and no longer than that
        }
    }
}
