using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class V060Review3Tests
    {
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void SkipNonEnemyOpportunityAttack_SkipsAnyNonEnemyAndPreservesRealEnemies(
            bool attackerIsEnemyOfTarget, bool expectedSkip)
        {
            Assert.Equal(expectedSkip, TurnedAllyRules.SkipNonEnemyOpportunityAttack(attackerIsEnemyOfTarget));
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(false, false, false)]
        public void SkipOpportunityAttack_TwoArgRuleRemainsUnchangedForExistingTurnedAllyPatch(
            bool aiDriven, bool targetIsTurnedAlly, bool expectedSkip)
        {
            Assert.Equal(expectedSkip, TurnedAllyRules.SkipOpportunityAttack(aiDriven, targetIsTurnedAlly));
        }
    }
}
