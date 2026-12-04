using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.0 audit (PERF-01): pure invariance gate deciding when EvaluateAbility may call ScoreAbility once before
    /// PlanApproach / 16-ring SpotSearch and reuse that exact score if the target clears the threshold.
    /// Every term of ScoreAbility that can change with castOrigin or walk time is excluded explicitly so pre-approach
    /// pruning is provably behavior-preserving.
    /// </summary>
    public static class ApproachPruningRules
    {
        /// <summary>
        /// True only when ScoreAbility's value, friendly-fire note/veto, and recipients do not depend on castOrigin or
        /// walk time. Excludes projectile areas (cone/line origin), ground-led bursts (BurstWalkingAllies / burst.Walk),
        /// weapon-attack abilities (AttackRollProvokeRisk), burn healers (caster-centered ReadSoulHarvest), caster auras,
        /// Hellknight Fearsomeness (3 m range from castOrigin), and real-time cast disruption (walk + flight timing).
        /// </summary>
        public static bool CanScoreBeforeApproach(
            bool isProjectileArea,
            bool hasBurstPlan,
            bool isWeaponAttack,
            bool healsBurn,
            bool hasCasterAura,
            bool hellknightFearsomeness,
            bool realTimeCastDisruptPossible) =>
            !isProjectileArea &&
            !hasBurstPlan &&
            !isWeaponAttack &&
            !healsBurn &&
            !hasCasterAura &&
            !hellknightFearsomeness &&
            !realTimeCastDisruptPossible;

        /// <summary>
        /// True when a pre-approach score is guaranteed to be discarded after PlanApproach because walking, delivery
        /// chance, SR/immunity, provoke risk, and exposure can only reduce (never increase) the score.
        /// Note: kinetic infusionProspect requires !needsMove, so it is always false when an approach is needed.
        /// </summary>
        public static bool ShouldSkipApproach(float preScore, float itemDelivery, float itemBar) =>
            !(preScore > 0f) || (itemBar > 0f && preScore * itemDelivery < itemBar);

        /// <summary>
        /// ★ v0.6.0 review2: exact post-walk upper bound on a position-invariant walking candidate's final value
        /// (item delivery, 0.9 walk share, arcane delivery chance, and archer touch factor; real-time walk delay,
        /// SR/immunity aim pass, provoke loss, concentration, and walk exposure/stop risk can only lower it further).
        /// </summary>
        public static float WalkUpperBound(float preScore, float itemDelivery, float deliveryChance, bool archerTouch)
        {
            if (!(preScore > 0f) || !(itemDelivery > 0f) || !(deliveryChance > 0f)) return 0f;
            float item = Math.Min(1f, itemDelivery);
            float delivery = Math.Min(1f, deliveryChance);
            return preScore * item * ValueModel.WalkThenCastFactor * delivery * (archerTouch ? ValueModel.ArcherTouchFactor : 1f);
        }

        /// <summary>
        /// ★ v0.6.0 review2: skip PlanApproach and 16-ring SpotSearch when a walking ability cannot even reach
        /// the minimum walk threshold (MinMainValue / itemBar) before walk delay, AoO risk, and provoke losses.
        /// </summary>
        public static bool ShouldSkipWalkBelowBar(float walkUpperBound, float minWalkBar) =>
            !(walkUpperBound > 0f) || (minWalkBar > 0f && walkUpperBound < minWalkBar);

        /// <summary>
        /// ★ v0.6.0 review2: matches TacticalEngine.Better tolerance + AimAffected tie-breaker against an already-evaluated
        /// candidate of the same ability.
        /// </summary>
        public static bool CanBeatCandidate(float walkUpperBound, bool candidateAimAffected,
                                            bool hasBest, float bestValue, bool bestAimAffected)
        {
            if (!hasBest) return true;
            if (float.IsNaN(walkUpperBound)) return false;
            float tolerance = 1e-3f * Math.Max(1f, Math.Abs(bestValue));
            return candidateAimAffected && !bestAimAffected
                ? walkUpperBound >= bestValue - tolerance
                : walkUpperBound > bestValue + tolerance;
        }

        /// <summary>
        /// ★ v0.6.0 review2: true only if a deferred walking target could still improve at least one of EvaluateAbility's
        /// tracked winners (best, Progressive bestViable, or Progressive bestBoss).
        /// </summary>
        public static bool CanImproveWalkTargets(float walkUpperBound, bool candidateAimAffected,
                                                 bool hasBest, float bestValue, bool bestAimAffected,
                                                 bool progressive, bool isOffensive,
                                                 bool hasBestViable, float bestViableValue, bool bestViableAimAffected, float viableThreshold,
                                                 bool hitsBoss, bool hasBestBoss, float bestBossValue, bool bestBossAimAffected)
        {
            if (CanBeatCandidate(walkUpperBound, candidateAimAffected, hasBest, bestValue, bestAimAffected)) return true;
            if (!progressive || !isOffensive) return false;
            if (walkUpperBound >= viableThreshold &&
                CanBeatCandidate(walkUpperBound, candidateAimAffected, hasBestViable, bestViableValue, bestViableAimAffected))
                return true;
            return hitsBoss && CanBeatCandidate(walkUpperBound, candidateAimAffected, hasBestBoss, bestBossValue, bestBossAimAffected);
        }
    }
}
