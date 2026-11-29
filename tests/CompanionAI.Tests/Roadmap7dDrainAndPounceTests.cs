// ★ v0.5.0 roadmap Batch 7D: unit tests for ability-score lethality cliffs, Restoration stat/negative-level triage,
// and Shifter form Pounce credit.
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class Roadmap7dDrainAndPounceTests
    {
        [Fact]
        public void IsCriticallyStatDrained_FlagsCliffAndHalfLossNotHealthyLowStats()
        {
            // Healthy wizard with base Str 7 and 0 damage is NOT stat-drained.
            Assert.False(DrainAndPounceRules.IsCriticallyStatDrained(currentScore: 7, statDamageAndDrain: 0));
            // Healthy gnome with base Str 4 and 0 damage is NOT stat-drained.
            Assert.False(DrainAndPounceRules.IsCriticallyStatDrained(currentScore: 4, statDamageAndDrain: 0));
            // Minor scratch (-2 from 16 -> 14) is NOT critical.
            Assert.False(DrainAndPounceRules.IsCriticallyStatDrained(currentScore: 14, statDamageAndDrain: 2));
            // Shadow drained Str down to 4 (at instant-death cliff) -> critical!
            Assert.True(DrainAndPounceRules.IsCriticallyStatDrained(currentScore: 4, statDamageAndDrain: 6));
            // Half+ drained (18 -> 8, lost 10) -> critical!
            Assert.True(DrainAndPounceRules.IsCriticallyStatDrained(currentScore: 8, statDamageAndDrain: 10));
        }

        [Fact]
        public void StatRestorationValue_ScalesSharplyNearLethalCliff()
        {
            float allyWorth = 100f;
            float minorScratch = DrainAndPounceRules.StatRestorationValue(currentScore: 16, statDamageAndDrain: 2, healPoints: 2.5f, allyWorth: allyWorth);
            float midDrain = DrainAndPounceRules.StatRestorationValue(currentScore: 7, statDamageAndDrain: 7, healPoints: 2.5f, allyWorth: allyWorth);
            float deathCliff = DrainAndPounceRules.StatRestorationValue(currentScore: 3, statDamageAndDrain: 11, healPoints: 2.5f, allyWorth: allyWorth);

            Assert.Equal(0f, DrainAndPounceRules.StatRestorationValue(10, 0, 2.5f, allyWorth));
            Assert.True(deathCliff > midDrain * 3f);
            Assert.True(midDrain > minorScratch * 3f);
            Assert.True(deathCliff > 80f);
        }

        [Fact]
        public void NegativeLevelRestorationValue_PrioritizesHalfDrainedCompanion()
        {
            // Arcan (lvl 4) with 2 negative levels (half drained, 2 from death) vs lvl 12 with 1 negative level.
            float arcanSave = DrainAndPounceRules.NegativeLevelRestorationValue(characterLevel: 4, currentNegativeLevels: 2, levelsRestored: 2, allyWorth: 80f);
            float minorDrain = DrainAndPounceRules.NegativeLevelRestorationValue(characterLevel: 12, currentNegativeLevels: 1, levelsRestored: 1, allyWorth: 80f);

            Assert.Equal(80f, arcanSave, 2);
            Assert.True(arcanSave > minorDrain * 15f);
            Assert.Equal(3, DrainAndPounceRules.EnergyDrainRestoredCount(3, tempHealType: 2, permHealType: 1));
            Assert.Equal(1, DrainAndPounceRules.EnergyDrainRestoredCount(3, tempHealType: 1, permHealType: 0));
            Assert.Equal(0, DrainAndPounceRules.EnergyDrainRestoredCount(3, tempHealType: 0, permHealType: 0));
        }

        [Fact]
        public void ShifterPounceCredit_RewardsMeleeMultiAttackChargeOnlyWhenFormAddsPounce()
        {
            // Griffon 9/14 or Tiger (4 natural attacks, 60 full dmg) when target is at charge range (8m > 2m reach).
            float chargeCredit = DrainAndPounceRules.ShifterPounceCredit(
                fullFormDamage: 60f, naturalAttackCount: 4, grantsPounce: true, alreadyHasPounce: false,
                isRangedForm: false, enemyDistance: 8f, currentReach: 2f, enemyCount: 3);
            // Already in melee with multiple enemies -> smaller follow-up charge credit.
            float meleeMulti = DrainAndPounceRules.ShifterPounceCredit(
                fullFormDamage: 60f, naturalAttackCount: 4, grantsPounce: true, alreadyHasPounce: false,
                isRangedForm: false, enemyDistance: 1.5f, currentReach: 2f, enemyCount: 3);
            // Already has Pounce, no Pounce on form, ranged form, or single attack -> 0.
            Assert.True(chargeCredit > meleeMulti && meleeMulti > 0f);
            Assert.Equal(27f, chargeCredit, 3);
            Assert.Equal(0f, DrainAndPounceRules.ShifterPounceCredit(60f, 4, grantsPounce: true, alreadyHasPounce: true, false, 8f, 2f, 3));
            Assert.Equal(0f, DrainAndPounceRules.ShifterPounceCredit(60f, 4, grantsPounce: false, alreadyHasPounce: false, false, 8f, 2f, 3));
            Assert.Equal(0f, DrainAndPounceRules.ShifterPounceCredit(60f, 4, grantsPounce: true, alreadyHasPounce: false, isRangedForm: true, 8f, 2f, 3));
            Assert.Equal(0f, DrainAndPounceRules.ShifterPounceCredit(60f, 1, grantsPounce: true, alreadyHasPounce: false, false, 8f, 2f, 3));
        }
    }
}
