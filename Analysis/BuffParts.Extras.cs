// ★ v1.0.3 mod compatibility: buff and weapon-enchantment effects that were left unread, first met in Expanded Content,
// Psionics, WorldCrawl and Chronomancy. Most are components of the base game, read by their type; a mod's own components
// are read by name and field, so nothing depends on the mod: a component that is not as expected stays unread.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.Designers.Mechanics.WeaponEnchants;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Items;
using Kingmaker.Enums;
using Kingmaker.RuleSystem;
using Kingmaker.UI.GenericSlot;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Components;
using CompanionAI_Pathfinder.Tactics;

namespace CompanionAI_Pathfinder.Analysis
{
    public static partial class BuffPartsReader
    {
        /// <summary>Psionics' psychic strike charge: an empty buff the Soulknife's own feature reads on a hit.</summary>
        internal const string PsychicStrikeCharge = "e3b19008fa2f450d178ecf30829fab7b";
        private const string SoulknifeClass = "7c4a2f91e3b84d65a01758c91b2e3f40";
        private const string PowerfulStrikes = "490a9d7e50854c5e8f056a74920188b2";
        private const string PsychicWarriorClass = "4c8f9c4e7f224d9ba9b92f7a9f7e1d01";

        private static bool TryHand(EquipSlotBase.SlotType slot, out EnchantedHand hand)
        {
            hand = slot == EquipSlotBase.SlotType.SecondaryHand ? EnchantedHand.Off : EnchantedHand.Limbs;
            return slot == EquipSlotBase.SlotType.SecondaryHand || slot == EquipSlotBase.SlotType.AdditionalLimb;
        }

        /// <summary>The parts with a value on another hand; the rest of its enchantment is small and left out.</summary>
        private static void ReadOtherHand(BlueprintItemEnchantment enchantment, EnchantedHand hand, BlueprintBuff owner, BuffPartList list)
        {
            foreach (var part in ReadEnchantment(enchantment).Parts)
                if (part.Kind == BuffPartKind.WeaponEnhancement || part.Kind == BuffPartKind.Damage || part.Kind == BuffPartKind.ExtraAttack ||
                    part.Kind == BuffPartKind.GhostTouch)
                    list.Parts.Add(part.OnHand(hand, owner));
            list.NonCombat = true;
        }

