using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v1.0.6 review2 (foundational valuation): pure rules for effects that take something from their bearer for what they give
    /// (the Crimson Banner, the Sunset Belt, Come and Get Me). No game types, no allocation.
    /// </summary>
    public static class TradeOffRules
    {
        /// <summary>A threat every confirmation roll of which succeeds (InitiatorCritAutoconfirm, TargetCritAutoconfirm).</summary>
        public const float Certain = 100f;

        /// <summary>A free toggle goes off only for a clear gain, so it does not go back and forth.</summary>
        public const float SwitchOffBar = 1f;

        /// <summary>
        /// The share of a routine's damage that changes when critical confirmation rolls get <paramref name="bonus"/> (less when it
        /// is negative): of the attacks that hit, <paramref name="threat"/>/<paramref name="hit"/> threaten; a confirmed one deals
        /// <paramref name="multiplier"/> times its damage.
        /// </summary>
        public static float ConfirmShare(float hit, float threat, float multiplier, float bonus)
        {
            if (!(hit > 0f) || !(threat > 0f) || !(multiplier > 1f) || float.IsNaN(bonus)) return 0f;
            hit = Math.Min(0.95f, hit);
            float then = bonus >= Certain ? 1f : Math.Max(0.05f, Math.Min(0.95f, hit + 0.05f * bonus));
            return Math.Min(1f, threat / hit) * (then - hit) * (Math.Min(6f, multiplier) - 1f);
        }

        /// <summary>What a vulnerability adds a round: half again of the damage of that energy (AddEnergyVulnerability).</summary>
        public static float VulnerabilityPerRound(float incoming, float energyShare) =>
            incoming > 0f && energyShare > 0f ? 0.5f * incoming * Math.Min(1f, energyShare) : 0f;

        /// <summary>Flat damage more on each weapon hit taken (BuffIncomingDamageIncrease).</summary>
        public static float MoreTakenPerRound(float attackIncoming, float perHit, float amount) =>
            attackIncoming > 0f && perHit > 0f ? attackIncoming / perHit * amount : 0f;

        /// <summary>
        /// Attacks of opportunity its attackers give a bearer that dares them (Come and Get Me): one for each melee attack on it, at
        /// most what it may make in a round. <paramref name="perHit"/> and <paramref name="hit"/> are the attackers'.
        /// </summary>
        public static float DaredAttacks(float meleeIncoming, float perHit, float hit, int opportunities)
        {
            if (!(meleeIncoming > 0f) || !(perHit > 0f) || opportunities <= 0) return 0f;
            return Math.Min(opportunities, meleeIncoming / perHit / Math.Max(0.05f, hit));
        }

        /// <summary>The damage incorporeality keeps from it: half of what weapons and energy deal.</summary>
        public static float IncorporealPerRound(float incoming, bool already) => already || !(incoming > 0f) ? 0f : incoming * 0.5f;

        /// <summary>A free toggle that is on and costs more than it gives (<paramref name="net"/> below nothing) is worth switching
        /// off by that much; 0 when it is not.</summary>
        public static float SwitchOffWorth(float net, float lateShare) =>
            net < -SwitchOffBar && lateShare > 0f ? -net * Math.Min(1f, lateShare) : 0f;
    }
}
