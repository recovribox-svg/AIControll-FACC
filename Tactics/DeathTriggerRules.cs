// ★ v0.5.0 roadmap Batch 7B: pure rules for enemy death-trigger safety (docs/DEATH_TRIGGER_SAFETY_PROPOSAL.md).
// Models exact native DeathActions gates, source-caster recipient side filtering, combined per-ally blast harm,
// marginal kill attribution, signed incremental terminal harm, and the unavoidable-harm encounter-progress
// guarantee (preventing Wait deadlocks without adding any unapproved movement policy).
// Linked into CompanionAI.Tests so every policy case is unit-tested without game assemblies.
using System;
using System.Collections.Generic;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class DeathTriggerRules
    {
        /// <summary>Native Kingmaker.UnitLogic.Mechanics.Components.DeathActions.DeathTrigger + m_WithUnconsciousLifeState.</summary>
        public enum TriggerKind
        {
            None = 0,
            OnUnitDeath = 1,
            OnUnitLifeStateDeathOnly = 2,
            OnUnitLifeStateWithUnconscious = 3
        }

        /// <summary>Explicit classification of a death trigger's payload; known zero is never conflated with unknown.</summary>
        public enum PayloadStatus
        {
            None = 0,
            DamageOnly = 1,
            DamageAndNonDamage = 2,
            Unknown = 3
        }

        /// <summary>Native AbilityTargetsAround TargetType relative to the death spell's resolved source caster.</summary>
        public enum BlastRecipientSide
        {
            EnemyOfSource = 0,
            AllyOfSource = 1,
            Any = 2
        }

        /// <summary>
        /// Exact native DeathActions.HandleUnitDeath / HandleUnitLifeStateChanged / HandleEvent gating.
        /// Mirrors assembly IL: owner match, fact active &amp; IFactContextOwner, OnlyOnParty, CheckResource &amp; amount &gt; 0,
        /// OnlyNaturalDeath &amp; !ForceKill, and trigger kind (death vs unconscious life-state).
        /// </summary>
        public static bool ShouldTrigger(
            TriggerKind kind,
            bool factActive,
            bool hasFactContextOwner,
            bool isPartyOrPet,
            bool onlyOnParty,
            bool checkResource,
            bool hasResourceBlueprint,
            int resourceAmount,
            bool onlyNaturalDeath,
            bool forceKill,
            bool isLethalDeath,
            bool isUnconsciousOnly)
        {
            if (kind == TriggerKind.None || !factActive || !hasFactContextOwner) return false;
            if (onlyOnParty && !isPartyOrPet) return false;
            if (checkResource && (!hasResourceBlueprint || resourceAmount <= 0)) return false;
            if (onlyNaturalDeath && forceKill) return false;

            switch (kind)
            {
                case TriggerKind.OnUnitDeath:
                case TriggerKind.OnUnitLifeStateDeathOnly:
                    return isLethalDeath;
                case TriggerKind.OnUnitLifeStateWithUnconscious:
                    return isLethalDeath || isUnconsciousOnly;
                default:
                    return false;
            }
        }

        /// <summary>
        /// True when a death-triggered AoE cast by <c>sourceCaster</c> hits a party ally whose hostility to
        /// <c>sourceCaster</c> is <paramref name="sourceIsHostileToAlly"/>.
        /// Example: a party-cast debuff with CastByTarget=false has sourceIsHostileToAlly=false, so TargetType.Enemy
        /// spares the party; an enemy's own buff or CastByTarget=true has sourceIsHostileToAlly=true, so Enemy hits the party.
        /// </summary>
        public static bool AffectsPartyAlly(BlastRecipientSide side, bool sourceIsHostileToAlly)
        {
            switch (side)
            {
                case BlastRecipientSide.Any: return true;
                case BlastRecipientSide.EnemyOfSource: return sourceIsHostileToAlly;
                case BlastRecipientSide.AllyOfSource: return !sourceIsHostileToAlly;
                default: return false;
            }
        }

        /// <summary>
        /// Combines two payload statuses without ever downgrading Unknown or DamageAndNonDamage to DamageOnly or None.
        /// </summary>
        public static PayloadStatus CombineStatus(PayloadStatus a, PayloadStatus b)
        {
            if (a == PayloadStatus.None) return b;
            if (b == PayloadStatus.None) return a;
            if (a == PayloadStatus.DamageAndNonDamage || b == PayloadStatus.DamageAndNonDamage)
                return PayloadStatus.DamageAndNonDamage;
            if ((a == PayloadStatus.DamageOnly && b == PayloadStatus.Unknown) ||
                (a == PayloadStatus.Unknown && b == PayloadStatus.DamageOnly))
                return PayloadStatus.DamageAndNonDamage;
            if (a == PayloadStatus.Unknown || b == PayloadStatus.Unknown)
                return PayloadStatus.Unknown;
            return PayloadStatus.DamageOnly;
        }

        /// <summary>
        /// Expected harm to one party ally from the combined expected damage of all active death blasts on a dying enemy.
        /// Uses the shared friendly-fire scale (2x HP for companions, 1x for summons) plus drop risk (RoundDropChance * allyWorth).
        /// A damage-immune ally (expectedDamage &lt;= 0) incurs 0 damage harm; a downed ally (hpLeft &lt;= 0) risks its full worth.
        /// </summary>
        public static float AllyBlastHarm(float expectedDamage, float hpLeft, float allyWorth, bool isSummon)
        {
            if (!(expectedDamage > 0f) || float.IsNaN(expectedDamage) || float.IsInfinity(expectedDamage))
                return 0f;
            float worth = allyWorth > 0f && !float.IsNaN(allyWorth) && !float.IsInfinity(allyWorth) ? allyWorth : 0f;
            if (hpLeft <= 0f || float.IsNaN(hpLeft))
                return worth;

            float hpWeight = isSummon ? 1f : 2f;
            float hpCost = Math.Min(expectedDamage, hpLeft) * hpWeight;
            float drop = RiskMath.RoundDropChance(hpLeft, expectedDamage);
            return hpCost + drop * worth;
        }

        /// <summary>
        /// Bounded conservative risk for an unmodelled non-damage dispel component (e.g., ZombieDispelExplosion
        /// ContextActionDispelMagic) hitting a conscious ally that carries active dispellable spell buffs.
        /// Always paired with PayloadStatus.DamageAndNonDamage so the quote is never mistaken for complete.
        /// </summary>
        public static float DispelBlastRisk(float allyWorth, bool allyHasDispellableSpellBuffs, bool isSummon)
        {
            if (!allyHasDispellableSpellBuffs || !(allyWorth > 0f) || float.IsNaN(allyWorth) || float.IsInfinity(allyWorth))
                return 0f;
            float factor = isSummon ? 0.10f : 0.20f;
            return allyWorth * factor;
        }

        /// <summary>
        /// Marginal probability that this action causes the detonation given <paramref name="alreadyCommittedKillChance"/>
        /// from other allies' already-issued attacks/spells in flight against the same enemy.
        /// Nonlethal actions (actionKillChance == 0) always yield 0.
        /// </summary>
        public static float IncrementalKillRisk(float actionKillChance, float alreadyCommittedKillChance)
        {
            if (!(actionKillChance > 0f) || float.IsNaN(actionKillChance)) return 0f;
            float k = actionKillChance >= 1f ? 1f : actionKillChance;
            float committed = alreadyCommittedKillChance > 0f && !float.IsNaN(alreadyCommittedKillChance)
                ? (alreadyCommittedKillChance >= 1f ? 1f : alreadyCommittedKillChance)
                : 0f;
            return k * (1f - committed);
        }

        /// <summary>
        /// Incremental terminal-harm cost of an action with <paramref name="actionKillChance"/> against an enemy whose
        /// death blast deals <paramref name="partyBlastHarm"/> expected harm.
        /// </summary>
        public static float TerminalHarmPenalty(float actionKillChance, float alreadyCommittedKillChance, float partyBlastHarm)
        {
            if (!(partyBlastHarm > 0f) || float.IsNaN(partyBlastHarm) || float.IsInfinity(partyBlastHarm))
                return 0f;
            return IncrementalKillRisk(actionKillChance, alreadyCommittedKillChance) * partyBlastHarm;
        }

        /// <summary>
        /// Signed offensive damage value after subtracting incremental terminal harm. Kept signed so multi-target AoEs
        /// combine normal enemies and explosive enemies honestly instead of clamping negative explosions to zero.
        /// </summary>
        public static float ApplyTerminalHarm(float rawDamageValue, float terminalHarmPenalty)
        {
            if (float.IsNaN(rawDamageValue)) return 0f;
            if (!(terminalHarmPenalty > 0f) || float.IsNaN(terminalHarmPenalty)) return rawDamageValue;
            return rawDamageValue - terminalHarmPenalty;
        }

        /// <summary>Candidate summary for pure unit testing of the unavoidable-harm progress guarantee.</summary>
        public struct SuppressedCandidate
        {
            public int Index;
            public float PreDeathValue;
            public float DeathHarm;
            public bool Affordable;
        }

        /// <summary>
        /// Encounter-progress guarantee (docs/DEATH_TRIGGER_SAFETY_PROPOSAL.md §3):
        /// Returns -1 whenever a genuinely safer useful action already exists (<paramref name="hasSaferUsefulAction"/>),
        /// so other targets, heals, protections, buffs, control, or safe ranged shots always win.
        /// When NO safer useful action exists (would otherwise deadlock in Wait), selects the affordable suppressed
        /// candidate with the LOWEST terminal harm (tie-broken by highest pre-death offensive value) among those whose
        /// pre-death value cleared <paramref name="minMainValue"/>.
        /// </summary>
        public static int SelectProgressFallback(
            bool hasSaferUsefulAction,
            IReadOnlyList<SuppressedCandidate> suppressed,
            float minMainValue)
        {
            if (hasSaferUsefulAction || suppressed == null || suppressed.Count == 0)
                return -1;

            int bestIdx = -1;
            float bestHarm = float.PositiveInfinity;
            float bestPre = float.NegativeInfinity;
            for (int i = 0; i < suppressed.Count; i++)
            {
                var c = suppressed[i];
                if (!c.Affordable || !(c.DeathHarm > 0f) || c.PreDeathValue < minMainValue)
                    continue;
                bool better = bestIdx < 0 ||
                              c.DeathHarm < bestHarm - 0.05f ||
                              (Math.Abs(c.DeathHarm - bestHarm) <= 0.05f && c.PreDeathValue > bestPre);
                if (better)
                {
                    bestIdx = c.Index;
                    bestHarm = c.DeathHarm;
                    bestPre = c.PreDeathValue;
                }
            }
            return bestIdx;
        }
    }
}
