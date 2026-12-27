using System;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.3 review5: the pure rules behind the pit and Death from Above briefs, the review4 log fixes and the audit.</summary>
    public sealed class V103Review5Tests
    {
        // --- pits ---

        [Theory]
        [InlineData(1, false, 0, false)]
        [InlineData(1, false, PitRules.RecoveryRounds - 1, false)]
        [InlineData(1, false, PitRules.RecoveryRounds, true)]   // the pause has an end, whatever the party's state
        [InlineData(0, false, 9, false)]
        [InlineData(3, true, 0, true)]
        public void AHurtPartyGetsAPauseThatEnds(int trapped, bool fit, int waited, bool release)
        {
            Assert.Equal(release, PitRules.ShouldRelease(trapped, 0, fit, false, waited));
            Assert.False(PitRules.ShouldRelease(trapped, 1, fit, false, waited));   // somebody is there to fight
        }

        [Fact]
        public void EveryProbeForADismissalLiesInsideThePit()
        {
            PitRules.DismissProbe(0, 3f, out float x, out float z);
            Assert.Equal(0f, x);
            Assert.Equal(0f, z);
            var seen = new System.Collections.Generic.HashSet<(int, int)>();
            for (int i = 0; i < PitRules.DismissProbes; i++)
            {
                PitRules.DismissProbe(i, 3f, out x, out z);
                Assert.True(x * x + z * z <= 3f * 3f * 0.82f);
                Assert.True(seen.Add(((int)Math.Round(x * 100), (int)Math.Round(z * 100))), "a probe repeats another");
            }
        }

        // --- Death from Above ---

        [Fact]
        public void TheBackLineIsWorthMoreOnlyWhileNobodyHoldsIt()
        {
            Assert.Equal(1f + GriffonAttackRules.BacklineCredit, GriffonAttackRules.BacklineFactor(0f, false, false), 4);   // a caster
            Assert.Equal(1f + GriffonAttackRules.BacklineCredit, GriffonAttackRules.BacklineFactor(1f, true, false), 4);    // an archer
            Assert.Equal(1f, GriffonAttackRules.BacklineFactor(1f, false, false), 4);                                       // a melee fighter
            Assert.Equal(1f, GriffonAttackRules.BacklineFactor(0f, false, true));
            Assert.Equal(1f, GriffonAttackRules.BacklineFactor(float.NaN, false, false));
            Assert.InRange(GriffonAttackRules.BacklineFactor(0.5f, false, false), 1.001f, 1f + GriffonAttackRules.BacklineCredit);
        }

        [Fact]
        public void AChargeNeverOutscoresALeapThatIsWorthMaking()
        {
            Assert.Equal(30f, GriffonAttackRules.OverCharge(20f, 30f));
            Assert.Equal(20f, GriffonAttackRules.OverCharge(20f, 10f));
            Assert.Equal(-5f, GriffonAttackRules.OverCharge(-5f, 30f));   // a leap that costs more than it gives is not lifted
        }

        [Theory]
        [InlineData(true, false, false, true, true)]
        [InlineData(false, false, false, true, false)]   // without Pounce the leap is one attack
        [InlineData(true, true, false, true, false)]     // it can leap now
        [InlineData(true, false, true, true, false)]     // badly hurt: no waiting for a dive
        [InlineData(true, false, false, false, false)]
        public void OnlyAPouncerWaitsForItsLeap(bool pounce, bool now, bool hurt, bool landing, bool waits) =>
            Assert.Equal(waits, GriffonAttackRules.WaitsForLeap(pounce, now, hurt, landing));

        // --- curses ---

        [Fact]
        public void ACurseTakesOnlyThePartItReaches()
        {
            Assert.Equal(0f, CounterBuffRules.CurseShare(0f, 0f, 1f, false), 4);
            Assert.Equal(0.25f, CounterBuffRules.CurseShare(0.25f, 0f, 1f, false), 4);
            Assert.Equal(0.5f, CounterBuffRules.CurseShare(0f, 0.5f, 1f, false), 4);
            Assert.Equal(0f, CounterBuffRules.CurseShare(0f, 0.5f, 0f, false), 4);    // missed attacks of a pure caster
            Assert.Equal(0.8f, CounterBuffRules.CurseShare(0f, 0f, 0f, true), 4);     // a silenced one
            Assert.Equal(0f, CounterBuffRules.CurseShare(0f, 0f, 1f, true), 4);       // a silenced fighter
            Assert.Equal(0.9f, CounterBuffRules.CurseShare(1f, 1f, 1f, true), 4);
            Assert.InRange(CounterBuffRules.CurseShare(float.NaN, float.NaN, float.NaN, true), 0f, 0.9f);
        }

        // --- suggested settings ---

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(3, false)]
        [InlineData(4, true)]
        public void AMonkDipIsNotAnUnarmedBuild(int levels, bool trained) =>
            Assert.Equal(trained, SuggestedSettingsRules.TrainedBareHands(levels));

        [Fact]
        public void TheRulesAllocateNothing()
        {
            float sum = 0f;
            void Work()
            {
                for (int i = 0; i < 1000; i++)
                {
                    PitRules.DismissProbe(i % PitRules.DismissProbes, 3f, out float x, out float z);
                    sum += x + z + GriffonAttackRules.BacklineFactor(0.5f, false, false) + GriffonAttackRules.OverCharge(i, 5f) +
                           CounterBuffRules.CurseShare(0.1f, 0.2f, 0.5f, false) + (PitRules.ShouldRelease(1, 0, false, false, i) ? 1f : 0f);
                }
            }
            Work();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Work();
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 256, "the rules allocate");
            Assert.False(float.IsNaN(sum));
        }
    }
}
