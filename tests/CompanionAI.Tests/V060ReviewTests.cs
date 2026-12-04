using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class V060ReviewTests
    {
        [Fact]
        public void NonEnemyGrappleReleaseValue_ReleasesFriendlyOrDamagingTurnedHoldAndLeavesOthersAlone()
        {
            // Friendly party ally (e.g. Domination ended while ShifterGrabInitiatorBuff still holds):
            // always release with positive offer and non-offensive/non-buff reason.
            float friendlyOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                victimIsEnemy: false, victimIsTurnedAlly: false, holdDealsFreeDamage: true,
                holderWorth: 28.0f, victimWorth: 18.0f, freeDamage: 14.3f, out string friendlyReason);
            Assert.Equal("release friendly ally", friendlyReason);
            Assert.True(friendlyOffer >= 28.0f + 18.0f + 28.6f - 1e-4f);

            // Friendly non-damaging hold or zero worth still produces >= 10f release offer.
            float minFriendlyOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                victimIsEnemy: false, victimIsTurnedAlly: false, holdDealsFreeDamage: false,
                holderWorth: 0f, victimWorth: 0f, freeDamage: 0f, out string minFriendlyReason);
            Assert.Equal("release friendly ally", minFriendlyReason);
            Assert.Equal(10f, minFriendlyOffer, 4);

            // Dominated ally with automatic damaging hold (ShifterGrabInitiatorBuff): release ("stopped, not killed").
            float turnedDamagingOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                victimIsEnemy: true, victimIsTurnedAlly: true, holdDealsFreeDamage: true,
                holderWorth: 28.0f, victimWorth: 18.0f, freeDamage: 14.3f, out string turnedReason);
            Assert.Equal("release damaging hold on turned ally", turnedReason);
            Assert.True(turnedDamagingOffer >= 28.0f + 28.6f - 1e-4f);

            // Dominated ally with non-damaging hold falls through to ordinary pricing (0f, null reason).
            float turnedSafeOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                victimIsEnemy: true, victimIsTurnedAlly: true, holdDealsFreeDamage: false,
                holderWorth: 28.0f, victimWorth: 18.0f, freeDamage: 0f, out string turnedSafeReason);
            Assert.Equal(0f, turnedSafeOffer, 5);
            Assert.Null(turnedSafeReason);

            // Ordinary enemy is never forced to release.
            float enemyOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                victimIsEnemy: true, victimIsTurnedAlly: false, holdDealsFreeDamage: true,
                holderWorth: 28.0f, victimWorth: 25.0f, freeDamage: 14.3f, out string enemyReason);
            Assert.Equal(0f, enemyOffer, 5);
            Assert.Null(enemyReason);

            // NaN / Infinity / negative inputs never propagate NaN or negative offers.
            float nanFriendly = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                victimIsEnemy: false, victimIsTurnedAlly: false, holdDealsFreeDamage: true,
                holderWorth: float.NaN, victimWorth: float.PositiveInfinity, freeDamage: -5f, out string nanReason);
            Assert.Equal("release friendly ally", nanReason);
            Assert.Equal(10f, nanFriendly, 4);
        }

        [Fact]
        public void TurnedAllyDamageCost_MatchesCoverage3FriendlyFireAndKillWorth()
        {
            // Sub-lethal hit: twice expected damage.
            Assert.Equal(20f, TurnedAllyRules.TurnedAllyDamageCost(10f, hpLeft: 40f, allyWorth: 60f), 4);

            // Lethal hit (at or above remaining HP): twice HP plus ally's full worth.
            Assert.Equal(140f, TurnedAllyRules.TurnedAllyDamageCost(40f, hpLeft: 40f, allyWorth: 60f), 4);
            Assert.Equal(140f, TurnedAllyRules.TurnedAllyDamageCost(55f, hpLeft: 40f, allyWorth: 60f), 4);

            // Downed ally (0 HP left): full worth.
            Assert.Equal(60f, TurnedAllyRules.TurnedAllyDamageCost(5f, hpLeft: 0f, allyWorth: 60f), 4);

            // Non-positive or non-finite expected damage yields 0; invalid HP/worth clamp safely.
            Assert.Equal(0f, TurnedAllyRules.TurnedAllyDamageCost(0f, hpLeft: 40f, allyWorth: 60f), 4);
            Assert.Equal(0f, TurnedAllyRules.TurnedAllyDamageCost(-3f, hpLeft: 40f, allyWorth: 60f), 4);
            Assert.Equal(0f, TurnedAllyRules.TurnedAllyDamageCost(float.NaN, hpLeft: 40f, allyWorth: 60f), 4);
            Assert.Equal(0f, TurnedAllyRules.TurnedAllyDamageCost(float.PositiveInfinity, hpLeft: 40f, allyWorth: 60f), 4);
            Assert.Equal(0f, TurnedAllyRules.TurnedAllyDamageCost(10f, hpLeft: float.NaN, allyWorth: float.NaN), 4);
        }
    }
}
