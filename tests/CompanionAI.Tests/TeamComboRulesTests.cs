using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v0.9.0 M4.4: save setup for a partner caster, and ground-control areas that overlap.</summary>
    public sealed class TeamComboRulesTests
    {
        [Fact]
        public void SaveSetup_IsThePartnersExtraFailChance_CappedAtAQuarterOfTheDebuff()
        {
            // Shaken (-2 saves): DC 20 against save +12 fails 35 % before, 45 % after: +10 %, under a quarter of a 0.6 share.
            Assert.Equal(0.10f, TeamComboRules.SaveSetupBonus(0.6f, 2f, 20, 12), 4);
            // A small debuff share caps it: a quarter of 0.2.
            Assert.Equal(0.05f, TeamComboRules.SaveSetupBonus(0.2f, 2f, 20, 12), 4);
        }

        [Theory]
        [InlineData(0.6f, 2f, 15, 12)]     // the partner's DC is not save + 4: its spells barely land, the setup is not why
        [InlineData(0.6f, 0.5f, 20, 12)]   // under a point of penalty
        [InlineData(0f, 2f, 20, 12)]       // a debuff worth nothing
        [InlineData(0.6f, 2f, 0, 12)]      // no partner
        [InlineData(0.6f, 4f, 40, 5)]      // the save fails anyway (95 %): nothing to add
        [InlineData(float.NaN, 2f, 20, 12)]
        public void SaveSetup_NothingWithoutAPartnerItHelps(float share, float penalty, int dc, int save) =>
            Assert.Equal(0f, TeamComboRules.SaveSetupBonus(share, penalty, dc, save));

        // The game's CCType flags: MovementImpair 256, MindAffecting 512, Entangle 4096, Nauseate 8192; AllCC leaves out 512.
        private const int Hold = 0x3DFF; // CCType.AllCC

        [Theory]
        [InlineData(4096 | 256, 4096, false, false, true)]   // both entangle (Web, Entangle)
        [InlineData(4096, 8192, false, false, false)]        // entangle against nausea: they layer
        [InlineData(512 | 16, 512 | 8, false, false, false)] // both mind-affecting is a descriptor, not the same hold
        [InlineData(0, 0, true, true, true)]                 // two pits
        [InlineData(0, 0, true, false, false)]               // a pit and nothing read
        [InlineData(0, 0, false, false, false)]              // nothing read is not the same hold
        public void SameHold_ByASharedConditionOrTwoPits(int ca, int cb, bool pa, bool pb, bool same) =>
            Assert.Equal(same, TeamComboRules.SameHold(ca, cb, pa, pb, Hold));

        [Fact]
        public void GroundOverlap_CountsAHeldEnemyAtFortyPercent()
        {
            Assert.Equal(TeamComboRules.GroundOverlapFactor, TeamComboRules.GroundOverlap(true));
            Assert.Equal(1f, TeamComboRules.GroundOverlap(false));
        }
    }
}
