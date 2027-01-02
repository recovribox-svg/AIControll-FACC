// ★ v0.3.14: the parts of driving the tactical engine that both combat modes share.
//
// Turn-based (Core/TurnBased/TurnBasedController) and real time (RealTimeTactics below) both decide one action at a
// time with TacticalEngine.Decide and issue it with TacticalEngine.Execute. What they share is learning from the
// previous command (an option that did nothing is not picked again this round) and the attempt loop when the
// dispatcher refuses an option. The waiting differs: turn-based waits inside the game's turn, real time waits for the
// unit's command slots to empty and its action cooldowns to run out (RealTimeController).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.Controllers.Units;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class TacticalDriver
    {
        /// <summary>Candidates tried per decision when the dispatcher rejects one (e.g. no path).</summary>
        public const int MaxAttemptsPerDecision = 3;

        /// <summary>
        /// Learn from the previous command: if it ended without acting (interrupted, no path, target gone), do not pick
        /// the same option again this round. Moved unchanged from TurnBasedController (v0.3.1-v0.3.10 rules).
        /// </summary>
        public static void LearnFromLastCommand(UnitEntityData unit, TurnMemory memory, string logTag)
        {
            if (memory.LastCommand == null) return;
            var last = memory.LastCommand;
            bool isMove = memory.LastKind == CandidateKind.Move;
            float moved = Vector3.Distance(unit.Position, memory.LastIssuePosition);
            string notActed = null;
            // ★ v0.3.10: a move that went nowhere failed, whatever the command reports (an interrupted UnitMoveTo
            // can count as acted): Albedo issued 'Advance->Dretch' fifteen times without moving.
            if (isMove && moved < 0.1f)
                notActed = $"moved nowhere ({last.Result})";
            else if (!last.IsActed)
            {
                // ★ v0.3.2: a move that was cut short (its move action ran out) still made progress; the next
                // decision may continue with the standard action. v0.3.1 ended Albedo's turn after 8.9 m.
                if (!(isMove && moved >= 1f))
                    notActed = $"ended without acting ({last.Result})";
            }
            else if (!last.IsStarted && !isMove)
                // ★ v0.3.1: UnitCommandController.TickCommandTurnBased force-finishes an approaching command whose
                // unit stopped moving (or that has no action left) as "Success" - IsActed, but never started.
                // Albedo repeated 'Move+Attack->Dretch' (0.7 m, no attack) four times. Moves are finished that
                // way when they arrive (5-foot step), so this only applies to attacks and abilities.
                notActed = $"was force-finished before it started ({last.Result})";
            else if (!last.IsIgnoreCooldown && !ActionWasSpent(unit, memory.LastSlot))
                // Commands with IsIgnoreCooldown legitimately spend no action (sticky touch, spell combat...).
                notActed = $"ended ({last.Result}) but its {memory.LastSlot} action is still unused";

            if (notActed != null && memory.LastCandidateKey != null)
            {
                memory.Failed.Add(memory.LastCandidateKey);
                Main.Log($"{logTag} {unit.CharacterName}: '{memory.LastCandidateKey}' {notActed} - not retrying this turn");
            }
            memory.LastCommand = null;
            memory.LastCandidateKey = null;
        }

        /// <summary>Remember what was issued, so the next decision can learn from how it ended.</summary>
        public static void RecordIssued(UnitEntityData unit, TurnMemory memory, Candidate candidate,
                                        Kingmaker.UnitLogic.Commands.Base.UnitCommand command)
        {
            memory.LastCommand = command;
            memory.LastCandidateKey = candidate.Key;
            memory.LastSlot = IssuedSlot(candidate.Slot, command);
            memory.LastKind = candidate.Kind;
            memory.LastIssuePosition = unit.Position;
            if (candidate.ForeseenEscape) TacticalEngine.NoteEscapeIssued(unit);   // ★ v1.0.8
        }

        /// <summary>A rejected option: not tried again this round, and its enemy is unreachable when no path got there.</summary>
        public static void RecordRejected(TurnMemory memory, Candidate candidate, string failure)
        {
            // ★ user-ability-blacklist: refused by the "Abilities AI must not use" lists - not a failed option, an unreachable
            // target or a path to learn from (the next decision does not offer it; unblocking restores it at once).
            if (!UserAbilityRules.CountsAsFailure(failure)) return;
            // ★ v0.3.20 (test8): the game's walk provokes more attacks of opportunity than the straight line it was priced
            // on - priced again with them on the next decision, not dropped (TacticalEngine.RepriceRealPaths). Refused a
            // second time, it is dropped for the turn like any other.
            if (failure != null && failure.StartsWith(GameInterface.CommandDispatcher.MoreAttacksOfOpportunityFailure) &&
                candidate.SeenPathAttackers != null && !memory.PathAttackers.ContainsKey(candidate.Key))
            {
                memory.PathAttackers[candidate.Key] = (candidate.SeenPathFrom, candidate.SeenPathAttackers);
                return;
            }
            memory.Failed.Add(candidate.Key);
            // ★ v0.3.18 (test11): another direction for the next 5-foot step (TacticalEngine.AddMovementCandidates).
            if (TacticalEngine.IsFiveFootStepKey(candidate.Key) && candidate.Point.HasValue) memory.RefusedSteps.Add(candidate.Point.Value);
            // ★ v0.3.11: no path gets within reach of this enemy: an advance towards it this turn is wasted
            // (Albedo spent his 5-foot step walking 1.6 m towards an archer he could not reach, three rounds running).
            // ★ v0.3.20: also when the path ends in range without sight (it read "0.0m short" until 0.3.20-test2).
            // ★ burst aim: a ground-aimed burst answers for its anchor enemy (Candidate.Aimed).
            var aimed = candidate.Aimed;
            if (aimed != null && failure != null &&
                (failure.StartsWith(GameInterface.CommandDispatcher.OutOfReachFailure) ||
                 failure.StartsWith(GameInterface.CommandDispatcher.NoSightAtPathEndFailure)))
                memory.Unreachable.Add(aimed.UniqueId);
            // ★ v0.3.20 (test3): the target is farther than this turn's walk-then-act allows - an advance towards it is
            // offered next to whatever can be done from here (TacticalEngine.AddMovementCandidates).
            if (aimed != null && failure != null && failure.Contains(GameInterface.CommandDispatcher.LongerThanOneMoveFailure))
                memory.NoteTooFar(aimed.UniqueId, candidate.Value, GameInterface.CommandDispatcher.TakeTooFarEnd());
        }

        /// <summary>
        /// ★ v0.9.0 M4.1: the action the issued cast really takes. A quickened spell (a Quicken rod, a next-spell boost)
        /// takes a swift action, and a mythic ability can take a move action (AbilityData.RuntimeActionType): the standard
        /// action it was priced on stays unused, which is no failure.
        /// </summary>
        internal static ActionSlot IssuedSlot(ActionSlot priced, Kingmaker.UnitLogic.Commands.Base.UnitCommand command)
        {
            if (priced != ActionSlot.Standard || !(command is Kingmaker.UnitLogic.Commands.UnitUseAbility)) return priced;
            switch (command.Type)
            {
                case Kingmaker.UnitLogic.Commands.Base.UnitCommand.CommandType.Swift: return ActionSlot.Swift;
                case Kingmaker.UnitLogic.Commands.Base.UnitCommand.CommandType.Move: return ActionSlot.Move;
                default: return priced;
            }
        }

        /// <summary>Did the command that just ended use the action it was chosen for?</summary>
        private static bool ActionWasSpent(UnitEntityData unit, ActionSlot slot)
        {
            try
            {
                switch (slot)
                {
                    case ActionSlot.Standard:
                    case ActionSlot.FullRound:
                        return !unit.HasStandardAction();
                    case ActionSlot.Swift:
                        return !unit.HasSwiftAction();
                    default:
                        return true; // free actions, and moves (a move may legitimately leave movement unused)
                }
            }
            catch
            {
                return true;
            }
        }
    }

    /// <summary>
    /// ★ v0.3.14: real-time combat driven by the turn-based tactical engine.
    ///
    /// The real-time engine (UnifiedDecisionEngine) scored options as a geometric mean of a dozen 0..1 factors, where an
    /// option with no effect but no downside won: in the 0.3.14 test every real-time action of Lann, Aeiluvetar and
    /// Orvath was "Aid Another" (a melee-range action), so the ranged characters ran into melee, and not one weapon
    /// attack was chosen. The tactical engine values every option in damage-equivalent points with the game's rules
    /// and has been tuned on many turn-based fights. In real time its "actions left" are the game's real-time action
    /// cooldowns (UnitEntityData.HasStandardAction etc. read UnitCombatState.Cooldown), there is no 5-foot step, and a
    /// "round" is six seconds of combat (CombatMemory.Round).
    /// </summary>
    public static class RealTimeTactics
    {
        private sealed class IssueState
        {
            public int Hp;
            /// <summary>★ v0.3.18: the harmful areas the unit stood in when the command was chosen (unique ids).</summary>
            public HashSet<string> Areas;
            /// <summary>
            /// ★ v0.3.18 (test11): the option already counted on walking through harmful areas - a walk out of one ("Leave
            /// Stinking Cloud"), an advance or withdrawal priced with the areas on its way, an attack priced "[into ...]".
            /// Re-deciding when it enters them threw away walks it had chosen with that cost in mind: two leave-walks
            /// dropped part-way (after 1.6 m and 6 m), Seelah then took a Move+Attack and was nauseated.
            /// </summary>
            public bool AreasPriced;
            /// <summary>★ v0.3.19 (test2): the option the command came from (a stuck command is learnt from by it).</summary>
            public string Key;
            // A separate walk has not attempted this cast. Keep the real follow-up with its live command only,
            // so cancelling a walk which already arrived cannot blacklist the still-unattempted spell.
            public Kingmaker.UnitLogic.Abilities.AbilityData FollowUpAbility;
            public Kingmaker.Utility.TargetWrapper FollowUpAim;
            /// <summary>★ v0.3.29 test 4: a walk to a free side of this enemy, to attack it (TacticalEngine.Spots.cs).</summary>
            public UnitEntityData FollowUpAttack;
            /// <summary>★ v0.3.29 test 5: game seconds since the walk has been arrived by the game's own test (-1: not yet).</summary>
            public double ArrivedAt = -1d;
            /// <summary>★ v1.0.3 review4: the enemy the option was for (a walk into the crowd round it that got stuck).</summary>
            public UnitEntityData Enemy;
            /// <summary>★ v0.3.29 test 6: where the unit stood when the command was issued (a walk that got nowhere).</summary>
            public Vector3 From;
            /// <summary>
            /// ★ v0.3.27 (0.3.26 log): a walk to a target (an attack, a cast, an approach or advance) - one an enemy the
            /// option did not count can get in the way of (<see cref="ShouldReplanOnNewThreat"/>). Withdrawals and walks out
            /// of areas are not: they are walks away.
            /// </summary>
            public bool WatchesWay;
            /// <summary>
            /// ★ v0.3.70 features3 review: the command already answers a loss of HP - a heal of the unit itself, or a walk away
            /// (a withdrawal, a walk out of an area or a swarm). <see cref="ShouldReplanAfterDamage"/> leaves it running:
            /// re-deciding is what that rule is for, and it would pick the same answer later.
            /// </summary>
            public bool AnswersHpLoss;
            /// <summary>
            /// ★ v0.3.70 features3 review (author-approved): the command provokes attacks of opportunity from an enemy that
            /// threatens the unit (TacticalEngine.ProvokesWhenThreatened): a newcomer doing so before it starts is decided
            /// again (<see cref="ShouldReplanOnNewThreat"/>).
            /// </summary>
            public bool ProvokesIfThreatened;
            /// <summary>★ v1.0.7: chosen from where the unit stood: no walk was priced (<see cref="ShouldReplanOnChase"/>).</summary>
            public bool InPlace;
            /// <summary>★ v0.3.27: the enemies in the fight, and those engaging the unit, when the option was chosen.</summary>
            public HashSet<string> Enemies;
            public HashSet<string> Engagers;
            /// <summary>★ v1.0.8: melee enemies going for the unit when the option was chosen, for a unit that can teleport away
            /// (-1: not watched), and the game second of the next look.</summary>
            public int Converging = -1;
            public double NextLook;
        }

        /// <summary>★ v0.3.27: the enemies in the fight the engine can see (TacticalEngine's context reads the same).</summary>
        private static IEnumerable<UnitEntityData> EnemiesInFight(UnitEntityData unit)
        {
            foreach (var other in Kingmaker.Game.Instance.State.Units)
            {
                var state = other?.Descriptor?.State;
                if (state == null || state.IsDead || !state.IsConscious) continue;
                if (!(other.CombatState?.IsInCombat ?? false) || !unit.IsEnemy(other)) continue;
                if (other.InStealthFor(unit.Group)) continue;
                yield return other;
            }
        }

        private static HashSet<string> EngagersOf(UnitEntityData unit)
        {
            var ids = new HashSet<string>();
            try
            {
                foreach (var enemy in unit.CombatState.EngagedBy)
                    if (enemy != null) ids.Add(enemy.UniqueId);
            }
            catch { }
            return ids;
        }

        private static HashSet<string> AreasAround(UnitEntityData unit)
        {
            var ids = new HashSet<string>();
            try
            {
                // ★ v1.0.6: not one that came along with an enemy (a gaze, a stench): it is where the enemy is, and dropping the
                // waiting cast for it 13 times in one playtest only lost the cast.
                foreach (var area in Analysis.AoeDangerAnalyzer.InsideDanger(unit).Areas)
                    if (area != null && Analysis.AoeDangerAnalyzer.WalkingBearer(unit, area) == null) ids.Add(area.UniqueId);
            }
            catch { }
            return ids;
        }

        /// <summary>
        /// ★ v0.3.18 (docs/AI_TUNING_AUDIT.md B8): one of the unit's commands that the engine issued has not started, and
        /// the unit now stands in a harmful area it was not in when that command was chosen (a Stinking Cloud cast on it
        /// while it waited for its action cooldown). The engine decides again - whether to leave (its "Leave area" option
        /// keeps a target in reach and prices attacks of opportunity) or to act from where it stands. Once per area and
        /// command. The old pre-engine escape (RealTimeController) ran whenever the summed danger was 0.5 or more, with no
        /// target kept and no attacks of opportunity priced; it is kept for the old engine only.
        /// </summary>
        public static bool ShouldReplanInArea(UnitEntityData unit, out string why)
        {
            why = null;
            try
            {
                HashSet<string> now = null;
                foreach (var command in unit.Commands.Raw)
                {
                    if (command == null || command.IsStarted || command.IsFinished) continue;
                    if (!IssuedAtHp.TryGetValue(command, out var issued)) continue;
                    now = now ?? AreasAround(unit);
                    if (now.Count == 0) return false;
                    if (issued.AreasPriced) continue;
                    if (issued.Areas != null && now.IsSubsetOf(issued.Areas)) continue;
                    issued.Areas = now;
                    // ★ v0.3.70 features3 review: decided again, not failed - the option stays open (Reconsider).
                    Reconsider(unit, command);
                    why = $"now in a harmful area while '{command.GetType().Name}' waited to start";
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// ★ v1.0.7: an action chosen without a walk is following a target that has walked off (RealTimeReplanRules.ReplanForChase).
        /// </summary>
        public static bool ShouldReplanOnChase(UnitEntityData unit, out string why)
        {
            why = null;
            try
            {
                foreach (var command in unit.Commands.Raw)
                {
                    if (command == null || command.IsStarted || command.IsFinished || command.TargetUnit == null) continue;
                    if (!IssuedAtHp.TryGetValue(command, out var issued) || !issued.InPlace) continue;
                    float walked = TacticalEngine.HorizontalDistance(unit.Position, issued.From);
                    float left = TacticalEngine.HorizontalDistance(unit.Position, command.ApproachPoint) - Math.Max(0f, command.ApproachRadius);
                    if (!RealTimeReplanRules.ReplanForChase(issued.InPlace, command.IsStarted, walked, left)) continue;
                    Reconsider(unit, command);
                    why = $"{command.TargetUnit.CharacterName} walked off: {walked:0.0} m after it already, {left:0.0} m to go, and the action was " +
                          "chosen from where it stood";
                    return true;
                }
            }
            catch (Exception ex) { Main.Verbose($"[RT-Tactics] {unit.CharacterName}: chase check: {ex.Message}"); }
            return false;
        }

        /// <summary>
        /// ★ v0.3.27 (0.3.26 log, author-approved): a walk to a target that has not arrived yet, and an enemy the option did
        /// not count is now in its way - it engages the unit on the way (not at the destination: that is the fight the walk
        /// was for), or it joined the fight since and can step into the rest of the walk (the interception rule,
        /// TacticalEngine.CanInterceptWalk). The engine decides again with it counted: walking on past it provokes, and
        /// fighting it may be worth more. Once per command; a walk chosen again counts the newcomer and is not re-decided
        /// for it. Real-time fight 8: Seelah chose a Move+Attack on a Corrupted Mongrel Ranger 9.6 m away while only two
        /// enemies were in the fight; a Plagued Wolf (spawned by another mod as the fight began) joined, bit at her, and
        /// she walked on - its attack of opportunity was a critical hit for 25, it tripped her, and she went down.
        /// </summary>
        public static bool ShouldReplanOnNewThreat(UnitEntityData unit, out string why)
        {
            why = null;
            try
            {
                foreach (var command in unit.Commands.Raw)
                {
                    if (command == null || command.IsStarted || command.IsFinished) continue;
                    if (!IssuedAtHp.TryGetValue(command, out var issued) || !issued.WatchesWay) continue;
                    var to = command.ApproachPoint;
                    float left = TacticalEngine.HorizontalDistance(unit.Position, to) - Math.Max(0f, command.ApproachRadius);
                    if (left <= 0.5f)
                    {
                        // Arrived: what is there was the option's to price - unless the action provokes and an enemy that
                        // did not threaten the unit when it was chosen does now (author-approved, features3 review).
                        if (issued.ProvokesIfThreatened && NewThreatener(unit, issued) is UnitEntityData threat)
                        {
                            Reconsider(unit, command);
                            why = $"{threat.CharacterName} now threatens it and '{command.GetType().Name}' would provoke " +
                                  "(not counted when it was chosen)";
                            return true;
                        }
                        continue;
                    }
                    var target = command.TargetUnit;

                    foreach (var enemy in unit.CombatState.EngagedBy)
                    {
                        if (enemy == null || enemy == target || !enemy.Descriptor.State.IsConscious) continue;
                        if (issued.Engagers != null && issued.Engagers.Contains(enemy.UniqueId)) continue;
                        // Within reach of the destination (with a little slack for the last steps): the fight there.
                        // ★ v0.3.29 test 2 (author-approved, R1): unless the unit can hit it back from where it is, short of
                        // the target it walks to - then the engine weighs that fight here (no walk, no attack of opportunity)
                        // against walking on. Seelah walked past Corrupted Mongrels standing round the Medium Earth Elemental
                        // and went down to a mongrel's 5 and the slam's 14 before she swung (v0.3.28 test 15, real-time fight 1).
                        float reach = TacticalEngine.InterceptReach(enemy, unit);
                        bool atDestination = reach >= 0f && TacticalEngine.HorizontalDistance(enemy.Position, to) <= reach + 1.5f;
                        bool answers = TacticalEngine.CanHitBack(unit, enemy);
                        if (atDestination && !answers) continue;
                        Reconsider(unit, command);
                        why = $"{enemy.CharacterName} engages it on the way, {left:0.0} m short of its target (not counted when the walk was chosen" +
                              (atDestination ? "; it can hit back from here" : "") + ")";
                        return true;
                    }

                    float walkSeconds = left / Math.Max(0.5f, unit.CurrentSpeedMps);
                    if (walkSeconds <= 0.5f || issued.Enemies == null) continue;
                    foreach (var enemy in EnemiesInFight(unit))
                    {
                        if (enemy == target || issued.Enemies.Contains(enemy.UniqueId)) continue;
                        if (!TacticalEngine.CanInterceptWalk(enemy, unit, unit.Position, to, walkSeconds)) continue;
                        Reconsider(unit, command);
                        why = $"{enemy.CharacterName} joined the fight and can get in its way, {left:0.0} m short of its target";
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[RT-Tactics] {unit.CharacterName}: new-threat check: {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// ★ v0.3.70 features3 review (author-approved): an enemy engaging the unit now that did not when the command was
        /// chosen, and that can make an attack of opportunity on it (the game's own simulated check, as the provoke price
        /// uses). Null when there is none.
        /// </summary>
        private static UnitEntityData NewThreatener(UnitEntityData unit, IssueState issued)
        {
            foreach (var enemy in unit.CombatState.EngagedBy)
            {
                if (enemy == null || !enemy.Descriptor.State.IsConscious || !unit.IsEnemy(enemy)) continue;
                bool counted = issued.Engagers != null && issued.Engagers.Contains(enemy.UniqueId);
                bool canAttack;
                try { canAttack = enemy.CombatState.AttackOfOpportunity(unit, tricksterAttack: false, simulate: true); }
                catch { canAttack = false; }
                if (RealTimeReplanRules.ReplanForProvoke(issued.ProvokesIfThreatened, started: false, threatenedNow: true, counted, canAttack))
                    return enemy;
            }
            return null;
        }

        /// <summary>
        /// ★ v1.0.8 (author request: anticipatory teleports): melee enemies turned on a caster or archer that can teleport away while its
        /// action has not started (the surprise round, a cooldown, a walk). Orvath's Grease waited 2.2 s in fight 18 of the
        /// v1.0.7 log and the next decision came at 15 % HP. Four looks a second at most, and once per command.
        /// </summary>
        public static bool ShouldReplanOnConvergence(UnitEntityData unit, out string why)
        {
            why = null;
            if (!TacticalEngine.CanEscape(unit)) return false;
            try
            {
                foreach (var command in unit.Commands.Raw)
                {
                    if (command == null || command.IsStarted || command.IsFinished) continue;
                    if (!IssuedAtHp.TryGetValue(command, out var issued) || issued.Converging < 0 || issued.AnswersHpLoss) continue;
                    double now = Kingmaker.Game.Instance.TimeController.GameTime.TotalSeconds;
                    if (now < issued.NextLook) continue;
                    issued.NextLook = now + 0.25d;
                    int count = TacticalEngine.Converging(unit, true, out float strongest);
                    if (!AnticipationRules.DecideAgain(issued.Converging, count, strongest, CombatMath.HpBeforeDown(unit))) continue;
                    int then = issued.Converging;
                    Reconsider(unit, command);
                    why = $"{count} melee {(count == 1 ? "enemy is" : "enemies are")} going for it ({then} when '{command.GetType().Name}' was chosen) " +
                          "and it can teleport away";
                    return true;
                }
            }
            catch (Exception ex) { Main.Verbose($"[RT-Tactics] {unit.CharacterName}: convergence check: {ex.Message}"); }
            return false;
        }

        /// <summary>
        /// ★ v0.3.27: the walk is dropped to be decided again, not because it failed: its option stays open (the next
        /// decision learns nothing from the interrupted command), priced now with the newcomer.
        /// </summary>
        private static void Reconsider(UnitEntityData unit, Kingmaker.UnitLogic.Commands.Base.UnitCommand command)
        {
            IssuedAtHp.Remove(command);
            var memory = CombatMemory.ForTurn(unit);
            if (memory.LastCommand != command) return;
            memory.LastCommand = null;
            memory.LastCandidateKey = null;
        }

        /// <summary>
        /// ★ v0.3.70 features3 review: the controller drops every command that has not started to decide again (any of the
        /// re-decision rules above). None of them failed, so none is learnt from - also one dropped alongside the command a
        /// rule looked at.
        /// </summary>
        public static void ReconsiderPending(UnitEntityData unit)
        {
            try
            {
                foreach (var command in unit.Commands.Raw)
                    if (command != null && !command.IsStarted && !command.IsFinished && command.IsInterruptible && !command.Cutscene)
                        Reconsider(unit, command);
            }
            catch (Exception ex) { Main.Verbose($"[RT-Tactics] {unit.CharacterName}: reconsider: {ex.Message}"); }
        }

        /// <summary>★ v0.3.70 features3 review: the option heals the unit itself, or walks it away (no target, no ability).</summary>
        private static bool AnswersHpLoss(UnitEntityData unit, Candidate candidate)
        {
            bool walksAway = candidate.Kind == CandidateKind.Move && candidate.Target == null && candidate.Ability == null;
            bool healsItself = false;
            if (!walksAway && candidate.Ability != null && candidate.Target == unit)
            {
                try
                {
                    var profile = AbilityProfile.Get(candidate.Ability);
                    healsItself = profile != null && (profile.Heals.Count > 0 || profile.CasterHeals.Count > 0);
                }
                catch { }
            }
            // ★ v1.0.8: and a teleport away from a burst that is coming.
            return RealTimeReplanRules.KeepsAfterDamage(healsItself, walksAway || candidate.ForeseenEscape);
        }

        /// <summary>
        /// ★ v0.3.18 (C3): the controller cancelled a command that did not start (stuck). When it is the one the engine
        /// issued last, that option is not chosen again this round, and an enemy it could not get to is not advanced on
        /// either (the same as a turn-based option that did nothing). It went to a tracker only the old engine reads.
        /// </summary>
        public static void RecordStuck(UnitEntityData unit, Kingmaker.UnitLogic.Commands.Base.UnitCommand command, bool targetProblem,
                                       bool pathFallsShort = false, bool walkGotNowhere = false)
        {
            try
            {
                // ★ v0.3.19 (test2): the option is kept with the command. The round's memory starts afresh every 6 s and a
                // walk is called stuck after 6 s or more, so the issuing round's memory was always gone: no "was stuck"
                // line in the whole 0.3.19-test1 log, and Aeiluvetar got the same no-sight Move+Attack six times
                // ("walking for 6 s without getting nearer", one attack in a 16-round fight).
                var memory = CombatMemory.ForTurn(unit);
                string key = IssuedAtHp.TryGetValue(command, out var issued) ? issued.Key : null;
                if (key == null && memory.LastCommand == command) key = memory.LastCandidateKey;
                if (key == null) return;
                // ★ infusion-selection / Test[2]: Camellia's touch approach was cancelled after arriving, then
                // the parent spell's key was refused for twelve seconds. Native cast reach/sight now distinguishes
                // that completed preparation from a failed cast. Do not clear genuine failures from other commands.
                if (command is Kingmaker.UnitLogic.Commands.UnitMoveTo && FollowUpInReach(unit, issued))
                {
                    if (memory.LastCommand == command)
                    {
                        memory.LastCommand = null;
                        memory.LastCandidateKey = null;
                    }
                    IssuedAtHp.Remove(command);
                    Main.Log($"[RT-Tactics] {unit.CharacterName}: approach to {issued.FollowUpAbility.Name} reached native cast range/sight - reconsidering the cast");
                    return;
                }
                memory.Failed.Add(key);
                // Not offered again while the unit stands where it got stuck (two rounds, as a refused walk).
                CombatMemory.NoteRefusedWalk(unit, key);
                // ★ v0.3.29 test 6 (author-approved): a walk that got nowhere (under 1 m from where it began) - the second in
                // a row from one spot boxes the unit in there for a round (TacticalEngine: no walking option offered).
                if (walkGotNowhere && issued != null && TacticalEngine.HorizontalDistance(unit.Position, issued.From) < SpotRules.BoxedInRadius &&
                    CombatMemory.NoteStuckWalk(unit))
                    Main.Log($"[RT-Tactics] {unit.CharacterName}: boxed in here - {SpotRules.BoxedInWalks} walks in a row got nowhere " +
                             $"from this spot; no walk offered from it for {CombatMemory.BoxedInSeconds:F0} s (acting from where it stands)");
                // ★ v1.0.3 review4 (review3 real-time log, a 20-round fight round two shadows in a corner): the walk into the crowd
                // round an enemy got stuck. Skeletal Champion and Brimorak tried another option on one of the two after each
                // cancel, 25 walks in all: each stuck walk ruled out only its own option from its own spot.
                if (issued?.Enemy != null && CombatMemory.NoteCrowdedOut(unit, issued.Enemy, out double wait))
                    Main.Log($"[RT-Tactics] {unit.CharacterName}: the crowd round {issued.Enemy.CharacterName} keeps it out - " +
                             $"no walk into reach there for {wait:F0} s");
                var target = command.TargetUnit;
                if (targetProblem && target != null)
                {
                    memory.Unreachable.Add(target.UniqueId);
                    // ★ v0.3.19 (review): the target too, not only this option (Attack, full attack and spells on it walk the
                    // same way), for as long as the unit stands where it got stuck.
                    CombatMemory.NoteRefusedWalk(unit, TacticalEngine.StuckTargetKey(target));
                    // ★ v0.3.19 (test9): no way to see it from here - kept while neither moves (CombatMemory.NoteNoSight).
                    if (command.NeedLoS && !command.SightIsClear()) CombatMemory.NoteNoSight(unit, target);
                    // ★ v0.3.24 (build1 logs, author-approved): the ground does not lead to it - for the whole party.
                    if (pathFallsShort && unit.IsEnemy(target))
                    {
                        CombatMemory.NoteOutOfWalkingReach(target);
                        Main.Log($"[RT-Tactics] {unit.CharacterName}: {target.CharacterName} is out of walking reach (the path ends short of it) - " +
                                 "no party member walks into melee with it while it stays there");
                    }
                }
                Main.Log($"[RT-Tactics] {unit.CharacterName}: '{key}' was stuck - not chosen again from here");
                if (memory.LastCommand == command)
                {
                    memory.LastCommand = null;
                    memory.LastCandidateKey = null;
                }
            }
            catch { }
        }

        /// <summary>Same native current-origin test as EvaluateAbility; no command is initialized or issued.</summary>
        private static bool FollowUpInReach(UnitEntityData unit, IssueState issued)
        {
            var ability = issued?.FollowUpAbility;
            var aim = issued?.FollowUpAim;
            if (ability == null || aim == null) return false;
            try
            {
                float range = ability.GetApproachDistance(aim.Unit);
                // ★ v0.3.29 test 3: the command's own rule (UnitUseAbility's constructor: no ILineOfSightIgnore component),
                // read without building a command - this now runs on every check of a touch walk (ShouldEndArrivedWalk).
                bool needLoS = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<
                    Kingmaker.UnitLogic.Abilities.Components.TargetCheckers.ILineOfSightIgnore>(ability.Blueprint) == null;
                return Kingmaker.UnitLogic.Commands.Base.UnitCommand.IsUnitCloseEnough(
                    aim.Point, unit.Position, unit.EyePosition, range, needLoS, 0f);
            }
            catch { return false; } // Unknown reach does not establish a completed approach.
        }

        /// <summary>
        /// ★ v0.3.29 test 3 (v0.3.29 test 2 real-time log): a walk to touch range (a touch spell or item: the engine walks
        /// first, then casts) whose target is in the game's own reach of that touch now - the walk ends and the engine casts.
        /// Lann's walk to touch Camellia with a Cure Light Wounds item went on 7.6 s, circling a body inside the cast's reach
        /// and just outside the walk's own arrival radius (80 % of it), until the 6 s no-progress rule ended it. Not for a
        /// walk to a chosen casting spot (a cone aimed past allies): only touch deliveries.
        /// ★ v0.3.29 test 4 (author-approved): and a walk to a free side of an enemy (TacticalEngine.Spots.cs) once that enemy
        /// is in the reach of the unit's weapon by the game's attack rule (UnitAttack.GetApproachRadius, the game's distance
        /// and sight test) - the side was chosen to stand in reach, and any spot on the way that is in reach will do.
        /// </summary>
        public static bool ShouldEndArrivedWalk(UnitEntityData unit, out string why)
        {
            why = null;
            try
            {
                foreach (var command in unit.Commands.Raw)
                {
                    if (!(command is Kingmaker.UnitLogic.Commands.UnitMoveTo) || command.IsStarted || command.IsFinished) continue;
                    if (!IssuedAtHp.TryGetValue(command, out var issued)) continue;
                    var foe = issued.FollowUpAttack;
                    if (foe != null && foe.Descriptor?.State?.IsConscious == true && AttackReaches(unit, foe))
                    {
                        Reconsider(unit, command);
                        why = $"{foe.CharacterName} is in reach of its weapon - the walk to a free side of it ends";
                        return true;
                    }
                    var ability = issued.FollowUpAbility;
                    if (ability?.Blueprint?.StickyTouch != null && issued.FollowUpAim?.Unit != null && FollowUpInReach(unit, issued))
                    {
                        // Arrived, not failed: the walk's end must not mark the touch as tried (LearnFromLastCommand).
                        Reconsider(unit, command);
                        // ★ coverage2 review (finding 2): the next decision casts it from here even when the recipient has
                        // moved a step out of reach since (TacticalEngine.TouchFromHere).
                        CombatMemory.NoteTouchArrived(unit, ability.Blueprint, issued.FollowUpAim.Unit);
                        why = $"{issued.FollowUpAim.Unit.CharacterName} is in reach of its {ability.Name} touch - the walk to it ends";
                        return true;
                    }
                    if (WalkArrived(unit, command, issued, out why)) return true;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[RT-Tactics] {unit.CharacterName}: arrived-walk check: {ex.Message}");
            }
            return false;
        }

        /// <summary>★ v0.3.29 test 5: seconds a walk may go on once the game's own test counts it as arrived.</summary>
        private const double ArrivedWalkSeconds = 0.4d;

        /// <summary>
        /// ★ v0.3.29 test 5 (v0.3.29 test 4 real-time logs: the author saw companions circle next to enemies): a walk the
        /// engine issued that the game's own test counts as arrived (UnitCommand.IsUnitCloseEnough: within its radius, with
        /// sight where it needs it) ends once that has held for <see cref="ArrivedWalkSeconds"/>. The game only finishes a
        /// walk when the walker stops moving (UnitMoveTo.AwaitMovementFinish, UnitCommandController.ShouldStartCommand),
        /// and an advance aimed at an enemy's own position kept pushing round its body: Seelah within 1.0 m of a Hand of
        /// Hosilla (radius 1.6 m) and four other enemies, Camellia twice, Orvath once - eight walks ended only by the
        /// "in range for 2 s" rule, after 2.7-6.6 s. A walk that stops by itself finishes before the second look (no line).
        /// </summary>
        private static bool WalkArrived(UnitEntityData unit, Kingmaker.UnitLogic.Commands.Base.UnitCommand command, IssueState issued,
                                        out string why)
        {
            why = null;
            if (!command.IsUnitCloseEnough())
            {
                issued.ArrivedAt = -1d;
                return false;
            }
            double now = Kingmaker.Game.Instance.TimeController.GameTime.TotalSeconds;
            if (issued.ArrivedAt < 0d)
            {
                issued.ArrivedAt = now;
                return false;
            }
            if (now - issued.ArrivedAt < ArrivedWalkSeconds) return false;
            // Arrived, not failed: the option is not marked as tried (LearnFromLastCommand).
            Reconsider(unit, command);
            why = $"arrived by the game's own test {now - issued.ArrivedAt:F1} s ago and still walking - the walk ends";
            return true;
        }

        /// <summary>★ v0.3.29 test 4: the game's own reach test for an attack on <paramref name="target"/> from where the unit
        /// stands (UnitAttack's approach radius with the weapon it would attack with, sight needed).</summary>
        private static bool AttackReaches(UnitEntityData unit, UnitEntityData target)
        {
            try
            {
                float reach = Kingmaker.UnitLogic.Commands.UnitAttack.GetApproachRadius(unit.GetFirstWeapon(), unit, target);
                return Kingmaker.UnitLogic.Commands.Base.UnitCommand.IsUnitCloseEnough(
                    target.Position, unit.Position, unit.EyePosition, reach, true, 0f);
            }
            catch { return false; }
        }

        /// <summary>HP of the unit when the engine issued each command (weak: dropped with the command).</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Kingmaker.UnitLogic.Commands.Base.UnitCommand, IssueState> IssuedAtHp =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Kingmaker.UnitLogic.Commands.Base.UnitCommand, IssueState>();

        /// <summary>
        /// ★ v0.3.14 (test5): one of the unit's commands that the engine issued has not started, and since then the unit
        /// lost a quarter of its HP or more and is below half. Decided once per command.
        /// ★ v0.3.70 features3 review: the option is decided again, not failed - it stays open (it was blocked for the rest
        /// of the turn: Wenduag's Cure Critical Wounds potion, dropped at 34 -> 9 HP, could not be drunk again, and she died
        /// drinking a smaller one). A heal of the unit itself and a walk away are left running: they are the answer this rule
        /// looks for (a Cambion's walk out of a Locust Swarm was dropped, then blocked).
        /// </summary>
        public static bool ShouldReplanAfterDamage(UnitEntityData unit, out string why)
        {
            why = null;
            try
            {
                int max = Math.Max(1, unit.MaxHP);
                foreach (var command in unit.Commands.Raw)
                {
                    if (command == null || command.IsStarted || command.IsFinished) continue;
                    if (!IssuedAtHp.TryGetValue(command, out var issued) || issued.AnswersHpLoss) continue;
                    int lost = issued.Hp - unit.HPLeft;
                    if (RealTimeReplanRules.DropsAfterDamage(issued.Hp, unit.HPLeft, max))
                    {
                        Reconsider(unit, command);
                        why = $"lost {lost} HP ({issued.Hp} -> {unit.HPLeft}) while '{command.GetType().Name}' waited to start";
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>★ v0.3.20 (audit PERF-001): a unit waiting quietly for its standard action's cooldown (RealTimePacing).</summary>
        private sealed class QuietWait
        {
            public double Until;
            public RealTimePacing.Snapshot Then;
        }

        private static readonly Dictionary<string, QuietWait> Quiet = new Dictionary<string, QuietWait>();
        private static int _quietSkips;

        /// <summary>Decisions left out by quiet waits since the last call (the fight's [Perf] line).</summary>
        public static int TakeQuietSkips()
        {
            int n = _quietSkips;
            _quietSkips = 0;
            return n;
        }

        /// <summary>A new fight: no quiet wait carries over.</summary>
        public static void ClearQuiet()
        {
            Quiet.Clear();
            _quietSkips = 0;
        }

        private static RealTimePacing.Snapshot SnapshotOf(UnitEntityData unit)
        {
            var snapshot = new RealTimePacing.Snapshot { Hp = unit.HPLeft };
            // ★ v0.5.0 audit (PERF-02): quiet ticks run every 0.5 s; avoid LINQ closure and HashSet/AreasInside allocations.
            try
            {
                var engagedBy = unit.CombatState?.EngagedBy;
                if (engagedBy != null)
                {
                    int engaged = 0;
                    foreach (var e in engagedBy)
                        if (e != null && e.Descriptor.State.IsConscious) engaged++;
                    snapshot.EngagedBy = engaged;
                }
            }
            catch { }
            try { snapshot.Areas = Analysis.AoeDangerAnalyzer.CountInsideDanger(unit); } catch { }
            try
            {
                foreach (var other in Kingmaker.Game.Instance.State.Units)
                {
                    if (other == null || other.Descriptor?.State == null || !other.Descriptor.State.IsConscious ||
                        !(other.CombatState?.IsInCombat ?? false)) continue;
                    if (unit.IsEnemy(other)) snapshot.Enemies++;
                    else if (other.IsPlayerFaction)
                    {
                        snapshot.Allies++;
                        // ★ v0.5.0 audit (LOGIC-04): wake quiet healers immediately when an ally drops below 40% HP.
                        int maxHp = other.MaxHP;
                        if (maxHp > 0 && other.HPLeft < maxHp * RealTimePacing.CriticalAllyHpRatio)
                            snapshot.CriticalAllies++;
                    }
                }
            }
            catch { }
            // ★ v1.0.8: a unit that can teleport away wakes for melee enemies that turn on it.
            try { if (TacticalEngine.CanEscape(unit)) snapshot.Converging = TacticalEngine.Converging(unit, false, out _); } catch { }
            return snapshot;
        }

        /// <summary>Decide and issue one action; false when nothing is worth doing now (decided again later).</summary>
        public static bool Act(UnitEntityData unit)
        {
            if (unit == null) return false;
            try
            {
                // ★ v0.3.20 (audit PERF-001): still waiting quietly for the cooldown, and nothing changed since.
                if (Quiet.TryGetValue(unit.UniqueId, out var quiet))
                {
                    double now = Kingmaker.Game.Instance.TimeController.GameTime.TotalSeconds;
                    if (!RealTimePacing.ShouldWake(now, quiet.Until, quiet.Then, SnapshotOf(unit)))
                    {
                        _quietSkips++;
                        return false;
                    }
                    Quiet.Remove(unit.UniqueId);
                }

                CombatMemory.Sync();
                var memory = CombatMemory.ForTurn(unit);
                TacticalDriver.LearnFromLastCommand(unit, memory, "[RT-Tactics]");

                for (int attempt = 0; attempt < TacticalDriver.MaxAttemptsPerDecision; attempt++)
                {
                    var candidate = TacticalEngine.Decide(unit, memory);
                    if (candidate == null)
                    {
                        // ★ v0.3.20 (audit PERF-001): nothing worth doing with the standard action on cooldown - look again
                        // when it ends (at most 2 s), or as soon as something changes.
                        float seconds = 0f;
                        try
                        {
                            float interval = Settings.ModSettings.Instance?.RealTimeDecisionInterval ?? Settings.SettingsSanitizer.DefaultDecisionInterval;
                            seconds = RealTimePacing.QuietSeconds(unit.HasStandardAction(), unit.CombatState.Cooldown.StandardAction, interval);
                        }
                        catch { }
                        if (seconds > 0f)
                            Quiet[unit.UniqueId] = new QuietWait
                            {
                                Until = Kingmaker.Game.Instance.TimeController.GameTime.TotalSeconds + seconds,
                                Then = SnapshotOf(unit)
                            };
                        return false;
                    }

                    memory.Decisions++;
                    if (TacticalEngine.Execute(unit, candidate, out var command, out string failure))
                    {
                        TacticalDriver.RecordIssued(unit, memory, candidate, command);
                        // ★ v0.3.19 (release review): a toggle switched without a command (an infusion off, a performance
                        // the game starts at once) has none to remember; the weak table throws on null, which ended in the
                        // catch below - an error line and "nothing issued" for an option that was carried out.
                        if (command == null) return true;
                        IssuedAtHp.Remove(command);
                        bool watches = candidate.Kind != CandidateKind.Move || candidate.Target != null || candidate.Ability != null;
                        IssuedAtHp.Add(command, new IssueState
                        {
                            Hp = unit.HPLeft, Areas = AreasAround(unit), Key = candidate.Key, From = unit.Position,
                            Enemy = candidate.Aimed != null && unit.IsEnemy(candidate.Aimed) ? candidate.Aimed : null,
                            FollowUpAbility = command is Kingmaker.UnitLogic.Commands.UnitMoveTo && candidate.Kind == CandidateKind.Move
                                ? candidate.Ability : null,
                            FollowUpAim = command is Kingmaker.UnitLogic.Commands.UnitMoveTo && candidate.Kind == CandidateKind.Move && candidate.Ability != null
                                ? candidate.Target != null ? new Kingmaker.Utility.TargetWrapper(candidate.Target)
                                    : new Kingmaker.Utility.TargetWrapper(candidate.Point ?? unit.Position) : null,
                            FollowUpAttack = command is Kingmaker.UnitLogic.Commands.UnitMoveTo && candidate.WalkEndsInReach ? candidate.Target : null,
                            AreasPriced = candidate.Kind == CandidateKind.Move ||
                                          (candidate.Label?.Contains(TacticalEngine.Disengage.IntoTag) ?? false),
                            // ★ v0.3.27 (0.3.26 log): what a walk to a target counted (ShouldReplanOnNewThreat).
                            WatchesWay = watches,
                            InPlace = candidate.Kind != CandidateKind.Move && !candidate.NeedsMove && !candidate.MoveFirst &&
                                      !candidate.FullAttackApproach,
                            AnswersHpLoss = AnswersHpLoss(unit, candidate),
                            ProvokesIfThreatened = watches && TacticalEngine.ProvokesWhenThreatened(unit, candidate),
                            Enemies = watches ? new HashSet<string>(EnemiesInFight(unit).Select(e => e.UniqueId)) : null,
                            Engagers = watches ? EngagersOf(unit) : null,
                            Converging = !candidate.ForeseenEscape && TacticalEngine.CanEscape(unit)
                                ? TacticalEngine.Converging(unit, false, out _) : -1
                        });
                        return true;
                    }
                    Main.Log($"[RT-Tactics] {unit.CharacterName}: '{candidate.Label}' could not be issued ({failure}) - trying next best");
                    TacticalDriver.RecordRejected(memory, candidate, failure);
                    if (failure != null && failure.StartsWith(GameInterface.CommandDispatcher.WalksIntoAreaFailure))
                    {
                        CombatMemory.NoteRefusedWalk(unit, candidate.Key);
                        // ★ coverage7 follow-ups (author-approved movement): a plain advance whose real path crosses the
                        // area is offered once more, priced as passing through it (TacticalEngine.ThroughAreaAdvance).
                        var crossing = GameInterface.CommandDispatcher.LastAreaCrossing;
                        if (crossing != null && crossing.Unit == unit && candidate.Kind == CandidateKind.Move && candidate.Target != null &&
                            candidate.CheckPath)
                        {
                            CombatMemory.NoteAreaCrossing(unit, candidate.Target, crossing.From, crossing.To);
                            if (crossing.Area != null) CombatMemory.NoteAreaLaneBlock(crossing.Unit, crossing.Area);
                        }
                    }
                    GameInterface.CommandDispatcher.LastAreaCrossing = null;
                }
                return false;
            }
            catch (Exception ex)
            {
                Main.Error($"[RT-Tactics] {unit.CharacterName}: {ex}");
                return false;
            }
        }
    }
}
