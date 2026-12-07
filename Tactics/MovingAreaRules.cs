// ★ v0.6.0 review6 (Claude, items2 playtest): an area that drifts (AbilityAreaEffectMovement: Cloudkill) holds a unit only
// while its circle still covers it. Native contract (supplied assembly): AbilityAreaEffectMovement.OnTick moves the area's
// centre along Quaternion.Euler(0, context.MainTarget.Orientation, 0) * forward at DistancePerRound / 6 s, in real time only
// (in turn-based combat only while no unit has the turn). TargetWrapper.Orientation is the explicit orientation of a point
// target, else the aimed unit's own facing, else 0. AbilityAreaEffectBuff gives its buff while the unit is inside and takes it
// away when the unit leaves, so a carrier buff applied by such an area acts for the time the moving circle covers its bearer.
// Pure rules, linked into CompanionAI.Tests.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class MovingAreaRules
    {
        /// <summary>
        /// The rounds a unit standing still at offset (<paramref name="wx"/>, <paramref name="wz"/>) from the area's centre
        /// stays inside a circle of radius <paramref name="radius"/> that moves <paramref name="metersPerRound"/> along the unit
        /// direction (<paramref name="ux"/>, <paramref name="uz"/>): from when the circle reaches it (now, when already inside)
        /// to when it leaves it. 0 when the circle never covers it; <paramref name="cap"/> when the area does not move.
        /// </summary>
        public static float StayRounds(float wx, float wz, float ux, float uz, float metersPerRound, float radius, float cap)
        {
            if (!(cap > 0f) || float.IsNaN(cap)) return 0f;
            if (!(radius > 0f) || float.IsNaN(radius)) return 0f;
            float length = (float)Math.Sqrt(ux * ux + uz * uz);
            float distanceSq = wx * wx + wz * wz;
            if (!(metersPerRound > 0f) || float.IsNaN(metersPerRound) || !(length > 1e-6f))
                return distanceSq <= radius * radius ? cap : 0f;
            ux /= length; uz /= length;
            // |w - u v t|^2 <= r^2  <=>  (v t)^2 - 2 (w.u) (v t) + |w|^2 - r^2 <= 0
            float along = wx * ux + wz * uz;
            float disc = along * along - distanceSq + radius * radius;
            if (disc < 0f) return 0f;
            float root = (float)Math.Sqrt(disc);
            float enter = Math.Max(0f, (along - root) / metersPerRound);
            float leave = (along + root) / metersPerRound;
            if (leave <= enter) return 0f;
            return Math.Min(cap, leave - enter);
        }

        /// <summary>The orientation (degrees, the game's yaw: 0 = +Z, 90 = +X) that points from one spot towards another.</summary>
        public static float YawTowards(float fromX, float fromZ, float toX, float toZ)
        {
            float dx = toX - fromX, dz = toZ - fromZ;
            if (dx * dx + dz * dz < 1e-8f) return 0f;
            float degrees = (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI);
            return degrees < 0f ? degrees + 360f : degrees;
        }

        /// <summary>
        /// ★ v0.6.70 review1: a non-control ground area buff (AbilityAreaEffectBuff without movement impairment or hard control)
        /// drops off when the unit steps out (OnUnitExit). Only held/disabled recipients stay through the fight; mobile ones
        /// take at most one upcoming tick before leaving.
        /// </summary>
        public static float AreaBuffMobileStay(float rounds, bool recipientHeld, bool areaControls)
        {
            if (!(rounds > 0f) || float.IsNaN(rounds)) return 0f;
            return recipientHeld || areaControls ? rounds : Math.Min(rounds, 1f);
        }

        /// <summary>
        /// Real-time tick discount for mobile units in a non-control area buff: the NewRound tick arrives 6 s after entry,
        /// so most mobile targets step clear before a periodic tick runs (while instant Activation effects stay full weight).
        /// </summary>
        public static float MobileAreaBuffTickWeight(bool recipientHeld, bool areaControls, bool realTime) =>
            recipientHeld || areaControls || !realTime ? 1f : 0.35f;
    }
}
