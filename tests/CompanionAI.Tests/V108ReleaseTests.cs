using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.8 release (review3 playtest and the author's defaults).</summary>
    public class V108ReleaseTests
    {
        [Theory]
        [InlineData(0.3f, 0.405f, false, 0.3f)]     // it acted: the interval alone
        [InlineData(0.3f, 0.405f, true, 0.905f)]    // nothing to do: the old pace
        [InlineData(0.3f, 0f, true, 0.5f)]
        [InlineData(1.2f, 0.1f, true, 1.3f)]        // a longer setting holds for both
        [InlineData(1.2f, 0.1f, false, 1.2f)]
        public void Wait_IsShortOnlyAfterAnAction(float interval, float offset, bool idle, float expected) =>
            Assert.Equal(expected, RealTimePacing.Wait(interval, offset, idle), 3);

        [Theory]
        [InlineData(0.02f, 60f, 10.5f, true)]       // Orvath at 2 %
        [InlineData(-0.1f, 60f, 10.5f, true)]       // down already
        [InlineData(0.39f, 20f, 10f, true)]
        [InlineData(0.40f, 60f, 10f, false)]        // hurt, in no such danger
        [InlineData(0.02f, 8f, 10.5f, false)]       // the quick action is worth more
        public void UrgentHeal_GoesBeforeAQuickAction(float hp, float heal, float quick, bool expected) =>
            Assert.Equal(expected, HealOrderRules.UrgentBeforeQuick(hp, heal, quick));

        [Fact]
        public void NewDefaults_ReplaceOnlyTheOldOnes()
        {
            Assert.Equal(60, SettingsSanitizer.NewPotionDefault(50));
            Assert.Equal(40, SettingsSanitizer.NewPotionDefault(40));
            Assert.Equal(0.3f, SettingsSanitizer.NewIntervalDefault(0.5f), 4);
            Assert.Equal(0.8f, SettingsSanitizer.NewIntervalDefault(0.8f), 4);
            Assert.Equal(0.3f, SettingsSanitizer.ClampDecisionInterval(SettingsSanitizer.DefaultDecisionInterval), 4);
            Assert.Equal(60, SettingsSanitizer.ClampPotionHealThreshold(SettingsSanitizer.DefaultPotionHealPercent));
        }
    }
}
