using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    // v1.0.7 (v1.0.6 playtest and the adversarial review).
    public class V107ReviewTests
    {
        [Theory]
        [InlineData(0.8f, 2f, true)]      // a Brimorak's Fireball: no wind-up, off 1.2 s before the native time
        [InlineData(2f, 2f, true)]
        [InlineData(2.9f, 2f, true)]
        [InlineData(3.1f, 2f, false)]     // held up by something else
        [InlineData(-0.1f, 2f, false)]
        [InlineData(0f, 0f, true)]
        [InlineData(1f, -1f, false)]      // the native time was not read
        public void OnlyACastsOwnTimeIsRemembered(float seconds, float native, bool kept) =>
            Assert.Equal(kept, CastClockRules.Plausible(seconds, native));

        [Fact]
        public void ABrokenNumberIsNeverRemembered()
        {
            Assert.False(CastClockRules.Plausible(float.NaN, 2f));
            Assert.False(CastClockRules.Plausible(1f, float.NaN));
        }

        [Fact]
        public void TheRememberedTimeSettlesOnTheMeasuredOne()
        {
            float time = 2f;
            for (int i = 0; i < 12; i++) time = CastClockRules.Blend(time, 0.8f);
            Assert.Equal(0.8f, time, 2);
        }

        [Theory]
        [InlineData(2f, 20)]
        [InlineData(1.96f, 20)]
        [InlineData(6f, 60)]
        [InlineData(0f, 0)]
        [InlineData(-1f, 0)]
        public void NativeTimesAreKeyedInTenths(float native, int key) => Assert.Equal(key, CastClockRules.NativeKey(native));

        [Theory]
        [InlineData(true, false, 2f, 4f, true)]       // chosen in reach, now 2 m into a chase with 4 m to go
        [InlineData(true, false, 1.9f, 4f, false)]    // a shuffle
        [InlineData(true, false, 5f, 0.9f, false)]    // nearly there
        [InlineData(true, true, 5f, 4f, false)]       // already acting
        [InlineData(false, false, 5f, 4f, false)]     // its walk was priced when it was chosen
        public void AnActionChosenInPlaceIsDecidedAgainWhenItBecomesAChase(bool inPlace, bool started, float walked, float left, bool again) =>
            Assert.Equal(again, RealTimeReplanRules.ReplanForChase(inPlace, started, walked, left));
    }
}
