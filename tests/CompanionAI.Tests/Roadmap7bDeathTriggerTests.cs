// ★ v0.5.0 roadmap Batch 7B: unit tests for DeathTriggerRules covering every native gate, recipient-side rule,
// multi-source harm accumulation, nonlethal chip, pending lethal hit marginal attribution, immunity, summons/downed
// allies, incomplete dispel classification, and the last-enemy unavoidable-harm progress guarantee.
using System.Collections.Generic;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public class Roadmap7bDeathTriggerTests
    {
        [Fact]
        public void ShouldTrigger_HonorsAllNativeDeathActionsGates()
        {
            // Standard active enemy OnUnitDeath fires on lethal death, not unconscious-only.
            Assert.True(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: true, isUnconsciousOnly: false));
            Assert.False(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: false, isUnconsciousOnly: true));

            // OnUnitLifeState + m_WithUnconsciousLifeState fires on unconsciousness too.
            Assert.True(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitLifeStateWithUnconscious, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: false, isUnconsciousOnly: true));

            // Suppressed / inactive fact or missing IFactContextOwner never triggers.
            Assert.False(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: false, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: true, isUnconsciousOnly: false));
            Assert.False(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: false,
                isPartyOrPet: false, onlyOnParty: false, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: true, isUnconsciousOnly: false));

            // OnlyOnParty skips enemies; CheckResource requires amount > 0; OnlyNaturalDeath skips ForceKill.
            Assert.False(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: true, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: true, isUnconsciousOnly: false));
            Assert.False(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: true, hasResourceBlueprint: true,
                resourceAmount: 0, onlyNaturalDeath: false, forceKill: false, isLethalDeath: true, isUnconsciousOnly: false));
            Assert.True(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: true, hasResourceBlueprint: true,
                resourceAmount: 1, onlyNaturalDeath: false, forceKill: false, isLethalDeath: true, isUnconsciousOnly: false));
            Assert.False(DeathTriggerRules.ShouldTrigger(
                DeathTriggerRules.TriggerKind.OnUnitDeath, factActive: true, hasFactContextOwner: true,
                isPartyOrPet: false, onlyOnParty: false, checkResource: false, hasResourceBlueprint: false,
                resourceAmount: 0, onlyNaturalDeath: true, forceKill: true, isLethalDeath: true, isUnconsciousOnly: false));
        }

        [Fact]
        public void AffectsPartyAlly_DistinguishesEnemyBombsFromPartyCastDebuffs()
        {
            // Enemy owns ZombieDeathEffectElectroBuff (source hostile to party) with TargetType.Enemy -> hits party!
            Assert.True(DeathTriggerRules.AffectsPartyAlly(DeathTriggerRules.BlastRecipientSide.EnemyOfSource, sourceIsHostileToAlly: true));
            // Party caster applied FungalInfestationBuff (CastByTarget=false, source NOT hostile to party) with TargetType.Enemy -> spares party!
            Assert.False(DeathTriggerRules.AffectsPartyAlly(DeathTriggerRules.BlastRecipientSide.EnemyOfSource, sourceIsHostileToAlly: false));
            // ZombieDispelExplosion uses TargetType.Any -> affects party regardless of hostility.
            Assert.True(DeathTriggerRules.AffectsPartyAlly(DeathTriggerRules.BlastRecipientSide.Any, sourceIsHostileToAlly: true));
            Assert.True(DeathTriggerRules.AffectsPartyAlly(DeathTriggerRules.BlastRecipientSide.Any, sourceIsHostileToAlly: false));
            // TargetType.Ally only affects allies of source.
            Assert.False(DeathTriggerRules.AffectsPartyAlly(DeathTriggerRules.BlastRecipientSide.AllyOfSource, sourceIsHostileToAlly: true));
        }

        [Fact]
        public void PayloadStatus_NeverDowngradesNonDamageOrUnknownToDamageOnly()
        {
            Assert.Equal(DeathTriggerRules.PayloadStatus.DamageOnly,
                DeathTriggerRules.CombineStatus(DeathTriggerRules.PayloadStatus.None, DeathTriggerRules.PayloadStatus.DamageOnly));
            Assert.Equal(DeathTriggerRules.PayloadStatus.DamageAndNonDamage,
                DeathTriggerRules.CombineStatus(DeathTriggerRules.PayloadStatus.DamageOnly, DeathTriggerRules.PayloadStatus.DamageAndNonDamage));
            Assert.Equal(DeathTriggerRules.PayloadStatus.DamageAndNonDamage,
                DeathTriggerRules.CombineStatus(DeathTriggerRules.PayloadStatus.DamageOnly, DeathTriggerRules.PayloadStatus.Unknown));
            Assert.Equal(DeathTriggerRules.PayloadStatus.Unknown,
                DeathTriggerRules.CombineStatus(DeathTriggerRules.PayloadStatus.None, DeathTriggerRules.PayloadStatus.Unknown));
        }

        [Fact]
        public void AllyBlastHarm_HandlesImmunityDownedSummonsAndCombinedMultiBlastDropRisk()
        {
            // Immune ally (0 expected damage) takes 0 harm.
            Assert.Equal(0f, DeathTriggerRules.AllyBlastHarm(0f, hpLeft: 80f, allyWorth: 120f, isSummon: false));
            // Downed ally risks full worth on any positive damage.
            Assert.Equal(120f, DeathTriggerRules.AllyBlastHarm(25f, hpLeft: -5f, allyWorth: 120f, isSummon: false), 3);
            // Summon incurs smaller HP weight than companion at equal HP/worth.
            float compHarm = DeathTriggerRules.AllyBlastHarm(40f, hpLeft: 80f, allyWorth: 100f, isSummon: false);
            float summonHarm = DeathTriggerRules.AllyBlastHarm(40f, hpLeft: 80f, allyWorth: 50f, isSummon: true);
            Assert.True(compHarm > summonHarm && summonHarm > 0f);
            // Two simultaneous blasts (Electro + Slashing) combined on one ally raise drop risk over either alone.
            float singleBlast = DeathTriggerRules.AllyBlastHarm(45f, hpLeft: 70f, allyWorth: 120f, isSummon: false);
            float doubleBlast = DeathTriggerRules.AllyBlastHarm(80f, hpLeft: 70f, allyWorth: 120f, isSummon: false);
            Assert.True(doubleBlast > singleBlast * 1.5f);
            // Dispel risk applies only when ally has active spell buffs.
            Assert.Equal(0f, DeathTriggerRules.DispelBlastRisk(120f, allyHasDispellableSpellBuffs: false, isSummon: false));
            Assert.True(DeathTriggerRules.DispelBlastRisk(120f, allyHasDispellableSpellBuffs: true, isSummon: false) >
                        DeathTriggerRules.DispelBlastRisk(120f, allyHasDispellableSpellBuffs: true, isSummon: true));
        }

        [Fact]
        public void IncrementalHarm_SparesNonlethalChipReducesForPendingKillAndPreservesSignedAoeSum()
        {
            // Nonlethal chip (killChance == 0) incurs zero blast penalty.
            Assert.Equal(0f, DeathTriggerRules.TerminalHarmPenalty(0f, 0f, 300f));
            Assert.Equal(28f, DeathTriggerRules.ApplyTerminalHarm(28f, 0f), 3);

            // Lethal hit against enemy with melee allies inside blast turns negative (avoids suicidal AoE/kill).
            float fullPenalty = DeathTriggerRules.TerminalHarmPenalty(0.90f, 0f, 250f);
            Assert.Equal(225f, fullPenalty, 3);
            Assert.True(DeathTriggerRules.ApplyTerminalHarm(80f, fullPenalty) < 0f);

            // Pending lethal attack from another ally reduces marginal attribution proportionally.
            float pendingPenalty = DeathTriggerRules.TerminalHarmPenalty(0.90f, alreadyCommittedKillChance: 0.80f, 250f);
            Assert.Equal(45f, pendingPenalty, 3);
            Assert.True(pendingPenalty < fullPenalty);

            // Safe ranged kill when no ally is inside radius (partyBlastHarm == 0) keeps full offensive value.
            Assert.Equal(80f, DeathTriggerRules.ApplyTerminalHarm(80f, DeathTriggerRules.TerminalHarmPenalty(1.0f, 0f, 0f)), 3);
        }

        [Fact]
        public void ProgressFallback_NeverOverridesSaferActionAndNeverStallsLastExplosiveEnemy()
        {
            var suppressed = new List<DeathTriggerRules.SuppressedCandidate>
            {
                new DeathTriggerRules.SuppressedCandidate { Index = 0, PreDeathValue = 90f, DeathHarm = 420f, Affordable = true }, // double-blast enemy
                new DeathTriggerRules.SuppressedCandidate { Index = 1, PreDeathValue = 75f, DeathHarm = 180f, Affordable = true }, // single-blast enemy
                new DeathTriggerRules.SuppressedCandidate { Index = 2, PreDeathValue = 60f, DeathHarm = 90f, Affordable = false }  // not affordable
            };

            // When ANY genuinely safer useful action exists (another target, heal, protection buff), fallback declines (-1).
            Assert.Equal(-1, DeathTriggerRules.SelectProgressFallback(hasSaferUsefulAction: true, suppressed, minMainValue: 0.5f));

            // When NO safer action exists (last explosive enemy/enemies, would otherwise Wait forever), picks the
            // affordable candidate with the LOWEST terminal harm (index 1 over double-blast index 0, skipping unaffordable 2).
            Assert.Equal(1, DeathTriggerRules.SelectProgressFallback(hasSaferUsefulAction: false, suppressed, minMainValue: 0.5f));

            // Tie on equal terminal harm breaks in favor of higher pre-death offensive value.
            var tied = new List<DeathTriggerRules.SuppressedCandidate>
            {
                new DeathTriggerRules.SuppressedCandidate { Index = 3, PreDeathValue = 40f, DeathHarm = 180f, Affordable = true },
                new DeathTriggerRules.SuppressedCandidate { Index = 4, PreDeathValue = 85f, DeathHarm = 180f, Affordable = true }
            };
            Assert.Equal(4, DeathTriggerRules.SelectProgressFallback(hasSaferUsefulAction: false, tied, minMainValue: 0.5f));
        }
    }
}
