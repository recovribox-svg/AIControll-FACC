using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>v1.0.6: the v1.0.5 playtest log and the audit of v1.0.0 to v1.0.5 (docs/TACTICAL_AI.md 290).</summary>
    public class V106ReviewTests
    {
        private static WeaponLine Longsword(float raw, float reduction) => new WeaponLine
        {
            AttackBonus = 10, ArmorClass = 21, Raw = raw, Reduction = reduction, GameHit = System.Math.Max(0f, raw - reduction), PhysicalFactor = 1f,
            Threat = 0.1f, CritMultiplier = 2, Keep = 1f
        };

        [Fact]
        public void AnEnhancementThatPassesTheReductionIsWorthTheReduction()
        {
            // +3 against 10/cold iron on a hit of 15: the game's rule gives 13 more (3 damage and all 10 of the reduction).
            var line = Longsword(15f, 10f);
            Assert.Equal(10f, WeaponEffectRules.EnhancementThrough(line, 3, 13f), 3);
            // against 10/good it only adds its 3: nothing beyond what the flat damage counts already.
            Assert.Equal(0f, WeaponEffectRules.EnhancementThrough(line, 3, 3f), 3);
        }

        [Fact]
        public void TwoWaysPastOneReductionCountOnce()
        {
            Assert.Equal(10f, WeaponEffectRules.Joined(10f, 8f));
            Assert.Equal(10f, WeaponEffectRules.Joined(10f, 0f));
            Assert.Equal(-4f, WeaponEffectRules.Joined(6f, -10f));
        }

        [Fact]
        public void DamageGotThroughIsInEveryHit()
        {
            var line = Longsword(15f, 10f);
            var plain = new WeaponChange();
            var through = new WeaponChange { Through = 10f };
            WeaponEffectRules.Line(line, plain, 0f, 0f, 1f, 1f, out float hit, out float before, out _);
            WeaponEffectRules.Line(line, through, 0f, 0f, 1f, 1f, out _, out float after, out _);
            Assert.InRange(hit, 0.05f, 0.95f);
            Assert.Equal(before + 10f, after, 3);
        }

        [Theory]
        [InlineData(20f, 20f, 0f, 6f, 5f, false)]   // the same bond again with rounds left: wait
        [InlineData(20f, 0f, 0f, 6f, 5f, true)]     // something worthless is on: change it
        [InlineData(20f, 20f, 0f, 6f, 1f, true)]    // it ends with this round: renew
        [InlineData(20f, 20f, 0f, 3f, 5f, false)]   // it outlasts the fight
        [InlineData(20f, 0f, 0f, 6f, 0f, true)]     // nothing on yet
        [InlineData(21f, 20f, 0f, 6f, 5f, false)]   // hardly better
        public void ABondIsCastAgainOnlyForAGain(float with, float now, float bare, float rounds, float left, bool cast) =>
            Assert.Equal(cast, BondRules.CastWorth(with, now, bare, rounds, left) > 0f);

        [Fact]
        public void ABetterBondGainsTheDifferenceWhileTheOldOneLasts() =>
            Assert.Equal((30f - 10f) * 2f + 30f * 4f, BondRules.CastWorth(30f, 10f, 0f, 6f, 2f), 3);

        [Fact]
        public void WhatStaysForTheRoundCountsFromTheNextOne()
        {
            Assert.Equal(1f, StandingToggleRules.LateShare(true, 1f));
            Assert.Equal(0f, StandingToggleRules.LateShare(false, 1f));
            Assert.Equal(0f, StandingToggleRules.LateShare(false, 0.4f));
            Assert.Equal(0.75f, StandingToggleRules.LateShare(false, 4f), 3);
            Assert.Equal(0f, StandingToggleRules.LateShare(false, float.NaN));
        }

        [Fact]
        public void AnElementIsJudgedOverEveryoneTheSpellReaches()
        {
            // Four enemies hurt for 20 each, one of them immune to the new element.
            Assert.Equal(60f, StandingToggleRules.WithElement(80f, 80f, 60f, 0f), 3);
            // The aimed one is immune now and is not with the change, the others take the same.
            Assert.Equal(80f + 15f, StandingToggleRules.WithElement(80f, 60f, 60f, 15f), 3);
            // Nobody hurt now: the spell's other effects stay.
            Assert.Equal(8f, StandingToggleRules.WithElement(8f, 0f, 0f, 0f), 3);
            Assert.Equal(0f, StandingToggleRules.WithElement(80f, 80f, 0f, 0f), 3);
        }

        [Theory]
        [InlineData(5, 2.5f, 0.3f, false, false, 5f)]   // an arrow a shot
        [InlineData(5, 2.5f, 0.3f, true, false, 2.5f)]  // a perfect strike a hit
        [InlineData(5, 2.5f, 0.3f, false, true, 1f)]    // a critical
        [InlineData(0, 0f, 0f, false, false, 1f)]
        public void ChargesAreCountedAsTheyAreSpent(int attacks, float hits, float criticals, bool perHit, bool perCritical, float charges) =>
            Assert.Equal(charges, ArrowRules.Charges(attacks, hits, criticals, perHit, perCritical), 3);

        [Fact]
        public void ThePitWaitStartsAgainAfterAFight()
        {
            Assert.Equal(3, PitRules.WaitStart(3, 3, 4));   // looked last round: the same wait
            Assert.Equal(3, PitRules.WaitStart(3, 5, 5));   // and again in the same round
            Assert.Equal(9, PitRules.WaitStart(3, 5, 9));   // fought in between: a new pit
            Assert.Equal(1, PitRules.WaitStart(3, 5, 1));
        }
    }
}
