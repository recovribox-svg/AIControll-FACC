using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class V060Review2Tests
    {
        [Theory]
        [InlineData(false, 0.05f, false, true, false, false, true, 0f)]   // Unread AFCA with harmful payload (Detonate / kamikaze): 0
        [InlineData(false, 0.05f, false, false, false, false, true, 0f)]  // Marker with harmful payload: 0
        [InlineData(false, 0.05f, false, true, false, false, false, 0.5f)] // Safe unread AFCA (Quiver / PhoenixGift): keeps 0.5
        [InlineData(true, 0.8f, false, false, true, false, true, 0.8f)]    // Recognized buff with AFCA side effect (Rage): keeps CombatValue
        [InlineData(false, 0.05f, true, false, true, false, true, 0.8f)]   // Enchantment carrier: keeps 0.8
        [InlineData(true, 0.4f, false, true, true, true, true, 0f)]        // Item below 0.5: still rejected
        public void BuffFallbackQuality_RejectsUnreadableHarmfulFactActionsWhilePreservingSafeAndRecognized(
            bool recognized, float combatValue, bool enchants, bool onlyUnrecognized,
            bool limitedUse, bool item, bool harmfulFactActions, float expected)
        {
            Assert.Equal(expected, ValueModel.BuffFallbackQuality(
                recognized, combatValue, enchants, onlyUnrecognized, limitedUse, item, harmfulFactActions), 4);
        }

        [Fact]
        public void WalkUpperBound_AppliesWalkShareDeliveryClampAndArcherTouch()
        {
            Assert.Equal(0f, ApproachPruningRules.WalkUpperBound(0f, 1f, 1f, false), 4);
            Assert.Equal(0f, ApproachPruningRules.WalkUpperBound(-2f, 1f, 1f, false), 4);
            Assert.Equal(0f, ApproachPruningRules.WalkUpperBound(float.NaN, 1f, 1f, false), 4);
            Assert.Equal(0f, ApproachPruningRules.WalkUpperBound(10f, 0f, 1f, false), 4);
            Assert.Equal(0f, ApproachPruningRules.WalkUpperBound(10f, 1f, float.NaN, false), 4);

            // Standard spell with full delivery and non-item: 0.9 * preScore.
            Assert.Equal(9f, ApproachPruningRules.WalkUpperBound(10f, 1f, 1f, false), 4);
            // Values > 1f clamp at 1f so bound never inflates.
            Assert.Equal(9f, ApproachPruningRules.WalkUpperBound(10f, 1.5f, 1.2f, false), 4);
            // Consumable (0.8) + arcane failure (0.5) + archer touch enemy (0.5): 10 * 0.8 * 0.9 * 0.5 * 0.5 = 1.8.
            Assert.Equal(1.8f, ApproachPruningRules.WalkUpperBound(10f, 0.8f, 0.5f, true), 4);
        }

        [Fact]
        public void ShouldSkipWalkBelowBar_RejectsCantripsAndSubItemBounds()
        {
            // Light / Guidance / Resistance (preScore 0.1..0.2 => walkUpper 0.09..0.18 < MinMainValue 0.5).
            Assert.True(ApproachPruningRules.ShouldSkipWalkBelowBar(0.09f, 0.5f));
            Assert.True(ApproachPruningRules.ShouldSkipWalkBelowBar(0.499f, 0.5f));
            Assert.False(ApproachPruningRules.ShouldSkipWalkBelowBar(0.5f, 0.5f));

            // Item bar (e.g. 5.0): rejects walkUpper below bar, admits at/above bar.
            Assert.True(ApproachPruningRules.ShouldSkipWalkBelowBar(4.5f, 5f));
            Assert.False(ApproachPruningRules.ShouldSkipWalkBelowBar(5f, 5f));

            // Non-positive / NaN always skipped.
            Assert.True(ApproachPruningRules.ShouldSkipWalkBelowBar(0f, 0.5f));
            Assert.True(ApproachPruningRules.ShouldSkipWalkBelowBar(float.NaN, 0.5f));
        }

        [Fact]
        public void CanBeatCandidate_RespectsBetterToleranceAndAimAffectedTieBreak()
        {
            Assert.True(ApproachPruningRules.CanBeatCandidate(0.5f, false, hasBest: false, bestValue: 0f, bestAimAffected: false));
            Assert.False(ApproachPruningRules.CanBeatCandidate(float.NaN, true, hasBest: true, bestValue: 1f, bestAimAffected: false));

            // Equal value: only wins tie when candidate affects its aimed target and current best does not.
            Assert.False(ApproachPruningRules.CanBeatCandidate(10f, true, hasBest: true, bestValue: 10f, bestAimAffected: true));
            Assert.True(ApproachPruningRules.CanBeatCandidate(10f, true, hasBest: true, bestValue: 10f, bestAimAffected: false));
            Assert.False(ApproachPruningRules.CanBeatCandidate(10f, false, hasBest: true, bestValue: 10f, bestAimAffected: false));

            // Strict dominance past 1e-3 * max(1, |best|): best=10 has tol=0.01.
            Assert.False(ApproachPruningRules.CanBeatCandidate(10.005f, false, hasBest: true, bestValue: 10f, bestAimAffected: true));
            Assert.True(ApproachPruningRules.CanBeatCandidate(10.02f, false, hasBest: true, bestValue: 10f, bestAimAffected: true));
        }

        [Fact]
        public void CanImproveWalkTargets_PreservesProgressiveViableAndBossAlternatives()
        {
            // Non-progressive: dominated against best -> skip.
            Assert.False(ApproachPruningRules.CanImproveWalkTargets(
                walkUpperBound: 4f, candidateAimAffected: true,
                hasBest: true, bestValue: 10f, bestAimAffected: true,
                progressive: false, isOffensive: true,
                hasBestViable: false, bestViableValue: 0f, bestViableAimAffected: true, viableThreshold: 0.5f,
                hitsBoss: false, hasBestBoss: false, bestBossValue: 0f, bestBossAimAffected: true));

            // Progressive: best=10 (low save), no bestViable yet, walkUpper=4 >= 0.5 -> must NOT skip (could become bestViable).
            Assert.True(ApproachPruningRules.CanImproveWalkTargets(
                walkUpperBound: 4f, candidateAimAffected: true,
                hasBest: true, bestValue: 10f, bestAimAffected: true,
                progressive: true, isOffensive: true,
                hasBestViable: false, bestViableValue: 0f, bestViableAimAffected: true, viableThreshold: 0.5f,
                hitsBoss: false, hasBestBoss: false, bestBossValue: 0f, bestBossAimAffected: true));

            // Progressive: already have best=10 and bestViable=6 -> walkUpper=4 cannot beat either (and not a boss).
            Assert.False(ApproachPruningRules.CanImproveWalkTargets(
                walkUpperBound: 4f, candidateAimAffected: true,
                hasBest: true, bestValue: 10f, bestAimAffected: true,
                progressive: true, isOffensive: true,
                hasBestViable: true, bestViableValue: 6f, bestViableAimAffected: true, viableThreshold: 0.5f,
                hitsBoss: false, hasBestBoss: false, bestBossValue: 0f, bestBossAimAffected: true));

            // Progressive: hitsBoss=true and no bestBoss yet -> must NOT skip even though dominated for best and bestViable.
            Assert.True(ApproachPruningRules.CanImproveWalkTargets(
                walkUpperBound: 4f, candidateAimAffected: true,
                hasBest: true, bestValue: 10f, bestAimAffected: true,
                progressive: true, isOffensive: true,
                hasBestViable: true, bestViableValue: 6f, bestViableAimAffected: true, viableThreshold: 0.5f,
                hitsBoss: true, hasBestBoss: false, bestBossValue: 0f, bestBossAimAffected: true));

            // Progressive: already have bestBoss=5 -> walkUpper=4 is dominated on all three tracks.
            Assert.False(ApproachPruningRules.CanImproveWalkTargets(
                walkUpperBound: 4f, candidateAimAffected: true,
                hasBest: true, bestValue: 10f, bestAimAffected: true,
                progressive: true, isOffensive: true,
                hasBestViable: true, bestViableValue: 6f, bestViableAimAffected: true, viableThreshold: 0.5f,
                hitsBoss: true, hasBestBoss: true, bestBossValue: 5f, bestBossAimAffected: true));
        }

        [Fact]
        public void SwarmRowTracking_SkipsUnchangedZoneAndUnaffectedAllies()
        {
            // Non-waiting swarm: changes only when zone membership changes.
            Assert.False(ValueModel.SwarmRowChanged(false, false, false, false, true));
            Assert.False(ValueModel.SwarmRowChanged(true, true, false, true, false));
            Assert.True(ValueModel.SwarmRowChanged(false, true, false, false, false));
            Assert.True(ValueModel.SwarmRowChanged(true, false, false, false, false));

            // Centre-waiting swarm: changes when zone changes OR inner-circle membership changes.
            Assert.False(ValueModel.SwarmRowChanged(true, true, true, false, false));
            Assert.True(ValueModel.SwarmRowChanged(true, true, true, false, true));
            Assert.True(ValueModel.SwarmRowChanged(true, true, true, true, false));

            // Ally touched iff in swarm zone or (centre-waiting swarm && covered by swarm area).
            Assert.False(ValueModel.SwarmRowTouchesAlly(false, false, true));
            Assert.True(ValueModel.SwarmRowTouchesAlly(true, false, false));
            Assert.False(ValueModel.SwarmRowTouchesAlly(false, true, false));
            Assert.True(ValueModel.SwarmRowTouchesAlly(false, true, true));
        }
    }
}
