using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.5.80 review2 (author request): spells, abilities, potions, scrolls, wands in that order.</summary>
    public class HealOrderRulesTests
    {
        private static float[] Sources(float spell, float ability, float potion, float scroll, float wand = 0f) =>
            new[] { spell, ability, potion, scroll, wand };

        [Fact]
        public void SourcesAreOrderedSpellAbilityPotionScrollWand()
        {
            Assert.True(HealSource.Spell < HealSource.Ability);
            Assert.True(HealSource.Ability < HealSource.Potion);
            Assert.True(HealSource.Potion < HealSource.Scroll);
            Assert.True(HealSource.Scroll < HealSource.Wand);
            Assert.Equal(5, HealOrderRules.SourceCount);
            Assert.Equal(HealOrderRules.SourceCount - 1, (int)HealSource.Wand);
        }

        [Theory]
        // Wands come last: a comparable scroll, potion, ability or spell is used first.
        [InlineData(0f, 0f, 0f, 30f, 40f, 3)]
        [InlineData(0f, 0f, 25f, 0f, 40f, 2)]
        [InlineData(0f, 20f, 0f, 0f, 40f, 1)]
        [InlineData(30f, 0f, 0f, 0f, 40f, 0)]
        // A wand alone, or a wand whose heal is more than twice any other.
        [InlineData(0f, 0f, 0f, 0f, 40f, 4)]
        [InlineData(0f, 0f, 15f, 15f, 40f, 4)]
        public void WandsComeLast(float spell, float ability, float potion, float scroll, float wand, int expected)
        {
            Assert.Equal(expected, HealOrderRules.ChosenSource(Sources(spell, ability, potion, scroll, wand)));
        }

        [Theory]
        // A comparable spell heal comes first, even when the potion heals more.
        [InlineData(25f, 0f, 40f, 0f, 0)]
        [InlineData(20f, 0f, 40f, 0f, 0)]
        // A spell heal worth under half of the best is no comparable heal: the potion stays.
        [InlineData(10f, 0f, 40f, 0f, 2)]
        // Abilities before potions and scrolls; potions before scrolls.
        [InlineData(0f, 30f, 40f, 50f, 1)]
        [InlineData(0f, 0f, 30f, 50f, 2)]
        [InlineData(0f, 0f, 20f, 50f, 3)]
        [InlineData(0f, 0f, 0f, 50f, 3)]
        // The first source is the best anyway.
        [InlineData(60f, 30f, 40f, 0f, 0)]
        // No heal from any source.
        [InlineData(0f, 0f, 0f, 0f, -1)]
        [InlineData(-5f, 0f, 0f, 0f, -1)]
        public void TheEarliestComparableSourceIsUsed(float spell, float ability, float potion, float scroll, int expected)
        {
            Assert.Equal(expected, HealOrderRules.ChosenSource(Sources(spell, ability, potion, scroll)));
        }

        [Fact]
        public void UnreadValuesNeverChooseASource()
        {
            Assert.Equal(-1, HealOrderRules.ChosenSource(null));
            Assert.Equal(2, HealOrderRules.ChosenSource(Sources(float.NaN, 0f, 30f, 0f)));
            Assert.Equal(-1, HealOrderRules.ChosenSource(Sources(float.NaN, float.NaN, 0f, 0f)));
        }

        [Fact]
        public void NamesForTheLog()
        {
            Assert.Equal("spell", HealOrderRules.Name(HealSource.Spell));
            Assert.Equal("ability", HealOrderRules.Name(HealSource.Ability));
            Assert.Equal("potion", HealOrderRules.Name(HealSource.Potion));
            Assert.Equal("scroll", HealOrderRules.Name(HealSource.Scroll));
            Assert.Equal("wand", HealOrderRules.Name(HealSource.Wand));
        }
    }
}
