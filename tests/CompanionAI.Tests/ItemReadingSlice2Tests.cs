using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class ItemReadingSlice2Tests
    {
        [Fact]
        public void ActivatedRepeatControlRounds_RepeatSaveDecaysGeometricallyAndCapsByHorizon()
        {
            // initial fail 0.8, repeat fail 0.5 over 3 rounds: 0.8 + 0.4 + 0.2 = 1.4
            float withRepeat = DebuffCarrierRules.ActivatedRepeatControlRounds(0.8f, 0.5f, 5f, 3f, hasRepeatSave: true);
            Assert.InRange(withRepeat, 1.399f, 1.401f);

            // fractional horizon (2.5 rounds): 0.8 + 0.4 + 0.5 * 0.2 = 1.3
            float fractional = DebuffCarrierRules.ActivatedRepeatControlRounds(0.8f, 0.5f, 5f, 2.5f, hasRepeatSave: true);
            Assert.InRange(fractional, 1.299f, 1.301f);

            // without repeat save: initialFail * min(duration, horizon) = 0.8 * 3 = 2.4
            float withoutRepeat = DebuffCarrierRules.ActivatedRepeatControlRounds(0.8f, 0.5f, 5f, 3f, hasRepeatSave: false);
            Assert.InRange(withoutRepeat, 2.399f, 2.401f);

            Assert.Equal(0f, DebuffCarrierRules.ActivatedRepeatControlRounds(0f, 0.5f, 5f, 3f, hasRepeatSave: true));
            Assert.Equal(0f, DebuffCarrierRules.ActivatedRepeatControlRounds(0.8f, 0.5f, 0f, 3f, hasRepeatSave: true));
        }

        [Fact]
        public void HalfOnSaveMultiplier_ClampsFailChanceToRangeHalfToOne()
        {
            Assert.Equal(0.5f, DebuffCarrierRules.HalfOnSaveMultiplier(-0.2f), 3);
            Assert.Equal(0.5f, DebuffCarrierRules.HalfOnSaveMultiplier(0f), 3);
            Assert.Equal(0.75f, DebuffCarrierRules.HalfOnSaveMultiplier(0.5f), 3);
            Assert.Equal(1.0f, DebuffCarrierRules.HalfOnSaveMultiplier(1f), 3);
            Assert.Equal(1.0f, DebuffCarrierRules.HalfOnSaveMultiplier(1.5f), 3);
        }

        [Fact]
        public void ScheduledControlRounds_HandlesScheduleOverlapWithoutExceedingOnePerRound()
        {
            // Round 1: Staggered (share 0.5, chance 0.6, dur 1) => 0.30
            // Round 2: Stunned   (share 1.0, chance 0.6, dur 1) => 0.60
            // Round 3: Stunned   (share 1.0, chance 0.6, dur 2) => round 3 = 0.60
            float rounds = DebuffCarrierRules.ScheduledControlRounds(
                new[] { 1, 2, 3 },
                new[] { 0.6f, 0.6f, 0.6f },
                new[] { 0.5f, 1.0f, 1.0f },
                new[] { 1f, 1f, 2f },
                maxRound: 3);
            Assert.InRange(rounds, 1.499f, 1.501f);

            // Overlapping controls in same round: higher share takes priority and total <= 1.0
            float overlapped = DebuffCarrierRules.ScheduledControlRounds(
                new[] { 1, 1 },
                new[] { 0.8f, 0.8f },
                new[] { 1.0f, 0.5f },
                new[] { 1f, 1f },
                maxRound: 1);
            // 0.8 * 1.0 + 0.2 * 0.8 * 0.5 = 0.88 <= 1.0
            Assert.InRange(overlapped, 0.879f, 0.881f);

            Assert.Equal(0f, DebuffCarrierRules.ScheduledControlRounds(null, new[] { 1f }, new[] { 1f }, new[] { 1f }, 3));
            Assert.Equal(0f, DebuffCarrierRules.ScheduledControlRounds(new[] { 1 }, new[] { 1f }, new[] { 1f }, new[] { 1f }, 0));
        }

        [Fact]
        public void FavoredEnemyMarginalBonus_ComputesNonNegativeDelta()
        {
            Assert.Equal(6, DebuffCarrierRules.FavoredEnemyMarginalBonus(6, 0));
            Assert.Equal(4, DebuffCarrierRules.FavoredEnemyMarginalBonus(6, 2));
            Assert.Equal(0, DebuffCarrierRules.FavoredEnemyMarginalBonus(4, 6));
            Assert.Equal(2, DebuffCarrierRules.FavoredEnemyMarginalBonus(2, -1));
        }

        [Fact]
        public void AntiHealDebuffValue_AndSpellResistanceBlockChance_BeExpected()
        {
            // SR 19 vs enemy CL 10 => need 9+ on d20? wait (19 - 10 - 1) / 20 = 8 / 20 = 0.40
            Assert.InRange(DebuffCarrierRules.SpellResistanceBlockChance(19, 10), 0.399f, 0.401f);
            Assert.Equal(0f, DebuffCarrierRules.SpellResistanceBlockChance(0, 10));
            Assert.Equal(1f, DebuffCarrierRules.SpellResistanceBlockChance(40, 5));

            // AntiHealDebuffValue scales with heal potential, SR block, min(rounds, 2) * 0.35
            float val = DebuffCarrierRules.AntiHealDebuffValue(100f, 0.5f, 5f);
            // 100 * 0.5 * 2 * 0.35 = 35
            Assert.InRange(val, 34.99f, 35.01f);

            Assert.Equal(0f, DebuffCarrierRules.AntiHealDebuffValue(0f, 0.8f, 3f));
            Assert.Equal(0f, DebuffCarrierRules.AntiHealDebuffValue(50f, 0f, 3f));
            Assert.Equal(0f, DebuffCarrierRules.AntiHealDebuffValue(50f, 0.5f, 0f));
        }

        [Fact]
        public void RandomizedExpectedValue_RespectsWeightsAndZeroWeightUniformFallback()
        {
            float weighted = DebuffCarrierRules.RandomizedExpectedValue(new[] { 1, 3 }, new[] { 10f, 20f });
            Assert.InRange(weighted, 17.49f, 17.51f); // (10 + 60) / 4

            float zeroWeightUniform = DebuffCarrierRules.RandomizedExpectedValue(new[] { 0, 0, 0 }, new[] { 3f, 6f, 9f });
            Assert.InRange(zeroWeightUniform, 5.99f, 6.01f);

            Assert.Equal(0f, DebuffCarrierRules.RandomizedExpectedValue(new[] { 1 }, new[] { 1f, 2f }));
            Assert.Equal(0f, DebuffCarrierRules.RandomizedExpectedValue(null, null));
        }

        [Fact]
        public void OffensiveActionTriggerChance_IncorporatesSpellCastersAndWeaponThreat()
        {
            Assert.Equal(0.6f, DebuffCarrierRules.OffensiveActionTriggerChance(0.6f, hasOffensiveSpell: false), 3);
            Assert.Equal(0.85f, DebuffCarrierRules.OffensiveActionTriggerChance(0.4f, hasOffensiveSpell: true), 3);
            Assert.Equal(0.95f, DebuffCarrierRules.OffensiveActionTriggerChance(0.95f, hasOffensiveSpell: true), 3);
            Assert.Equal(0f, DebuffCarrierRules.OffensiveActionTriggerChance(-0.5f, hasOffensiveSpell: false), 3);
        }
    }
}
