using System;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.7.0 roles slice 1: tests pure RoleRules weights, positive-only control scaling, and backline rules.</summary>
    public sealed class RoleRulesTests
    {
        [Theory]
        [InlineData(AIRole.DPS, RoleCategory.Damage, 1.15f)]
        [InlineData(AIRole.DPS, RoleCategory.SelfBuff, 0.85f)]
        [InlineData(AIRole.DPS, RoleCategory.AllyBuff, 0.70f)]
        [InlineData(AIRole.DPS, RoleCategory.Heal, 0.85f)]
        [InlineData(AIRole.DPS, RoleCategory.Control, 0.95f)]
        [InlineData(AIRole.DPS, RoleCategory.Summon, 0.85f)]
        [InlineData(AIRole.Tank, RoleCategory.Damage, 1.00f)]
        [InlineData(AIRole.Tank, RoleCategory.SelfBuff, 1.15f)]
        [InlineData(AIRole.Tank, RoleCategory.AllyBuff, 0.95f)]
        [InlineData(AIRole.Tank, RoleCategory.Heal, 1.00f)]
        [InlineData(AIRole.Tank, RoleCategory.Control, 1.05f)]
        [InlineData(AIRole.Tank, RoleCategory.Summon, 0.85f)]
        [InlineData(AIRole.Support, RoleCategory.Damage, 0.85f)]
        [InlineData(AIRole.Support, RoleCategory.SelfBuff, 1.10f)]
        [InlineData(AIRole.Support, RoleCategory.AllyBuff, 1.45f)]
        [InlineData(AIRole.Support, RoleCategory.Heal, 1.55f)]
        [InlineData(AIRole.Support, RoleCategory.Control, 1.05f)]
        [InlineData(AIRole.Support, RoleCategory.Summon, 1.00f)]
        public void Weight_MatchesRoleCategoryContract(AIRole role, RoleCategory category, float expected)
        {
            Assert.Equal(expected, RoleRules.Weight(role, category), precision: 4);
        }

        [Fact]
        public void SelfBuffBeatsAllyBuffOnSelfReliantFrontliners_WhileSupportFavorsTeam()
        {
            Assert.True(RoleRules.Weight(AIRole.Tank, RoleCategory.SelfBuff) > RoleRules.Weight(AIRole.Tank, RoleCategory.AllyBuff));
            Assert.True(RoleRules.Weight(AIRole.Tank, RoleCategory.SelfBuff) > 1.0f);
            Assert.True(RoleRules.Weight(AIRole.DPS, RoleCategory.SelfBuff) > RoleRules.Weight(AIRole.DPS, RoleCategory.AllyBuff));
            Assert.True(RoleRules.Weight(AIRole.Support, RoleCategory.Heal) > RoleRules.Weight(AIRole.Support, RoleCategory.SelfBuff));
            Assert.True(RoleRules.Weight(AIRole.Support, RoleCategory.AllyBuff) > RoleRules.Weight(AIRole.Support, RoleCategory.SelfBuff));
        }

        [Fact]
        public void ScaleControlNet_ScalesOnlyPositivePayoffAndNeverShrinksFriendlyFire()
        {
            // Net harmful cast (ally cost > enemy value) stays exact unscaled negative regardless of role.
            Assert.Equal(-15f, RoleRules.ScaleControlNet(10f, 25f, AIRole.Support), precision: 4);
            Assert.Equal(-15f, RoleRules.ScaleControlNet(10f, 25f, AIRole.Tank), precision: 4);
            Assert.Equal(-15f, RoleRules.ScaleControlNet(10f, 25f, AIRole.DPS), precision: 4);

            // Net zero stays zero.
            Assert.Equal(0f, RoleRules.ScaleControlNet(12f, 12f, AIRole.Tank), precision: 4);

            // Net positive with w >= 1 scales net payoff cleanly without amplifying friendly-fire harm.
            Assert.Equal((30f - 10f) * 1.05f, RoleRules.ScaleControlNet(30f, 10f, AIRole.Support), precision: 4);
            Assert.Equal((30f - 10f) * 1.05f, RoleRules.ScaleControlNet(30f, 10f, AIRole.Tank), precision: 4);

            // Net positive with DPS w = 0.95 keeps allyControlCost completely unshrunk: 10*0.95 - 9.8 = -0.3 (not positive!).
            Assert.Equal(-0.3f, RoleRules.ScaleControlNet(10f, 9.8f, AIRole.DPS), precision: 4);
            Assert.Equal(30f * 0.95f - 10f, RoleRules.ScaleControlNet(30f, 10f, AIRole.DPS), precision: 4);

            // NaN/Infinity guards.
            Assert.Equal(-5f, RoleRules.ScaleControlNet(float.NaN, 5f, AIRole.Support), precision: 4);
            Assert.Equal(0f, RoleRules.ScaleControlNet(float.NaN, 0f, AIRole.Support), precision: 4);
            Assert.Equal(20f * 1.05f, RoleRules.ScaleControlNet(20f, float.NaN, AIRole.Support), precision: 4);
        }

        [Theory]
        // Explicit Melee is NEVER forced into backline, even for Support without melee/shield check.
        [InlineData(AIRole.Support, RangePreference.Melee, false, false, false, false)]
        [InlineData(AIRole.Support, RangePreference.Melee, false, true, false, false)]
        [InlineData(AIRole.Tank, RangePreference.Melee, false, true, false, false)]
        // PureMage, explicit Ranged, or ranged weapon always prefer backline.
        [InlineData(AIRole.Support, RangePreference.Ranged, false, false, true, true)]
        [InlineData(AIRole.DPS, RangePreference.Ranged, false, true, false, true)]
        [InlineData(AIRole.Support, RangePreference.Mixed, true, false, false, true)]
        [InlineData(AIRole.DPS, RangePreference.Melee, false, true, true, true)]
        // Mixed + Support only prefers backline when lacking melee weapon or shield.
        [InlineData(AIRole.Support, RangePreference.Mixed, false, false, false, true)]
        [InlineData(AIRole.Support, RangePreference.Mixed, false, true, false, false)] // Camellia / Battle Oracle / Melee Cleric
        // ★ v1.0.3: so does every role but Tank (an empty-handed Controller or blaster).
        [InlineData(AIRole.DPS, RangePreference.Mixed, false, false, false, true)]
        [InlineData(AIRole.Controller, RangePreference.Mixed, false, false, false, true)]
        [InlineData(AIRole.Controller, RangePreference.Mixed, false, true, false, false)]
        [InlineData(AIRole.Tank, RangePreference.Mixed, false, false, false, false)]
        [InlineData(AIRole.Tank, RangePreference.Mixed, false, true, false, false)]
        public void PrefersBackline_RespectsMeleePreferencesAndHybridSupports(
            AIRole role, RangePreference pref, bool hasRangedWeapon, bool hasMeleeOrShield, bool pureMage, bool expected)
        {
            Assert.Equal(expected, RoleRules.PrefersBackline(role, pref, hasRangedWeapon, hasMeleeOrShield, pureMage));
        }

        [Fact]
        public void RiskCautionAndTankPeel_MatchRoleContracts()
        {
            Assert.Equal(0.6f, RoleRules.RiskTolerance(AIRole.Tank), precision: 4);
            Assert.Equal(1.0f, RoleRules.RiskTolerance(AIRole.DPS), precision: 4);
            Assert.Equal(1.0f, RoleRules.RiskTolerance(AIRole.Support), precision: 4);

            Assert.Equal(0.35f, RoleRules.CautionBelow(AIRole.Tank), precision: 4);
            Assert.Equal(0.50f, RoleRules.CautionBelow(AIRole.DPS), precision: 4);
            Assert.Equal(0.50f, RoleRules.CautionBelow(AIRole.Support), precision: 4);

            Assert.Equal(1.25f, RoleRules.TankPeelMultiplier(AIRole.Tank, true), precision: 4);
            Assert.Equal(1.00f, RoleRules.TankPeelMultiplier(AIRole.Tank, false), precision: 4);
            Assert.Equal(1.00f, RoleRules.TankPeelMultiplier(AIRole.DPS, true), precision: 4);
            Assert.Equal(1.00f, RoleRules.TankPeelMultiplier(AIRole.Support, true), precision: 4);
            Assert.Equal(1.00f, RoleRules.RiskTolerance(AIRole.Balanced), precision: 4);
            Assert.Equal(1.00f, RoleRules.RiskTolerance(AIRole.Controller), precision: 4);
            Assert.Equal(0.50f, RoleRules.CautionBelow(AIRole.Balanced), precision: 4);
            Assert.Equal(0.50f, RoleRules.CautionBelow(AIRole.Controller), precision: 4);
        }

        [Theory]
        [InlineData(AIRole.Balanced, RoleCategory.Damage, 1.00f)]
        [InlineData(AIRole.Balanced, RoleCategory.SelfBuff, 1.00f)]
        [InlineData(AIRole.Balanced, RoleCategory.AllyBuff, 1.00f)]
        [InlineData(AIRole.Balanced, RoleCategory.Heal, 1.00f)]
        [InlineData(AIRole.Balanced, RoleCategory.Control, 1.00f)]
        [InlineData(AIRole.Balanced, RoleCategory.Summon, 1.00f)]
        [InlineData(AIRole.Controller, RoleCategory.Damage, 0.85f)]
        [InlineData(AIRole.Controller, RoleCategory.SelfBuff, 1.05f)]
        [InlineData(AIRole.Controller, RoleCategory.AllyBuff, 1.05f)]
        [InlineData(AIRole.Controller, RoleCategory.Heal, 0.95f)]
        [InlineData(AIRole.Controller, RoleCategory.Control, 1.30f)]
        [InlineData(AIRole.Controller, RoleCategory.Summon, 1.25f)]
        public void Weight_BalancedAndControllerMatchMatrix(AIRole role, RoleCategory category, float expected)
        {
            Assert.Equal(expected, RoleRules.Weight(role, category), precision: 4);
        }

        [Fact]
        public void ControllerScaleControlNet_AmplifiesPositiveControlWithoutShrinkingFriendlyFire()
        {
            Assert.Equal((30f - 10f) * 1.30f, RoleRules.ScaleControlNet(30f, 10f, AIRole.Controller), precision: 4);
            Assert.Equal(-5f, RoleRules.ScaleControlNet(20f, 25f, AIRole.Controller), precision: 4);
            Assert.Equal(0f, RoleRules.ScaleControlNet(15f, 15f, AIRole.Controller), precision: 4);
            Assert.Equal(20f, RoleRules.ScaleControlNet(30f, 10f, AIRole.Balanced), precision: 4);
        }

        [Theory]
        [InlineData(AIRole.Controller, 1, 0, 1.12f)]
        [InlineData(AIRole.Controller, 2, 0, 1.12f)]
        [InlineData(AIRole.Controller, 2, 1, 1.00f)]
        [InlineData(AIRole.Controller, 3, 0, 1.00f)]
        [InlineData(AIRole.Balanced, 1, 0, 1.00f)]
        [InlineData(AIRole.DPS, 1, 0, 1.00f)]
        [InlineData(AIRole.Support, 1, 0, 1.00f)]
        public void OpeningSummonFactor_GivesSmallBoundedRoundOneTwoTieBreakerOnly(
            AIRole role, int round, int livingOwnSummons, float expected)
        {
            Assert.Equal(expected, RoleRules.OpeningSummonFactor(role, round, livingOwnSummons), precision: 4);
        }

        [Fact]
        public void EnumOrdinalsStayBackwardsCompatible_AndSanitizeRoleRejectsOutOfRangeValues()
        {
            Assert.Equal(0, (int)AIRole.DPS);
            Assert.Equal(1, (int)AIRole.Tank);
            Assert.Equal(2, (int)AIRole.Support);
            Assert.Equal(3, (int)AIRole.Balanced);
            Assert.Equal(4, (int)AIRole.Controller);

            for (int i = 0; i <= 4; i++)
                Assert.Equal((AIRole)i, SettingsSanitizer.SanitizeRole((AIRole)i));

            Assert.Equal(AIRole.DPS, SettingsSanitizer.SanitizeRole((AIRole)(-1)));
            Assert.Equal(AIRole.DPS, SettingsSanitizer.SanitizeRole((AIRole)99));
        }
    }
}
