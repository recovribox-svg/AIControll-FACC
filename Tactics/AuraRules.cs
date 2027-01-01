// ★ v1.0.6 (review3 playtest): areas that travel with a unit (a Bodak's or Nabasu's gaze, a Vescavor's gibber, a dragon's
// frightful presence, a fire aura). Pure rules, unit-tested; the game side is CombatMath.Auras.cs and AoeDangerAnalyzer.
//
// An area on the ground is left by walking out of it. One that travels with an enemy comes along: where the unit stands
// matters only as far as the enemy cannot bring the area back with its next move. In the playtest units stepped 1.5 m out of
// a Bodak's gaze 64 times, every 0.6 s, while the Bodak walked after them, and in turn-based fights full turns were lost
// because every option ended "[into BodakDeathGazeAreaEffect]" at up to 157 points.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class AuraRules
    {
        /// <summary>
        /// The share of an aura's next round a spot avoids: all of it when its bearer cannot walk, otherwise the metres the spot
        /// lies beyond the aura's edge over the bearer's walk of one move action (it closes the rest and the aura is back).
        /// </summary>
        public static float AvoidedShare(float metresBeyondEdge, float bearerWalk, bool bearerCanWalk)
        {
            if (!bearerCanWalk || !(bearerWalk > 0.1f)) return 1f;
            if (!(metresBeyondEdge > 0f)) return 0f;
            return Math.Min(1f, metresBeyondEdge / bearerWalk);
        }

        /// <summary>
        /// An aura's round as the danger level the area prices use (AreaStayCost: danger x a round's worth x 2 for staying
        /// inside, a round's worth being a third of the unit's over a fight of three rounds): the share of the unit one round
        /// takes, hit points and the rest together.
        /// </summary>
        public static float DangerLevel(float shareOfUnit, float shareOfHitPoints)
        {
            float share = Math.Max(0f, float.IsNaN(shareOfUnit) ? 0f : shareOfUnit) +
                          Math.Max(0f, float.IsNaN(shareOfHitPoints) ? 0f : shareOfHitPoints);
            return Math.Min(1f, 1.5f * share);
        }
    }
}
