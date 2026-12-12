using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.9.0 M4.1: metamagic rods switched on for the one cast they improve.</summary>
    public sealed class MetamagicRodRulesTests
    {
        [Fact]
        public void Worth_IsTheShareOfTheGainTheChargeKeeps()
        {
            Assert.Equal(10f, MetamagicRodRules.Worth(10f, 1f), 4);
            Assert.Equal(5f, MetamagicRodRules.Worth(10f, 0.5f), 4);
            Assert.Equal(10f, MetamagicRodRules.Worth(10f, 2f), 4);
            Assert.Equal(0f, MetamagicRodRules.Worth(10f, 0f));
            Assert.Equal(0f, MetamagicRodRules.Worth(10f, float.NaN));
        }

        [Fact]
        public void Worth_IsNothingWithoutAGain()
        {
            Assert.Equal(0f, MetamagicRodRules.Worth(0f, 1f));
            Assert.Equal(0f, MetamagicRodRules.Worth(-3f, 1f));
            Assert.Equal(0f, MetamagicRodRules.Worth(float.NaN, 1f));
        }

        // ★ v1.0.0 (author question): rod charges kept for hard fights and big spells.
        [Theory]
        [InlineData(2.00f, false, 3, 3, 5, 6, 1f)]        // vlad's quickened Controlled Fireball, 36 enemies: full
        [InlineData(0.40f, true, 1, 3, 1, 6, 1f)]         // a boss: full, whatever the charges or the spell
        [InlineData(1.00f, false, 1, 3, 1, 6, 1f)]        // as dangerous as the party: full
        [InlineData(0.13f, false, 3, 3, 2, 6, 0f)]        // Orvath's Maximize on Cure Moderate Wounds, two enemies: kept
        [InlineData(0.29f, false, 3, 3, 1, 6, 0f)]        // his Quicken on Magic Missile, three enemies: kept
        [InlineData(0.625f, false, 3, 3, 6, 6, 0.5f)]     // full rod, top spell: half way from 0.25 to 1
        [InlineData(0.50f, false, 3, 0, 1, 6, 1f)]        // a rod that spends no charges: nothing to keep
        [InlineData(float.NaN, false, 3, 3, 6, 6, 0f)]
        public void ChargeKeep_FullInHardFightsKeptInEasyOnes(float difficulty, bool boss, int left, int max, int level, int top,
                                                               float expected) =>
            Assert.Equal(expected, MetamagicRodRules.ChargeKeep(difficulty, boss, left, max, level, top), 3);

        [Fact]
        public void ChargeKeep_LaterAsChargesRunOutAndForLowerSpells()
        {
            float full = MetamagicRodRules.ChargeKeep(0.6f, false, 3, 3, 6, 6);
            float lastCharge = MetamagicRodRules.ChargeKeep(0.6f, false, 1, 3, 6, 6);
            float lowSpell = MetamagicRodRules.ChargeKeep(0.6f, false, 3, 3, 1, 6);
            Assert.True(full > lastCharge && lastCharge > 0f);
            Assert.True(full > lowSpell && lowSpell > 0f);
            Assert.True(MetamagicRodRules.ChargeKeep(0.8f, false, 1, 3, 1, 6) > MetamagicRodRules.ChargeKeep(0.6f, false, 1, 3, 1, 6));
            // A charge that never comes back (Sithhud's rod) is priced as the last one, whatever the rod holds.
            Assert.Equal(MetamagicRodRules.ChargeKeep(0.6f, false, 0, 3, 6, 6),
                         MetamagicRodRules.ChargeKeep(0.6f, false, 5, 5, 6, 6, restoresOnRest: false), 4);
            // A low-level caster's best spell is the top: a lesser rod's level 3 for a level-3 caster.
            Assert.Equal(MetamagicRodRules.ChargeKeep(0.6f, false, 3, 3, 3, 3), full, 4);
        }

        // ★ v1.0.2 (author decision): in a hard fight or against a boss, charges go to bigger spells first.
        [Theory]
        [InlineData(0.57f, true, 3, 3, 1, 6, 4, 5f, 0f)]         // Grease on a boss, five rounds and sixth-level casts left: kept
        [InlineData(0.57f, true, 3, 3, 1, 6, 4, 1.4f, 1f)]       // Orvath's quickened Grease on Kerdrin: three charges, ~two turns
        [InlineData(0.32f, true, 3, 3, 1, 6, 4, 1.1f, 1f)]       // the fight ending this round: spent
        [InlineData(0.57f, true, 3, 3, 1, 6, 2, 5f, 1f)]         // two bigger casts for three charges: one to spare
        [InlineData(0.57f, true, 3, 3, 1, 1, 0, 5f, 1f)]         // nothing bigger left: the small spell is the top
        [InlineData(1.20f, false, 3, 3, 6, 6, 9, 5f, 1f)]        // the top level itself: full
        [InlineData(1.20f, false, 2, 3, 3, 6, 5, 5f, 0.3878f)]   // level 3 of 6: (4/7 - 0.3) / 0.7
        [InlineData(1.20f, false, 3, 3, 2, 3, 3, 5f, 0.6429f)]   // a lesser rod, level 2 of 3: (3/4 - 0.3) / 0.7
        [InlineData(1.20f, false, 1, 3, 1, 6, 4, 2f, 0f)]        // the last charge, two rounds left: kept for the bigger spell
        [InlineData(0.40f, true, 1, 3, 1, 6, 4, float.NaN, 1f)]  // fight length unknown: spent
        public void HardFight_ChargesGoToBiggerSpellsFirst(float difficulty, bool boss, int left, int max, int level, int top,
                                                           int bigger, float rounds, float expected) =>
            Assert.Equal(expected, MetamagicRodRules.ChargeKeep(difficulty, boss, left, max, level, top, true, bigger, rounds), 3);

        [Fact]
        public void HardFight_KeepRisesWithTheSpellLevel()
        {
            float prev = -1f;
            for (int level = 1; level <= 6; level++)
            {
                float keep = MetamagicRodRules.ChargeKeep(1.5f, false, 3, 3, level, 6, true, 6, 5f);
                Assert.True(keep >= prev);
                prev = keep;
            }
            Assert.Equal(1f, prev, 4);
            // An easy fight keeps its own rule: the hard-fight floor never makes an easy fight spend more.
            Assert.True(MetamagicRodRules.ChargeKeep(0.6f, false, 3, 3, 1, 6, true, 6, 5f) <=
                        MetamagicRodRules.ChargeKeep(1.5f, false, 3, 3, 1, 6, true, 0, 5f));
        }

        [Theory]
        [InlineData(0.9f, 5f, false)]     // under a point: never worth a charge
        [InlineData(1.2f, 10f, true)]     // a point, and over 8 % of a small cast
        [InlineData(3f, 50f, false)]      // 6 % of a big cast: not worth a charge
        [InlineData(4.5f, 50f, true)]     // 9 % of it
        [InlineData(float.NaN, 10f, false)]
        public void Pays_NeedsAPointAndAShareOfTheCast(float worth, float cast, bool pays) =>
            Assert.Equal(pays, MetamagicRodRules.Pays(worth, cast));

        [Theory]
        [InlineData(0L, 1, 1, true)]      // no rod on: the rod fits its group of one
        [InlineData(1L, 1, 1, false)]     // the player's rod is on: the game would switch it off - never
        [InlineData(1L, 1, 2, true)]      // a group widened to two by a feature
        [InlineData(0L, ToggleLockRules.NoManualOn, 1, false)]
        public void FitsGroup_NeverPushesAnotherRodOff(long on, int weight, int size, bool fits) =>
            Assert.Equal(fits, MetamagicRodRules.FitsGroup(on, weight, size));

        [Theory]
        [InlineData(true, true, false, true)]    // the AI's rod, still on, not for this action: off
        [InlineData(true, true, true, false)]    // the AI's rod for the cast about to be issued: kept
        [InlineData(false, true, false, false)]  // the player's rod (or one the game put on): never touched
        [InlineData(true, false, false, false)]  // already off
        public void SwitchOff_OnlyTheAisOwnRodNotForTheNextAction(bool ai, bool on, bool paired, bool off) =>
            Assert.Equal(off, MetamagicRodRules.SwitchOff(ai, on, paired));
    
        // ★ M4 follow-up: Selective, Reach and Bolstered rods priced on the cast as the rod makes it.
        [Fact]
        public void WithRodValue_AFireballRefusedForItsAlliesIsWorthWhatTheRodAdds()
        {
            float value = MetamagicRodRules.WithRodValue(0f, 30f, 1f, out float worth);
            Assert.Equal(30f, worth, 3);
            Assert.Equal(30f, value, 3);
        }

        [Fact]
        public void WithRodValue_TakesTheChargesRestraintOnTheGainOnly()
        {
            float value = MetamagicRodRules.WithRodValue(20f, 30f, 0.5f, out float worth);
            Assert.Equal(5f, worth, 3);
            Assert.Equal(25f, value, 3);
            Assert.Equal(-1f, MetamagicRodRules.WithRodValue(20f, 30f, 0f, out worth));   // a charge kept: no rod
        }

        [Theory]
        [InlineData(30f, 30.5f)]   // half a point: no charge for that
        [InlineData(30f, 29f)]     // worse with the rod
        [InlineData(float.NaN, 10f)]
        public void WithRodValue_NothingWhenTheRodDoesNotPay(float plain, float withRod)
        {
            Assert.Equal(-1f, MetamagicRodRules.WithRodValue(plain, withRod, 1f, out float worth));
            Assert.Equal(0f, worth);
        }

        [Theory]
        [InlineData(10, 20)]   // Fireball at caster level 10: +20
        [InlineData(1, 2)]
        [InlineData(0, 0)]
        [InlineData(-1, 0)]
        public void BolsteredBonus_TwoPerDie(int dice, int bonus) => Assert.Equal(bonus, MetamagicRodRules.BolsteredBonus(dice));

        [Theory]
        [InlineData(1.5f, 0.5f, true)]
        [InlineData(2.0f, 0.5f, true)]
        [InlineData(2.1f, 0.5f, false)]
        [InlineData(float.NaN, 0.5f, false)]
        public void WithinBolsteredSplash_FiveFeetToTheBody(float distance, float body, bool within) =>
            Assert.Equal(within, MetamagicRodRules.WithinBolsteredSplash(distance, body));

        [Theory]
        [InlineData(0, true)]    // Touch -> Close
        [InlineData(1, true)]    // Close -> Medium
        [InlineData(2, true)]    // Medium -> Long
        [InlineData(3, false)]   // Long
        [InlineData(4, false)]   // Projectile
        [InlineData(6, false)]   // Personal
        public void ReachExtends_TouchCloseAndMediumOnly(int range, bool extends) =>
            Assert.Equal(extends, MetamagicRodRules.ReachExtends(range));
    
        [Fact]
        public void BolsteredSplash_OneKeyForABurstOrChain_SummedPerProjectile()
        {
            // A neighbour beside two damaged enemies: 6 and 4 points, landing 50 % and 80 %.
            var splash = new MetamagicRodRules.BolsteredSplash();
            splash.Add(6f, 0.5f, 1);
            splash.Add(4f, 0.8f, 1);
            float any = 1f - 0.5f * 0.2f;
            Assert.Equal(any, splash.Chance, 4);
            // A burst or a chain: one entry (the first damage) when any of them lands.
            Assert.Equal(6f * any, splash.Expected(perProjectile: false), 3);
            // Separate projectiles: each adds its own.
            Assert.Equal(6f * 0.5f + 4f * 0.8f, splash.Expected(perProjectile: true), 3);
        }

        [Fact]
        public void BolsteredSplash_RaysCountEachProjectile_NothingWithoutDamage()
        {
            var rays = new MetamagicRodRules.BolsteredSplash();
            rays.Add(4f, 0.6f, 3);   // three rays at the creature beside the neighbour
            Assert.Equal(3f * 4f * 0.6f, rays.Expected(perProjectile: true), 3);
            Assert.Equal(1f - 0.4f * 0.4f * 0.4f, rays.Chance, 4);
            var none = new MetamagicRodRules.BolsteredSplash();
            none.Add(0f, 0.9f, 1);
            none.Add(5f, float.NaN, 1);
            Assert.Equal(0f, none.Expected(true));
            Assert.Equal(0f, none.Chance);
        }

        [Theory]
        // m4c, vlad: quickened Chain Lightning with Stormbolts after it, against Cold Ice Strike and the best standard left.
        [InlineData(2403.9f, 235.9f, 1315.0f, true)]
        // m4c, Orvath: swift Grease and then Eruption beat a quickened Blindness with Eruption after it.
        [InlineData(557.0f, 411.7f, 488.2f, false)]
        // Equal turns: the swift action stays (it takes nothing from the rod's charges).
        [InlineData(500f, 200f, 300f, false)]
        // Nothing to compare against: the quickened turn wins when it is worth anything.
        [InlineData(10f, float.NaN, float.NaN, true)]
        [InlineData(0f, 0f, 0f, false)]
        [InlineData(float.NaN, 0f, 0f, false)]
        public void QuickenedTurnWins_ComparesBothTurns(float quickened, float swift, float standard, bool wins) =>
            Assert.Equal(wins, MetamagicRodRules.QuickenedTurnWins(quickened, swift, standard));
}
}
