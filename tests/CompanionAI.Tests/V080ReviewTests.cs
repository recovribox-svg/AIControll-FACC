using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.8.0 review (PRs #147-#150): Coup de Grace keeps sneak attack apart from the critical.</summary>
    public class V080ReviewTests
    {
        [Fact]
        public void CoupDeGrace_SneakCountsOnCritImmuneTargetUnlessPrecisionImmune()
        {
            // Read hit 6 (10 physical, DR 4 taken on the hit): crit-immune keeps no multiplier, sneak 2d6 = 7 after the
            // remaining DR (0): 13.
            ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 4f,
                critImmune: true, precisionImmune: false, fortKillImmune: false,
                targetHpLeft: 100f, targetFortSave: 10, out float critOnly, out _);
            Assert.Equal(13f, critOnly, 4);

            // Precision-immune as well (an incorporeal target against a weapon that is not ghost touch): the hit alone.
            ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 4f,
                critImmune: true, precisionImmune: true, fortKillImmune: false,
                targetHpLeft: 100f, targetFortSave: 10, out float both, out _);
            Assert.Equal(6f, both, 4);

            // Halved physical damage (incorporeal, ghost-touch-less magic weapon) halves the sneak dice too.
            ValueModel.CoupDeGraceEstimate(5f, 10f, 0.5f, true, 10f, 3, 2, 0f,
                critImmune: true, precisionImmune: false, fortKillImmune: false,
                targetHpLeft: 100f, targetFortSave: 10, out float halved, out _);
            Assert.Equal(8.5f, halved, 4);

            // Unread hit: raw 10 unmultiplied plus sneak 7, less DR 2.
            ValueModel.CoupDeGraceEstimate(0f, 0f, 1f, false, 10f, 3, 2, 2f,
                critImmune: true, precisionImmune: false, fortKillImmune: false,
                targetHpLeft: 100f, targetFortSave: 10, out float unread, out _);
            Assert.Equal(15f, unread, 4);

            // An undead target is not crit-immune in this game: full critical and sneak, but no Fortitude kill.
            ValueModel.CoupDeGraceEstimate(10f, 10f, 1f, true, 10f, 3, 2, 0f,
                critImmune: false, precisionImmune: false, fortKillImmune: true,
                targetHpLeft: 100f, targetFortSave: 5, out float undead, out float undeadKill);
            Assert.Equal(37f, undead, 4);
            Assert.Equal(0f, undeadKill);
        }
    }
}
