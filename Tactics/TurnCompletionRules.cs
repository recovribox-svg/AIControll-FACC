using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.0 audit (SAFE-02): pure turn-completion state machine for TurnBasedPatches.CompleteTurn and
    /// TurnBasedController.Wait timeouts. Closes the two turn-hang gaps (stuck running command after COMMAND_MAX_WAIT
    /// and idle unstarted command on a mount) while respecting yielded player turns (SAFE-01) and never writing
    /// TurnController.Status.
    /// </summary>
    public static class TurnCompletionRules
    {
        /// <summary>Seconds CompleteTurn may wait on a stuck running command after the driver marked the turn finished.</summary>
        public const float MaxFinishedCommandWaitSeconds = 5f;

        public enum Action
        {
            None,
            Complete,
            InterruptIdleRider,
            InterruptIdleMount,
            InterruptStuckRunning
        }

        public static Action Decide(bool canEnd, bool riderEmpty, bool riderRunning,
                                    bool mountPresent, bool mountEmpty, bool mountRunning,
                                    float finishedWaitSeconds, bool hasPlayerCommand, bool yieldedToPlayer)
        {
            if (!canEnd) return Action.None;
            if (PlayerOrderRules.ShouldSkipAutoEnd(hasPlayerCommand, yieldedToPlayer)) return Action.None;

            bool noMountCommands = !mountPresent || mountEmpty;
            if (riderEmpty && noMountCommands) return Action.Complete;

            if (!riderEmpty && !riderRunning) return Action.InterruptIdleRider;
            if (mountPresent && !mountEmpty && !mountRunning) return Action.InterruptIdleMount;

            if (!float.IsNaN(finishedWaitSeconds) && finishedWaitSeconds >= MaxFinishedCommandWaitSeconds)
                return Action.InterruptStuckRunning;

            return Action.None;
        }

        /// <summary>Whether Wait's timeout or CompleteTurn's backstop may interrupt a given command.</summary>
        public static bool CanInterruptStuck(bool isPlayerCommand, bool cutscene, bool isInterruptible) =>
            !isPlayerCommand && !cutscene && isInterruptible;
    }
}
