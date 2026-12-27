using System;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>★ v1.0.3 review4: the pure rules behind the review3 log fixes, feedback brief 2 and feature brief batches B and C.</summary>
    public sealed class V103Review4Tests
    {
        // --- crowds, pits, drains, retaliation ---

        [Fact]
        public void ACrowdThatKeepsAUnitOutIsLeftAloneLongerEachTime()
        {
            Assert.Equal(1, SpotRules.CrowdedInARow(0, 1f, 5d));
            Assert.Equal(2, SpotRules.CrowdedInARow(1, 1f, 5d));
            Assert.Equal(1, SpotRules.CrowdedInARow(3, SpotRules.CrowdRadius + 1f, 5d));
            Assert.Equal(1, SpotRules.CrowdedInARow(3, 1f, SpotRules.CrowdWindow + 1d));
            Assert.Equal(1, SpotRules.CrowdedInARow(3, float.NaN, 5d));
            Assert.Equal(0d, SpotRules.CrowdedWait(1));
            Assert.Equal(6d, SpotRules.CrowdedWait(2));
            Assert.Equal(12d, SpotRules.CrowdedWait(3));
            Assert.Equal(24d, SpotRules.CrowdedWait(50));
        }

        [Fact]
        public void NegativeLevelsKillOnlyWhenEnoughHitsCanLand()
        {
            Assert.Equal(0f, RiskMath.DrainDeathChance(2, 0.5f, 1f, 3));
            Assert.Equal(0.25f, RiskMath.DrainDeathChance(2, 0.5f, 1f, 2), 4);
            Assert.Equal(0.75f, RiskMath.DrainDeathChance(2, 0.5f, 2f, 2), 4);
            Assert.Equal(0f, RiskMath.DrainDeathChance(2, 0.5f, 1f, 0));
            Assert.Equal(0f, RiskMath.DrainDeathChance(2, float.NaN, 1f, 1));
        }

        [Fact]
        public void RetaliationTakesNoMoreThanTheAttackerHas()
        {
            Assert.Equal(12f, ItemReadingRules.RetaliationOn(3f, 20f, 5f, 12f));
            Assert.Equal(1f * 10f * 2f * 0.75f, ItemReadingRules.RetaliationOn(1f, 10f, 2f, 500f), 3);
            Assert.Equal(0f, ItemReadingRules.RetaliationOn(1f, 10f, 2f, 0f));
            Assert.Equal(0f, ItemReadingRules.RetaliationOn(float.NaN, 10f, 2f, 50f));
        }

        [Fact]
        public void APitIsWorthLessWhenItLeavesNobodyToFight()
        {
            Assert.Equal(0f, PitRules.SomebodyLeft(1f));
            Assert.Equal(0.75f, PitRules.SomebodyLeft(0.25f), 3);
            Assert.Equal(1f, PitRules.SomebodyLeft(float.NaN));
        }

        [Theory]
        [InlineData(1, 0, true, false, 0, true)]
        [InlineData(1, 1, true, false, 9, false)]    // somebody else is there to fight
        [InlineData(0, 0, true, false, 9, false)]
        [InlineData(1, 0, false, false, 2, false)]   // the party needs the time (review5: for a few rounds)
        [InlineData(1, 0, true, true, 1, false)]     // it still hurts them
        [InlineData(1, 0, true, true, 2, true)]
        public void AnOwnPitIsEndedOnlyWhenItHoldsTheFightUp(int trapped, int targetable, bool fit, bool hurts, int waited, bool release) =>
            Assert.Equal(release, PitRules.ShouldRelease(trapped, targetable, fit, hurts, waited));

        [Fact]
        public void APartyWithOneMemberDownOrNearlySoIsNotFit()
        {
            Assert.True(PitRules.PartyFit(0.8f, 0.5f, 0));
            Assert.False(PitRules.PartyFit(0.8f, 0.5f, 1));
            Assert.False(PitRules.PartyFit(0.8f, 0.1f, 0));
            Assert.False(PitRules.PartyFit(0.3f, 0.3f, 0));
        }

        // --- shoves ---

        [Theory]
        [InlineData(false, true, true, 1f)]
        [InlineData(false, true, false, 0.5f)]
        [InlineData(false, false, true, 0.5f)]
        [InlineData(true, false, false, -1f)]
        [InlineData(true, true, true, 0f)]
        [InlineData(false, false, false, 0f)]
        public void AShoveCountsWhatChanges(bool now, bool near, bool far, float expected) => Assert.Equal(expected, PushRules.Change(now, near, far));

        [Fact]
        public void AShoveIsBounded()
        {
            Assert.Equal(1f, PushRules.Bound(7f));
            Assert.Equal(-1f, PushRules.Bound(-7f));
            Assert.Equal(0f, PushRules.Bound(float.NaN));
        }

        // --- ranges and claws ---

        [Fact]
        public void ARangedCharacterWithNoRangedWeaponKeepsOutOfMelee()
        {
            Assert.True(RoleRules.KeepsOutOfMelee(RangePreference.Ranged, false));
            Assert.False(RoleRules.KeepsOutOfMelee(RangePreference.Ranged, true));
            Assert.False(RoleRules.KeepsOutOfMelee(RangePreference.Mixed, false));
            Assert.False(RoleRules.KeepsOutOfMelee(RangePreference.Melee, false));
            // Above the bar for doing nothing, so a last resort never turns into a stall.
            Assert.True(RoleRules.LastResortValue > 0.5f && RoleRules.LastResortValue < 1f);
        }

        [Fact]
        public void BareFistsAreNoClaws()
        {
            Assert.True(WeaponSetRules.IsClaw(natural: true, unarmed: false));
            Assert.False(WeaponSetRules.IsClaw(natural: true, unarmed: true));
            Assert.False(WeaponSetRules.IsClaw(natural: false, unarmed: false));
        }

        // --- mounts ---

        private static MountFacts Fighter() => new MountFacts
        {
            RiderHp = 1f, MountHp = 1f, Melee = true, Gap = 20f, RiderPace = 9f, MountPace = 15f, ExpectedRounds = 4f, AllyWorth = 60f, PerRound = 20f
        };

        [Fact]
        public void AHealthyFighterAtAnEnemyKeepsFighting()
        {
            var f = Fighter();
            f.InReach = true;
            f.WasRiding = true;
            Assert.Equal(0f, MountRules.Worth(f, out var reason));
            Assert.Equal(MountReason.None, reason);
        }

        [Fact]
        public void AThrownRiderGetsBackOnWhenNobodyEngagesIt()
        {
            var f = Fighter();
            f.WasRiding = true;
            Assert.Equal(30f, MountRules.Worth(f, out var reason), 3);
            Assert.Equal(MountReason.BackInTheSaddle, reason);
            f.MountHp = 0.1f;
            Assert.Equal(0f, MountRules.Worth(f, out _));
        }

        [Fact]
        public void AHurtRiderLeavesOnAHealthierMountOnly()
        {
            var f = Fighter();
            f.RiderHp = 0.2f;
            f.Engagers = 1;
            f.InReach = true;
            Assert.Equal(24f, MountRules.Worth(f, out var reason), 3);
            Assert.Equal(MountReason.GetAway, reason);
            f.MountHp = 0.2f;
            f.RiderHp = 0.3f;
            Assert.Equal(0f, MountRules.Worth(f, out _));
        }

        [Fact]
        public void ALongWayPaysOnlyForWholeRoundsSaved()
        {
            // Turn-based: mounting costs the turn. 20 m is 3 rounds on foot, 2 riding: nothing gained.
            Assert.Equal(0f, MountRules.RoundsSaved(20f, 9f, 15f, realTime: false));
            Assert.Equal(1f, MountRules.RoundsSaved(45f, 9f, 15f, realTime: false));
            Assert.Equal(20f / 9f - 20f / 15f - 0.5f, MountRules.RoundsSaved(20f, 9f, 15f, realTime: true), 3);
            Assert.Equal(0f, MountRules.RoundsSaved(20f, 9f, 9f, realTime: true));
        }

        [Fact]
        public void AFailedMountingIsTriedAgainEverLater()
        {
            Assert.Equal(5f, MountRules.Backoff(1));
            Assert.Equal(20f, MountRules.Backoff(3));
            Assert.Equal(60f, MountRules.Backoff(30));
        }

        // --- counter-buffs ---

        [Fact]
        public void ACastIsAimedAtItsLikelyVictimFirst()
        {
            Assert.Equal(1f, CounterBuffRules.AimShare(true, false, 6));
            Assert.Equal(0.5f, CounterBuffRules.AimShare(false, true, 6));
            Assert.Equal(1f / 6f, CounterBuffRules.AimShare(false, false, 6), 4);
        }

        [Fact]
        public void APreventedShareIsTheFallInTheChance()
        {
            Assert.Equal(0.5f, CounterBuffRules.Prevented(0.6f, 0.3f), 4);
            Assert.Equal(1f, CounterBuffRules.Prevented(0.6f, 0f));
            Assert.Equal(-1f, CounterBuffRules.Prevented(0.1f, 0.9f));
            Assert.Equal(0f, CounterBuffRules.Prevented(0f, 0f));
        }

        [Fact]
        public void LosingAnAllyCountsOnceHoweverLongTheFight()
        {
            Assert.Equal(20f, CounterBuffRules.LossPrevented(40f, 0.5f, 0f, 1f), 3);
            Assert.Equal(40f * 0.75f, CounterBuffRules.LossPrevented(40f, 0.5f, 0f, 2f), 3);
            Assert.True(CounterBuffRules.LossPrevented(40f, 0.5f, 0f, 50f) <= 40f);
            Assert.Equal(0f, CounterBuffRules.LossPrevented(40f, 0.5f, 0.5f, 3f));
            Assert.True(CounterBuffRules.LossPrevented(40f, 0.2f, 0.5f, 1f) < 0f);
            Assert.Equal(0f, CounterBuffRules.LossPrevented(float.NaN, 0.5f, 0f, 1f));
        }

        [Fact]
        public void SaveBonusesTakeTheReadCastsOrAQuarterOfTheFlatPrice()
        {
            Assert.Equal(8f, CounterBuffRules.SavesKept(8f, 4f));
            Assert.Equal(1f, CounterBuffRules.SavesKept(0f, 4f));
            Assert.Equal(-1f, CounterBuffRules.SavesKept(0f, -4f));
            Assert.Equal(-8f, CounterBuffRules.SavesKept(-8f, -4f));
        }

        [Fact]
        public void AnArmourPointIsWorthTwiceAsMuchToAPartyThatMisses()
        {
            // 60 % to hit: the old flat 4 % a point.
            Assert.Equal(0.04f, CounterBuffRules.ArmorPenaltyShare(0.05f / 0.6f), 4);
            Assert.Equal(0.08f, CounterBuffRules.ArmorPenaltyShare(0.05f / 0.3f), 4);
            Assert.Equal(0f, CounterBuffRules.ArmorPenaltyShare(0f));
            Assert.Equal(0f, CounterBuffRules.ArmorPenaltyShare(float.NaN));
        }

        [Fact]
        public void TheReadArmourShareReplacesTheFlatOneOnly()
        {
            Assert.Equal(ValueModel.DebuffShare(2f, 1f, 4f, 2f, 2f, 0f), ValueModel.DebuffShare(2f, 1f, 2f, 2f, 0.16f), 4);
            Assert.Equal(ValueModel.DebuffCap, ValueModel.DebuffShare(0f, 0f, 0f, 0f, 5f));
        }

        [Fact]
        public void TheRulesAllocateNothing()
        {
            float sum = 0f;
            void Work()
            {
                var f = Fighter();
                for (int i = 0; i < 1000; i++)
                {
                    sum += CounterBuffRules.AimShare(false, true, i) + CounterBuffRules.Prevented(0.5f, 0.2f) + CounterBuffRules.LossPrevented(4f, 0.5f, 0.1f, 3f) +
                           CounterBuffRules.SavesKept(1f, 2f) + CounterBuffRules.ArmorPenaltyShare(0.1f) + PushRules.Change(false, true, false) +
                           PushRules.Bound(i) + PitRules.SomebodyLeft(0.5f) + MountRules.Worth(f, out _) + RiskMath.DrainDeathChance(4, 0.5f, 1f, 2);
                }
            }
            Work();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Work();
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 256, "the rules allocate");
            Assert.False(float.IsNaN(sum));
        }
    }
}
