// ★ v1.0.4 (author request): what the hits of a quiver, a critical feat or a style strike carry besides damage - a hold, a curse, a
// push, a mark for the party - read from the native actions and valued for the hits the attack is expected to land. An effect that
// is there or not (a stun, a mark) counts once for all of them; damage counts each time.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.Enums;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The effects of an attack's hits: damage beyond the weapon's own, and control in points.</summary>
        private struct RiderWorth
        {
            public float Damage, Control;
        }

        private sealed class RiderRead
        {
            public TacticalContext Ctx;
            public UnitEntityData Target;
            public WeaponAttackEstimate Estimate;
            public float Horizon;
            public RiderWorth Worth;
            public int Work;
        }

        /// <summary>What the triggers of <paramref name="effect"/> are worth in the attack <paramref name="est"/> quotes.</summary>
        private static RiderWorth WeaponRiderWorth(TacticalContext ctx, WeaponEffect effect, UnitEntityData target,
                                                   WeaponAttackEstimate est, bool full)
        {
            var read = new RiderRead { Ctx = ctx, Target = target, Estimate = est, Horizon = Math.Min(3f, Math.Max(1f, ctx.ExpectedRounds)) };
            foreach (var trigger in effect.Triggers)
            {
                float fires = CombatMath.TriggerFires(est, effect, trigger, full);
                if (!(fires > 0f)) continue;
                try
                {
                    var source = CombatMath.EffectContext(trigger.Source, ctx.Unit, target);
                    WalkRider(read, trigger.Actions, source, 1f, fires, 0f, 0);
                }
                catch (Exception ex)
                {
                    string name = effect.Source.name;
                    AbilityDiscovery.ReportOnce($"rider|{effect.Source.AssetGuid}|{ex.GetType().Name}|{CombatMemory.Fight}",
                        () => $"[Weapon] {name}: its hit effect was not read ({ex.GetType().Name} at {ThrownAt(ex)})");
                }
            }
            return read.Worth;
        }

        /// <summary>
        /// The actions of one trigger. <paramref name="chance"/> is what each firing reaches this branch with,
        /// <paramref name="fires"/> how often the trigger fires; <paramref name="failed"/> the chance the save around it failed.
        /// </summary>
        private static void WalkRider(RiderRead r, ActionList list, MechanicsContext source, float chance, float fires, float failed, int depth)
        {
            if (list?.Actions == null || !(chance > 0f) || !(fires > 0f) || depth > 8) return;
            var unit = r.Ctx.Unit;
            var target = r.Target;
            foreach (var action in list.Actions)
            {
                if (action == null || ++r.Work > 128) continue;
                switch (action)
                {
                    case Conditional c:
                        WalkRiderBranches(r, c, source, chance, fires, failed, depth);
                        break;
                    case ContextActionSavingThrow save:
                    {
                        int? dc = save.HasCustomDC ? save.CustomDC?.Calculate(source) : (int?)null;
                        float fail = CombatMath.SaveFailChance(source, save.Type, target, dc);
                        WalkRider(r, save.Actions, source, chance, fires, fail, depth + 1);
                        break;
                    }
                    case ContextActionConditionalSaved saved:
                        WalkRider(r, saved.Failed, source, chance * failed, fires, failed, depth + 1);
                        WalkRider(r, saved.Succeed, source, chance * (1f - failed), fires, failed, depth + 1);
                        break;
                    case ContextActionRandomize random:
                        foreach (var branch in AbilityProfile.RandomBranchesOf(random))
                            WalkRider(r, branch.Key, source, chance * branch.Value, fires, failed, depth + 1);
                        break;
                    case ContextActionApplyBuff apply when !apply.ToCaster && apply.Buff != null:
                        RiderBuff(r, apply, source, chance, fires, depth);
                        break;
                    case ContextActionDealWeaponDamage _:
                        r.Worth.Damage += chance * fires * r.Estimate.FirstPerHit;
                        break;
                    case ContextActionDealDamage damage when !damage.ReadPreRolledFromSharedValue:
                        r.Worth.Damage += chance * fires * RiderDamage(damage, source, target);
                        break;
                    case ContextActionKill _:
                        r.Worth.Damage += Math.Max(0, target.HPLeft) * WeaponEffectRules.Once(chance, fires);
                        break;
                    case ContextActionCombatManeuver maneuver:
                    {
                        float strength = ManeuverStrength(unit, target, null, maneuver.Type, out _);
                        if (!(strength > 0f)) break;
                        CombatMath.ManeuverOdds(unit, target, null, new AbilityProfile.ManeuverEffect { Type = maneuver.Type, Action = maneuver },
                                                out float odds, out _);
                        r.Worth.Control += CombatMath.ControlWorth(target) * strength * WeaponEffectRules.Once(chance * odds, fires);
                        break;
                    }
                    case ContextActionKnockdownTarget _ when target.CanBeKnockedOff():
                        r.Worth.Control += CombatMath.ControlWorth(target) * 0.4f * WeaponEffectRules.Once(chance, fires);
                        break;
                    case ContextActionCastSpell cast when !cast.CastByTarget:
                        RiderCast(r, cast.Spell, source, chance, fires, depth);
                        break;
                }
            }
        }

        private static float RiderDamage(ContextActionDealDamage damage, MechanicsContext source, UnitEntityData target)
        {
            float amount = CombatMath.EvaluateDice(damage.Value, source, 0);
            if (damage.Half) amount *= 0.5f;
            switch (CombatMath.KindOf(damage))
            {
                case CombatMath.DealKind.HitPoints: return Math.Max(0f, CombatMath.AfterTargetReduction(target, damage, amount, null));
                case CombatMath.DealKind.AbilityDamage:
                {
                    var loss = new CombatMath.Affliction();
                    loss.AddPoints(damage.AbilityType, amount);
                    return CombatMath.AfflictionHp(loss, target);
                }
                case CombatMath.DealKind.EnergyDrain:
                    return CombatMath.AfflictionHp(new CombatMath.Affliction { NegativeLevels = amount }, target);
                default: return 0f;
            }
        }

        /// <summary>
        /// A branch on a mark the effect itself puts on ("only once an enemy", "the second hit sets it off"): the first firing takes
        /// the branch without the mark, the later ones the other. Any other condition as it stands now; an unread one: neither.
        /// </summary>
        private static void WalkRiderBranches(RiderRead r, Conditional c, MechanicsContext source, float chance, float fires, float failed, int depth)
        {
            var conditions = c.ConditionsChecker?.Conditions;
            if (conditions?.Length == 1 && MarkOf(conditions[0], out var mark, out bool onCaster, out bool negated))
            {
                var without = negated ? c.IfTrue : c.IfFalse;
                var with = negated ? c.IfFalse : c.IfTrue;
                bool has = mark != null && (onCaster ? r.Ctx.Unit : r.Target).Descriptor.HasFact(mark);
                if (has) { WalkRider(r, with, source, chance, fires, failed, depth + 1); return; }
                if (AppliesMark(without, mark, 0))
                {
                    float first = WeaponEffectRules.Once(chance, fires);
                    WalkRider(r, without, source, 1f, first, failed, depth + 1);
                    WalkRider(r, with, source, chance, Math.Max(0f, fires - 1f), failed, depth + 1);
                }
                else WalkRider(r, without, source, chance, fires, failed, depth + 1);
                return;
            }
            if (conditions != null && conditions.Length > 0)
            {
                if (!AbilityProfile.TryReadConditions(c.ConditionsChecker, source, r.Target, out bool yes)) return;
                WalkRider(r, yes ? c.IfTrue : c.IfFalse, source, chance, fires, failed, depth + 1);
                return;
            }
            WalkRider(r, c.IfTrue, source, chance, fires, failed, depth + 1);
        }

        private static bool MarkOf(Condition condition, out BlueprintUnitFact mark, out bool onCaster, out bool negated)
        {
            mark = null;
            onCaster = false;
            negated = condition != null && condition.Not;
            switch (condition)
            {
                case ContextConditionHasBuffFromCaster has: mark = has.Buff; break;
                case ContextConditionHasBuff has: mark = has.Buff; break;
                case ContextConditionHasFact has: mark = has.Fact; break;
                case ContextConditionCasterHasFact has: mark = has.Fact; onCaster = true; break;
            }
            return mark != null;
        }

        private static bool AppliesMark(ActionList list, BlueprintUnitFact mark, int depth)
        {
            if (list?.Actions == null || depth > 6) return false;
            foreach (var action in list.Actions)
                switch (action)
                {
                    case ContextActionApplyBuff apply when apply.Buff == mark: return true;
                    case Conditional c when AppliesMark(c.IfTrue, mark, depth + 1) || AppliesMark(c.IfFalse, mark, depth + 1): return true;
                    case ContextActionSavingThrow s when AppliesMark(s.Actions, mark, depth + 1): return true;
                    case ContextActionConditionalSaved s when AppliesMark(s.Failed, mark, depth + 1) || AppliesMark(s.Succeed, mark, depth + 1): return true;
                }
            return false;
        }

        /// <summary>A buff a hit puts on the enemy: its hold, its penalties and what it deals over the rounds that count.</summary>
        private static void RiderBuff(RiderRead r, ContextActionApplyBuff apply, MechanicsContext source, float chance, float fires, int depth)
        {
            var buff = apply.Buff;
            var target = r.Target;
            if (target.Buffs.HasFact(buff) || CombatMath.BuffImmune(target, buff, r.Ctx.Unit, SpellDescriptor.None)) return;
            float once = WeaponEffectRules.Once(chance, fires);
            var each = buff.GetComponent<BuffSaveEachRound>();
            if (each != null)
            {
                // The wound goes on until a save ends it: a tick each round it holds.
                float stays = CombatMath.SaveFailChance(source, each.SaveType, target, each.SaveDC), holds = once, sum = 0f;
                float tick = (each.ActionsOnFail?.Actions ?? Array.Empty<GameAction>()).OfType<ContextActionDealDamage>()
                    .Sum(d => RiderDamage(d, source, target));
                for (int i = 0; i < (int)Math.Ceiling(r.Horizon); i++) { holds *= stays; sum += holds * tick; }
                r.Worth.Damage += sum;
                return;
            }
            // What it does as it comes on (a carrier that deals its damage and goes).
            var actions = buff.GetComponent<AddFactContextActions>();
            var own = InfusionContext(r.Ctx.Unit, buff, target, source);
            if (actions?.Activated?.Actions?.Length > 0) WalkRider(r, actions.Activated, own, 1f, once, 0f, depth + 1);

            float rounds = apply.Permanent ? r.Horizon : apply.UseDurationSeconds ? apply.DurationSeconds / 6f : DurationRounds(apply.DurationValue, null, source);
            rounds = rounds > 0f ? Math.Min(r.Horizon, rounds) : 1f;
            var plan = CombatMath.PeriodicPlanOf(buff);
            bool periodic = plan != null && plan.Supported && plan.Round != null;
            if (periodic)
            {
                float tick = CombatMath.WoundPerRound(buff, target, source.Params?.CasterLevel ?? Level(r.Ctx.Unit), r.Ctx.Unit);
                r.Worth.Damage += once * tick * rounds;
            }
            float strength = RiderHold(r.Ctx, buff, target, own);
            r.Worth.Control += once * strength * CombatMath.ControlWorth(target) * rounds;
        }

        /// <summary>The share of an enemy's turns a buff takes: its conditions or a change of side, else its penalties.</summary>
        private static float RiderHold(TacticalContext ctx, BlueprintBuff buff, UnitEntityData target, MechanicsContext source)
        {
            if (CombatMath.IsDisabled(target)) return 0f;
            float share = Math.Max(0f, DebuffShareIn(ctx, source, target, new List<BlueprintBuff> { buff }, out _));
            var conditions = AbilityProfile.ConditionsOf(buff).ToArray();
            bool works = conditions.Length == 0 || conditions.Any(c => !target.State.HasConditionImmunity(c) && !target.State.HasCondition(c));
            if (!works) return share;
            var cc = Analysis.AbilityClassifier.AnalyzeCCTypeFromDescriptor(buff.GetComponent<SpellDescriptorComponent>()?.Descriptor.Value ?? SpellDescriptor.None);
            if (cc != Analysis.CCType.None && Analysis.AbilityClassifier.HasCCImmunity(target, cc)) return share;
            bool turns = buff.GetComponent<NeutralToFaction>() != null;   // a charmed enemy leaves the fight alone
            if (AbilityProfile.BuffControl(buff) == ControlStrength.None && !turns) return share;
            return Math.Max(share, turns ? 1f : AbilityProfile.ControlShareOf(buff));
        }

        /// <summary>
        /// A spell the hit sets off (a chain, a volley, a mark for the archers): its actions on the target itself, and the damage it
        /// deals to the other enemies around.
        /// </summary>
        private static void RiderCast(RiderRead r, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility spell, MechanicsContext source,
                                      float chance, float fires, int depth)
        {
            if (spell == null || depth > 6) return;
            var run = spell.GetComponent<AbilityEffectRunAction>();
            var around = spell.GetComponent<AbilityTargetsAround>();
            if (run?.Actions == null) return;
            var context = CombatMath.EffectContext(spell, r.Ctx.Unit, r.Target);
            if (around != null && around.Targets == TargetType.Ally)
            {
                // An order to the party (Marksman's Aid, the rain of arrows): the attack bonus its buff gives.
                float once = WeaponEffectRules.Once(chance, fires);
                foreach (var apply in run.Actions.Actions.OfType<ContextActionApplyBuff>())
                {
                    int bonus = 0;
                    foreach (var part in apply.Buff?.ComponentsArray ?? Array.Empty<BlueprintComponent>())
                        if (part is AttackBonusAgainstFactOwner attack) bonus = Math.Max(bonus, attack.AttackBonus + (attack.Bonus?.Calculate(context) ?? 0));
                    if (bonus > 0)
                        r.Worth.Damage += once * bonus * 0.05f * r.Horizon * r.Ctx.Allies.Where(a => a != null && !CombatMath.IsDisabled(a))
                            .Sum(a => ValueModel.PerRound(Level(a))) * 0.5f;
                }
                return;
            }
            float before = r.Worth.Damage;
            WalkRider(r, run.Actions, context, chance, fires, 0f, depth + 1);
            float dealt = r.Worth.Damage - before;
            if (!(dealt > 0f)) return;
            int others = 0;
            if (around != null)
                foreach (var enemy in r.Ctx.Enemies)
                    if (enemy != r.Target && (enemy.Position - r.Target.Position).sqrMagnitude <= around.AoERadius.Meters * around.AoERadius.Meters) others++;
            r.Worth.Damage += dealt * Math.Min(3, others);
        }
    }
}
