// ★ v0.5.0 roadmap Batch 7A: unit tests for victim grapple concentration checks, swallowed/grappled ally rescue
// priority on enemy TargetWorth, and Bull Rush grapple breaks.
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class Roadmap7aVictimGrappleTests
    {
        [Fact]
        public void GrappleConcentration_MatchesExactShifterGrabTargetBuffRule()
        {
            // Native DC = 10 + initiatorCmb + spellLevel; RuleCheckConcentration has no nat-1 / nat-20 auto result.
            Assert.Equal(28, VictimGrappleRules.GrappleConcentrationDc(initiatorCmb: 15, spellLevel: 3));
            // Concentration 18 vs DC 28 -> needs 10+ on d20 -> 11/20 = 0.55.
            Assert.Equal(0.55f, VictimGrappleRules.GrappleConcentrationChance(casterConcentration: 18, initiatorCmb: 15, spellLevel: 3), 4);
            // Impossible check (needs 21+ on d20) -> 0.0 (no nat-20 auto-success in RuleCheckConcentration).
            Assert.Equal(0f, VictimGrappleRules.GrappleConcentrationChance(casterConcentration: 7, initiatorCmb: 15, spellLevel: 3), 4);
            // Guaranteed check (needs 1 or less on d20) -> 1.0 (no nat-1 auto-fail in RuleCheckConcentration).
            Assert.Equal(1f, VictimGrappleRules.GrappleConcentrationChance(casterConcentration: 27, initiatorCmb: 15, spellLevel: 3), 4);
            // Negative spellLevel clamps at 0 (cantrips / non-spell SLAs).
            Assert.Equal(25, VictimGrappleRules.GrappleConcentrationDc(initiatorCmb: 15, spellLevel: -2));
        }

        [Fact]
        public void HeldAllyRescueBonus_RanksSwallowedAbovePinnedAboveGrappledAndHalvesSummons()
        {
            float companionWorth = ValueModel.PerRound(12);
            float swallowed = VictimGrappleRules.HeldAllyRescueBonus(companionWorth, swallowed: true, pinned: false, isSummon: false);
            float pinned = VictimGrappleRules.HeldAllyRescueBonus(companionWorth, swallowed: false, pinned: true, isSummon: false);
            float grappled = VictimGrappleRules.HeldAllyRescueBonus(companionWorth, swallowed: false, pinned: false, isSummon: false);
            float swallowedSummon = VictimGrappleRules.HeldAllyRescueBonus(companionWorth, swallowed: true, pinned: false, isSummon: true);

            Assert.Equal(companionWorth, swallowed, 3);
            Assert.True(swallowed > pinned && pinned > grappled && grappled > 0f);
            Assert.Equal(swallowed * ValueModel.SummonFactor, swallowedSummon, 3);
            Assert.Equal(0f, VictimGrappleRules.HeldAllyRescueBonus(float.NaN, true, false, false));
        }

        [Fact]
        public void CapRescueBonus_PreventsMultiSwallowOverflow()
        {
            float max = ValueModel.PerRound(12) * 2f;
            Assert.Equal(max, VictimGrappleRules.CapRescueBonus(max * 3f, max), 3);
            Assert.Equal(15f, VictimGrappleRules.CapRescueBonus(15f, max), 3);
            Assert.Equal(0f, VictimGrappleRules.CapRescueBonus(-5f, max), 3);
        }

        [Fact]
        public void BullRushReleaseStrength_RewardsShovingGrapplerInBothModes()
        {
            // Ordinary RT Bull Rush fallback is 0; holding a pinned companion lifts it to 0.75, grappled to 0.40.
            Assert.Equal(0f, VictimGrappleRules.BullRushReleaseStrength(false, false, false, 0f), 4);
            Assert.Equal(0.2f, VictimGrappleRules.BullRushReleaseStrength(false, false, false, 0.2f), 4);
            Assert.Equal(0.75f, VictimGrappleRules.BullRushReleaseStrength(true, victimPinned: true, victimIsSummon: false, fallbackStrength: 0f), 4);
            Assert.Equal(0.40f, VictimGrappleRules.BullRushReleaseStrength(true, victimPinned: false, victimIsSummon: false, fallbackStrength: 0.2f), 4);
            Assert.Equal(0.20f, VictimGrappleRules.BullRushReleaseStrength(true, victimPinned: false, victimIsSummon: true, fallbackStrength: 0f), 4);
        }
    }
}
