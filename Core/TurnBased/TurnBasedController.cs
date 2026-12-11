using System;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using UnityEngine;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;

namespace CompanionAI_Pathfinder.Core.TurnBased
{
    /// <summary>
    /// ★ v0.3.0: Turn-based controller driving Tactics.TacticalEngine one action at a time.
    ///
    /// Each time the unit's command slots are empty, the engine re-reads the battlefield and the unit's remaining
    /// actions and picks the single best next action (or ends the turn). There is no whole-turn plan to invalidate:
    /// the v0.2.x planner replanned whenever the unit itself moved and then found "no targets" (see docs/INVESTIGATION.md).
    /// </summary>
    public class TurnBasedController
    {
        private static TurnBasedController _instance;
        public static TurnBasedController Instance => _instance ?? (_instance = new TurnBasedController());

        /// <summary>
        /// ★ v0.3.1: seconds our command may show no progress (not moving, not running) before the turn is given up.
        /// v0.3.0 used 300 frames, which at ~70 FPS is 4.3 s and cut off Camellia's 7.6 m walk that took 4.3 s.
        /// </summary>
        private const float COMMAND_IDLE_TIMEOUT = 4f;

        /// <summary>Absolute cap on waiting for one command, progress or not.</summary>
        private const float COMMAND_MAX_WAIT = 15f;

        /// <summary>Seconds a command we did not issue may sit idle at our turn before it is interrupted.</summary>
        private const float FOREIGN_IDLE_TIMEOUT = 1f;

        /// <summary>
        /// Longest time one tick may count. TurnController.Tick (our postfix) only runs while the game is unpaused, in
        /// Default mode and not waiting for UI (CombatController.Tick), so a pause, dialog or alt-tab must not count.
        /// </summary>
        private const float MAX_TICK_SECONDS = 0.1f;

        /// <summary>Safety net against decision loops; every real decision spends an action, so this is never reached normally.</summary>
        private const int MAX_DECISIONS_PER_TURN = 16;

        /// <summary>Candidates tried per tick when the dispatcher rejects one (e.g. no path).</summary>
        private const int MAX_ATTEMPTS_PER_TICK = TacticalDriver.MaxAttemptsPerDecision;

        public ExecutionResult ProcessTurn(UnitEntityData unit)
        {
            if (unit == null) return ExecutionResult.Failure("Unit is null");
            string unitName = unit.CharacterName;

            try
            {
                CombatMemory.Sync();
                var memory = CombatMemory.ForTurn(unit);
                // ★ v0.5.0 audit (SAFE-01): never interfere with a player command that is still running (one issued
                // before the fight went turn-based or before AI Control took the character). ★ review3 (author): a new
                // player order for this character is not run at all (TurnBasedPlayerOrderPatch), so no turn is yielded.
                if (PlayerOrderRules.TurnDecision(CommandDispatcher.HasPlayerCommand(unit)) != PlayerOrderRules.TurnAction.Proceed)
                {
                    memory.Waiting = false;
                    return ExecutionResult.Waiting("Player command active");
                }
                if (memory.Finished) return ExecutionResult.EndTurn("Turn finished");

                // ★ v0.3.14: lying down (tripped, Grease, healed back up) with nothing queued: the game waits for an order
                // to stand the unit up, while UnitState.CanAct reads false, so the turn used to end as "cannot act"
                // every round until the fight was over (docs/STATUS_AWARE_PLAN.md, F1).
                if (unit.Commands.Empty && UnitStatus.CanStandUpOnCommand(unit))
                    return StandUp(unit, memory);

                // Wait for the previous command to finish (the game ticks it while the turn is Acting).
                if (!GameAPI.IsReadyForNextAction(unit))
                {
                    var wait = Wait(unit, memory);
                    if (wait != null) return wait;
                }
                memory.Waiting = false;

                // ★ m4b playtest review: the unit's own projectile, chain or delayed burst is still being delivered (the
                // command ended once the spell was cast). Decided now, the next action would be aimed by hit points the
                // delivery is about to change: vlad's empowered Chain Lightnings went three times to enemies his quickened
                // one was about to kill, and the game interrupted each. Wait for it (CastOutcome, at most 3 s of game time).
                if (CastOutcome.DeliveryRunning(unit, out string landing))
                {
                    if (!memory.DeliveryWaiting)
                    {
                        memory.DeliveryWaiting = true;
                        memory.DeliveryWaits++;
                        Main.Verbose($"[TBController] {unitName}: waits for its {landing} to land before deciding");
                    }
                    return ExecutionResult.Waiting("Own cast still landing");
                }
                memory.DeliveryWaiting = false;

                // Learn from the previous command: if it ended without acting (interrupted, no path, target gone),
                // do not pick the same option again this turn. ★ v0.3.14: shared with real time (TacticalDriver).
                TacticalDriver.LearnFromLastCommand(unit, memory, "[TBController]");

                if (memory.Decisions >= MAX_DECISIONS_PER_TURN)
                {
                    Main.Log($"[TBController] {unitName}: decision safety limit reached - ending turn");
                    memory.Finished = true;
                    return ExecutionResult.EndTurn("Decision limit");
                }

                for (int attempt = 0; attempt < MAX_ATTEMPTS_PER_TICK; attempt++)
                {
                    var candidate = TacticalEngine.Decide(unit, memory);
                    if (candidate == null)
                    {
                        memory.Finished = true;
                        return ExecutionResult.EndTurn("Nothing worth doing");
                    }

                    memory.Decisions++;
                    if (TacticalEngine.Execute(unit, candidate, out var command, out string failure))
                    {
                        TacticalDriver.RecordIssued(unit, memory, candidate, command);
                        return ExecutionResult.Waiting($"Issued {candidate.Label}");
                    }

                    Main.Log($"[TBController] {unitName}: '{candidate.Label}' could not be issued ({failure}) - trying next best");
                    TacticalDriver.RecordRejected(memory, candidate, failure);
                }

                return ExecutionResult.Waiting("Retrying next tick");
            }
            catch (Exception ex)
            {
                Main.Error($"[TBController] {unitName}: {ex}");
                return ExecutionResult.EndTurn($"Exception: {ex.Message}");
            }
        }

