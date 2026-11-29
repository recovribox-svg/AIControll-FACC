using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.0 audit (LOGIC-01): pure progress rules for out-of-combat burn-relief harvesting (Soul Power).
    /// An acted cast that leaves accepted burn, Overflow gain, and harvestable souls unchanged must not loop and drain
    /// daily uses; retries re-open only when conditions materially improve (new corpses in reach/sight or higher burn)
    /// or the next combat begins.
    /// </summary>
    public readonly struct SoulHarvestSnapshot : IEquatable<SoulHarvestSnapshot>
    {
        public readonly int Burn;
        public readonly int OverflowDamage;
        public readonly int OverflowAttack;
        public readonly int Units;
        public readonly int Souls;

        public SoulHarvestSnapshot(int burn, int overflowDamage, int overflowAttack, int units, int souls)
        {
            Burn = burn;
            OverflowDamage = overflowDamage;
            OverflowAttack = overflowAttack;
            Units = units;
            Souls = souls;
        }

        public bool Equals(SoulHarvestSnapshot other) =>
            Burn == other.Burn && OverflowDamage == other.OverflowDamage &&
            OverflowAttack == other.OverflowAttack && Units == other.Units && Souls == other.Souls;

        public override bool Equals(object obj) => obj is SoulHarvestSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Burn;
                hash = (hash * 397) ^ OverflowDamage;
                hash = (hash * 397) ^ OverflowAttack;
                hash = (hash * 397) ^ Units;
                hash = (hash * 397) ^ Souls;
                return hash;
            }
        }
    }

    public static class SoulHarvestRules
    {
        /// <summary>One acted out-of-combat cast that changes nothing stops automatic retries until conditions change.</summary>
        public const int MaxNoProgressActed = 1;

        /// <summary>True when an acted harvest cast changed burn, Overflow headroom, or the harvestable corpse pool.</summary>
        public static bool MadeProgress(SoulHarvestSnapshot before, SoulHarvestSnapshot after) =>
            after.Burn < before.Burn ||
            after.OverflowDamage != before.OverflowDamage ||
            after.OverflowAttack != before.OverflowAttack ||
            after.Units < before.Units ||
            after.Souls < before.Souls;

        /// <summary>
        /// True when the situation after a halted no-progress cast has improved enough to try again
        /// (for example the caster moved closer to fresh corpses or accepted more burn).
        /// </summary>
        public static bool ConditionsImproved(SoulHarvestSnapshot stalledAt, SoulHarvestSnapshot current) =>
            current.Units > stalledAt.Units ||
            current.Souls > stalledAt.Souls ||
            current.Burn > stalledAt.Burn ||
            current.OverflowDamage > stalledAt.OverflowDamage;

        /// <summary>Whether out-of-combat harvesting may issue another cast after prior no-progress completions.</summary>
        public static bool MayRetryAfterNoProgress(int noProgressActed, SoulHarvestSnapshot stalledAt, SoulHarvestSnapshot current) =>
            noProgressActed < MaxNoProgressActed || ConditionsImproved(stalledAt, current);

        /// <summary>
        /// Mirrors native AbilityTargetsAround.Select's !CanTargetFriends gate: when CanTargetFriends is false,
        /// only player-faction units or units the caster can attack are eligible targets.
        /// </summary>
        public static bool PassesCanTargetFriends(bool canTargetFriends, bool targetIsPlayerFaction, bool casterCanAttack) =>
            canTargetFriends || targetIsPlayerFaction || casterCanAttack;
    }
}
