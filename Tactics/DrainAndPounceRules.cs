// ★ v0.5.0 roadmap Batch 7D: pure rules for ability-score lethality cliffs (UnitState.MarkedForDeath at score <= 0),
// Restoration / Lesser Restoration / Greater Restoration stat & negative-level triage, and Shifter form Pounce credit.
// Linked into CompanionAI.Tests so every threshold and value curve is unit-tested without game assemblies.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class DrainAndPounceRules
    {
        /// <summary>Remaining score at or below which a single 1d4/1d6 Shadow touch can kill instantly at any HP.</summary>
        public const int CriticalStatScoreCliff = 4;

        /// <summary>
        /// True when an enabled ability score has suffered ability damage/drain AND either stands at the instant-death
        /// cliff (&lt;= 4) or has lost at least half its score (mirroring ValueModel.HalfDrained for negative levels).
        /// </summary>
        public static bool IsCriticallyStatDrained(int currentScore, int statDamageAndDrain) =>
            statDamageAndDrain > 0 &&
            (currentScore <= CriticalStatScoreCliff || currentScore <= statDamageAndDrain);

        /// <summary>
        /// Value of restoring <paramref name="healPoints"/> of ability damage/drain on a single enabled stat whose
        /// current modified score is <paramref name="currentScore"/> and accumulated damage/drain is
        /// <paramref name="statDamageAndDrain"/>. Rises sharply near the instant-death cliff (&lt;= 4).
        /// </summary>
        public static float StatRestorationValue(int currentScore, int statDamageAndDrain, float healPoints, float allyWorth)
        {
            if (statDamageAndDrain <= 0 || !(healPoints > 0f) || !(allyWorth > 0f) ||
                float.IsNaN(healPoints) || float.IsNaN(allyWorth))
                return 0f;

            float restored = Math.Min(healPoints, statDamageAndDrain);
            float denom = Math.Max(1f, currentScore);
            float marginSaved = Math.Min(1f, restored / denom);
            float cliffWeight = currentScore <= CriticalStatScoreCliff ? 1.0f
                              : currentScore <= 8 ? 0.55f
                              : 0.25f;
            return marginSaved * allyWorth * cliffWeight;
        }

        /// <summary>
        /// How many negative levels a ContextActionHealEnergyDrain restores from <paramref name="currentNegativeLevels"/>
        /// given native EnergyDrainHealType flags (0=None, 1=One, 2=All for temporary/permanent).
        /// </summary>
        public static int EnergyDrainRestoredCount(int currentNegativeLevels, int tempHealType, int permHealType)
        {
            if (currentNegativeLevels <= 0) return 0;
            // EnergyDrainHealType: None = 0, One = 1, All = 2.
            int bestType = Math.Max(tempHealType, permHealType);
            if (bestType >= 2) return currentNegativeLevels;
            if (bestType == 1) return 1;
            return 0;
        }

        /// <summary>
        /// Value of restoring <paramref name="levelsRestored"/> negative levels on an ally of
        /// <paramref name="characterLevel"/> currently carrying <paramref name="currentNegativeLevels"/>.
        /// Scales sharply as the ally approaches instant level-drain death (UnitLifeController).
        /// </summary>
        public static float NegativeLevelRestorationValue(int characterLevel, int currentNegativeLevels, float levelsRestored, float allyWorth)
        {
            if (currentNegativeLevels <= 0 || !(levelsRestored > 0f) || !(allyWorth > 0f) ||
                float.IsNaN(levelsRestored) || float.IsNaN(allyWorth))
                return 0f;

            int level = Math.Max(1, characterLevel);
            int remaining = Math.Max(1, level - currentNegativeLevels);
            float restored = Math.Min(levelsRestored, currentNegativeLevels);
            float marginSaved = Math.Min(1f, restored / remaining);
            bool critical = remaining <= 2 || ValueModel.HalfDrained(level, currentNegativeLevels);
            float cliffWeight = critical ? 1.0f : 0.45f;
            return marginSaved * allyWorth * cliffWeight;
        }

        /// <summary>
        /// Conservative extra value of a Shifter/Wild Shape form granting MechanicsFeatureType.Pounce when the caster
        /// does not already have Pounce and the form is melee with multiple natural attacks.
        /// Pounce upgrades a charging approach from 1 attack to the full natural routine.
        /// </summary>
        public static float ShifterPounceCredit(
            float fullFormDamage,
            int naturalAttackCount,
            bool grantsPounce,
            bool alreadyHasPounce,
            bool isRangedForm,
            float enemyDistance,
            float currentReach,
            int enemyCount)
        {
            if (!grantsPounce || alreadyHasPounce || isRangedForm || naturalAttackCount <= 1 ||
                !(fullFormDamage > 0f) || float.IsNaN(fullFormDamage))
                return 0f;

            float extraOnCharge = fullFormDamage * (1f - 1f / naturalAttackCount);
            float chargeShare = enemyDistance > currentReach + 0.5f ? 0.60f
                              : enemyCount > 1 ? 0.25f
                              : 0.10f;
            return extraOnCharge * chargeShare;
        }
    }
}
