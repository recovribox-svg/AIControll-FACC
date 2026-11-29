// ★ v0.5.0 audit (SAFE-03): pure rules matching SaddledUnitController.TickDelegateRiderToMount's effective stopping
// distance when a mounted rider's real-time walk is delegated to its mount. Linked into CompanionAI.Tests.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class MountedWalkRules
    {
        /// <summary>
        /// Computes the stopping radius the mount actually walks to in real time (SaddledUnitController.TickDelegateRiderToMount):
        /// - Move/Cast/ranged attacks: the rider command's own ApproachRadius (mount runs UnitMoveTo with that radius).
        /// - Melee UnitAttack when the mount can attack and the rider has greater reach than the mount's weapon reach:
        ///   SaddledUnitController creates UnitAttack(target) without the rider's radius, walking the mount in to mountMeleeReach.
        /// </summary>
        public static float EffectiveApproachRadius(float riderApproachRadius, float mountMeleeReach,
                                                    bool isMeleeAttack, bool mountCanAttack)
        {
            float rider = riderApproachRadius > 0f && !float.IsNaN(riderApproachRadius) && !float.IsInfinity(riderApproachRadius)
                ? riderApproachRadius : 0f;
            if (!isMeleeAttack || !mountCanAttack) return rider;
            if (!(mountMeleeReach > 0f) || float.IsNaN(mountMeleeReach) || float.IsInfinity(mountMeleeReach)) return rider;
            return Math.Min(rider, mountMeleeReach);
        }
    }
}
