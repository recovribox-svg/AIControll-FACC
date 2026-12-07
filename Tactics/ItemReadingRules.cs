// Pure item-reading payoff rules (Milestone 2: docs/ITEM_READING_PLAN.md). Zero game-assembly dependencies; unit-tested under net8.0.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ItemReadingRules
    {
        private const float FeetToMeters = 0.3048f;
        private const float ReachSlackMeters = 0.25f;

        /// <summary>
        /// Value of a positive tactical speed bonus (e.g. Expeditious Retreat, Longstrider, Animal Aspect Raptor)
        /// for one recipient. Credits only melee combatants who currently have a positive weapon routine and need extra
        /// ground movement to close to melee reach against their primary target; returns exact 0 when ranged, already
        /// within reach, or dealing no melee damage.
        /// </summary>
        public static float MovementSpeedValue(float speedGainFeet, bool isMelee, float distanceToEnemy,
            float meleeReach, float moveRangeMeters, float meleeOffencePerRound, float expectedRounds)
        {
            if (!(speedGainFeet > 0f) || !isMelee || !(meleeOffencePerRound > 0f) || !(expectedRounds > 0f))
                return 0f;
            if (float.IsNaN(distanceToEnemy) || float.IsNaN(meleeReach) || float.IsNaN(moveRangeMeters))
                return 0f;

            float reach = Math.Max(0.5f, meleeReach);
            float gapMeters = distanceToEnemy - reach;
            if (gapMeters <= ReachSlackMeters)
                return 0f;

            float extraMeters = speedGainFeet * FeetToMeters;
            if (!(extraMeters > 0f))
                return 0f;

            float currentReachable = Math.Max(0f, moveRangeMeters);
            // Extra speed matters when it lets the fighter cross a gap that exceeds current single-move reach,
            // or meaningfully shortens a multi-turn approach toward a distant enemy.
            float shortfall = Math.Max(0f, gapMeters - currentReachable);
            if (gapMeters <= currentReachable && gapMeters < 4f)
                return 0f;

            float closureShare = shortfall > 0f
                ? Math.Min(0.45f, extraMeters / Math.Max(3f, gapMeters))
                : Math.Min(0.20f, extraMeters / Math.Max(6f, gapMeters) * 0.5f);
            float horizonScale = Math.Min(1.5f, expectedRounds * 0.5f);
            return meleeOffencePerRound * closureShare * horizonScale;
        }

        /// <summary>
        /// Incremental DPR added by stacking flat critical threat edge (<c>WeaponCriticalEdgeIncreaseStackable</c>)
        /// and/or critical multiplier (<c>AttackTypeCriticalMultiplierIncrease</c>) under the native
        /// <c>RuleCalculateWeaponStats</c> formula (<c>(21 - edge) * (doubleEdge ? 2 : 1) + flatEdge</c>).
        /// </summary>
        public static float CritUpgradeValue(float dpr, float hitChance, float baseThreat, bool doubleEdge,
            float baseMult, int addFlatEdge, int addMult, bool canCrit)
        {
            if (!canCrit || !(dpr > 0f) || (addFlatEdge <= 0 && addMult <= 0))
                return 0f;
            if (float.IsNaN(dpr) || float.IsNaN(hitChance) || float.IsNaN(baseThreat) || float.IsNaN(baseMult))
                return 0f;

            float h = Math.Min(0.95f, Math.Max(0.05f, hitChance));
            float beforeThreat = Math.Min(0.95f, Math.Max(0f, baseThreat) * (doubleEdge ? 2f : 1f));
            float afterThreat = Math.Min(0.95f, beforeThreat + Math.Max(0, addFlatEdge) / 20f);
            float beforeMult = Math.Max(1f, baseMult);
            float afterMult = Math.Max(1f, beforeMult + Math.Max(0, addMult));

            float beforeCrit = 1f + Math.Min(beforeThreat, h) * (beforeMult - 1f);
            float afterCrit = 1f + Math.Min(afterThreat, h) * (afterMult - 1f);
            float gain = dpr * Math.Max(0f, afterCrit / Math.Max(1f, beforeCrit) - 1f);
            return gain > 0f ? gain : 0f;
        }

        /// <summary>
        /// Value of an on-melee-hit retaliation buff (e.g. Shield of Dawn, Vampiric Shadow Shield, Sacred/Profane Nimbus),
        /// scaled by expected melee incoming hits over useful rounds; returns 0 when no melee pressure exists.
        /// </summary>
        public static float RetaliationValue(float meleeIncomingDpr, float meleeIncomingPerHit, float expectedRetalDamage, float rounds)
        {
            if (!(meleeIncomingDpr > 0f) || !(expectedRetalDamage > 0f) || !(rounds > 0f))
                return 0f;
            if (float.IsNaN(meleeIncomingDpr) || float.IsNaN(meleeIncomingPerHit) || float.IsNaN(expectedRetalDamage) || float.IsNaN(rounds))
                return 0f;

            float hits = meleeIncomingPerHit > 0f
                ? Math.Min(6f, Math.Max(0.5f, meleeIncomingDpr / meleeIncomingPerHit))
                : 1f;
            float horizon = Math.Min(6f, Math.Max(1f, rounds));
            return hits * expectedRetalDamage * horizon * 0.75f;
        }

        /// <summary>
        /// One-attack defensive mitigation from an attacker hit penalty before the roll (e.g. Strand of the Tangled Knot -10 on 1 attack).
        /// </summary>
        public static float NextAttackDefenseValue(float incomingPerHit, float enemyHitChance, int attackPenalty, float hp, float worth)
        {
            if (!(incomingPerHit > 0f) || attackPenalty <= 0)
                return 0f;
            if (float.IsNaN(incomingPerHit) || float.IsNaN(enemyHitChance) || float.IsNaN(hp) || float.IsNaN(worth))
                return 0f;

            float h = Math.Min(0.95f, Math.Max(0.05f, enemyHitChance));
            float dropProb = Math.Min(0.05f * attackPenalty, Math.Max(0f, h - 0.05f));
            if (!(dropProb > 0f))
                return 0f;

            float prevented = incomingPerHit * (dropProb / h);
            float hpValue = 0.3f * prevented;
            float dropBonus = (hp > 0f && prevented >= hp * 0.35f)
                ? Math.Max(0f, worth) * Math.Min(0.35f, prevented / Math.Max(1f, hp) * 0.5f)
                : 0f;
            return hpValue + dropBonus;
        }

        /// <summary>
        /// Defensive value of critical hit immunity (permanent or single-attack like Strand of the Tangled Knot),
        /// pricing the eliminated critical multiplier surge against weapon incoming damage.
        /// </summary>
        public static float CritImmunityValue(float attackIncomingDpr, float enemyCritShare, float rounds, bool oneAttack, float avgHitsPerRound)
        {
            if (!(attackIncomingDpr > 0f) || !(enemyCritShare > 0f) || !(rounds > 0f))
                return 0f;
            if (float.IsNaN(attackIncomingDpr) || float.IsNaN(enemyCritShare) || float.IsNaN(rounds) || float.IsNaN(avgHitsPerRound))
                return 0f;

            float critFraction = Math.Min(0.25f, Math.Max(0f, enemyCritShare));
            float preventedPerRound = attackIncomingDpr * critFraction;
            float effectiveRounds = oneAttack
                ? Math.Min(1f, 1f / Math.Max(1f, avgHitsPerRound))
                : Math.Min(6f, rounds);
            return 0.3f * preventedPerRound * effectiveRounds;
        }

        /// <summary>
        /// Defensive HP-reserve value of AddNimbusDamageDivisor (halving non-save Evil or Good descriptor spell damage).
        /// </summary>
        public static float NimbusDamageValue(float spellIncomingPerRound, float alignedEnemyShare, float rounds)
        {
            if (!(spellIncomingPerRound > 0f) || !(alignedEnemyShare > 0f) || !(rounds > 0f))
                return 0f;
            if (float.IsNaN(spellIncomingPerRound) || float.IsNaN(alignedEnemyShare) || float.IsNaN(rounds))
                return 0f;

            float share = Math.Min(1f, Math.Max(0f, alignedEnemyShare));
            float horizon = Math.Min(6f, Math.Max(1f, rounds));
            return 0.3f * spellIncomingPerRound * share * 0.5f * horizon;
        }

        /// <summary>
        /// Expected kill-equivalent worth from a fact-gated on-hit kill effect (e.g. Disrupting Weapon vs Undead).
        /// </summary>
        public static float OnHitKillValue(float procChance, float targetShare, float failChance, float targetWorth)
        {
            if (!(procChance > 0f) || !(targetShare > 0f) || !(failChance > 0f) || !(targetWorth > 0f))
                return 0f;
            if (float.IsNaN(procChance) || float.IsNaN(targetShare) || float.IsNaN(failChance) || float.IsNaN(targetWorth))
                return 0f;

            return Math.Min(1f, procChance) * Math.Min(1f, targetShare) * Math.Min(1f, failChance) * targetWorth;
        }
    }
}
