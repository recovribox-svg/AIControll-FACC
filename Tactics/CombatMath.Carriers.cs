// ★ Fusion coverage C6 (author request; docs/FUSION_COVERAGE_C6_C8.md): the buffs a spell puts on its target that the engine
// read as "not harmful" because no flag or control marks them, though they only hurt or hinder their bearer. One reader, by
// mechanism, from the buff's own components (supplied exports and assembly):
//  - Damage: damage the buff deals its bearer - when it lands (AddFactContextActions / AddBuffActions Activated: Excruciating
//    Deformation), each round (NewRound: Touch of Slime's Constitution, Excruciating Deformation's Dexterity and fire), when it
//    ends (Deactivated: Acidic Spray's acid, behind a Reflex save), or when the bearer attacks, once a round
//    (AddInitiatorAttackRollTrigger on its owner with a one-round cooldown buff: Serenity's 3d6). Ability damage counts by its
//    hit-point equivalent (DrainEquivalent). A removal on fire or cold (AddEnergyDamageTrigger) and a movement penalty ride along.
//  - Hinders: only penalties the value reader does not price - touch AC (ACTouchBonus, Penalty), energy vulnerability
//    (AddDamageResistanceEnergy with a negative multiplier), a spell-resistance penalty (AddSpellResistance with
//    AllSpellResistancePenaltyDoNotUse): the Peer Through spells. Never a gain for the bearer; credited nothing.
//  - Mixed: a size decrease with its stat changes (Reduce Person: -2 Strength, +2 Dexterity, smaller). Priced by the stat
//    reader's net share, never above it, never below nothing.
//  - Benefit: temporary hit points only (Enervation's undead branch). Priced as damage the bearer will not take.
//  - PeriodicControl: each round a save ends it, else a second save puts a control on (Phantasmal Putrefaction: Will, then
//    Fortitude or nauseated, as its child). Priced by the chance it is on in each round.
// Anything else (Curse of Magic Negation's spell resistance and negated spellblight: it also stands against the party's own
// later spells) stays unread. Metadata only, once per buff: no buff, context or rule is created or run.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.Buffs.Conditions;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;
using Kingmaker.Utility;
using Kingmaker.RuleSystem;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        internal enum CarrierKind { None, Damage, Hinders, Mixed, Benefit, PeriodicControl, ActivatedControl, ScheduledRound, AntiHeal }

        internal sealed class CarrierPlan
        {
            internal CarrierKind Kind;
            internal string Unread;
            internal ActionList Activated, Round, Deactivated;
            /// <summary>Damage the bearer takes when it attacks, at most once a round (the cooldown buff's).</summary>
            internal ActionList OnAttack;
            /// <summary>Damage the bearer takes when it takes an offensive action, at most once a round (Jolting Portent).</summary>
            internal ActionList OnOffensiveAction;
            internal BlueprintBuff OnTriggerCooldown;
            /// <summary>PeriodicControl / ActivatedControl: the initial/round saves and the control buff applied.</summary>
            internal ContextActionSavingThrow ControlFirstSave, ControlSecondSave, ControlRepeatSave;
            internal BlueprintBuff Control;
            internal ContextActionApplyBuff ControlApply;
            /// <summary>ScheduledRound (Resonating Word): actions scheduled for each BuffConditionCheckRoundNumber.</summary>
            internal List<KeyValuePair<int, ActionList>> RoundSchedule;
            internal SpellResistanceAgainstSpellDescriptor AntiHealSr;
            internal bool HasKill;
            internal TemporaryHitPointsRandom TempHp;
        }

        private static readonly Dictionary<BlueprintBuff, CarrierPlan> s_CarrierPlans = new Dictionary<BlueprintBuff, CarrierPlan>();
        private static readonly System.Reflection.FieldInfo TouchDescriptor =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.Designers.Mechanics.Facts.ACTouchBonus), "m_Descriptor");

        internal static CarrierPlan CarrierPlanOf(BlueprintBuff buff)
        {
            if (buff == null) return new CarrierPlan { Unread = "no buff" };
            if (s_CarrierPlans.TryGetValue(buff, out var known)) return known;
            var plan = new CarrierPlan();
            try { ReadCarrier(buff, plan); }
            catch (Exception ex) { plan.Kind = CarrierKind.None; plan.Unread = ex.GetType().Name; }
            if (plan.Kind == CarrierKind.None && plan.Unread == null) plan.Unread = "nothing it does to its bearer was read";
            if (s_CarrierPlans.Count > 4096) s_CarrierPlans.Clear();
            s_CarrierPlans[buff] = plan;
            return plan;
        }

        private static void ReadCarrier(BlueprintBuff buff, CarrierPlan plan)
        {
            bool damage = false, hinders = false, shrinks = false, stats = false, tempHp = false, revealOrStealth = false, antiHeal = false;
            foreach (var component in buff.ComponentsArray ?? Array.Empty<BlueprintComponent>())
            {
                switch (component)
                {
                    case null:
                    case SpellDescriptorComponent _:
                    case ContextCalculateSharedValue _:
                    case RemoveWhenCombatEnded _:
                        continue;
                    case ContextRankConfig config when CasterLevelConfig(config):
                        continue;
                    case AddFactContextActions facts:   // and AddBuffActions, which derives from it
                        if (!CarrierLists(buff, facts.Activated, facts.NewRound, facts.Deactivated, facts.Dispose, plan)) return;
                        damage |= plan.Activated != null || plan.Round != null || plan.Deactivated != null;
                        continue;
                    case AddInitiatorAttackRollTrigger trigger when trigger.OnOwner:
                        if (plan.OnAttack != null || !OnceARoundDamage(buff, trigger.Action, out var hit, out var atkCd, plan)) { plan.Unread = "attack trigger"; return; }
                        plan.OnAttack = hit;
                        if (atkCd != null) plan.OnTriggerCooldown = atkCd;
                        damage = true;
                        continue;
                    // ★ v1.0.3 review5 (audit): Edict of Retaliation - each weapon attack its bearer makes hurts it. Counted once a round;
                    // the like for its spells (AddAbilityUseTrigger below) is not counted.
                    case Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger attack when attack.ActionsOnInitiator &&
                        plan.OnAttack == null && CarrierDamageList(buff, attack.Action, 0, false, plan, null):
                        plan.OnAttack = attack.Action;
                        damage = true;
                        continue;
                    case Kingmaker.UnitLogic.FactLogic.AddAbilityUseTrigger cast when plan.OnAttack != null &&
                        CarrierDamageList(buff, cast.Action, 0, false, plan, null):
                        continue;
                    case AddOffensiveActionTrigger trigger:
                        if (plan.OnOffensiveAction != null || !OnceARoundDamage(buff, trigger.Action, out var offHit, out var offCd, plan)) { plan.Unread = "offensive trigger"; return; }
                        plan.OnOffensiveAction = offHit;
                        if (offCd != null) plan.OnTriggerCooldown = offCd;
                        damage = true;
                        continue;
                    case AddEnergyDamageTrigger energy when RemovalOnly(energy.Actions):
                        continue;   // ends it early on that energy: no credit, never a gain
                    case AddConditionImmunity imm when imm.Condition == UnitCondition.Invisible || imm.Condition == UnitCondition.GreaterInvisibility:
                        revealOrStealth = true;
                        continue;
                    case AddStatBonus stealth when stealth.Stat == StatType.SkillStealth && stealth.Value <= 0:
                    case BuffSkillStealthBonus buffStealth when buffStealth.Value <= 0:
                        revealOrStealth = true;
                        continue;
                    case SpellResistanceAgainstSpellDescriptor sr when (sr.SpellDescriptor.Value & (SpellDescriptor.RestoreHP | SpellDescriptor.Cure)) != 0 && plan.AntiHealSr == null:
                        plan.AntiHealSr = sr;
                        antiHeal = true;
                        continue;
                    case BuffMovementSpeed speed when speed.Value < 0:
                    case Kingmaker.Designers.Mechanics.Facts.ACTouchBonus touch when TouchDescriptor?.GetValue(touch) is Kingmaker.Enums.ModifierDescriptor d &&
                                                                                     d == Kingmaker.Enums.ModifierDescriptor.Penalty:
                    case AddSpellResistance resistance when resistance.AllSpellResistancePenaltyDoNotUse:
                    case SufferFromHealing _:
                        hinders = true;
                        continue;
                    case AddDamageResistanceEnergy vulnerable when vulnerable.UseValueMultiplier &&
                        vulnerable.ValueMultiplier?.ValueType == ContextValueType.Simple && vulnerable.ValueMultiplier.Value < 0:
                        hinders = true;
                        continue;
                    case ChangeUnitSize size when size.SizeDelta < 0:
                        shrinks = true;
                        continue;
                    case AddGenericStatBonus _:
                        stats = true;
                        continue;
                    case TemporaryHitPointsRandom random when plan.TempHp == null:
                        plan.TempHp = random;
                        tempHp = true;
                        continue;
                    default:
                        plan.Unread = component.GetType().Name;
                        return;
                }
            }
            if (plan.ControlApply != null) plan.Kind = damage || hinders || shrinks || stats || tempHp || antiHeal ? CarrierKind.None : CarrierKind.ActivatedControl;
            else if (plan.RoundSchedule != null) plan.Kind = damage || hinders || shrinks || stats || tempHp || antiHeal || revealOrStealth ? CarrierKind.None : CarrierKind.ScheduledRound;
            else if (plan.ControlFirstSave != null) plan.Kind = damage || hinders || shrinks || stats || tempHp || antiHeal || revealOrStealth ? CarrierKind.None : CarrierKind.PeriodicControl;
            else if (damage) plan.Kind = shrinks || stats || tempHp || antiHeal || revealOrStealth || (plan.HasKill && plan.Round == null) ? CarrierKind.None : CarrierKind.Damage;
            else if (antiHeal) plan.Kind = hinders || shrinks || stats || tempHp || revealOrStealth ? CarrierKind.None : CarrierKind.AntiHeal;
            else if (tempHp) plan.Kind = hinders || shrinks || stats || revealOrStealth ? CarrierKind.None : CarrierKind.Benefit;
            else if (shrinks) plan.Kind = hinders || revealOrStealth ? CarrierKind.None : CarrierKind.Mixed;
            else if (hinders && !stats && !revealOrStealth) plan.Kind = CarrierKind.Hinders;
            if (plan.Kind == CarrierKind.None && plan.Unread == null) plan.Unread = "a mix this reader does not take";
        }

        /// <summary>The fact actions: damage lists, or control/scheduled patterns; a dispose list must be empty.</summary>
        private static bool CarrierLists(BlueprintBuff buff, ActionList activated, ActionList round, ActionList deactivated, ActionList dispose,
                                         CarrierPlan plan)
        {
            if (!Empty(dispose)) { plan.Unread = "dispose actions"; return false; }
            if (!Empty(activated) && Empty(deactivated) && plan.Activated == null && plan.Round == null && plan.ControlApply == null &&
                ActivatedControl(activated, round, plan))
                return true;
            if (!Empty(activated))
            {
                if (!CasterBookkeepingOnly(activated))
                {
                    if (plan.Activated != null || !CarrierDamageList(buff, activated, 0, false, plan, null)) { plan.Unread = "activation actions"; return false; }
                    plan.Activated = activated;
                }
            }
            if (!Empty(deactivated))
            {
                if (plan.Deactivated != null || !CarrierDamageList(buff, deactivated, 0, false, plan, null)) { plan.Unread = "deactivation actions"; return false; }
                plan.Deactivated = deactivated;
            }
            if (!Empty(round))
            {
                if (plan.Round != null || plan.ControlFirstSave != null || plan.RoundSchedule != null) { plan.Unread = "two round lists"; return false; }
                if (CarrierDamageList(buff, round, 0, false, plan, null)) plan.Round = round;
                else if (!RoundControl(round, plan) && !RoundScheduled(buff, round, plan)) { plan.Unread = "round actions"; return false; }
            }
            return true;
        }

        private static bool CasterBookkeepingOnly(ActionList list)
        {
            if (Empty(list)) return false;
            foreach (var a in list.Actions)
            {
                if (a == null || a is ContextActionSpawnFx) continue;
                if (a is ContextActionApplyBuff apply && apply.ToCaster && apply.Buff != null) continue;
                return false;
            }
            return true;
        }

        private static bool IsHitDiceChecker(ConditionsChecker checker)
        {
            var conds = checker?.Conditions;
            if (conds == null || conds.Length == 0) return false;
            foreach (var c in conds)
                if (!(c is ContextConditionHitDice hd) || hd.AddSharedValue) return false;
            return true;
        }

        /// <summary>Damage to the bearer only (hit points, ability damage, or Hit Dice kill), saves with their two branches, removal, effects.</summary>
        private static bool CarrierDamageList(BlueprintBuff buff, ActionList list, int depth, bool inSave, CarrierPlan plan, BlueprintBuff ignoredCooldown, bool inHitDice = false)
        {
            if (depth > 8) return false;
            bool any = false;
            foreach (var action in list?.Actions ?? Array.Empty<GameAction>())
            {
                switch (action)
                {
                    case null:
                    case ContextActionSpawnFx _:
                        continue;
                    case ContextActionRemoveSelf _:
                        continue;
                    // ★ v1.0.3 review5 (audit): a poison that ends by naming its own buff (the Monk's Ki Poison), and a bare marker put
                    // on beside the damage (Implosion's "already tried").
                    case ContextActionRemoveBuff own when EndsItself(own, buff):
                        continue;
                    case ContextActionApplyBuff bare when !bare.ToCaster && bare.Buff != null && (bare.Buff.ComponentsArray?.Length ?? 0) == 0:
                        continue;
                    case ContextActionApplyBuff apply when ignoredCooldown != null && apply.Buff == ignoredCooldown && !apply.ToCaster:
                        continue;
                    case ContextActionKill _ when inHitDice:
                        plan.HasKill = true;
                        any = true;
                        continue;
                    case Conditional cond when cond.GetType() == typeof(Conditional) && IsHitDiceChecker(cond.ConditionsChecker):
                        bool tEmpty = Empty(cond.IfTrue), fEmpty = Empty(cond.IfFalse);
                        if (tEmpty && fEmpty) return false;
                        if (!tEmpty && !CarrierDamageList(buff, cond.IfTrue, depth + 1, inSave, plan, ignoredCooldown, true)) return false;
                        if (!fEmpty && !CarrierDamageList(buff, cond.IfFalse, depth + 1, inSave, plan, ignoredCooldown, true)) return false;
                        any = true;
                        continue;
                    case ContextActionDealDamage deal when deal.GetType() == typeof(ContextActionDealDamage):
                        bool validBonus = TickValue(buff, deal.Value?.BonusValue) || deal.Value?.BonusValue?.ValueType == ContextValueType.Shared;
                        if (deal.Value == null || !TickValue(buff, deal.Value.DiceCountValue) || !validBonus ||
                            deal.Half || (!inSave && deal.HalfIfSaved) || deal.ReadPreRolledFromSharedValue || deal.AddAdditionalDamage ||
                            deal.AddFavoredEnemyDamage || deal.UseWeaponDamageModifiers || deal.UseMinHPAfterDamage ||
                            deal.WriteResultToSharedValue || deal.WriteRawResultToSharedValue || deal.WriteCriticalToSharedValue ||
                            deal.Drain || deal.IsAoE || deal.DamageType == null) return false;
                        any = true;
                        continue;
                    case ContextActionSavingThrow save when save.GetType() == typeof(ContextActionSavingThrow):
                        if (!PlainSaveOrShared(save)) return false;
                        bool saveHasBody = false;
                        foreach (var sub in save.Actions.Actions)
                        {
                            if (sub == null || sub is ContextActionSpawnFx || sub is ContextActionRemoveSelf) continue;
                            if (sub is ContextActionConditionalSaved saved)
                            {
                                bool failEmpty = Empty(saved.Failed), succEmpty = Empty(saved.Succeed);
                                if (!failEmpty && !CarrierDamageList(buff, saved.Failed, depth + 1, false, plan, ignoredCooldown, inHitDice)) return false;
                                if (!succEmpty && !EndsOnly(saved.Succeed, buff) && !CarrierDamageList(buff, saved.Succeed, depth + 1, false, plan, ignoredCooldown, inHitDice)) return false;
                                if (!failEmpty || !succEmpty) saveHasBody = true;
                            }
                            else if (sub is ContextActionDealDamage innerDeal && innerDeal.GetType() == typeof(ContextActionDealDamage))
                            {
                                bool validInnerBonus = TickValue(buff, innerDeal.Value?.BonusValue) || innerDeal.Value?.BonusValue?.ValueType == ContextValueType.Shared;
                                if (innerDeal.Value == null || !TickValue(buff, innerDeal.Value.DiceCountValue) || !validInnerBonus ||
                                    innerDeal.Half || innerDeal.ReadPreRolledFromSharedValue || innerDeal.AddAdditionalDamage ||
                                    innerDeal.AddFavoredEnemyDamage || innerDeal.UseWeaponDamageModifiers || innerDeal.UseMinHPAfterDamage ||
                                    innerDeal.WriteResultToSharedValue || innerDeal.WriteRawResultToSharedValue || innerDeal.WriteCriticalToSharedValue ||
                                    innerDeal.Drain || innerDeal.IsAoE || innerDeal.DamageType == null) return false;
                                saveHasBody = true;
                            }
                            else return false;
                        }
                        if (!saveHasBody) return false;
                        any = true;
                        continue;
                    default:
                        return false;
                }
            }
            return any;
        }

        /// <summary>A passed save that only ends the buff.</summary>
        private static bool EndsOnly(ActionList list, BlueprintBuff buff)
        {
            foreach (var action in list.Actions)
                if (action != null && !(action is ContextActionRemoveSelf) && !(action is ContextActionRemoveBuff own && EndsItself(own, buff))) return false;
            return true;
        }

        private static bool EndsItself(ContextActionRemoveBuff remove, BlueprintBuff buff) => !remove.ToCaster && remove.Buff != null && remove.Buff == buff;

        private static bool ActivatedControl(ActionList activated, ActionList round, CarrierPlan plan)
        {
            var actActions = activated?.Actions;
            if (actActions?.Length != 1 || !(actActions[0] is ContextActionSavingThrow init) || init.GetType() != typeof(ContextActionSavingThrow) ||
                !PlainSave(init) || !(init.Actions.Actions[0] is ContextActionConditionalSaved initBranch) ||
                !Empty(initBranch.Succeed) || initBranch.Failed?.Actions?.Length != 1 ||
                !(initBranch.Failed.Actions[0] is ContextActionApplyBuff apply) || apply.ToCaster || apply.Buff == null ||
                AbilityProfile.BuffControl(apply.Buff) == ControlStrength.None)
                return false;

            ContextActionSavingThrow repeatSave = null;
            if (!Empty(round))
            {
                var rActions = round.Actions;
                if (rActions?.Length != 1 || !(rActions[0] is Conditional guard) || guard.GetType() != typeof(Conditional) ||
                    guard.ConditionsChecker?.Conditions?.Length != 1 || !Empty(guard.IfFalse) ||
                    guard.IfTrue?.Actions?.Length != 1 || !(guard.IfTrue.Actions[0] is ContextActionSavingThrow rSave) ||
                    rSave.GetType() != typeof(ContextActionSavingThrow) || !PlainSave(rSave) ||
                    !(rSave.Actions.Actions[0] is ContextActionConditionalSaved rBranch) || !Empty(rBranch.Failed))
                    return false;
                var cond = guard.ConditionsChecker.Conditions[0];
                bool matchesBuff = (cond is ContextConditionHasFact hasFact && !hasFact.Not && hasFact.Fact == apply.Buff) ||
                                   (cond is ContextConditionHasBuff hasBuff && !hasBuff.Not && hasBuff.Buff == apply.Buff);
                if (!matchesBuff) return false;
                var succ = rBranch.Succeed?.Actions;
                if (succ?.Length != 1) return false;
                bool removes = (succ[0] is ContextActionRemoveBuff rem && !rem.ToCaster && rem.Buff == apply.Buff) ||
                               succ[0] is ContextActionRemoveSelf;
                if (!removes) return false;
                repeatSave = rSave;
            }

            plan.ControlFirstSave = init;
            plan.ControlRepeatSave = repeatSave;
            plan.Control = apply.Buff;
            plan.ControlApply = apply;
            return true;
        }

        private static bool RoundScheduled(BlueprintBuff buff, ActionList round, CarrierPlan plan)
        {
            var entries = new List<KeyValuePair<int, ActionList>>();
            if (!CollectRoundSchedule(buff, round, entries, 0) || entries.Count == 0) return false;
            plan.RoundSchedule = entries;
            return true;
        }

        private static bool CollectRoundSchedule(BlueprintBuff buff, ActionList list, List<KeyValuePair<int, ActionList>> entries, int depth)
        {
            if (depth > 8 || Empty(list)) return depth > 0;
            if (list.Actions.Length != 1 || !(list.Actions[0] is Conditional cond) || cond.GetType() != typeof(Conditional))
                return false;
            var conds = cond.ConditionsChecker?.Conditions;
            if (conds == null || conds.Length != 1 || !(conds[0] is BuffConditionCheckRoundNumber roundCond) ||
                roundCond.Not || roundCond.RoundNumber < 1 || roundCond.RoundNumber > 10 || Empty(cond.IfTrue))
                return false;
            if (!ValidScheduledBranch(buff, cond.IfTrue, 0, false)) return false;
            entries.Add(new KeyValuePair<int, ActionList>(roundCond.RoundNumber, cond.IfTrue));
            return Empty(cond.IfFalse) || CollectRoundSchedule(buff, cond.IfFalse, entries, depth + 1);
        }

        private static bool ValidScheduledBranch(BlueprintBuff buff, ActionList list, int depth, bool inSave)
        {
            if (depth > 6 || Empty(list)) return false;
            bool any = false;
            foreach (var action in list.Actions)
            {
                switch (action)
                {
                    case null:
                    case ContextActionSpawnFx _:
                    case ContextActionRemoveSelf _:
                        continue;
                    case ContextActionDealDamage deal when deal.GetType() == typeof(ContextActionDealDamage):
                        if (deal.Value == null || !TickValue(buff, deal.Value.DiceCountValue) || !TickValue(buff, deal.Value.BonusValue) ||
                            deal.Half || (!inSave && deal.HalfIfSaved) || deal.ReadPreRolledFromSharedValue || deal.AddAdditionalDamage ||
                            deal.AddFavoredEnemyDamage || deal.UseWeaponDamageModifiers || deal.UseMinHPAfterDamage ||
                            deal.WriteResultToSharedValue || deal.WriteRawResultToSharedValue || deal.WriteCriticalToSharedValue ||
                            deal.Drain || deal.IsAoE || deal.DamageType == null) return false;
                        any = true;
                        continue;
                    case ContextActionApplyBuff apply when inSave && !apply.ToCaster && apply.Buff != null &&
                                                           AbilityProfile.BuffControl(apply.Buff) != ControlStrength.None:
                        any = true;
                        continue;
                    case ContextActionSavingThrow save when save.GetType() == typeof(ContextActionSavingThrow):
                        if (!PlainSaveOrShared(save) || save.Actions?.Actions == null) return false;
                        bool saveBody = false;
                        foreach (var sub in save.Actions.Actions)
                        {
                            if (sub == null || sub is ContextActionSpawnFx) continue;
                            if (sub is ContextActionConditionalSaved saved)
                            {
                                bool fOk = Empty(saved.Failed) || ValidScheduledBranch(buff, saved.Failed, depth + 1, true);
                                bool sOk = Empty(saved.Succeed) || ValidScheduledBranch(buff, saved.Succeed, depth + 1, true);
                                if (!fOk || !sOk) return false;
                                if (!Empty(saved.Failed) || !Empty(saved.Succeed)) saveBody = true;
                            }
                            else if (sub is ContextActionDealDamage innerDeal && innerDeal.GetType() == typeof(ContextActionDealDamage))
                            {
                                if (innerDeal.Value == null || !TickValue(buff, innerDeal.Value.DiceCountValue) || !TickValue(buff, innerDeal.Value.BonusValue) ||
                                    innerDeal.Half || innerDeal.ReadPreRolledFromSharedValue || innerDeal.AddAdditionalDamage ||
                                    innerDeal.AddFavoredEnemyDamage || innerDeal.UseWeaponDamageModifiers || innerDeal.UseMinHPAfterDamage ||
                                    innerDeal.WriteResultToSharedValue || innerDeal.WriteRawResultToSharedValue || innerDeal.WriteCriticalToSharedValue ||
                                    innerDeal.Drain || innerDeal.IsAoE || innerDeal.DamageType == null) return false;
                                saveBody = true;
                            }
                            else return false;
                        }
                        if (!saveBody) return false;
                        any = true;
                        continue;
                    default:
                        return false;
                }
            }
            return any;
        }

        /// <summary>
        /// Phantasmal Putrefaction's round: a save whose pass removes the buff (ContextActionRemoveSelf) and whose failure, while
        /// the bearer has no control yet (Conditional HasBuff, empty if true), rolls a second save whose failure applies it.
        /// </summary>
        private static bool RoundControl(ActionList round, CarrierPlan plan)
        {
            var actions = round?.Actions;
            if (actions?.Length != 1 || !(actions[0] is ContextActionSavingThrow first) || first.GetType() != typeof(ContextActionSavingThrow) ||
                !PlainSave(first) || !(first.Actions.Actions[0] is ContextActionConditionalSaved firstBranch) ||
                !RemovesSelfOnly(firstBranch.Succeed) || firstBranch.Failed?.Actions?.Length != 1 ||
                !(firstBranch.Failed.Actions[0] is Conditional guard) || guard.GetType() != typeof(Conditional) ||
                guard.ConditionsChecker?.Conditions?.Length != 1 || !(guard.ConditionsChecker.Conditions[0] is ContextConditionHasBuff has) ||
                has.Not || has.Buff == null || !Empty(guard.IfTrue) || guard.IfFalse?.Actions?.Length != 1 ||
                !(guard.IfFalse.Actions[0] is ContextActionSavingThrow second) || second.GetType() != typeof(ContextActionSavingThrow) ||
                !PlainSave(second) || !(second.Actions.Actions[0] is ContextActionConditionalSaved secondBranch) ||
                !Empty(secondBranch.Succeed) || secondBranch.Failed?.Actions?.Length != 1 ||
                !(secondBranch.Failed.Actions[0] is ContextActionApplyBuff apply) || apply.Buff != has.Buff || apply.ToCaster)
                return false;
            plan.ControlFirstSave = first;
            plan.ControlSecondSave = second;
            plan.Control = apply.Buff;
            return true;
        }

        private static bool PlainSave(ContextActionSavingThrow save) =>
            !save.FromBuff && save.Type != SavingThrowType.Unknown && (!save.HasCustomDC || save.CustomDC?.ValueType == ContextValueType.Simple) &&
            PeriodicSaveIncreases != null && !(PeriodicSaveIncreases.GetValue(save) is Array increases && increases.Length > 0) &&
            save.Actions?.Actions?.Length == 1 && save.Actions.Actions[0] is ContextActionConditionalSaved;

        private static bool PlainSaveOrShared(ContextActionSavingThrow save) =>
            !save.FromBuff && save.Type != SavingThrowType.Unknown &&
            (!save.HasCustomDC || save.CustomDC?.ValueType == ContextValueType.Simple || save.CustomDC?.ValueType == ContextValueType.Shared) &&
            PeriodicSaveIncreases != null && !(PeriodicSaveIncreases.GetValue(save) is Array increases && increases.Length > 0) &&
            save.Actions?.Actions != null && save.Actions.Actions.Length > 0;

        /// <summary>Serenity / Jolting Portent: Conditional(HasBuff cooldown) → apply 1-round cooldown, deal damage. Returns damage list.</summary>
        private static bool OnceARoundDamage(BlueprintBuff buff, ActionList action, out ActionList damage, out BlueprintBuff cooldownBuff, CarrierPlan plan)
        {
            damage = null;
            cooldownBuff = null;
            var actions = action?.Actions;
            if (actions?.Length != 1 || !(actions[0] is Conditional guard) || guard.GetType() != typeof(Conditional) ||
                guard.ConditionsChecker?.Conditions?.Length != 1 || !(guard.ConditionsChecker.Conditions[0] is ContextConditionHasBuff has) ||
                has.Buff == null) return false;
            GameAction[] inner;
            if (has.Not && Empty(guard.IfFalse)) inner = guard.IfTrue?.Actions;
            else if (!has.Not && Empty(guard.IfTrue)) inner = guard.IfFalse?.Actions;
            else return false;
            if (inner == null || inner.Length == 0) return false;
            if (!ContainsCooldownApply(inner, has.Buff, 0)) return false;
            cooldownBuff = has.Buff;
            damage = new ActionList { Actions = inner };
            return CarrierDamageList(buff, damage, 0, false, plan, cooldownBuff);
        }

        private static bool IsOneRoundCooldownApply(GameAction action, BlueprintBuff cooldownBuff) =>
            action is ContextActionApplyBuff apply && apply.Buff == cooldownBuff && !apply.ToCaster &&
            apply.DurationValue?.Rate == Kingmaker.UnitLogic.Mechanics.DurationRate.Rounds &&
            apply.DurationValue.DiceCountValue?.ValueType == ContextValueType.Simple && apply.DurationValue.DiceCountValue.Value == 0 &&
            apply.DurationValue.BonusValue?.ValueType == ContextValueType.Simple && apply.DurationValue.BonusValue.Value == 1;

        private static bool ContainsCooldownApply(GameAction[] actions, BlueprintBuff cooldownBuff, int depth)
        {
            if (actions == null || depth > 4) return false;
            foreach (var a in actions)
            {
                if (IsOneRoundCooldownApply(a, cooldownBuff)) return true;
                if (a is ContextActionSavingThrow save && ContainsCooldownApply(save.Actions?.Actions, cooldownBuff, depth + 1)) return true;
                if (a is ContextActionConditionalSaved saved &&
                    (ContainsCooldownApply(saved.Failed?.Actions, cooldownBuff, depth + 1) ||
                     ContainsCooldownApply(saved.Succeed?.Actions, cooldownBuff, depth + 1))) return true;
            }
            return false;
        }

        private static bool RemovalOnly(ActionList actions)
        {
            if (Empty(actions)) return false;
            foreach (var a in actions.Actions)
                if (!(a is ContextActionRemoveSelf) && !(a is ContextActionRemoveBuffSingleStack) && !(a is ContextActionRemoveBuff)) return false;
            return true;
        }

        private static bool HitDiceConditionHolds(ConditionsChecker checker, UnitEntityData recipient)
        {
            if (checker?.Conditions == null || checker.Conditions.Length == 0 || recipient == null) return false;
            int hdLevel = 0;
            try { hdLevel = recipient.Descriptor?.Progression?.CharacterLevel ?? 0; } catch { }
            bool and = checker.Operation == Operation.And;
            bool result = and;
            foreach (var c in checker.Conditions)
            {
                if (!(c is ContextConditionHitDice hd)) return false;
                bool pass = hdLevel <= hd.HitDice;
                if (hd.Not) pass = !pass;
                if (and && !pass) return false;
                if (!and && pass) return true;
            }
            return result;
        }

        private static int SharedCarrierValue(AbilityData ability, ref MechanicsContext sharedCtx, UnitEntityData recipient,
                                              AbilitySharedValue sharedType, int fallback)
        {
            if (ability?.Blueprint == null) return fallback;
            if (sharedCtx == null)
            {
                try { sharedCtx = CreateContext(ability, new TargetWrapper(recipient)); } catch { sharedCtx = null; }
            }
            if (sharedCtx == null) return fallback;
            AbilityProfile.SharedValueRange(ability, sharedCtx, sharedType, out _, out int avg, out _);
            return avg > 0 ? avg : fallback;
        }

        /// <summary>The expected damage one carrier list does to <paramref name="recipient"/> (ability damage by its HP
        /// equivalent, Hit Dice branches, HalfIfSaved, and Shared values), and the chance the buff is still on after it.</summary>
        internal static PeriodicTick CarrierListHarm(Kingmaker.UnitLogic.Abilities.AbilityData ability, BlueprintBuff buff,
            Kingmaker.EntitySystem.Entities.UnitEntityData recipient, ActionList list)
        {
            int baseDC = ParamsOf(ability)?.DC ?? 10;
            bool maximize = false, empower = false;
            try
            {
                maximize = ability.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Maximize);
                empower = ability.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Empower);
            }
            catch { }
            MechanicsContext sharedCtx = null;

            float SaveFailFor(ContextActionSavingThrow save)
            {
                int dc = baseDC;
                if (save.HasCustomDC && save.CustomDC != null)
                {
                    if (save.CustomDC.ValueType == ContextValueType.Simple) dc = save.CustomDC.Value;
                    else if (save.CustomDC.ValueType == ContextValueType.Shared)
                        dc = SharedCarrierValue(ability, ref sharedCtx, recipient, save.CustomDC.ValueShared, baseDC);
                }
                return Math.Max(0f, Math.Min(1f, SaveFailChance(ability, save.Type, recipient, dc - baseDC)));
            }

            float DealHarm(ContextActionDealDamage deal, float? activeSaveFail)
            {
                int diceCount = FusedDiceCount(ability, PeriodicRank(ability, buff, recipient, deal.Value.DiceCountValue));
                int bonus = deal.Value.BonusValue?.ValueType == ContextValueType.Shared
                    ? Math.Max(0, SharedCarrierValue(ability, ref sharedCtx, recipient, deal.Value.BonusValue.ValueShared, 0))
                    : PeriodicRank(ability, buff, recipient, deal.Value.BonusValue);
                float mean = ValueModel.PeriodicDiceMean(diceCount, deal.Value.DiceType.Sides(), bonus, maximize, empower);
                if (deal.HalfIfSaved && activeSaveFail.HasValue) mean *= DebuffCarrierRules.HalfOnSaveMultiplier(activeSaveFail.Value);
                var kind = KindOf(deal);
                return kind == DealKind.HitPoints ? AfterTargetReduction(recipient, deal, mean, ability)
                                                  : DrainEquivalent(deal, kind, mean, recipient);
            }

            PeriodicTick Eval(ActionList actions, float? activeSaveFail, int depth)
            {
                var tick = new PeriodicTick();
                if (depth > 8 || actions?.Actions == null) return tick;
                foreach (var action in actions.Actions)
                {
                    if (action == null) continue;
                    if (action is ContextActionRemoveSelf || action is ContextActionRemoveBuff own && EndsItself(own, buff))
                    {
                        tick.Survives = 0f;
                    }
                    else if (action is ContextActionKill)
                    {
                        float killHp = recipient != null ? Math.Max(1f, recipient.HPLeft) : 0f;
                        if (killHp > tick.Harm.HitPoints) tick.Harm.HitPoints = killHp;
                    }
                    else if (action is Conditional cond && IsHitDiceChecker(cond.ConditionsChecker))
                    {
                        var branch = HitDiceConditionHolds(cond.ConditionsChecker, recipient) ? cond.IfTrue : cond.IfFalse;
                        var sub = Eval(branch, activeSaveFail, depth + 1);
                        tick.Harm.Add(sub.Harm, 1f);
                        tick.Survives *= sub.Survives;
                    }
                    else if (action is ContextActionDealDamage deal)
                    {
                        tick.Harm.HitPoints += DealHarm(deal, activeSaveFail);
                    }
                    else if (action is ContextActionSavingThrow save && save.Actions?.Actions != null)
                    {
                        float f = SaveFailFor(save);
                        foreach (var subAction in save.Actions.Actions)
                        {
                            if (subAction is ContextActionConditionalSaved branch)
                            {
                                var no = Eval(branch.Failed, null, depth + 1);
                                var yes = Eval(branch.Succeed, null, depth + 1);
                                tick.Harm.Add(no.Harm, f);
                                tick.Harm.Add(yes.Harm, 1f - f);
                                tick.Survives *= f * no.Survives + (1f - f) * yes.Survives;
                            }
                            else if (subAction is ContextActionDealDamage innerDeal)
                            {
                                tick.Harm.HitPoints += DealHarm(innerDeal, f);
                            }
                            else if (subAction is ContextActionRemoveSelf)
                            {
                                tick.Survives = 0f;
                            }
                        }
                    }
                }
                return tick;
            }

            // Preserve ReadPeriodicTick for pure linear damage lists while supporting HitDice / HalfIfSaved / Shared / Kill.
            if (IsPureLinearCarrier(list))
                return ReadPeriodicTick(list, SaveFailFor,
                    deal => new Affliction { HitPoints = DealHarm(deal, null) },
                    apply => new Affliction());
            return Eval(list, null, 0);
        }

        private static bool IsPureLinearCarrier(ActionList list)
        {
            if (list?.Actions == null) return true;
            foreach (var a in list.Actions)
            {
                if (a is Conditional || a is ContextActionKill || a is ContextActionRemoveBuff) return false;
                if (a is ContextActionDealDamage d && (d.HalfIfSaved || d.Value?.BonusValue?.ValueType == ContextValueType.Shared)) return false;
                if (a is ContextActionSavingThrow s)
                {
                    if (s.HasCustomDC && s.CustomDC?.ValueType == ContextValueType.Shared) return false;
                    var subs = s.Actions?.Actions;
                    if (subs == null || subs.Length != 1 || !(subs[0] is ContextActionConditionalSaved br)) return false;
                    if (!IsPureLinearCarrier(br.Failed) || !IsPureLinearCarrier(br.Succeed)) return false;
                }
            }
            return true;
        }

        /// <summary>The temporary hit points a Benefit carrier gives: its dice's mean plus its bonus (per caster level when scaled).</summary>
        internal static float CarrierTempHp(Kingmaker.UnitLogic.Abilities.AbilityData ability, CarrierPlan plan)
        {
            var thp = plan?.TempHp;
            if (thp == null) return 0f;
            float dice = thp.Dice.Rolls * (thp.Dice.Dice.Sides() + 1) / 2f;
            float bonus = thp.Bonus?.ValueType == ContextValueType.Simple ? thp.Bonus.Value : 0f;
            if (thp.ScaleBonusByCasterLevel) bonus *= Math.Max(1, ParamsOf(ability)?.CasterLevel ?? 1);
            return Math.Max(0f, dice + bonus);
        }
    }
}
