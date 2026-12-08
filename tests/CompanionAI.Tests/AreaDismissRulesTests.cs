using System;
using CompanionAI_Pathfinder.Tactics;
using Newtonsoft.Json;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.8.0 Slice 3.1: unit tests for pure AreaDismissRules, post-combat setting compatibility, and 0-byte warm paths.</summary>
    public sealed class AreaDismissRulesTests
    {
        [Fact]
        public void CombatDismissWorth_WhenEnemiesInsideOutweighAllies_ReturnsZero()
        {
            float worth = AreaDismissRules.CombatDismissWorth(
                netAreaWorth: -8.5f,
                enemiesInside: 2,
                blockedMeleeAllies: 2,
                blockedAllyWeight: 20f,
                minMainValue: 1.0f,
                buffMargin: 0.15f);

            Assert.Equal(0f, worth, precision: 4);
        }

        [Fact]
        public void CombatDismissWorth_WhenAlliesHarmedInsideOutweighEnemies_ReturnsNetWithoutLaneBonus()
        {
            float worth = AreaDismissRules.CombatDismissWorth(
                netAreaWorth: 14.2f,
                enemiesInside: 1,
                blockedMeleeAllies: 2,
                blockedAllyWeight: 30f,
                minMainValue: 1.0f,
                buffMargin: 0.15f);

            Assert.Equal(14.2f, worth, precision: 4);
        }

        [Fact]
        public void CombatDismissWorth_WhenZeroEnemiesInsideAndMeleeAllyBlocked_AppliesFloorAndCap()
        {
            // Small blocked ally still clears minMainValue + buffMargin floor
            float small = AreaDismissRules.CombatDismissWorth(
                netAreaWorth: 0f,
                enemiesInside: 0,
                blockedMeleeAllies: 1,
                blockedAllyWeight: 1.0f,
                minMainValue: 1.0f,
                buffMargin: 0.15f);
            Assert.Equal(1.15f, small, precision: 4);

            // Mid-weight ally scales with 0.65 factor
            float scaled = AreaDismissRules.CombatDismissWorth(
                netAreaWorth: 2.0f,
                enemiesInside: 0,
                blockedMeleeAllies: 1,
                blockedAllyWeight: 6.0f,
                minMainValue: 1.0f,
                buffMargin: 0.15f);
            Assert.Equal(2.0f + 6.0f * AreaDismissRules.BlockedLaneWeightFactor, scaled, precision: 4);

            // Heavy front-liner caps bonus at floor + MaxBlockedLaneBonusAboveFloor
            float capped = AreaDismissRules.CombatDismissWorth(
                netAreaWorth: 0f,
                enemiesInside: 0,
                blockedMeleeAllies: 2,
                blockedAllyWeight: 40f,
                minMainValue: 1.0f,
                buffMargin: 0.15f);
            Assert.Equal(1.15f + AreaDismissRules.MaxBlockedLaneBonusAboveFloor, capped, precision: 4);
        }

        [Fact]
        public void CombatDismissWorth_WhenZeroEnemiesAndZeroBlockedAndNonPositiveNet_ReturnsZero()
        {
            Assert.Equal(0f, AreaDismissRules.CombatDismissWorth(0f, 0, 0, 0f, 1f, 0.15f), precision: 4);
            Assert.Equal(0f, AreaDismissRules.CombatDismissWorth(-3f, 0, 0, 10f, 1f, 0.15f), precision: 4);
            Assert.Equal(0f, AreaDismissRules.CombatDismissWorth(float.NaN, 0, 1, 10f, 1f, 0.15f), precision: 4);
            Assert.Equal(0f, AreaDismissRules.CombatDismissWorth(float.PositiveInfinity, 0, 1, 10f, 1f, 0.15f), precision: 4);
        }

        [Theory]
        [InlineData(true, true, false, true, true, true, true, true, false, 0, true)]
        [InlineData(true, true, false, true, true, true, true, true, false, 2, true)]
        [InlineData(false, true, false, true, true, true, true, true, false, 0, false)]
        [InlineData(true, false, false, true, true, true, true, true, false, 0, false)]
        [InlineData(true, true, true, true, true, true, true, true, false, 0, false)]
        [InlineData(true, true, false, false, true, true, true, true, false, 0, false)]
        [InlineData(true, true, false, true, false, true, true, true, false, 0, false)]
        [InlineData(true, true, false, true, true, false, true, true, false, 0, false)]
        [InlineData(true, true, false, true, true, true, false, true, false, 0, false)]
        [InlineData(true, true, false, true, true, true, true, false, false, 0, false)]
        [InlineData(true, true, false, true, true, true, true, true, true, 0, false)]
        [InlineData(true, true, false, true, true, true, true, true, false, 3, false)]
        [InlineData(true, true, false, true, true, true, true, true, false, -1, false)]
        public void ShouldAutoDismissOutOfCombat_EnforcesEveryGate(
            bool toggle, bool mod, bool inCombat, bool canAct, bool live, bool owned,
            bool harmful, bool available, bool blocked, int failures, bool expected)
        {
            Assert.Equal(expected, AreaDismissRules.ShouldAutoDismissOutOfCombat(
                toggle, mod, inCombat, canAct, live, owned, harmful, available, blocked, failures));
        }

        [Fact]
        public void ShouldThrottleOocAttempt_EnforcesCooldownAndHandlesEdges()
        {
            Assert.False(AreaDismissRules.ShouldThrottleOocAttempt(10f, float.NegativeInfinity));
            Assert.True(AreaDismissRules.ShouldThrottleOocAttempt(10.5f, 10.0f));
            Assert.False(AreaDismissRules.ShouldThrottleOocAttempt(11.0f, 10.0f));
            Assert.False(AreaDismissRules.ShouldThrottleOocAttempt(12.5f, 10.0f));
            Assert.False(AreaDismissRules.ShouldThrottleOocAttempt(float.NaN, 10.0f));
        }

        [Fact]
        public void IsLaneBlockActive_HonorsModeWindowsAndMovementCap()
        {
            // Real-time window & move cap
            Assert.True(AreaDismissRules.IsLaneBlockActive(true, 10.0, 22.0, 2, 1, 0.5f));
            Assert.False(AreaDismissRules.IsLaneBlockActive(true, 23.0, 22.0, 2, 1, 0.5f));
            Assert.False(AreaDismissRules.IsLaneBlockActive(true, 10.0, 22.0, 2, 1, 2.0f));

            // Turn-based round window & move cap
            Assert.True(AreaDismissRules.IsLaneBlockActive(false, 0, 0, 3, 3, 0f));
            Assert.True(AreaDismissRules.IsLaneBlockActive(false, 0, 0, 4, 3, 1.4f));
            Assert.False(AreaDismissRules.IsLaneBlockActive(false, 0, 0, 5, 3, 0f));
            Assert.False(AreaDismissRules.IsLaneBlockActive(false, 0, 0, 2, 3, 0f));
            Assert.False(AreaDismissRules.IsLaneBlockActive(false, 0, 0, 3, 3, -0.1f));
        }

        private sealed class AutoDismissSettingsShape
        {
            public bool AutoDismissPartyHazardsAfterCombat { get; set; } = false;
        }

        [Fact]
        public void AutoDismissSettingShape_DefaultsFalseInLegacyJsonAndRoundTripsTrue()
        {
            var fresh = new AutoDismissSettingsShape();
            Assert.False(fresh.AutoDismissPartyHazardsAfterCombat);

            var legacy = JsonConvert.DeserializeObject<AutoDismissSettingsShape>("{\"AiRecastsSelfBuffs\":true}");
            Assert.NotNull(legacy);
            Assert.False(legacy.AutoDismissPartyHazardsAfterCombat);

            fresh.AutoDismissPartyHazardsAfterCombat = true;
            string json = JsonConvert.SerializeObject(fresh);
            var roundTrip = JsonConvert.DeserializeObject<AutoDismissSettingsShape>(json);
            Assert.NotNull(roundTrip);
            Assert.True(roundTrip.AutoDismissPartyHazardsAfterCombat);
        }

        [Fact]
        public void AreaDismissRules_WarmExecutionAllocatesZeroBytes()
        {
            float sink = 0f;
            for (int i = 0; i < 64; i++)
                sink += WarmPass(i);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
                sink += WarmPass(i);
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0L, alloc);
            Assert.True(sink > 0f);
        }

        private static float WarmPass(int seed)
        {
            float total = AreaDismissRules.CombatDismissWorth((seed & 1) == 0 ? 5f : 0f, (seed & 2) == 0 ? 0 : 1, 1, 8f, 1f, 0.15f);
            if (AreaDismissRules.ShouldAutoDismissOutOfCombat(true, true, false, true, true, true, true, true, false, seed & 1))
                total += 1f;
            if (!AreaDismissRules.ShouldThrottleOocAttempt(12f, 10f))
                total += 1f;
            if (AreaDismissRules.IsLaneBlockActive((seed & 4) == 0, 10d, 20d, 3, 3, 0.25f))
                total += 1f;
            return total;
        }
    }
}
