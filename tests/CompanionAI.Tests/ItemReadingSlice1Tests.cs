using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class ItemReadingSlice1Tests
    {
        [Fact]
        public void Invincibility_LowHpLivingDrinker_WorthLessThanNothing()
        {
            // InvincibilityBuff: 3 rounds of CompleteDamageImmunity, Deactivated 10d10 (mean 55) Fort DC 35 half on save.
            // Low-HP drinker (35 HP, death margin 14): end blast threatens instant drop/death and outweighs 3 rounds of immunity.
            float net = DrawbackItemRules.ImmunityWithEndDamageNet(
                incomingPerRound: 35f,
                rounds: 3f,
                currentHp: 35f,
                unitWorth: 60f,
                failChance: 0.85f,
                failDamage: 55f,
                passDamage: 27.5f,
                deathMargin: 14f);

            Assert.True(net < 0f, $"Expected negative net value for low-HP living drinker, got {net:0.##}");
        }

        [Fact]
        public void Invincibility_HealthyDrinkerUnderHighThreat_WorthALot()
        {
            // Healthy tank (140 HP, high incoming 60/rd over 3 rounds): end blast is safe while prevented damage is large.
            float net = DrawbackItemRules.ImmunityWithEndDamageNet(
                incomingPerRound: 60f,
                rounds: 3f,
                currentHp: 140f,
                unitWorth: 60f,
                failChance: 0.85f,
                failDamage: 55f,
                passDamage: 27.5f,
                deathMargin: 14f);

            Assert.True(net > 40f, $"Expected large positive value for healthy drinker under high threat, got {net:0.##}");
        }

        [Fact]
        public void Invincibility_HealthyDrinkerLowThreat_Withheld()
        {
            // Healthy unit under negligible threat (10/rd): expected end damage outweighs prevention gain.
            float net = DrawbackItemRules.ImmunityWithEndDamageNet(
                incomingPerRound: 10f,
                rounds: 3f,
                currentHp: 140f,
                unitWorth: 60f,
                failChance: 0.85f,
                failDamage: 55f,
                passDamage: 27.5f,
                deathMargin: 14f);

            Assert.True(net < 0f, $"Expected potion to be withheld under low threat, got {net:0.##}");
        }

        [Fact]
        public void Invincibility_LowHpUndeadDrinker_ZeroEndDamageCostAndHighNetValue()
        {
            // NegativeEnergyAffinity grants immunity to NegativeEnergy -> AfterTargetReduction gives 0 fail/pass damage.
            float net = DrawbackItemRules.ImmunityWithEndDamageNet(
                incomingPerRound: 35f,
                rounds: 3f,
                currentHp: 35f,
                unitWorth: 60f,
                failChance: 0.85f,
                failDamage: 0f,
                passDamage: 0f,
                deathMargin: 10f);

            Assert.True(net > 80f, $"Expected high positive net value for low-HP undead drinker, got {net:0.##}");
        }

        [Fact]
        public void InstantRecovery_WorthMoreWithMoreHurtAlliesInRange()
        {
            float fatigue = DrawbackItemRules.FatigueCost(unitWorth: 50f, remainingRounds: 3f, usesStrengthOrDexterity: true);
            float selfDmg = DrawbackItemRules.SelfDamageCost(failChance: 0.90f, failDamage: 35f, passDamage: 17.5f,
                currentHp: 120f, deathMargin: 14f, unitWorth: 50f);

            float oneHurtAlly = DrawbackItemRules.HealWithCasterDrawbackNet(totalHealValue: 45f, selfDamageCost: selfDmg, fatigueCost: fatigue);
            float threeHurtAllies = DrawbackItemRules.HealWithCasterDrawbackNet(totalHealValue: 135f, selfDamageCost: selfDmg, fatigueCost: fatigue);

            Assert.True(threeHurtAllies > oneHurtAlly,
                $"Expected three hurt allies ({threeHurtAllies:0.##}) > one hurt ally ({oneHurtAlly:0.##})");
            Assert.True(threeHurtAllies > 0f);
        }

        [Fact]
        public void InstantRecovery_WorthLessAsReaderOwnHpFalls()
        {
            float fatigue = DrawbackItemRules.FatigueCost(unitWorth: 50f, remainingRounds: 3f, usesStrengthOrDexterity: false);
            float partyHeal = 85f;

            float costHighHp = DrawbackItemRules.SelfDamageCost(0.90f, 35f, 17.5f, currentHp: 120f, deathMargin: 14f, unitWorth: 50f);
            float costMidHp = DrawbackItemRules.SelfDamageCost(0.90f, 35f, 17.5f, currentHp: 45f, deathMargin: 14f, unitWorth: 50f);
            float costLowHp = DrawbackItemRules.SelfDamageCost(0.90f, 35f, 17.5f, currentHp: 22f, deathMargin: 14f, unitWorth: 50f);

            float netHighHp = DrawbackItemRules.HealWithCasterDrawbackNet(partyHeal, costHighHp, fatigue);
            float netMidHp = DrawbackItemRules.HealWithCasterDrawbackNet(partyHeal, costMidHp, fatigue);
            float netLowHp = DrawbackItemRules.HealWithCasterDrawbackNet(partyHeal, costLowHp, fatigue);

            Assert.True(netHighHp > netMidHp && netMidHp > netLowHp,
                $"Expected monotonic decrease with reader HP: high={netHighHp:0.##}, mid={netMidHp:0.##}, low={netLowHp:0.##}");
            Assert.True(netLowHp < 0f, $"Expected negative net value when reader risks death at 22 HP, got {netLowHp:0.##}");
        }

        [Fact]
        public void FatigueCost_GreaterForMartialThanPureCaster_AndZeroWhenWorthless()
        {
            float martial = DrawbackItemRules.FatigueCost(unitWorth: 60f, remainingRounds: 3f, usesStrengthOrDexterity: true);
            float temporaryMartial = DrawbackItemRules.FatigueCost(unitWorth: 60f, remainingRounds: 3f, usesStrengthOrDexterity: true, permanent: false);
            float caster = DrawbackItemRules.FatigueCost(unitWorth: 60f, remainingRounds: 3f, usesStrengthOrDexterity: false);
            float temporaryCaster = DrawbackItemRules.FatigueCost(unitWorth: 60f, remainingRounds: 3f, usesStrengthOrDexterity: false, permanent: false);
            float zeroWorth = DrawbackItemRules.FatigueCost(unitWorth: 0f, remainingRounds: 3f, usesStrengthOrDexterity: true);

            Assert.True(martial > caster && caster > 0f);
            Assert.True(temporaryMartial > 0f && temporaryMartial < martial);
            Assert.True(temporaryCaster > 0f && temporaryCaster < caster);
            Assert.Equal(0f, zeroWorth);
        }

        [Fact]
        public void DrawbackItemRules_BoundaryInputs_FiniteAndSafe()
        {
            float cost = DrawbackItemRules.SelfDamageCost(failChance: 2f, failDamage: -5f, passDamage: -1f,
                currentHp: 0f, deathMargin: 0f, unitWorth: 40f);
            Assert.Equal(0f, cost);

            float lethalAtOneHp = DrawbackItemRules.SelfDamageCost(failChance: -1f, failDamage: 20f, passDamage: 10f,
                currentHp: 0f, deathMargin: 5f, unitWorth: 40f);
            Assert.False(float.IsNaN(lethalAtOneHp) || float.IsInfinity(lethalAtOneHp));
            Assert.True(lethalAtOneHp > 0f);
        }
    }
}
