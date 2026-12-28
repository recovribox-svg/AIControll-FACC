// ★ v1.0.3 (review6 playtest): how the game puts a caster's damage bonuses together (RuleCalculateDamage.CalculateDamageValue; pure, unit-tested).
namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// (dice + bonus) x Empower, then the percentages. Resistances, halves and saves come after, in CombatMath's estimate.
    /// </summary>
    public static class SpellBonusRules
    {
        public static float Mean(int rolls, int sides, bool maximize) =>
            rolls <= 0 || sides <= 0 ? 0f : rolls * (maximize ? sides : (sides + 1f) / 2f);

        /// <summary>The factor of the packet's percentage and of the whole rule's share (0.5 = half again).</summary>
        public static float Percent(int bonusPercent, float? modifierBonus)
        {
            float factor = (1f + bonusPercent / 100f) * (1f + (modifierBonus ?? 0f));
            return factor > 0f ? factor : 0f;
        }

        /// <param name="average">the action's own mean, Empower included</param>
        /// <param name="firstOnly">a bonus of the first projectile only, spread over the <paramref name="deliveries"/></param>
        public static float Apply(float average, float extraDice, int bonus, int firstOnly, int deliveries, bool empower, float percent)
        {
            float extra = extraDice + bonus + (deliveries > 1 ? firstOnly / (float)deliveries : firstOnly);
            return (average + extra * (empower ? 1.5f : 1f)) * percent;
        }
    }
}
