using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class ItemReadingSlice4aTests
    {
        [Fact]
        public void CritUpgradeValue_AddsFlatEdgeAndMultiplierMonotonically_AndZeroesWhenCannotCrit()
        {
            Assert.Equal(0f, ItemReadingRules.CritUpgradeValue(50f, 0.7f, 0.1f, false, 2f, 3, 1, canCrit: false));
            Assert.Equal(0f, ItemReadingRules.CritUpgradeValue(0f, 0.7f, 0.1f, false, 2f, 3, 1, canCrit: true));
            Assert.Equal(0f, ItemReadingRules.CritUpgradeValue(50f, 0.7f, 0.1f, false, 2f, 0, 0, canCrit: true));

            float edgeOnly = ItemReadingRules.CritUpgradeValue(50f, 0.75f, 0.1f, false, 2f, 3, 0, canCrit: true);
            float multOnly = ItemReadingRules.CritUpgradeValue(50f, 0.75f, 0.1f, false, 2f, 0, 1, canCrit: true);
            float both = ItemReadingRules.CritUpgradeValue(50f, 0.75f, 0.1f, false, 2f, 3, 1, canCrit: true);

            Assert.True(edgeOnly > 4f && edgeOnly < 15f);
            Assert.True(multOnly > 2f && multOnly < 10f);
            Assert.True(both > edgeOnly && both > multOnly);
        }

        [Fact]
        public void RetaliationValue_RequiresMeleeIncomingAndRetalDamage()
        {
            Assert.Equal(0f, ItemReadingRules.RetaliationValue(0f, 15f, 10f, 4f));
            Assert.Equal(0f, ItemReadingRules.RetaliationValue(30f, 15f, 0f, 4f));

            float singleHit = ItemReadingRules.RetaliationValue(15f, 15f, 10f, 3f);
            float multiHit = ItemReadingRules.RetaliationValue(45f, 15f, 10f, 3f);
            Assert.True(singleHit > 0f);
            Assert.True(multiHit > singleHit * 2f);
        }

        [Fact]
        public void NextAttackDefenseAndCritImmunity_PayPositiveForTargetedAttacksOnly()
        {
            Assert.Equal(0f, ItemReadingRules.NextAttackDefenseValue(0f, 0.6f, 10, 80f, 100f));
            Assert.Equal(0f, ItemReadingRules.NextAttackDefenseValue(25f, 0.6f, 0, 80f, 100f));

            float singleNegTen = ItemReadingRules.NextAttackDefenseValue(25f, 0.65f, 10, 80f, 100f);
            float lethalAttackSave = ItemReadingRules.NextAttackDefenseValue(60f, 0.65f, 10, 80f, 100f);
            Assert.True(singleNegTen > 5f);
            Assert.True(lethalAttackSave > singleNegTen * 2f);

            Assert.Equal(0f, ItemReadingRules.CritImmunityValue(0f, 0.15f, 4f, oneAttack: true, 2f));
            float oneShotCrit = ItemReadingRules.CritImmunityValue(40f, 0.15f, 4f, oneAttack: true, 2f);
            float sustainedCrit = ItemReadingRules.CritImmunityValue(40f, 0.15f, 4f, oneAttack: false, 2f);
            Assert.True(oneShotCrit > 0f);
            Assert.True(sustainedCrit > oneShotCrit);
        }

        [Fact]
        public void NimbusAndOnHitKill_RespectAlignmentAndFactShares()
        {
            Assert.Equal(0f, ItemReadingRules.NimbusDamageValue(20f, 0f, 4f));
            Assert.Equal(0f, ItemReadingRules.OnHitKillValue(0.8f, 0f, 0.5f, 90f));

            float nimbusHalf = ItemReadingRules.NimbusDamageValue(20f, 0.5f, 4f);
            float nimbusFull = ItemReadingRules.NimbusDamageValue(20f, 1.0f, 4f);
            Assert.True(nimbusFull > nimbusHalf);

            float killSomeUndead = ItemReadingRules.OnHitKillValue(0.75f, 0.4f, 0.5f, 80f);
            Assert.Equal(12f, killSomeUndead, 3);
        }

        [Fact]
        public void Slice4aRules_WarmCallsAllocateZeroBytes()
        {
            float acc = 0f;
            acc += ItemReadingRules.CritUpgradeValue(40f, 0.7f, 0.1f, false, 2f, 3, 1, true);
            acc += ItemReadingRules.RetaliationValue(30f, 15f, 12f, 3f);
            acc += ItemReadingRules.NextAttackDefenseValue(30f, 0.6f, 10, 70f, 90f);
            acc += ItemReadingRules.CritImmunityValue(30f, 0.15f, 3f, true, 2f);
            acc += ItemReadingRules.NimbusDamageValue(20f, 0.5f, 3f);
            acc += ItemReadingRules.OnHitKillValue(0.7f, 0.5f, 0.5f, 80f);
            Assert.True(acc > 0f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                acc += ItemReadingRules.CritUpgradeValue(40f, 0.7f, 0.1f, false, 2f, 3, 1, true);
                acc += ItemReadingRules.RetaliationValue(30f, 15f, 12f, 3f);
                acc += ItemReadingRules.NextAttackDefenseValue(30f, 0.6f, 10, 70f, 90f);
                acc += ItemReadingRules.CritImmunityValue(30f, 0.15f, 3f, true, 2f);
                acc += ItemReadingRules.NimbusDamageValue(20f, 0.5f, 3f);
                acc += ItemReadingRules.OnHitKillValue(0.7f, 0.5f, 0.5f, 80f);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }
}
