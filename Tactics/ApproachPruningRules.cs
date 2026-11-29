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
    }
}
