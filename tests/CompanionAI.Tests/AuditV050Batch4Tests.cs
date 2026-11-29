using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>
    /// ★ v0.5.0 audit remediation Batch 4 (LEG-01): verifies pure SummonRules contract after removal of the retired
    /// legacy real-time engine branch.
    /// </summary>
    public class AuditV050Batch4Tests
    {
        [Fact]
        public void SummonFacts_has_no_LegacyRealTime_field_and_drives_both_modes()
        {
            Assert.Null(typeof(SummonFacts).GetField("LegacyRealTime"));
            var rt = new SummonFacts
            {
                FeatureOn = true, ModEnabled = true, TurnBased = false, ModeOn = true,
                TurnBridgeBound = true, InCombat = true, InGame = true, HasBodyAndBrain = true,
                PlayerFaction = true, Conscious = true, HasSummoner = true, SummonerInParty = true,
                SummonerActive = true, ControlCompanions = true, OwnerRowExists = true, OwnerRowEnabled = true,
            };
            Assert.Null(SummonRules.Refusal(rt));
            rt.TurnBased = true;
            Assert.Null(SummonRules.Refusal(rt));
        }
    }
}
