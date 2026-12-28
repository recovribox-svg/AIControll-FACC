using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.3 review6: the pure rules behind the review5 playtest fixes and the Tabletop Tweaks check.</summary>
    public sealed class V103Review6Tests
    {
        [Theory]
        [InlineData(1, 1)]
        [InlineData(4, 1)]
        [InlineData(5, 2)]
        [InlineData(8, 2)]
        [InlineData(9, 3)]
        [InlineData(13, 4)]
        [InlineData(17, 5)]
        [InlineData(20, 5)]
        public void BlackBladeStrikeFollowsTheBladesLevel(int level, int damage) =>
            Assert.Equal(damage, BuffExtraRules.BlackBladeStrike(level));

        [Fact]
        public void PiercingIsWorthTheResistanceItPasses()
        {
            // SR 25 against +12: a 13 or more on the die (40 %); Piercing: 8 or more (65 %).
            float now = ResistanceRule.PassChance(false, false, true, false, 25, 12);
            float pierced = ResistanceRule.PassChance(false, false, true, false, 25 - MetamagicRodRules.PiercingResistance, 12);
            Assert.Equal(0.25f, pierced - now, 3);
            Assert.Equal(0.25f / now, MetamagicRodRules.PiercingShare(now, pierced), 3);
            Assert.Equal(0f, MetamagicRodRules.PiercingShare(1f, 1f));     // no resistance to pierce
            Assert.Equal(0f, MetamagicRodRules.PiercingShare(0f, 0.2f));   // a cast worth nothing is not multiplied
        }

        [Fact]
        public void KnockingOutTheCasterCostsMoreThanItsLastHitPoints()
        {
            // The review5 log: arcan at 20 % HP inside its own Incendiary Runes. Fewer hit points left must never make the blast cheaper.
            float before = 0f;
            foreach (float hp in new[] { 80f, 40f, 20f, 10f, 5f })
            {
                float cost = BurstRules.AllyCost(12f, hp, 60f, hp);
                if (hp <= 20f) Assert.True(cost >= before, hp + " HP: " + cost + " after " + before);
                before = cost;
            }
        }
    }
}
