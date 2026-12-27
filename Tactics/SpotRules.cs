// ★ v0.3.29 test 4 (author-approved, body blocking): where a real-time walk to an enemy or an ally ends, and whether another
// body or another companion's walk already takes that spot (TacticalEngine.Spots.cs). Pure geometry, unit-tested.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class SpotRules
    {
        /// <summary>
        /// Two bodies closer than this share of their summed radii (the game's corpulence) take the same spot. The share the
        /// approach search has used for spots around harmful areas since v0.3.17.
        /// </summary>
        public const float Overlap = 0.9f;

        /// <summary>
        /// Approaches up to this range (metres, centre to centre: weapon reach or touch plus both bodies) end in body contact
        /// with the target. A cast from further off stands well clear of the crowd round it.
        /// </summary>
        public const float ContactRange = 4f;

        /// <summary>Free spots fully priced (attacks of opportunity, areas, exposure) per crowded approach, nearest first.</summary>
        public const int PricedSpots = 4;

        /// <summary>Bodies this far apart in height stand on different floors (a bridge, a stair) and take no spot of each other.</summary>
        public const float SameFloor = 2f;

        /// <summary>
        /// Spot claims are read for approaches that end in body contact, while the unit can still move.
        /// ★ S2 (docs/TACTICAL_AI.md §163): in both modes. Turn-based was left to the game's path search, which stops on the
        /// free cell nearest the target - on the crowded side that cell lies a few decimetres out of reach, and no other
        /// side is tried (ABPathWithClearance: the search ends on its end node).
        /// </summary>
        public static bool Applies(float range, bool noMovementLeft) =>
            !noMovementLeft && range > 0f && range <= ContactRange;

        /// <summary>
        /// ★ S2: a turn-based walk ends on a grid cell. This close to the cell's centre the game's path search ends on that
        /// cell and no neighbour (LosPathConditionForGrid: a cell centre within the approach radius).
        /// </summary>
        public const float CellArrival = 0.15f;

        /// <summary>★ S2: the target must be within reach from the cell's centre with this much to spare (the walk stops up to
        /// <see cref="CellArrival"/> short of the centre).</summary>
        public const float CellReachMargin = 0.2f;

        /// <summary>★ S2: a turn-based walk may end on this cell by the game's rule: walkable, and no ally holds it.</summary>
        public static bool CellFree(bool walkable, int allyBlocked) => walkable && allyBlocked <= 0;

        /// <summary>
        /// ★ S2: the walk to a free side must fit one move action - turn-based, when a standard action priced from that spot
        /// follows it on the next decision of the same turn. A longer walk spends that action on walking.
        /// </summary>
        public static bool OneMoveWalk(bool walksFirst, bool toFreeSide, bool realTime, bool standardActionFollows) =>
            walksFirst && toFreeSide && !realTime && standardActionFollows;

        /// <summary>★ S2: what the end of an approach path is to the command that walks it.</summary>
        public enum PathEnd
        {
            /// <summary>The game's own test passes there (UnitCommand.IsUnitCloseEnough).</summary>
            InReach,
            /// <summary>Within the approach radius by the game's distance, but its line of sight is blocked.</summary>
            NoSight,
            /// <summary>Further than the approach radius by the game's distance.</summary>
            Short,
        }

        /// <summary>
        /// ★ S2: why a path's end fails the game's test. <paramref name="mechanicsDistance"/> is the game's own distance
        /// (GeometryUtils.MechanicsDistance: flat while the height differs by at most 1.5 m) from the end to the approach
        /// point - the test's distance. The straight three-dimensional distance read a sight failure on a slope as
        /// "0.3 m short". <paramref name="shortBy"/> is how far outside the radius the end lies (0 when it is inside).
        /// </summary>
        public static PathEnd JudgePathEnd(bool closeEnough, float mechanicsDistance, float radius, bool needsSight, out float shortBy)
        {
            shortBy = 0f;
            if (closeEnough) return PathEnd.InReach;
            if (float.IsNaN(mechanicsDistance) || float.IsNaN(radius)) return PathEnd.Short;
            shortBy = Math.Max(0f, mechanicsDistance - Math.Max(0f, radius));
            // Inside the radius the only thing the test can still fail on is sight.
            if (shortBy <= 0f && needsSight) return PathEnd.NoSight;
            return PathEnd.Short;
        }

        /// <summary>
        /// A body of <paramref name="bodyRadius"/> at (<paramref name="bodyX"/>, <paramref name="bodyZ"/>) takes the spot
        /// (<paramref name="spotX"/>, <paramref name="spotZ"/>) for a unit of <paramref name="ownRadius"/>. Unusable input
        /// takes nothing.
        /// </summary>
        public static bool Takes(float bodyX, float bodyZ, float bodyRadius, float spotX, float spotZ, float ownRadius)
        {
            float dx = bodyX - spotX, dz = bodyZ - spotZ;
            float room = (Math.Max(0f, bodyRadius) + Math.Max(0f, ownRadius)) * Overlap;
            float squared = dx * dx + dz * dz;
            if (float.IsNaN(squared) || float.IsNaN(room)) return false;
            return squared < room * room;
        }

        /// <summary>
        /// ★ v0.3.29 test 5: seconds an ally's walk counts on while a cast is under way (a cast takes 1-1.5 s and a cone or
        /// burst lands about then). Seelah walked 4.4 m in 1.8 s into Orvath's Fan of Flames (v0.3.29 test 4 real-time log).
        /// </summary>
        public const float WalkInSeconds = 2f;

        /// <summary>Metres between the points of a walk tested for walking into an area.</summary>
        public const float WalkInStep = 0.5f;

        /// <summary>
        /// ★ v0.3.29 test 5: the stretch of a walk of <paramref name="distance"/> metres covered in <paramref name="seconds"/>
        /// at <paramref name="speed"/> (<paramref name="covered"/>), and how many points <paramref name="step"/> apart test
        /// it, the last at its end. Nothing for unusable input.
        /// </summary>
        public static int WalkSteps(float distance, float speed, float seconds, float step, out float covered)
        {
            covered = 0f;
            if (!(distance > 0f) || !(speed > 0f) || !(seconds > 0f) || !(step > 0f) || float.IsInfinity(distance)) return 0;
            covered = Math.Min(distance, speed * seconds);
            return (int)Math.Ceiling(covered / step);
        }

        /// <summary>★ v0.3.29 test 6: walks in a row that got nowhere from one spot before the unit counts as boxed in there.</summary>
        public const int BoxedInWalks = 2;
        /// <summary>Seconds two such walks may lie apart to count as in a row.</summary>
        public const double BoxedInWindow = 20d;
        /// <summary>Metres from the spot within which a walk counts as starting from it.</summary>
        public const float BoxedInRadius = 1f;

        /// <summary>
        /// ★ v0.3.29 test 6: how many walks in a row have now got nowhere from one spot: one more than <paramref name="previous"/>
        /// when this one began within <see cref="BoxedInRadius"/> of the last one's spot and at most
        /// <see cref="BoxedInWindow"/> after it, else this is the first. Unusable input starts afresh.
        /// </summary>
        public static int StuckInARow(int previous, float distanceFromSpot, double secondsSinceLast)
        {
            if (previous < 1 || float.IsNaN(distanceFromSpot) || double.IsNaN(secondsSinceLast) || secondsSinceLast < 0d) return 1;
            return distanceFromSpot <= BoxedInRadius && secondsSinceLast <= BoxedInWindow ? previous + 1 : 1;
        }

        /// <summary>★ v1.0.3 review4: metres round the enemy a stuck walk was for that count as the same crowd.</summary>
        public const float CrowdRadius = 4f;
        /// <summary>Seconds after which a stuck walk at the same place starts the count afresh.</summary>
        public const double CrowdWindow = 45d;

        /// <summary>★ v1.0.3 review4: how many walks in a row the crowd at one place has kept a unit out.</summary>
        public static int CrowdedInARow(int previous, float distanceFromPlace, double secondsSinceLast)
        {
            if (previous < 1 || float.IsNaN(distanceFromPlace) || double.IsNaN(secondsSinceLast) || secondsSinceLast < 0d) return 1;
            return distanceFromPlace <= CrowdRadius && secondsSinceLast <= CrowdWindow ? previous + 1 : 1;
        }

        /// <summary>
        /// ★ v1.0.3 review4: seconds without a walk into that crowd: none after the first stuck walk (another side may be
        /// open), then a round more for each further one, four rounds at most.
        /// </summary>
        public static double CrowdedWait(int count) => count < 2 ? 0d : Math.Min(24d, 6d * (count - 1));

        /// <summary>The share of a command's approach radius a walk is taken to stop short of its point (WalkEnd).</summary>
        public const float WalkEndShare = 0.9f;

        /// <summary>
        /// Where a straight walk from (<paramref name="fromX"/>, <paramref name="fromZ"/>) to within
        /// <paramref name="radius"/> of (<paramref name="toX"/>, <paramref name="toZ"/>) stops: on the line between them, 90 %
        /// of the radius short of the point (TacticalEngine.ApproachPoint), or where it stands when it is that close already.
        /// </summary>
        public static void WalkEnd(float fromX, float fromZ, float toX, float toZ, float radius, out float endX, out float endZ)
        {
            float dx = fromX - toX, dz = fromZ - toZ;
            float distance = (float)Math.Sqrt(dx * dx + dz * dz);
            if (!(distance > 0.001f) || float.IsNaN(radius))
            {
                endX = toX;
                endZ = toZ;
                return;
            }
            float keep = Math.Min(distance, Math.Max(0f, radius) * WalkEndShare) / distance;
            endX = toX + dx * keep;
            endZ = toZ + dz * keep;
        }

        /// <summary>
        /// ★ v0.6.70 review1: lateral clearance (metres) preferred beyond the unit's body when picking a detour around a
        /// harmful area so minor navmesh curves around obstacles do not immediately clip the area edge in preflight.
        /// </summary>
        public const float DetourAreaMargin = 0.75f;

        /// <summary>Cost surcharge on a detour spot that stays clear at exact radius yet clips the lateral clearance margin.</summary>
        public const float GrazingDetourPenalty = 1.5f;

        public static float DetourCost(float riskCost, float walk, bool grazedArea)
        {
            float baseCost = (float.IsNaN(riskCost) ? 0f : riskCost) + 0.05f * Math.Max(0f, float.IsNaN(walk) ? 0f : walk);
            return grazedArea ? baseCost + GrazingDetourPenalty : baseCost;
        }
    }
}
