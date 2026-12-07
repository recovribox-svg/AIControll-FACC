using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.6.70 review1: unit tests for pure playtest fix rules.</summary>
    public sealed class V0670PlaytestFixesTests
    {
        [Theory]
        [InlineData(true, true, true, true, true, true)]     // started with carrier buff & DeactivateImmediately -> off succeeds
        [InlineData(true, true, false, false, true, false)]  // unlocked before activation started -> IsOn = false silently no-ops
        [InlineData(true, true, true, false, true, false)]   // no AppliedBuff -> OnTurnOff cannot clear Feature.Active
        [InlineData(true, false, true, true, true, false)]   // already !IsOn -> SetIsOn(false) returns immediately
        [InlineData(true, true, true, true, false, false)]   // !DeactivateImmediately -> waits for next round instead of toggling free
        [InlineData(false, false, false, false, true, true)] // inactive + !IsOn -> switching on allowed
        [InlineData(false, true, false, false, true, false)] // already IsOn -> switching on would no-op
        public void MagusToggle_CanChangeNow_MatchesNativeLifecycle(
            bool featureActive, bool isOn, bool isStarted, bool hasAppliedBuff, bool deactivateImmediately, bool expected)
        {
            Assert.Equal(expected, MagusToggleRules.CanChangeNow(featureActive, isOn, isStarted, hasAppliedBuff, deactivateImmediately));
        }

        [Fact]
        public void SpotRules_DetourCost_PrefersClearLateralMarginOverGrazingSpot()
        {
            float clearLonger = SpotRules.DetourCost(0f, walk: 12f, grazedArea: false);
            float grazingShorter = SpotRules.DetourCost(0f, walk: 4f, grazedArea: true);
            float grazingWithRisk = SpotRules.DetourCost(8f, walk: 4f, grazedArea: true);

            Assert.True(clearLonger < grazingShorter);
            Assert.Equal(0.05f * 12f, clearLonger, precision: 4);
            Assert.True(grazingShorter < grazingWithRisk);
        }

        [Theory]
        [InlineData(0f, 0f, 1f)]       // assessed with no recorded spells/heals -> keep full attack weight
        [InlineData(20f, 0f, 1f)]      // pure martial attacker -> 1
        [InlineData(0f, 35f, 0f)]      // pure spellcaster -> 0 attack share
        [InlineData(1f, 19f, 0.05f)]   // backup staff/crossbow vs real spells -> 1 / 20
        [InlineData(25f, 15f, 1f)]     // weapon >= spell -> 1
        [InlineData(float.NaN, 10f, 1f)]
        public void ValueModel_AttackThreatShare_SplitsWeaponAndSpellThreats(float weapon, float spell, float expected)
        {
            Assert.Equal(expected, ValueModel.AttackThreatShare(weapon, spell), precision: 4);
        }

        [Fact]
        public void MovingAreaRules_NonControlAreaBuff_CapsMobileStayAndDiscountsRealTimeTicks()
        {
            Assert.Equal(1f, MovingAreaRules.AreaBuffMobileStay(6f, recipientHeld: false, areaControls: false), precision: 4);
            Assert.Equal(0.5f, MovingAreaRules.AreaBuffMobileStay(0.5f, recipientHeld: false, areaControls: false), precision: 4);
            Assert.Equal(6f, MovingAreaRules.AreaBuffMobileStay(6f, recipientHeld: true, areaControls: false), precision: 4);
            Assert.Equal(6f, MovingAreaRules.AreaBuffMobileStay(6f, recipientHeld: false, areaControls: true), precision: 4);
            Assert.Equal(0f, MovingAreaRules.AreaBuffMobileStay(0f, recipientHeld: true, areaControls: true));
            Assert.Equal(0f, MovingAreaRules.AreaBuffMobileStay(float.NaN, recipientHeld: false, areaControls: false));

            Assert.Equal(0.35f, MovingAreaRules.MobileAreaBuffTickWeight(recipientHeld: false, areaControls: false, realTime: true), precision: 4);
            Assert.Equal(1f, MovingAreaRules.MobileAreaBuffTickWeight(recipientHeld: false, areaControls: false, realTime: false), precision: 4);
            Assert.Equal(1f, MovingAreaRules.MobileAreaBuffTickWeight(recipientHeld: true, areaControls: false, realTime: true), precision: 4);
            Assert.Equal(1f, MovingAreaRules.MobileAreaBuffTickWeight(recipientHeld: false, areaControls: true, realTime: true), precision: 4);
        }
    }
}
