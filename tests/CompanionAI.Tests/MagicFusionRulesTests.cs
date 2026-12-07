using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI_Pathfinder.Tests
{
    public class MagicFusionRulesTests
    {
        [Fact]
        public void DisabledSetting_NeverRestrictsOrWithholds()
        {
            Assert.False(MagicFusionRules.IsRestrictedSpellbookCast(false, true, false, false, false));
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(false, true, false, false, false, true, false));
            Assert.False(MagicFusionRules.WithholdCandidate(false, true, false, false, false, true, true, true, false, false));
        }

        [Theory]
        [InlineData(true, false, true, false, true)]   // unfused spellbook cast (incl. cantrip)
        [InlineData(true, false, true, true, false)]   // fused spell -> never restricted
        [InlineData(true, false, true, false, false)]  // held touch charge -> already paid, free delivery
        [InlineData(true, true, false, false, false)]  // consumable scroll/wand/potion
        [InlineData(false, false, false, false, false)] // non-spellbook class ability / weapon / item
        public void IsRestrictedSpellbookCast_ScopesStrictlyToUnfusedNonHeldSpellbookCasts(
            bool hasSpellbook, bool fromItem, bool shouldCheck, bool isFusion, bool isHeldTouch)
        {
            bool expected = shouldCheck && !isFusion && !isHeldTouch;
            Assert.Equal(expected, MagicFusionRules.IsRestrictedSpellbookCast(
                magicFusionOnly: true,
                hasSpellbook: hasSpellbook,
                fromItem: fromItem,
                isFusion: isFusion,
                isHeldTouch: isHeldTouch));
        }

        [Fact]
        public void Stage1Gate_WithholdsPurelyOffensiveUnfusedSpellbookSpellsAndCantrips()
        {
            Assert.True(MagicFusionRules.WithholdBeforeEvaluation(
                magicFusionOnly: true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                hasOffensiveEffect: true, hasHelpfulPotential: false));
        }

        [Fact]
        public void Stage1Gate_SparesFusionsItemsNonSpellbookAndDualPurposeOrSupportSpells()
        {
            // Magic Fusion spell with offensive effect is always admitted.
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(
                true, hasSpellbook: true, fromItem: false, isFusion: true, isHeldTouch: false,
                hasOffensiveEffect: true, hasHelpfulPotential: false));

            // Held touch charge is always admitted.
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: true,
                hasOffensiveEffect: true, hasHelpfulPotential: false));

            // Quick-slot offensive scroll is unaffected.
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(
                true, hasSpellbook: true, fromItem: true, isFusion: false, isHeldTouch: false,
                hasOffensiveEffect: true, hasHelpfulPotential: false));

            // Non-spellbook offensive ability (e.g. Demon Charge, Bombs, Kinetic Blast) is unaffected.
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(
                true, hasSpellbook: false, fromItem: false, isFusion: false, isHeldTouch: false,
                hasOffensiveEffect: true, hasHelpfulPotential: false));

            // Pure buff / summon / heal has no offensive effect -> spared.
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                hasOffensiveEffect: false, hasHelpfulPotential: true));

            // Dual-purpose spells (Cure Wounds, Dispel Magic, Vampiric Touch, Reduce Person) wait for Stage 2.
            Assert.False(MagicFusionRules.WithholdBeforeEvaluation(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                hasOffensiveEffect: true, hasHelpfulPotential: true));
        }

        [Fact]
        public void Stage2Gate_DualPurposeAndDispelCases()
        {
            // Cure Light Wounds on ally ("heal") -> allowed.
            Assert.False(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("heal"),
                targetsHostileEnemy: false, dispelsOrRemoves: false, freesTurnedAlly: false,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("heal")));

            // Cure Light Wounds on undead enemy ("dmg") -> withheld.
            Assert.True(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("dmg"),
                targetsHostileEnemy: true, dispelsOrRemoves: false, freesTurnedAlly: false,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("dmg")));

            // Vampiric Touch ("dmg+...") -> offensive on enemy, withheld.
            Assert.True(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("dmg+buff"),
                targetsHostileEnemy: true, dispelsOrRemoves: false, freesTurnedAlly: false,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("dmg+buff")));

            // Dispel Magic on ally -> allowed.
            Assert.False(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("dispel +14 (1)"),
                targetsHostileEnemy: false, dispelsOrRemoves: true, freesTurnedAlly: false,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("dispel +14 (1)")));

            // Dispel Magic freeing a dominated ally -> allowed.
            Assert.False(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("frees Seelah 85% from an enemy's control"),
                targetsHostileEnemy: false, dispelsOrRemoves: true, freesTurnedAlly: true,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("frees Seelah 85% from an enemy's control")));

            // Dispel Magic or Arcana Theft stripping an enemy's buffs -> withheld.
            Assert.True(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("dispel +18 (2)"),
                targetsHostileEnemy: true, dispelsOrRemoves: true, freesTurnedAlly: false,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("dispel +18 (2)")));

            // Point dispel ending harmful areas ("ends areas ...") -> allowed even near enemies.
            Assert.False(MagicFusionRules.WithholdCandidate(
                true, hasSpellbook: true, fromItem: false, isFusion: false, isHeldTouch: false,
                isOffensiveReason: MagicFusionRules.HasOffensiveReason("ends areas +12 (1 there)"),
                targetsHostileEnemy: true, dispelsOrRemoves: true, freesTurnedAlly: false,
                healsOrBuffsAlly: MagicFusionRules.HasSupportiveReason("ends areas +12 (1 there)")));
        }

        [Theory]
        [InlineData("dmg", true, false)]
        [InlineData("dmg:cdg", true, false)]
        [InlineData("dmg:death-risk+cc", true, false)]
        [InlineData("cc+debuff", true, false)]
        [InlineData("mark", true, false)]
        [InlineData("maneuver", true, false)]
        [InlineData("aura 3 enemies", true, false)]
        [InlineData("buff+aura 2 allies, 3 enemies", false, true)]
        [InlineData("aura 2 allies, 3 enemies", false, true)]
        [InlineData("aura 4 allies", false, true)]
        [InlineData("heal", false, true)]
        [InlineData("cleanse (50% after suppression)", false, true)]
        [InlineData("summon (1 of its own fighting: x0.8)", false, true)]
        [InlineData("restore", false, true)]
        [InlineData("enchant", false, true)]
        [InlineData("suppresses what hinders", false, true)]
        [InlineData("ends areas +10 (1 there)", false, true)]
        [InlineData("extends 2", false, true)]
        [InlineData("regains psionic focus", false, true)]
        [InlineData("frees Seelah 100% from an enemy's control", false, true)]
        [InlineData("loses caster buff -3.0+friendly fire", false, false)]
        [InlineData("", false, false)]
        [InlineData(null, false, false)]
        public void ReasonScanners_HandleBoundaryTokens(string why, bool expectedOffensive, bool expectedSupportive)
        {
            Assert.Equal(expectedOffensive, MagicFusionRules.HasOffensiveReason(why));
            Assert.Equal(expectedSupportive, MagicFusionRules.HasSupportiveReason(why));
        }

        [Fact]
        public void ReasonScanners_FreeingTokenDetection()
        {
            Assert.True(MagicFusionRules.HasFreeingReason("frees Seelah 85% from an enemy's control"));
            Assert.True(MagicFusionRules.HasFreeingReason("buff+frees Seelah 85% from an enemy's control"));
            Assert.False(MagicFusionRules.HasFreeingReason("dispel +10 (1)"));
            Assert.False(MagicFusionRules.HasFreeingReason(null));
        }

        [Fact]
        public void HotRules_ZeroAllocationWarmMicrocheck()
        {
            float sink = 0f;
            for (int i = 0; i < 64; i++)
            {
                if (MagicFusionRules.HasOffensiveReason("dmg:cdg+cc")) sink += 1f;
                if (MagicFusionRules.HasSupportiveReason("buff+aura 2 allies, 3 enemies")) sink += 1f;
                if (MagicFusionRules.HasFreeingReason("frees Seelah 100% from an enemy's control")) sink += 1f;
                if (MagicFusionRules.WithholdCandidate(true, true, false, false, false, true, true, false, false, false)) sink += 1f;
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                if (MagicFusionRules.WithholdBeforeEvaluation(true, true, false, (i & 1) == 0, false, true, false)) sink += 1f;
                if (MagicFusionRules.HasOffensiveReason("dmg:cdg+cc")) sink += 1f;
                if (MagicFusionRules.HasSupportiveReason("buff+aura 2 allies, 3 enemies")) sink += 1f;
                if (MagicFusionRules.WithholdCandidate(true, true, false, false, false, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0, false, false)) sink += 1f;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(sink > 0f);
            Assert.Equal(0L, allocated);
        }
    }
}
