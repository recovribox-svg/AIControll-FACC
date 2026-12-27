// ★ v1.0.3 (player report: Bane always took Aberration Bane, the first of the list): weapon effects that work only against
// some creatures (WeaponConditionalDamageDice / WeaponConditionalEnhancementBonus: every bane) counted at half whatever the
// enemies were, so all nineteen variants of the Shaman's Enemies' Bane tied and the first one won. The game's own condition is
// now asked of each enemy: the share counts by the hit points left, since that is where the weapon's damage will go.
using System;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.ElementsSystem;
using Kingmaker.Enums;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>Whether <paramref name="enemy"/> passes the part's condition, evaluated as ConditionsChecker.Check does (a null
        /// entry is skipped, And/Or stop early). Only the two condition kinds BuffPartsReader.ReadsEnemy lets through.</summary>
        private static bool EnemyPasses(UnitEntityData enemy, ConditionsChecker check)
        {
            if (enemy?.Descriptor == null) return false;
            var conditions = check?.Conditions;
            if (conditions == null || conditions.Length == 0) return true;
            bool and = check.Operation == Operation.And;
            for (int i = 0; i < conditions.Length; i++)
            {
                var condition = conditions[i];
                if (condition == null) continue;
                bool holds = false;
                if (condition is ContextConditionHasFact has)
                    holds = has.Fact != null && enemy.Descriptor.HasFact(has.Fact);
                else if (condition is ContextConditionAlignment alignment)
                    holds = enemy.Descriptor.Alignment.ValueRaw.HasComponent(alignment.Alignment);
                holds ^= condition.Not;
                if (and && !holds) return false;
                if (!and && holds) return true;
            }
            return and;
        }

        /// <summary>The share of the enemies' hit points left on enemies the part works against (0..1).</summary>
        private static float EnemyCheckShare(TacticalContext ctx, ConditionsChecker check)
        {
            if (ctx?.Enemies == null || ctx.Enemies.Count == 0) return 0.5f;
            float total = 0f, matched = 0f;
            try
            {
                for (int i = 0; i < ctx.Enemies.Count; i++)
                {
                    var enemy = ctx.Enemies[i];
                    if (enemy == null) continue;
                    float hp = Math.Max(1f, enemy.HPLeft);
                    total += hp;
                    if (EnemyPasses(enemy, check)) matched += hp;
                }
            }
            catch { return 0.5f; }
            return total > 0f ? matched / total : 0f;
        }
    }
}
