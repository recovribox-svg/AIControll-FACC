// Pure item-reading payoff rules (Milestone 2: docs/ITEM_READING_PLAN.md). Zero game-assembly dependencies; unit-tested under net8.0.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ItemReadingRules
    {
        private const float FeetToMeters = 0.3048f;
        private const float ReachSlackMeters = 0.25f;

        /// <summary>
        /// Value of a positive tactical speed bonus (e.g. Expeditious Retreat, Longstrider, Animal Aspect Raptor)
        /// for one recipient. Credits only melee combatants who currently have a positive weapon routine and need extra
        /// ground movement to close to melee reach against their primary target; returns exact 0 when ranged, already
        /// within reach, or dealing no melee damage.
        /// </summary>
        public static float MovementSpeedValue(float speedGainFeet, bool isMelee, float distanceToEnemy,
            float meleeReach, float moveRangeMeters, float meleeOffencePerRound, float expectedRounds)
        {
            if (!(speedGainFeet > 0f) || !isMelee || !(meleeOffencePerRound > 0f) || !(expectedRounds > 0f))
                return 0f;
            if (float.IsNaN(distanceToEnemy) || float.IsNaN(meleeReach) || float.IsNaN(moveRangeMeters))
                return 0f;

            float reach = Math.Max(0.5f, meleeReach);
            float gapMeters = distanceToEnemy - reach;
            if (gapMeters <= ReachSlackMeters)
                return 0f;

            float extraMeters = speedGainFeet * FeetToMeters;
            if (!(extraMeters > 0f))
                return 0f;

            float currentReachable = Math.Max(0f, moveRangeMeters);
            // Extra speed matters when it lets the fighter cross a gap that exceeds current single-move reach,
            // or meaningfully shortens a multi-turn approach toward a distant enemy.
            float shortfall = Math.Max(0f, gapMeters - currentReachable);
            if (gapMeters <= currentReachable && gapMeters < 4f)
                return 0f;

            float closureShare = shortfall > 0f
                ? Math.Min(0.45f, extraMeters / Math.Max(3f, gapMeters))
                : Math.Min(0.20f, extraMeters / Math.Max(6f, gapMeters) * 0.5f);
            float horizonScale = Math.Min(1.5f, expectedRounds * 0.5f);
            return meleeOffencePerRound * closureShare * horizonScale;
        }
    }
}
