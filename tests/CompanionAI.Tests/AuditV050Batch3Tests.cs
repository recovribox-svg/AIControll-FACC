using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>
    /// ★ v0.5.0 audit Batch 3 unit tests: LOGIC-03 BookCopyRules, LOGIC-04 NaN/CriticalAllies guards, SUM-01 heal thresholds.
    /// </summary>
    public class AuditV050Batch3Tests
    {
        [Fact]
        public void Logic03_EqualOrStrongerReadySlotDominatesItem_SlotsFirstPreserved()
        {
            // Equal CL, equal DC, equal Standard slot, ready now -> slot wins (slots before items).
            Assert.True(BookCopyRules.SlotCopyDominatesItem(
                copyAvailable: true, copyAllowed: true, copySlotAffordable: true,
                BookCopyRules.SlotStandard, BookCopyRules.SlotStandard,
                copyCasterLevel: 10, itemCasterLevel: 10, copyDc: 18, itemDc: 18,
                copyMayBeWithheldByPolicy: false, out bool defer));
            Assert.False(defer);

            // Stronger spellbook slot dominates weaker scroll.
            Assert.True(BookCopyRules.SlotCopyDominatesItem(
                true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard,
                14, 7, 22, 14, false, out _));
        }

        [Fact]
        public void Logic03_StrictlyBetterItemOrUnaffordableSlotIsNotSuppressed()
        {
            // Higher CL scroll (CL 15 Dispel scroll vs CL 8 slot) is allowed through.
            Assert.False(BookCopyRules.SlotCopyDominatesItem(
                true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard,
                8, 15, 16, 16, false, out bool deferCl));
            Assert.False(deferCl);

            // Higher DC scroll is allowed through.
            Assert.False(BookCopyRules.SlotCopyDominatesItem(
                true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard,
                10, 10, 16, 20, false, out _));

            // Faster Move/Swift potion vs Standard spellbook copy is allowed through.
            Assert.False(BookCopyRules.SlotCopyDominatesItem(
                true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotMove,
                10, 10, 16, 16, false, out _));

            // Standard action already spent -> Standard spellbook copy unaffordable, Move potion allowed.
            Assert.False(BookCopyRules.SlotCopyDominatesItem(
                true, true, copySlotAffordable: false, BookCopyRules.SlotStandard, BookCopyRules.SlotMove,
                10, 10, 16, 16, false, out _));

            // Conservative (Progressive) offensive slot defers suppression until ApplyProgressive runs.
            Assert.False(BookCopyRules.SlotCopyDominatesItem(
                true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard,
                10, 10, 18, 18, copyMayBeWithheldByPolicy: true, out bool deferPolicy));
            Assert.True(deferPolicy);
        }

        [Fact]
        public void Logic04_RiskMathAndValueModel_GuardNaNInputsSafely()
        {
            Assert.Equal(0f, RiskMath.ChanceAtLeast(float.NaN, 10f));
            Assert.Equal(0f, RiskMath.ChanceAtLeast(10f, float.NaN));
            Assert.Equal(0f, RiskMath.AttackDropChance(float.NaN, 0.05f, 10f, 2f, 20f));
            Assert.Equal(0f, RiskMath.RoundDropChance(float.NaN, 15f));
            Assert.Equal(0f, RiskMath.RoundDropChance(20f, float.NaN));
            Assert.Equal(0f, RiskMath.ExpectedTakenIfStillUp(float.NaN, 15f));
            Assert.Equal(0f, RiskMath.ExpectedTakenIfStillUp(20f, float.NaN));
            Assert.False(float.IsNaN(ValueModel.PoisonDoses(float.NaN, 4, 2)));
            Assert.False(float.IsNaN(ValueModel.KnockdownAreaCost(20f, float.NaN, true, 5f)));
        }

        [Fact]
        public void Logic04_RealTimePacing_WakesOnCriticalAllyAndClampsInterval()
        {
            var then = new RealTimePacing.Snapshot { Hp = 50, EngagedBy = 0, Enemies = 3, Areas = 0, Allies = 5, CriticalAllies = 0 };
            var crit = new RealTimePacing.Snapshot { Hp = 50, EngagedBy = 0, Enemies = 3, Areas = 0, Allies = 5, CriticalAllies = 1 };
            Assert.False(RealTimePacing.ShouldWake(10.0, 11.5, then, then));
            Assert.True(RealTimePacing.ShouldWake(10.0, 11.5, then, crit));
            // Healing an ally out of critical does not spuriously wake.
            Assert.False(RealTimePacing.ShouldWake(10.0, 11.5, crit, then));

            // Bad/extreme interval values clamp cleanly to [0.2, 3.0] and NaN cooldown returns 0.
            Assert.Equal(0f, RealTimePacing.QuietSeconds(false, float.NaN, 0.5f));
            Assert.Equal(RealTimePacing.MaxQuietSeconds, RealTimePacing.QuietSeconds(false, 4f, 0.0f), 3);
            Assert.Equal(0f, RealTimePacing.QuietSeconds(false, 4f, 10f));
        }

        [Fact]
        public void Sum01_HealThresholdFraction_AppliesPotionThresholdToSelfAndHandoffPotionsOnly()
        {
            // Potion (self OR PotionForOther handoff) uses PotionHealThresholdPercent directly.
            Assert.Equal(0.65f, BookCopyRules.HealThresholdFraction(isPotion: true, potionHealThresholdPercent: 65, healAtHpPercent: 30), 3);
            // Spell, scroll, or wand uses HealAtHPPercent + 20 percentage points (min 35%).
            Assert.Equal(0.50f, BookCopyRules.HealThresholdFraction(isPotion: false, potionHealThresholdPercent: 65, healAtHpPercent: 30), 3);
            Assert.Equal(0.35f, BookCopyRules.HealThresholdFraction(isPotion: false, potionHealThresholdPercent: 65, healAtHpPercent: 10), 3);
        }
    }
}
