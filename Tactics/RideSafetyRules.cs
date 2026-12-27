// ★ v1.0.3 (user feedback, issue 10): when a buff ends a ride. Pure rule, linked into CompanionAI.Tests.
//
// The game checks every tick (SaddledUnitController.TickDismount): a mount carries its rider only while it is larger
// (AbilityTargetIsSuitableMountSize.CanMount) and not polymorphed (AbilityTargetIsSuitableMount.CanMount). Enlarge Person on a
// Medium rider of a Large horse, a Large form taken by a rider, or any form given to the mount throws the rider off, and in a
// fight nobody mounts again.
namespace CompanionAI_Pathfinder.Tactics
{
    public static class RideSafetyRules
    {
        /// <summary>
        /// The ride ends once the buff has set its bearer's size. <paramref name="bearerSize"/> and <paramref name="otherSize"/>
        /// are the game's Size steps (a larger creature has the larger number).
        /// </summary>
        /// <param name="bearerIsMount">The buff goes on the mount; otherwise on the rider.</param>
        /// <param name="polymorph">The buff is a polymorph form.</param>
        /// <param name="bearerSize">The bearer's size under the buff; null when the buff does not change it.</param>
        /// <param name="otherSize">The other one's size now.</param>
        public static bool Ends(bool bearerIsMount, bool polymorph, int? bearerSize, int otherSize)
        {
            if (bearerIsMount && polymorph) return true;
            if (!bearerSize.HasValue) return false;
            return bearerIsMount ? bearerSize.Value <= otherSize : otherSize <= bearerSize.Value;
        }

        /// <summary>The share of an ally's worth lost with its mount: the mount's speed and attack, the turn spent standing.</summary>
        public const float RideShare = 0.5f;
    }
}
