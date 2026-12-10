// ★ v0.9.0 M4.2 (Milestone 4): damage a weapon attack deals when it misses - an attacker's AddInitiatorAttackWithWeaponTrigger
// with OnMiss (AbstractWeaponTrigger returns on a hit when OnMiss is set). The stock shape is the mythic feat Destructive
// Shockwave (DestructiveShockwaveMythicFeat): a missed melee attack puts DestructiveShockwaveMythicBuff on the target, whose
// activation deals the feat's shared Damage value (the attacker's Strength bonus, ContextCalculateSharedValue) as
// bludgeoning/piercing/slashing damage and removes itself.
//
// Read for one shape only: the trigger runs on the target (not the initiator), with no roll or moment filter, and its actions
// are a ContextActionDealDamage, or an applied buff whose only effect is an activation that deals the damage (and may remove
// the buff). The damage is hit points (no ability damage or drain), a fixed or shared value; the shared value is the fact's
// own ContextCalculateSharedValue, as MechanicsContext.RecalculateSharedValues computes it, and a child context copies it.
// Per attack line: suitable weapon (the native filters, RiderSuitsWeapon) times the line's chance to be made and to miss,
// after the target's reduction (AfterTargetReduction). Kept apart from criticals and sneak attack (the miss has neither).
// Both modes: the party's weapon value (TacticalEngine.DamageValue) and the enemies' weapon threat (EnemyThreat).
using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        internal sealed class MissDamage
        {
            public AddInitiatorAttackWithWeaponTrigger Trigger;
            public Kingmaker.EntitySystem.EntityFact Fact;
            public ContextActionDealDamage Deal;
            /// <summary>Hit points one miss deals before the target's reduction.</summary>
            public float Amount;
        }

        private static readonly Dictionary<string, List<MissDamage>> s_MissSources = new Dictionary<string, List<MissDamage>>();

        private static readonly Dictionary<UnitEntityData, KeyValuePair<int, List<MissDamage>>> s_MissByUnit =
            new Dictionary<UnitEntityData, KeyValuePair<int, List<MissDamage>>>();

        internal static void ResetMissSources()
        {
            s_MissSources.Clear();
            s_MissByUnit.Clear();
        }

        /// <summary>The unit's on-miss sources, read once a frame (most attackers have none).</summary>
        private static List<MissDamage> MissSourcesThisFrame(UnitEntityData unit)
        {
            int frame = UnityEngine.Time.frameCount;
            if (s_MissByUnit.TryGetValue(unit, out var known) && known.Key == frame) return known.Value;
            List<MissDamage> list;
            try { list = MissSourcesOf(unit); }
            catch { list = s_NoMiss; }
            if (s_MissByUnit.Count > 256) s_MissByUnit.Clear();
            s_MissByUnit[unit] = new KeyValuePair<int, List<MissDamage>>(frame, list);
            return list;
        }

        private static readonly List<MissDamage> s_NoMiss = new List<MissDamage>(0);

        /// <summary>The trigger flags the per-line miss reader can apply: on a miss only, on the target, no roll or moment filter.</summary>
        public static bool SupportedMissTrigger(AddInitiatorAttackWithWeaponTrigger t) =>
            t != null && t.GetType() == typeof(AddInitiatorAttackWithWeaponTrigger) &&
            t.OnMiss && !t.OnlyHit && !t.ActionsOnInitiator && !t.TriggerBeforeAttack &&
            !t.OnlyOnFullAttack && !t.OnlyOnFirstAttack && !t.OnlyOnFirstHit && !t.OnlyNatural20 && !t.OnAttackOfOpportunity &&
            !t.CriticalHit && !t.NotCriticalHit && !t.OnlySneakAttack && !t.NotSneakAttack && !t.CheckPhysicalDamageForm &&
            !t.ReduceHPToZero && !t.DamageMoreTargetMaxHP && !t.CheckDistance && !t.DuelistWeapon && !t.NotExtraAttack &&
            !t.OnCharge && !t.IgnoreAutoHit;

        /// <summary>The damage action a miss runs: one ContextActionDealDamage, directly or as the activation of one applied buff.</summary>
        public static ContextActionDealDamage MissDealOf(AddInitiatorAttackWithWeaponTrigger t)
        {
            var actions = t?.Action?.Actions;
            if (actions == null || actions.Length != 1) return null;
            if (actions[0] is ContextActionDealDamage direct) return HitPointDeal(direct);
            if (!(actions[0] is ContextActionApplyBuff apply) || apply.ToCaster || apply.Buff == null) return null;
            return ActivationDeal(apply.Buff);
        }

        private static ContextActionDealDamage ActivationDeal(BlueprintBuff buff)
        {
            ContextActionDealDamage deal = null;
            foreach (var component in buff.ComponentsArray ?? new Kingmaker.Blueprints.BlueprintComponent[0])
            {
                if (component == null || component is Kingmaker.Blueprints.Classes.Spells.SpellDescriptorComponent) continue;
                if (!(component is AddFactContextActions fact) || deal != null) return null;
                if (fact.Deactivated?.Actions?.Length > 0 || fact.NewRound?.Actions?.Length > 0) return null;
                var activated = fact.Activated?.Actions;
                if (activated == null) return null;
                foreach (var action in activated)
                {
                    if (action is ContextActionRemoveSelf) continue;
                    if (!(action is ContextActionDealDamage d) || deal != null) return null;
                    deal = HitPointDeal(d);
                    if (deal == null) return null;
                }
            }
            return deal;
        }

        private static ContextActionDealDamage HitPointDeal(ContextActionDealDamage d) =>
            d != null && KindOf(d) == DealKind.HitPoints && !d.Half && !d.HalfIfSaved && d.Value != null ? d : null;

        /// <summary>One miss's hit points before reduction: fixed dice and bonus, a shared bonus from the fact's own calculation.</summary>
        internal static float MissAmount(ContextActionDealDamage deal, Kingmaker.EntitySystem.EntityFact fact)
        {
            var value = deal?.Value;
            if (value == null || value.DiceCountValue == null || value.BonusValue == null) return 0f;
            if (value.DiceCountValue.ValueType != ContextValueType.Simple) return 0f;
            float dice = value.DiceCountValue.Value * (value.DiceType.Sides() + 1) / 2f;
            float bonus;
            switch (value.BonusValue.ValueType)
            {
                case ContextValueType.Simple:
                    bonus = value.BonusValue.Value;
                    break;
                case ContextValueType.Shared:
                {
                    var context = fact?.MaybeContext;
                    var blueprint = fact?.Blueprint;
                    if (context == null || blueprint == null) return 0f;
                    ContextCalculateSharedValue source = null;
                    foreach (var c in blueprint.ComponentsArray ?? new Kingmaker.Blueprints.BlueprintComponent[0])
                        if (c is ContextCalculateSharedValue s && s.ValueType == value.BonusValue.ValueShared) source = s;
                    bonus = source != null ? (float)(EvaluateDice(source.Value, context, 0) * source.Modifier)
                                           : context[value.BonusValue.ValueShared];
                    break;
                }
                default:
                    return 0f;
            }
            return Math.Max(0f, dice + bonus);
        }

        private static List<MissDamage> MissSourcesOf(UnitEntityData unit)
        {
            string key = unit.UniqueId + "|" + unit.Facts.List.Count + "|" + (unit.Body?.PrimaryHand?.MaybeWeapon?.UniqueId ?? "-");
            if (s_MissSources.TryGetValue(key, out var known)) return known;
            var list = new List<MissDamage>();
            var facts = new List<Kingmaker.EntitySystem.EntityFact>(unit.Facts.List);
            foreach (var weapon in HandWeapons(unit))
                foreach (var enchantment in weapon.Enchantments) facts.Add(enchantment);
            foreach (var fact in facts)
            {
                var components = fact?.Blueprint?.ComponentsArray;
                if (components == null || !fact.Active) continue;
                foreach (var component in components)
                {
                    if (!(component is AddInitiatorAttackWithWeaponTrigger trigger) || !SupportedMissTrigger(trigger)) continue;
                    var deal = MissDealOf(trigger);
                    if (deal == null) continue;
                    float amount;
                    try { amount = MissAmount(deal, fact); }
                    catch { continue; }
                    if (amount > 0f) list.Add(new MissDamage { Trigger = trigger, Fact = fact, Deal = deal, Amount = amount });
                }
            }
            if (s_MissSources.Count > 256) s_MissSources.Clear();
            s_MissSources[key] = list;
            return list;
        }

        /// <summary>
        /// The hit points <paramref name="est"/>'s misses deal <paramref name="victim"/> through the attacker's on-miss triggers,
        /// line by line, after the victim's reduction. 0 without one (most attackers).
        /// </summary>
        internal static float OnMissHp(WeaponAttackEstimate est, UnitEntityData victim)
        {
            var attacker = est?.Attacker;
            if (attacker == null || victim == null) return 0f;
            var routine = est.RoutineIdentity as AttackRoutine;
            var misses = est.LineMisses;
            if (routine == null || misses == null || misses.Length == 0 || misses.Length != routine.Lines.Count) return 0f;
            var sources = MissSourcesThisFrame(attacker);
            if (sources.Count == 0) return 0f;
            var suits = s_LineSuits;
            float total = 0f;
            foreach (var source in sources)
            {
                if (source.Fact == null || !source.Fact.Active) continue;
                suits.Clear();
                foreach (var line in routine.Lines) suits.Add(RiderSuitsWeapon(source.Trigger, source.Fact, line.Weapon));
                float fired = OnHitRules.FiringMisses(suits, misses);
                if (fired > 0f) total += fired * AfterTargetReduction(victim, source.Deal, source.Amount);
            }
            suits.Clear();
            return total;
        }
    }
}
