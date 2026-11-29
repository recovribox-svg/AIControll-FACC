using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.0 audit (SAFE-01, author decision #1): pure rules governing manual player orders (UnitCommand.CreatedByPlayer,
    /// or a command run from the player's action-bar / selected-ability click).
    /// ★ v0.5.0 review3 (author request): turn-based, a player order for a character AI Control drives is not run at all
    /// (<see cref="IgnoreInTurnBased"/>); the earlier "yield the rest of the turn" rule is gone. A player command that was
    /// already running (issued before the fight went turn-based or before AI Control took the character) is waited for.
    /// Real time: never cancel, replace, or replan over a player-issued command; resume one decision interval after it ends.
    /// </summary>
    public static class PlayerOrderRules
    {
        public enum TurnAction
        {
            Proceed,
            WaitForPlayerCommand
        }

        /// <summary>What the turn-based driver should do on a tick for the current unit.</summary>
        public static TurnAction TurnDecision(bool hasActivePlayerCommand) =>
            hasActivePlayerCommand ? TurnAction.WaitForPlayerCommand : TurnAction.Proceed;

        /// <summary>True when CompleteTurn / ForceToEnd must stand aside while a player command still runs.</summary>
        public static bool ShouldSkipAutoEnd(bool hasActivePlayerCommand) => hasActivePlayerCommand;

        /// <summary>
        /// ★ v0.5.0 review3 (author request): turn-based, a player order for a unit AI Control drives this turn is dropped
        /// before the game runs it. The game's own simulated clicks (the turn-based cursor's path and action preview,
        /// PointerController.SimulatingClick) are never dropped: they run in a temporary command set and order nothing.
        /// </summary>
        public static bool IgnoreInTurnBased(bool turnBased, bool simulatingClick, bool isPlayerOrder, bool aiDrivesUnit) =>
            turnBased && !simulatingClick && isPlayerOrder && aiDrivesUnit;

        /// <summary>
        /// True in real time when AI Control must stand aside for an active player command or its post-completion grace
        /// window (one decision interval after the player's command finishes).
        /// </summary>
        public static bool RealTimeShouldStandAside(bool hasActivePlayerCommand, float now, float lastPlayerActivityAt,
                                                    float decisionInterval)
        {
            if (hasActivePlayerCommand) return true;
            if (float.IsNaN(now) || float.IsNaN(lastPlayerActivityAt) || lastPlayerActivityAt < 0f) return false;
            float wait = float.IsNaN(decisionInterval) ? 0.5f : Math.Max(0.1f, decisionInterval);
            float elapsed = now - lastPlayerActivityAt;
            return elapsed >= 0f && elapsed < wait;
        }

        /// <summary>
        /// Whether a command may be cleared as a turn-start leftover in turn-based combat.
        /// Player-issued commands are never treated as clearable leftovers.
        /// </summary>
        public static bool IsClearableLeftover(bool isPlayerCommand, bool isStarted, bool isFinished,
                                               bool isInterruptible, bool cutscene, bool dontInterruptInTurnBased,
                                               bool isSystemCommand) =>
            !isPlayerCommand && !isStarted && !isFinished && isInterruptible &&
            !cutscene && !dontInterruptInTurnBased && !isSystemCommand;

        /// <summary>Whether an unstarted command may be dropped on real-time replan or nausea cleanup.</summary>
        public static bool CanDropUnstarted(bool isPlayerCommand, bool isStarted, bool isFinished,
                                            bool isInterruptible, bool cutscene) =>
            !isPlayerCommand && !isStarted && !isFinished && isInterruptible && !cutscene;
    }
}
