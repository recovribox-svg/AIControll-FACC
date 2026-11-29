using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.0 audit (SAFE-01, author decision #1): pure rules governing manual player orders (UnitCommand.CreatedByPlayer).
    /// Turn-based: once a player-issued command acts during a unit's turn, AI Control yields the rest of that turn
    /// (never force-ending it) and resumes next round; while a player command is active, AI waits without interfering.
    /// Real time: never cancel, replace, or replan over a player-issued command; resume one decision interval after it ends.
    /// </summary>
    public static class PlayerOrderRules
    {
        public enum TurnAction
        {
            Proceed,
            WaitForPlayerCommand,
            YieldedToPlayer
        }

        /// <summary>What the turn-based driver should do on a tick for the current unit.</summary>
        public static TurnAction TurnDecision(bool hasActivePlayerCommand, bool yieldedThisTurn)
        {
            if (yieldedThisTurn) return TurnAction.YieldedToPlayer;
            if (hasActivePlayerCommand) return TurnAction.WaitForPlayerCommand;
            return TurnAction.Proceed;
        }

        /// <summary>True when a player command acting on the current turn's rider should yield the remainder of that turn.</summary>
        public static bool ShouldYieldTurn(bool isPlayerCommand, bool isCurrentTurnRider, bool acted) =>
            isPlayerCommand && isCurrentTurnRider && acted;

        /// <summary>True when CompleteTurn / ForceToEnd must stand aside so the game waits for the player.</summary>
        public static bool ShouldSkipAutoEnd(bool hasActivePlayerCommand, bool yieldedThisTurn) =>
            hasActivePlayerCommand || yieldedThisTurn;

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
