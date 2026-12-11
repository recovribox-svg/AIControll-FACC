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
            public bool AutoDismissPartyHazardsAfterCombat { get; set; } = true;
            public bool AfterCombatDismissDefaultApplied { get; set; } = true;
            public bool DismissPartyHazardsInCombat { get; set; } = true;
            public bool InCombatDismissDefaultApplied { get; set; } = true;
        }

        /// <summary>★ v0.8.0 review2 (author request): after-combat dismissal on by default. ★ v1.0.0 (author request):
        /// in-combat dismissal on by default too. A file saved before a marker existed is switched on once
        /// (ModSettings.FromJson); a later choice is kept.</summary>
        [Fact]
        public void DismissSettings_DefaultsAndOneTimeSwitch()
        {
            var fresh = new AutoDismissSettingsShape();
            Assert.True(fresh.AutoDismissPartyHazardsAfterCombat);
            Assert.True(fresh.DismissPartyHazardsInCombat);

            // A v0.8.0 file saved the old default (false) and no marker: switched on once.
            const string old = "{\"AiRecastsSelfBuffs\":true,\"AutoDismissPartyHazardsAfterCombat\":false}";
            Assert.True(CompanionAI_Pathfinder.Settings.SettingsSanitizer.SavedBefore(old, "AfterCombatDismissDefaultApplied"));
            // A file that names the marker keeps the player's choice, off included.
            const string chosen = "{\"AutoDismissPartyHazardsAfterCombat\":false,\"AfterCombatDismissDefaultApplied\":true}";
            Assert.False(CompanionAI_Pathfinder.Settings.SettingsSanitizer.SavedBefore(chosen, "AfterCombatDismissDefaultApplied"));
            var kept = JsonConvert.DeserializeObject<AutoDismissSettingsShape>(chosen);
            Assert.False(kept.AutoDismissPartyHazardsAfterCombat);

            // ★ v1.0.0: a v0.9.0 file saved in-combat dismissal off (the old default) without its marker: switched on once.
            const string v090 = "{\"AfterCombatDismissDefaultApplied\":true,\"DismissPartyHazardsInCombat\":false}";
            Assert.True(CompanionAI_Pathfinder.Settings.SettingsSanitizer.SavedBefore(v090, "InCombatDismissDefaultApplied"));
            const string offChosen = "{\"DismissPartyHazardsInCombat\":false,\"InCombatDismissDefaultApplied\":true}";
            Assert.False(CompanionAI_Pathfinder.Settings.SettingsSanitizer.SavedBefore(offChosen, "InCombatDismissDefaultApplied"));
            Assert.False(JsonConvert.DeserializeObject<AutoDismissSettingsShape>(offChosen).DismissPartyHazardsInCombat);

            fresh.DismissPartyHazardsInCombat = false;
            var roundTrip = JsonConvert.DeserializeObject<AutoDismissSettingsShape>(JsonConvert.SerializeObject(fresh));
            Assert.False(roundTrip.DismissPartyHazardsInCombat);
            Assert.True(roundTrip.AutoDismissPartyHazardsAfterCombat);
        }

        /// <summary>★ v0.8.0 review2: a lane is blocked only when the ally's own decision was defeated by the area.</summary>
        [Theory]
        [InlineData(true, false, false, 0f, 10f, true)]    // waited
        [InlineData(false, true, false, 3f, 10f, true)]    // only moved
        [InlineData(false, false, true, 9f, 10f, true)]    // walked through it anyway
        [InlineData(false, false, false, 4.9f, 10f, true)] // settled for under half
        [InlineData(false, false, false, 5.1f, 10f, false)]// a fair alternative: not blocked
        [InlineData(true, false, false, 0f, 0f, false)]    // no approach through the area worth anything
        [InlineData(false, false, false, float.NaN, 10f, false)]
        public void LaneBlockConfirmed_OnlyWhenTheDecisionWasDefeated(bool waited, bool onlyMoved, bool walked, float chosen,
                                                                      float approach, bool expected)
        {
            Assert.Equal(expected, AreaDismissRules.IsLaneBlockConfirmed(waited, onlyMoved, walked, chosen, approach));
        }

        [Fact]
        public void BlockedAllyWeight_ScalesByAreaDanger()
        {
            Assert.Equal(10f, AreaDismissRules.BlockedAllyWeight(10f, 1f), 3);
            Assert.Equal(10f, AreaDismissRules.BlockedAllyWeight(10f, 2.5f), 3);
            Assert.Equal(2.5f, AreaDismissRules.BlockedAllyWeight(10f, 0.25f), 3);
            Assert.Equal(0f, AreaDismissRules.BlockedAllyWeight(10f, 0f), 3);
            Assert.Equal(0f, AreaDismissRules.BlockedAllyWeight(-1f, 0.5f), 3);
            Assert.Equal(0f, AreaDismissRules.BlockedAllyWeight(float.NaN, 0.5f), 3);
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
            if (AreaDismissRules.IsLaneBlockConfirmed((seed & 8) != 0, false, false, seed & 7, 10f))
                total += 1f;
            total += AreaDismissRules.BlockedAllyWeight(4f, (seed & 3) * 0.4f);
            return total;
        }
    }
}
