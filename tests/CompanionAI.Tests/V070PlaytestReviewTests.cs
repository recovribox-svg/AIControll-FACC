using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class V070PlaytestReviewTests
    {
        [Fact]
        public void SkillCheckChance_NoNat20FloorAndExactBounds()
        {
            Assert.Equal(0f, ValueModel.SkillCheckChance(9, 37));
            Assert.Equal(0f, ValueModel.SkillCheckChance(10, 37));
            Assert.Equal(0.05f, ValueModel.SkillCheckChance(17, 37), 5);
            Assert.Equal(1f, ValueModel.SkillCheckChance(36, 37));
            Assert.Equal(1f, ValueModel.SkillCheckChance(40, 37));
            Assert.Equal(0.55f, ValueModel.SkillCheckChance(15, 25), 5);
        }

        [Fact]
        public void CoupDeGraceEstimate_RespectsCritImmunityIncorporealAndSingleDr()
        {
            // Incorporeal non-magic weapon: 0 damage from native ReadHitOnTarget, no crit/sneak, living Fortitude save only.
            ValueModel.CoupDeGraceEstimate(
                hitDamage: 0f, physicalPerHit: 10f, physicalFactor: 0f, hitRead: true,
                rawPerHit: 10f, critMultiplier: 3, sneakDice: 2, drValue: 5f,
                critImmune: true, precisionImmune: true, fortKillImmune: false,
                targetHpLeft: 75f, targetFortSave: 7,
                out float nonMagicDmg, out float nonMagicKill);
            Assert.Equal(0f, nonMagicDmg);
            Assert.Equal(0.10f, nonMagicKill, 5);

            // Incorporeal magic weapon: halved single hit, still no crit/sneak.
            ValueModel.CoupDeGraceEstimate(
                hitDamage: 6f, physicalPerHit: 12f, physicalFactor: 0.5f, hitRead: true,
                rawPerHit: 12f, critMultiplier: 3, sneakDice: 2, drValue: 0f,
                critImmune: true, precisionImmune: true, fortKillImmune: false,
                targetHpLeft: 75f, targetFortSave: 9,
                out float magicIncorpDmg, out float magicIncorpKill);
            Assert.Equal(6f, magicIncorpDmg);
            Assert.Equal(0.30f, magicIncorpKill, 5);

            // Mortal target with DR 4: baseHit (10 - 4 = 6) + extra (10 * 2 + 7 = 27) = 33 (DR deducted once).
            ValueModel.CoupDeGraceEstimate(
                hitDamage: 6f, physicalPerHit: 10f, physicalFactor: 1f, hitRead: true,
                rawPerHit: 10f, critMultiplier: 3, sneakDice: 2, drValue: 4f,
                critImmune: false, precisionImmune: false, fortKillImmune: false,
                targetHpLeft: 100f, targetFortSave: 10,
                out float singleDrDmg, out float singleDrKill);
            Assert.Equal(33f, singleDrDmg, 5);
            Assert.Equal(0.95f, singleDrKill, 5);

            // High DR exceeding base hit (DR 16 on 10 physical): remaining DR 6 deducted from crit+sneak extra (27 - 6 = 21).
            ValueModel.CoupDeGraceEstimate(
                hitDamage: 0f, physicalPerHit: 10f, physicalFactor: 1f, hitRead: true,
                rawPerHit: 10f, critMultiplier: 3, sneakDice: 2, drValue: 16f,
                critImmune: false, precisionImmune: false, fortKillImmune: false,
                targetHpLeft: 100f, targetFortSave: 10,
                out float highDrDmg, out _);
            Assert.Equal(21f, highDrDmg, 5);

            // A crit- and precision-immune target that also escapes the Fortitude kill (v0.8.0 review: not undead as such).
            ValueModel.CoupDeGraceEstimate(
                hitDamage: 12f, physicalPerHit: 12f, physicalFactor: 1f, hitRead: true,
                rawPerHit: 12f, critMultiplier: 3, sneakDice: 2, drValue: 0f,
                critImmune: true, precisionImmune: true, fortKillImmune: true,
                targetHpLeft: 100f, targetFortSave: 5,
                out float undeadDmg, out float undeadKill);
            Assert.Equal(12f, undeadDmg, 5);
            Assert.Equal(0f, undeadKill);

            // Lethal damage kills regardless of Fortitude immunity.
            ValueModel.CoupDeGraceEstimate(
                hitDamage: 35f, physicalPerHit: 35f, physicalFactor: 1f, hitRead: true,
                rawPerHit: 35f, critMultiplier: 3, sneakDice: 0, drValue: 0f,
                critImmune: true, precisionImmune: true, fortKillImmune: true,
                targetHpLeft: 30f, targetFortSave: 30,
                out float lethalDmg, out float lethalKill);
            Assert.Equal(35f, lethalDmg, 5);
            Assert.Equal(1f, lethalKill);
        }

        [Fact]
        public void RetaliationValue_RemovesHalfHitFloorAndZeroesWithoutPerHit()
        {
            Assert.Equal(9.375f, ItemReadingRules.RetaliationValue(3f, 15f, 12.5f, 5f), 5);
            Assert.Equal(0f, ItemReadingRules.RetaliationValue(20f, 0f, 12.5f, 5f));
            Assert.Equal(0f, ItemReadingRules.RetaliationValue(float.NaN, 15f, 12.5f, 5f));
        }

        [Fact]
        public void MoveFirstAndSightSpotRules_PreventZeroDistanceApproachLoops()
        {
            Assert.False(ClearSightStepRules.IsEffectiveMoveFirst(0f, 0.3f));
            Assert.False(ClearSightStepRules.IsEffectiveMoveFirst(0.25f, 0.3f));
            Assert.False(ClearSightStepRules.IsEffectiveMoveFirst(0.35f, 0.3f));
            Assert.True(ClearSightStepRules.IsEffectiveMoveFirst(0.36f, 0.3f));
            Assert.True(ClearSightStepRules.IsEffectiveMoveFirst(0.25f, 0.1f));
            Assert.False(ClearSightStepRules.IsEffectiveMoveFirst(0.15f, 0.1f));
            Assert.True(ClearSightStepRules.IsEffectiveMoveFirst(0.36f, 0f));
            Assert.False(ClearSightStepRules.IsEffectiveMoveFirst(float.NaN, 0.3f));

            Assert.False(ClearSightStepRules.NeedsAbilitySightSpot(true, true, 4f, 9f, 0f, 0.3f));
            Assert.False(ClearSightStepRules.NeedsAbilitySightSpot(false, false, 4f, 9f, 0f, 0.3f));
            Assert.False(ClearSightStepRules.NeedsAbilitySightSpot(false, true, 12f, 9f, 0f, 0.3f));
            Assert.False(ClearSightStepRules.NeedsAbilitySightSpot(false, true, 4f, 9f, 1.5f, 0.3f));
            Assert.True(ClearSightStepRules.NeedsAbilitySightSpot(false, true, 4f, 9f, 0f, 0.3f));
            Assert.True(ClearSightStepRules.NeedsAbilitySightSpot(false, true, 4f, 9f, 0.25f, 0.3f));
            Assert.False(ClearSightStepRules.NeedsAbilitySightSpot(false, true, float.NaN, 9f, 0f, 0.3f));
        }

        [Fact]
        public void V070PlaytestRules_WarmCallsAllocateZeroBytes()
        {
            float acc = 0f;
            acc += ValueModel.SkillCheckChance(17, 37);
            ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 4f, false, false, false, 100f, 10, out float d, out float k);
            acc += d + k;
            acc += ItemReadingRules.RetaliationValue(3f, 15f, 12.5f, 5f);
            bool b = ClearSightStepRules.IsEffectiveMoveFirst(0.36f, 0.3f) &&
                     ClearSightStepRules.NeedsAbilitySightSpot(false, true, 4f, 9f, 0f, 0.3f);
            Assert.True(acc > 0f && b);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                acc += ValueModel.SkillCheckChance(17, 37);
                ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 4f, false, false, false, 100f, 10, out d, out k);
                acc += d + k;
                acc += ItemReadingRules.RetaliationValue(3f, 15f, 12.5f, 5f);
                b ^= ClearSightStepRules.IsEffectiveMoveFirst(0.36f, 0.3f) &&
                     ClearSightStepRules.NeedsAbilitySightSpot(false, true, 4f, 9f, 0f, 0.3f);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, after - before);
        }
    }
}
