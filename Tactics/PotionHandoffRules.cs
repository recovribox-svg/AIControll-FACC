namespace CompanionAI_Pathfinder.Tactics
{
    public static class PotionHandoffRules
    {
        public static bool CanOffer(bool quickSlot, bool canTargetFriends, bool personal) =>
            quickSlot && canTargetFriends && !personal;

        public static bool CanReceive(bool self, bool enemy, bool summoned) =>
            !self && !enemy && !summoned;

        /// <summary>
        /// ★ v0.5.50 review (author request): no hand-over to an ally that holds the same potion (or ★ v0.5.80: any healing
        /// potion when offering a healing potion) in its quick slots and can drink it itself - its own action uses its own
        /// potion, and the giver keeps its action and its potion. A downed or helpless ally cannot drink: the hand-over stays.
        /// </summary>
        public static bool RecipientDrinksOwn(bool holdsSame, bool canDrink) => holdsSame && canDrink;

        /// <summary>
        /// ★ v0.5.80 review: a companion holding only a single healing potion across its quick slots keeps that last potion
        /// for a self-emergency rather than handing it away to another ally. ★ v0.5.80 review2 (author decision): not from a
        /// downed ally, who cannot drink one of its own; whether that revive is worth it stays the revive price's question
        /// (ValueModel.SpentReviveChance).
        /// </summary>
        public static bool KeepLastHealPotionForSelf(int quickSlotHealPotions, bool recipientDowned = false) =>
            !recipientDowned && quickSlotHealPotions <= 1;

        /// <summary>
        /// ★ v0.5.80 review2 (author decision): the largest chance of going down at the hand-over spot that a back-line,
        /// ranged, support or badly hurt companion accepts to revive a downed ally from a spot in an enemy's reach. Its walk
        /// must still provoke nothing; a standing ally is never worth that spot to it.
        /// </summary>
        public const float BacklineReviveDropShare = 0.25f;

        /// <summary>
        /// ★ v0.5.80 review: refuse walking into danger to hand over a healing potion to an ally. Backline/ranged/support/
        /// badly-hurt companions must neither provoke attacks of opportunity nor finish exposed; healthy frontliners never
        /// enter harmful areas, never risk more than RiskTolerance drop chance, and only provoke/stay exposed when rescuing
        /// a downed ally (and even when exposed for a standing ally, only up to half RiskTolerance).
        /// ★ v0.5.80 review2 (author decision): a back-line companion may finish exposed to revive a downed ally when its walk
        /// provokes nothing and its chance of going down there is at most <see cref="BacklineReviveDropShare"/> of the
        /// tolerance (a downed ally lies beside whoever dropped it, so the spot is nearly always in an enemy's reach).
        /// </summary>
        public static bool AllowApproach(bool healingHandoff, bool backlineOrSquishy, bool targetDowned,
                                         int provokeAttacks, bool exposed, bool inArea,
                                         float dropChance, float riskTolerance)
        {
            if (!healingHandoff) return true;
            if (inArea) return false;
            if (float.IsNaN(dropChance) || float.IsInfinity(dropChance) ||
                float.IsNaN(riskTolerance) || float.IsInfinity(riskTolerance)) return false;
            float clampedDrop = dropChance < 0f ? 0f : dropChance;
            float clampedTolerance = riskTolerance < 0f ? 0f : riskTolerance;
            if (clampedDrop > clampedTolerance) return false;
            if (backlineOrSquishy)
            {
                if (provokeAttacks > 0) return false;
                if (!exposed) return true;
                return targetDowned && clampedDrop <= clampedTolerance * BacklineReviveDropShare;
            }
            if (provokeAttacks > 0 && !targetDowned) return false;
            if (!targetDowned && exposed && clampedDrop > clampedTolerance * 0.5f) return false;
            return true;
        }
    }
}
