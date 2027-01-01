using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums.Damage;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.4 (author request): the element a caster gives all its spells (ChangeSpellElementalDamage: an Elementalist, the
    // Elemental bloodline's arcana, a Snowcaster). The game swaps it as the damage is prepared, so the estimates have to ask
    // the target about the element that arrives, not the one in the spell's blueprint.
    public static partial class CombatMath
    {
        private static readonly MethodInfo s_CloneAction = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Dictionary<(ContextActionDealDamage, DamageEnergyType), ContextActionDealDamage> Recoloured =
            new Dictionary<(ContextActionDealDamage, DamageEnergyType), ContextActionDealDamage>();
        private static readonly Dictionary<UnitEntityData, DamageEnergyType?> SpellElements = new Dictionary<UnitEntityData, DamageEnergyType?>();
        private static UnitEntityData s_ElementUnit;
        private static DamageEnergyType? s_ElementAssumed;

        private static void ClearSpellElements() => SpellElements.Clear();

        /// <summary>The element the caster's facts give its spells now (null: each keeps its own).</summary>
        internal static DamageEnergyType? SpellElementOf(UnitEntityData caster)
        {
            if (caster == null) return null;
            if (s_ElementUnit == caster) return s_ElementAssumed;
            if (SpellElements.TryGetValue(caster, out var known)) return known;
            DamageEnergyType? element = null;
            if (caster.Get<Kingmaker.UnitLogic.Parts.UnitPartChangeSpellElementalDamage>() != null)
                foreach (var fact in caster.Facts.List)
                    if (fact != null && fact.IsActive)
                        foreach (var c in fact.BlueprintComponents)
                            if (c is ChangeSpellElementalDamage change) element = change.Element;   // the last one has the last word
            SpellElements[caster] = element;
            return element;
        }

        /// <summary>The element left when <paramref name="without"/> ends: that of the last other one that is on.</summary>
        internal static DamageEnergyType? SpellElementOf(UnitEntityData caster, BlueprintBuff without)
        {
            DamageEnergyType? element = null;
            foreach (var fact in caster.Facts.List)
                if (fact != null && fact.IsActive && fact.Blueprint != without)
                    foreach (var c in fact.BlueprintComponents)
                        if (c is ChangeSpellElementalDamage change) element = change.Element;
            return element;
        }

        /// <summary>The estimates inside read the caster's spells with <paramref name="element"/> (null: their own).</summary>
        internal static IDisposable AssumeSpellElement(UnitEntityData caster, DamageEnergyType? element) => new ElementScope(caster, element);

        private sealed class ElementScope : IDisposable
        {
            internal ElementScope(UnitEntityData caster, DamageEnergyType? element)
            {
                s_ElementUnit = caster;
                s_ElementAssumed = element;
                ForgetElementReads();
            }

            public void Dispose()
            {
                s_ElementUnit = null;
                s_ElementAssumed = null;
                ForgetElementReads();
            }
        }

        private static void ForgetElementReads()
        {
            ClearEstimateMemo();
            DamageContexts.Clear();
            SrContexts.Clear();
            AbilityProfile.ClearConditionCache();
        }

        /// <summary>
        /// ★ v1.0.8 review2 (player log): the cast's descriptor with the element its caster gives it, as the game swaps it in the
        /// cast itself (ChangeSpellElementalDamage.ReplaceDescriptor on RuleCastSpell). A preview kept the blueprint's: Camellia
        /// turns every spell to cold, and her Fire Storm was read as 84 where it dealt 132 - the bonuses to cold spells of her
        /// bloodline and her gear ask the descriptor.
        /// </summary>
        private static void DescribeAsCast(Kingmaker.UnitLogic.Abilities.AbilityExecutionContext context, AbilityData ability)
        {
            if (!context.SpellDescriptor.IsElementalDescriptor()) return;
            var element = SpellElementOf(ability.Caster?.Unit);
            if (!element.HasValue) return;
            var arrives = element.Value.GetDamageEnergyDescriptor();
            context.RemoveSpellDescriptor(ElementDescriptors);
            context.AddSpellDescriptor(arrives == SpellDescriptor.None ? SpellDescriptor.Fire : arrives);
        }

        private const SpellDescriptor ElementDescriptors = SpellDescriptor.Fire | SpellDescriptor.Acid | SpellDescriptor.Cold |
                                                           SpellDescriptor.Electricity | SpellDescriptor.Sonic;

        /// <summary>The packet with the element it arrives with.</summary>
        internal static ContextActionDealDamage AsDealt(AbilityData ability, ContextActionDealDamage dmg)
        {
            if (ability?.Blueprint == null || dmg?.DamageType == null || dmg.DamageType.Type != DamageType.Energy || !ability.Blueprint.IsSpell) return dmg;
            var element = SpellElementOf(ability.Caster?.Unit);
            if (!element.HasValue || element.Value == dmg.DamageType.Energy || s_CloneAction == null) return dmg;
            var key = (dmg, element.Value);
            if (Recoloured.TryGetValue(key, out var made)) return made;
            made = (ContextActionDealDamage)s_CloneAction.Invoke(dmg, null);
            made.DamageType = new DamageTypeDescription { Type = DamageType.Energy, Energy = element.Value };
            return Recoloured[key] = made;
        }

        /// <summary>The element a toggle's buff gives, when that is all it does.</summary>
        internal static DamageEnergyType? ElementOf(BlueprintBuff buff)
        {
            var change = buff?.ComponentsArray?.OfType<ChangeSpellElementalDamage>().FirstOrDefault();
            return change != null && buff.ComponentsArray.All(c => c == null || c is ChangeSpellElementalDamage || c is Kingmaker.Blueprints.Classes.Spells.SpellDescriptorComponent)
                ? change.Element : (DamageEnergyType?)null;
        }
    }
}