        /// <summary>
        /// Waiting for a command. Returns null when the caller may decide now (a foreign leftover command was cleared),
        /// otherwise Waiting or EndTurn.
        /// </summary>
        private static ExecutionResult Wait(UnitEntityData unit, TurnMemory memory)
        {
            float now = Time.unscaledTime;
            if (!memory.Waiting)
            {
                memory.Waiting = true;
                memory.WaitSeconds = 0f;
                memory.IdleSeconds = 0f;
                memory.LastPosition = unit.Position;
                memory.LastTick = now;
            }
            float dt = Mathf.Clamp(now - memory.LastTick, 0f, MAX_TICK_SECONDS);
            memory.LastTick = now;
            memory.WaitSeconds += dt;

            // Progress: the unit moves or its command is executing (animation). A command that is still approaching
            // is not "running" (UnitCommand.IsStarted only becomes true on arrival), so movement is tracked separately.
            // ★ v0.3.14: standing up is progress too (the game's own ContinueActing counts View.IsGetUp as running).
            bool running = GameAPI.HasRunningCommand(unit) || (unit.View?.IsGetUp ?? false);
            if (running || Vector3.Distance(unit.Position, memory.LastPosition) > 0.05f)
            {
                memory.IdleSeconds = 0f;
                memory.LastPosition = unit.Position;
            }
            else
            {
                memory.IdleSeconds += dt;
            }

            // ★ v0.3.5: nothing running and the unit cannot act (asleep, stunned, paralysed...): there is nothing to wait
            // for. v0.3.4 waited the full 4 s and logged it as a command timeout (Camellia, CanAct=False).
            if (unit.Commands.Empty && !(unit.Descriptor?.State?.CanAct ?? true) && memory.IdleSeconds > 1f)
            {
                string status = UnitStatus.Describe(unit);
                // ★ v0.3.14 (test5): "cannot act" but the game still lets it walk (UnitEntityData.IsAbleToAct, the test the
                // game's own turn uses): nausea plays an animation that makes CanAct false, yet a walk order starts.
                // Aeiluvetar ended two turns in a row inside the Stinking Cloud. Decide with movement only.
                if (unit.Descriptor.State.CanMove && unit.IsAbleToAct() && !(unit.View?.IsGetUp ?? false))
                {
                    if (!memory.MovementOnlyLogged)
                    {
                        memory.MovementOnlyLogged = true;
                        Main.Log($"[TBController] {unit.CharacterName}: cannot act but can walk ({(status.Length > 0 ? status : "busy")}) - movement only");
                    }
                    return null;
                }
                // ★ v0.3.14: with the reason (93 such lines in six logs said nothing about why).
                Main.Log($"[TBController] {unit.CharacterName}: cannot act this turn ({(status.Length > 0 ? status : "no known condition")}) - ending turn");
                memory.Finished = true;
                return ExecutionResult.EndTurn("Cannot act");
            }

            // ★ v0.3.1: a command we did not issue this turn (left over from real time, an out-of-combat buff routine
            // or the previous combat) blocked Camellia's turn until the timeout. Clear it and decide.
            // The game's own commands (toggling an activatable ability, attacks of opportunity) are left alone.
            if (memory.LastCommand == null && !running && memory.IdleSeconds > FOREIGN_IDLE_TIMEOUT &&
                unit.Commands.Contains(IsClearableLeftover))
            {
                Main.Log($"[TBController] {unit.CharacterName}: idle leftover command at turn start - interrupting it");
                unit.Commands.InterruptAll(IsClearableLeftover);
                memory.Waiting = false;
                return GameAPI.IsReadyForNextAction(unit) ? null : ExecutionResult.Waiting("Clearing leftover command");
            }

            if (memory.IdleSeconds > COMMAND_IDLE_TIMEOUT || memory.WaitSeconds > COMMAND_MAX_WAIT)
            {
                Main.Log($"[TBController] {unit.CharacterName}: command wait timeout ({memory.IdleSeconds:F1}s without progress, " +
                         $"{memory.WaitSeconds:F1}s total) - interrupting stuck command and ending turn");
                // ★ v0.5.0 audit (SAFE-02): clear non-cutscene, non-player stuck commands on rider and mount so
                // CompleteTurn reaches noCommands instead of stalling forever on a stuck running command.
                InterruptStuckCommands(unit);
                InterruptStuckCommands(unit.RiderPart?.SaddledUnit);
                memory.Finished = true;
                return ExecutionResult.EndTurn("Wait timeout");
            }
            return ExecutionResult.Waiting("Command in progress");
        }

