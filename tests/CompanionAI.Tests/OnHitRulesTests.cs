using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>coverage7 follow-ups: the hits of a routine that fire an on-hit rider (Tactics/OnHitRules.cs).</summary>
    public class OnHitRulesTests
    {
        [Fact]
        public void OnlySuitableWeaponsFireTheRider()
        {
            // Schir: a bardiche disease does not fire on the gore.
            float fired = OnHitRules.FiringHits(new[] { true, false }, new[] { 0.6f, 0.8f }, false, false, 1f);
            Assert.Equal(0.6f, fired, 4);
        }

        [Fact]
        public void EveryAttackOfASingleWeaponRoutineFires()
        {
            // A Shadow's three touches.
            Assert.Equal(1.5f, OnHitRules.FiringHits(new[] { true, true, true }, new[] { 0.7f, 0.5f, 0.3f }, false, false, 1f), 4);
        }

        [Fact]
        public void FirstAttackOnlyCountsTheFirstLine()
        {
            Assert.Equal(0.7f, OnHitRules.FiringHits(new[] { true, true }, new[] { 0.7f, 0.5f }, true, false, 1f), 4);
            Assert.Equal(0f, OnHitRules.FiringHits(new[] { false, true }, new[] { 0.7f, 0.5f }, true, false, 1f), 4);
        }

        [Fact]
        public void FirstHitOnlyFiresOnceAtMost()
        {
            Assert.Equal(1f - 0.3f * 0.5f, OnHitRules.FiringHits(new[] { true, true }, new[] { 0.7f, 0.5f }, false, true, 1f, hadHit: false), 4);
        }

        [Fact]
        public void UnknownHadHitCannotAssumeAnOpeningMissResetsTheNativeTrigger()
        {
            Assert.Equal(0.7f, OnHitRules.FiringHits(new[] { true, true }, new[] { 0.7f, 0.5f }, false, true, 1f), 4);
            Assert.Equal(0f, OnHitRules.FiringHits(new[] { true, true }, new[] { 0f, 1f }, false, true, 1f));
        }

        [Fact]
        public void UnsuitableOpeningWeaponDoesNotResetHadHit()
        {
            Assert.Equal(0f, OnHitRules.FiringHits(new[] { false, true }, new[] { 1f, 1f }, false, true, 1f));
            Assert.Equal(1f, OnHitRules.FiringHits(new[] { false, true }, new[] { 1f, 1f }, false, true, 1f, hadHit: false));
        }

        [Fact]
        public void GrappleReachBelongsToEachLineRatherThanTheRoutineAverage()
        {
            var run = ValueModel.GrappleRun.Begin();
            float first = 0.8f * run.Reach;
            run.Next(0.8f, true, 1f);
            float second = 0.8f * run.Reach;
            Assert.Equal(0.8f, OnHitRules.FiringHits(new[] { true, false }, new[] { first, second }, false, false, 1f), 4);
            Assert.Equal(0.16f, OnHitRules.FiringHits(new[] { false, true }, new[] { first, second }, false, false, 1f), 4);
        }

        [Fact]
        public void AGrappleThatEndsTheRoutineScalesTheFirings()
        {
            Assert.Equal(0.6f, OnHitRules.FiringHits(new[] { true, true }, new[] { 0.6f, 0.6f }, false, false, 0.5f), 4);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        public void NothingRunsNothingFires(float reached) =>
            Assert.Equal(0f, OnHitRules.FiringHits(new[] { true }, new[] { 0.9f }, false, false, reached));

        [Fact]
        public void MismatchedOrMissingLinesFireNothingBeyondTheShorter()
        {
            Assert.Equal(0f, OnHitRules.FiringHits(null, new[] { 0.5f }, false, false, 1f));
            Assert.Equal(0.5f, OnHitRules.FiringHits(new[] { true }, new[] { 0.5f, 0.9f }, false, false, 1f), 4);
        }

        // ★ v0.9.0 M4.2: on-miss triggers (Destructive Shockwave) fire on each suitable line's chance to be made and miss.
        [Fact]
        public void MissesAddUpOverTheSuitableLines()
        {
            // A three-attack melee routine hitting 0.7, 0.45, 0.2: 0.3 + 0.55 + 0.8 misses.
            Assert.Equal(1.65f, OnHitRules.FiringMisses(new[] { true, true, true }, new[] { 0.3f, 0.55f, 0.8f }), 4);
            // A ranged off-hand line does not suit a melee-only trigger.
            Assert.Equal(0.3f, OnHitRules.FiringMisses(new[] { true, false }, new[] { 0.3f, 0.6f }), 4);
        }

        [Fact]
        public void AMissThatIsNeverMadeFiresNothing()
        {
            // A grapple that ends the routine before the second line: its miss chance already carries the reach.
            var run = ValueModel.GrappleRun.Begin();
            float first = (1f - 0.8f) * run.Reach;
            run.Next(0.8f, true, 1f);
            float second = (1f - 0.8f) * run.Reach;
            Assert.Equal(first + second, OnHitRules.FiringMisses(new[] { true, true }, new[] { first, second }), 4);
            Assert.True(second < first);
        }

        [Fact]
        public void UnreadableMissesFireNothing()
        {
            Assert.Equal(0f, OnHitRules.FiringMisses(null, new[] { 0.5f }));
            Assert.Equal(0f, OnHitRules.FiringMisses(new[] { true }, new[] { float.NaN }));
            Assert.Equal(1f, OnHitRules.FiringMisses(new[] { true, true }, new[] { -0.2f, 1.4f }), 4);
        }
    }
}
