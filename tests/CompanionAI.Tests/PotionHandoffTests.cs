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

        [Theory]
        [InlineData(-1, true)]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        [InlineData(5, false)]
        public void CompanionKeepsItsLastQuickSlotHealingPotionForSelf(int healPotionCount, bool keptForSelf)
        {
            Assert.Equal(keptForSelf, PotionHandoffRules.KeepLastHealPotionForSelf(healPotionCount));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public void TheLastHealingPotionMayReviveADownedAlly(int healPotionCount)
        {
            // ★ v0.5.80 review2 (author decision): a downed ally cannot drink its own; the revive price decides.
            Assert.False(PotionHandoffRules.KeepLastHealPotionForSelf(healPotionCount, recipientDowned: true));
        }

        [Theory]
        // Non-healing handoffs stay unrestricted by healing approach guard
        [InlineData(false, true, false, 2, true, true, 0.9f, 1.0f, true)]
        // Harmful area always refused for healing handoffs
        [InlineData(true, false, true, 0, false, true, 0.0f, 1.0f, false)]
        // Exceeding RiskTolerance always refused
        [InlineData(true, false, true, 0, false, false, 0.65f, 0.6f, false)]
        // NaN drop chance or tolerance fails closed
        [InlineData(true, false, true, 0, false, false, float.NaN, 1.0f, false)]
        // Backline/ranged/support/badly-hurt: safe unexposed walk allowed; AoO refused even for downed ally
        [InlineData(true, true, false, 0, false, false, 0.05f, 1.0f, true)]
        [InlineData(true, true, true, 1, false, false, 0.05f, 1.0f, false)]
        // ★ review2 (author decision): an exposed spot only to revive a downed ally, with no AoO and a low drop chance
        [InlineData(true, true, true, 0, true, false, 0.05f, 1.0f, true)]
        [InlineData(true, true, true, 0, true, false, 0.25f, 1.0f, true)]
        [InlineData(true, true, true, 0, true, false, 0.3f, 1.0f, false)]
        [InlineData(true, true, false, 0, true, false, 0.05f, 1.0f, false)]
        // Healthy frontline: standing ally refuses AoO and heavy exposure (> 0.5 * RiskTolerance), allows low exposure/unthreatened
        [InlineData(true, false, false, 1, false, false, 0.05f, 1.0f, false)]
        [InlineData(true, false, false, 0, true, false, 0.55f, 1.0f, false)]
        [InlineData(true, false, false, 0, true, false, 0.45f, 1.0f, true)]
        // Healthy frontline: downed ally rescue allows AoO/exposure within RiskTolerance
        [InlineData(true, false, true, 1, true, false, 0.55f, 0.6f, true)]
        public void HealingHandoffApproachRespectsRoleExposureAndDownedRescue(
            bool healing, bool backlineOrSquishy, bool targetDowned, int provokeAttacks,
            bool exposed, bool inArea, float dropChance, float riskTolerance, bool expected)
        {
            Assert.Equal(expected, PotionHandoffRules.AllowApproach(
                healing, backlineOrSquishy, targetDowned, provokeAttacks, exposed, inArea, dropChance, riskTolerance));
        }
    }
}
