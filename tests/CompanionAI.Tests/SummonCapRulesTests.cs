using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.5.50 review: a summon cap that dismisses the caster's oldest creatures (Isekai's Death Knight cap).</summary>
    public sealed class SummonCapRulesTests
    {
        [Theory]
        [InlineData(2, 5, 2)]    // Death Knight: FixedCap 2 at any level
        [InlineData(0, 9, 1)]    // Shadow Extraction: by level
        [InlineData(0, 10, 2)]
        [InlineData(0, 19, 2)]
        [InlineData(0, 20, 3)]
        public void CapIsFixedOrByLevel(int fixedCap, int level, int expected)
        {
            Assert.Equal(expected, SummonCapRules.ResolveCap(fixedCap, level));
        }

        [Theory]
        [InlineData(3, 2, true, 1)]    // two standing + the new one, cap 2: the oldest goes
        [InlineData(2, 2, true, 0)]    // one standing + the new one
        [InlineData(1, 2, true, 0)]
        [InlineData(2, 2, false, 1)]   // run before the spawn: room for one
        [InlineData(0, 2, false, 0)]
        [InlineData(5, 1, true, 4)]
        public void DismissesOldestOverTheCap(int active, int cap, bool afterSpawn, int expected)
        {
            Assert.Equal(expected, SummonCapRules.CountToDismiss(active, cap, afterSpawn));
        }

        [Theory]
        [InlineData(1f, 10f, 4f, 1f)]      // healthy, long to go: a new one adds nothing
        [InlineData(0.25f, 10f, 4f, 0.25f)] // badly hurt: the new one is worth most of itself
        [InlineData(1f, 1f, 4f, 0.25f)]    // about to vanish
        [InlineData(0f, 10f, 4f, 0f)]
        [InlineData(1f, 10f, 0f, 0f)]
        public void DismissedCreatureTakesItsRemainingWorth(float hp, float roundsLeft, float roundsNew, float expected)
        {
            Assert.Equal(expected, SummonCapRules.DismissedShare(hp, roundsLeft, roundsNew), 3);
        }
    }
}
