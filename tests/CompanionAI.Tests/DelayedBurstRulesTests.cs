using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.9.0 M4.3: Unholy Nimbus and other delayed self-centred bursts that reach allies.</summary>
    public sealed class DelayedBurstRulesTests
    {
        [Fact]
        public void Travel_IsSixSecondsOfWalkingPerRound()
        {
            // A Nalfeshnee (40 ft) walks 4.064 m/s: 24.4 m in a round. Nothing for a unit that cannot walk.
            Assert.Equal(24.384f, DelayedBurstRules.Travel(4.064f, 1f), 3);
            Assert.Equal(0f, DelayedBurstRules.Travel(0f, 1f));
            Assert.Equal(0f, DelayedBurstRules.Travel(float.NaN, 1f));
            Assert.Equal(0f, DelayedBurstRules.Travel(3f, 0f));
        }

        [Fact]
        public void ClearDistance_CountsRadiusBothTravelsBodiesAndMargin()
        {
            // Unholy Nimbus: 60 ft (18.288 m), the Nalfeshnee's round (24.384 m), a 30 ft ally's round (18.288 m), bodies 2 m.
            float clear = DelayedBurstRules.ClearDistance(18.288f, 24.384f, 18.288f, 2f);
            Assert.Equal(18.288f + 24.384f + 18.288f + 2f + DelayedBurstRules.SafetyMargin, clear, 3);
            // Negative or unknown parts count as nothing, never shrink the distance.
            Assert.Equal(10f + DelayedBurstRules.SafetyMargin, DelayedBurstRules.ClearDistance(10f, -5f, float.NaN, -1f), 4);
        }

        [Theory]
        [InlineData(70f, 64.46f, true)]
        [InlineData(64.46f, 64.46f, false)]   // on the edge is not clear
        [InlineData(30f, 64.46f, false)]
        [InlineData(float.NaN, 64.46f, false)]
        [InlineData(70f, float.NaN, false)]
        public void IsClear_OnlyBeyondTheDistance(float distance, float clear, bool expected)
        {
            Assert.Equal(expected, DelayedBurstRules.IsClear(distance, clear));
        }

        [Fact]
        public void Retention_HeldEnemiesStayMobileOnesMayLeave()
        {
            Assert.Equal(0f, DelayedBurstRules.Retention(0, 0));
            Assert.Equal(1f, DelayedBurstRules.Retention(3, 0), 4);
            Assert.Equal(0.5f, DelayedBurstRules.Retention(0, 4), 4);
            Assert.Equal(0.75f, DelayedBurstRules.Retention(2, 2), 4);
            Assert.Equal(0.5f, DelayedBurstRules.Retention(-1, 2), 4);
        }

        [Fact]
        public void WarmPath_AllocatesNothing()
        {
            float sink = 0f;
            for (int i = 0; i < 100; i++)
                sink += DelayedBurstRules.ClearDistance(18f, DelayedBurstRules.Travel(4f, 1f), 18f, 2f) + DelayedBurstRules.Retention(i, 3);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                float clear = DelayedBurstRules.ClearDistance(18f, DelayedBurstRules.Travel(4f, 1f), 18f, 2f);
                if (DelayedBurstRules.IsClear(i, clear)) sink += DelayedBurstRules.Retention(i % 5, 3);
            }
            long after = System.GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
            Assert.True(sink > 0f);
        }
    }
}
