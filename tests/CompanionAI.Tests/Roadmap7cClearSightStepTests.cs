// ★ v0.5.0 roadmap Batch 7C: unit tests for bounded (<= 8 spots) sightless-archer local clear-sight 5-ft step rules.
using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class Roadmap7cClearSightStepTests
    {
        [Fact]
        public void LateralOffsets_StayStrictlyWithinEightSpotBoundAndPreserveRadius()
        {
            // 1 forward probe + 7 lateral probes == 8 max local spots.
            Assert.Equal(ClearSightStepRules.MaxLocalStepSpots - 1, ClearSightStepRules.LateralAnglesDeg.Length);
            Assert.True(ClearSightStepRules.LateralAnglesDeg.Length + 1 <= 8);

            // Rotating (1, 0) by +90 deg gives (0, +r) and by -90 deg gives (0, -r).
            ClearSightStepRules.ComputeStepOffset(1f, 0f, 90f, 1.5f, out float dx90, out float dz90);
            Assert.Equal(0f, dx90, 4);
            Assert.Equal(1.5f, dz90, 4);

            ClearSightStepRules.ComputeStepOffset(1f, 0f, -90f, 1.5f, out float dxM90, out float dzM90);
            Assert.Equal(0f, dxM90, 4);
            Assert.Equal(-1.5f, dzM90, 4);

            // Every lateral offset preserves radius magnitude.
            foreach (float angle in ClearSightStepRules.LateralAnglesDeg)
            {
                ClearSightStepRules.ComputeStepOffset(0.6f, 0.8f, angle, 1.275f, out float dx, out float dz);
                float mag = (float)Math.Sqrt(dx * dx + dz * dz);
                Assert.Equal(1.275f, mag, 3);
            }
        }

        [Fact]
        public void ShouldSearchLateralStep_ActivatesOnlyWhenInRangeYetSightBlockedAndStraightStepFailed()
        {
            // Target in range (8m <= 13.8m) but !inReach and straight step blocked -> search!
            Assert.True(ClearSightStepRules.ShouldSearchLateralStep(inReach: false, straightStepWorks: false, dist: 8f, reach: 13.8f, stepRadius: 1.275f));
            // Already in reach/sight -> skip!
            Assert.False(ClearSightStepRules.ShouldSearchLateralStep(inReach: true, straightStepWorks: false, dist: 8f, reach: 13.8f, stepRadius: 1.275f));
            // Straight step already works -> skip!
            Assert.False(ClearSightStepRules.ShouldSearchLateralStep(inReach: false, straightStepWorks: true, dist: 8f, reach: 13.8f, stepRadius: 1.275f));
            // Out of weapon range -> skip (ordinary Move+Attack / Advance handles closing)!
            Assert.False(ClearSightStepRules.ShouldSearchLateralStep(inReach: false, straightStepWorks: false, dist: 15f, reach: 13.8f, stepRadius: 1.275f));
            // Too little step range left -> skip!
            Assert.False(ClearSightStepRules.ShouldSearchLateralStep(inReach: false, straightStepWorks: false, dist: 8f, reach: 13.8f, stepRadius: 0.2f));
        }

        [Fact]
        public void EffectiveStepRadius_AndFiveFootOnlyGuard_MatchModeContracts()
        {
            // TB uses FiveFootRange * 0.85 when CanFiveFoot is true; 0 when spent or NoMovementLeft.
            Assert.Equal(1.275f, ClearSightStepRules.EffectiveStepRadius(false, true, 1.5f, true, 9f, false), 4);
            Assert.Equal(0f, ClearSightStepRules.EffectiveStepRadius(false, false, 1.5f, true, 9f, false), 4);
            Assert.Equal(0f, ClearSightStepRules.EffectiveStepRadius(false, true, 1.5f, true, 9f, true), 4);

            // RT caps local sight step at 1.5m.
            Assert.Equal(1.5f, ClearSightStepRules.EffectiveStepRadius(true, false, 0f, true, 9f, false), 4);
            Assert.Equal(0.9f, ClearSightStepRules.EffectiveStepRadius(true, false, 0f, true, 1.0f, false), 4);

            // TB lateral full-attack sight step enforces fiveFootOnly so it never spends a Move action; RT does not.
            Assert.True(ClearSightStepRules.RequiresFiveFootOnlyGuard(false, moveFirst: true, fullAttack: true, fullAttackApproach: true, isRealTime: false));
            Assert.False(ClearSightStepRules.RequiresFiveFootOnlyGuard(false, moveFirst: true, fullAttack: true, fullAttackApproach: true, isRealTime: true));
            Assert.False(ClearSightStepRules.RequiresFiveFootOnlyGuard(false, moveFirst: true, fullAttack: false, fullAttackApproach: false, isRealTime: false));
            Assert.True(ClearSightStepRules.RequiresFiveFootOnlyGuard(true, moveFirst: false, fullAttack: false, fullAttackApproach: false, isRealTime: false));
        }
    }
}
