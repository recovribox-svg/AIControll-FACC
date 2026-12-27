using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// Pure tactical decision rules for scarce combat resurrection items.
    /// Kept Unity-free so unit tests can verify every gate with zero allocations.
    /// </summary>
    public static class ResurrectionRules
    {
        /// <summary>★ v1.0.3: Breath of Life on the living, while it is the caster's last way to undo a death.</summary>
        public const float LastBreathReserve = 0.75f;

        /// <summary>
        /// ★ v1.0.3: the chance a heal of about <paramref name="mean"/> (standard deviation <paramref name="spread"/>) lifts a
        /// body at <paramref name="hpLeft"/> hit points above -<paramref name="constitution"/> (ContextActionBreathOfLife).
        /// </summary>
        public static float LastBreathChance(float hpLeft, float constitution, float mean, float spread)
        {
            if (float.IsNaN(hpLeft) || float.IsNaN(mean) || !(mean > 0f)) return 0f;
            float margin = hpLeft + mean + constitution - 0.5f;
            if (!(spread > 0f)) return margin > 0f ? 1f : 0f;
            double x = margin / spread;
            return (float)(1d / (1d + Math.Exp(-1.7d * x)));   // the normal curve, near enough
        }

        public static bool CanConsiderResurrection(
            bool useResurrectionItems,
            bool killsAfter,
            float expectedRounds,
            float remainingThreatRatio,
            bool isTrivial,
            float deadAllyWorth,
            float keyThreshold,
            bool isTankOrHealer,
            float casterDropRisk,
            bool urgentLivingAllyNeed,
            bool fullRestore,
            float postHpRatio,
            bool followUpHealAvailable,
            bool petOnly,
            bool targetIsPet)
        {
            // Gate 1: explicit player opt-in toggle (default false).
            if (!useResurrectionItems)
                return false;

            // Gate 2: permanent refusal of traps that kill the raised target afterward (e.g. Sarenrae's Life Source).
            if (killsAfter)
                return false;

            // Gate 7: companion/animal-only target constraint (e.g. Raise Animal Companion).
            if (petOnly && !targetIsPet)
                return false;

            if (float.IsNaN(expectedRounds) || float.IsNaN(remainingThreatRatio) ||
                float.IsNaN(deadAllyWorth) || float.IsNaN(keyThreshold) ||
                float.IsNaN(casterDropRisk) || float.IsNaN(postHpRatio))
                return false;

            // Gate 3: hard / contested fight check (do not burn scarce charges in trivial/clean-up fights).
            if (isTrivial || expectedRounds < 2f || remainingThreatRatio < 0.45f)
                return false;

            // Gate 4: key party member worth / role threshold check.
            if (deadAllyWorth <= 0f || (!isTankOrHealer && deadAllyWorth < keyThreshold))
                return false;

            // Gate 5: caster safety & living-ally triage check.
            if (casterDropRisk > 0.15f || urgentLivingAllyNeed)
                return false;

            // Gate 6: follow-up heal feasibility check when returning at low/partial HP.
            if (!fullRestore && postHpRatio < 0.35f && !followUpHealAvailable)
                return false;

            return true;
        }

        public static float ScoreResurrection(
            bool useResurrectionItems,
            bool killsAfter,
            float expectedRounds,
            float remainingThreatRatio,
            bool isTrivial,
            float deadAllyWorth,
            float keyThreshold,
            bool isTankOrHealer,
            float casterDropRisk,
            bool urgentLivingAllyNeed,
            bool fullRestore,
            float postHpRatio,
            bool followUpHealAvailable,
            bool petOnly,
            bool targetIsPet)
        {
            if (!CanConsiderResurrection(
                useResurrectionItems, killsAfter, expectedRounds, remainingThreatRatio, isTrivial,
                deadAllyWorth, keyThreshold, isTankOrHealer, casterDropRisk, urgentLivingAllyNeed,
                fullRestore, postHpRatio, followUpHealAvailable, petOnly, targetIsPet))
            {
                return 0f;
            }

            float restoreQuality = fullRestore
                ? 1.0f
                : followUpHealAvailable
                    ? Math.Min(0.9f, 0.55f + 0.35f * Math.Max(0f, Math.Min(1f, postHpRatio)))
                    : Math.Min(0.8f, 0.4f + 0.4f * Math.Max(0f, Math.Min(1f, postHpRatio)));

            float threatFactor = Math.Min(1.25f, Math.Max(0.45f, remainingThreatRatio));
            float roleBonus = isTankOrHealer ? 1.15f : 1.0f;

            // Conservative tactical value so living-ally emergency saves still win close ties.
            return Math.Min(180f, deadAllyWorth * 0.55f * restoreQuality * threatFactor * roleBonus);
        }
    }
}
