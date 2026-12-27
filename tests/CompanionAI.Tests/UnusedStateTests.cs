using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class UnusedStateTests
    {
        [Fact]
        public void ScoredOptionKeepsItsVerdictAgainstLaterTargetsInTheSameDecision()
        {
            var s = new UnusedState();
            s.Score(8f, decision: 1);
            s.Record(UnusedReason.NoApproach, 0f, decision: 1);   // another target out of range
            s.Record(UnusedReason.ItemOnSummon, 0f, decision: 1);
            Assert.Equal(UnusedReason.Scored, s.Reason);
            Assert.Equal(8f, s.Best);
        }

        [Fact]
        public void ExclusionBeforeTheScoringTargetIsReplaced()
        {
            var s = new UnusedState();
            s.Record(UnusedReason.FriendlyFire, -2f, decision: 1);
            s.Score(5f, decision: 1);
            Assert.Equal(UnusedReason.Scored, s.Reason);
        }

        [Fact]
        public void TheLastDecisionsVerdictWins()
        {
            var s = new UnusedState();
            s.Score(6f, decision: 1);
            s.Record(UnusedReason.Unavailable, 0f, decision: 2);
            Assert.Equal(UnusedReason.Unavailable, s.Reason);
            Assert.Equal(6f, s.Best);
        }

        [Fact]
        public void ANonPositiveScoreIsNotAScoredVerdict()
        {
            var s = new UnusedState();
            s.Record(UnusedReason.ItemBar, 3f, decision: 1);
            s.Score(0f, decision: 1);
            Assert.Equal(UnusedReason.ItemBar, s.Reason);
            Assert.Equal(3f, s.Best);
            Assert.False(s.EverScored);
        }

        [Fact]
        public void ItemOnSummonDoesNotOverwriteCompanionReasonInSameDecision()
        {
            // ★ v0.5.0 audit (DIAG-01): Bandit Conjurer's Invisibility Bomb checked 9 companions (NoGain) before a
            // summon at the end of ctx.Allies (ItemOnSummon). The summon skip must not replace NoGain / ItemBar.
            var s = new UnusedState();
            s.Record(UnusedReason.NoGain, 0f, decision: 2);
            s.Record(UnusedReason.ItemOnSummon, 0f, decision: 2);
            Assert.Equal(UnusedReason.NoGain, s.Reason);

            var s2 = new UnusedState();
            s2.Record(UnusedReason.ItemBar, 2f, decision: 2);
            s2.Record(UnusedReason.ItemOnSummon, 0f, decision: 2);
            Assert.Equal(UnusedReason.ItemBar, s2.Reason);

            // When every target in that decision is a summon, ItemOnSummon still records cleanly.
            var s3 = new UnusedState();
            s3.Record(UnusedReason.ItemOnSummon, 0f, decision: 2);
            Assert.Equal(UnusedReason.ItemOnSummon, s3.Reason);
        }

        [Fact]
        public void EarlierPositiveScoreSetsEverScoredAcrossLaterDecisionAndNoteIssuedTracksUse()
        {
            var s = new UnusedState();
            s.Score(127f, decision: 1);
            s.Record(UnusedReason.NoGain, 0f, decision: 5);
            s.Record(UnusedReason.ItemOnSummon, 0f, decision: 5);
            Assert.True(s.EverScored);
            Assert.Equal(127f, s.Best);
            Assert.Equal(UnusedReason.NoGain, s.Reason);

            Assert.Equal(0, s.Issued);
            s.NoteIssued();
            Assert.Equal(1, s.Issued);
        }
    
        [Fact]
        public void A_withheld_ally_heal_is_not_hidden_by_a_summon_target()
        {
            var state = new UnusedState();
            state.Record(UnusedReason.NoAllyHealing, 0f, 1);
            state.Record(UnusedReason.ItemOnSummon, 0f, 1);
            Assert.Equal(UnusedReason.NoAllyHealing, state.Reason);
            state.Score(3f, 1);   // on itself the same heal counts
            Assert.Equal(UnusedReason.Scored, state.Reason);
        }
    }
}
