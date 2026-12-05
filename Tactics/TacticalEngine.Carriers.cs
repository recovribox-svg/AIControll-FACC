// ★ Fusion coverage C6 (docs/FUSION_COVERAGE_C6_C8.md): pricing the carrier buffs CombatMath.Carriers.cs reads, beyond damage
// (which joins the periodic damage pricing): the temporary hit points a spell gives its bearer (Enervation on an undead target),
// and a control a round tick puts on (Phantasmal Putrefaction's nausea). Both modes, ordinary and fused casts.
using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// The temporary hit points the cast gives <paramref name="recipient"/> through a Benefit carrier, on a failed and on a
        /// passed root save (a fused cast by its paths; an ordinary spell by its root branch, or on either outcome when the
        /// application is outside a save). Temporary hit points absorb damage first (CombatMath.HpBeforeDown), so they count as
        /// damage the recipient will not take. Nothing where the native guards or immunity exclude it, or it already has it.
        /// </summary>
        internal static void CarrierBenefit(AbilityData ability, AbilityProfile profile, UnitEntityData recipient, out float failed, out float passed)
        {
            failed = passed = 0f;
            if (profile == null || recipient == null) return;
            bool fused = profile.Fusion != null, rootSave = profile.Save != SavingThrowType.Unknown;
            foreach (var occurrence in profile.BuffApplications)
            {
                var plan = CombatMath.CarrierPlanOf(occurrence.Buff);
                if (plan.Kind != CombatMath.CarrierKind.Benefit || recipient.Buffs.HasFact(occurrence.Buff)) continue;
                if (occurrence.Applies(ability, recipient) == EffectApplies.No || CombatMath.BuffImmune(recipient, occurrence.Buff, ability)) continue;
                var path = fused ? profile.FusionBuffPath(occurrence.Action) : rootSave ? profile.OrdinaryRootPath(occurrence.Action) : AbilityProfile.FusionSavePath.Both;
                float amount = CombatMath.CarrierTempHp(ability, plan);
                if (path != AbilityProfile.FusionSavePath.Passed) failed += amount;
                if (path != AbilityProfile.FusionSavePath.Failed) passed += amount;
            }
        }

        /// <summary>The same, weighted by the recipient's chance to fail the root save.</summary>
        internal static float CarrierBenefitExpected(AbilityData ability, AbilityProfile profile, UnitEntityData recipient)
        {
            CarrierBenefit(ability, profile, recipient, out float failed, out float passed);
            if (failed <= 0f && passed <= 0f) return 0f;
            float fail = profile.Save != SavingThrowType.Unknown ? CombatMath.SaveFailChance(ability, profile.Save, recipient) : 1f;
            return fail * failed + (1f - fail) * passed;
        }

        private static bool ControlConditionBlocked(BlueprintBuff control, UnitEntityData recipient)
        {
            if (control == null || recipient?.Descriptor?.State == null) return true;
            if (control.GetComponent<ChangeFaction>() != null || control.GetComponent<SetFleeOrApproachLogic>() != null)
                return false;
            bool anyControl = false;
            foreach (var cond in AbilityProfile.ConditionsOf(control))
            {
                if (AbilityProfile.ControlShareOf(control) <= 0f) continue;
                anyControl = true;
                if (!recipient.Descriptor.State.HasConditionImmunity(cond)) return false;
            }
            return anyControl;
        }

        /// <summary>
        /// A round-tick control carrier (PeriodicControl, ActivatedControl like Glitterdust, or ScheduledRound like
        /// Resonating Word) on <paramref name="recipient"/>: the share of a round its control takes, and the rounds it is on
        /// within the horizon. False when it is no such carrier.
        /// </summary>
        internal static bool TickControl(AbilityData ability, BlueprintBuff buff, UnitEntityData recipient, float durationRounds,
                                         float horizonRounds, out float share, out float rounds)
        {
            share = rounds = 0f;
            var plan = CombatMath.CarrierPlanOf(buff);
            if (plan.Kind == CombatMath.CarrierKind.ActivatedControl)
            {
                if (plan.Control == null || recipient.Buffs.HasFact(plan.Control) ||
                    CombatMath.BuffImmune(recipient, plan.Control, ability) || ControlConditionBlocked(plan.Control, recipient))
                    return true;
                var ctrlStrength = AbilityProfile.BuffControl(plan.Control);
                share = ControlShare(ctrlStrength, false, false);
                if (share <= 0f) return true;
                float effDur = durationRounds;
                if (plan.ControlApply != null)
                {
                    float childDur = AbilityProfile.ExpectedRounds(plan.ControlApply);
                    if (childDur > 0f && childDur < effDur) effDur = childDur;
                }
                int dcBase = CombatMath.ParamsOf(ability)?.DC ?? 10;
                float initFail = CombatMath.SaveFailChance(ability, plan.ControlFirstSave.Type, recipient,
                    plan.ControlFirstSave.HasCustomDC ? plan.ControlFirstSave.CustomDC.Value - dcBase : 0);
                bool hasRepeat = plan.ControlRepeatSave != null;
                float repeatFail = hasRepeat
                    ? CombatMath.SaveFailChance(ability, plan.ControlRepeatSave.Type, recipient,
                        plan.ControlRepeatSave.HasCustomDC ? plan.ControlRepeatSave.CustomDC.Value - dcBase : 0)
                    : 1f;
                rounds = DebuffCarrierRules.ActivatedRepeatControlRounds(initFail, repeatFail, effDur, horizonRounds, hasRepeat);
                if (rounds <= 0f) share = 0f;
                return true;
            }

            if (plan.Kind == CombatMath.CarrierKind.ScheduledRound)
            {
                if (plan.RoundSchedule == null || plan.RoundSchedule.Count == 0) return true;
                double sInterval = buff.TickTime.TotalSeconds;
                int maxTick = sInterval > 0d && sInterval < double.MaxValue
                    ? ValueModel.PeriodicTicks(sInterval, sInterval, durationRounds * ValueModel.RealTimeRoundSeconds,
                        horizonRounds * ValueModel.RealTimeRoundSeconds)
                    : (int)Math.Max(1f, Math.Min(3f, Math.Floor(Math.Min(durationRounds, horizonRounds))));
                if (maxTick <= 0) return true;
                int dcBase = CombatMath.ParamsOf(ability)?.DC ?? 10;
                var trigRounds = new List<int>(plan.RoundSchedule.Count);
                var chances = new List<float>(plan.RoundSchedule.Count);
                var shares = new List<float>(plan.RoundSchedule.Count);
                var durs = new List<float>(plan.RoundSchedule.Count);

                void CollectScheduledControls(int roundNum, GameAction[] list, ContextActionSavingThrow activeSave, int depth)
                {
                    if (list == null || depth > 5) return;
                    for (int i = 0; i < list.Length; i++)
                    {
                        var a = list[i];
                        if (a is ContextActionSavingThrow sv)
                            CollectScheduledControls(roundNum, sv.Actions?.Actions, sv, depth + 1);
                        else if (a is ContextActionConditionalSaved br)
                            CollectScheduledControls(roundNum, br.Failed?.Actions, activeSave, depth + 1);
                        else if (activeSave != null && a is ContextActionApplyBuff ap && !ap.ToCaster && ap.Buff != null)
                        {
                            if (recipient.Buffs.HasFact(ap.Buff) || CombatMath.BuffImmune(recipient, ap.Buff, ability) ||
                                ControlConditionBlocked(ap.Buff, recipient))
                                continue;
                            var st = AbilityProfile.BuffControl(ap.Buff);
                            if (st == ControlStrength.None) continue;
                            float cShare = ControlShare(st, false, false);
                            float cFail = CombatMath.SaveFailChance(ability, activeSave.Type, recipient,
                                activeSave.HasCustomDC && activeSave.CustomDC?.ValueType == ContextValueType.Simple
                                    ? activeSave.CustomDC.Value - dcBase : 0);
                            float cDur = AbilityProfile.ExpectedRounds(ap);
                            if (!(cDur > 0f)) cDur = 1f;
                            trigRounds.Add(roundNum);
                            chances.Add(cFail);
                            shares.Add(cShare);
                            durs.Add(cDur);
                        }
                    }
                }

                for (int i = 0; i < plan.RoundSchedule.Count; i++)
                {
                    var entry = plan.RoundSchedule[i];
                    if (entry.Key < 1 || entry.Key > maxTick) continue;
                    CollectScheduledControls(entry.Key, entry.Value?.Actions, null, 0);
                }
                if (trigRounds.Count == 0) return true;
                float totalControlRounds = DebuffCarrierRules.ScheduledControlRounds(trigRounds, chances, shares, durs, maxTick);
                if (totalControlRounds <= 0f) return true;
                rounds = Math.Max(1f, Math.Min(durationRounds, horizonRounds));
                share = totalControlRounds / rounds;
                return true;
            }

            if (plan.Kind != CombatMath.CarrierKind.PeriodicControl || plan.Control == null) return false;
            if (recipient.Buffs.HasFact(plan.Control) || CombatMath.BuffImmune(recipient, plan.Control, ability)) return true;
            var strength = AbilityProfile.BuffControl(plan.Control);
            share = ControlShare(strength, false, false);
            double interval = buff.TickTime.TotalSeconds;
            if (!(interval > 0d) || interval >= double.MaxValue) { share = 0f; return true; }
            int ticks = ValueModel.PeriodicTicks(interval, interval, durationRounds * ValueModel.RealTimeRoundSeconds,
                                                 horizonRounds * ValueModel.RealTimeRoundSeconds);
            int baseDC = CombatMath.ParamsOf(ability)?.DC ?? 10;
            float first = CombatMath.SaveFailChance(ability, plan.ControlFirstSave.Type, recipient,
                plan.ControlFirstSave.HasCustomDC ? plan.ControlFirstSave.CustomDC.Value - baseDC : 0);
            float second = CombatMath.SaveFailChance(ability, plan.ControlSecondSave.Type, recipient,
                plan.ControlSecondSave.HasCustomDC ? plan.ControlSecondSave.CustomDC.Value - baseDC : 0);
            rounds = ValueModel.TickControlRounds(first, second, ticks);
            return true;
        }

        internal static float AntiHealValue(TacticalContext ctx, AbilityData ability, BlueprintBuff buff, UnitEntityData enemy, float rounds)
        {
            if (ctx?.Enemies == null || buff == null || enemy == null || rounds <= 0f) return 0f;
            var plan = CombatMath.CarrierPlanOf(buff);
            if (plan.Kind != CombatMath.CarrierKind.AntiHeal || plan.AntiHealSr == null) return 0f;
            float healPot = EnemyThreat.BestEnemySpellHeal(ctx.Enemies, out int healerCl);
            if (!(healPot > 0f)) return 0f;
            int sr = 0;
            try { sr = CombatMath.PeriodicRank(ability, buff, enemy, plan.AntiHealSr.Value); } catch { sr = 0; }
            if (sr <= 0) sr = 12 + Math.Max(1, CombatMath.ParamsOf(ability)?.CasterLevel ?? 1);
            float block = DebuffCarrierRules.SpellResistanceBlockChance(sr, healerCl);
            return DebuffCarrierRules.AntiHealDebuffValue(healPot, block, rounds);
        }

        internal static bool TryFavoredEnemyMarkWorth(TacticalContext ctx, AbilityData ability, List<BlueprintBuff> buffs,
                                                      UnitEntityData enemy, float rounds, out float markValue)
        {
            markValue = 0f;
            if (ctx?.Unit == null || ability?.Blueprint == null ||
                ability.Blueprint.Type != Kingmaker.UnitLogic.Abilities.Blueprints.AbilityType.Spell ||
                buffs == null || buffs.Count == 0 || enemy?.Descriptor == null)
                return false;
            for (int i = 0; i < buffs.Count; i++)
            {
                var comps = buffs[i]?.ComponentsArray;
                if (comps == null) continue;
                for (int c = 0; c < comps.Length; c++)
                    if (comps[c] != null) return false;
            }

            var favored = ctx.Unit.Get<UnitPartFavoredEnemy>();
            int withBuffBonus = 0, currentBonus = 0;
            if (favored?.Entries != null)
            {
                for (int i = 0; i < favored.Entries.Count; i++)
                {
                    var entry = favored.Entries[i];
                    var checkedFacts = entry?.CheckedFeatures;
                    if (checkedFacts == null || entry.Bonus <= 0) continue;
                    for (int f = 0; f < checkedFacts.Length; f++)
                    {
                        var fact = checkedFacts[f];
                        if (fact == null) continue;
                        for (int b = 0; b < buffs.Count; b++)
                            if (fact == buffs[b] && entry.Bonus > withBuffBonus)
                                withBuffBonus = entry.Bonus;
                        if (entry.Bonus > currentBonus && enemy.Descriptor.HasFact(fact))
                            currentBonus = entry.Bonus;
                    }
                }
            }
            if (withBuffBonus > 0)
            {
                int marginal = DebuffCarrierRules.FavoredEnemyMarginalBonus(withBuffBonus, currentBonus);
                if (marginal <= 0) return true;
                float gain = CombatMath.AttackMarkGain(ctx.Unit, enemy, ctx.CanFullAttack, marginal, marginal, false, null);
                float r = SlotOf(ability) == ActionSlot.Standard ? rounds - 1f : rounds;
                markValue = gain * Math.Max(0f, r);
                return true;
            }

            if (!CasterMarkOf(ctx.Unit, buffs[0]).Any)
                return true; // Fail closed for empty-buff favored-enemy spells/wands on non-Rangers.
            return false;
        }

        private static bool BuffProhibitsEnemyMagic(BlueprintBuff buff, out bool feeblemindLike)
        {
            feeblemindLike = false;
            if (buff?.ComponentsArray == null) return false;
            bool forbids = buff.GetComponent<ForbidSpellCasting>() != null;
            for (int i = 0; i < buff.ComponentsArray.Length; i++)
            {
                if (buff.ComponentsArray[i] is AddStatBonusAbilityValue sv &&
                    sv.Value?.ValueType == ContextValueType.Simple && sv.Value.Value < -10 &&
                    (sv.Stat == StatType.Intelligence || sv.Stat == StatType.Charisma))
                    feeblemindLike = true;
            }
            return forbids || feeblemindLike;
        }

        internal static float RandomizedEnemyValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                  UnitEntityData enemy, float defaultRounds, float horizonRounds,
                                                  float savedChance, float deliveredChance)
        {
            if (profile == null || enemy == null || profile.RandomizedOutcomes.Count == 0) return 0f;
            float total = 0f;
            float enemyWorth = CombatMath.ControlWorth(enemy);
            for (int g = 0; g < profile.RandomizedOutcomes.Count; g++)
            {
                var group = profile.RandomizedOutcomes[g];
                if (profile.AppliesTo(group.Action, ability, enemy) == EffectApplies.No) continue;
                int count = group.Branches.Count;
                if (count == 0) continue;
                var weights = new int[count];
                var vals = new float[count];
                for (int b = 0; b < count; b++)
                {
                    var br = group.Branches[b];
                    weights[b] = br.Weight;
                    float branchRounds = br.Rounds > 0f ? Math.Min(br.Rounds, horizonRounds) : Math.Min(defaultRounds, horizonRounds);
                    float branchVal = 0f;
                    for (int k = 0; k < br.Buffs.Count; k++)
                    {
                        var buff = br.Buffs[k];
                        if (buff == null || enemy.Buffs.HasFact(buff) || CombatMath.BuffImmune(enemy, buff, ability)) continue;
                        if (TickControl(ability, buff, enemy, br.Rounds > 0f ? br.Rounds : defaultRounds, horizonRounds, out float ts, out float tr))
                        {
                            branchVal += enemyWorth * ts * tr;
                            continue;
                        }
                        var st = AbilityProfile.BuffControl(buff);
                        if (st != ControlStrength.None)
                        {
                            if (!ControlConditionBlocked(buff, enemy))
                                branchVal += enemyWorth * ControlShare(st, false, false) * branchRounds;
                            continue;
                        }
                        if (AbilityProfile.BuffHasAttackNearestOnly(buff))
                        {
                            if (enemy.Descriptor?.State?.HasConditionImmunity(UnitCondition.AttackNearest) != true)
                                branchVal += ValueModel.RedirectedAttackWorth(1f, EnemyThreat.WeaponThreatOnParty(enemy, out _), CanRedirectToEnemy(ctx.Unit, enemy));
                            continue;
                        }
                        if (BuffProhibitsEnemyMagic(buff, out bool feeblemind))
                        {
                            if (EnemyThreat.HasOffensiveSpell(enemy))
                                branchVal += enemyWorth * (feeblemind ? 0.9f : 0.4f) * branchRounds;
                            else if (feeblemind)
                                branchVal += enemyWorth * 0.15f * branchRounds;
                        }
                    }
                    vals[b] = branchVal;
                }
                float groupChance = group.UnderSave ? savedChance : deliveredChance;
                total += groupChance * DebuffCarrierRules.RandomizedExpectedValue(weights, vals);
            }
            return total;
        }

        internal static float RandomizedAllyCost(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                UnitEntityData ally, float defaultRounds, float horizonRounds)
        {
            if (profile == null || ally == null || profile.RandomizedOutcomes.Count == 0) return 0f;
            float total = 0f;
            float allyPerRound = ValueModel.PerRound(Level(ally));
            bool allyCaster = OffenceOf(ctx, ally).Caster;
            for (int g = 0; g < profile.RandomizedOutcomes.Count; g++)
            {
                var group = profile.RandomizedOutcomes[g];
                if (profile.AppliesTo(group.Action, ability, ally) == EffectApplies.No) continue;
                int count = group.Branches.Count;
                if (count == 0) continue;
                var weights = new int[count];
                var vals = new float[count];
                for (int b = 0; b < count; b++)
                {
                    var br = group.Branches[b];
                    weights[b] = br.Weight;
                    float branchRounds = br.Rounds > 0f ? Math.Min(br.Rounds, horizonRounds) : Math.Min(defaultRounds, horizonRounds);
                    float branchCost = 0f;
                    for (int k = 0; k < br.Buffs.Count; k++)
                    {
                        var buff = br.Buffs[k];
                        if (buff == null || ally.Buffs.HasFact(buff) || CombatMath.BuffImmune(ally, buff, ability)) continue;
                        if (TickControl(ability, buff, ally, br.Rounds > 0f ? br.Rounds : defaultRounds, horizonRounds, out float ts, out float tr))
                        {
                            branchCost += allyPerRound * ts * tr;
                            continue;
                        }
                        var st = AbilityProfile.BuffControl(buff);
                        if (st != ControlStrength.None)
                        {
                            if (!ControlConditionBlocked(buff, ally))
                                branchCost += allyPerRound * ControlShare(st, false, false) * branchRounds;
                            continue;
                        }
                        if (AbilityProfile.BuffHasAttackNearestOnly(buff))
                        {
                            if (ally.Descriptor?.State?.HasConditionImmunity(UnitCondition.AttackNearest) != true)
                                branchCost += allyPerRound * 0.5f * branchRounds;
                            continue;
                        }
                        if (BuffProhibitsEnemyMagic(buff, out bool feeblemind))
                        {
                            float share = feeblemind ? (allyCaster ? 0.9f : 0.2f) : (allyCaster ? 0.5f : 0.05f);
                            branchCost += allyPerRound * share * branchRounds;
                        }
                    }
                    vals[b] = branchCost;
                }
                float groupCost = DebuffCarrierRules.RandomizedExpectedValue(weights, vals);
                if (groupCost > 0f)
                {
                    float p = group.UnderSave
                        ? CombatMath.EffectChance(ctx.Unit, ally, ability, profile, damage: false)
                        : CombatMath.DeliveryChance(ctx.Unit, ally, ability, profile) * CombatMath.ShadowShare(ability, ally);
                    total += p * groupCost;
                }
            }
            return total;
        }
    }
}
