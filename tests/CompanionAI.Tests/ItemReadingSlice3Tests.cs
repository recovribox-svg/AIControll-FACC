using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class ItemReadingSlice3Tests
    {
        [Fact]
        public void MovementSpeedValue_CreditsOnlyMeleeNeedingGapClosure()
        {
            // Ranged units and melee already in reach get exact 0
            Assert.Equal(0f, ItemReadingRules.MovementSpeedValue(30f, isMelee: false, distanceToEnemy: 15f, meleeReach: 1.8f, moveRangeMeters: 9f, meleeOffencePerRound: 40f, expectedRounds: 3f));
            Assert.Equal(0f, ItemReadingRules.MovementSpeedValue(30f, isMelee: true, distanceToEnemy: 1.9f, meleeReach: 1.8f, moveRangeMeters: 9f, meleeOffencePerRound: 40f, expectedRounds: 3f));
            Assert.Equal(0f, ItemReadingRules.MovementSpeedValue(0f, isMelee: true, distanceToEnemy: 15f, meleeReach: 1.8f, moveRangeMeters: 9f, meleeOffencePerRound: 40f, expectedRounds: 3f));
            Assert.Equal(0f, ItemReadingRules.MovementSpeedValue(30f, isMelee: true, distanceToEnemy: 15f, meleeReach: 1.8f, moveRangeMeters: 9f, meleeOffencePerRound: 0f, expectedRounds: 3f));

            // Out of reach melee needing gap closure gets positive bounded credit monotonic in speed gain
            float shortGap = ItemReadingRules.MovementSpeedValue(10f, isMelee: true, distanceToEnemy: 13f, meleeReach: 1.8f, moveRangeMeters: 9.1f, meleeOffencePerRound: 40f, expectedRounds: 3f);
            float longStride = ItemReadingRules.MovementSpeedValue(30f, isMelee: true, distanceToEnemy: 13f, meleeReach: 1.8f, moveRangeMeters: 9.1f, meleeOffencePerRound: 40f, expectedRounds: 3f);
            Assert.True(shortGap > 0f);
            Assert.True(longStride > shortGap);
            Assert.True(longStride < 40f); // stays below a full extra melee round
        }

        [Fact]
        public void MovementSpeedValue_ZeroWarmAllocations()
        {
            for (int i = 0; i < 100; i++)
                ItemReadingRules.MovementSpeedValue(30f, isMelee: true, distanceToEnemy: 15f, meleeReach: 1.8f, moveRangeMeters: 9f, meleeOffencePerRound: 35f, expectedRounds: 3f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            float acc = 0f;
            for (int i = 0; i < 10000; i++)
                acc += ItemReadingRules.MovementSpeedValue(30f, isMelee: true, distanceToEnemy: 15f, meleeReach: 1.8f, moveRangeMeters: 9f, meleeOffencePerRound: 35f, expectedRounds: 3f);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(acc > 0f);
            Assert.Equal(0L, allocated);
        }
    }
}
