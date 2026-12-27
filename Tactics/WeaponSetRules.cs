namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.3.70 features6 review: the weapon-set switch's pure parts (unit-tested). The game side is
    /// <c>TacticalEngine.AddWeaponSetCandidate</c>.
    /// </summary>
    public static class WeaponSetRules
    {
        /// <summary>
        /// What the current weapon is worth against the other set: its options this decision when it has any, else the
        /// price it had earlier this turn (<paramref name="earlier"/>; turn-based, once the standard action is spent no weapon
        /// option is built). False with neither: the switch is not offered (it was compared with 0).
        /// </summary>
        public static bool CurrentPrice(bool priced, float best, float? earlier, out float price)
        {
            if (priced) { price = best; return true; }
            if (earlier.HasValue) { price = earlier.Value; return true; }
            price = 0f;
            return false;
        }

        /// <summary>
        /// ★ v1.0.3: which way a set may be switched. Mixed goes both ways; Melee and Ranged only back to the weapon they ask for
        /// (a Ranged archer who starts with the sword in hand draws the bow).
        /// </summary>
        public static bool Offered(Settings.RangePreference preference, bool currentRanged) =>
            preference == Settings.RangePreference.Mixed || (preference == Settings.RangePreference.Ranged) != currentRanged;

        /// <summary>★ v1.0.3 review4: empty-hand weapons worth emptying the hands for: natural ones, never unarmed strikes.</summary>
        public static bool IsClaw(bool natural, bool unarmed) => natural && !unarmed;

        /// <summary>An earlier price still stands: this round (turn-based, the same turn), or the last one in real time.</summary>
        public static bool Fresh(int pricedRound, int round, bool realTime) =>
            round >= pricedRound && round - pricedRound <= (realTime ? 1 : 0);
    }
}
