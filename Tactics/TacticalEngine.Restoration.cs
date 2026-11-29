// ★ v0.5.0 roadmap Batch 7D: Restoration / Lesser Restoration / Greater Restoration stat-damage and
// negative-level triage (reusing native ContextActionHealStatDamage & ContextActionHealEnergyDrain fields).
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private static readonly FieldInfo HealStatTypeField =
            AccessTools.Field(typeof(ContextActionHealStatDamage), "m_HealType");
        private static readonly FieldInfo HealStatClassField =
            AccessTools.Field(typeof(ContextActionHealStatDamage), "m_StatClass");

        private static readonly StatType[] PhysicalAttributes = { StatType.Strength, StatType.Dexterity, StatType.Constitution };
        private static readonly StatType[] MentalAttributes = { StatType.Intelligence, StatType.Wisdom, StatType.Charisma };
        private static readonly StatType[] AllAttributes =
        {
            StatType.Strength, StatType.Dexterity, StatType.Constitution,
            StatType.Intelligence, StatType.Wisdom, StatType.Charisma
        };

        /// <summary>
        /// Scores native ContextActionHealStatDamage and ContextActionHealEnergyDrain actions on conscious allies.
        /// Returns 0 when no affected ally has stat damage/drain or negative levels that the ability can restore.
        /// </summary>
        private static float RestorationRelief(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
            List<UnitEntityData> affectedAllies)
        {
            if (ctx == null || profile == null || affectedAllies == null || affectedAllies.Count == 0) return 0f;
            if (profile.StatDamageHeals.Count == 0 && profile.EnergyDrainHeals.Count == 0) return 0f;

            float total = 0f;
            try
            {
                for (int a = 0; a < affectedAllies.Count; a++)
                {
                    var ally = affectedAllies[a];
                    if (ally == null || !ally.Descriptor.State.IsConscious) continue;
                    float worth = AllyWorth(ctx, ally);
                    if (!(worth > 0f)) continue;

                    // 1. Ability damage / drain restoration (Lesser Restoration, Restoration, Greater Restoration...)
                    if (profile.StatDamageHeals.Count > 0 && ally.Stats != null)
                    {
                        float bestStatRestore = 0f;
                        for (int i = 0; i < profile.StatDamageHeals.Count; i++)
                        {
                            var act = profile.StatDamageHeals[i];
                            if (act == null || profile.AppliesTo(act, ability, ally) == EffectApplies.No) continue;
                            float v = ScoreStatDamageHeal(ability, act, ally, worth);
                            if (v > bestStatRestore) bestStatRestore = v;
                        }
                        total += bestStatRestore;
                    }

                    // 2. Negative level restoration (Restoration, Greater Restoration...)
                    if (profile.EnergyDrainHeals.Count > 0)
                    {
                        CombatMath.ReadDrain(ally, out int drained, out int level);
                        if (drained > 0)
                        {
                            int maxRestored = 0;
                            for (int i = 0; i < profile.EnergyDrainHeals.Count; i++)
                            {
                                var act = profile.EnergyDrainHeals[i];
                                if (act == null || profile.AppliesTo(act, ability, ally) == EffectApplies.No) continue;
                                int r = DrainAndPounceRules.EnergyDrainRestoredCount(
                                    drained, (int)act.TemporaryNegativeLevelsHeal, (int)act.PermanentNegativeLevelsHeal);
                                if (r > maxRestored) maxRestored = r;
                            }
                            if (maxRestored > 0)
                                total += DrainAndPounceRules.NegativeLevelRestorationValue(level, drained, maxRestored, worth);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] restoration score {ability?.Name}: {ex.Message}");
            }
            return total;
        }

        private static float ScoreStatDamageHeal(AbilityData ability, ContextActionHealStatDamage act, UnitEntityData ally, float allyWorth)
        {
            string healType = HealStatTypeField?.GetValue(act)?.ToString() ?? "Dice";
            string statClass = HealStatClassField?.GetValue(act)?.ToString() ?? "Any";
            var stats = statClass == "Physical" ? PhysicalAttributes
                      : statClass == "Mental" ? MentalAttributes
                      : AllAttributes;
            // ★ v0.5.0 review (Claude): as ContextActionHealStatDamage.RunAction does, one action heals either drain
            // (HealDrain) or damage, never both, and Dice / FullHealOneStat heal only the stat with the most of it (the
            // first such stat in StatTypeHelper.Attributes order), not the stat whose restoration would be worth most.
            bool healDrain = act.HealDrain;

            if (healType == "HealAllDamage")
            {
                float sum = 0f;
                for (int i = 0; i < stats.Length; i++)
                {
                    var attr = ally.Stats.GetStat(stats[i]) as ModifiableValueAttributeStat;
                    if (attr == null || !attr.Enabled) continue;
                    int healable = healDrain ? Math.Max(0, attr.Drain) : Math.Max(0, attr.Damage);
                    if (healable <= 0) continue;
                    sum += DrainAndPounceRules.StatRestorationValue(Math.Max(0, attr.ModifiedValue), healable, healable, allyWorth);
                }
                return Math.Min(allyWorth * 1.25f, sum);
            }

            ModifiableValueAttributeStat chosen = null;
            int most = 0;
            for (int i = 0; i < stats.Length; i++)
            {
                var attr = ally.Stats.GetStat(stats[i]) as ModifiableValueAttributeStat;
                if (attr == null || !attr.Enabled) continue;
                int healable = healDrain ? Math.Max(0, attr.Drain) : Math.Max(0, attr.Damage);
                if (healable > most) { chosen = attr; most = healable; }
            }
            if (chosen == null) return 0f;

            float pts = most;
            if (healType == "Dice")
            {
                var p = CombatMath.ParamsOf(ability);
                int cl = Math.Max(1, p?.CasterLevel ?? 1);
                var execCtx = CombatMath.CreateContext(ability, new Kingmaker.Utility.TargetWrapper(ally));
                pts = CombatMath.EvaluateDice(act.Value, execCtx, cl, maximize: false, empower: false);
                if (!(pts > 0f)) pts = 2.5f;
            }
            return DrainAndPounceRules.StatRestorationValue(Math.Max(0, chosen.ModifiedValue), most, pts, allyWorth);
        }
    }
}
