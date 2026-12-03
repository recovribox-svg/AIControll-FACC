using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.3.70 P1/P2: the pure rules behind escape teleports and a summon declining an ally's area effect.</summary>
    public sealed class V0370ProposalTests
    {
        [Fact]
        public void MainActionEscapeGivesUpTheSmallerOfMainActionAndEscapeWalk()
        {
            // A Dimension Door (standard) to a withdraw spot worth 30; the best main action 12, the escape walk 8 after it.
            Assert.Equal(22f, ValueModel.TeleportEscapeWorth(30f, 0f, 12f, 8f, spendsMain: true, reserve: 1f), 4);
            // A swift teleport keeps the main action: only the walk's own losses count.
            Assert.Equal(26f, ValueModel.TeleportEscapeWorth(30f, 4f, 12f, 8f, spendsMain: false, reserve: 1f), 4);
            // No escape walk to take after the main action: the teleport competes with the main action alone.
            Assert.Equal(30f, ValueModel.TeleportEscapeWorth(30f, 0f, 12f, 0f, true, 1f), 4);
        }

        /// <summary>★ v0.5.50 review: the one-action decision (max of main, walk, teleport) picks the teleport exactly when its
        /// gross beats main action + escape walk, the plan the unit would otherwise follow.</summary>
        [Theory]
        [InlineData(140.8f, 0f, 150f, true)]     // Orvath at 31 %: no walk out; escape worth 150 beats the 140.8 Fan
        [InlineData(140.8f, 0f, 130f, false)]
        [InlineData(140.8f, 20f, 170f, true)]
        [InlineData(140.8f, 20f, 150f, false)]
        [InlineData(10f, 30f, 45f, true)]        // the walk is worth more than the main action
        [InlineData(10f, 30f, 35f, false)]
        public void DecisionPicksTeleportExactlyWhenItBeatsMainPlusWalk(float main, float walk, float gross, bool teleport)
        {
            float worth = ValueModel.TeleportEscapeWorth(gross, 0f, main, walk, true, 1f);
            Assert.Equal(teleport, worth > Math.Max(main, walk));
            Assert.Equal(teleport, gross > main + walk);
        }

        [Fact]
        public void EscapeWorthIsRestrainedAndNeverNegative()
        {
            Assert.Equal(11f, ValueModel.TeleportEscapeWorth(30f, 0f, 12f, 8f, true, 0.5f), 4);
            Assert.Equal(0f, ValueModel.TeleportEscapeWorth(10f, 12f, 12f, 8f, true, 1f));
            Assert.Equal(0f, ValueModel.TeleportEscapeWorth(10f, 0f, 0f, 0f, false, -1f));
        }

        [Fact]
        public void SummonDeclinesOnlyWhenItsSpellsClearlyBeatTheEffect()
        {
            // Nabasu: Enervation's edge 40 a round against a rage worth 3 a round.
            Assert.True(ValueModel.DeclinesGrant(40f, 3f));
            // Equal or within the margin: keep it.
            Assert.False(ValueModel.DeclinesGrant(3f, 3f));
            Assert.False(ValueModel.DeclinesGrant(3.4f, 3f));
            // Spells worth nothing now: keep it.
            Assert.False(ValueModel.DeclinesGrant(0f, 0f));
        }

        [Fact]
        public void DeclinedEffectComesBackOnlyWhenItClearlyGivesMore()
        {
            Assert.True(ValueModel.ReacceptsGrant(1f, 3f));
            // Between the two thresholds the switch stays as it is (no flip-flop).
            Assert.False(ValueModel.DeclinesGrant(3.2f, 3f));
            Assert.False(ValueModel.ReacceptsGrant(3.2f, 3f));
            Assert.False(ValueModel.ReacceptsGrant(2f, 3f));
        }
    }
}
