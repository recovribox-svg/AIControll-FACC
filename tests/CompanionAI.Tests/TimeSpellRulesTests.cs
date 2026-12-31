using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.6 review2: Chronomancy's Borrow Swift and Regress.</summary>
    public class TimeSpellRulesTests
    {
        [Fact]
        public void ABorrowedAction_IsWorthTheBestOneLeft_LessItsPrice()
        {
            Assert.Equal(12f - 6f / 80f * 40f, TimeSpellRules.BorrowWorth(12f, 6f, 80f, 40f), 4);
            Assert.Equal(12f, TimeSpellRules.BorrowWorth(12f, 0f, 80f, 40f));
        }

        [Theory]
        [InlineData(0f, 6f, 80f)]     // nothing to use it for
        [InlineData(12f, 6f, 6f)]     // the price would take what is left
        [InlineData(2f, 6f, 20f)]     // it costs more than it gives
        [InlineData(12f, 6f, 0f)]
        public void NothingIsBorrowed_ForNothing(float best, float price, float left) =>
            Assert.Equal(0f, TimeSpellRules.BorrowWorth(best, price, left, 40f));

        [Theory]
        [InlineData(0d, false, 0)]
        [InlineData(11.9d, false, 0)]
        [InlineData(12d, false, 1)]
        [InlineData(40d, false, 3)]
        [InlineData(40d, true, 0)]
        public void AReturnCostsALevelForEveryTwoRounds(double seconds, bool mythic, int levels) =>
            Assert.Equal(levels, TimeSpellRules.RegressLevels(seconds, mythic));

        [Fact]
        public void AReturn_GivesTheRecordedHitPoints_LessWhatItsLevelsTake()
        {
            Assert.Equal(70f, TimeSpellRules.RegressHeal(90f, 20f, 100f, 0, 12, 0f));
            Assert.Equal(55f, TimeSpellRules.RegressHeal(90f, 20f, 100f, 2, 12, 15f));
            Assert.Equal(60f, TimeSpellRules.RegressHeal(90f, 20f, 80f, 0, 12, 0f));   // no more than it has room for
            Assert.Equal(0f, TimeSpellRules.RegressHeal(30f, 40f, 100f, 0, 12, 0f));   // it was worse off then
            Assert.Equal(0f, TimeSpellRules.RegressHeal(90f, 20f, 100f, 12, 12, 0f));  // the levels would kill it
        }
    }
}
