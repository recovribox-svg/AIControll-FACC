// ★ v0.5.0 roadmap Batch 7C: pure geometry and gating rules for bounded (<= 8 spots) local clear-sight 5-ft steps
// when a ranged or reach attacker is already in weapon range of a target behind cover (!inReach && dist <= reach).
// Linked into CompanionAI.Tests so bounds, offsets, and five-foot-only dispatch guards are unit-tested cleanly.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ClearSightStepRules
    {
        /// <summary>Hard cap on local step spots tested per enemy (1 straight-forward + 7 lateral = 8).</summary>
        public const int MaxLocalStepSpots = 8;

        /// <summary>Minimum step radius (m) worth probing for a clear-sight sidestep.</summary>
        public const float MinStepRadius = 0.4f;

        /// <summary>Real-time local sidestep cap (5 ft = 1.5 m) to keep sight steps short and local.</summary>
        public const float RealTimeLocalStepMeters = 1.5f;

        /// <summary>Tight arrival radius so the stepped unit actually reaches the clear-sight spot.</summary>
        public const float SightStepArrivalRadius = 0.15f;

        /// <summary>Default arrival radius passed to UnitMoveTo for MoveFirst approach walks.</summary>
        public const float DefaultMoveFirstArrival = 0.3f;

        /// <summary>Minimum extra distance beyond arrival radius before a MoveFirst command actually walks.</summary>
        public const float MoveFirstEffectiveMargin = 0.05f;

        /// <summary>Tighter arrival tolerance when a non-zero MoveFirst step falls below 0.35 m.</summary>
        public const float TightMoveFirstArrival = 0.1f;

        /// <summary>7 lateral/back offset angles around the straight forward vector (0° is already tested by StepGivesReach).</summary>
        public static readonly float[] LateralAnglesDeg = { 45f, -45f, 90f, -90f, 135f, -135f, 180f };

        /// <summary>
        /// True when walking to a MoveFirst spot with <paramref name="arrivalRadius"/> will actually move the unit
        /// instead of completing immediately at 0.0 m and failing LearnFromLastCommand.
        /// </summary>
        public static bool IsEffectiveMoveFirst(float flatDistanceToSpot, float arrivalRadius)
        {
            if (float.IsNaN(flatDistanceToSpot) || float.IsInfinity(flatDistanceToSpot) ||
                float.IsNaN(arrivalRadius) || float.IsInfinity(arrivalRadius))
                return false;
            float effectiveArrival = arrivalRadius > 0f ? arrivalRadius : DefaultMoveFirstArrival;
            return flatDistanceToSpot > effectiveArrival + MoveFirstEffectiveMargin;
        }

        /// <summary>
        /// True when an ability failed native range/LoS from here, is already within horizontal cast range, requires
        /// line of sight, and the straight approach point stayed within MoveFirst arrival tolerance of the caster's feet.
        /// </summary>
        public static bool NeedsAbilitySightSpot(bool inRangeNow, bool needLos, float horizontalDistance, float castRange,
                                                 float approachMoveDistance, float arrivalRadius)
        {
            if (inRangeNow || !needLos) return false;
            if (float.IsNaN(horizontalDistance) || float.IsNaN(castRange) || !(castRange > 0f)) return false;
            return horizontalDistance <= castRange && !IsEffectiveMoveFirst(approachMoveDistance, arrivalRadius);
        }

        /// <summary>
        /// Effective local sidestep radius: FiveFootRange * 0.85 in TB (matching StepGivesReach); capped at 1.5 m in RT.
        /// Returns 0 when the unit cannot step.
        /// </summary>
        public static float EffectiveStepRadius(bool isRealTime, bool canFiveFoot, float fiveFootRange, bool hasMove, float moveRange, bool noMovementLeft)
        {
            if (noMovementLeft) return 0f;
            if (!isRealTime)
                return canFiveFoot && fiveFootRange > 0f && !float.IsNaN(fiveFootRange) ? fiveFootRange * 0.85f : 0f;
            return hasMove && moveRange > 0f && !float.IsNaN(moveRange)
                ? Math.Min(RealTimeLocalStepMeters, moveRange * 0.9f)
                : 0f;
        }

        /// <summary>
        /// True ONLY when the attacker is already within weapon reach of the enemy, lacks line of sight,
        /// failed the straight-ahead StepGivesReach check, and has a valid local step radius.
        /// </summary>
        public static bool ShouldSearchLateralStep(bool inReach, bool straightStepWorks, float dist, float reach, float stepRadius)
        {
            if (inReach || straightStepWorks) return false;
            if (float.IsNaN(dist) || float.IsNaN(reach) || float.IsNaN(stepRadius)) return false;
            return stepRadius >= MinStepRadius && reach > 0f && dist <= reach;
        }

        /// <summary>Rotates unit forward vector (forwardX, forwardZ) in XZ by <paramref name="angleDeg"/> and scales by <paramref name="radius"/>.</summary>
        public static void ComputeStepOffset(float forwardX, float forwardZ, float angleDeg, float radius, out float dx, out float dz)
        {
            double rad = angleDeg * (Math.PI / 180.0);
            double c = Math.Cos(rad);
            double s = Math.Sin(rad);
            dx = (float)((forwardX * c - forwardZ * s) * radius);
            dz = (float)((forwardX * s + forwardZ * c) * radius);
        }

        /// <summary>
        /// True when a MoveFirst walk must be enforced as five-foot-only in turn-based mode so a lateral sight step
        /// for a Full Attack can never accidentally burn a full Move action if the navmesh detour exceeds FiveFootRange.
        /// </summary>
        public static bool RequiresFiveFootOnlyGuard(bool isFiveFootKey, bool moveFirst, bool fullAttack, bool fullAttackApproach, bool isRealTime) =>
            !isRealTime && (isFiveFootKey || (moveFirst && fullAttack && fullAttackApproach));
    }
}
