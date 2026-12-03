using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class PotionHandoffTests
    {
        [Theory]
        [InlineData(true, true, false, true)]
        [InlineData(false, true, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, true, false)]
        public void OnlyFriendTargetableQuickSlotPotionsQualify(bool quickSlot, bool friends, bool personal, bool offered)
        {
            Assert.Equal(offered, PotionHandoffRules.CanOffer(quickSlot, friends, personal));
        }

        [Theory]
        [InlineData(false, false, false, true)]
        [InlineData(true, false, false, false)]
        [InlineData(false, true, false, false)]
        [InlineData(false, false, true, false)]
        public void HandoffRequiresAnotherNonSummonedAlly(bool self, bool enemy, bool summoned, bool eligible)
        {
            Assert.Equal(eligible, PotionHandoffRules.CanReceive(self, enemy, summoned));
        }

        [Theory]
        [InlineData(true, true, true)]     // holds the same potion and can drink it: no hand-over
        [InlineData(true, false, false)]   // downed or helpless: the hand-over stays
        [InlineData(false, true, false)]   // does not hold it
        [InlineData(false, false, false)]
        public void AllyHoldingTheSamePotionDrinksItsOwn(bool holdsSame, bool canDrink, bool refused)
        {
            Assert.Equal(refused, PotionHandoffRules.RecipientDrinksOwn(holdsSame, canDrink));
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.49f, 0f)]
        [InlineData(0.5f, 0.25f)]
        [InlineData(0.8f, 0.64f)]
        [InlineData(1f, 1f)]
        [InlineData(1.2f, 1f)]
        public void SpentItemReviveIsExtremelyReluctant(float staysUp, float expected)
        {
            Assert.Equal(expected, ValueModel.SpentReviveChance(staysUp), 3);
        }

        [Fact]
        public void SpentItemReviveNeverExceedsTheSlotShare()
        {
            for (float p = 0f; p <= 1f; p += 0.05f)
                Assert.True(ValueModel.SpentReviveChance(p) <= p + 1e-6f);
            Assert.Equal(0f, ValueModel.SpentReviveChance(float.NaN));
        }
    }
}
