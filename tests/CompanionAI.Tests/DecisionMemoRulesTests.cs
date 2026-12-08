using System;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.8.0 Slice 3.2: unit tests for pure DecisionMemoRules keys, winner selection, affine scoring, and 0-byte warm paths.</summary>
    public sealed class DecisionMemoRulesTests
    {
        [Fact]
        public void CanonicalFloatBits_FoldsSignedZeroAndNaNAndPreservesDistinctValues()
        {
            Assert.Equal(DecisionMemoRules.CanonicalFloatBits(0f), DecisionMemoRules.CanonicalFloatBits(-0f));
            Assert.Equal(0, DecisionMemoRules.CanonicalFloatBits(-0f));
            Assert.Equal(DecisionMemoRules.CanonicalFloatBits(float.NaN), DecisionMemoRules.CanonicalFloatBits(-float.NaN));
            Assert.NotEqual(DecisionMemoRules.CanonicalFloatBits(1.5f), DecisionMemoRules.CanonicalFloatBits(1.5001f));
            Assert.NotEqual(DecisionMemoRules.CanonicalFloatBits(float.PositiveInfinity), DecisionMemoRules.CanonicalFloatBits(float.NegativeInfinity));
        }

        [Fact]
        public void ProjectileFootprintKey_MatchesIdenticalAndSeparatesEveryDimension()
        {
            var baseline = new ProjectileFootprintKey(
                isLine: true, sparesAllies: true,
                launchX: 1.5f, launchY: 0.0f, launchZ: -2.25f,
                dirX: 0.6f, dirY: 0.8f, range: 18f, halfWidth: 0.75f);

            var negZeroCopy = new ProjectileFootprintKey(
                isLine: true, sparesAllies: true,
                launchX: 1.5f, launchY: -0.0f, launchZ: -2.25f,
                dirX: 0.6f, dirY: 0.8f, range: 18f, halfWidth: 0.75f);

            Assert.Equal(baseline, negZeroCopy);
            Assert.Equal(baseline.GetHashCode(), negZeroCopy.GetHashCode());
            Assert.True(baseline == negZeroCopy);

            // Sensitivity on every line field
            Assert.NotEqual(baseline, new ProjectileFootprintKey(false, true, 1.5f, 0f, -2.25f, 0.6f, 0.8f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, false, 1.5f, 0f, -2.25f, 0.6f, 0.8f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.6f, 0f, -2.25f, 0.6f, 0.8f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.5f, 0.5f, -2.25f, 0.6f, 0.8f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.5f, 0f, -2.0f, 0.6f, 0.8f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.5f, 0f, -2.25f, 0.61f, 0.8f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.5f, 0f, -2.25f, 0.6f, 0.79f, 18f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.5f, 0f, -2.25f, 0.6f, 0.8f, 19f, 0.75f));
            Assert.NotEqual(baseline, new ProjectileFootprintKey(true, true, 1.5f, 0f, -2.25f, 0.6f, 0.8f, 18f, 1.5f));

            // For cones (isLine == false), halfWidth is normalized to 0
            var coneA = new ProjectileFootprintKey(false, false, 0f, 0f, 0f, 1f, 0f, 9f, 0.75f);
            var coneB = new ProjectileFootprintKey(false, false, 0f, 0f, 0f, 1f, 0f, 9f, 2.5f);
            Assert.Equal(coneA, coneB);
            Assert.Equal(coneA.GetHashCode(), coneB.GetHashCode());
        }

        [Fact]
        public void SummonTierKey_MatchesEqualAndSeparatesEveryField()
        {
            var key = new SummonTierKey(
                spellbookId: 1, resourceId: 2, effectiveSpellLevel: 4, concentration: 18,
                rangeBits: DecisionMemoRules.CanonicalFloatBits(9.144f), metamagicMask: 8,
                abilityType: 1, spellSchool: 3, actionSlot: 3, flags: DecisionMemoRules.FlagPointSummon | DecisionMemoRules.FlagDaily);

            var same = new SummonTierKey(1, 2, 4, 18, DecisionMemoRules.CanonicalFloatBits(9.144f), 8, 1, 3, 3,
                DecisionMemoRules.FlagPointSummon | DecisionMemoRules.FlagDaily);
            Assert.Equal(key, same);
            Assert.Equal(key.GetHashCode(), same.GetHashCode());
            Assert.True(key == same);

            Assert.NotEqual(key, new SummonTierKey(2, 2, 4, 18, key.RangeBits, 8, 1, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 3, 4, 18, key.RangeBits, 8, 1, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 5, 18, key.RangeBits, 8, 1, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 19, key.RangeBits, 8, 1, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 18, 0, 8, 1, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 18, key.RangeBits, 16, 1, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 18, key.RangeBits, 8, 2, 3, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 18, key.RangeBits, 8, 1, 4, 3, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 18, key.RangeBits, 8, 1, 3, 4, key.Flags));
            Assert.NotEqual(key, new SummonTierKey(1, 2, 4, 18, key.RangeBits, 8, 1, 3, 3, 0));
        }

        [Fact]
        public void SelectTierWinners_PicksTopTwoUnblockedPositiveAndBreaksTiesEarliest()
        {
            var items = new[]
            {
                new SummonSiblingInput(0, 18.0f, hasLegalAim: true, blocked: true),   // blocked: ineligible
                new SummonSiblingInput(1, 0.0f, hasLegalAim: true, blocked: false),   // zero: ineligible
                new SummonSiblingInput(2, 50.0f, hasLegalAim: false, blocked: false), // no legal aim: ineligible
                new SummonSiblingInput(3, 14.5f, hasLegalAim: true, blocked: false),  // #3 tie first at 14.5
                new SummonSiblingInput(4, 14.5f, hasLegalAim: true, blocked: false),  // second at 14.5
                new SummonSiblingInput(5, 22.0f, hasLegalAim: true, blocked: false),  // highest -> primary=5, fallback=3
            };

            DecisionMemoRules.SelectTierWinners(items, items.Length, out int primary, out int fallback);
            Assert.Equal(5, primary);
            Assert.Equal(3, fallback);

            // Single valid candidate -> fallback -1
            var single = new[]
            {
                new SummonSiblingInput(0, 10.0f, hasLegalAim: true, blocked: true),
                new SummonSiblingInput(1, 7.5f, hasLegalAim: true, blocked: false),
            };
            DecisionMemoRules.SelectTierWinners(single, single.Length, out primary, out fallback);
            Assert.Equal(1, primary);
            Assert.Equal(-1, fallback);

            // Empty / all blocked -> -1, -1
            DecisionMemoRules.SelectTierWinners(null, 0, out primary, out fallback);
            Assert.Equal(-1, primary);
            Assert.Equal(-1, fallback);
        }

        [Fact]
        public void SummonRawValueAndApplyAffinePostScore_MatchEngineFormulasExactly()
        {
            float rawDretch = DecisionMemoRules.SummonRawValue(
                baseWorth: 24.0f, shadowShare: 0.6f, catchesAllies: true, crowd: 0.75f, easy: 0.85f, summonRole: 1.25f);
            float expectedRaw = (24.0f * 0.6f) * 0.7f * 0.75f * 0.85f * 1.25f;
            Assert.Equal(expectedRaw, rawDretch, precision: 5);

            float rawSafe = DecisionMemoRules.SummonRawValue(
                baseWorth: 20.0f, shadowShare: 1.0f, catchesAllies: false, crowd: 1.0f, easy: 1.0f, summonRole: 1.0f);
            Assert.Equal(20.0f, rawSafe, precision: 5);

            float final = DecisionMemoRules.ApplyAffinePostScore(
                raw: rawDretch, deliveryChance: 0.85f, provokeStopChance: 0.20f, provokeCost: 1.75f, concentrationChance: 0.90f);
            float delivered = rawDretch * 0.85f;
            float expectedFinal = (delivered - (delivered * 0.20f + 1.75f)) * 0.90f;
            Assert.Equal(expectedFinal, final, precision: 5);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float WarmPass(SummonSiblingInput[] scratch, int seed)
        {
            int bits = DecisionMemoRules.CanonicalFloatBits((seed & 1) == 0 ? 0f : -0f);
            var fp1 = new ProjectileFootprintKey((seed & 2) == 0, (seed & 4) == 0, 1.2f, 0f, -3.4f, 0.6f, 0.8f, 18f, 0.75f);
            var fp2 = new ProjectileFootprintKey((seed & 2) == 0, (seed & 4) == 0, 1.2f, -0f, -3.4f, 0.6f, 0.8f, 18f, 0.75f);
            var tk = new SummonTierKey(1, 0, 4, 18, bits, 0, 1, 2, 3, DecisionMemoRules.FlagPointSummon);
            int hash = fp1.GetHashCode() ^ fp2.GetHashCode() ^ tk.GetHashCode();
            DecisionMemoRules.SelectTierWinners(scratch, scratch.Length, out int p, out int f);
            float raw = DecisionMemoRules.SummonRawValue(18f, 1f, (seed & 1) == 0, 0.8f, 0.9f, 1.1f);
            float scored = DecisionMemoRules.ApplyAffinePostScore(raw, 0.9f, 0.1f, 0.5f, 0.95f);
            return scored + p + f + (fp1.Equals(fp2) ? 1f : 0f) + (hash & 1);
        }

        [Fact]
        public void HotRules_AllocateZeroBytesWhenWarm()
        {
            var scratch = new[]
            {
                new SummonSiblingInput(0, 12f, hasLegalAim: true, blocked: false),
                new SummonSiblingInput(1, 18f, hasLegalAim: true, blocked: false),
                new SummonSiblingInput(2, 9f, hasLegalAim: true, blocked: false),
            };
            float sink = 0f;
            for (int i = 0; i < 64; i++) sink += WarmPass(scratch, i);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) sink += WarmPass(scratch, i);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0L, allocated);
            Assert.True(sink > 0f);
        }
    }
}