        private static void InterruptStuckCommands(UnitEntityData actor)
        {
            if (actor?.Commands == null || actor.Commands.Empty) return;
            actor.Commands.InterruptAll(c => c != null && TurnCompletionRules.CanInterruptStuck(
                CommandDispatcher.IsPlayerCommand(c), c.Cutscene, c.IsInterruptible));
        }

        /// <summary>
        /// ★ v0.3.14: give the order that stands the unit up. In turn-based combat UnitProneController stands a directly
        /// controlled unit up only while it has a command; standing then costs the move action (the standard one when
        /// no move is left), provokes attacks of opportunity unless the unit has a feat against it, and cancels the
        /// command that is still waiting (TurnController/UnitEntityData.TryCancelCommands) - a player's first click on
        /// a prone character does the same. The order is a short walk; the next decision then sees the real action
        /// economy. Standing is always right: lying down loses the turn and gives enemies +4 to hit in melee.
        /// </summary>
        private static ExecutionResult StandUp(UnitEntityData unit, TurnMemory memory)
        {
            if (memory.StandUpAttempts >= 2)
            {
                Main.Log($"[TBController] {unit.CharacterName}: still lying down after {memory.StandUpAttempts} orders to stand up " +
                         $"({UnitStatus.Describe(unit)}) - ending turn");
                memory.Finished = true;
                return ExecutionResult.EndTurn("Could not stand up");
            }
            // ★ v0.3.14 (test5): next to enemies at low HP, standing up can be worse than staying down this turn.
            if (memory.StandUpAttempts == 0 && !TacticalEngine.ShouldStandUp(unit, memory, out string why))
            {
                Main.Log($"[TBController] {unit.CharacterName}: lying down - stays down this turn: {why}");
                memory.Finished = true;
                return ExecutionResult.EndTurn("Stays down");
            }
            memory.StandUpAttempts++;
            if (TacticalEngine.IssueStandUp(unit, out var command, out string cost, out string failure))
            {
                Main.Log($"[TBController] {unit.CharacterName}: lying down - standing up ({cost})");
                // Ours (so the wait does not clear it as a leftover), but no option to learn from: its key stays empty.
                memory.LastCommand = command;
                memory.LastCandidateKey = null;
                memory.LastKind = CandidateKind.Move;
                memory.LastIssuePosition = unit.Position;
                return ExecutionResult.Waiting("Standing up");
            }
            Main.Log($"[TBController] {unit.CharacterName}: lying down, no order to stand up could be given ({failure}) - ending turn");
            memory.Finished = true;
            return ExecutionResult.EndTurn("Could not stand up");
        }

        private static bool IsClearableLeftover(UnitCommand command)
        {
            // Same protections as the game's own UnitCommands.InterruptAll(): interruptible, not cutscene/scripted-TB.
            // ★ v0.5.0 audit (SAFE-01): never treat player-issued orders as leftovers.
            if (command == null) return false;
            return PlayerOrderRules.IsClearableLeftover(
                CommandDispatcher.IsPlayerCommand(command),
                command.IsStarted, command.IsFinished, command.IsInterruptible,
                command.Cutscene, command.DontInterruptInTurnBasedMode,
                command is UnitActivateAbility || command is UnitAttackOfOpportunity);
        }

        public void ResetAll()
        {
            CombatMemory.ResetCombat();
            Main.Verbose("[TBController] All states reset");
        }
    }
}
