// ★ v0.2.119: End-to-end trace of commands issued by the mod.
// One line when a command is issued and one when the game ends it (result + distance actually moved), so a single
// in-game test shows exactly where a movement request stops. Uses the game's EventBus (no Harmony).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.Commands.Base;
using TurnBased.Controllers;
using UnityEngine;

namespace CompanionAI_Pathfinder.GameInterface
{
    public class CommandTrace : IUnitRunCommandHandler, IUnitCommandActHandler, IUnitCommandEndHandler
    {
        private struct Entry
        {
            public string Label;
            public Vector3 StartPosition;
            public float IssuedAt;
        }

        private const int MaxTracked = 64;

        private static CommandTrace _instance;
        private static readonly Dictionary<UnitCommand, Entry> Tracked = new Dictionary<UnitCommand, Entry>();
        // ★ v0.5.0 audit (SAFE-01 follow-up): read-only association of player action-bar/ability-click commands
        // (Owlcat runs these without setting UnitCommand.CreatedByPlayer). ConditionalWeakTable frees them with GC.
        private static readonly ConditionalWeakTable<UnitCommand, object> PlayerClickCommands = new ConditionalWeakTable<UnitCommand, object>();
        private static readonly object PlayerClickMarker = new object();
        private static int _playerClickDepth;

        internal static void EnterPlayerClickScope() => _playerClickDepth++;

        internal static void ExitPlayerClickScope()
        {
            if (_playerClickDepth > 0) _playerClickDepth--;
        }

        internal static void NotePlayerClickCommand(UnitCommand command)
        {
            if (command == null) return;
            try
            {
                if (!PlayerClickCommands.TryGetValue(command, out _))
                    PlayerClickCommands.Add(command, PlayerClickMarker);
            }
            catch { }
        }

        internal static bool IsPlayerClickCommand(UnitCommand command) =>
            command != null && PlayerClickCommands.TryGetValue(command, out _);

        public void HandleUnitRunCommand(UnitCommand command)
        {
            if (!Main.Enabled || command == null || _playerClickDepth <= 0) return;
            NotePlayerClickCommand(command);
        }

        public static void Subscribe()
        {
            if (_instance != null) return;
            _instance = new CommandTrace();
            EventBus.Subscribe(_instance);
        }

        public static void Unsubscribe()
        {
            if (_instance == null) return;
            EventBus.Unsubscribe(_instance);
            _instance = null;
            Tracked.Clear();
            _playerClickDepth = 0;
        }

        public static void Track(UnitEntityData unit, UnitCommand command, string label, float? pathLength)
        {
            if (Tracked.Count >= MaxTracked)
                Tracked.Clear(); // commands that never reported an end (e.g. area unload) must not accumulate

            Tracked[command] = new Entry { Label = label, StartPosition = unit.Position, IssuedAt = Time.time };
            Main.Log($"[Cmd] {unit.CharacterName}: ISSUED {Describe(command)} '{label}' mode={Mode()} " +
                     (pathLength.HasValue ? $"forcedPath={pathLength.Value:F1}m" : "forcedPath=none") +
                     $" approachR={command.ApproachRadius:F1}");
        }

        public static void LogRejected(UnitEntityData unit, UnitCommand command, string label, string reason)
        {
            Main.Log($"[Cmd] {unit?.CharacterName}: REJECTED {Describe(command)} '{label}' mode={Mode()} - {reason}");
        }

        /// <summary>
        /// ★ v0.5.0 audit (SAFE-01, author decision #1): when a player-issued command acts during a unit's turn-based
        /// turn, yield the rest of that turn to the player; in real time, refresh the post-order grace window.
        /// </summary>
        public void HandleUnitCommandDidAct(UnitCommand command)
        {
            if (!Main.Enabled || !CommandDispatcher.IsPlayerCommand(command)) return;
            try
            {
                var unit = command.RiderCommand?.Executor ?? command.Executor;
                if (unit == null) return;
                if (CombatController.IsInTurnBasedCombat())
                {
                    bool isCurrent = Game.Instance?.TurnBasedCombatController?.CurrentTurn?.Rider == unit;
                    if (Tactics.PlayerOrderRules.ShouldYieldTurn(true, isCurrent, acted: true))
                        Tactics.CombatMemory.YieldTurnToPlayer(unit, command);
                }
                else
                {
                    RealTimeController.NotePlayerCommandActivity(unit);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Cmd] player-command act trace error: {ex.Message}");
            }
        }

        public void HandleUnitCommandDidEnd(UnitCommand command)
        {
            if (command == null) return;

            if (Main.Enabled && CommandDispatcher.IsPlayerCommand(command))
            {
                try
                {
                    var unit = command.RiderCommand?.Executor ?? command.Executor;
                    if (unit != null)
                    {
                        if (CombatController.IsInTurnBasedCombat())
                        {
                            bool isCurrent = Game.Instance?.TurnBasedCombatController?.CurrentTurn?.Rider == unit;
                            if (Tactics.PlayerOrderRules.ShouldYieldTurn(true, isCurrent, command.IsActed))
                                Tactics.CombatMemory.YieldTurnToPlayer(unit, command);
                        }
                        else
                        {
                            RealTimeController.NotePlayerCommandActivity(unit);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Cmd] player-command end trace error: {ex.Message}");
                }
            }

            if (!Tracked.TryGetValue(command, out var entry)) return;
            Tracked.Remove(command);

            try
            {
                var unit = command.Executor;
                float moved = unit != null ? Vector3.Distance(entry.StartPosition, unit.Position) : 0f;
                Main.Log($"[Cmd] {unit?.CharacterName}: ENDED {Describe(command)} '{entry.Label}' result={command.Result} " +
                         $"acted={command.IsActed} moved={moved:F1}m after {Time.time - entry.IssuedAt:F1}s");
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Cmd] trace error: {ex.Message}");
            }
        }

        private static string Describe(UnitCommand command)
        {
            return command?.GetType().Name ?? "null";
        }

        private static string Mode()
        {
            if (!CombatController.IsInTurnBasedCombat()) return "RT";
            return $"TB/{Game.Instance?.TurnBasedCombatController?.CurrentTurn?.Status}";
        }
    }
}
