using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.4 (author request): arrows, bonds, injuries and the switches that were left to the player.</summary>
    public class V104ChoiceTests
    {
        private static WeaponLine Bow() => new WeaponLine
        {
            AttackBonus = 15f, ArmorClass = 25f, Raw = 10f, GameHit = 10f, Reduction = 0f, PhysicalFactor = 1f, Threat = 0.05f, Keep = 1f, CritMultiplier = 3
        };

        private static float Damage(in WeaponLine line, in WeaponChange change) =>
            WeaponEffectRules.Line(line, change, 0f, 0f, 1f, 1f, out _, out _, out _);

        [Fact]
        public void FlamingAddsItsDiceForEachHitOnly()
        {
            var line = Bow();
            float plain = WeaponEffectRules.Line(line, default, 0f, 0f, 1f, 1f, out float hit, out _, out _);
            Assert.Equal(0.55f, hit, 3);
            Assert.Equal(plain + 0.55f * 3.5f, Damage(line, new WeaponChange { Extra = 3.5f }), 3);
        }

        [Fact]
        public void AnEnhancementHelpsMostPastDamageReduction()
        {
            var line = Bow();
            line.Reduction = 10f;
            line.GameHit = 0f;
            Assert.Equal(0f, Damage(line, default), 3);
            Assert.True(Damage(line, new WeaponChange { Flat = 2f, Attack = 2f }) > 1f);
        }

        [Fact]
        public void KeenDoublesOnceAndGoesBack()
        {
            Assert.Equal(0.2f, WeaponEffectRules.Threat(0.1f, false, 1), 3);
            Assert.Equal(0.1f, WeaponEffectRules.Threat(0.1f, true, 1), 3);
            Assert.Equal(0.05f, WeaponEffectRules.Threat(0.1f, true, -1), 3);
        }

        [Fact]
        public void BrilliantEnergyNeverHitsUndead()
        {
            Assert.True(Damage(Bow(), new WeaponChange { ArmorDrop = 8f }) > Damage(Bow(), default));
            Assert.Equal(0f, Damage(Bow(), new WeaponChange { ArmorDrop = 8f, Misses = 1 }), 3);
        }

        [Fact]
        public void AddingAndTakingAwayAChangeLeavesNothing()
        {
            var c = new WeaponChange { Attack = 1f, Flat = 1f, Extra = 3.5f, Keen = 1, Attacks = 1f, Misses = 1, IgnoresConcealment = 1, CritMultiplier = 1 };
            var sum = new WeaponChange();
            sum.Add(c);
            sum.Add(c, -1f);
            Assert.True(sum.IsNothing);
        }

        [Theory]
        [InlineData(false, 20, 20, 0.2f, false, false)]   // bought arrows: never in an easy fight
        [InlineData(false, 20, 20, 1f, false, true)]
        [InlineData(false, 3, 20, 0.6f, false, false)]    // few left, a middling fight
        [InlineData(false, 3, 20, 0.1f, true, true)]      // a boss
        [InlineData(true, 20, 20, 0.2f, false, true)]     // a full quiver that refills on rest
        [InlineData(true, 3, 20, 0.2f, false, false)]
        [InlineData(true, 0, 20, 1f, true, false)]
        public void ArrowsAreKeptForTheFightsThatNeedThem(bool restores, int left, int full, float difficulty, bool boss, bool shot) =>
            Assert.Equal(shot, ArrowRules.Share(false, restores, left, full, 2f, difficulty, boss) > 0f);

        [Fact]
        public void ABondTakesTheSetThatFitsItsPoints()
        {
            // Speed (3), flaming (1), holy (2), keen (1); a +1 weapon and 3 points.
            int[] costs = { 3, 1, 2, 1 };
            float[] plain = { 2f, 4f, 6f, 8f, 10f };
            Assert.Equal(1, BondRules.Choose(3, 4, costs, new[] { 20f, 3f, 7f, 2.5f }, plain, 4, 0, out float worth));
            Assert.Equal(20f, worth, 3);
            // Fire-proof evil enemies: holy and one plain point (7 + 2) beat holy and keen (7 + 1) or three plain ones (6).
            Assert.Equal(4, BondRules.Choose(3, 4, costs, new[] { 5f, 0f, 7f, 1f }, plain, 4, 0, out worth));
            Assert.Equal(9f, worth, 3);
            // A +5 weapon has no room for plain points: the properties take them all.
            Assert.Equal(4 | 8, BondRules.Choose(3, 0, costs, new[] { 5f, 0f, 7f, 1f }, plain, 4, 0, out _));
            // What the player put on stays.
            Assert.Equal(2, BondRules.Choose(1, 4, costs, new[] { 20f, 0f, 7f, 1f }, plain, 4, 2, out _) & 2);
        }

        [Theory]
        [InlineData(true, true, 0f, false, false, 0.05f)]    // in melee: half speed takes next to nothing
        [InlineData(true, true, 0f, true, false, 0.2f)]      // but it cannot turn to the back line
        [InlineData(true, false, 8f, false, false, 0.25f)]   // it has to charge
        [InlineData(true, false, 14f, false, false, 0.8f)]   // it does not arrive this round
        [InlineData(false, false, 14f, false, false, 0.05f)] // an archer
        public void HamperedIsWorthWhatHalfSpeedTakes(bool melee, bool reach, float gap, bool soft, bool realTime, float expected) =>
            Assert.Equal(expected, InstantToggleRules.SlowedTurnShare(melee, reach, gap, 9f, soft, realTime), 3);

        [Fact]
        public void BombsAreThrownAsAFullAttackWhileTheyLast()
        {
            Assert.Equal(1, StandingToggleRules.Throws(3, false));
            Assert.Equal(3, StandingToggleRules.Throws(8, true));
            Assert.Equal(4, StandingToggleRules.Throws(20, false));
            Assert.Equal(1, StandingToggleRules.BombsToThrow(3, 20, 3f, 0.2f, false));   // an easy fight
            Assert.Equal(3, StandingToggleRules.BombsToThrow(3, 20, 3f, 0.6f, false));
            Assert.Equal(1, StandingToggleRules.BombsToThrow(3, 5, 3f, 0.6f, false));    // too few left
            Assert.Equal(3, StandingToggleRules.BombsToThrow(3, 5, 3f, 0.2f, true));     // a boss
            Assert.Equal(2, StandingToggleRules.BombsToThrow(3, 2, 3f, 1.5f, false));
            Assert.Equal(0f, StandingToggleRules.FurtherThrows(10f, 1), 3);
            Assert.Equal(13.125f, StandingToggleRules.FurtherThrows(10f, 3), 3);
        }

        [Fact]
        public void SacredDiceGrowWithTheLevel()
        {
            Assert.Equal(3.5f, StandingToggleRules.SacredDice(1));
            Assert.Equal(4.5f, StandingToggleRules.SacredDice(5));
            Assert.Equal(9f, StandingToggleRules.SacredDice(20));
        }

        [Fact]
        public void TheRulesDoNotAllocate()
        {
            var line = Bow();
            var change = new WeaponChange { Extra = 3.5f, Keen = 1 };
            int[] costs = { 1, 2, 3 };
            float[] gains = { 1f, 2f, 3f }, plain = { 1f, 2f, 3f };
            float sum = 0f;
            void Run()
            {
                sum += Damage(line, change) + ArrowRules.Share(false, true, 5, 10, 2f, 0.5f, false) + StandingToggleRules.FurtherThrows(4f, 3);
                sum += BondRules.Choose(3, 2, costs, gains, plain, 3, 0, out _);
            }
            for (int i = 0; i < 200; i++) Run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) Run();
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 256, "allocated");
            Assert.True(sum > 0f);
        }
    }
}
