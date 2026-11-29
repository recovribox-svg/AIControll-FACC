// ★ v0.5.0 audit (Batch 6 — MOD-02, SAFE-03): unit tests for CodexLib manual-lock sentinels, Int64 group-weight
// summation overflow prevention, and SaddledUnitController mounted real-time stopping radius rules.
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class AuditV050Batch6Tests
    {
        [Fact]
        public void Mod02_ToggleLockRules_HonorsCodexLibSentinels()
        {
            Assert.True(ToggleLockRules.CanSwitchOn(1));
            Assert.True(ToggleLockRules.CanSwitchOff(1));
            Assert.True(ToggleLockRules.CanSwitch(0, true));
            Assert.True(ToggleLockRules.CanSwitch(0, false));

            // NoManualOn: cannot turn on, CAN turn off
            Assert.False(ToggleLockRules.CanSwitchOn(ToggleLockRules.NoManualOn));
            Assert.True(ToggleLockRules.CanSwitchOff(ToggleLockRules.NoManualOn));
            Assert.False(ToggleLockRules.CanSwitch(ToggleLockRules.NoManualOn, true));
            Assert.True(ToggleLockRules.CanSwitch(ToggleLockRules.NoManualOn, false));

            // NoManualOff: CAN turn on, cannot turn off
            Assert.True(ToggleLockRules.CanSwitchOn(ToggleLockRules.NoManualOff));
            Assert.False(ToggleLockRules.CanSwitchOff(ToggleLockRules.NoManualOff));
            Assert.True(ToggleLockRules.CanSwitch(ToggleLockRules.NoManualOff, true));
            Assert.False(ToggleLockRules.CanSwitch(ToggleLockRules.NoManualOff, false));

            // NoManualAny: neither on nor off
            Assert.False(ToggleLockRules.CanSwitchOn(ToggleLockRules.NoManualAny));
            Assert.False(ToggleLockRules.CanSwitchOff(ToggleLockRules.NoManualAny));
        }

        [Fact]
        public void Mod02_FitsGroupWeight_UsesInt64SoThreeSentinelWeightsDoNotOverflowNegative()
        {
            // In Int32: unchecked(788704820 + 788704820 + 788704820) == -1928852836 <= 1 (false pass!)
            long twoActiveSentinels = (long)ToggleLockRules.NoManualOff + ToggleLockRules.NoManualOff;
            Assert.False(ToggleLockRules.FitsGroupWeight(twoActiveSentinels, ToggleLockRules.NoManualOff, groupSize: 1));
            Assert.False(ToggleLockRules.FitsGroupWeight(twoActiveSentinels, 1, groupSize: 2));

            // Ordinary group weights pass within capacity and fail above it.
            Assert.True(ToggleLockRules.FitsGroupWeight(0L, 1, groupSize: 1));
            Assert.False(ToggleLockRules.FitsGroupWeight(1L, 1, groupSize: 1));
            Assert.True(ToggleLockRules.FitsGroupWeight(1L, 1, groupSize: 2));
            // Locked candidate is always rejected even if groupSize were huge.
            Assert.False(ToggleLockRules.FitsGroupWeight(0L, ToggleLockRules.NoManualOn, groupSize: int.MaxValue));
            Assert.False(ToggleLockRules.FitsGroupWeight(0L, ToggleLockRules.NoManualAny, groupSize: int.MaxValue));
        }

        [Fact]
        public void Safe03_MountedWalkRules_MatchesSaddledUnitControllerApproachRadius()
        {
            // Non-melee move / spell / ranged attack always uses rider's approach radius.
            Assert.Equal(8.5f, MountedWalkRules.EffectiveApproachRadius(8.5f, 2.5f, isMeleeAttack: false, mountCanAttack: true), 3);
            Assert.Equal(3.2f, MountedWalkRules.EffectiveApproachRadius(3.2f, 2.5f, isMeleeAttack: true, mountCanAttack: false), 3);

            // Melee attack where rider has reach weapon (3.8m) longer than mount reach (2.5m) and mount can attack:
            // SaddledUnitController runs new UnitAttack(target) on the mount, walking it to 2.5m.
            Assert.Equal(2.5f, MountedWalkRules.EffectiveApproachRadius(3.8f, 2.5f, isMeleeAttack: true, mountCanAttack: true), 3);

            // Melee attack where rider reach (2.0m) <= mount reach (2.5m): mount stops at rider's 2.0m.
            Assert.Equal(2.0f, MountedWalkRules.EffectiveApproachRadius(2.0f, 2.5f, isMeleeAttack: true, mountCanAttack: true), 3);

            // Non-finite inputs guard cleanly.
            Assert.Equal(0f, MountedWalkRules.EffectiveApproachRadius(float.NaN, 2.5f, isMeleeAttack: true, mountCanAttack: true), 3);
            Assert.Equal(3.0f, MountedWalkRules.EffectiveApproachRadius(3.0f, float.NaN, isMeleeAttack: true, mountCanAttack: true), 3);
        }
    }
}
