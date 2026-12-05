using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.6.70: which debilitating buffs the companion veto treats as permanent.</summary>
    public sealed class PermanentAfflictionRulesTests
    {
        [Fact]
        public void Petrification_WithNothingEndingIt_IsPermanent()
        {
            var lasting = PermanentAfflictionRules.Classify(debilitating: true, endsOnRoundSave: false,
                endsWithFightOrHeal: false, removedAfterCombatBySetting: false);
            Assert.Equal(AfflictionLasting.Permanent, lasting);
            Assert.True(PermanentAfflictionRules.MayBePermanent(lasting));
            Assert.True(PermanentAfflictionRules.IsPermanentNow(lasting, false));
            Assert.True(PermanentAfflictionRules.IsPermanentNow(lasting, true));
        }

        [Theory]
        [InlineData(false, false, false, false)]   // nothing debilitating
        [InlineData(true, true, false, false)]     // a save each round ends it (Hold Person)
        [InlineData(true, false, true, false)]     // ends with the fight or on any heal
        [InlineData(true, false, true, true)]      // ends with the fight whatever the option
        [InlineData(false, false, false, true)]
        public void EndsOnItsOwn_IsNotPermanent(bool debilitating, bool roundSave, bool fightOrHeal, bool bySetting)
        {
            var lasting = PermanentAfflictionRules.Classify(debilitating, roundSave, fightOrHeal, bySetting);
            Assert.Equal(AfflictionLasting.NotPermanent, lasting);
            Assert.False(PermanentAfflictionRules.MayBePermanent(lasting));
            Assert.False(PermanentAfflictionRules.IsPermanentNow(lasting, false));
            Assert.False(PermanentAfflictionRules.IsPermanentNow(lasting, true));
        }

        [Fact]
        public void RemoveWhenCombatEnded_FollowsTheDifficultyOption()
        {
            var lasting = PermanentAfflictionRules.Classify(debilitating: true, endsOnRoundSave: false,
                endsWithFightOrHeal: false, removedAfterCombatBySetting: true);
            Assert.Equal(AfflictionLasting.PermanentUnlessRemovedAfterCombat, lasting);
            Assert.True(PermanentAfflictionRules.MayBePermanent(lasting));
            Assert.True(PermanentAfflictionRules.IsPermanentNow(lasting, removeAnnoyingBuffsAfterCombat: false));
            Assert.False(PermanentAfflictionRules.IsPermanentNow(lasting, removeAnnoyingBuffsAfterCombat: true));
        }
    }
}
