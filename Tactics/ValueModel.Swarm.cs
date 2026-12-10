// ★ v0.3.28 test 15 (author-approved movement change): how much of a swarm's round reaches a spot (CombatMath.Swarms.cs).
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class ValueModel
    {
        /// <summary>
        /// ★ v0.3.28 test 15: of a swarm's round, the share expected on someone outside its space but within its walk this
        /// round. The round comes once every 6 s of game time (turn-based: at the turn start after that time), the swarm's
        /// own turn at some other point of the round, so it lands after the swarm has walked onto the unit about half the time.
        /// </summary>
        public const float SwarmWalkShare = 0.5f;

        /// <summary>
        /// ★ v0.3.28 test 15: the share of a swarm's round (its Threat) that lands on someone at a spot. Struck where it stands
        /// (<paramref name="struck"/>: inside the swarm's space while one of its targets is in its inner circle): all of it,
        /// for everyone struck - the round is not shared out among them. Within its walk (<paramref name="reachable"/>):
        /// <see cref="SwarmWalkShare"/>, which the caller shares among those it could walk onto. Else nothing.
        /// </summary>
        public static float SwarmShare(bool struck, bool reachable) => struck ? 1f : reachable ? SwarmWalkShare : 0f;

        /// <summary>
        /// ★ v0.3.28 test 15: how hard a swarm's round is on one party member against the party's mean (its saves, its
        /// immunities, its scores: <paramref name="victimHp"/> and <paramref name="meanHp"/> are the round's worth in hit
        /// points), at most 3; 1 when the mean is unknown.
        /// </summary>
        public static float SwarmVictimFactor(float victimHp, float meanHp)
        {
            if (!(meanHp > 0f) || float.IsInfinity(meanHp) || float.IsNaN(victimHp)) return 1f;
            return Clamp(Math.Max(0f, victimHp) / meanHp, 0f, 3f);
        }

        /// <summary>
        /// One round of swarm escape: the original drop/productivity difference, once, plus the existing HP-reserve
        /// price for known direct HP actually avoided. HP equivalents for control/stat/level/attached harm are excluded
        /// by the caller's native quote contract. Stop, path/ally costs and lost offensive actions are priced afterwards.
        /// </summary>
        public static float SwarmEscapeGain(float dropHere, float dropThere, float worth,
                                             float directHpHere, float directHpThere, float tolerance,
                                             float dangerHere = float.NaN, float dangerThere = float.NaN)
        {
            if (float.IsNaN(dropHere) || float.IsInfinity(dropHere) || float.IsNaN(dropThere) || float.IsInfinity(dropThere) ||
                !(worth >= 0f) || float.IsInfinity(worth) || !(tolerance >= 0f) || float.IsInfinity(tolerance)) return 0f;
            float reserve = directHpHere >= 0f && !float.IsInfinity(directHpHere) && directHpThere >= 0f && !float.IsInfinity(directHpThere)
                ? Math.Max(0f, directHpHere - directHpThere) * HpReservePerPoint : 0f;
            reserve = Math.Max(reserve, SaturatedEscapeReserve(dropHere, dropThere, worth, dangerHere, dangerThere));
            return ((dropHere - dropThere) * worth + reserve) * tolerance;
        }

        /// <summary>★ v0.8.0 review2: from this drop chance at both spots on, the drop difference no longer tells the spots apart.</summary>
        public const float SaturatedDropFrom = 0.8f;
        /// <summary>★ v0.8.0 review2: ...and at this one the danger reserve counts in full.</summary>
        public const float SaturatedDropFull = 0.95f;

        /// <summary>
        /// ★ v0.8.0 review2 (review1 playtest): when the unit is about to drop both inside the swarm and at the way out, the
        /// drop difference is ~0 and the escape was worth nothing: nauseated Seelah stood in a Tick Swarm at danger 300 against
        /// ~100 outside ("the best way out is worth 0") for two rounds and died, Camellia likewise. There, the danger avoided
        /// is what separates the spots: it is priced at the HP reserve rate, at most the unit's worth, ramped in between
        /// <see cref="SaturatedDropFrom"/> and <see cref="SaturatedDropFull"/> of the lower drop chance. The caller takes the
        /// larger of this and the direct-HP reserve, never both. Damage that follows the unit (Cling) is in both dangers.
        /// </summary>
        public static float SaturatedEscapeReserve(float dropHere, float dropThere, float worth, float dangerHere, float dangerThere)
        {
            if (float.IsNaN(dangerHere) || float.IsNaN(dangerThere) || float.IsInfinity(dangerHere) || float.IsInfinity(dangerThere) ||
                !(worth > 0f) || float.IsInfinity(worth)) return 0f;
            float low = Math.Min(dropHere, dropThere);
            if (!(low > SaturatedDropFrom)) return 0f;
            float ramp = Math.Min(1f, (low - SaturatedDropFrom) / (SaturatedDropFull - SaturatedDropFrom));
            return Math.Min(worth, Math.Max(0f, dangerHere - dangerThere) * HpReservePerPoint) * ramp;
        }
    }
}
