// ★ Fusion coverage C1 (17 November 2026; docs/FUSION_MAIN_TARGET_DOT.md, docs/FUSION_COVERAGE_PROGRAMME.md): the damage
// over time a fused cast leaves on each save outcome; ordinary spells too (docs/PERIODIC_DAMAGE.md). Native contracts (supplied assembly):
// - a buff's round ticks run in a context whose root is the fused cast (MechanicsContext.SourceAbilityContext): the fused
//   spellbook's dice cap, the cast's DC and metamagic apply (ContextActionDealDamage.GetDamageInfo, Params);
// - a tick runs outside any saving-throw scope, so a save in it is its own roll (ContextActionSavingThrow), against the
//   context's DC (UseDCFromContextSavingThrow finds no scope);
// - the first tick comes one interval after the buff is attached (Buff.OnAttach: game time, or the turn's start in
//   turn-based combat); the buff ticks before it is removed at an equal end time.
// Metadata and scalar reads only: no buff, context or rule is created or run.
using System;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The rounds over which damage over time is counted: the fight's expected rounds, at most three (as for
        /// damage already attached to a unit, CombatMath.AttachedDamageOf).</summary>
        internal static float PeriodicHorizon(TacticalContext ctx) =>
            Math.Min(CombatMath.AfflictionRounds, Math.Max(1f, ctx?.ExpectedRounds ?? CombatMath.AfflictionRounds));

        /// <summary>
        /// The duration in rounds of one application of a fused cast on <paramref name="recipient"/>: its expected rounds
        /// (doubled by Extend where the game extends it), else the native duration read in the cast's context (memoised for
        /// the decision). False when it cannot be read.
        /// </summary>
        private static bool TryFusionApplicationRounds(AbilityData ability, AbilityProfile.BuffApplication occurrence,
            UnitEntityData recipient, ref MechanicsContext durationContext, out float duration)
        {
            var action = occurrence.Action;
            duration = occurrence.Rounds;
            if (duration > 0f)
            {
                if (occurrence.Extendable && ability.HasMetamagic(Metamagic.Extend)) duration *= 2f;
                return true;
            }
            if (action == null || action.SameDuration) return false;
            if (!CombatMath.TryFusionDuration(ability, action, recipient, out duration))
            {
                if (durationContext == null) durationContext = CombatMath.CreateContext(ability, new TargetWrapper(recipient));
                if (durationContext == null) return false;
                duration = action.Permanent ? 100f : action.UseDurationSeconds ? Math.Max(1f, action.DurationSeconds / 6f)
                                                                             : DurationRounds(action.DurationValue, ability, durationContext);
                CombatMath.StoreFusionDuration(ability, action, recipient, duration);
            }
            return duration > 0f;
        }

        /// <summary>
        /// Expected damage over time on <paramref name="recipient"/> from the cast's periodic damage carriers, on a failed
        /// and on a passed root save, counted over <paramref name="horizonRounds"/>. A carrier on the failed branch counts on
        /// a failure, one on the passed branch on a pass, one outside both on either; without a root save the cast has one
        /// outcome, carried as "failed". The recipient's resistance and immunity apply to each tick, and a save in a tick ends
        /// the later ticks with its chance. No credit for a carrier the recipient already has (no speculative refresh), and
        /// none where the native guards or immunity exclude it. False when a guard or a duration cannot be read; with
        /// <paramref name="assumeUnknown"/> (an ally's harm) an unreadable guard counts as applying instead.
        /// ★ Ordinary spells (not fused): only a carrier applied whatever the save (outside a saving-throw branch) is priced,
        /// on both outcomes - Acid Arrow's acid, Molten Orb's and Incendiary Runes' burning cast on their own.
        /// </summary>
        internal static bool TryPeriodicDamage(AbilityData ability, AbilityProfile profile, UnitEntityData recipient,
            float horizonRounds, bool assumeUnknown, out float failed, out float passed) =>
            TryPeriodicDamage(ability, profile, recipient, horizonRounds, assumeUnknown, out failed, out passed, out _, out _, out _);

        /// <summary>
        /// ★ Fusion coverage C6: the same, and for an ordinary spell the carriers behind a branch of its root save
        /// (<paramref name="savedFailed"/>, <paramref name="savedPassed"/>): Serenity's, Excruciating Deformation's and Acidic
        /// Spray's buffs on a failed save. They were left unpriced; the caller weights them by the save, not by the damage's.
        /// </summary>
        internal static bool TryPeriodicDamage(AbilityData ability, AbilityProfile profile, UnitEntityData recipient,
            float horizonRounds, bool assumeUnknown, out float failed, out float passed, out float savedFailed, out float savedPassed) =>
            TryPeriodicDamage(ability, profile, recipient, horizonRounds, assumeUnknown, out failed, out passed, out savedFailed, out savedPassed, out _);

        /// <summary>
        /// ★ Item reading S1b: the same, plus ordinary carriers behind a nested or action-level ContextActionSavingThrow
        /// (<paramref name="nestedOnly"/>, already multiplied by its save factor so callers do not re-apply a root save).
        /// </summary>
        internal static bool TryPeriodicDamage(AbilityData ability, AbilityProfile profile, UnitEntityData recipient,
            float horizonRounds, bool assumeUnknown, out float failed, out float passed, out float savedFailed, out float savedPassed,
            out float nestedOnly)
        {
            failed = passed = savedFailed = savedPassed = nestedOnly = 0f;
            if (profile == null || recipient == null || !HasPeriodicCarrier(profile)) return true;
            MechanicsContext durationContext = null;
            bool fused = profile.Fusion != null;
            bool rootSave = profile.Save != SavingThrowType.Unknown;
            foreach (var occurrence in profile.BuffApplications)
            {
                if (!occurrence.PeriodicDamageOnly &&
                    CombatMath.CarrierPlanOf(occurrence.Buff).Kind != CombatMath.CarrierKind.ScheduledRound) continue;
                bool onFailure, onPass, saved = false, hasNested = false, useActionSave = false, nestedBucket = false;
                if (fused)
                {
                    var path = profile.FusionBuffPath(occurrence.Action);
                    if (!rootSave && path != AbilityProfile.FusionSavePath.Both) continue;
                    onFailure = path != AbilityProfile.FusionSavePath.Passed;
                    onPass = rootSave && path != AbilityProfile.FusionSavePath.Failed;
                }
                else if (occurrence.UnderSave)
                {
                    if (profile.HasRootSave)
                    {
                        var branch = profile.OrdinaryRootPath(occurrence.Action);
                        hasNested = profile.TryNestedSave(occurrence.Action, out _, out var nestedPath) &&
                                    nestedPath != AbilityProfile.FusionSavePath.Both;
                        if (branch == AbilityProfile.FusionSavePath.Both && !hasNested) continue;
                        if (branch != AbilityProfile.FusionSavePath.Both)
                        {
                            onFailure = branch == AbilityProfile.FusionSavePath.Failed;
                            onPass = !onFailure;
                            saved = true;
                        }
                        else
                        {
                            onFailure = onPass = true;
                            nestedBucket = true;
                        }
                    }
                    else
                    {
                        useActionSave = profile.TryActionSave(occurrence.Action, out _, out var actionPath) &&
                                        actionPath != AbilityProfile.FusionSavePath.Both;
                        if (!useActionSave) continue;
                        onFailure = onPass = true;
                        nestedBucket = true;
                    }
                }
                else onFailure = onPass = true;
                var buff = occurrence.Buff;
                if (recipient.Buffs.HasFact(buff)) continue;
                var applies = occurrence.Applies(ability, recipient);
                if (applies == EffectApplies.No || CombatMath.BuffImmune(recipient, buff, ability)) continue;
                if (applies == EffectApplies.Unknown && !assumeUnknown) return false;
                if (!TryFusionApplicationRounds(ability, occurrence, recipient, ref durationContext, out float rounds))
                {
                    if (!assumeUnknown) return false;
                    rounds = horizonRounds;   // an ally's harm: the whole horizon when the duration is unread
                }
                float harm;
                try { harm = PeriodicCarrierDamage(ability, buff, recipient, rounds, horizonRounds); }
                catch { if (!assumeUnknown) return false; harm = float.PositiveInfinity; }
                if (float.IsNaN(harm) || float.IsInfinity(harm))
                { if (!assumeUnknown) return false; harm = float.PositiveInfinity; }
                if (!float.IsInfinity(harm))
                {
                    if (hasNested) harm *= CombatMath.NestedSaveFactor(ability, profile, occurrence.Action, recipient);
                    else if (useActionSave) harm *= CombatMath.ActionSaveFactor(ability, profile, occurrence.Action, recipient);
                }
                if (harm <= 0f) continue;
                if (nestedBucket)
                {
                    nestedOnly += harm;
                    continue;
                }
                if (saved)
                {
                    if (onFailure) savedFailed += harm;
                    if (onPass) savedPassed += harm;
                    continue;
                }
                if (onFailure) failed += harm;
                if (onPass) passed += harm;
            }
            if (!fused && profile.AreaBuffs.Count > 0)
            {
                for (int i = 0; i < profile.AreaBuffs.Count; i++)
                {
                    var areaBuff = profile.AreaBuffs[i];
                    if (!areaBuff.PeriodicDamageOnly) continue;
                    var buff = areaBuff.Buff;
                    if (recipient.Buffs.HasFact(buff)) continue;
                    var applies = areaBuff.Applies(ability, recipient);
                    if (applies == EffectApplies.No || CombatMath.BuffImmune(recipient, buff, ability)) continue;
                    if (applies == EffectApplies.Unknown && !assumeUnknown) return false;
                    float rounds = areaBuff.DurationRounds > 0f ? areaBuff.DurationRounds : horizonRounds;
                    // ★ v0.6.0 review6 (items2 playtest): a drifting area's buff acts only while its circle covers the
                    // bearer (MovingAreaRules). Seelah's Cloudkill scrolls were priced for the whole fight; each cloud moved
                    // off the enemies within two rounds and hit nothing.
                    if (areaBuff.MetersPerRound > 0f && CombatMemory.IsRealTime)
                    {
                        rounds = MovingAreaStay(ability, recipient, areaBuff, rounds);
                        if (!(rounds > 0f)) continue;
                    }
                    // ★ v0.6.70 review1: AbilityAreaEffectBuff ends as soon as the bearer steps clear (OnUnitExit).
                    // Without control/immobilization holding them in place, mobile enemies do not soak multi-round ticks.
                    // Friendly-fire safety (assumeUnknown = true) keeps the unreduced hazard estimate.
                    float roundWeight = 1f;
                    if (!assumeUnknown)
                    {
                        bool areaControls = profile.ControlStrength != ControlStrength.None || profile.Pit != null;
                        bool recipientHeld = CombatMath.IsDisabled(recipient) || HasMovementHold(recipient);
                        rounds = MovingAreaRules.AreaBuffMobileStay(rounds, recipientHeld, areaControls);
                        if (!(rounds > 0f)) continue;
                        roundWeight = MovingAreaRules.MobileAreaBuffTickWeight(recipientHeld, areaControls, CombatMemory.IsRealTime);
                    }
                    float harm;
                    try { harm = PeriodicCarrierDamage(ability, buff, recipient, rounds, horizonRounds, roundWeight); }
                    catch { if (!assumeUnknown) return false; harm = float.PositiveInfinity; }
                    if (float.IsNaN(harm) || float.IsInfinity(harm))
                    { if (!assumeUnknown) return false; harm = float.PositiveInfinity; }
                    if (harm <= 0f) continue;
                    failed += harm;
                }
            }
            return true;
        }

        private static bool HasMovementHold(UnitEntityData recipient)
        {
            var state = recipient?.Descriptor?.State;
            if (state == null) return false;
            try
            {
                return state.HasCondition(Kingmaker.UnitLogic.UnitCondition.CantMove) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.MovementBan) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Prone) ||
                       state.Prone.Active || !state.CanMove;
            }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.6.0 review6: the rounds a drifting area (AbilityAreaEffectMovement) covers <paramref name="recipient"/>, at most
        /// <paramref name="cap"/>, for the aim being scored. The cloud moves away from the caster (Execute aims a moving area at
        /// its point with that orientation, MovingAreaAim); the recipient is taken as standing still.
        /// </summary>
        internal static float MovingAreaStay(AbilityData ability, UnitEntityData recipient,
                                             AbilityProfile.AreaBuffApplication areaBuff, float cap)
        {
            if (recipient == null || areaBuff == null) return cap;
            try
            {
                var center = AbilityProfile.CurrentAimPoint ?? recipient.Position;
                var caster = ability?.Caster?.Unit;
                Vector3 direction = caster != null ? center - caster.Position : Vector3.zero;
                Vector3 offset = recipient.Position - center;
                float radius = areaBuff.Radius + recipient.Corpulence;
                return MovingAreaRules.StayRounds(offset.x, offset.z, direction.x, direction.z, areaBuff.MetersPerRound, radius, cap);
            }
            catch
            {
                return cap;
            }
        }

        /// <summary>One carrier's expected damage over the horizon: its ticks (first one interval after it lands), each
        /// weighted by the chance the earlier ticks' saves left it on.</summary>
        private static float PeriodicCarrierDamage(AbilityData ability, Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff,
            UnitEntityData recipient, float durationRounds, float horizonRounds, float roundWeight = 1f)
        {
            var plan = CombatMath.PeriodicPlanOf(buff);
            // ★ Fusion coverage C6: a damage carrier the round-tick reader does not take (CombatMath.Carriers.cs).
            if (plan?.Round == null || !plan.Supported) return CarrierDamage(ability, buff, recipient, durationRounds, horizonRounds, roundWeight);
            double interval = buff.TickTime.TotalSeconds;
            int ticks = ValueModel.PeriodicTicks(interval, interval, durationRounds * ValueModel.RealTimeRoundSeconds,
                horizonRounds * ValueModel.RealTimeRoundSeconds);
            if (ticks <= 0) return 0f;
            int baseDC = CombatMath.ParamsOf(ability)?.DC ?? 10;
            bool maximize = false, empower = false;
            try
            {
                maximize = ability.HasMetamagic(Metamagic.Maximize);
                empower = ability.HasMetamagic(Metamagic.Empower);
            }
            catch { }
            var tick = CombatMath.ReadPeriodicTick(plan.Round,
                save => CombatMath.SaveFailChance(ability, save.Type, recipient, save.HasCustomDC ? save.CustomDC.Value - baseDC : 0),
                deal =>
                {
                    var harm = new CombatMath.Affliction();
                    // ★ coverage4 (C6a): a ranked number from the buff's own caster-level config (CombatMath.PeriodicRank).
                    float mean = ValueModel.PeriodicDiceMean(
                        CombatMath.FusedDiceCount(ability, CombatMath.PeriodicRank(ability, buff, recipient, deal.Value.DiceCountValue)),
                        deal.Value.DiceType.Sides(), CombatMath.PeriodicRank(ability, buff, recipient, deal.Value.BonusValue), maximize, empower);
                    harm.HitPoints = CombatMath.AfterTargetReduction(recipient, deal, mean, ability);
                    return harm;
                },
                apply => new CombatMath.Affliction());
            return Math.Max(0f, tick.Harm.HitPoints) * ValueModel.PeriodicWeight(ticks, tick.Survives) * roundWeight;
        }

        /// <summary>
        /// ★ Fusion coverage C6: a damage carrier's expected damage over the horizon (CombatMath.CarrierPlan): its damage when it
        /// lands, its round ticks (first one interval after it lands, each weighted by the chance the earlier ones left it on), its
        /// damage when it ends (when that is within the horizon: its duration runs out there, or a tick's save removes it - a
        /// removal deactivates it too), and the damage its bearer takes when it attacks, once a round, by the chance it attacks.
        /// </summary>
        private static float CarrierDamage(AbilityData ability, Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff,
            UnitEntityData recipient, float durationRounds, float horizonRounds, float roundWeight = 1f)
        {
            var plan = CombatMath.CarrierPlanOf(buff);
            if (plan.Kind == CombatMath.CarrierKind.ScheduledRound && plan.RoundSchedule != null)
            {
                double interval = buff.TickTime.TotalSeconds;
                int maxTick = interval > 0d && interval < double.MaxValue
                    ? ValueModel.PeriodicTicks(interval, interval, durationRounds * ValueModel.RealTimeRoundSeconds,
                        horizonRounds * ValueModel.RealTimeRoundSeconds)
                    : (int)Math.Max(1f, Math.Floor(Math.Min(durationRounds, horizonRounds)));
                float scheduled = 0f;
                for (int i = 0; i < plan.RoundSchedule.Count; i++)
                {
                    var entry = plan.RoundSchedule[i];
                    if (entry.Key < 1 || entry.Key > maxTick) continue;
                    scheduled += Math.Max(0f, CombatMath.CarrierListHarm(ability, buff, recipient, entry.Value).Harm.HitPoints);
                }
                return scheduled * roundWeight;
            }
            if (plan.Kind != CombatMath.CarrierKind.Damage) return 0f;
            float total = 0f, survives = 1f;
            int ticks = 0;
            if (plan.Activated != null) total += Math.Max(0f, CombatMath.CarrierListHarm(ability, buff, recipient, plan.Activated).Harm.HitPoints);
            if (plan.Round != null)
            {
                double interval = buff.TickTime.TotalSeconds;
                if (interval > 0d && interval < double.MaxValue)
                    ticks = ValueModel.PeriodicTicks(interval, interval, durationRounds * ValueModel.RealTimeRoundSeconds,
                        horizonRounds * ValueModel.RealTimeRoundSeconds);
                var tick = CombatMath.CarrierListHarm(ability, buff, recipient, plan.Round);
                survives = tick.Survives;
                total += Math.Max(0f, tick.Harm.HitPoints) * ValueModel.PeriodicWeight(ticks, survives) * roundWeight;
            }
            if (plan.Deactivated != null)
            {
                float end = ValueModel.CarrierEndChance(ticks, survives, durationRounds <= horizonRounds);
                total += end * Math.Max(0f, CombatMath.CarrierListHarm(ability, buff, recipient, plan.Deactivated).Harm.HitPoints);
            }
            if (plan.OnAttack != null)
            {
                float rounds = Math.Min(durationRounds, horizonRounds);
                float attacks = recipient.IsPlayerFaction ? 1f : EnemyThreat.AttackChance(recipient);
                total += rounds * attacks * Math.Max(0f, CombatMath.CarrierListHarm(ability, buff, recipient, plan.OnAttack).Harm.HitPoints);
            }
            if (plan.OnOffensiveAction != null)
            {
                float rounds = Math.Min(durationRounds, horizonRounds);
                float acts = recipient.IsPlayerFaction
                    ? 1f
                    : DebuffCarrierRules.OffensiveActionTriggerChance(EnemyThreat.AttackChance(recipient), EnemyThreat.HasOffensiveSpell(recipient));
                total += rounds * acts * Math.Max(0f, CombatMath.CarrierListHarm(ability, buff, recipient, plan.OnOffensiveAction).Harm.HitPoints);
            }
            return total;
        }

        internal static bool HasPeriodicCarrier(AbilityProfile profile)
        {
            var applications = profile.BuffApplications;
            for (int i = 0; i < applications.Count; i++)
                if (applications[i].PeriodicDamageOnly ||
                    CombatMath.CarrierPlanOf(applications[i].Buff).Kind == CombatMath.CarrierKind.ScheduledRound)
                    return true;
            if (profile.Fusion == null)
            {
                var areaBuffs = profile.AreaBuffs;
                for (int i = 0; i < areaBuffs.Count; i++)
                    if (areaBuffs[i].PeriodicDamageOnly) return true;
            }
            return false;
        }

        /// <summary>
        /// ★ Fusion coverage C6 + Item reading S1b: an ordinary spell's damage over time on an enemy, for its damage section:
        /// carriers applied whatever the save by <paramref name="damageChance"/>, those behind a branch of its root save or an
        /// independent nested/action save by delivery, shadow share and that save outcome's chance. A fused cast uses its joint value.
        /// </summary>
        internal static float OrdinaryPeriodicLater(UnitEntityData caster, AbilityData ability, AbilityProfile profile, UnitEntityData enemy,
                                                    float horizonRounds, float damageChance)
        {
            if (profile == null || enemy == null || !HasPeriodicCarrier(profile)) return 0f;
            try
            {
                if (profile.Fusion != null) return damageChance * PeriodicExpected(ability, profile, enemy, horizonRounds, false);
                if (!TryPeriodicDamage(ability, profile, enemy, horizonRounds, false, out float failed, out _, out float savedFailed, out float savedPassed, out float nestedOnly))
                    return 0f;
                float later = damageChance * failed;
                if (savedFailed > 0f || savedPassed > 0f || nestedOnly > 0f)
                {
                    float delivered = CombatMath.DeliveryChance(caster, enemy, ability, profile) * CombatMath.ShadowShare(ability, enemy);
                    if (savedFailed > 0f || savedPassed > 0f)
                    {
                        float fail = profile.Save != SavingThrowType.Unknown ? CombatMath.SaveFailChance(ability, profile.Save, enemy) : 1f;
                        later += delivered * (fail * savedFailed + (1f - fail) * savedPassed);
                    }
                    if (nestedOnly > 0f)
                        later += delivered * nestedOnly;
                }
                return later;
            }
            catch { return 0f; }
        }

        internal static float PeriodicAllyDamage(AbilityData ability, AbilityProfile profile, UnitEntityData ally, float horizonRounds) =>
            PeriodicExpected(ability, profile, ally, horizonRounds, true);

        /// <summary>
        /// The cast's expected damage over time on <paramref name="unit"/>: a fused cast's outcomes weighted by the chance to
        /// fail its root save; an ordinary spell's, applied whatever the save, on a root-save branch, or behind a nested/action save.
        /// </summary>
        internal static float PeriodicExpected(AbilityData ability, AbilityProfile profile, UnitEntityData unit, float horizonRounds,
                                               bool assumeUnknown)
        {
            if (profile == null || unit == null || !HasPeriodicCarrier(profile)) return 0f;
            try
            {
                if (!TryPeriodicDamage(ability, profile, unit, horizonRounds, assumeUnknown, out float failed, out float passed,
                        out float savedFailed, out float savedPassed, out float nestedOnly)) return 0f;
                if (failed <= 0f && passed <= 0f && savedFailed <= 0f && savedPassed <= 0f && nestedOnly <= 0f) return 0f;
                float fail = profile.Fusion != null && profile.Save != SavingThrowType.Unknown ? CombatMath.SaveFailChance(ability, profile.Save, unit) : 1f;
                float saveFail = profile.Save != SavingThrowType.Unknown ? CombatMath.SaveFailChance(ability, profile.Save, unit) : 1f;
                // Avoid 0 * infinity turning a conservative unknown-harm sentinel into NaN on an impossible outcome.
                // ★ Fusion coverage C6: an ordinary carrier behind a branch of the root save, by that branch's chance.
                if (assumeUnknown && (fail > 0f && float.IsPositiveInfinity(failed) || fail < 1f && float.IsPositiveInfinity(passed) ||
                                      saveFail > 0f && float.IsPositiveInfinity(savedFailed) ||
                                      saveFail < 1f && float.IsPositiveInfinity(savedPassed) ||
                                      float.IsPositiveInfinity(nestedOnly)))
                    return float.PositiveInfinity;
                float expected = (fail > 0f ? fail * failed : 0f) + (fail < 1f ? (1f - fail) * passed : 0f) +
                                 (saveFail > 0f ? saveFail * savedFailed : 0f) + (saveFail < 1f ? (1f - saveFail) * savedPassed : 0f) +
                                 nestedOnly;
                return float.IsNaN(expected) || float.IsInfinity(expected) ? (assumeUnknown ? float.PositiveInfinity : 0f) : expected;
            }
            // Unknown benefit earns nothing; unknown ally harm must not become a proof of zero damage. The friendly
            // cost consumers cap this sentinel at the recipient's HP/worth, and Avoid Friendly Fire vetoes it.
            catch { return assumeUnknown ? float.PositiveInfinity : 0f; }
        }

        internal static bool IsOrdinaryCarrierPriced(AbilityProfile profile, AbilityProfile.BuffApplication application)
        {
            if (profile == null || !application.PeriodicDamageOnly) return false;
            if (!application.UnderSave) return true;
            if (profile.HasRootSave)
                return profile.OrdinaryRootPath(application.Action) != AbilityProfile.FusionSavePath.Both ||
                       (profile.TryNestedSave(application.Action, out _, out var nestedPath) && nestedPath != AbilityProfile.FusionSavePath.Both);
            return profile.TryActionSave(application.Action, out _, out var actionPath) &&
                   actionPath != AbilityProfile.FusionSavePath.Both;
        }

        /// <summary>
        /// Every buff the cast applies to its targets is a periodic damage carrier priced as damage (TryPeriodicDamage): the
        /// control section has nothing left to value, and must not guess a debuff for it.
        /// </summary>
        internal static bool CarriersOnly(AbilityProfile profile)
        {
            if (profile == null || profile.Pit != null || profile.TargetBuffs.Count == 0) return false;
            bool fused = profile.Fusion != null;
            foreach (var buff in profile.TargetBuffs)
            {
                bool seen = false;
                foreach (var a in profile.BuffApplications)
                {
                    if (a.Buff != buff) continue;
                    if (!a.PeriodicDamageOnly || !fused && !IsOrdinaryCarrierPriced(profile, a))
                        return false;
                    seen = true;
                }
                if (!seen && !fused)
                {
                    for (int i = 0; i < profile.AreaBuffs.Count; i++)
                    {
                        var ab = profile.AreaBuffs[i];
                        if (ab.Buff != buff || !ab.PeriodicDamageOnly) continue;
                        seen = true;
                        break;
                    }
                }
                if (!seen) return false;
            }
            return true;
        }
    }
}
