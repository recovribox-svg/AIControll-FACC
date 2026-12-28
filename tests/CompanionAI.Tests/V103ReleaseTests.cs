using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.3 release (review6 playtest): areas the game never handles, and a caster's spell damage bonuses.</summary>
    public sealed class V103ReleaseTests
    {
        [Theory]
        [InlineData(-10, 60, 1.5, true)]     // never ticked, a second and a half and sixty frames on
        [InlineData(0, 60, 1.5, false)]      // ticked in the very first frame
        [InlineData(812, 60, 1.5, false)]
        [InlineData(-10, 2, 6.0, false)]     // a new round moved the clock at once
        [InlineData(-10, 900, 0.0, false)]   // the game was paused
        [InlineData(-10, 30, 1.0, true)]
        public void AreaNeverHandled_NeedsTimeAndFramesWithoutATick(int lastTick, int frames, double seconds, bool never) =>
            Assert.Equal(never, AreaDeliveryRules.NeverHandled(lastTick, frames, seconds));

        [Theory]
        [InlineData(17.5f, 0f, 4, 0, 1, false, 1f, 21.5f)]   // Ice Storm's roll with Signature Ability
        [InlineData(26.25f, 0f, 4, 0, 1, true, 1f, 32.25f)]  // Empower takes the bonus too
        [InlineData(3.5f, 0f, 0, 5, 5, false, 1f, 4.5f)]     // Intense Spells: the first of five missiles
        [InlineData(3.5f, 0f, 0, 5, 1, false, 1f, 8.5f)]
        [InlineData(35f, 0f, 10, 0, 1, false, 1.25f, 56.25f)]
        [InlineData(10.5f, 3f, 0, 0, 1, false, 1f, 13.5f)]   // bigger dice
        [InlineData(20f, 0f, 0, 0, 1, false, 1f, 20f)]
        public void SpellBonus_IsAddedAsTheGameAddsIt(float average, float dice, int bonus, int first, int deliveries, bool empower, float percent, float expected) =>
            Assert.Equal(expected, SpellBonusRules.Apply(average, dice, bonus, first, deliveries, empower, percent), 3);

        [Fact]
        public void SpellBonus_PercentagesAndMeans()
        {
            Assert.Equal(1f, SpellBonusRules.Percent(0, null), 3);
            Assert.Equal(1.5f, SpellBonusRules.Percent(25, 0.2f), 3);
            Assert.Equal(0f, SpellBonusRules.Percent(0, -1.5f), 3);
            Assert.Equal(17.5f, SpellBonusRules.Mean(5, 6, false), 3);
            Assert.Equal(30f, SpellBonusRules.Mean(5, 6, true), 3);
            Assert.Equal(0f, SpellBonusRules.Mean(0, 6, true), 3);
            Assert.Equal(0f, SpellBonusRules.Mean(5, 0, false), 3);
        }
    }
}
