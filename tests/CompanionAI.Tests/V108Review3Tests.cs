using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>v1.0.8 review3: a frightened unit out of sight of its enemies, and a healthy rider on foot.</summary>
    public class V108Review3Tests
    {
        private static readonly ActionPermissions Frightened = new ActionPermissions { PanicsAtSight = true };

        [Theory]
        [InlineData(true, false)]    // an advance
        [InlineData(false, true)]    // a walk and an attack, a bomb thrown after a walk
        public void AFrightenedUnitDoesNotWalkTowardsAnEnemy(bool plainMove, bool mainAction) =>
            Assert.NotNull(ActionRules.Refusal(Frightened, plainMove, walks: true, mainAction: mainAction, nearsEnemy: true));

        [Theory]
        [InlineData(true, true, false)]     // a withdrawal, a way out of an area
        [InlineData(false, true, true)]     // a heal brought to an ally
        [InlineData(false, false, true)]    // anything done where it stands
        public void ItStillDoesEverythingElse(bool plainMove, bool walks, bool mainAction) =>
            Assert.Null(ActionRules.Refusal(Frightened, plainMove, walks, mainAction));

        [Fact]
        public void TheOthersAdvanceAsBefore() =>
            Assert.Null(ActionRules.Refusal(new ActionPermissions(), plainMove: true, walks: true, mainAction: false, nearsEnemy: true));

        [Fact]
        public void AHealthyFighterAtAnEnemyDoesNotMountToGetAway()
        {
            // Two enemies at a rider with 90 % of its hit points: the share read as 0.9 % made this an escape.
            var f = new MountFacts { RiderHp = 0.9f, MountHp = 1f, Melee = true, InReach = true, Engagers = 2, ExpectedRounds = 4f, AllyWorth = 60f, PerRound = 20f };
            Assert.Equal(0f, MountRules.Worth(f, out _));
            f.RiderHp = 0.009f;
            Assert.True(MountRules.Worth(f, out var reason) > 0f && reason == MountReason.GetAway);
        }
    }
}
