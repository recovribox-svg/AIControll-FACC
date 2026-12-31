using System;
using System.Collections.Generic;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ v1.0.6 review2 (Chronomancy): Borrow Swift and Regress, once their spells run. The player casts those spells; what
        /// they then allow is used here, in turn-based too, where a character the AI drives takes no order.
        /// Borrow Swift is worth the best swift action the unit still has, scored as if its own were not spent, less the
        /// Constitution it costs. Regress is worth its hit points as any heal, less its negative levels.
        /// </summary>
        private static void AddTimeSpellCandidates(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            if (ctx.TimeAbilities == null) return;
            var unit = ctx.Unit;
            foreach (var ability in ctx.TimeAbilities)
            {
                int witness = ctx.Unused?.Observe(ability) ?? -1;
                var slot = SlotOf(ability);
                float value = 0f;
                string note = null;
                if (TimeSpells.KindOf(ability.Blueprint) == TimeSpells.Kind.BorrowSwift) value = BorrowSwiftWorth(ctx, out note);
                else if (TimeSpells.TryAnchor(unit, out var anchor)) value = RegressWorth(ctx, ability, anchor, out note);
                if (value < QuickBar(slot, ability)) { ctx.Unused?.Record(witness, UnusedReason.NoGain, value); continue; }
                var option = new Candidate
                {
                    Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Target = unit, Value = value,
                    Key = $"time:{CombatMemory.AbilityKey(ability)}", Label = $"{ability.Name} ({note})"
                };
                if (!Affordable(ctx, option) || memory.Failed.Contains(option.Key) || SilentlyFailing(ctx, option) || PolicyBlocks(ctx, option))
                { ctx.Unused?.Record(witness, UnusedReason.CombatPolicy); continue; }
                candidates.Add(option);
                ctx.Unused?.Score(witness, value);
            }
        }

        private static float BorrowSwiftWorth(TacticalContext ctx, out string note)
        {
            note = null;
            var unit = ctx.Unit;
            if (ctx.HasSwift || ctx.AllowedAbilities == null) return 0f;
            float best = 0f;
            string what = null;
            ctx.HasSwift = true;
            try
            {
                foreach (var ability in ctx.AllowedAbilities)
                {
                    if (ability == null || SlotOf(ability) != ActionSlot.Swift || !ability.IsAvailable ||
                        AbilityClassifier.IsBlacklistedForCombat(ability, valuedByEffect: true)) continue;
                    var profile = AbilityProfile.Get(ability);
                    if (profile == null || profile.TeleportDelivery != null || profile.GrantsChoices.Count > 0) continue;
                    foreach (var option in EvaluateAbility(ctx, ability))
                        if (option.Value > best && !option.NeedsMove) { best = option.Value; what = option.Label ?? ability.Name; }
                }
            }
            finally { ctx.HasSwift = false; }
            if (!(best > 0f)) return 0f;
            float left = CombatMath.RealHpBeforeDown(unit);
            int level = unit.Descriptor.Progression.CharacterLevel;
            float price = CombatMath.AbilityDamageImmune(unit, StatType.Constitution, false) ? 5f
                : Math.Max(TimeSpellRules.ConstitutionPointHp(level),
                           ValueModel.AbilityDamageEquivalent(1f, unit.Stats.Constitution.ModifiedValue, left));
            note = $"a second swift action: {what} {best:F1}, for {price:0.#} HP";
            return TimeSpellRules.BorrowWorth(best, price, left, AllyWorth(ctx, unit));
        }

        private static float RegressWorth(TacticalContext ctx, AbilityData ability, TimeSpells.Anchor anchor, out string note)
        {
            note = null;
            var unit = ctx.Unit;
            // Not back into what it left: a harmful area lies there now.
            if (AoeDangerAnalyzer.IsPositionDangerous(unit, anchor.Position)) return 0f;
            int level = unit.Descriptor.Progression.CharacterLevel;
            int levels = CombatMath.EnergyDrainImmune(unit) ? 0
                : TimeSpellRules.RegressLevels((Game.Instance.TimeController.GameTime - anchor.StartedAt).TotalSeconds, anchor.Mythic);
            float heal = TimeSpellRules.RegressHeal(anchor.HitPoints, unit.HPLeft, unit.MaxHP, levels, level,
                                                    ValueModel.EnergyDrainEquivalent(levels, level, anchor.HitPoints));
            if (!(heal > 0f)) return 0f;
            note = $"back to {anchor.HitPoints} HP{(levels > 0 ? $", {levels} negative level{(levels == 1 ? "" : "s")}" : "")}";
            return Math.Max(0f, HealGain(ctx, ability, unit, heal, out _));
        }
    }
}
