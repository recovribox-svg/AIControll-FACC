using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.5.0 audit Batch 1: SoulHarvestRules (LOGIC-01), PlayerOrderRules (SAFE-01), TurnCompletionRules (SAFE-02).</summary>
    public sealed class AuditV050Batch1Tests
    {
        // --- LOGIC-01: SoulHarvestRules ---

        [Fact]
        public void SoulHarvestDetectsZeroProgressAndHaltsLoop()
        {
            // Orvath's Fight 8 post-combat state: burn 1, Overflow +2, 5 dead units (47 souls), unchanged after acted cast.
            var before = new SoulHarvestSnapshot(burn: 1, overflowDamage: 2, overflowAttack: 1, units: 5, souls: 47);
            var afterSame = new SoulHarvestSnapshot(burn: 1, overflowDamage: 2, overflowAttack: 1, units: 5, souls: 47);

            Assert.False(SoulHarvestRules.MadeProgress(before, afterSame));
            Assert.False(SoulHarvestRules.MayRetryAfterNoProgress(1, afterSame, afterSame));
        }

        [Fact]
        public void SoulHarvestDetectsRealProgressAndReopensWhenConditionsImprove()
        {
            var before = new SoulHarvestSnapshot(burn: 2, overflowDamage: 2, overflowAttack: 1, units: 5, souls: 47);
            var afterBurnHealed = new SoulHarvestSnapshot(burn: 1, overflowDamage: 0, overflowAttack: 0, units: 2, souls: 12);
            var afterSoulsConsumed = new SoulHarvestSnapshot(burn: 2, overflowDamage: 2, overflowAttack: 1, units: 3, souls: 20);

            Assert.True(SoulHarvestRules.MadeProgress(before, afterBurnHealed));
            Assert.True(SoulHarvestRules.MadeProgress(before, afterSoulsConsumed));

            // If Orvath later walks closer to a fresh corpse or accepts new burn, retry re-opens.
            var stalled = new SoulHarvestSnapshot(burn: 1, overflowDamage: 2, overflowAttack: 1, units: 2, souls: 15);
            var walkedCloser = new SoulHarvestSnapshot(burn: 1, overflowDamage: 2, overflowAttack: 1, units: 3, souls: 25);
            var moreBurn = new SoulHarvestSnapshot(burn: 2, overflowDamage: 2, overflowAttack: 1, units: 2, souls: 15);
            Assert.True(SoulHarvestRules.MayRetryAfterNoProgress(1, stalled, walkedCloser));
            Assert.True(SoulHarvestRules.MayRetryAfterNoProgress(1, stalled, moreBurn));
        }

        [Fact]
        public void SoulHarvestMirrorsNativeCanTargetFriendsGate()
        {
            Assert.True(SoulHarvestRules.PassesCanTargetFriends(canTargetFriends: true, targetIsPlayerFaction: false, casterCanAttack: false));
            Assert.True(SoulHarvestRules.PassesCanTargetFriends(canTargetFriends: false, targetIsPlayerFaction: true, casterCanAttack: false));
            Assert.True(SoulHarvestRules.PassesCanTargetFriends(canTargetFriends: false, targetIsPlayerFaction: false, casterCanAttack: true));
            Assert.False(SoulHarvestRules.PassesCanTargetFriends(canTargetFriends: false, targetIsPlayerFaction: false, casterCanAttack: false));
        }

        // --- SAFE-01: PlayerOrderRules (Author Decision #1) ---

        [Fact]
        public void TurnBasedWaitsOnlyForARunningPlayerCommand()
        {
            Assert.Equal(PlayerOrderRules.TurnAction.Proceed, PlayerOrderRules.TurnDecision(false));
            Assert.Equal(PlayerOrderRules.TurnAction.WaitForPlayerCommand, PlayerOrderRules.TurnDecision(true));
            Assert.False(PlayerOrderRules.ShouldSkipAutoEnd(false));
            Assert.True(PlayerOrderRules.ShouldSkipAutoEnd(true));
        }

        // ★ v0.5.0 review3 (author request): turn-based, a player order for an AI-driven character is not run.
        [Fact]
        public void TurnBasedIgnoresRealPlayerOrdersForAiDrivenUnitsOnly()
        {
            Assert.True(PlayerOrderRules.IgnoreInTurnBased(turnBased: true, simulatingClick: false, isPlayerOrder: true, aiDrivesUnit: true));
            // The game's simulated cursor clicks (TB path preview) are never dropped.
            Assert.False(PlayerOrderRules.IgnoreInTurnBased(turnBased: true, simulatingClick: true, isPlayerOrder: true, aiDrivesUnit: true));
            // Real time keeps the SAFE-01 stand-aside rule instead.
            Assert.False(PlayerOrderRules.IgnoreInTurnBased(turnBased: false, simulatingClick: false, isPlayerOrder: true, aiDrivesUnit: true));
            // A character whose AI is off takes the player's orders; AI and game commands are never dropped.
            Assert.False(PlayerOrderRules.IgnoreInTurnBased(turnBased: true, simulatingClick: false, isPlayerOrder: true, aiDrivesUnit: false));
            Assert.False(PlayerOrderRules.IgnoreInTurnBased(turnBased: true, simulatingClick: false, isPlayerOrder: false, aiDrivesUnit: true));
        }

        [Fact]
        public void RealTimeStandsAsideDuringPlayerOrderAndForOneDecisionIntervalAfter()
        {
            Assert.True(PlayerOrderRules.RealTimeShouldStandAside(true, now: 100f, lastPlayerActivityAt: -1f, decisionInterval: 0.5f));
            Assert.True(PlayerOrderRules.RealTimeShouldStandAside(false, now: 10.3f, lastPlayerActivityAt: 10.0f, decisionInterval: 0.5f));
            Assert.False(PlayerOrderRules.RealTimeShouldStandAside(false, now: 10.5f, lastPlayerActivityAt: 10.0f, decisionInterval: 0.5f));
            Assert.False(PlayerOrderRules.RealTimeShouldStandAside(false, now: 10.0f, lastPlayerActivityAt: -1f, decisionInterval: 0.5f));
        }

        [Fact]
        public void PlayerCommandsAreNeverTreatedAsClearableLeftoversOrDroppableOnReplan()
        {
            Assert.False(PlayerOrderRules.IsClearableLeftover(
                isPlayerCommand: true, isStarted: false, isFinished: false, isInterruptible: true,
                cutscene: false, dontInterruptInTurnBased: false, isSystemCommand: false));
            Assert.True(PlayerOrderRules.IsClearableLeftover(
                isPlayerCommand: false, isStarted: false, isFinished: false, isInterruptible: true,
                cutscene: false, dontInterruptInTurnBased: false, isSystemCommand: false));

            Assert.False(PlayerOrderRules.CanDropUnstarted(
                isPlayerCommand: true, isStarted: false, isFinished: false, isInterruptible: true, cutscene: false));
            Assert.True(PlayerOrderRules.CanDropUnstarted(
                isPlayerCommand: false, isStarted: false, isFinished: false, isInterruptible: true, cutscene: false));
        }

        // --- SAFE-02: TurnCompletionRules ---

        [Fact]
        public void CompleteTurnClearsIdleMountAndStuckRunningCommandsWithoutEndingOverARunningPlayerCommand()
        {
            // Normal completion when rider and mount queues are empty.
            Assert.Equal(TurnCompletionRules.Action.Complete,
                TurnCompletionRules.Decide(true, riderEmpty: true, riderRunning: false,
                    mountPresent: true, mountEmpty: true, mountRunning: false,
                    finishedWaitSeconds: 0f, hasPlayerCommand: false));

            // An active player command MUST NEVER auto-end or interrupt.
            Assert.Equal(TurnCompletionRules.Action.None,
                TurnCompletionRules.Decide(true, riderEmpty: false, riderRunning: false,
                    mountPresent: false, mountEmpty: true, mountRunning: false,
                    finishedWaitSeconds: 10f, hasPlayerCommand: true));

            // Gap B (SAFE-02): rider queue empty while mount holds an idle unstarted command -> InterruptIdleMount.
            Assert.Equal(TurnCompletionRules.Action.InterruptIdleMount,
                TurnCompletionRules.Decide(true, riderEmpty: true, riderRunning: false,
                    mountPresent: true, mountEmpty: false, mountRunning: false,
                    finishedWaitSeconds: 0.2f, hasPlayerCommand: false));

            // Gap A (SAFE-02): stuck running command after Finished waits up to 5 s, then interrupts.
            Assert.Equal(TurnCompletionRules.Action.None,
                TurnCompletionRules.Decide(true, riderEmpty: false, riderRunning: true,
                    mountPresent: false, mountEmpty: true, mountRunning: false,
                    finishedWaitSeconds: 2.0f, hasPlayerCommand: false));
            Assert.Equal(TurnCompletionRules.Action.InterruptStuckRunning,
                TurnCompletionRules.Decide(true, riderEmpty: false, riderRunning: true,
                    mountPresent: false, mountEmpty: true, mountRunning: false,
                    finishedWaitSeconds: TurnCompletionRules.MaxFinishedCommandWaitSeconds,
                    hasPlayerCommand: false));

            // Stuck interrupt helper never touches player or cutscene commands.
            Assert.False(TurnCompletionRules.CanInterruptStuck(isPlayerCommand: true, cutscene: false, isInterruptible: true));
            Assert.False(TurnCompletionRules.CanInterruptStuck(isPlayerCommand: false, cutscene: true, isInterruptible: true));
            Assert.False(TurnCompletionRules.CanInterruptStuck(isPlayerCommand: false, cutscene: false, isInterruptible: false));
            Assert.True(TurnCompletionRules.CanInterruptStuck(isPlayerCommand: false, cutscene: false, isInterruptible: true));
        }
    }
}
