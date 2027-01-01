using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    // v1.0.7 review2 (v1.0.7 review1 playtest): bond recasts, and reach for a unit that is held.
    public class V107Review2Tests
    {
        private static readonly int[] Costs = { 1, 2, 1, 1 };                    // shock, shocking burst, flaming, frost
        private static readonly float[] Gains = { 5.9f, 6.5f, 2f, 2f };
        private static readonly float[] Plain = { 1f, 2f, 3f };

        [Fact]
        public void PropertiesThatEndEachOtherAreNotPlannedTogether()
        {
            Assert.Equal(1 | 2, BondRules.Choose(3, 4, Costs, Gains, Plain, 4, 0, out _));
            int[] apart = { 2, 1, 0, 0 };
            Assert.Equal(1 | 4 | 8, BondRules.Choose(3, 4, Costs, Gains, Plain, 4, 0, out float worth, excludes: apart));
            Assert.Equal(9.9f, worth, 3);
        }

        [Fact]
        public void WhatThePlayerPutOnStaysEvenSo() =>
            Assert.Equal(1 | 2, BondRules.Choose(3, 4, Costs, Gains, Plain, 4, 1 | 2, out _, excludes: new[] { 2, 1, 0, 0 }));

        [Theory]
        [InlineData(24f, 20f, 0f, 6f, 5f, false)]   // a fifth better: not worth a use and an action
        [InlineData(27f, 20f, 0f, 6f, 5f, true)]    // a third better
        [InlineData(43f, 40f, 30f, 6f, 5f, false)]  // on top of a weapon worth 30: 13 against 10 is clearly better, 43 against 40 is not
        [InlineData(46f, 40f, 30f, 6f, 5f, true)]
        [InlineData(20f, 0f, 5f, 6f, 5f, true)]     // what is on now does harm
        [InlineData(24f, 20f, 0f, 6f, 1f, true)]    // it ends with this round anyway
        public void ABondThatIsOnIsReplacedForAClearGain(float with, float now, float bare, float rounds, float left, bool cast) =>
            Assert.Equal(cast, BondRules.CastWorth(with, now, bare, rounds, left) > 0f);

        [Theory]
        [InlineData(false, false, 6f, 0f, 0f)]      // Wenduag, holding a grapple
        [InlineData(false, true, 6f, 9f, 0f)]
        [InlineData(true, false, 12f, 0f, 0f)]      // cannot walk, and the new reach does not cover it
        [InlineData(true, false, 3f, 0f, 40f)]      // cannot walk, and now it does
        [InlineData(true, false, 1.8f, 0f, 0f)]     // in reach already
        public void ReachIsWorthTheAttacksItAdds(bool attacks, bool walks, float distance, float move, float expected) =>
            Assert.Equal(expected, ItemReadingRules.ReachValue(5f, attacks, walks, distance, 1.8f, move, 40f, 3f), 3);

        [Fact]
        public void AWalkersReachIsPricedAsBefore() =>
            Assert.Equal(ItemReadingRules.MovementSpeedValue(5f, true, 13f, 1.8f, 9f, 40f, 3f), ItemReadingRules.ReachValue(5f, true, true, 13f, 1.8f, 9f, 40f, 3f), 3);

        [Fact]
        public void TheRulesDoNotAllocate()
        {
            int[] apart = { 2, 1, 0, 0 };
            float sum = 0f;
            void Run() => sum += BondRules.Choose(3, 4, Costs, Gains, Plain, 4, 0, out _, null, int.MaxValue, apart) +
                                 BondRules.CastWorth(24f, 20f, 0f, 6f, 5f) + ItemReadingRules.ReachValue(5f, true, false, 3f, 1.8f, 0f, 40f, 3f);
            for (int i = 0; i < 200; i++) Run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) Run();
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 256, "allocated");
            Assert.True(sum > 0f);
        }
    }
}
