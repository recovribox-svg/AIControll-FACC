using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ Flash Step: the target the game's AbilityCustomFlashStep.SelectTarget picks, and its attacks.</summary>
    public sealed class FlashStepRulesTests
    {
        [Fact]
        public void NearestOfTheRememberedEnemies()
        {
            Assert.Equal(1, FlashStepRules.NearestIndex(new[] { 6f, 2f, 4f }));
            Assert.Equal(0, FlashStepRules.NearestIndex(new[] { 1f }));
        }

        [Fact]
        public void TieKeepsTheEarlierEnemy()
        {
            // Native: replaced only when strictly nearer (DistanceTo(current) > DistanceTo(unit)).
            Assert.Equal(0, FlashStepRules.NearestIndex(new[] { 3f, 3f, 5f }));
            Assert.Equal(1, FlashStepRules.NearestIndex(new[] { 5f, 3f, 3f }));
        }

        [Fact]
        public void NoEnemyNoTarget()
        {
            Assert.Equal(-1, FlashStepRules.NearestIndex(new float[0]));
            Assert.Equal(-1, FlashStepRules.NearestIndex(null));
        }

        [Fact]
        public void CorpseNearerTheLandingTakesTheAttack()
        {
            // The list keeps corpses: one at 1.5 m is chosen over the living enemy at 2 m, and nothing lands.
            float[] remembered = { 2f /* living */, 1.5f /* corpse */ };
            Assert.Equal(1, FlashStepRules.NearestIndex(remembered));
        }

        [Fact]
        public void FlashShotAddsOneAttack()
        {
            Assert.Equal(1, FlashStepRules.Attacks(false));
            Assert.Equal(2, FlashStepRules.Attacks(true));
        }
    }
}
