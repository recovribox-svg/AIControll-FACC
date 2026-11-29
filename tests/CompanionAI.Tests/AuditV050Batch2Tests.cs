using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>
    /// ★ v0.5.0 audit Batch 2 unit tests: PERF-01 pre-approach invariance rules and PERF-02 allocation-free PoisonDoses.
    /// </summary>
    public class AuditV050Batch2Tests
    {
        [Fact]
        public void Perf01_CanScoreBeforeApproach_AllowsPlainUnitAbilityAndRejectsEveryPositionOrTimeTerm()
        {
            Assert.True(ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, false, false, false));

            // Every position/time-dependent term of ScoreAbility must opt out of pre-approach scoring.
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(true, false, false, false, false, false, false));
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(false, true, false, false, false, false, false));
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(false, false, true, false, false, false, false));
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(false, false, false, true, false, false, false));
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, true, false, false));
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, false, true, false));
            Assert.False(ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, false, false, true));
        }

        [Fact]
        public void Perf01_ShouldSkipApproach_PrunesNonPositiveAndSubItemBarScoresOnly()
        {
            Assert.True(ApproachPruningRules.ShouldSkipApproach(0f, 1f, 0f));
            Assert.True(ApproachPruningRules.ShouldSkipApproach(-5f, 1f, 0f));
            Assert.True(ApproachPruningRules.ShouldSkipApproach(float.NaN, 1f, 0f));
            Assert.False(ApproachPruningRules.ShouldSkipApproach(0.1f, 1f, 0f));

            // Item bar: preScore * itemDelivery < itemBar skips PlanApproach; >= itemBar continues.
            Assert.True(ApproachPruningRules.ShouldSkipApproach(8f, 0.5f, 5f));
            Assert.False(ApproachPruningRules.ShouldSkipApproach(10f, 0.5f, 5f));
            Assert.False(ApproachPruningRules.ShouldSkipApproach(12f, 1f, 5f));
        }

        [Fact]
        public void Perf02_PoisonDoses_MatchesReferenceRecurrenceAndAllocatesZeroBytes()
        {
            // Reference implementation (allocating) for numerical verification across normal and >8 save counts.
            static float Reference(float fail, int laterRounds, int savesToEnd)
            {
                float f = fail < 0f ? 0f : fail > 1f ? 1f : fail;
                int saves = Math.Max(1, savesToEnd);
                var on = new float[saves];
                on[0] = 1f;
                float doses = 1f;
                for (int t = 0; t < laterRounds; t++)
                {
                    var next = new float[saves];
                    for (int k = 0; k < saves; k++)
                    {
                        doses += on[k] * f;
                        next[k] += on[k] * f;
                        if (k + 1 < saves) next[k + 1] += on[k] * (1f - f);
                    }
                    on = next;
                }
                return doses;
            }

            foreach (float f in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                foreach (int rounds in new[] { 0, 1, 5, 10 })
                {
                    foreach (int saves in new[] { 1, 2, 3, 12 })
                    {
                        float expected = Reference(f, rounds, saves);
                        float actual = ValueModel.PoisonDoses(f, rounds, saves);
                        Assert.InRange(Math.Abs(actual - expected), 0f, 1e-5f);
                    }
                }
            }

            // Warm up scratch buffer, then verify 10,000 calls allocate 0 bytes on the current thread.
            ValueModel.PoisonDoses(0.65f, 6, 2);
            long before = GC.GetAllocatedBytesForCurrentThread();
            float sink = 0f;
            for (int i = 0; i < 10000; i++)
                sink += ValueModel.PoisonDoses(0.65f, 6, 2);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(sink > 10000f);
            Assert.Equal(0L, allocated);
        }
    }
}
