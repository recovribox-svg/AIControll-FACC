using System;
using System.Linq;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.3: the pure rules behind the player reports of December 2026.</summary>
    public class V103FeedbackRulesTests
    {
        [Theory]
        [InlineData(10f, 0f, 7f)]
        [InlineData(10f, 4f, 4.2f)]     // what the walk costs the party stays in full
        [InlineData(3f, 5f, 0f)]
        [InlineData(0f, 0f, 0f)]
        [InlineData(float.NaN, 0f, 0f)]
        [InlineData(float.PositiveInfinity, 0f, 0f)]
        public void AnIdleSummonCountsLittleOfItsOwnRisk(float cost, float leavesAllies, float expected) =>
            Assert.Equal(expected, ValueModel.IdleSummonRelief(cost, leavesAllies), 3);

        [Fact]
        public void AnAdvanceRepricedWithItsPathsAttacksIsNotDroppedAsRefused()
        {
            // The refused plan gives no recovery key when only its price was wrong (TacticalEngine, preflight).
            var repriced = new[] { "move:adv:A" };
            var result = SelectedApproachFilter.Apply(new[] { "refused" }, l => l.FirstOrDefault(), s => s == "refused",
                s => false, hasUsefulAction: l => l.Count != 0, idleFallback: () => repriced,
                recoveryKey: s => s == "refused" ? null : s);
            Assert.Equal(repriced, result);
        }

        [Fact]
        public void AControlReSavedEachRoundIsNotThreeCertainRounds()
        {
            Assert.Equal(3f, ControlHoldRules.Held(3f, float.NaN));
            Assert.Equal(3f, ControlHoldRules.Held(3f, 0f), 3);
            float half = ControlHoldRules.Held(3f, 0.5f);
            Assert.InRange(half, 1f, 2f);
            Assert.True(ControlHoldRules.Held(3f, 0.8f) < half);
            Assert.Equal(0f, ControlHoldRules.Held(0f, 0.5f));
            Assert.Equal(0f, ControlHoldRules.Held(float.NaN, 0.5f));
        }

        [Fact]
        public void TakingOverTheLastEnemyIsWorthNothing()
        {
            Assert.Equal(0f, ControlHoldRules.TurnedRounds(3f, 4f, 50f, 50f));
            Assert.Equal(2f, ControlHoldRules.TurnedRounds(3f, 4f, 50f, 100f), 3);
            Assert.Equal(3f, ControlHoldRules.TurnedRounds(3f, 6f, 10f, 100f), 3);
            Assert.Equal(0f, ControlHoldRules.TurnedRounds(3f, 4f, 10f, 0f));
        }

        [Fact]
        public void AMarkThatSpendsSomethingNeverLeavesALivingHolder()
        {
            Assert.Equal(0f, ControlHoldRules.MarkMoveGain(false, 100f, 1f, 9));
            Assert.Equal(0f, ControlHoldRules.MarkMoveGain(true, 100f, 1f, 0));
            Assert.Equal(0f, ControlHoldRules.MarkMoveGain(true, 10f, 9.5f, 9));
            Assert.True(ControlHoldRules.MarkMoveGain(true, 30f, 5f, 9) > 0f);
        }

        [Theory]
        [InlineData(false, false, 5, 5, true)]    // Enlarge Person: a Large rider on a Large horse
        [InlineData(false, false, 4, 5, false)]   // a Medium rider keeps its seat
        [InlineData(true, false, 6, 4, false)]    // a bigger mount carries on
        [InlineData(true, false, 4, 4, true)]     // a reduced mount does not
        [InlineData(true, true, 6, 4, true)]      // no riding a polymorphed mount
        public void ABuffEndsTheRideByTheGamesSizeRule(bool mount, bool form, int size, int other, bool ends) =>
            Assert.Equal(ends, RideSafetyRules.Ends(mount, form, size, other));

        [Fact]
        public void ABuffThatKeepsTheSizeKeepsTheRide()
        {
            Assert.False(RideSafetyRules.Ends(false, false, null, 5));
            Assert.False(RideSafetyRules.Ends(false, true, null, 5));
        }

        [Fact]
        public void InstantTogglesSwitchOnlyForAClearGain()
        {
            Assert.True(InstantToggleRules.WorthSwitching(1f, 0f));
            Assert.False(InstantToggleRules.WorthSwitching(0f, -5f));
            Assert.False(InstantToggleRules.WorthSwitching(11f, 10f));
            Assert.True(InstantToggleRules.WorthSwitching(14f, 10f));
            Assert.Equal(0f, InstantToggleRules.MetamagicGain(0x10));
            Assert.True(InstantToggleRules.MetamagicGain(0x1) > 0f);
            Assert.Equal(1f, InstantToggleRules.MetakinesisFactor(true) * InstantToggleRules.MetakinesisFactor(false), 4);
        }

        [Fact]
        public void AnArmourDropHelpsByTheRollsItTurns()
        {
            Assert.Equal(4f, InstantToggleRules.ArmorDropGain(4f, 10f, 0.5f), 3);   // 50 % -> 70 %
            Assert.Equal(0f, InstantToggleRules.ArmorDropGain(4f, 10f, 0.95f), 3);
            Assert.Equal(0f, InstantToggleRules.ArmorDropGain(4f, 0f, 0.5f));
        }

        [Fact]
        public void AFreeLastingFormIsWeighedBeyondThisFight()
        {
            Assert.Equal(2f, ValueModel.LastingFormRounds(2f, false));
            Assert.Equal(6f, ValueModel.LastingFormRounds(2f, true));
            Assert.Equal(8f, ValueModel.LastingFormRounds(8f, true));
        }

        [Fact]
        public void BreathOfLifeBringsBackOnlyABodyItCanLiftAboveConstitution()
        {
            // 5d8 + 11: about 33.5, spread 5.1; Constitution 14.
            Assert.True(ResurrectionRules.LastBreathChance(-20f, 14f, 33.5f, 5.1f) > 0.95f);
            Assert.True(ResurrectionRules.LastBreathChance(-90f, 14f, 33.5f, 5.1f) < 0.01f);
            Assert.InRange(ResurrectionRules.LastBreathChance(-47f, 14f, 33.5f, 5.1f), 0.4f, 0.6f);
            Assert.Equal(1f, ResurrectionRules.LastBreathChance(-10f, 14f, 60f, 0f));
            Assert.Equal(0f, ResurrectionRules.LastBreathChance(-10f, 14f, float.NaN, 5f));
        }

        [Fact]
        public void TheRulesAllocateNothing()
        {
            float sink = 0f;
            void Run()
            {
                for (int i = 0; i < 1000; i++)
                    sink += ControlHoldRules.Held(3f, 0.4f) + ControlHoldRules.TurnedRounds(3f, 4f, i, 2000f) +
                            InstantToggleRules.ArmorDropGain(2f, 10f, 0.5f) + ResurrectionRules.LastBreathChance(-20f, 14f, 33f, 5f) +
                            (RideSafetyRules.Ends(false, false, 5, 5) ? 1f : 0f);
            }
            Run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run();
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(sink > 0f);
        }
    }
}
