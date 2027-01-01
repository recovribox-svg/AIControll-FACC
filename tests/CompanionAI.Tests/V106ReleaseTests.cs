using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    // v1.0.6 (review3 playtest): an aura travels with its bearer.
    public class V106ReleaseTests
    {
        [Theory]
        [InlineData(1.5f, 9.1f, true, 0.16f)]     // a step out of a Bodak's gaze: it follows and the gaze is back
        [InlineData(-3f, 9.1f, true, 0f)]         // still inside
        [InlineData(0f, 9.1f, true, 0f)]
        [InlineData(20f, 9.1f, true, 1f)]         // beyond its walk
        [InlineData(1.5f, 9.1f, false, 1f)]       // held, rooted or down: as an area on the ground
        [InlineData(0f, 0f, true, 1f)]            // no speed
        public void LeavingAnAuraCountsOnlyWhatItsBearerCannotBringBack(float beyond, float walk, bool canWalk, float expected) =>
            Assert.Equal(expected, AuraRules.AvoidedShare(beyond, walk, canWalk), 2);

        [Fact]
        public void TheAvoidedShareNeverFallsWithDistance()
        {
            float last = 0f;
            for (float m = -5f; m < 30f; m += 0.5f)
            {
                float share = AuraRules.AvoidedShare(m, 9.1f, true);
                Assert.InRange(share, last, 1f);
                last = share;
            }
        }

        [Fact]
        public void AnAuraThatDoesNothingToAUnitIsNoDanger() => Assert.Equal(0f, AuraRules.DangerLevel(0f, 0f));

        [Fact]
        public void TheDangerIsTheShareOfTheUnitARoundTakes()
        {
            // A Bodak's gaze on a tenth-level character that fails 60 % of its saves: an even chance, 2.5 levels.
            float gaze = AuraRules.DangerLevel(0.5f * 0.6f * 2.5f / 10f, 0f);
            Assert.InRange(gaze, 0.1f, 0.13f);
            // Staying inside is danger x a third of the unit's worth x 2 (AreaStayCost): the share itself.
            Assert.Equal(0.075f, gaze * 2f / 3f, 3);
            Assert.Equal(1f, AuraRules.DangerLevel(5f, 0f));
            Assert.Equal(0f, AuraRules.DangerLevel(float.NaN, float.NaN));
            Assert.True(AuraRules.DangerLevel(0.1f, 0.2f) > AuraRules.DangerLevel(0.1f, 0f));
        }

        [Fact]
        public void TheAuraRulesAllocateNothing()
        {
            float sum = 0f;
            for (int i = 0; i < 100; i++) sum += AuraRules.AvoidedShare(i, 9f, true) + AuraRules.DangerLevel(0.1f, 0.1f);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) sum += AuraRules.AvoidedShare(i, 9f, true) + AuraRules.DangerLevel(0.1f, 0.1f);
            Assert.Equal(0, System.GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(sum > 0f);
        }
    }
}
