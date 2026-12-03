using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        private static readonly Dictionary<UnitEntityData, KeyValuePair<int, int>> s_OpportunityArmor =
            new Dictionary<UnitEntityData, KeyValuePair<int, int>>();
        private static int s_OpportunityArmorFrame = -1;

        /// <summary>
        /// ★ Spell Dance (SD3): the AC <paramref name="unit"/> has against attacks of opportunity only, from its active facts
        /// (ACBonusAgainstAttackOfOpportunity: the Spell Dance's +2 to +8, the Shifter's Woodland Grace +2). The game adds it in
        /// RuleCalculateAC only for an attack of opportunity with a weapon (RuleAttackWithWeapon.IsAttackOfOpportunity), so an
        /// ordinary attack estimate leaves it out; the attack-of-opportunity pricing (TacticalEngine.PriceAttacks) applies it.
        /// Untyped (ModifierDescriptor.None): every source adds. <paramref name="once"/> is the part that lasts for one attack
        /// of opportunity only: a fact that removes itself when the first one is made, hit or miss
        /// (AddTargetAttackWithWeaponTrigger, OnAttackOfOpportunity, ContextActionRemoveSelf: the Hermit's Recluse's Stride
        /// +20). Once a frame per unit.
        /// </summary>
        internal static int AttackOfOpportunityArmorBonus(UnitEntityData unit, out int once)
        {
            once = 0;
            if (unit == null) return 0;
            if (s_OpportunityArmorFrame != Time.frameCount)
            {
                s_OpportunityArmor.Clear();
                s_OpportunityArmorFrame = Time.frameCount;
            }
            if (s_OpportunityArmor.TryGetValue(unit, out var known)) { once = known.Value; return known.Key; }
            int lasting = 0;
            try
            {
                foreach (var fact in unit.Facts.List)
                {
                    if (!(fact?.Blueprint is BlueprintScriptableObject blueprint) || !fact.Active) continue;
                    int bonus = 0;
                    foreach (var component in blueprint.GetComponents<ACBonusAgainstAttackOfOpportunity>())
                    {
                        if (component.NotAttackOfOpportunity) continue;
                        try { bonus += component.Bonus.Calculate(fact.MaybeContext); }
                        catch { }
                    }
                    if (bonus == 0) continue;
                    if (EndsOnFirstOpportunity(blueprint)) once += bonus;
                    else lasting += bonus;
                }
            }
            catch { lasting = 0; once = 0; }
            s_OpportunityArmor[unit] = new KeyValuePair<int, int>(lasting, once);
            return lasting;
        }

        private static bool EndsOnFirstOpportunity(BlueprintScriptableObject blueprint)
        {
            foreach (var trigger in blueprint.GetComponents<AddTargetAttackWithWeaponTrigger>())
            {
                if (trigger.GetType() != typeof(AddTargetAttackWithWeaponTrigger) || !trigger.OnAttackOfOpportunity ||
                    trigger.OnlyHit || trigger.CriticalHit || trigger.OnlyMelee || trigger.OnlyRanged || trigger.CheckCategory) continue;
                foreach (var action in trigger.ActionOnSelf?.Actions ?? new Kingmaker.ElementsSystem.GameAction[0])
                    if (action is ContextActionRemoveSelf) return true;
            }
            return false;
        }
    }
}
