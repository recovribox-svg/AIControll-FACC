// ★ v1.0.3 (review6 playtest, [DmgCheck] on Ice Storm: 24-37 dealt against 17.5 estimated): what a caster's own feats, class
// features, items and buffs add to a spell's damage rolls. The combat log showed "+4 [Signature Ability]" on every roll; the
// base game has more of the kind: the draconic bloodline's +1 per die, the evoker's Intense Spells, the Sun domain, the Gold
// Dragon's dice, the Primordial aeon gaze, elemental damage in percent. All of them answer the game's damage rule by the
// ability that is the damage's reason, so the rule is asked, as a preview (DamagePreview), with the packet the ability would
// deal: a mod's bonus is counted like the game's own, without a list of components.
//
// Asked only when a fact or worn item of the caster, or a fact of the target, answers that rule in a way that can matter to
// a spell. Kinetic blasts keep their learned share (DamageObserver), which already holds what such bonuses add.
using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        /// <summary>
        /// The mean of one delivery of <paramref name="dmg"/> (<paramref name="average"/>: its own dice and bonus, Empower included)
        /// with what the game's damage rule adds for this caster, ability and target. A bonus the game gives the first projectile
        /// only (Intense Spells) is spread over the <paramref name="deliveries"/>.
        /// </summary>
        private static float WithSpellBonuses(float average, AbilityData ability, MechanicsContext context, ContextActionDealDamage dmg,
                                              UnitEntityData target, int fallbackLevel, bool maximize, bool empower, bool area, int deliveries)
        {
            var caster = ability?.Caster?.Unit;
            if (caster == null || target == null || context == null || dmg?.DamageType == null || dmg.Value == null) return average;
            if (!AnswersSpellDamage(caster, target)) return average;
            if (ability.Blueprint.GetComponent<Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist>() != null) return average;
            // The game rolls the disbelief in the same rule once the context is a shadow's (a shadow creature's ability). ★ v1.0.8
            // review2: a shadow copy's own context becomes one only as it is cast (RuleCastSpell), so its bonuses can be read.
            if (context.IsShadow) return average;
            SpellDamageCasters.TryGetValue(caster, out var answering);
            try
            {
                // An Angel's sword shows its light on the target of every damage rule: not for an estimate.
                if (answering.Shows != null) answering.Shows.DisableFx = true;
                var dice = dmg.Value is ForgedDice ? DiceFormula.Zero
                    : new DiceFormula(FusedDiceCount(ability, EvaluateValue(dmg.Value.DiceCountValue, context, fallbackLevel)), dmg.Value.DiceType);
                // ★ v1.0.6 (audit 12): with the element the caster gives it: a bonus to fire spells is none to a fireball of cold.
                var damage = AsDealt(ability, dmg).DamageType.CreateDamage(dice, 0);
                damage.CalculationType.Set(DamageCalculationType.Maximized, null);   // no roll taken from the game's own numbers
                damage.IgnoreModifiers = dmg.IgnoreUnitModifiers;
                var rule = DamagePreview.Calculate(caster, target, new DamageBundle(damage) { IsAoE = area || dmg.IsAoE }, context);
                float percent = SpellBonusRules.Percent(damage.BonusPercent, rule.ParentRule.ModifierBonus);
                // Damage rolled before (ReadPreRolledFromSharedValue) takes no new dice and no flat bonus, only what the target adds.
                if (dmg.ReadPreRolledFromSharedValue) return SpellBonusRules.Apply(average, 0f, damage.BonusTargetRelated, 0, 1, empower, percent);
                int first = 0;
                if (deliveries > 1)
                    foreach (var modifier in damage.Modifiers)
                        if (modifier.Fact != null && FirstProjectileOnly(modifier.Fact.Blueprint)) first += modifier.Value;
                var rolled = damage.Dice.ModifiedValue;
                float extraDice = SpellBonusRules.Mean(rolled.Rolls, rolled.Dice.Sides(), maximize) - SpellBonusRules.Mean(dice.Rolls, dice.Dice.Sides(), maximize);
                return SpellBonusRules.Apply(average, extraDice, damage.TotalBonus - first, first, deliveries, empower, percent);
            }
            catch (Exception ex)
            {
                AbilityDiscovery.ReportOnce($"spellbonus|{ability.Blueprint?.AssetGuid}|{ex.GetType().Name}|{CombatMemory.Fight}",
                    () => $"[Math] what {caster.CharacterName} adds to {ability.Name}'s damage could not be read: {ex.GetType().Name} at {ThrownAt(ex)}");
                return average;
            }
            finally
            {
                if (answering.Shows != null) answering.Shows.DisableFx = false;
            }
        }

        private static bool FirstProjectileOnly(BlueprintFact fact) =>
            fact?.GetComponent<IntenseSpells>() != null || fact?.GetComponent<IncreaseSpellDamageByClassLevel>() != null;

        // Who answers the damage rule for a spell, once a frame per unit.
        private static readonly Dictionary<UnitEntityData, (bool Any, MechanicsContext Shows)> SpellDamageCasters =
            new Dictionary<UnitEntityData, (bool, MechanicsContext)>();
        private static readonly Dictionary<UnitEntityData, bool> SpellDamageTargets = new Dictionary<UnitEntityData, bool>();
        private static readonly Dictionary<Type, bool> SpellDamageTypes = new Dictionary<Type, bool>();
        private static int s_SpellDamageFrame = -1;

        private static void ClearSpellDamageReads()
        {
            SpellDamageCasters.Clear();
            SpellDamageTargets.Clear();
        }

        private static bool AnswersSpellDamage(UnitEntityData caster, UnitEntityData target)
        {
            if (Time.frameCount != s_SpellDamageFrame)
            {
                s_SpellDamageFrame = Time.frameCount;
                SpellDamageCasters.Clear();
                SpellDamageTargets.Clear();
            }
            if (!SpellDamageCasters.TryGetValue(caster, out var own)) SpellDamageCasters[caster] = own = CasterAnswers(caster);
            if (own.Any) return true;
            if (!SpellDamageTargets.TryGetValue(target, out bool hers)) SpellDamageTargets[target] = hers = TargetAnswers(target);
            return hers;
        }

        private static (bool Any, MechanicsContext Shows) CasterAnswers(UnitEntityData caster)
        {
            bool any = false;
            MechanicsContext shows = null;
            foreach (var fact in caster.Facts.List)
            {
                if (fact == null || !fact.Active || !AnyAnswers(fact.Blueprint)) continue;
                any = true;
                if (shows == null && fact.Blueprint.GetComponent<AngelSwordAdditionalDamageAndHeal>() != null &&
                    !(fact.MaybeContext?.DisableFx ?? true)) shows = fact.MaybeContext;
            }
            var slots = any ? null : caster.Body?.EquipmentSlots;
            if (slots == null) return (any, shows);
            foreach (var slot in slots)
            {
                var item = slot?.MaybeItem;
                if (item == null) continue;
                foreach (var enchantment in item.Enchantments)
                    if (enchantment != null && AnyAnswers(enchantment.Blueprint)) return (true, null);
            }
            return (false, null);
        }

        private static bool TargetAnswers(UnitEntityData target)
        {
            foreach (var fact in target.Facts.List)
            {
                var components = fact != null && fact.Active ? fact.Blueprint?.ComponentsArray : null;
                if (components == null) continue;
                foreach (var component in components)
                    if (component is IncomingDamageAndHealingModifier taken && taken.Type != IncomingDamageAndHealingModifier.ModifyingType.OnlyHeal ||
                        component is DamageBonusAgainstTarget mark && mark.ApplyToSpellDamage) return true;
            }
            return false;
        }

        private static bool AnyAnswers(BlueprintFact blueprint)
        {
            var components = blueprint?.ComponentsArray;
            if (components == null) return false;
            foreach (var component in components) if (AddsToSpellDamage(component)) return true;
            return false;
        }

        /// <summary>The component answers the damage rule for its owner's damage, and not only for a weapon's or for damage reduction.</summary>
        public static bool AddsToSpellDamage(BlueprintComponent component)
        {
            if (component == null) return false;
            var type = component.GetType();
            if (!SpellDamageTypes.TryGetValue(type, out bool answers))
                SpellDamageTypes[type] = answers = component is IInitiatorRulebookHandler<RuleCalculateDamage> && !WeaponOnly.Contains(type) &&
                                                  !(component is Kingmaker.Blueprints.Items.Ecnchantments.WeaponEnchantmentLogic);
            if (!answers) return false;
            if (component is DamageBonusConditional bonus) return !bonus.OnlyWeaponDamage;
            if (component is EnergyDamageBonus energy) return !energy.WeaponDamageOnly;
            return true;
        }

        /// <summary>The game's own handlers of the rule that change a weapon's damage, critical hits or damage reduction only.</summary>
        private static readonly HashSet<Type> WeaponOnly = new HashSet<Type>
        {
            typeof(AscendantElement), typeof(IgnoreCritImmunity), typeof(OutflankDamageBonus), typeof(PartialDRIgnore), typeof(PenetratingStrike),
            typeof(WeaponParametersDamageBonus)
        };
    }
}
