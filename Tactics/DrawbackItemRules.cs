using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ Item reading Slice 1 (docs/ITEM_READING_PLAN.md 1d–1e): pure valuation rules for beneficial abilities/items
    /// that impose self-damage or Fatigue drawbacks (Potion of Invincibility's Deactivated negative-energy blast,
    /// Scroll of Instant Recovery's caster damage and permanent-until-rest Fatigue).
    /// </summary>
    public static class DrawbackItemRules
    {
        /// <summary>
        /// Cost in damage-equivalent points of a self-damage drawback with save fail chance, damage on failed/passed save
        /// (already after target damage reduction/immunity), current standing HP when the blast hits, death margin
        /// (max(10, Constitution)), and the unit's combat worth.
        /// </summary>
        public static float SelfDamageCost(float failChance, float failDamage, float passDamage,
            float currentHp, float deathMargin, float unitWorth)
        {
            float f = Clamp01(failChance);
            float fd = Math.Max(0f, failDamage);
            float pd = Math.Max(0f, passDamage);
            if (fd <= 0f && pd <= 0f) return 0f;
            float worth = Math.Max(0f, unitWorth);
            float hp = Math.Max(1f, currentHp);
            float margin = Math.Max(10f, deathMargin);
            float expected = f * fd + (1f - f) * pd;
            float drop = f * RiskMath.ChanceAtLeast(fd, hp) + (1f - f) * RiskMath.ChanceAtLeast(pd, hp);
            float kill = f * RiskMath.ChanceAtLeast(fd, hp + margin) + (1f - f) * RiskMath.ChanceAtLeast(pd, hp + margin);
            return ValueModel.HpReservePerPoint * expected + drop * worth + kill * 2f * worth;
        }

        /// <summary>
        /// Net value of an immunity-with-end-damage buff (e.g. Potion of Invincibility): HP damage prevented over the
        /// buff's rounds minus the end-of-buff self-damage cost at the standing HP expected when immunity expires.
        /// </summary>
        public static float ImmunityWithEndDamageNet(float incomingPerRound, float rounds, float currentHp,
            float unitWorth, float failChance, float failDamage, float passDamage, float deathMargin)
        {
            float inc = Math.Max(0f, incomingPerRound);
            float r = Math.Max(0f, rounds);
            float worth = Math.Max(0f, unitWorth);
            float gain = ValueModel.PreventionValue(inc, r, currentHp, inc, worth);
            float cost = SelfDamageCost(failChance, failDamage, passDamage, currentHp, deathMargin, worth);
            return gain - cost;
        }

        /// <summary>
        /// Cost of Fatigued/Exhausted (-2 Strength, -2 Dexterity, no Charge/Run) on the caster or wearer;
        /// <paramref name="permanent"/> adds the post-fight rest penalty when the condition is permanent-until-rest.
        /// </summary>
        public static float FatigueCost(float unitWorth, float remainingRounds, bool usesStrengthOrDexterity, bool permanent = true)
        {
            if (unitWorth <= 0f) return 0f;
            float fightRounds = Math.Min(3f, Math.Max(1f, remainingRounds));
            float perRoundShare = usesStrengthOrDexterity ? 0.08f : 0.04f;
            float persistentShare = permanent ? (usesStrengthOrDexterity ? 0.15f : 0.08f) : 0f;
            return unitWorth * (perRoundShare * fightRounds + persistentShare);
        }

        /// <summary>
        /// Net value of a party-heal scroll/ability carrying caster self-damage and optional Fatigue cost.
        /// </summary>
        public static float HealWithCasterDrawbackNet(float totalHealValue, float selfDamageCost, float fatigueCost) =>
            totalHealValue - Math.Max(0f, selfDamageCost) - Math.Max(0f, fatigueCost);

        private static float Clamp01(float v) => v <= 0f ? 0f : v >= 1f ? 1f : v;
    }
}
