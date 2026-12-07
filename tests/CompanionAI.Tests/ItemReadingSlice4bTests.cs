using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class ItemReadingSlice4bTests
    {
        [Fact]
        public void CumulativeHitAndSneakDice_ScaleMonotonicallyAndRejectInvalidInputs()
        {
            Assert.Equal(0f, ItemReadingRules.CumulativeHitDamageBonus(0f, 0.7f, 3f));
            Assert.Equal(0f, ItemReadingRules.SneakDiceDamage(5f, 0.7f, 3f, 0f, 3f));

            float singleHit = ItemReadingRules.CumulativeHitDamageBonus(1f, 0.7f, 3f);
            float multiHit = ItemReadingRules.CumulativeHitDamageBonus(4f, 0.7f, 3f);
            Assert.True(singleHit > 0f);
            Assert.True(multiHit > singleHit * 3f);

            float lowSneak = ItemReadingRules.SneakDiceDamage(2f, 0.75f, 3f, 0.6f, 3f);
            float highSneak = ItemReadingRules.SneakDiceDamage(5f, 0.75f, 3f, 0.8f, 3f);
            Assert.True(lowSneak > 0f);
            Assert.True(highSneak > lowSneak * 2f);
        }

        [Fact]
        public void MissEscalationGuaranteedDispelAndConsumableMetamagic_ComputeUplifts()
        {
            Assert.Equal(0f, ItemReadingRules.MissEscalationAttackBonus(1f, 0.99f, 40f, 3f));
            float lowAcc = ItemReadingRules.MissEscalationAttackBonus(1f, 0.45f, 40f, 3f);
            float highAcc = ItemReadingRules.MissEscalationAttackBonus(1f, 0.80f, 40f, 3f);
            Assert.True(lowAcc > highAcc && highAcc > 0f);

            Assert.Equal(0f, ItemReadingRules.GuaranteedDispelValue(40f, 1.0f));
            float lowChanceDispel = ItemReadingRules.GuaranteedDispelValue(40f, 0.35f);
            float midChanceDispel = ItemReadingRules.GuaranteedDispelValue(40f, 0.70f);
            Assert.True(lowChanceDispel > midChanceDispel && midChanceDispel > 0f);

            Assert.Equal(0f, ItemReadingRules.ConsumableMetamagicValue(false, false, 30f));
            float empower = ItemReadingRules.ConsumableMetamagicValue(true, false, 30f);
            float both = ItemReadingRules.ConsumableMetamagicValue(true, true, 30f);
            Assert.True(both > empower && empower > 0f);
        }

        [Fact]
        public void AoODeathSaveSummonBombAndTrapRules_PayPositiveUnderThreatOnly()
        {
            Assert.Equal(0f, ItemReadingRules.AoOImmunityValue(0f, 25f));
            Assert.True(ItemReadingRules.AoOImmunityValue(2f, 25f) > 10f);

            Assert.Equal(0f, ItemReadingRules.DeathSaveNetValue(0.02f, 30f, 100f));
            float deathSave = ItemReadingRules.DeathSaveNetValue(0.6f, 40f, 100f);
            Assert.True(deathSave > 20f);

            Assert.Equal(0f, ItemReadingRules.SummonInfusionValue(0f, 12f, 3));
            Assert.True(ItemReadingRules.SummonInfusionValue(0.8f, 12f, 3) > 5f);

            Assert.Equal(0f, ItemReadingRules.BombIntDamageValue(0f, 2f, 0.8f));
            Assert.True(ItemReadingRules.BombIntDamageValue(8f, 3f, 0.8f) > 5f);

            Assert.Equal(0f, ItemReadingRules.TrapGrantValue(0f, 14f, 1f));
            Assert.True(ItemReadingRules.TrapGrantValue(2.5f, 14f, 1.2f) > 10f);
        }

        [Fact]
        public void Slice4bRules_WarmCallsAllocateZeroBytes()
        {
            float acc = 0f;
            acc += ItemReadingRules.CumulativeHitDamageBonus(3f, 0.75f, 3f);
            acc += ItemReadingRules.SneakDiceDamage(5f, 0.75f, 3f, 0.7f, 3f);
            acc += ItemReadingRules.MissEscalationAttackBonus(1f, 0.6f, 40f, 3f);
            acc += ItemReadingRules.AoOImmunityValue(2f, 20f);
            acc += ItemReadingRules.DeathSaveNetValue(0.5f, 35f, 90f);
            acc += ItemReadingRules.GuaranteedDispelValue(40f, 0.45f);
            acc += ItemReadingRules.ConsumableMetamagicValue(true, true, 30f);
            acc += ItemReadingRules.SummonInfusionValue(0.6f, 10f, 3);
            acc += ItemReadingRules.BombIntDamageValue(7f, 2f, 0.85f);
            acc += ItemReadingRules.TrapGrantValue(2f, 12f, 1f);
            Assert.True(acc > 0f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                acc += ItemReadingRules.CumulativeHitDamageBonus(3f, 0.75f, 3f);
                acc += ItemReadingRules.SneakDiceDamage(5f, 0.75f, 3f, 0.7f, 3f);
                acc += ItemReadingRules.MissEscalationAttackBonus(1f, 0.6f, 40f, 3f);
                acc += ItemReadingRules.AoOImmunityValue(2f, 20f);
                acc += ItemReadingRules.DeathSaveNetValue(0.5f, 35f, 90f);
                acc += ItemReadingRules.GuaranteedDispelValue(40f, 0.45f);
                acc += ItemReadingRules.ConsumableMetamagicValue(true, true, 30f);
                acc += ItemReadingRules.SummonInfusionValue(0.6f, 10f, 3);
                acc += ItemReadingRules.BombIntDamageValue(7f, 2f, 0.85f);
                acc += ItemReadingRules.TrapGrantValue(2f, 12f, 1f);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }
}
