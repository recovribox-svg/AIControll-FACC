using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class ResurrectionRulesTests
    {
        [Fact]
        public void AllSevenGatesMustPassToPermitResurrection()
        {
            // Baseline valid scenario: enabled, non-lethal, hard fight, key tank, safe caster, full restore.
            Assert.True(ResurrectionRules.CanConsiderResurrection(
                useResurrectionItems: true,
                killsAfter: false,
                expectedRounds: 4f,
                remainingThreatRatio: 0.75f,
                isTrivial: false,
                deadAllyWorth: 120f,
                keyThreshold: 80f,
                isTankOrHealer: true,
                casterDropRisk: 0.05f,
                urgentLivingAllyNeed: false,
                fullRestore: true,
                postHpRatio: 1.0f,
                followUpHealAvailable: false,
                petOnly: false,
                targetIsPet: false));

            // Gate 1: setting toggle off.
            Assert.False(ResurrectionRules.CanConsiderResurrection(false, false, 4f, 0.75f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, false, false));

            // Gate 2: Sarenrae-style post-buff lethal trap always refused even with toggle on.
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, true, 4f, 0.75f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, false, false));

            // Gate 3: trivial or short/clean-up fight.
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 1.5f, 0.75f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, false, false));
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.30f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, false, false));
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, true, 120f, 80f, true, 0.05f, false, true, 1f, true, false, false));

            // Gate 4: non-key dead ally below threshold and not tank/healer.
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 50f, 80f, false, 0.05f, false, true, 1f, true, false, false));

            // Gate 5: caster unsafe or urgent living ally needs triage first.
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 120f, 80f, true, 0.25f, false, true, 1f, true, false, false));
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 120f, 80f, true, 0.05f, true, true, 1f, true, false, false));

            // Gate 6: partial-HP resurrection requires >= 0.35 post HP ratio OR follow-up heal availability.
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 120f, 80f, true, 0.05f, false, false, 0.15f, false, false, false));
            Assert.True(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 120f, 80f, true, 0.05f, false, false, 0.15f, true, false, false));

            // Gate 7: pet-only spell cannot target non-pets.
            Assert.False(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, true, false));
            Assert.True(ResurrectionRules.CanConsiderResurrection(true, false, 4f, 0.75f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, true, true));
        }

        [Fact]
        public void ScoreResurrection_PrefersFullRestoreAndWarmCallsAllocateZeroBytes()
        {
            float fullScore = ResurrectionRules.ScoreResurrection(
                true, false, 4f, 0.8f, false, 120f, 80f, true, 0.05f, false, true, 1.0f, true, false, false);
            float partialHealedScore = ResurrectionRules.ScoreResurrection(
                true, false, 4f, 0.8f, false, 120f, 80f, true, 0.05f, false, false, 0.15f, true, false, false);
            float gatedOutScore = ResurrectionRules.ScoreResurrection(
                true, true, 4f, 0.8f, false, 120f, 80f, true, 0.05f, false, true, 1.0f, true, false, false);

            Assert.True(fullScore > partialHealedScore && partialHealedScore > 0f);
            Assert.Equal(0f, gatedOutScore);

            float acc = 0f;
            acc += ResurrectionRules.ScoreResurrection(true, false, 4f, 0.8f, false, 120f, 80f, true, 0.05f, false, true, 1f, true, false, false);
            Assert.True(acc > 0f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                acc += ResurrectionRules.ScoreResurrection(true, false, 4f, 0.8f, false, 120f, 80f, true, 0.05f, false, false, 0.15f, true, false, false);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }
}
