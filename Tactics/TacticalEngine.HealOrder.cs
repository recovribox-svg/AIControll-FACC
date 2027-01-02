using System;
using System.Collections.Generic;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ v0.5.80 review2 (author request): where a heal comes from (HealOrderRules). A spell from a spellbook; an ability
        /// (class feature, spell-like ability, or an item whose uses return with a rest or are never spent); a potion (drunk or
        /// handed over) or another used-up item; a scroll; a wand.
        /// </summary>
        internal static HealSource HealSourceOf(AbilityData ability)
        {
            var item = ability?.SourceItem;
            if (item == null) return ability?.Spellbook != null ? HealSource.Spell : HealSource.Ability;
            if (item is ItemEntityUsable usable)
            {
                var type = usable.Blueprint?.Type;
                if (type == UsableItemType.Potion) return HealSource.Potion;
                if (type == UsableItemType.Scroll) return HealSource.Scroll;
                if (type == UsableItemType.Wand) return HealSource.Wand;
            }
            return ItemRecharges(item) ? HealSource.Ability : HealSource.Potion;
        }

        /// <summary>The item's use spends nothing for good: it spends no charge (ItemEntity.IsSpendCharges), or its charges
        /// come back with a rest (BlueprintItemEquipment.RestoreChargesOnRest, the game's rest rule).</summary>
        private static bool ItemRecharges(ItemEntity item)
        {
            try
            {
                if (!item.IsSpendCharges) return true;
                return item.Blueprint is BlueprintItemEquipment equipment && equipment.RestoreChargesOnRest;
            }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.5.80 review2: an option whose point is healing hit points of a party member (not an enemy hurt by a heal, not a
        /// caster healed by its own attack). The recipient key groups the options that heal the same one: the unit itself for
        /// a drunk potion, the ally for a hand-over or a touch, one shared key for area heals.
        /// </summary>
        private static bool IsPartyHeal(TacticalContext ctx, Candidate c, out string recipient)
        {
            recipient = null;
            if (c == null || c.Kind != CandidateKind.Ability || c.Ability == null) return false;
            var profile = AbilityProfile.Get(c.Ability);
            if (profile == null || profile.Heals.Count == 0) return false;
            if (c.Target != null && ctx.Unit.IsEnemy(c.Target)) return false;
            // ★ v1.0.3 review2: with "Do not heal allies" on, what an option does for an ally is something else than healing.
            if (c.Target != null && !profile.IsAoE && !MayHeal(ctx.Settings, ctx.Unit, c.Target)) return false;
            // A heal on a branch the game rules out for the recipient is no heal of it (a Cure on an undead ally).
            if (!HealsRecipient(c.Ability, profile, c.Target ?? (profile.IsAoE ? null : ctx.Unit))) return false;
            recipient = profile.IsAoE || c.Target == null ? "area" : c.Target.UniqueId;
            return true;
        }

        /// <summary>
        /// ★ v1.0.8 release (review3 playtest, real time): the heal this unit would give goes before its quick action while the one it
        /// is for is badly hurt or down. Every quick action costs a moment of its own in real time: with Orvath at 2 % hit points
        /// Lann placed three free Profane Invocations (worth 3.9, 2.8 and 10.5) before a Cure Serious Wounds worth 60, and
        /// Orvath went down first. The quick action is still there after the heal. Turn-based, it costs no time.
        /// </summary>
        private static bool UrgentHealFirst(TacticalContext ctx, Candidate quick, Candidate main)
        {
            if (!CombatMemory.IsRealTime || main == null || main.Value < MinMainValue) return false;
            if (quick.Kind == CandidateKind.Move || quick.Teleport != null || IsPartyHeal(ctx, quick, out _)) return false;
            if (!IsPartyHeal(ctx, main, out string recipient)) return false;
            float lowest = 1f;
            if (recipient == "area")
            {
                foreach (var ally in ctx.Allies) lowest = Math.Min(lowest, HpRatio(ally));
            }
            else lowest = HpRatio(main.Target ?? ctx.Unit);
            return HealOrderRules.UrgentBeforeQuick(lowest, main.Value, quick.Value);
        }

        private static float HpRatio(UnitEntityData unit)
        {
            int most = unit?.MaxHP ?? 0;
            return most > 0 ? unit.HPLeft / (float)most : 1f;
        }

        /// <summary>
        /// ★ v0.5.80 review2 (author request): spells first, abilities second, potions third, scrolls fourth, wands last. Per
        /// recipient, among the heals this unit can give now (the usable list: affordable, not failed, past every policy), the
        /// earliest source
        /// whose best heal is a comparable heal (HealOrderRules.ChosenSource) is used: the later sources' heals of that recipient
        /// wait, and its best heal is ranked as the best heal of any source, so the heal still happens when it would have.
        /// Both combat modes. Next decision the later source comes back once the earlier one is spent or no longer comparable.
        /// Heals of different recipients are not compared (the most urgent recipient still wins by value), and the other
        /// units' heals are not this rule's (each unit orders its own).
        /// </summary>
        private static List<Candidate> ApplyHealOrder(TacticalContext ctx, List<Candidate> usable, bool preview)
        {
            if (usable == null || usable.Count < 2) return usable;
            Dictionary<string, Candidate[]> best = null;
            foreach (var c in usable)
            {
                if (!IsPartyHeal(ctx, c, out string recipient)) continue;
                best = best ?? new Dictionary<string, Candidate[]>(StringComparer.Ordinal);
                if (!best.TryGetValue(recipient, out var bySource))
                    best[recipient] = bySource = new Candidate[HealOrderRules.SourceCount];
                int s = (int)HealSourceOf(c.Ability);
                if (bySource[s] == null || c.Value > bySource[s].Value) bySource[s] = c;
            }
            if (best == null) return usable;

            HashSet<Candidate> withheld = null;
            bool promoted = false;
            var values = new float[HealOrderRules.SourceCount];
            foreach (var pair in best)
            {
                var bySource = pair.Value;
                Candidate top = null;
                for (int s = 0; s < values.Length; s++)
                {
                    values[s] = bySource[s]?.Value ?? 0f;
                    if (bySource[s] != null && (top == null || bySource[s].Value > top.Value)) top = bySource[s];
                }
                int chosen = HealOrderRules.ChosenSource(values);
                if (chosen < 0 || top == null) continue;
                var first = bySource[chosen];
                // Every later source waits, also when the first is the best heal anyway: a swift later heal (Lay on Hands)
                // would otherwise be taken as the quick action before the spell.
                Candidate later = null;
                foreach (var c in usable)
                {
                    if (!IsPartyHeal(ctx, c, out string recipient) || recipient != pair.Key) continue;
                    if ((int)HealSourceOf(c.Ability) <= chosen) continue;
                    (withheld ?? (withheld = new HashSet<Candidate>())).Add(c);
                    if (later == null || c.Value > later.Value) later = c;
                }
                if (later == null) continue;
                string firstName = HealOrderRules.Name((HealSource)chosen);
                string laterName = HealOrderRules.Name(HealSourceOf(later.Ability));
                if (!preview)
                    ReportOnce($"healorder|{ctx.Unit.UniqueId}|{CombatMemory.Fight}|{ctx.Round}|{first.Key}|{later.Key}",
                               () => $"[Heal] {ctx.Unit.CharacterName}: {first.Label} ({first.Value:0.#}, {firstName}) before " +
                               $"{later.Label} ({later.Value:0.#}, {laterName}) - spells, abilities, potions, scrolls, wands in that order");
                if (first.Value < top.Value)
                {
                    first.Label += $" [{firstName} before {laterName}: ranked {top.Value:0.#}]";
                    first.Value = top.Value;
                    promoted = true;
                }
            }
            if (withheld == null && !promoted) return usable;
            var result = new List<Candidate>(usable.Count);
            foreach (var c in usable)
                if (withheld == null || !withheld.Contains(c)) result.Add(c);
            // Stable: equal values keep the order the decision gave them.
            if (promoted) result = StableByValue(result);
            return result;
        }

        private static List<Candidate> StableByValue(List<Candidate> list)
        {
            var ordered = new List<Candidate>(list.Count);
            ordered.AddRange(System.Linq.Enumerable.OrderByDescending(list, c => c.Value));
            return ordered;
        }
    }
}
