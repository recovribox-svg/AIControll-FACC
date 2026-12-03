using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ Spell Dance: pricing one choice of a set that ends them all, and the dance's own worth.</summary>
    public sealed class SpellDanceRulesTests
    {
        [Theory]
        [InlineData(10f, 0.9f)]
        [InlineData(2f, 0.5f)]
        [InlineData(1f, 0f)]     // the last round: use it or lose it
        [InlineData(0.5f, 0f)]
        public void LaterShareIsTheRoundsLeftAfterThisOne(float rounds, float expected)
        {
            Assert.Equal(expected, SpellDanceRules.LaterShare(rounds), 4);
        }

        [Fact]
        public void LoneChoicePaysNothing()
        {
            Assert.Equal(0f, SpellDanceRules.Charge(new[] { 30f }, 0, 10f));
        }

        [Fact]
        public void ChargeIsTheBestOtherChoiceLater()
        {
            // Door 40, Haste 30, Blur 12 now; 10 rounds left: later shares 0.9.
            float[] now = { 40f, 30f, 12f };
            Assert.Equal(27f, SpellDanceRules.Charge(now, 0, 10f), 3);   // the Door gives up Haste later
            Assert.Equal(36f, SpellDanceRules.Charge(now, 1, 10f), 3);   // Haste gives up the Door later
            Assert.Equal(36f, SpellDanceRules.Charge(now, 2, 10f), 3);
        }

        [Fact]
        public void BetterChoiceNowStillWins()
        {
            float[] now = { 40f, 30f };
            float door = now[0] - SpellDanceRules.Charge(now, 0, 10f);
            float haste = now[1] - SpellDanceRules.Charge(now, 1, 10f);
            Assert.True(door > 0f);
            Assert.True(door > haste);
        }

        [Fact]
        public void NoChargeInTheLastRound()
        {
            Assert.Equal(0f, SpellDanceRules.Charge(new[] { 40f, 30f }, 0, 1f));
        }

        [Fact]
        public void NegativeOrUnknownValuesAreNotCharged()
        {
            Assert.Equal(0f, SpellDanceRules.Charge(new[] { 10f, -5f, float.NaN }, 0, 10f));
        }

        [Fact]
        public void DanceIsWorthItsBestChoiceFromNextRound()
        {
            Assert.Equal(27f, SpellDanceRules.OptionValue(new[] { 30f, 12f, 0f }, 10f), 3);
            Assert.Equal(0f, SpellDanceRules.OptionValue(new[] { 30f }, 1f));
            Assert.Equal(0f, SpellDanceRules.OptionValue(new float[0], 10f));
        }

        [Theory]
        [InlineData(0.6f, 4, 0.4f)]
        [InlineData(0.6f, 0, 0.6f)]
        [InlineData(0.2f, 8, 0.05f)]    // a natural 20 still hits
        [InlineData(0.03f, 8, 0.03f)]   // never raised by a bonus
        [InlineData(0.9f, -4, 0.95f)]   // a penalty caps at 95 %
        public void ArmorBonusShiftsTheD20(float hit, int bonus, float expected)
        {
            Assert.Equal(expected, ValueModel.HitAfterArmorBonus(hit, bonus), 4);
        }
    }
}
