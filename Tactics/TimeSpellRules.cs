using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v1.0.6 review2 (Chronomancy): what giving back an action, or going back in time, is worth. Pure: no game assembly,
    /// unit-tested.
    /// </summary>
    public static class TimeSpellRules
    {
        /// <summary>Regress costs a negative level for every two rounds since the anchor (RegressAction: seconds / 12).</summary>
        public const float SecondsPerLevel = 12f;

        /// <summary>Hit points an even score's lost Constitution point takes from every level: half a point each on average.</summary>
        public static float ConstitutionPointHp(int characterLevel) => Math.Max(1, characterLevel) * 0.5f;

        /// <summary>
        /// Borrow Swift: the best swift action it gives back, less the price in hit points as a share of what the unit has left
        /// times what the unit is worth. Nothing when the price would take what is left.
        /// </summary>
        public static float BorrowWorth(float bestSwift, float priceHp, float hpLeft, float unitWorth)
        {
            if (!(bestSwift > 0f) || !(hpLeft > 0f) || float.IsNaN(unitWorth)) return 0f;
            if (!(priceHp > 0f)) return bestSwift;
            if (priceHp >= hpLeft) return 0f;
            return Math.Max(0f, bestSwift - priceHp / hpLeft * Math.Max(0f, unitWorth));
        }

        /// <summary>The negative levels a return after <paramref name="seconds"/> costs (whole ones; none for the mythic spell).</summary>
        public static int RegressLevels(double seconds, bool mythic) =>
            mythic || !(seconds > 0d) ? 0 : (int)(seconds / SecondsPerLevel);

        /// <summary>
        /// The hit points Regress brings back, less what its negative levels take (<paramref name="levelsHp"/>); 0 when it brings
        /// nothing, or when the levels would kill (as many as the character has).
        /// </summary>
        public static float RegressHeal(float recordedHp, float hpNow, float maxHp, int levels, int characterLevel, float levelsHp)
        {
            if (levels > 0 && levels >= characterLevel) return 0f;
            float back = Math.Min(recordedHp, maxHp) - hpNow - Math.Max(0f, levelsHp);
            return back > 0f ? back : 0f;
        }
    }
}
