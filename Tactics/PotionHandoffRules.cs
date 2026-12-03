namespace CompanionAI_Pathfinder.Tactics
{
    internal static class PotionHandoffRules
    {
        internal static bool CanOffer(bool quickSlot, bool canTargetFriends, bool personal) =>
            quickSlot && canTargetFriends && !personal;

        internal static bool CanReceive(bool self, bool enemy, bool summoned) =>
            !self && !enemy && !summoned;

        /// <summary>
        /// ★ v0.5.50 review (author request): no hand-over to an ally that holds the same potion in its quick slots and can
        /// drink it itself - its own action uses its own potion, and the giver keeps its action and its potion. A downed or
        /// helpless ally cannot drink: the hand-over stays.
        /// </summary>
        internal static bool RecipientDrinksOwn(bool holdsSame, bool canDrink) => holdsSame && canDrink;
    }
}
