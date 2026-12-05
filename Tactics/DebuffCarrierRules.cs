using System;
using System.Collections.Generic;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ Item reading Slice 2 (docs/ITEM_READING_PLAN.md 2b): pure game-independent math for debuff and control
    /// carriers (activated save with repeat saves, half-on-save carrier damage, round-scheduled controls, favored-enemy
    /// mark marginal gain, anti-healing SR hindrance, offensive-action trigger frequency, and weighted randomized outcomes).
    /// </summary>
    public static class DebuffCarrierRules
    {
        /// <summary>
        /// Expected active control rounds when an activated save applies the control (fail chance <paramref name="initialFail"/>),
        /// optionally tested each new round to remove it (<paramref name="hasRepeatSave"/>, fail chance <paramref name="repeatFail"/>),
        /// capped at <see cref="Math.Min"/>(<paramref name="durationRounds"/>, <paramref name="horizonRounds"/>).
        /// </summary>
        public static float ActivatedRepeatControlRounds(float initialFail, float repeatFail,
            float durationRounds, float horizonRounds, bool hasRepeatSave)
        {
            float init = Clamp01(initialFail);
            float rep = Clamp01(repeatFail);
            float n = Math.Max(0f, Math.Min(durationRounds, horizonRounds));
            if (init <= 0f || n <= 0f) return 0f;
            if (!hasRepeatSave) return init * n;

            int full = (int)Math.Floor(n);
            double tail = n - full;
            double sum = 0d;
            double active = init;
            for (int k = 0; k < full; k++)
            {
                sum += active;
                active *= rep;
            }
            if (tail > 0d) sum += tail * active;
            return (float)sum;
        }

        /// <summary>Expected damage multiplier for a <c>ContextActionDealDamage</c> with <c>HalfIfSaved</c>.</summary>
        public static float HalfOnSaveMultiplier(float failChance) => 0.5f + 0.5f * Clamp01(failChance);

        /// <summary>
        /// Expected control round-equivalents across rounds <c>1..maxRound</c> from triggers scheduled at specific
        /// buff round numbers (e.g. Resonating Word: round 1 Staggered, round 2 Stunned 1 rd, round 3 Stunned 1d4 rd).
        /// Combines overlapping active controls per round by expected maximum share so total never exceeds 1/rd.
        /// </summary>
        public static float ScheduledControlRounds(IReadOnlyList<int> triggerRounds, IReadOnlyList<float> roundChances,
            IReadOnlyList<float> roundShares, IReadOnlyList<float> roundDurations, int maxRound)
        {
            if (triggerRounds == null || roundChances == null || roundShares == null || roundDurations == null || maxRound <= 0)
                return 0f;
            int n = triggerRounds.Count;
            if (n == 0 || roundChances.Count != n || roundShares.Count != n || roundDurations.Count != n)
                return 0f;

            double total = 0d;
            var order = new int[n];
            var activeShare = new float[n];
            var activeProb = new float[n];

            for (int r = 1; r <= maxRound; r++)
            {
                int count = 0;
                for (int i = 0; i < n; i++)
                {
                    int start = triggerRounds[i];
                    if (start <= 0 || r < start) continue;
                    float dur = Math.Max(1f, roundDurations[i]);
                    float end = start + dur;
                    if (r >= end) continue;
                    float cov = Math.Min(1f, end - r);
                    float prob = Clamp01(roundChances[i]) * cov;
                    float share = Math.Max(0f, Math.Min(1f, roundShares[i]));
                    if (prob <= 0f || share <= 0f) continue;
                    activeProb[count] = prob;
                    activeShare[count] = share;
                    order[count] = count;
                    count++;
                }
                if (count == 0) continue;

                for (int i = 1; i < count; i++)
                {
                    int key = order[i];
                    int j = i - 1;
                    while (j >= 0 && activeShare[order[j]] < activeShare[key])
                    {
                        order[j + 1] = order[j];
                        j--;
                    }
                    order[j + 1] = key;
                }

                double expectedShare = 0d;
                double uncovered = 1d;
                for (int i = 0; i < count; i++)
                {
                    int idx = order[i];
                    expectedShare += uncovered * activeProb[idx] * activeShare[idx];
                    uncovered *= 1d - activeProb[idx];
                }
                total += expectedShare;
            }
            return (float)total;
        }

        /// <summary>Marginal favored-enemy attack/damage bonus gained when the target is treated as a favored enemy.</summary>
        public static int FavoredEnemyMarginalBonus(int bonusIfBuffApplied, int currentBonus) =>
            Math.Max(0, bonusIfBuffApplied - Math.Max(0, currentBonus));

        /// <summary>Value of spell resistance blocking enemy healing spells (0 when enemies cannot spell-heal).</summary>
        public static float AntiHealDebuffValue(float enemySpellHealPotential, float srBlockChance, float rounds)
        {
            if (enemySpellHealPotential <= 0f || srBlockChance <= 0f || rounds <= 0f) return 0f;
            return enemySpellHealPotential * Clamp01(srBlockChance) * Math.Min(rounds, 2f) * 0.35f;
        }

        /// <summary>Chance that spell resistance <paramref name="spellResistance"/> blocks a caster of level <paramref name="enemyCasterLevel"/>.</summary>
        public static float SpellResistanceBlockChance(int spellResistance, int enemyCasterLevel)
        {
            if (spellResistance <= 0) return 0f;
            int cl = Math.Max(1, enemyCasterLevel);
            return Clamp01((spellResistance - cl - 1) / 20f);
        }

        /// <summary>
        /// Expected value over <c>ContextActionRandomize</c> branches: exact weight ratio when total positive weights
        /// <c>&gt;= 1</c>, or uniform arithmetic mean when weights sum below 1 (native <c>ContextActionRandomize.RunAction</c>).
        /// </summary>
        public static float RandomizedExpectedValue(IReadOnlyList<int> weights, IReadOnlyList<float> values)
        {
            if (weights == null || values == null || weights.Count == 0 || weights.Count != values.Count) return 0f;
            long totalWeight = 0;
            for (int i = 0; i < weights.Count; i++)
                if (weights[i] > 0) totalWeight += weights[i];

            if (totalWeight < 1)
            {
                double sum = 0d;
                for (int i = 0; i < values.Count; i++) sum += values[i];
                return (float)(sum / values.Count);
            }

            double weighted = 0d;
            for (int i = 0; i < weights.Count; i++)
                if (weights[i] > 0) weighted += (double)weights[i] * values[i];
            return (float)(weighted / totalWeight);
        }

        /// <summary>Chance per round that an enemy acts offensively (weapon attack or offensive spell) to fire <c>AddOffensiveActionTrigger</c>.</summary>
        public static float OffensiveActionTriggerChance(float weaponAttackChance, bool hasOffensiveSpell)
        {
            float w = Clamp01(weaponAttackChance);
            return hasOffensiveSpell ? Math.Max(w, 0.85f) : w;
        }

        private static float Clamp01(float v) => v <= 0f ? 0f : v >= 1f ? 1f : v;
    }
}
