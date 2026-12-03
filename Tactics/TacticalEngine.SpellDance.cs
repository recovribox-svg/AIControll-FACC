using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.Utility;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ Spell Dance (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md §2): a choice ability of a set that ends them
        /// all (the Spell Dancer's Blur, Haste, Dimension Door, Freedom of Movement; AbilityProfile.ConsumesChoices) is
        /// charged what the other held choices would still be worth in a later round of the dance (SpellDanceRules.Charge).
        /// Their values now are each one's best option this decision, read before any charge; the rounds are the smaller of
        /// the dance's time left and the fight's expected rounds. After every candidate exists, so the Door's teleports are in.
        /// </summary>
        private static void PriceChoiceSets(TacticalContext ctx, List<Candidate> candidates)
        {
            Dictionary<BlueprintAbility, float> now = null;
            foreach (var c in candidates)
            {
                if (c.Ability == null || !(AbilityProfile.Get(c.Ability)?.ConsumesChoices.Count > 0)) continue;
                now = now ?? new Dictionary<BlueprintAbility, float>(4);
                var blueprint = c.Ability.Blueprint;
                if (!now.TryGetValue(blueprint, out float v) || c.Value > v) now[blueprint] = c.Value;
            }
            if (now == null) return;
            var unit = ctx.Unit;
            foreach (var c in candidates)
            {
                var set = c.Ability == null ? null : AbilityProfile.Get(c.Ability)?.ConsumesChoices;
                if (set == null || set.Count == 0) continue;
                var held = HeldChoices(unit, set, out float roundsLeft);
                if (held.Count < 2) continue;
                var values = held.Select(a => now.TryGetValue(a, out float v) ? v : 0f).ToArray();
                float rounds = Math.Min(roundsLeft, Math.Max(1f, ctx.ExpectedRounds));
                float charge = SpellDanceRules.Charge(values, held.IndexOf(c.Ability.Blueprint), rounds);
                if (!(charge > 0f)) continue;
                c.Value -= charge;
                c.Label = (c.Label ?? c.Ability.Name) + $" (ends the dance's other choices -{charge:F1})";
            }
        }

        /// <summary>
        /// The choice abilities the unit holds through the buffs of <paramref name="set"/>, and the rounds the shortest of
        /// those buffs has left (they last as long as the dance: SameDuration children of its buff).
        /// </summary>
        private static List<BlueprintAbility> HeldChoices(UnitEntityData unit, IReadOnlyList<BlueprintBuff> set, out float roundsLeft)
        {
            roundsLeft = float.PositiveInfinity;
            var held = new List<BlueprintAbility>(set.Count);
            foreach (var buff in set)
            {
                var active = unit.Buffs.GetBuff(buff);
                if (active == null) continue;
                if (!active.IsPermanent) roundsLeft = Math.Min(roundsLeft, (float)active.TimeLeft.TotalSeconds / 6f);
                foreach (var ability in AbilityProfile.ChoiceAbilities(buff))
                    if (!held.Contains(ability)) held.Add(ability);
            }
            return held;
        }

        /// <summary>
        /// ★ Spell Dance (SD3): starting a dance (AbilityProfile.GrantsChoices) is worth the best choice it hands out, usable
        /// from a later round (SpellDanceRules.OptionValue): each choice the unit's talents unlock, valued as if granted - its
        /// own buff on the unit by the shared appraisal (AppraiseBuff), nothing for the Door (an escape cannot be foreseen).
        /// The dance's speed is not counted, and its armour against attacks of opportunity counts once it runs (PriceAttacks).
        /// Not while a dance runs; its point of the daily pool takes the easy-fight restraint, as every daily use does.
        /// </summary>
        private static void AddSpellDanceCandidates(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            if (ctx.DanceAbilities == null) return;
            var unit = ctx.Unit;
            foreach (var ability in ctx.DanceAbilities)
            {
                int witness = ctx.Unused?.Observe(ability) ?? -1;
                try
                {
                    var profile = AbilityProfile.Get(ability);
                    if (profile?.ChoiceCarrier == null || unit.Buffs.HasFact(profile.ChoiceCarrier))
                    { ctx.Unused?.Record(witness, UnusedReason.NoGain); continue; }
                    var abilityCtx = CombatMath.CreateContext(ability, new TargetWrapper(unit));
                    float duration = EffectiveRounds(ability, profile, profile.ChoiceCarrier, abilityCtx);
                    float rounds = Math.Min(duration > 0f ? duration : 1f, Math.Max(1f, ctx.ExpectedRounds));
                    var names = new List<string>();
                    var values = new List<float>();
                    foreach (var grant in profile.GrantsChoices)
                    {
                        if (!unit.Descriptor.HasFact(grant.Key)) continue;
                        foreach (var choice in AbilityProfile.ChoiceAbilities(grant.Value))
                        {
                            float worth = ChoiceWorthAsGranted(ctx, choice);
                            values.Add(worth);
                            names.Add($"{choice.Name} {worth:F1}");
                        }
                    }
                    var slot = SlotOf(ability);
                    float reserve = CostsNothing(ability) || ResourcesEndWithUnit(unit) ? 1f : 1f - ValueModel.LimitedUseDiscount(ctx.Difficulty);
                    float gross = SpellDanceRules.OptionValue(values.ToArray(), rounds);
                    float value = gross * reserve;
                    if (value < QuickBar(slot, ability)) { ctx.Unused?.Record(witness, UnusedReason.NoGain, value); continue; }
                    var option = new Candidate
                    {
                        Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Target = unit, Value = value,
                        Key = $"dance:{CombatMemory.AbilityKey(ability)}",
                        Label = $"{ability.Name} (choices: {string.Join(", ", names)}; from next round x{SpellDanceRules.LaterShare(rounds):F2}" +
                                $"{(reserve < 1f ? $", daily use -{gross - value:F1}" : "")})"
                    };
                    if (!Affordable(ctx, option) || memory.Failed.Contains(option.Key) || SilentlyFailing(ctx, option) || PolicyBlocks(ctx, option))
                    { ctx.Unused?.Record(witness, UnusedReason.CombatPolicy); continue; }
                    candidates.Add(option);
                    ctx.Unused?.Score(witness, value);
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Dance] {unit.CharacterName}: {ability.Name} not valued: {ex.Message}");
                    ctx.Unused?.Record(witness, UnusedReason.Unread);
                }
            }
        }

        /// <summary>
        /// A choice ability's worth if the dance granted it now: the buff it puts on the unit, by the shared appraisal. A
        /// teleport (the Door) is worth nothing in advance, nor a buff the unit already has.
        /// </summary>
        private static float ChoiceWorthAsGranted(TacticalContext ctx, BlueprintAbility choice)
        {
            var unit = ctx.Unit;
            var data = new AbilityData(choice, unit.Descriptor);   // as the granted fact builds it
            var profile = AbilityProfile.Get(data);
            if (profile == null || profile.TeleportDelivery != null) return 0f;
            var all = profile.TargetBuffs.Count > 0 ? profile.TargetBuffs : profile.CasterBuffs;
            var buffs = all.Where(b => profile.BuffAppliesTo(b, data, unit) != EffectApplies.No).ToList();
            if (buffs.Count == 0 || buffs.Any(b => unit.Buffs.HasFact(b))) return 0f;
            var appraisal = AppraiseBuff(ctx, data, profile, buffs, unit);
            return appraisal != null && appraisal.Modelled ? Math.Max(0f, appraisal.Value) : 0f;
        }
    }
}