        private static bool TryReadWeaponExtra(BlueprintItemEnchantment enchantment, BlueprintComponent c, BuffPartList list)
        {
            switch (c)
            {
                case WeaponExtraAttack speed when speed.Number > 0:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.ExtraAttack, Fixed = speed.Number });
                    return true;
                case WeaponDamageStatReplacement agile:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.DamageStatSwap, Stat = agile.Stat,
                        Bearer = agile.RequiresFinesse ? (u => u?.Descriptor?.State?.Features?.WeaponFinesse ?? false) : (Func<UnitEntityData, bool>)null
                    });
                    return true;
                case WeaponReality real when (real.Reality & Kingmaker.Enums.Damage.DamageRealityType.Ghost) != 0:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.GhostTouch });
                    return true;
                case IgnoreTargetDREnchantment _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.IgnoreReduction });
                    return true;
                case BrilliantEnergy _:
                    // The creatures it always misses are a second component of the same enchantment (MissAgainstFactOwner).
                    var misses = enchantment?.ComponentsArray?.OfType<MissAgainstFactOwner>().SelectMany(m => m.Facts.ToArray()).Where(f => f != null).ToArray();
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.BrilliantEnergy, FactConditions = misses != null && misses.Length > 0 ? misses : null });
                    return true;
                case MissAgainstFactOwner _:
                    return enchantment?.ComponentsArray?.Any(x => x is BrilliantEnergy) ?? false;
                default:
                    return false;
            }
        }

        private static bool TryReadExtra(BlueprintBuff owner, BlueprintComponent c, BuffPartList list)
        {
            switch (c)
            {
                case Evasion evade:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.Evasion, Owner = owner, HitSave = evade.SavingThrow });
                    return true;
                case ImprovedEvasion evade:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.Evasion, Owner = owner, HitSave = evade.SavingThrow, Improved = true });
                    return true;
                case AddFortification fort:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Fortification, Owner = owner,
                        Fixed = fort.UseContextValue ? 0 : fort.Bonus, Value = fort.UseContextValue ? fort.Value : null
                    });
                    return true;
                case ReachMultiplicator reach:
                {
                    int times = ReadInt(reach, "m_Multiplicator", 1);
                    if (times <= 1) return false;
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Reach, Owner = owner, Descriptor = ModifierDescriptor.UntypedStackable,
                        BearerAmount = u => (u?.Stats?.Reach?.BaseValue ?? 0) * (times - 1)
                    });
                    return true;
                }
                case IgnoreConcealment _:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.IgnoreConcealment, Owner = owner });
                    return true;
                case IgnoreDamageReductionOnAttack ignore:
                    list.Parts.Add(ReductionPart(owner, ignore.OnlyNaturalAttacks, ignore.WeaponType, ignore.CheckEnemyFact ? ignore.CheckedFact : null,
                        ignore.CriticalHit, ignore.OnlyOnFirstAttack));
                    return true;
                case MeleeWeaponSizeChange grown when grown.SizeCategoryChange > 0:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.WeaponDiceUp, Owner = owner, Fixed = grown.SizeCategoryChange, MeleeOnly = true,
                        Weapon = w => w != null && w.IsMelee
                    });
                    return true;
                // Smaller weapons on an enemy: about a die size less, two points a hit.
                case MeleeWeaponSizeChange shrunk when shrunk.SizeCategoryChange < 0:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Damage, Owner = owner, Fixed = 2 * shrunk.SizeCategoryChange, MeleeOnly = true, Descriptor = ModifierDescriptor.Penalty
                    });
                    return true;
                // ★ v1.0.3 review5 (mod audit): the bearer's own attacks miss - a curse on an enemy, a price on the caster (Blink).
                case SetFactOwnerMissChance miss when miss.Value != null:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.OwnMissChance, Owner = owner, Value = miss.Value, Descriptor = ModifierDescriptor.Penalty,
                        Conditional = miss.Conditions?.HasConditions == true || !(Field(miss, "m_Type") is SetFactOwnerMissChance.Type all && all == SetFactOwnerMissChance.Type.All)
                    });
                    return true;
                case BuffStatusCondition dark when dark.Condition == UnitCondition.PartialConcealmentOnAttacks:
                case AddCondition darkened when darkened.Condition == UnitCondition.PartialConcealmentOnAttacks:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.OwnMissChance, Owner = owner, Fixed = 20, Descriptor = ModifierDescriptor.Penalty });
                    return true;
                case AddOutgoingPhysicalDamageProperty property when property.AddMagic || property.AddMaterial || property.AddAlignment || property.AddReality || property.AddForm:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.DamageProperty, Owner = owner, Component = property });
                    return true;
                case PartialDRIgnore partly:
                {
                    var some = Field(partly, "m_CheckWeaponCategories") is bool check && check ? Field(partly, "m_WeaponCategories") as WeaponCategory[] : null;
                    bool byValue = Field(partly, "m_UseContextValue") is bool use && use;
                    var part = ReductionPart(owner, false, null, null, false, false);
                    part.Fixed = byValue ? 0 : partly.ReductionReduction;
                    part.Value = byValue ? Field(partly, "m_ReductionPenaltyModifier") as ContextValue : null;
                    if (some != null) part.Weapon = w => w != null && some.Contains(w.Category);
                    list.Parts.Add(part);
                    return true;
                }
                case AddAdditionalLimb limb when limb.Weapon != null:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.ExtraLimb, Owner = owner, Natural = limb.Weapon });
                    return true;
                // Falling below 0 HP heals its bearer instead (Phoenix Gift), or at least does not kill it (Deny Death).
                case Kingmaker.UnitLogic.Mechanics.Components.AddIncomingDamageTrigger net when net.ReduceBelowZero && !net.ActionsOnInitiator && net.Actions?.Actions != null:
                {
                    var healed = net.Actions.Actions.OfType<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionHealTarget>().FirstOrDefault(h => h.Value != null);
                    bool guarded = owner?.ComponentsArray?.Any(x => x is UnitHealthGuard) == true;
                    if (healed == null && !guarded) return false;
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.DeathSaveNet, Owner = owner, Dice = healed?.Value, Fixed = healed == null ? 1 : 0 });
                    return true;
                }
                case UnitHealthGuard _ when list.Parts.Any(p => p.Kind == BuffPartKind.DeathSaveNet):
                case AddImmortality _ when list.Parts.Any(p => p.Kind == BuffPartKind.DeathSaveNet):
                    return true;
                // A bonus on saves and one more roll when a save fails (Battlefield Clarity).
                case ModifyD20 clear when clear.AddSavingThrowBonus && !clear.AddBonus && !clear.Replace && !clear.WithChance && clear.Value != null &&
                                          clear.Rule == RuleType.SavingThrow:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Saves, Owner = owner, Value = clear.Value, Descriptor = clear.ModifierDescriptor, Conditional = clear.AgainstAlignment,
                        Against = clear.SpecificDescriptor ? (Kingmaker.Blueprints.Classes.Spells.SpellDescriptor)clear.SpellDescriptor : default
                    });
                    return true;
                case AddConditionImmunity terrain when terrain.Condition == UnitCondition.DifficultTerrain:
                // ★ v1.0.8 review2: no fall and no trip (flying creatures; Dark Codex gives the Demon's wings the game's feature for it).
                case AddConditionImmunity fall when fall.Condition == UnitCondition.Prone:
                case ManeuverImmunity trip when trip.Type == Kingmaker.RuleSystem.Rules.CombatManeuver.Trip:
                    list.NonCombat = true;
                    return true;
                case AddEffectContextFastHealing heal when heal.Bonus != null:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.FastHealing, Owner = owner, Value = heal.Bonus });
                    return true;
                case DerivativeStatBonus follow when follow.DerivativeStat == StatType.AdditionalAttackBonus ||
                                                     follow.DerivativeStat == StatType.AdditionalDamage || follow.DerivativeStat == StatType.AC:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.DerivativeOffence, Owner = owner, DerivativeBaseStat = follow.BaseStat, Stat = follow.DerivativeStat,
                        Descriptor = follow.Descriptor
                    });
                    return true;
                case ModifyD20 d20 when d20.AddBonus && d20.Bonus != null && !d20.Replace:
                {
                    bool partial = d20.WithChance || d20.AgainstAlignment || d20.SpecificDescriptor || d20.DispellOnRerollFinished;
                    if ((d20.Rule & RuleType.AttackRoll) != 0)
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Value = d20.Bonus, Conditional = partial, Descriptor = d20.BonusDescriptor });
                    if ((d20.Rule & RuleType.SavingThrow) != 0)
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Saves, Owner = owner, Value = d20.Bonus, Conditional = partial, Descriptor = d20.BonusDescriptor });
                    list.NonCombat = true;
                    return true;
                }
                // ★ v1.0.3 review5 (audit): +N to attacks, on any attack or under a condition nobody can judge ahead (Pillar of Hope).
                case AttackBonusConditional attack when attack.Bonus != null && !attack.CheckWielder:
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.Attack, Owner = owner, Value = attack.Bonus, Descriptor = attack.Descriptor,
                        Conditional = attack.Conditions?.Conditions != null && attack.Conditions.Conditions.Length > 0
                    });
                    return true;
                case AttackTypeChange touch when touch.NewType == Kingmaker.RuleSystem.AttackType.Touch && touch.OriginalType == Kingmaker.RuleSystem.AttackType.Melee:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.TouchAttacks, Owner = owner });
                    return true;
                case ShareFavoredEnemies share when !share.ToPet:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.SharedFavoredEnemy, Owner = owner, Multiplier = share.Half ? 2 : 1 });
                    return true;
                // Switching off other effects is priced by what hinders the recipient now (TacticalEngine.SuppressionRelief).
                case SuppressBuffs _:
                // Saves against a few named spells (Ameliorating Dazzle): too narrow to count on.
                case SavingThrowBonusAgainstSpecificSpells _:
                    list.NonCombat = true;
                    return true;
                case ModifyD20 skill when skill.Rule == RuleType.SkillCheck:
                case BuffAllSkillsBonus _:
                case FlatFootedIgnore _:
                case IgnorePartialConcealmentOnRangedAttacks _:
                    list.NonCombat = true;
                    return true;
                case AddCondition idle when idle.Condition == UnitCondition.CantAct:
                    if (!list.Parts.Any(p => p.Kind == BuffPartKind.TimeOut)) list.Parts.Add(new BuffPart { Kind = BuffPartKind.TimeOut, Owner = owner });
                    return true;
                // Part of the same time out: nothing more to price.
                case AddCondition held when (held.Condition == UnitCondition.CantMove || held.Condition == UnitCondition.CanNotAttack) && TakesTurns(owner):
                    return true;
                case Untargetable _ when TakesTurns(owner):
                    return true;
                case AddCondition early when early.Condition == UnitCondition.AttackOfOpportunityBeforeInitiative:
                    list.NonCombat = true;
                    return true;
                // The condition itself (Isekai's Phantom Step), as Greater Invisibility: nothing ends it but its time.
                case AddCondition unseen when unseen.Condition == UnitCondition.Invisible:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.Invisibility, Owner = owner, Fixed = 50 });
                    return true;
                case PromoteSpellDices dice when dice.Bonus >= 0:
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellDice, Owner = owner, Fixed = (int)dice.MinDice, Multiplier = Math.Max(1, dice.Bonus) });
                    return true;
                case AddMechanicsFeature feat:
                    switch (feat.Feature)
                    {
                        case AddMechanicsFeature.MechanicsFeatureType.Pounce:
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Pounce, Owner = owner });
                            return true;
                        // Small and hard to price: read, given nothing.
                        case AddMechanicsFeature.MechanicsFeatureType.ImprovedUnarmedStrike:
                        case AddMechanicsFeature.MechanicsFeatureType.CannotBeFlanked:
                        case AddMechanicsFeature.MechanicsFeatureType.Flying:
                            list.NonCombat = true;
                            return true;
                    }
                    return false;
            }
            if (TryReadTradeOff(owner, c, list)) return true;
            try { return TryReadModComponent(owner, c, list); }
            catch (Exception ex)
            {
                Main.Verbose($"[BuffParts] {owner?.name}: {c.GetType().Name} not read ({ex.Message})");
                return false;
            }
        }

        private static BuffPart ReductionPart(BlueprintBuff owner, bool natural, BlueprintWeaponType type, Kingmaker.Blueprints.Facts.BlueprintUnitFact fact,
            bool crit, bool first)
        {
            return new BuffPart
            {
                Kind = BuffPartKind.IgnoreReduction, Owner = owner, CritOnly = crit, FirstOnly = first,
                FactConditions = fact != null ? new[] { fact } : null,
                Weapon = natural || type != null ? (Func<BlueprintItemWeapon, bool>)(w => w != null && (!natural || w.IsNatural) && (type == null || w.Type == type)) : null
            };
        }

        private static bool TakesTurns(BlueprintBuff owner) =>
            owner != null && owner.GetComponents<AddCondition>().Any(c => c.Condition == UnitCondition.CantAct);

        /// <summary>Healing its bearer every round by an action (Psionics' True Metabolism) is fast healing.</summary>
        private static void ReadRoundHeal(BlueprintBuff owner, Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions actions, BuffPartList list)
        {
            var round = actions.NewRound?.Actions;
            if (round == null) return;
            foreach (var action in round)
                if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionHealTarget heal && heal.Value != null)
                    list.Parts.Add(new BuffPart { Kind = BuffPartKind.FastHealing, Owner = owner, Dice = heal.Value });
        }

        // ---------------------------------------------------------------- components of other mods, by name

        /// <summary>AddStatBonusIfHasFact.ShouldApplyBonus: with one fact, or all of them asked for, every one; else any.</summary>
        internal static bool GivesFactBonus(AddStatBonusIfHasFact c, UnitEntityData unit)
        {
            if (unit == null) return false;
            var facts = c.CheckedFacts;
            bool all = c.RequireAllFacts || facts.Length == 1, any = false;
            foreach (var fact in facts)
            {
                bool has = fact != null && unit.Descriptor.HasFact(fact);
                if (has && !all) return !c.InvertCondition;
                if (!has && all) return c.InvertCondition;
                any |= has;
            }
            return !c.InvertCondition;
        }

        /// <summary>Tabletop Tweaks' Magical Vestment on a buff; null for any other.</summary>
        public static BlueprintComponent VestmentOf(BlueprintBuff buff)
        {
            foreach (var c in buff?.ComponentsArray ?? new BlueprintComponent[0])
                if (c != null && c.GetType().Name == "MagicalVestmentComponent") return c;
            return null;
        }

        /// <summary>★ v1.0.3 review6: Tabletop Tweaks' components the game has none like (its replacements: StockComponents).</summary>
        private static bool TryReadTweaks(BlueprintBuff owner, BlueprintComponent c, string name, BuffPartList list)
        {
            switch (name)
            {
                // Lead Blades and the like: the weapon hits as if larger.
                case "WeaponSizeChangeTTT" when Field(c, "SizeChange") is ContextValue sizes:
                {
                    var range = Is(c, "CheckRangeType") && Field(c, "RangeType") is WeaponRangeType r ? r : (WeaponRangeType?)null;
                    var group = Is(c, "CheckWeaponGroup") && Field(c, "WeaponGroup") is Kingmaker.Blueprints.Items.Weapons.WeaponFighterGroup g
                        ? g : (Kingmaker.Blueprints.Items.Weapons.WeaponFighterGroup?)null;
                    var categories = Is(c, "CheckWeaponCategory") ? Field(c, "Categories") as WeaponCategory[] ?? new WeaponCategory[0] : null;
                    var one = Is(c, "CheckSpecificWeapon") ? (Field(c, "m_Weapon") as BlueprintItemWeaponReference)?.Get() : null;
                    if (Is(c, "CheckSpecificWeapon") && one == null) return false;
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.WeaponDiceUp, Owner = owner, Value = sizes,
                        Weapon = w => w != null && (range == null || range.Value.IsSuitableWeapon(w)) && (group == null || w.FighterGroup.Contains(group.Value)) &&
                                      (categories == null || categories.Contains(w.Category)) && (one == null || one.AssetGuid == w.AssetGuid)
                    });
                    return true;
                }
                // Cloak of Winds: whoever attacks the bearer (here: with a ranged weapon) takes the modifier.
                case "AttackBonusAgainstTargetTTT" when Field(c, "Value") is ContextValue value && !Is(c, "CheckCaster") && !Is(c, "CheckCasterFriend"):
                    list.Parts.Add(new BuffPart
                    {
                        Kind = BuffPartKind.ArmorClass, Owner = owner, Value = value, Multiplier = -1, Conditional = Is(c, "CheckRangeType")
                    });
                    return true;
                case "MagicalVestmentComponent":   // priced by the recipient's own armor (TacticalEngine.ArmorEnchantParts)
                    return true;
                // Energy attunement of a Black Blade: the enchantment on the blade in hand.
                case "BlackBladeEffect":
                {
                    var enchantment = (Field(c, "Enchantment") as BlueprintWeaponEnchantmentReference)?.Get();
                    if (enchantment == null) return false;
                    // Black Blade: Strike: +1 to +5 damage by the wielder's level (WeaponBlackBladeStrike.CalculateModifier).
                    var strike = enchantment.ComponentsArray.FirstOrDefault(e => e?.GetType().Name == "WeaponBlackBladeStrike");
                    if (strike != null && Field(strike, "WeilderProperty") is BlueprintUnitPropertyReference level)
                    {
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner, Weapon = w => w != null && !w.IsNatural && w.IsMelee,
                            BearerAmount = u => BuffExtraRules.BlackBladeStrike(level.Get()?.GetInt(u) ?? 0)
                        });
                        return true;
                    }
                    var read = ReadEnchantment(enchantment);
                    foreach (var part in read.Parts) list.Parts.Add(part.ForWeapons(w => w != null && !w.IsNatural && w.IsMelee, owner));
                    foreach (var unread in read.Unread) list.Unread.Add(unread);
                    return true;
                }
            }
            return false;
        }

        private static bool TryReadModComponent(BlueprintBuff owner, BlueprintComponent c, BuffPartList list)
        {
            var type = c.GetType();
            string space = type.Namespace ?? "";
            if (space.StartsWith("TabletopTweaks.Core.", StringComparison.Ordinal)) return TryReadTweaks(owner, c, type.Name, list);
            if (space.StartsWith("ExpandedContent.", StringComparison.Ordinal))
                switch (type.Name)
                {
                    case "WeaponTypeContextDamageBonus" when Field(c, "Value") is ContextValue value:
                    {
                        var categories = Field(c, "Categories") as WeaponCategory[];
                        bool except = Field(c, "ExceptForCategories") is bool x && x;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner, Value = value, Descriptor = DescriptorOf(c),
                            Weapon = except ? WeaponCategoryPredicate(null, categories) : WeaponCategoryPredicate(categories, null)
                        });
                        return true;
                    }
                    case "IgnoreDamageReductionOnAttackRangeType":
                    {
                        var fact = Field(c, "CheckEnemyFact") is bool check && check ? (Field(c, "m_CheckedFact") as BlueprintUnitFactReference)?.Get() : null;
                        var part = ReductionPart(owner, Field(c, "OnlyNaturalAttacks") is bool n && n, (Field(c, "m_WeaponType") as BlueprintWeaponTypeReference)?.Get(),
                            fact, Field(c, "CriticalHit") is bool crit && crit, Field(c, "OnlyOnFirstAttack") is bool first && first);
                        if (Field(c, "CheckWeaponRangeType") is bool ranged && ranged && Field(c, "RangeType") is WeaponRangeType kind)
                        {
                            var own = part.Weapon;
                            bool far = kind == WeaponRangeType.Ranged || kind == WeaponRangeType.RangedNormal || kind == WeaponRangeType.RangedTouch;
                            bool near = kind == WeaponRangeType.Melee || kind == WeaponRangeType.MeleeNormal || kind == WeaponRangeType.MeleeTouch;
                            part.Weapon = w => w != null && (own == null || own(w)) && (!far || w.IsRanged) && (!near || w.IsMelee);
                        }
                        list.Parts.Add(part);
                        return true;
                    }
                    // A penalty to saves against the caster's own spells only: worth the caster's share of the party's spells.
                    case "SavingThrowBonusAgainstCaster" when Field(c, "Value") is ContextValue value:
                    {
                        int saves = (Is(c, "Reflex") ? 1 : 0) + (Is(c, "Fortitude") ? 1 : 0) + (Is(c, "Will") ? 1 : 0);
                        if (saves == 0) return false;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Saves, Owner = owner, Value = value, SaveShare = saves / 3f, Stat = StatType.SaveWill,
                            Conditional = true, Descriptor = DescriptorOf(c)
                        });
                        return true;
                    }
                    case "AttackBonusAgainstNotCaster" when Field(c, "Value") is ContextValue value:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Value = value, Descriptor = DescriptorOf(c) });
                        return true;
                    case "ACBonusAgainstNotCaster" when Field(c, "Value") is ContextValue value:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ArmorClass, Owner = owner, Value = value, Descriptor = DescriptorOf(c) });
                        return true;
                    case "AddTargetAttackRollTriggerExpanded":
                        if (!TryReadRetaliation(Is(c, "OnlyHit"), Is(c, "CriticalHit"), Is(c, "OnlyMelee"), Field(c, "ActionsOnAttacker") as ActionList, owner, out var hitBack))
                            return false;
                        if (Is(c, "NotReach")) hitBack.Conditional = true;
                        list.Parts.Add(hitBack);
                        return true;
                    case "IncreaseSpellDCMagicSourceOnly":
                    case "IncreaseSpellCasterLevelMagicSourceOnly":
                    {
                        int bonus = ReadInt(c, "BonusDC", 0);
                        if (bonus <= 0) return false;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = type.Name.Contains("CasterLevel") ? BuffPartKind.CasterLevel : BuffPartKind.SpellDC, Owner = owner, Fixed = bonus,
                            Descriptor = DescriptorOf(c), Bearer = CastsFrom(Field(c, "m_AffectedSpellSource")?.ToString())
                        });
                        return true;
                    }
                }
            // ★ v1.0.6 (audit 6): prepared before a fight by the player: Contingency waits for the spell it is to hold, Temporal
            // Regression for the moment to go back to. Neither does anything for the fight by itself.
            else if (space == "Chronomancy" && (type.Name == "PendingContingency" || type.Name == "RegressionAnchor"))
            {
                list.Parts.Add(new BuffPart { Kind = BuffPartKind.NoCombatValue, Owner = owner });
                return true;
            }
            // ★ v1.0.6 review2: the mod's own marker. Alone it stands for something the player prepares (Retroactive Preparation's
            // empty slot, Threefold Aspect's age for the day); where it does something at the end, the rest of the buff is read.
            else if (TimeSpells.IsState(c, out bool acts))
            {
                if (!acts) list.Parts.Add(new BuffPart { Kind = BuffPartKind.NoCombatValue, Owner = owner });
                return true;
            }
            else if (space == "IsekaiMod.Components")
                switch (type.Name)
                {
                    case "SetFlatFootedOnAttack": list.Parts.Add(new BuffPart { Kind = BuffPartKind.FlatFootsTargets, Owner = owner }); return true;
                    case "ReflectDamage": list.Parts.Add(new BuffPart { Kind = BuffPartKind.ReflectsDamage, Owner = owner, Improved = Is(c, "FullCounter") }); return true;
                    case "ExtraSummonCount": list.Parts.Add(new BuffPart { Kind = BuffPartKind.MoreSummons, Owner = owner }); return true;
                }
            else if (space.StartsWith("Psionics.", StringComparison.Ordinal))
                switch (type.Name)
                {
                    case "MarkOfTheChallengerComponent":
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Fixed = -2, Descriptor = ModifierDescriptor.Penalty });
                        return true;
                    case "WeaponmasterTranceAttackBonus":
                        return Trance(owner, list, w => w != null && !w.IsNatural && w.Category != WeaponCategory.UnarmedStrike, null);
                    case "FeralWarriorTranceAttackBonus":
                        return Trance(owner, list, w => w != null && (w.IsNatural || w.Category == WeaponCategory.UnarmedStrike), null);
                    case "DervishTranceAttackBonus":
                        return Trance(owner, list, null, u =>
                        {
                            var off = u?.Body?.SecondaryHand;
                            var weapon = off != null && off.HasWeapon && !off.HasShield ? off.MaybeWeapon?.Blueprint : null;
                            return weapon != null && !weapon.IsNatural && weapon.Category != WeaponCategory.UnarmedStrike &&
                                   u.Body.CurrentHandsEquipmentSet.GripType != GripType.TwoHanded;
                        });
                    case "MindKnightTranceAttackBonus":
                        return Trance(owner, list, null, u => u?.Body?.PrimaryHand?.MaybeWeapon != null &&
                            u.Buffs.Enumerable.Any(b => b?.Blueprint?.ComponentsArray?.Any(x => x?.GetType().Name == "CallWeaponryComponent") ?? false));
                }
            return false;
        }

        private static bool Trance(BlueprintBuff owner, BuffPartList list, Func<BlueprintItemWeapon, bool> weapon, Func<UnitEntityData, bool> bearer)
        {
            list.Parts.Add(new BuffPart
            {
                Kind = BuffPartKind.Attack, Owner = owner, Descriptor = ModifierDescriptor.Competence, Weapon = weapon, Bearer = bearer,
                BearerAmount = u => BuffExtraRules.PsionicStep(ClassLevel(u, PsychicWarriorClass))
            });
            return true;
        }

        /// <summary>Buffs without components another feature of the same mod acts on.</summary>
        private static void ReadMarkerBuff(BlueprintBuff buff, BuffPartList list)
        {
            if (list.Parts.Count > 0 || !string.Equals(buff.AssetGuid.ToString(), PsychicStrikeCharge, StringComparison.OrdinalIgnoreCase)) return;
            list.Parts.Add(new BuffPart
            {
                Kind = BuffPartKind.PsychicStrike, Owner = buff, Weapon = w => w != null,
                BearerAmount = u =>
                {
                    int dice = BuffExtraRules.PsionicStep(ClassLevel(u, SoulknifeClass));
                    if (dice <= 0) return 0;
                    foreach (var fact in u.Facts.List)
                        if (string.Equals(fact?.Blueprint?.AssetGuid.ToString(), PowerfulStrikes, StringComparison.OrdinalIgnoreCase)) return dice + 1;
                    return dice;
                }
            });
        }

        private static int ClassLevel(UnitEntityData unit, string classGuid)
        {
            var classes = unit?.Descriptor?.Progression?.Classes;
            if (classes == null) return 0;
            foreach (var data in classes)
                if (string.Equals(data?.CharacterClass?.AssetGuid.ToString(), classGuid, StringComparison.OrdinalIgnoreCase)) return data.Level;
            return 0;
        }

        private static Func<UnitEntityData, bool> CastsFrom(string source) => u =>
        {
            var books = u?.Descriptor?.Spellbooks;
            if (books == null) return false;
            foreach (var book in books)
            {
                if (book?.Blueprint == null || book.MaxSpellLevel < 1) continue;
                if (source == "Arcane" ? book.Blueprint.IsArcane : source == "Divine" ? !book.Blueprint.IsArcane && !book.Blueprint.IsAlchemist : true) return true;
            }
            return false;
        };

        private static readonly Dictionary<(Type, string), FieldInfo> ModFields = new Dictionary<(Type, string), FieldInfo>();

        private static object Field(object o, string name)
        {
            var key = (o.GetType(), name);
            if (!ModFields.TryGetValue(key, out var field))
                ModFields[key] = field = HarmonyLib.AccessTools.Field(o.GetType(), name);
            return field?.GetValue(o);
        }

        private static bool Is(object o, string name) => Field(o, name) is bool b && b;

        private static int ReadInt(object o, string name, int fallback) => Field(o, name) is int i ? i : fallback;

        private static ModifierDescriptor DescriptorOf(object o) =>
            Field(o, "Descriptor") is ModifierDescriptor d ? d : ModifierDescriptor.UntypedStackable;
    }
}
