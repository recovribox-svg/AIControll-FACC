using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.6 review3: Kitchen Sink's firearm rules as numbers.</summary>
    public class FirearmRulesTests
    {
        [Theory]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        [InlineData(5, false)]
        public void OnlyTheFirstIncrement_IsAgainstTouch(int increment, bool touch) =>
            Assert.Equal(touch, FirearmRules.AgainstTouch(increment));

        [Theory]
        [InlineData(0.95f, 1, 0.95f)]
        [InlineData(0.95f, 4, 0.8f)]
        [InlineData(0.5f, 4, 0.5f)]
        [InlineData(1f, 0, 1f)]
        [InlineData(0.95f, 30, 0f)]
        public void AMisfire_MissesWhateverTheBonus(float chance, int misfire, float expected) =>
            Assert.Equal(expected, FirearmRules.HitChance(chance, misfire), 3);

        [Fact]
        public void AWorkingGun_RisksNothing() =>
            Assert.Equal(0f, FirearmRules.ShotRisk(4, broken: false, shots: 4, blastHarm: 50f, destroyed: true, perRound: 40f, rounds: 4f));

        [Fact]
        public void ABrokenGun_RisksMoreWithMoreShots_AndTheGunItself()
        {
            float one = FirearmRules.ShotRisk(3, true, 1, 20f, false, 30f, 3f);
            float four = FirearmRules.ShotRisk(3, true, 4, 20f, false, 30f, 3f);
            float lost = FirearmRules.ShotRisk(3, true, 1, 20f, true, 30f, 3f);
            Assert.Equal(3f, one, 3);
            Assert.True(four > one * 3f && four < one * 4f);
            Assert.Equal(16.5f, lost, 3);
        }

        [Theory]
        [InlineData(30f, 20f, 1f, 0f)]     // the last round: nothing left to shoot after the repair
        [InlineData(30f, 20f, 3f, 20f)]
        [InlineData(30f, 20f, 10f, 30f)]   // at most three rounds ahead
        [InlineData(20f, 30f, 4f, 0f)]
        [InlineData(30f, -10f, 2f, 30f)]
        public void Repairing_IsWorthTheRoundsAfterIt(float repaired, float broken, float rounds, float expected) =>
            Assert.Equal(expected, FirearmRules.RepairWorth(repaired, broken, rounds), 3);

        [Fact]
        public void ASharedPool_GivesWhatMissesToTheNextHit()
        {
            Assert.Equal(0f, ChannelSmiteRules.PoolShare(null, false));
            Assert.Equal(0.6f, ChannelSmiteRules.PoolShare(new[] { 0.6f }, false), 3);
            Assert.Equal(1f, ChannelSmiteRules.PoolShare(new[] { 1f, 1f, 1f }, false), 3);
            Assert.Equal(1f - 0.75f * 0.5f, ChannelSmiteRules.PoolShare(new[] { 0.5f, 0.5f }, false), 3);
            Assert.Equal(1f - 0.5f * 0.5f, ChannelSmiteRules.PoolShare(new[] { 0.5f, 0.5f }, true), 3);
        }

        [Fact]
        public void DeadShot_IsOneHitPlusTheDiceOfEveryFurtherHit()
        {
            Assert.Equal(12f, FirearmRules.DeadShotDamage(1f, 1f, 12f, 6.5f), 3);
            Assert.Equal(12f + 2f * 6.5f, FirearmRules.DeadShotDamage(1f, 3f, 12f, 6.5f), 3);
            Assert.Equal(0f, FirearmRules.DeadShotDamage(0f, 0f, 12f, 6.5f), 3);
        }
    }
}
