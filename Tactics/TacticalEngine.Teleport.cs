using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;
using Kingmaker.View;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private const int MaxTeleportTravellers = 4;
        // ★ v0.3.70 features review: the native passenger selection (AbilityCustomDimensionDoor.GetTargets) walks the caster's
        // group once, a distance test each; the travellers stay capped at four. A group of more than 16 withheld every group
        // teleport of a party with its summons out (the Vrocks' Greater Teleport, Evading Steps: "no verified safe teleport
        // landing" in the real-time session).
        private const int MaxTeleportGroup = 96;
        // ★ v0.3.70 playtest: the safety loops are cheap (at most four travellers against the units in the fight); the one
        // costly step is the single native relaxation. A cap of 24 withheld every teleport in the mastermind save, whose
        // fights had 17-24 party units and summons and 8-13 enemies.
        private const int MaxTeleportCombatants = 96;
        private const int MaxTeleportsExamined = 6;
        private static readonly MethodInfo DoorTargets = HarmonyLib.AccessTools.Method(typeof(AbilityCustomDimensionDoor), "GetTargets");
        private static readonly MethodInfo DoorMounts = HarmonyLib.AccessTools.Method(typeof(AbilityCustomDimensionDoor), "AddMounts");

        internal sealed class TeleportPlan
        {
            /// <summary>The unit the landing must be in reach of; null for an escape (★ v0.3.70 P1).</summary>
            internal UnitEntityData Anchor;
            internal Vector3 Origin, AnchorAt;
            /// <summary>★ v1.0.4 choices2: where it stands when the unit arrives (TeleportAnchorAt).</summary>
            internal Vector3 AnchorTo;
            internal float AnchorFacing, WeaponReach;
            internal int Frame;
            internal bool RealTime;
            /// <summary>★ v0.3.70 P1: the anchor is an enemy (an approach) or an ally (a touch spell's recipient).</summary>
            internal bool AnchorEnemy;
            /// <summary>★ v0.3.70 P1: what the landing must keep (a cone's recipients, an escape's purpose and spot).</summary>
            internal Func<Vector3, bool> Keeps;
            internal BlueprintComponent Delivery;
            internal List<UnitEntityData> Travellers;
            internal Vector3[] Starts, Landings;
            internal IReadOnlyList<UnitEntityData> Allies, Enemies, Downed;
        }

        /// <summary>
        /// Null when the teleport can be offered, else why not (the [Unused] witness).
        /// ★ v0.3.70 P3 (author-approved): an item's teleport (Evading Steps: Dimension Door, Mass once a day) under the item
        /// settings, the native Use Magic Device chance and "spell slots first", as every other item ability (C3).
        /// ★ v0.3.70 P1: a Pure Mage too - its escapes and casting spots; weapon approaches it never builds (PureMageAllows).
        /// </summary>
        private static UnusedReason? TeleportGate(TacticalContext ctx, AbilityData ability)
        {
            if (ability.SourceItem != null)
            {
                if (!ConsumablePolicy.IsAllowed(ability) || !(ConsumableDeliveryChance(ctx, ability) > 0f)) return UnusedReason.ConsumablePolicy;
                if (HasAvailableBookCopy(ctx, ability)) return UnusedReason.SlotCopy;
            }
            // ★ Flash Step: its weapon attack is made whatever the order says, which a Pure Mage forbids.
            if (AbilityProfile.Get(ability)?.FlashStep != null && PureMagePolicy.IsActive(ctx.Settings)) return UnusedReason.PureMage;
            bool offered = !SpendsMaterial(ability) && BurnOf(ability) == 0 &&
                (ctx.Permissions.CanWalk || !TeleportNeedsWalking(ability)) && ctx.Unit.View != null &&
                ctx.Unit.RiderPart == null && CastOutcome.HeldChargeOf(ctx.Unit) == null &&
                ArmedRangedSpell(ctx.Unit) == null && !CombatMath.OnlyDisabledEnemiesLeft &&
                ctx.Allies.Count + ctx.Enemies.Count + ctx.DownedAllies.Count <= MaxTeleportCombatants;
            return offered ? (UnusedReason?)null : UnusedReason.TeleportWithheld;
        }

        /// <summary>
        /// The share of a teleport's gain left after the easy-fight restraint on what it spends: a slot, a daily use or an
        /// item's charge (★ v0.3.70 P3: CostsNothing reads ItemEntity.IsSpendCharges). A free teleport keeps all of it, and so
        /// does a summoned creature's own (★ v0.5.50 review: its uses end with it, <see cref="ResourcesEndWithUnit"/>).
        /// </summary>
        private static float TeleportReserve(TacticalContext ctx, AbilityData ability) =>
            CostsNothing(ability) || ResourcesEndWithUnit(ctx.Unit) && ability.SourceItem == null
                ? 1f : 1f - RestDiscount(ctx, ability);

        /// <summary>★ v0.3.70 P3: a used-up item (a scroll, a wand charge) needs the item bar; others only a positive value.</summary>
        private static bool BelowItemBar(AbilityData ability, float value) => IsSpentItem(ability) && value < MinSpentItemValue;

        /// <summary>
        /// ★ v0.5.80 review2: the unit holds a usable swift or free teleport (ctx.TeleportAbilities, built with the context
        /// before any candidate), the only kind that keeps the full attack after it (AddTeleportApproach, keepsFullAttack).
        /// The full-attack payoff of an approach is read only then: it costs a full attack routine read per enemy.
        /// </summary>
        internal static bool HoldsQuickTeleport(TacticalContext ctx)
        {
            var teleports = ctx?.TeleportAbilities;
            if (teleports == null) return false;
            foreach (var teleport in teleports)
            {
                var slot = SlotOf(teleport);
                if (slot == ActionSlot.Swift || slot == ActionSlot.Free) return true;
            }
            return false;
        }

        private static bool TeleportSlotAvailable(UnitEntityData unit, ActionSlot slot)
        {
            switch (slot)
            {
                case ActionSlot.Free: return true;
                case ActionSlot.Swift: return unit.HasSwiftAction();
                case ActionSlot.Move: return unit.HasMoveAction() || unit.HasStandardAction();
                case ActionSlot.Standard: return unit.HasStandardAction();
                case ActionSlot.FullRound: return unit.HasFullRoundAction();
                default: return false;
            }
        }

        private static void AddTeleportApproach(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            if (ctx.TeleportAbilities == null) return;
            var unit = ctx.Unit;
            // The usual weapon/advance scoring supplied these destinations and prices. In a decision with a
            // teleport, examine at most the existing free-side budget of aims before one native relaxation.
            // ★ v0.3.70 P1: and the casts that walk to their casting spot first (a touch, a cone's or a line's spot).
            var approaches = candidates.Where(c => c.TeleportReach > 0f && c.TeleportPayoff > 0f &&
                c.RiskAt.HasValue && c.Target != null && !ctx.TurnedAllies.Contains(c.Target) &&
                !CombatMath.IsDisabled(c.Target))
                .OrderByDescending(c => Math.Max(c.TeleportPayoff, c.TeleportFullPayoff)).Take(SpotRules.PricedSpots).ToArray();
            // ★ v1.0.4 choices2: and the enemies no walk was offered to.
            approaches = approaches.Concat(TeleportTargets(ctx, approaches))
                .OrderByDescending(c => Math.Max(c.TeleportPayoff, c.TeleportFullPayoff)).ToArray();
            if (approaches.Length == 0)
            {
                if (ctx.Unused != null)
                    foreach (var teleport in ctx.TeleportAbilities)
                        ctx.Unused.Record(ctx.Unused.Observe(teleport), UnusedReason.NoApproach);
                return;
            }
            float fromHere = candidates.Where(c => !WalksBeforeActing(c) && c.Offensive && Affordable(ctx, c))
                .Select(c => c.Value).DefaultIfEmpty(0f).Max();
            // ★ v0.3.70 P1: a helpful cast (a touch heal) is weighed against everything the unit could do from here.
            float fromHereAny = candidates.Where(c => !WalksBeforeActing(c) && c.Teleport == null && Affordable(ctx, c) &&
                                                      c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift)
                .Select(c => c.Value).DefaultIfEmpty(0f).Max();

            // ★ v1.0.7: the best few aims, best first. When the best one's landing is taken or unsafe, the next one's is quoted.
            var aimed = new List<TeleportAim>(MaxTeleportLandings);
            // ★ v1.0.3 review4: the aim budget is each teleport's own. Shared, the first one spent it: a caster with Dimensional
            // Slide (10 m) never got to look at the Dimension Door that reaches. Before the relaxation an aim is a few range
            // checks, and one that cannot beat the best so far stops before them.
            int examined = 0;
            // ★ summons review: each teleport keeps the reason its last examined aim stopped at, for the [Unused] witness.
            // One past the first few is not examined in this decision.
            Dictionary<AbilityData, UnusedReason> why = null;
            if (ctx.Unused != null)
            {
                why = new Dictionary<AbilityData, UnusedReason>(ctx.TeleportAbilities.Count);
                foreach (var teleport in ctx.TeleportAbilities) why[teleport] = UnusedReason.ScoreNotNeeded;
            }
            foreach (var ability in ctx.TeleportAbilities.OrderBy(SlotOf).ThenBy(TeleportRadius))
            {
                if (examined++ >= MaxTeleportsExamined) break;
                if (why != null) why[ability] = UnusedReason.NoGain;
                int aims = 0;
                var slot = SlotOf(ability);
                // ★ v0.5.80 review: Swift/Free teleports (Liquid Leap, Shrouded Step, Spell Dance) preserve Full Attack when
                // CanFullAttack is still available, whereas Move/Standard teleports at most leave a Standard action.
                bool keepsFullAttack = (slot == ActionSlot.Free || slot == ActionSlot.Swift) && ctx.CanFullAttack;
                bool nextAttackNow = ((slot == ActionSlot.Free || slot == ActionSlot.Swift ||
                                       slot == ActionSlot.Move && unit.HasMoveAction()) && ctx.HasStandard) || keepsFullAttack;
                var delivery = AbilityProfile.Get(ability).TeleportDelivery;
                float reserve = TeleportReserve(ctx, ability);
                bool strikes = AbilityProfile.Get(ability).TeleportStrike != null;
                bool flashStep = AbilityProfile.Get(ability).FlashStep != null;
                bool? needLos = null;
                foreach (var approach in approaches)
                {
                    if (aims++ >= 2 * SpotRules.PricedSpots) break;
                    // ★ v0.5.50 review: a strike lands beside the enemy it is aimed at, never at a casting spot.
                    if (strikes && (!approach.Offensive || !unit.IsEnemy(approach.Target))) continue;
                    // ★ v1.0.5: nor to a casting spot one free walk away, when the cast has to wait for its action anyway.
                    if (approach.Kind == CandidateKind.Ability && !nextAttackNow && !strikes && !flashStep &&
                        ValueModel.WalkServesCast(ctx.Permissions.CanWalk && ctx.HasMove, HorizontalDistance(unit.Position, approach.RiskAt.Value),
                                                  ctx.MoveRange, approach.Risk?.Cost ?? 0f)) continue;
                    float here = approach.Offensive ? fromHere : fromHereAny;
                    float alternative = nextAttackNow ? Math.Max(here, Affordable(ctx, approach) ? approach.Value : 0f) : ctx.StayValue;
                    if (approach.Kind == CandidateKind.Move && nextAttackNow)
                        alternative = Math.Max(alternative, ctx.StayValue);
                    float payoffWorth = keepsFullAttack && approach.TeleportFullPayoff > approach.TeleportPayoff
                        ? approach.TeleportFullPayoff : approach.TeleportPayoff;
                    float unpriced = ValueModel.TeleportApproachWorth(payoffWorth, alternative, nextAttackNow, AdvanceShare) * reserve;
                    // ★ v1.0.4 choices2: a main-action teleport by the rounds of attacks it saves against the walk, or gains over
                    // what the unit can do where it stands; the share of one attack above knew neither.
                    if (!nextAttackNow) unpriced = Math.Max(unpriced, TeleportArrival(ctx, approach, fromHere) * reserve);
                    // ★ v0.5.50 review: and what a strike (Demonic Charge) does on its way, whatever follows it.
                    if (strikes) unpriced += TeleportStrikeValue(ctx, ability, approach.Target, out _) * reserve;
                    // ★ v1.0.4 choices2: beside where a walking enemy stops; not when it walks up to this unit by itself.
                    var enemy = approach.Target;
                    var stands = TeleportAnchorAt(enemy, ability.CanTargetPoint && approach.Kind != CandidateKind.Ability);
                    if (!stands.HasValue || stands.Value != enemy.Position &&
                        HorizontalDistance(unit.Position, stands.Value) <= approach.TeleportReach + unit.CurrentSpeedMps * 3f)
                    { if (why != null) why[ability] = UnusedReason.NoTarget; continue; }
                    var spot = approach.RiskAt.Value + (stands.Value - enemy.Position);
                    // ★ Flash Step: and its attack on the enemy the game picks there (priced again at the relaxed landing).
                    float attack = 0f;
                    if (flashStep)
                    {
                        var part = FlashStepPart(ctx, ability, spot, out _, out _);
                        if (!part.HasValue) { if (why != null) why[ability] = UnusedReason.FriendlyFire; continue; }
                        attack = part.Value * reserve;
                        unpriced += attack;
                    }
                    if (unpriced <= TeleportFloor(aimed)) continue;

                    var aim = ability.CanTargetPoint ? new TargetWrapper(spot) : new TargetWrapper(enemy);
                    if (!TryTeleportAnchor(unit, aim, out var beforeRelaxation) ||
                        HorizontalDistance(unit.Position, beforeRelaxation) < 0.5f)
                    { if (why != null) why[ability] = UnusedReason.NoTarget; continue; }
                    if (!needLos.HasValue) needLos = new UnitUseAbility(ability, aim).NeedLoS;
                    if (!InRangeNow(unit, aim.Point, ability.GetApproachDistance(aim.Unit), needLos.Value) ||
                        !ability.CanTarget(aim))
                    { if (why != null) why[ability] = UnusedReason.NoTarget; continue; }

                    var option = new Candidate
                    {
                        Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Target = aim.Unit,
                        Point = aim.Unit == null ? aim.Point : (Vector3?)null,
                        NeedLoS = needLos.Value, Key = $"teleport:{CombatMemory.AbilityKey(ability)}:{enemy.UniqueId}" +
                                                       (approach.Kind == CandidateKind.Ability ? ":cast" : "")
                    };
                    if (!Affordable(ctx, option) || memory.Failed.Contains(option.Key) ||
                        SilentlyFailing(ctx, option) || PolicyBlocks(ctx, option))
                    { if (why != null) why[ability] = UnusedReason.CombatPolicy; continue; }
                    KeepTeleportAim(aimed, new TeleportAim
                    { Option = option, Aim = aim, Delivery = delivery, Approach = approach, Unpriced = unpriced, Attack = attack });
                }
            }
            TeleportPlan plan = null;
            TeleportAim chosen = null;
            foreach (var choice in aimed)
            {
                plan = QuoteTeleportLanding(ctx, choice.Aim, choice.Delivery, choice.Approach.Target, choice.Approach.TeleportReach,
                                            choice.Approach.TeleportKeeps);
                if (plan == null) continue;
                chosen = choice;
                break;
            }
            var best = (chosen ?? (aimed.Count > 0 ? aimed[0] : null))?.Option;
            if (why != null)
                foreach (var entry in why)
                    if (best == null || entry.Key != best.Ability)
                        ctx.Unused.Record(ctx.Unused.Observe(entry.Key), entry.Value);
            if (best == null) return;

            int witness = ctx.Unused?.Observe(best.Ability) ?? -1;
            if (chosen == null)
            {
                ctx.Unused?.Record(witness, UnusedReason.TeleportLanding);
                return;
            }
            var bestApproach = chosen.Approach;
            float bestUnpriced = chosen.Unpriced;
            var abilityProfile = AbilityProfile.Get(best.Ability);
            var landing = plan.Landings[0];
            // ★ Flash Step: the attack as the game will make it from the landing the native relaxation gives.
            UnitEntityData struck = null;
            float struckValue = 0f;
            if (abilityProfile.FlashStep != null)
            {
                var part = FlashStepPart(ctx, best.Ability, landing, out struck, out _);
                if (!part.HasValue) { ctx.Unused?.Record(witness, UnusedReason.FriendlyFire); return; }
                struckValue = part.Value * TeleportReserve(ctx, best.Ability);
                bestUnpriced += struckValue - chosen.Attack;
            }
            float payoff = bestUnpriced * ArcaneDeliveryChance(ctx, best.Ability, false) *
                CombatMath.CastingConcentrationChance(unit, best.Ability) * ConsumableDeliveryChance(ctx, best.Ability);
            float provoke = ProvokeLoss(ctx, best.Ability, abilityProfile, best.Slot, best.Target,
                unit.Position, payoff, out _, out _);
            float exposure = ExposureCost(ctx, landing) + ValueModel.LeavesAlliesCost(PartyShift(ctx, landing), OwnFall(ctx, landing));
            exposure += PassengerCost(ctx, plan);

            best.Value = payoff - provoke - exposure;
            best.CastRiskCost = provoke;
            if (!(best.Value > 0f) || BelowItemBar(best.Ability, best.Value))
            {
                ctx.Unused?.Record(witness, best.Value > 0f ? UnusedReason.ItemBar : UnusedReason.NoGain, best.Value);
                return;
            }

            best.Teleport = plan;
            string purpose = bestApproach.Kind == CandidateKind.Ability ? $"teleport to cast {bestApproach.Ability?.Name}" : "teleport approach";
            if (abilityProfile.TeleportStrike != null)
            {
                TeleportStrikeValue(ctx, best.Ability, plan.Anchor, out int hits);
                purpose += $", strikes {hits}";
            }
            if (abilityProfile.FlashStep != null) purpose += FlashStepTag(struck, struckValue);
            best.Label = $"{(best.Ability.SourceItem != null ? "Item:" : "")}{best.Ability.Name}->{plan.Anchor.CharacterName} " +
                         $"({purpose}, {plan.Travellers.Count - 1} passengers, landing risk {exposure:F1})";
            candidates.Add(best);
            ctx.Unused?.Score(witness, best.Value);
        }

        /// <summary>★ v0.3.70 P1: an escape walk priced this decision, for a teleport to replace.</summary>
        internal sealed class EscapeQuote
        {
            internal string Key, Label;
            internal Vector3 Point;
            /// <summary>What reaching the spot is worth before the walk's risk; what the walk gives up besides.</summary>
            internal float Gross, WalkGivenUp;
            /// <summary>What the spot must still do (out of a reach, out of a swarm); null when nothing beyond safety.</summary>
            internal Func<Vector3, bool> Holds;
            /// <summary>★ v1.0.8: a lethal burst is forecast (AddForeseenEscapes); what of the best main action it costs if that is tried
            /// first, real time, and the chance the unit goes down meanwhile.</summary>
            internal bool Foreseen;
            internal float MainLost, DownMeanwhile;
        }

        private const int MaxEscapeQuotes = 8;
        /// <summary>★ v1.0.7: landings quoted at most for one teleport decision; each is a few spot checks, and only a refused one leads on.</summary>
        private const int MaxTeleportLandings = 3;

        /// <summary>★ v1.0.7: an aim that could be cast, before its landing is quoted.</summary>
        private sealed class TeleportAim
        {
            internal Candidate Option, Approach;
            internal EscapeQuote Quote;
            internal TargetWrapper Aim;
            internal BlueprintComponent Delivery;
            /// <summary>Its worth before costs, and the part of it that is Flash Step's attack.</summary>
            internal float Unpriced, Attack;
        }

        /// <summary>What another aim has to beat to be looked at.</summary>
        private static float TeleportFloor(List<TeleportAim> aimed) =>
            aimed.Count < MaxTeleportLandings ? 0f : aimed[aimed.Count - 1].Unpriced;

        private static void KeepTeleportAim(List<TeleportAim> aimed, TeleportAim aim)
        {
            int at = aimed.Count;
            while (at > 0 && aimed[at - 1].Unpriced < aim.Unpriced) at--;
            aimed.Insert(at, aim);
            if (aimed.Count > MaxTeleportLandings) aimed.RemoveAt(MaxTeleportLandings);
        }
        /// <summary>★ v0.3.70 P1: how far the native landing relaxation may move an escape from the spot it was priced at.</summary>
        private const float EscapeDrift = 1.5f;

        /// <summary>
        /// ★ v0.3.70 P1: an escape walk's spot and worth, kept for <see cref="AddTeleportEscape"/> whatever the walk's own risk
        /// leaves of it (a walk priced out by its attacks of opportunity is the one a teleport is for). Only while the unit has
        /// a teleport aimed at a point.
        /// </summary>
        private static void NoteEscape(TacticalContext ctx, string key, string label, Vector3 point, float gross, float walkGivenUp,
                                       Func<Vector3, bool> holds)
        {
            if (ctx.TeleportAbilities == null || !(gross > 0f) || !ctx.TeleportAbilities.Exists(a => a.CanTargetPoint)) return;
            var quotes = ctx.EscapeQuotes ?? (ctx.EscapeQuotes = new List<EscapeQuote>(4));
            if (quotes.Count >= MaxEscapeQuotes) return;
            quotes.Add(new EscapeQuote { Key = key, Label = label, Point = point, Gross = gross, WalkGivenUp = Math.Max(0f, walkGivenUp), Holds = holds });
        }

        /// <summary>
        /// ★ v0.3.70 P1 (author-approved movement): a point-aimed teleport (Dimension Door, Evading Steps) to an escape's spot
        /// in place of the walk there: no attacks of opportunity and no area on the way, the cast's own provoke and the
        /// action it takes priced. The same native landing and safety as an approach, one relaxation, both combat modes.
        /// </summary>
        private static void AddTeleportEscape(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            NoteCanEscape(ctx);   // ★ v1.0.8: watched between decisions (RealTimeTactics.ShouldReplanOnConvergence)
            if (ctx.TeleportAbilities == null || !ctx.TeleportAbilities.Exists(a => a.CanTargetPoint)) return;
            var unit = ctx.Unit;
            // ★ v1.0.8 (author request): before the burst lands, at any HP.
            bool foreseen = false;
            try { foreseen = AddForeseenEscapes(ctx, candidates, memory); }
            catch (Exception ex) { Main.Verbose($"[Teleport] {unit.CharacterName}: forecast: {ex.Message}"); }
            // ★ v1.0.4 choices2: a caster or archer with enemies on it, at any HP, whether or not it can walk.
            bool pressed = false;
            try { pressed = AddPressureEscapes(ctx, candidates); }
            catch (Exception ex) { Main.Verbose($"[Teleport] {unit.CharacterName}: pressure: {ex.Message}"); }
            if (ctx.EscapeQuotes == null || ctx.EscapeQuotes.Count == 0) return;
            // A main-action teleport gives up the best main action this turn; the walk keeps it.
            float bestMain = candidates.Where(c => (c.Slot == ActionSlot.Standard || c.Slot == ActionSlot.FullRound) &&
                                                   c.Teleport == null && Affordable(ctx, c))
                                       .Select(c => c.Value).DefaultIfEmpty(0f).Max();
            var walks = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var c in candidates)
                if (c.Kind == CandidateKind.Move && c.Key != null && (!walks.TryGetValue(c.Key, out float v) || c.Value > v))
                    walks[c.Key] = c.Value;
            // ★ v0.3.70 F4 (author request): safe spots farther than a walk reaches, within the teleport's own range.
            try { if (!pressed && !foreseen) AddFarEscapes(ctx); }
            catch (Exception ex) { Main.Verbose($"[Teleport] {unit.CharacterName}: far escape spots: {ex.Message}"); }
            var quotes = ctx.EscapeQuotes.OrderByDescending(q => q.Gross - q.WalkGivenUp).ToArray();
            // ★ v0.5.50 review: the best escape walk the unit can still take after its main action (ValueModel.TeleportEscapeWorth).
            float bestEscapeWalk = 0f;
            foreach (var quote in quotes)
                if (walks.TryGetValue(quote.Key, out float w) && w > bestEscapeWalk) bestEscapeWalk = w;
            if (pressed || foreseen)
                foreach (var walk in walks)
                    if (walk.Key.StartsWith(FiveFootStepKey, StringComparison.Ordinal) && walk.Value > bestEscapeWalk) bestEscapeWalk = walk.Value;

            var aimed = new List<TeleportAim>(MaxTeleportLandings);   // ★ v1.0.7: as for approaches
            foreach (var ability in ctx.TeleportAbilities.Where(a => a.CanTargetPoint).OrderBy(SlotOf).ThenBy(TeleportRadius))
            {
                int aims = 0;   // ★ v1.0.3 review4: each teleport's own, as for the approaches
                var slot = SlotOf(ability);
                bool spendsMain = slot == ActionSlot.Standard || slot == ActionSlot.FullRound;
                float bar = spendsMain ? MinMainValue : QuickBar(slot, ability);
                // ★ v1.0.4 choices2: a badly hurt unit saves itself as it heals itself: no easy-fight restraint on the slot.
                float reserve = BadlyHurt(ctx) ? 1f : TeleportReserve(ctx, ability);
                var delivery = AbilityProfile.Get(ability).TeleportDelivery;
                bool flashStep = AbilityProfile.Get(ability).FlashStep != null;
                bool? needLos = null;
                foreach (var quote in quotes)
                {
                    if (aims >= SpotRules.PricedSpots) break;
                    // ★ v1.0.8: a slot kept for an easier fight is no use to a unit that goes down with it.
                    float unpriced = ValueModel.TeleportEscapeWorth(quote.Gross + (spendsMain ? quote.MainLost : 0f), quote.WalkGivenUp,
                                                                    bestMain, bestEscapeWalk, spendsMain, quote.Foreseen ? 1f : reserve);
                    // ★ Flash Step: an escape that also attacks the enemy nearest the spot (a shot, mostly).
                    float attack = 0f;
                    if (flashStep)
                    {
                        var part = FlashStepPart(ctx, ability, quote.Point, out _, out _);
                        if (!part.HasValue) { ctx.Unused?.Record(ctx.Unused.Observe(ability), UnusedReason.FriendlyFire); continue; }
                        attack = part.Value * reserve;
                        unpriced += attack;
                    }
                    walks.TryGetValue(quote.Key, out float walk);
                    if (unpriced < bar || unpriced <= Math.Max(TeleportFloor(aimed), walk)) continue;
                    aims++;
                    var aim = new TargetWrapper(quote.Point);
                    if (!needLos.HasValue) needLos = new UnitUseAbility(ability, aim).NeedLoS;
                    if (HorizontalDistance(unit.Position, quote.Point) < 0.5f ||
                        !InRangeNow(unit, quote.Point, ability.GetApproachDistance(null), needLos.Value) || !ability.CanTarget(aim))
                    { ctx.Unused?.Record(ctx.Unused.Observe(ability), UnusedReason.NoTarget); continue; }
                    var option = new Candidate
                    {
                        Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Point = quote.Point, NeedLoS = needLos.Value,
                        Key = $"teleport-escape:{CombatMemory.AbilityKey(ability)}:{quote.Key}"
                    };
                    if (!Affordable(ctx, option) || memory.Failed.Contains(option.Key) || SilentlyFailing(ctx, option) ||
                        PolicyBlocks(ctx, option))
                    { ctx.Unused?.Record(ctx.Unused.Observe(ability), UnusedReason.CombatPolicy); continue; }
                    KeepTeleportAim(aimed, new TeleportAim
                    { Option = option, Aim = aim, Delivery = delivery, Quote = quote, Unpriced = unpriced, Attack = attack });
                }
            }
            if (aimed.Count == 0) return;

            TeleportPlan plan = null;
            TeleportAim chosen = null;
            foreach (var choice in aimed)
            {
                var at = choice.Quote.Point;
                var held = choice.Quote.Holds;
                Func<Vector3, bool> keeps = p => HorizontalDistance(p, at) <= EscapeDrift && Math.Abs(p.y - at.y) <= SpotRules.SameFloor &&
                                                 (held == null || held(p));
                plan = QuoteTeleportLanding(ctx, choice.Aim, choice.Delivery, null, 0f, keeps);
                if (plan == null) continue;
                chosen = choice;
                break;
            }
            var best = (chosen ?? aimed[0]).Option;
            int witness = ctx.Unused?.Observe(best.Ability) ?? -1;
            if (chosen == null)
            {
                ctx.Unused?.Record(witness, UnusedReason.TeleportLanding);
                return;
            }
            var bestQuote = chosen.Quote;
            var spot = bestQuote.Point;
            float bestUnpriced = chosen.Unpriced;
            var landing = plan.Landings[0];
            UnitEntityData struck = null;
            float struckValue = 0f;
            bool flashStepEscape = AbilityProfile.Get(best.Ability)?.FlashStep != null;
            if (flashStepEscape)
            {
                var part = FlashStepPart(ctx, best.Ability, landing, out struck, out _);
                if (!part.HasValue) { ctx.Unused?.Record(witness, UnusedReason.FriendlyFire); return; }
                struckValue = part.Value * TeleportReserve(ctx, best.Ability);
                bestUnpriced += struckValue - chosen.Attack;
            }
            float payoff = bestUnpriced * ArcaneDeliveryChance(ctx, best.Ability, false) *
                CombatMath.CastingConcentrationChance(unit, best.Ability) * ConsumableDeliveryChance(ctx, best.Ability);
            float provoke = ProvokeLoss(ctx, best.Ability, AbilityProfile.Get(best.Ability), best.Slot, null,
                unit.Position, payoff, out _, out _);
            // The escape's worth was priced at its spot: the relaxed landing's extra danger, and what leaving costs the others
            // (the walk's MoveRisk charges both; its path parts are what the teleport saves).
            float exposure = Math.Max(0f, SpotDrop(ctx, unit, landing) - SpotDrop(ctx, unit, spot)) * AllyWorth(ctx, unit) +
                             ValueModel.LeavesAlliesCost(PartyShift(ctx, landing), 0f);
            exposure += PassengerCost(ctx, plan);
            best.Value = payoff - provoke - exposure;
            best.CastRiskCost = provoke;
            best.ForeseenEscape = bestQuote.Foreseen;
            best.DownMeanwhile = bestQuote.DownMeanwhile;
            if (!(best.Value > 0f) || BelowItemBar(best.Ability, best.Value))
            {
                ctx.Unused?.Record(witness, best.Value > 0f ? UnusedReason.ItemBar : UnusedReason.NoGain, best.Value);
                return;
            }
            best.Teleport = plan;
            best.Label = $"{(best.Ability.SourceItem != null ? "Item:" : "")}{best.Ability.Name}->a spot " +
                         $"(teleport escape: {bestQuote.Label}{(flashStepEscape ? FlashStepTag(struck, struckValue) : "")}, {plan.Travellers.Count - 1} passengers, " +
                         $"landing risk {exposure:F1}{(provoke > 0f ? $", casting provokes -{provoke:F1}" : "")})";
            candidates.Add(best);
            ctx.Unused?.Score(witness, best.Value);
        }

        /// <summary>
        /// ★ v0.3.70 F4 (author request): an escape a teleport can make that a walk cannot - a safe spot at 60 % and 90 % of
        /// the longest point teleport's range, where the walk's own spot is closer. Each spot still does what the escape is
        /// for (out of the reach, out of the swarm, out of the area: the walk's own test), stays within one move and the
        /// unit's reach of an enemy (it rejoins the fight next turn) and is priced by its own drop chance: the walk's worth
        /// plus how much less likely the unit is to go down there than at the walk's spot. Two native-free spot searches
        /// (12 directions each, FindRetreatPoint) from the most valuable escape; the landing itself is checked as any other.
        /// </summary>
        private static void AddFarEscapes(TacticalContext ctx)
        {
            var unit = ctx.Unit;
            float range = 0f;
            foreach (var teleport in ctx.TeleportAbilities)
                if (teleport.CanTargetPoint) range = Math.Max(range, teleport.GetApproachDistance(null));
            var source = ctx.EscapeQuotes.OrderByDescending(q => q.Gross - q.WalkGivenUp).FirstOrDefault();
            if (source == null || !(range > 0f)) return;
            float walked = HorizontalDistance(unit.Position, source.Point);
            float rejoin = FightReach(ctx);
            // ★ v0.3.70 features review: an Unlimited range is infinite (BlueprintAbility.GetRange); no spot farther than the
            // farthest awake enemy plus the fight reach can rejoin the fight, so the search stays within that.
            float farthest = 0f;
            foreach (var e in ctx.Enemies)
                if (!CombatMath.IsDisabled(e)) farthest = Math.Max(farthest, HorizontalDistance(unit.Position, e.Position));
            range = Math.Min(range, farthest + rejoin);
            if (!(range > 0f) || float.IsInfinity(range)) return;
            float worth = AllyWorth(ctx, unit);
            float atSpot = SpotDrop(ctx, unit, source.Point);
            var holds = source.Holds;
            Func<Vector3, bool> accept = p => (holds == null || holds(p)) && !AoeDangerAnalyzer.IsPositionDangerous(unit, p) &&
                ctx.Enemies.Any(e => !CombatMath.IsDisabled(e) && HorizontalDistance(p, e.Position) <= rejoin);
            foreach (float share in new[] { 0.6f, 0.9f })
            {
                float distance = range * share;
                if (distance < walked + 1.5f || ctx.EscapeQuotes.Count >= MaxEscapeQuotes) continue;
                var point = FindRetreatPoint(ctx, distance, accept, teleports: true);
                if (!point.HasValue) continue;
                float gross = source.Gross + (atSpot - SpotDrop(ctx, unit, point.Value)) * worth;
                if (!(gross > source.Gross)) continue;
                ctx.EscapeQuotes.Add(new EscapeQuote
                {
                    // The walk's key: its value is what this spot must beat too.
                    Key = source.Key, Label = $"{source.Label}, {distance:0} m away", Point = point.Value, Gross = gross,
                    WalkGivenUp = source.WalkGivenUp, Holds = holds
                });
            }
        }

        /// <summary>
        /// ★ v0.3.70 F4: how far from an enemy the unit can still fight next turn: its ranged weapon's reach, else a move and
        /// its melee reach, and at least Close range (casters).
        /// </summary>
        private static float FightReach(TacticalContext ctx)
        {
            var unit = ctx.Unit;
            float move = ctx.MoveRange > 0f ? ctx.MoveRange : unit.CurrentSpeedMps * 3f;
            float reach = Math.Max(move + 2f, CasterApproachRadius + 1f);
            try
            {
                var enemy = ctx.Enemies.FirstOrDefault(e => !CombatMath.IsDisabled(e));
                var est = enemy == null ? null : CombatMath.EstimateWeaponAttack(unit, enemy, false);
                if (est != null) reach = Math.Max(reach, est.IsRanged ? est.Reach : move + est.Reach);
            }
            catch { }
            return reach;
        }

        // This offset is in the delivery coroutine. A unit aim uses the target's facing and both bodies;
        // a point aim uses the point as given. Calling the coroutine would actually start the teleport.
        private static bool TryTeleportAnchor(UnitEntityData caster, TargetWrapper aim, out Vector3 point)
        {
            point = aim.Point;
            var anchor = aim.Unit;
            if (anchor == null) return true;
            if (anchor.View == null || !anchor.State.IsConscious || !caster.IsEnemy(anchor)) return false;
            var offset = caster.View.Corpulence + anchor.View.Corpulence + GameConsts.MinWeaponRange.Meters;
            point += Quaternion.Euler(0f, anchor.Orientation, 0f) * Vector3.forward * offset;
            return true;
        }

        private static List<UnitEntityData> TeleportTravellers(UnitEntityData caster, BlueprintComponent delivery)
        {
            List<UnitEntityData> travellers;
            if (delivery is AbilityCustomDimensionDoor door)
            {
                if (door.Radius.Meters > 0f && (caster.Group == null || caster.Group.Count > MaxTeleportGroup)) return null;
                travellers = DoorTargets?.Invoke(door, new object[] { caster }) as List<UnitEntityData>;
            }
            else travellers = new List<UnitEntityData> { caster };
            if (travellers == null || travellers.Count == 0 || travellers.Count > MaxTeleportTravellers ||
                travellers[0] != caster || DoorMounts == null) return null;

            int count = travellers.Count;
            DoorMounts.Invoke(null, new object[] { travellers });
            // Mounted relocation has its own board/ride state. Keep the native passenger selection and
            // withhold this quote if that pair needs a mount-specific appraisal.
            if (travellers.Count != count) return null;
            foreach (var traveller in travellers)
            {
                if (traveller?.View == null || traveller.RiderPart != null || !traveller.State.IsConscious ||
                    caster.IsEnemy(traveller) || MovingForTeleport(traveller)) return null;
                var action = traveller.Commands?.Standard;
                if (traveller != caster && action?.IsRunning == true && !action.IsActed) return null;
            }
            return travellers;
        }

        /// <summary>
        /// ★ v1.0.6 (audit 2): how far a teleport takes allies along (AbilityCustomDimensionDoor.Radius; 0: its caster alone). Of two
        /// that do the same, the one that takes nobody along is asked first and keeps a tie: the game lists the group form of
        /// Dimension Door before the single one, and it always won.
        /// </summary>
        internal static float TeleportRadius(AbilityData ability) =>
            AbilityProfile.Get(ability)?.TeleportDelivery is AbilityCustomDimensionDoor door ? door.Radius.Meters : 0f;

        /// <summary>
        /// What a landing costs the allies taken along: the danger it puts them in, and a round of a melee fighter's attacks when it
        /// takes one away from every enemy it could hit.
        /// </summary>
        private static float PassengerCost(TacticalContext ctx, TeleportPlan plan)
        {
            float cost = 0f;
            var unit = ctx.Unit;
            for (int i = 1; i < plan.Travellers.Count; i++)
            {
                var ally = plan.Travellers[i];
                float before = StandingDropChance(ctx, ally, plan.Starts[i], unit, plan.Origin);
                float after = StandingDropChance(ctx, ally, plan.Landings[i], unit, plan.Landings[0]);
                cost += Math.Max(0f, after - before) * AllyWorth(ctx, ally) + AttacksLeft(ctx, ally, plan.Starts[i], plan.Landings[i]);
            }
            return cost;
        }

        private static float AttacksLeft(TacticalContext ctx, UnitEntityData ally, Vector3 from, Vector3 to)
        {
            float best = 0f;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy?.View == null || CombatMath.IsDisabled(enemy)) continue;
                var est = HorizontalDistance(from, enemy.Position) > 12f ? null : CombatMath.EstimateWeaponAttack(ally, enemy, true);
                if (est == null || est.IsRanged || HorizontalDistance(from, enemy.Position) > est.Reach) continue;
                if (HorizontalDistance(to, enemy.Position) <= est.Reach) return 0f;
                best = Math.Max(best, DamageValue(enemy, est));
            }
            return best;
        }

        private static bool MovingForTeleport(UnitEntityData unit) =>
            CombatMemory.IsRealTime && unit.View?.MovementAgent?.IsReallyMoving != false;

        /// <summary>
        /// ★ v1.0.4 choices2: where a landing's anchor stands when the unit arrives: where it is, or in real time where its walk ends
        /// (WalkClaim) for a teleport aimed at a point. Null when that is not known: no landing beside a walking enemy was ever
        /// offered in real time, where most enemies walk in the rounds a teleport is for. One aimed at the enemy itself lands before
        /// its face, which turns as it walks.
        /// </summary>
        private static Vector3? TeleportAnchorAt(UnitEntityData anchor, bool aimsAtPoint)
        {
            if (!MovingForTeleport(anchor)) return anchor.Position;
            return aimsAtPoint ? WalkClaim(anchor) : null;
        }

        /// <param name="anchor">The unit the landing must be within <paramref name="reach"/> of; null for an escape.</param>
        /// <param name="keeps">What the landing must keep besides (★ v0.3.70 P1).</param>
        private static TeleportPlan QuoteTeleportLanding(TacticalContext ctx, TargetWrapper aim, BlueprintComponent delivery,
                                                          UnitEntityData anchor, float reach, Func<Vector3, bool> keeps)
        {
            var unit = ctx.Unit;
            var anchorTo = anchor == null ? Vector3.zero : TeleportAnchorAt(anchor, aim.Unit == null);
            if (!anchorTo.HasValue || !TryTeleportAnchor(unit, aim, out var basePoint)) return null;
            var travellers = TeleportTravellers(unit, delivery);
            if (travellers == null) return null;
            var landings = new Vector3[travellers.Count];
            var starts = new Vector3[travellers.Count];
            var radii = new float[travellers.Count];
            for (int i = 0; i < travellers.Count; i++)
            {
                starts[i] = travellers[i].Position;
                landings[i] = starts[i] - unit.Position + basePoint;
                radii[i] = travellers[i].View.Corpulence;
            }
            // Exactly one such call for the chosen aim. Native RelaxPoints performs a world obstacle scan.
            if (delivery is AbilityCustomDimensionDoor)
                FreePlaceSelector.RelaxPoints(landings, radii, travellers.Count, null);

            var plan = new TeleportPlan
            {
                Anchor = anchor, Origin = unit.Position, AnchorAt = anchor?.Position ?? Vector3.zero, AnchorTo = anchorTo.Value,
                AnchorFacing = anchor?.Orientation ?? 0f, AnchorEnemy = anchor != null && unit.IsEnemy(anchor), Keeps = keeps,
                WeaponReach = reach, Delivery = delivery, Frame = Time.frameCount,
                RealTime = CombatMemory.IsRealTime, Travellers = travellers, Starts = starts, Landings = landings,
                Allies = ctx.Allies, Enemies = ctx.Enemies, Downed = ctx.DownedAllies
            };
            return TeleportLandingSafe(unit, plan) ? plan : null;
        }

        private static bool TeleportLandingSafe(UnitEntityData unit, TeleportPlan plan)
        {
            var at = plan.Landings[0];
            var anchor = plan.Anchor;
            var eye = unit.EyePosition - unit.Position;
            if (HorizontalDistance(unit.Position, at) < 0.5f ||
                anchor != null && !UnitCommand.IsUnitCloseEnough(plan.AnchorTo, at, at + eye, plan.WeaponReach, true, 0f) ||
                plan.Keeps != null && !plan.Keeps(at)) return false;

            bool Taken(UnitEntityData by, Vector3 point, float radius)
            {
                if (by == null || by.State.IsDead || plan.Travellers.Contains(by)) return false;
                Vector3 pos = by.Position;
                return Math.Abs(pos.y - point.y) <= SpotRules.SameFloor &&
                    SpotRules.Takes(pos.x, pos.z, by.Corpulence, point.x, point.z, radius);
            }

            for (int i = 0; i < plan.Travellers.Count; i++)
            {
                var traveller = plan.Travellers[i];
                var point = plan.Landings[i];
                if (!ObstacleAnalyzer.IsPointInsideNavMesh(point) ||
                    AbilityCustomDimensionDoor.CheckTargetIsOnDisabledIsland(new TargetWrapper(point)) ||
                    AoeDangerAnalyzer.IsPositionDangerous(traveller, point) ||
                    AoeDangerAnalyzer.EnteringDanger(traveller, point, point, out _) > 0f) return false;
                foreach (var other in plan.Allies)
                    if (Taken(other, point, traveller.Corpulence)) return false;
                foreach (var other in plan.Downed)
                    if (Taken(other, point, traveller.Corpulence)) return false;
                for (int j = 0; j < i; j++)
                {
                    var otherAt = plan.Landings[j];
                    if (Math.Abs(otherAt.y - point.y) <= SpotRules.SameFloor &&
                        SpotRules.Takes(otherAt.x, otherAt.z, plan.Travellers[j].Corpulence, point.x, point.z, traveller.Corpulence))
                        return false;
                }
                foreach (var other in plan.Enemies)
                {
                    if (Taken(other, point, traveller.Corpulence)) return false;
                    if (other == null || CombatMath.IsDisabled(other)) continue;
                    var swarm = CombatMath.SwarmSpaceOf(other);
                    if (swarm != null && CombatMath.SwarmStrikes(other, swarm, traveller, point, null, plan.Allies)) return false;
                }
            }
            return true;
        }

        private static bool ValidateTeleportIssue(UnitEntityData unit, Candidate candidate, out string failure)
        {
            failure = null;
            var plan = candidate.Teleport;
            if (plan == null) return true;
            try
            {
                var ability = candidate.Ability;
                var anchor = plan.Anchor;
                var aim = candidate.Target == null ? new TargetWrapper(candidate.Point.Value) : new TargetWrapper(candidate.Target);
                // Both drivers choose and issue synchronously. Refuse a retained quote from another frame;
                // a fresh decision can make another native projection without an issue-time world scan.
                // ★ v0.3.70 P1: an escape has no anchor; a touch spell's anchor is an ally.
                bool anchorHolds = anchor == null
                    ? candidate.Target == null
                    : anchor.View != null && anchor.Position == plan.AnchorAt &&
                      (aim.Unit == null || anchor.Orientation == plan.AnchorFacing) && TeleportAnchorAt(anchor, aim.Unit == null) == plan.AnchorTo &&
                      !CombatMath.IsDisabled(anchor) && unit.IsEnemy(anchor) == plan.AnchorEnemy && !IsTurnedAlly(anchor);
                if (candidate.Kind == CandidateKind.Ability && !candidate.NeedsMove && !candidate.MoveFirst &&
                    plan.Frame == Time.frameCount && plan.RealTime == CombatMemory.IsRealTime &&
                    unit.Position == plan.Origin && anchorHolds && unit.IsInCombat &&
                    (unit.State.CanMove || !TeleportNeedsWalking(ability)) &&
                    CastOutcome.HeldChargeOf(unit) == null && ArmedRangedSpell(unit) == null &&
                    ability?.Caster?.Unit == unit && ability.IsAvailable && SlotOf(ability) == candidate.Slot &&
                    TeleportSlotAvailable(unit, candidate.Slot) &&
                    ReferenceEquals(AbilityProfile.Get(ability)?.TeleportDelivery, plan.Delivery) &&
                    ability.CanTarget(aim) && InRangeNow(unit, aim.Point, ability.GetApproachDistance(aim.Unit), candidate.NeedLoS))
                {
                    var travellers = TeleportTravellers(unit, plan.Delivery);
                    if (travellers != null && travellers.Count == plan.Travellers.Count)
                    {
                        for (int i = 0; i < travellers.Count; i++)
                            if (travellers[i] != plan.Travellers[i] || travellers[i].Position != plan.Starts[i])
                            {
                                failure = "native teleport travellers changed after the quote";
                                return false;
                            }
                        if (TeleportLandingSafe(unit, plan)) return true;
                    }
                }
            }
            catch (Exception ex) { Main.Verbose($"[Teleport] issue check: {ex.Message}"); }

            failure = "native teleport aim, range, travellers or landing no longer safe";
            return false;
        }
    }
}
