// ★ test1-scoring-fixes: prepare the selected follow-up before a booster can spend a resource on it.
using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private static bool QuickAction(Candidate c) => c.Slot == ActionSlot.Free || c.Slot == ActionSlot.Swift;

        /// <summary>The main action after the existing restraint rule, shared by preparation and spell coupling.</summary>
        private static Candidate FollowUpMain(IReadOnlyList<Candidate> usable, Func<Candidate, bool> isBoost)
        {
            var main = usable.FirstOrDefault(c => !QuickAction(c) && !isBoost(c));
            if (main == null || main.Value < MinMainValue) return null;
            if (main.PureBuff && (main.Slot == ActionSlot.Standard || main.Slot == ActionSlot.FullRound))
            {
                var immediate = usable.FirstOrDefault(c => c != main && !c.PureBuff && !QuickAction(c) &&
                                                           !isBoost(c) && c.Value >= MinMainValue);
                if (immediate != null && !ValueModel.BuffBeatsImmediate(main.Value, immediate.Value)) return immediate;
            }
            return main;
        }

        private static bool WalksBeforeActing(Candidate c) => c.MoveFirst || c.NeedsMove || c.Kind == CandidateKind.Move;

        private static bool RequiresApproachValidation(Candidate c) => WalksBeforeActing(c) ||
            c.Kind == CandidateKind.WeaponAttack && c.FullAttack && c.FullAttackApproach;

        private static bool WeakWeaponFallback(Candidate c) => c.Kind == CandidateKind.WeaponAttack &&
            !c.NeedsMove && !c.MoveFirst && c.Value > 0.05f && c.Target != null && !CombatMath.IsDisabled(c.Target);

        private static List<Candidate> PreflightMainCandidates(TacticalContext ctx, List<Candidate> usable, TurnMemory memory,
                                                              IReadOnlyList<Candidate> scored)
        {
            if (ctx?.Unit == null || !ctx.Unit.IsInCombat) return usable;
            var boosts = new Dictionary<Candidate, bool>();
            bool IsBoost(Candidate c)
            {
                if (!boosts.TryGetValue(c, out bool boost))
                    boosts[c] = boost = c.Kind == CandidateKind.Ability && c.Ability != null &&
                        SpellBoostOf(AbilityProfile.Get(c.Ability), c.Ability, ctx.Unit) != null;
                return boost;
            }
            var failures = new Dictionary<Candidate, string>();
            bool rejectedOffense = false;
            Candidate SelectMain(IReadOnlyList<Candidate> list)
            {
                // Keep the complete eligible list until path feasibility is known. A refused lower-tier spell
                // must expose the higher tier the Progressive policy previously held back. This silent gate uses
                // the candidates' already calculated chances and recipient metadata, without native re-scoring.
                var eligible = ctx.Settings.SpellPolicy == SpellResourcePolicy.Progressive
                    ? ApplyProgressive(ctx, list.ToList(), diagnostics: false) : list;
                // Final selection also allows a weak weapon fallback below MinMainValue. A full routine
                // needing a step must pass the same path check even when it enters through that fallback.
                return FollowUpMain(eligible, IsBoost) ?? eligible.FirstOrDefault(WeakWeaponFallback);
            }
            return SelectedApproachFilter.Apply(usable, SelectMain,
                c => !QuickAction(c) && !IsBoost(c) && RequiresApproachValidation(c),
                c =>
                {
                    try
                    {
                        CommandDispatcher.LastAreaCrossing = null;
                        var command = ApproachCommand(ctx, c, out bool avoidAreas);
                        var counter = c.RiskAt.HasValue ? RealPathCounter(ctx, c) : c.CountPathAttackers;
                        bool ready = CommandDispatcher.CanPrepare(ctx.Unit, command, out string failure,
                            avoidAreas: avoidAreas,
                            fiveFootOnly: ClearSightStepRules.RequiresFiveFootOnlyGuard(
                                IsFiveFootStepKey(c.Key), c.MoveFirst, c.FullAttack, c.FullAttackApproach, CombatMemory.IsRealTime),
                            pathAttackers: counter, pricedAttacks: PricedAttacks(c), pathConstraint: c.PathConstraint,
                            oneMoveWalk: OneMoveWalk(c));
                        if (!ready) failures[c] = failure ?? "approach unavailable";
                        return ready;
                    }
                    catch (Exception ex)
                    {
                        failures[c] = "approach query unavailable: " + ex.GetType().Name;
                        return false;
                    }
                },
                c =>
                {
                    string failure = failures[c];
                    var tooFarEnd = CommandDispatcher.TakeTooFarEnd();
                    var crossing = CommandDispatcher.LastAreaCrossing;
                    CommandDispatcher.LastAreaCrossing = null;
                    rejectedOffense |= IsOffensiveApproach(c);
                    // Retain only the existing real-path risk evidence. A path refusal must not make another
                    // range/action against this target globally unreachable, or survive into a changed frame.
                    if (memory != null && failure.StartsWith(CommandDispatcher.MoreAttacksOfOpportunityFailure) && c.SeenPathAttackers != null)
                        memory.PathAttackers[c.Key] = (c.SeenPathFrom, c.SeenPathAttackers);
                    // ★ v0.6.70 review1: record where a preflight-refused approach path entered a harmful area so
                    // IdleAdvanceCandidates / AddAdvanceCandidate can price [through X] advances immediately (unmounted only).
                    if (failure.StartsWith(CommandDispatcher.WalksIntoAreaFailure) && crossing != null &&
                        crossing.Unit == ctx.Unit && c.Target != null && ctx.Unit.IsEnemy(c.Target) && (c.CheckPath || c.MoveFirst))
                    {
                        CombatMemory.NoteAreaCrossing(ctx.Unit, c.Target, crossing.From, crossing.To);
                        if (crossing.Area != null) CombatMemory.NoteAreaLaneBlock(crossing.Unit, crossing.Area);
                    }
                    // ★ v0.3.29 test 1: farther than this turn's walk-then-act allows - the next decision offers an advance on
                    // it at the refused option's worth, as when the dispatcher refuses the walk (TacticalDriver).
                    // ★ v1.0.3 review5: a ground-aimed burst answers for its anchor enemy (Candidate.Aimed).
                    if (memory != null && c.Aimed != null && failure.Contains(CommandDispatcher.LongerThanOneMoveFailure))
                        memory.NoteTooFar(c.Aimed.UniqueId, c.Value, tooFarEnd);
                    ReportOnce($"preflight|{ctx.Unit.UniqueId}|{CombatMemory.Round}|{c.Key}|{failure}",
                        $"[Approach] {ctx.Unit.CharacterName}: {c.Label} withheld before issue/boost ({failure})");
                },
                omitted => ReportOnce($"preflight-budget|{ctx.Unit.UniqueId}|{CombatMemory.Round}",
                    $"[Approach] {ctx.Unit.CharacterName}: {SelectedApproachFilter.MaxChecks} selected path checks used; " +
                    $"{omitted} unchecked walking options withheld for this decision (not proven unreachable; plain moves kept)"),
                // ★ v0.3.29 test 1: a plain move (an advance, a withdrawal) spends nothing first; the dispatcher checks its walk.
                c => c.Kind == CandidateKind.Move && !c.NeedsMove && !c.MoveFirst,
                hasUsefulAction: list => list.Any(c => QuickAction(c) && c.Value >= QuickBar(c)) ||
                    SelectMain(list) != null || PureMagePolicy.IsActive(ctx.Settings) && list.Any(PureMageCantripFallback),
                idleFallback: () =>
                {
                    if (!rejectedOffense) return Enumerable.Empty<Candidate>();
                    try { return IdleAdvanceCandidates(ctx, scored, memory); }
                    catch (Exception ex)
                    {
                        Main.Error($"[Approach] {ctx.Unit.CharacterName}: advance recovery unavailable: {ex.Message}");
                        return Enumerable.Empty<Candidate>(); // retain the already-filtered plans on a recovery error
                    }
                },
                // ★ v1.0.3 (v1.0.2 log, session 2, fight with the Corpulent Spectres): an advance refused only because its real
                // walk provokes is priced again with those attacks by the recovery (RepriceRealPaths), as the next decision
                // would. It is then another plan, not the refused one: dropping it by its key left a turn-based unit with
                // nothing to do for the rest of its turn, round after round.
                recoveryKey: c => failures.TryGetValue(c, out string why) && c.SeenPathAttackers != null &&
                                  why.StartsWith(CommandDispatcher.MoreAttacksOfOpportunityFailure) ? null : PlainMoveRecoveryKey(c));
        }

        private static string PlainMoveRecoveryKey(Candidate c) =>
            c.Kind == CandidateKind.Move && !c.NeedsMove && !c.MoveFirst ? c.Key : null;

        private static bool IsOffensiveApproach(Candidate c) =>
            c.Offensive && c.Kind != CandidateKind.Move && RequiresApproachValidation(c);

        private static bool CanOfferIdleAdvance(TacticalContext ctx) =>
            (ctx.HasMove || ctx.HasStandard) && ctx.Permissions.CanWalk && !ctx.NoMovementLeft && !ctx.StepTaken &&
            !ctx.Permissions.MovementOnly && (ctx.PureMageWeapon || ctx.TooFarSpots.Count > 0);

        private static bool WaitingForInPlaceAttack(bool realTime, IReadOnlyList<Candidate> scored) =>
            realTime && scored.Any(c => AttacksFromHere(c) && !RequiresApproachValidation(c));

        private static IEnumerable<Candidate> IdleAdvanceCandidates(TacticalContext ctx, IReadOnlyList<Candidate> scored,
                                                                    TurnMemory memory)
        {
            if (!CanOfferIdleAdvance(ctx) || WaitingForInPlaceAttack(CombatMemory.IsRealTime, scored))
            {
                IdleAdvanceNote(ctx, "movement/action/policy or pending in-place attack gate");
                return Enumerable.Empty<Candidate>();
            }
            var advances = new List<Candidate>();
            bool rangedStyle = PrefersBackline(ctx);
            if (ctx.PureMageWeapon) AddClosingCandidates(ctx, advances, rangedStyle);
            // ★ v0.5.50 review (review4 log, turn-based fight 2): this decision's preflight refused the walk-then-act on a
            // target as longer than one move (TurnMemory.TooFar) - the advance on it is worth a share of that refused option,
            // as the next decision would offer. Seelah, Camellia and the Bandit ended full turns idle against 7-11 enemies.
            // Bounded by the preflight's own three checks; one advance per target, the better of the two kept.
            AddTooFarAdvances(ctx, advances, rangedStyle, null);
            advances = advances.GroupBy(c => c.Key).Select(g => g.OrderByDescending(c => c.Value).First()).ToList();
            RepriceRealPaths(ctx, advances, memory);
            // ★ v1.0.3: nothing else is left to do, so a summoned creature risks little of its worth by walking on: standing
            // idle it would not earn it either. Schir, Nabasu and the Incubi stood behind the front line for eight rounds with
            // Hold Person and Hideous Laughter in hand, a step out of range of the last caster.
            if (IsSummon(ctx.Unit))
                foreach (var c in advances)
                    if (c.Risk != null && c.Risk.Area == null)
                    {
                        float relief = ValueModel.IdleSummonRelief(c.Risk.Cost, c.Risk.LeavesAllies);
                        if (relief < 0.05f) continue;
                        c.Value += relief;
                        c.Label += $" [idle summon +{relief:0.0}]";
                    }
            // A plain move spends nothing before issue; keep the ordinary gates and dispatcher route/hazard checks.
            // Do not re-run all movement generation, main preparation, marks, spells or the entire decision.
            var usable = advances.Where(c => c.Kind == CandidateKind.Move && !c.NeedsMove && !c.MoveFirst &&
                PureMageAllows(ctx, c) && c.Value > 0f && Affordable(ctx, c) && !memory.Failed.Contains(c.Key) &&
                !SilentlyFailing(ctx, c) && !PolicyBlocks(ctx, c) && !PointlessAgainstHelpless(ctx, c, false))
                .OrderByDescending(c => c.Value).ToList();
            if (usable.Count > 0)
                ReportOnce($"idle-advance|{ctx.Unit.UniqueId}|{CombatMemory.Round}",
                    $"[Approach] {ctx.Unit.CharacterName}: rejected approaches left no useful action; " +
                    $"{usable.Count} plain advance options priced (walk checked at issue)");
            else IdleAdvanceNote(ctx, advances.Count == 0 ? "no closing candidate" : "closing candidates failed ordinary value/policy guards");
            return usable;
        }

        private static void IdleAdvanceNote(TacticalContext ctx, string reason)
        {
            if (!Main.VerboseOn) return;
            ReportOnce($"idle-advance-empty|{CombatMemory.Fight}|{ctx.Unit.UniqueId}|{reason}",
                () => $"[Approach] {ctx.Unit.CharacterName}: idle advance unavailable ({reason}); " +
                    $"move={ctx.HasMove}, standard={ctx.HasStandard}, walk={ctx.Permissions.CanWalk}, " +
                    $"no movement={ctx.NoMovementLeft}, stepped={ctx.StepTaken}, move only={ctx.Permissions.MovementOnly}, " +
                    $"weapon allowed={ctx.PureMageWeapon}, move range={ctx.MoveRange:0.##}m; " +
                    $"ranged weapon={ctx.HasRangedWeapon}, range preference={ctx.Settings.RangePreference}, role={ctx.Settings.Role}, " +
                    $"unreachable memory entries={ctx.Unreachable.Count}; existing state only, no extra path query");
        }

        /// <summary>Throwaway command matching Execute's approach/reach settings; never queued or retained.</summary>
        private static UnitCommand ApproachCommand(TacticalContext ctx, Candidate c, out bool avoidAreas)
        {
            avoidAreas = c.CheckPath;
            if (c.MoveFirst && c.MovePoint.HasValue)
            {
                avoidAreas = true;
                return new UnitMoveTo(c.MovePoint.Value, c.ApproachRadius > 0f ? c.ApproachRadius : 0.3f);
            }
            if (c.Kind == CandidateKind.WeaponAttack)
            {
                var attack = new UnitAttack(c.Target);
                SetAttackFlags(attack, c.FullAttack, CombatMemory.IsRealTime, PureMagePolicy.IsActive(ctx.Settings));
                return attack;
            }
            if (c.Kind == CandidateKind.Ability && c.Ability != null)
            {
                if (TouchApproachFirst(c))
                    return new UnitMoveTo(c.Target.Position, c.Ability.GetApproachDistance(c.Target) * 0.8f);
                var aim = c.Target != null ? new TargetWrapper(c.Target) : new TargetWrapper(c.Point ?? ctx.Unit.Position);
                // ★ m4b review (limit): a Reach rod's cast approaches as the probe does (the rod is not on yet).
                return new UnitUseAbility(ReachRodCast(c) && c.RodProbe != null ? c.RodProbe : c.Ability, aim);
            }
            if (c.Kind == CandidateKind.Move)
                return new UnitMoveTo(c.Point ?? ctx.Unit.Position, c.ApproachRadius) { NeedLoS = c.NeedLoS };
            throw new InvalidOperationException("no movement command for this candidate");
        }

        private static bool TouchFromHere(TacticalContext ctx, AbilityData ability, UnitEntityData target, float range, bool needLos)
        {
            // ★ coverage2 review (docs/COVERAGE2_REVIEW.md, finding 2): real time, a walk to deliver this touch to this
            // recipient has just ended in the game's reach (RealTimeTactics.ShouldEndArrivedWalk). The recipient has moved a
            // step out of it since; walking again chased it round in circles. Cast from here instead: the game queues the
            // touch's own delivery after the cast, which walks the last step (UnitUseAbility, StickyTouch). Only within one
            // 5-foot step beyond the reach, by the game's own distance and sight test, and only right after that walk.
            if (!CombatMemory.IsRealTime || ability?.Blueprint?.StickyTouch == null || ability.StickyTouch != null || target == null)
                return false;
            try
            {
                if (!SpellDelivery.IsPhysicalTouch(ability) || !CombatMemory.TouchJustArrived(ctx.Unit, ability.Blueprint, target))
                    return false;
                if (!InRangeNow(ctx.Unit, target.Position, range + CombatMemory.TouchArrivalSlackMeters, needLos)) return false;
                ReportOnce($"touch-from-here|{CombatMemory.Fight}|{ctx.Unit.UniqueId}|{target.UniqueId}",
                    () => $"[Walk] {ctx.Unit.CharacterName}: casts {ability.Name} on {target.CharacterName} from here - its walk " +
                          $"ended in reach and {target.CharacterName} has stepped out of it since; the touch's own delivery " +
                          "walks the last step (first per fight and recipient)");
                return true;
            }
            catch { return false; }
        }

        private static bool TouchApproachFirst(Candidate c) => c.NeedsMove && c.Target != null && c.Ability != null &&
            (c.Ability.PotionForOther || c.Ability.StickyTouch == null && c.Ability.Blueprint.StickyTouch != null &&
             SpellDelivery.IsPhysicalTouch(c.Ability) && !ReachRodCast(c));

        /// <summary>
        /// ★ m4b review (limit): a cast priced with a Reach rod. With the rod on, the game casts the touch as a ray
        /// (SpellDelivery.IsPhysicalTouch: not with Reach) and approaches to the reached range (AbilityData.GetApproachDistance
        /// reads the rod), so it walks and casts in one command - the rod goes on before it.
        /// </summary>
        private static bool ReachRodCast(Candidate c) => c.RodRequired && (c.RodMetamagic & Metamagic.Reach) != 0;
    }
}
