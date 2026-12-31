using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.6 review2: the review1 playtest log and the first batch of the foundational valuation brief.</summary>
    public class V106Review2Tests
    {
        [Theory]
        [InlineData("action cooldown", false)]
        [InlineData("waiting for initiative", false)]
        [InlineData("hands busy", false)]
        [InlineData("nauseated", false)]
        [InlineData("moving", true)]
        [InlineData("getting up", true)]
        [InlineData("cannot move", true)]
        [InlineData(null, true)]
        public void AWalkIsHeldOnlyByWhatStopsWalking(string wait, bool holds) => Assert.Equal(holds, ArrivalRule.HoldsWalk(wait));

        [Theory]
        [InlineData(float.NaN, true)]
        [InlineData(float.PositiveInfinity, true)]
        [InlineData(12f, true)]
        [InlineData(11.9f, false)]
        [InlineData(0f, false)]
        public void ASuppressorProtectsWhileItLasts(float left, bool lasts) => Assert.Equal(lasts, SuppressionRules.Lasts(left));

        private static UnlimitedToggleRules.Facts Song() => new UnlimitedToggleRules.Facts { Free = true, Lasting = true, Helps = true };

        [Fact]
        public void AFreeSongStaysOn() => Assert.Null(UnlimitedToggleRules.WhyNot(Song()));

        [Fact]
        public void EachReasonEndsIt()
        {
            var paid = Song(); paid.Free = false;
            var judgment = Song(); judgment.FightOnly = true;
            var mode = Song(); mode.Lasting = false;
            var dirge = Song(); dirge.Helps = false;
            var rage = Song(); rage.StopsCaster = true;
            var lunge = Song(); lunge.TradeOff = true;
            var listed = Song(); listed.Blocked = true;
            foreach (var f in new[] { paid, judgment, mode, dirge, rage, lunge, listed }) Assert.NotNull(UnlimitedToggleRules.WhyNot(f));
        }

        [Theory]
        [InlineData(true, true, false, false, true, true)]
        [InlineData(false, true, false, false, true, false)]   // the setting is off
        [InlineData(true, false, false, false, true, false)]   // the AI does not manage toggles
        [InlineData(true, true, true, false, true, false)]     // still fighting: the game's own rules
        [InlineData(true, true, false, true, true, false)]     // a capital
        [InlineData(true, true, false, false, false, false)]   // the player's character
        public void WhereItMayRun(bool setting, bool manages, bool fighting, bool capital, bool driven, bool expected) =>
            Assert.Equal(expected, UnlimitedToggleRules.Allowed(setting, manages, fighting, capital, driven));
    }
}
