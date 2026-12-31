// ★ v1.0.6 review2 (foundational valuation): what a buff takes from its bearer - criticals confirmed on it, an energy that hurts
// it more, damage it does to itself - and plain bonuses that were left unread. All components of the base game, read by type.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using CompanionAI_Pathfinder.Tactics;

namespace CompanionAI_Pathfinder.Analysis
{
    public static partial class BuffPartsReader
    {
        private static bool TryReadTradeOff(BlueprintBuff owner, BlueprintComponent c, BuffPartList list)
        {
            switch (c)
            {
                case InitiatorCritAutoconfirm _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.CritConfirm, Owner = owner, Fixed = (int)TradeOffRules.Certain });
                    return true;
                case TargetCritAutoconfirm _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.CritConfirmArmor, Owner = owner, Fixed = -(int)TradeOffRules.Certain });
                    return true;
                case CriticalConfirmationBonus confirm:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.CritConfirm, Owner = owner, Fixed = confirm.Bonus, Value = confirm.Value,
                        MeleeOnly = confirm.CheckWeaponRangeType && confirm.Type == WeaponRangeType.Melee,
                        RangedOnly = confirm.CheckWeaponRangeType && confirm.Type == WeaponRangeType.Ranged
                    });
                    return true;
                case CriticalConfirmationACBonus guard:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.CritConfirmArmor, Owner = owner, Fixed = guard.Bonus, Value = guard.Value });
                    return true;
                case AddEnergyVulnerability weak:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.EnergyVulnerability, Owner = owner, EnergyType = weak.Type, Fixed = 1 });
                    return true;
                case AddCondition open when open.Condition == UnitCondition.SuppressedEnergyResistance || open.Condition == UnitCondition.SuppressedEnergyImmunity:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.EnergyOpened, Owner = owner, Fixed = open.Condition == UnitCondition.SuppressedEnergyImmunity ? 2 : 1
                    });
                    return true;
                // Against one group of weapons (the Metal Curse, Rolling Dodge): most, not all, of what a side carries.
                case ACContextBonusAgainstWeaponSubcategory group when group.Value != null:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.ArmorClass, Owner = owner, Value = group.Value, Descriptor = group.Descriptor, Conditional = true
                    });
                    return true;
                case BuffIncomingDamageIncrease taken:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.DamageTaken, Owner = owner, Value = taken.Value });
                    return true;
                case AddIncorporealDamageDivisor _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.Incorporeal, Owner = owner, Fixed = 1 });
                    return true;
                case GhostCriticalAndPrecisionImmunity _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.CritImmunity, Owner = owner, Fixed = 1 });
                    return true;
                case AddTargetBeforeAttackRollTrigger dare when dare.OnlyMelee && Provokes(dare.ActionsOnAttacker?.Actions):
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.Dares, Owner = owner, Fixed = 1 });
                    return true;
                case ImpromptuSneakAttack _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.FlatFootsTargets, Owner = owner });
                    return true;
                case AddOutgoingDamageTrigger more when more.CheckAbilityType && more.m_AbilityType == AbilityType.Spell &&
                                                        more.CheckEnergyDamageType && more.Actions?.Actions?.Length == 1 &&
                                                        more.Actions.Actions[0] is ContextActionDealDamage extra && extra.Value != null:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.SpellEnergyDamage, Owner = owner, EnergyType = more.EnergyType, Dice = extra.Value
                    });
                    return true;
                case AddFeatureToPet companion when companion.Feature != null:
                {
                    if (!(Field(companion, "m_PetType") is PetType type) || type != PetType.AnimalCompanion) return false;
                    return ReadShared(owner, companion.Feature.ComponentsArray, true, list);
                }
                // ---- plain bonuses with a condition on the weapon or the creature ----
                case WeaponFocus focus when focus.WeaponType != null && focus.AttackBonus != 0:
                    list.Parts.Add(OfWeapon(BuffPartKind.Attack, owner, focus.WeaponType, focus.AttackBonus, focus.Descriptor));
                    return true;
                case WeaponGroupDamageBonus group:
                {
                    var of = group.WeaponGroup;
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Damage, Owner = owner, Fixed = group.DamageBonus, Value = group.AdditionalValue, Descriptor = group.Descriptor,
                        Weapon = w => w != null && WeaponFighterGroupHelper.Contains(w.FighterGroup, of)
                    });
                    return true;
                }
                case WeaponTypeCriticalMultiplierIncrease multiplier when multiplier.WeaponType != null && multiplier.AdditionalMultiplier > 0:
                    list.Parts.Add(OfWeapon(BuffPartKind.CritMultiplier, owner, multiplier.WeaponType, multiplier.AdditionalMultiplier, ModifierDescriptor.UntypedStackable));
                    return true;
                case WeaponTypeCriticalEdgeIncrease edge when edge.WeaponType != null:
                    list.Parts.Add(OfWeapon(BuffPartKind.CritRangeDouble, owner, edge.WeaponType, 0, ModifierDescriptor.UntypedStackable));
                    return true;
                case DamageBonusAgainstFactOwner against when against.CheckedFact != null:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Damage, Owner = owner, Fixed = against.DamageBonus, Value = against.Bonus, Descriptor = against.Descriptor,
                        FactConditions = new[] { against.CheckedFact }
                    });
                    return true;
                case DamageBonusConditional when_ when when_.Bonus != null:
                {
                    bool readable = ReadsEnemy(when_.Conditions, when_.CheckWielder);
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Damage, Owner = owner, Value = when_.Bonus, Descriptor = when_.Descriptor,
                        EnemyCheck = readable ? when_.Conditions : null, Conditional = !readable && HasLimit(when_.Conditions)
                    });
                    return true;
                }
                case ACBonusAgainstWeaponType shield when shield.ArmorClassBonus != 0:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.ArmorClass, Owner = owner, Fixed = shield.ArmorClassBonus, Descriptor = shield.Descriptor, Conditional = true
                    });
                    return true;
                case TemporaryHitPointsConstitutionBased life:
                {
                    int each = life.BonusMultiplier;
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.TempHp, Owner = owner, Value = life.Value, Descriptor = life.Descriptor,
                        BearerAmount = u => Math.Max(0, u?.Stats?.Constitution?.Bonus ?? 0) * each
                    });
                    return true;
                }
                case ManeuverBonus maneuver when maneuver.Bonus != 0:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.Maneuvers, Owner = owner, Fixed = maneuver.Bonus });
                    return true;
                case SpellResistanceAgainstAlignment resists when resists.Value != null && resists.Alignment != AlignmentComponent.None:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.SpellResistance, Owner = owner, Value = resists.Value, AgainstAlignment = resists.Alignment
                    });
                    return true;
                // Ability checks and concentration: nothing the appraisal gives a number to.
                case BuffAbilityRollsBonus _:
                case ConcentrationBonus _:
                    list.NonCombat = true;
                    return true;
            }
            return false;
        }

        private static BuffPart OfWeapon(BuffPartKind kind, BlueprintBuff owner, BlueprintWeaponType type, int amount, ModifierDescriptor descriptor) =>
            new BuffPart { Kind = kind, Owner = owner, Fixed = amount, Descriptor = descriptor, Weapon = w => w != null && w.Type == type };

        private static bool Provokes(GameAction[] actions) =>
            actions != null && actions.Any(a => a is ContextActionProvokeAttackOfOpportunity);

        /// <summary>What it gives its bearer's companion or the party, as parts of their own; false when some of it is unread.</summary>
        private static bool ReadShared(BlueprintBuff owner, BlueprintComponent[] components, bool pet, BuffPartList list)
        {
            var given = new BuffPartList();
            ReadInto(owner, components, given, 1);
            if (given.Unread.Count > 0) return false;
            if (given.Parts.Count > 0)
                list.Parts.Add(new BuffPart { Kind = BuffPartKind.SharedParts, Owner = owner, Fixed = 1, Shared = given.Parts, SharedWithPet = pet });
            else list.NonCombat = true;
            return true;
        }

        /// <summary>Damage it does to itself each round, and a buff it gives the whole party while it lasts.</summary>
        private static void ReadTradeOffActions(BlueprintBuff owner, AddFactContextActions actions, BuffPartList list, int depth)
        {
            foreach (var hurt in SelfDamageOf(actions))
                list.Parts.Add(new BuffPart { Kind = BuffPartKind.SelfDamage, Owner = owner, Dice = hurt.Value });
            if (depth > 1) return;
            foreach (var action in actions.Activated?.Actions ?? Array.Empty<GameAction>())
            {
                if (!(action is ContextActionPartyMembers party)) continue;
                foreach (var given in party.Action?.Actions ?? Array.Empty<GameAction>())
                    if (given is ContextActionApplyBuff apply && apply.Buff != null && apply.Buff != owner &&
                        !ReadShared(apply.Buff, apply.Buff.ComponentsArray, false, list)) list.Unread.Add(nameof(ContextActionPartyMembers));
            }
        }

        /// <summary>The damage a buff's round actions deal to whoever put it on (ContextActionOnContextCaster).</summary>
        private static IEnumerable<ContextActionDealDamage> SelfDamageOf(AddFactContextActions actions)
        {
            foreach (var action in actions?.NewRound?.Actions ?? Array.Empty<GameAction>())
                if (action is ContextActionOnContextCaster self)
                    foreach (var inner in self.Actions?.Actions ?? Array.Empty<GameAction>())
                        if (inner is ContextActionDealDamage deal && deal.Value != null) yield return deal;
        }

        /// <summary>Everything these actions do is hurt whoever started them, by an amount that is read (<see cref="BuffPartKind.SelfDamage"/>):
        /// a price, not a danger to others.</summary>
        internal static bool OnlyHurtsItself(AddFactContextActions actions)
        {
            if ((actions?.Activated?.Actions?.Length ?? 0) > 0 || (actions?.Deactivated?.Actions?.Length ?? 0) > 0 ||
                (actions?.Dispose?.Actions?.Length ?? 0) > 0) return false;
            var round = actions?.NewRound?.Actions;
            return round != null && round.Length > 0 && round.All(a => a is ContextActionOnContextCaster self &&
                (self.Actions?.Actions ?? Array.Empty<GameAction>()).All(i => i is ContextActionDealDamage d && d.Value != null));
        }

        /// <summary>It suppresses only what it hands out itself (the Emerald Chainmail's wearer has no part in its own gift).</summary>
        internal static bool SuppressesOnlyItsOwn(BlueprintBuff buff, SuppressBuffs suppress)
        {
            if (suppress.Descriptor.Value != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None || (suppress.Schools?.Length ?? 0) > 0) return false;
            var own = new HashSet<BlueprintBuff>();
            foreach (var actions in buff.GetComponents<AddFactContextActions>())
                foreach (var action in actions.Activated?.Actions ?? Array.Empty<GameAction>())
                    if (action is ContextActionPartyMembers party)
                        foreach (var given in party.Action?.Actions ?? Array.Empty<GameAction>())
                            if (given is ContextActionApplyBuff apply && apply.Buff != null) own.Add(apply.Buff);
            int count = 0;
            foreach (var b in suppress.Buffs) { count++; if (b == null || !own.Contains(b)) return false; }
            return count > 0;
        }
    }
}
