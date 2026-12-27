// ★ v1.0.3 review4 (feedback brief 2, items 3 and 4): when getting back on a mount in a fight is worth a move action. Pure rule,
// linked into CompanionAI.Tests.
//
// What the game does (UnitPartRider, SaddledUnitController, TurnController.HandleUnitMount):
//   - Mounting is a move action by touch, and provokes nothing.
//   - Turn-based, a creature just mounted has no action left that turn: its walk and its own attack are lost.
//   - Riding, both go at the mount's speed, the rider still makes a full attack after the mount walked, and attacks aimed at the
//     pair are shared between two bodies.
//   - Either one going down, prone, swallowed or into a pit ends the ride.
// So mounting pays for a rider thrown off, for a long way to the enemy, and for a hurt rider with a healthier mount. It never
// pays for a healthy fighter who already stands at an enemy, nor on a mount about to fall.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public enum MountReason { None, BackInTheSaddle, LongWay, GetAway }

    public struct MountFacts
    {
        /// <summary>Hit points left, 0 to 1.</summary>
        public float RiderHp, MountHp;
        /// <summary>The rider rode in this fight and did not get off by the player's order, or the player wants it mounted.</summary>
        public bool WasRiding;
        /// <summary>The rider fights in melee.</summary>
        public bool Melee;
        /// <summary>An enemy stands in the rider's own melee reach.</summary>
        public bool InReach;
        /// <summary>Enemies that engage the rider, and whether the mount is fighting one the rider does not reach.</summary>
        public int Engagers;
        public bool MountFights;
        /// <summary>Metres to the nearest enemy beyond the weapon's reach, and metres a round each walks with both moves.</summary>
        public float Gap, RiderPace, MountPace;
        public float ExpectedRounds;
        public bool RealTime;
        /// <summary>The rider's worth for the rest of the fight, and for one round.</summary>
        public float AllyWorth, PerRound;
    }

    public static class MountRules
    {
        public const float MountTooHurt = 0.25f;
        public const float RiderHealthy = 0.7f;
        public const float RiderHurt = 0.5f;
        /// <summary>Rounds before a mounting that failed or was undone is tried again.</summary>
        public const int RetryRounds = 3;

        /// <summary>What mounting now is worth, in the engine's points; 0 when it should not be done.</summary>
        public static float Worth(in MountFacts f, out MountReason reason)
        {
            reason = MountReason.None;
            if (!(f.MountHp >= MountTooHurt) || !(f.ExpectedRounds >= 2f)) return 0f;
            // A fighter at an enemy with most of its hit points keeps attacking.
            if (f.Melee && f.InReach && f.RiderHp >= RiderHealthy) return 0f;
            float best = 0f;
            // Riding away works only on a mount better off than its rider.
            if ((f.RiderHp < RiderHurt || f.Engagers >= 2) && f.MountHp > f.RiderHp && f.Engagers > 0)
            {
                best = f.AllyWorth * RideSafetyRules.RideShare * (1f - f.RiderHp);
                reason = MountReason.GetAway;
            }
            // Its mount's attack and place are given up: only for a rider that needs it, or belongs in the saddle.
            if (f.MountFights && !f.WasRiding) return best;
            if (f.WasRiding && f.Engagers == 0)
            {
                float back = f.AllyWorth * RideSafetyRules.RideShare;
                if (back > best) { best = back; reason = MountReason.BackInTheSaddle; }
            }
            if (f.Melee && !f.InReach)
            {
                float saved = Math.Min(2f, RoundsSaved(f.Gap, f.RiderPace, f.MountPace, f.RealTime));
                float way = saved > 0f ? saved * f.PerRound : 0f;
                if (way > best) { best = way; reason = MountReason.LongWay; }
            }
            if (best <= 0f) reason = MountReason.None;
            return Math.Max(0f, best);
        }

        /// <summary>Rounds the way to the enemy is shorter by on the mount, the time it takes to mount included: a whole turn of
        /// walking in turn-based combat, half a round in real time.</summary>
        public static float RoundsSaved(float gap, float riderPace, float mountPace, bool realTime)
        {
            if (!(gap > 0f) || !(riderPace > 0f) || !(mountPace > riderPace)) return 0f;
            return realTime ? gap / riderPace - gap / mountPace - 0.5f
                            : (float)(Math.Ceiling(gap / riderPace) - Math.Ceiling(gap / mountPace) - 1d);
        }

        /// <summary>Seconds before an out-of-combat mounting that did not come about is tried again: 5, 10, 20 … at most 60.</summary>
        public static float Backoff(int failures) => Math.Min(60f, 5f * (1 << Math.Max(0, Math.Min(failures - 1, 4))));

        /// <summary>Out-of-combat mountings that may fail in one area before it is left to the player.</summary>
        public const int MaxFailures = 5;
    }
}
