// Pure item-reading payoff rules (Milestone 2: docs/ITEM_READING_PLAN.md). Zero game-assembly dependencies; unit-tested under net8.0.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ItemReadingRules
    {
        private const float FeetToMeters = 0.3048f;
        private const float ReachSlackMeters = 0.25f;

        /// <summary>
        /// ★ v1.0.7 review2 (v1.0.7 playtest): what <paramref name="feet"/> more reach gives once: like the last metres of the walk to an
        /// enemy still out of reach (<see cref="MovementSpeedValue"/>). A unit that cannot walk gains its attacks only on an enemy the
        /// new reach itself covers; one that cannot attack gains nothing. Wenduag, holding a grapple with her move spent, switched
        /// Lunge on for 43.2 and took its -2 AC at 26 % HP.
        /// </summary>
        public static float ReachValue(float feet, bool canAttack, bool canWalk, float distanceToEnemy, float meleeReach,
            float moveRangeMeters, float offencePerRound, float expectedRounds)
        {
            if (!canAttack) return 0f;
            if (canWalk) return MovementSpeedValue(feet, true, distanceToEnemy, meleeReach, moveRangeMeters, offencePerRound, expectedRounds);
            float gap = distanceToEnemy - Math.Max(0.5f, meleeReach);
            return feet > 0f && offencePerRound > 0f && expectedRounds > 0f && gap > ReachSlackMeters && gap <= feet * FeetToMeters
                ? offencePerRound * Math.Min(1f, expectedRounds) : 0f;
        }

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
            if (!(meleeIncomingDpr > 0f) || !(meleeIncomingPerHit > 0f) || !(expectedRetalDamage > 0f) || !(rounds > 0f))
                return 0f;
            if (float.IsNaN(meleeIncomingDpr) || float.IsNaN(meleeIncomingPerHit) || float.IsNaN(expectedRetalDamage) || float.IsNaN(rounds))
                return 0f;

            float hits = Math.Min(6f, meleeIncomingDpr / meleeIncomingPerHit);
            float horizon = Math.Min(6f, Math.Max(1f, rounds));
            return hits * expectedRetalDamage * horizon * 0.75f;
        }

        /// <summary>
        /// ★ v1.0.3 review4 (review3 log): what one attacker takes from a retaliation over the fight: its own hits on the bearer
        /// per round, never more than the hit points it has left. Thorn Body was priced at 45 to 103 on one or two shadows: their
        /// strength drain stood in the danger the hits were worked out from, so one touch a round read as three.
        /// </summary>
        public static float RetaliationOn(float hitsPerRound, float damagePerHit, float rounds, float attackerHp)
        {
            if (!(hitsPerRound > 0f) || !(damagePerHit > 0f) || !(rounds > 0f) || !(attackerHp > 0f)) return 0f;
            float total = Math.Min(6f, hitsPerRound) * damagePerHit * Math.Min(6f, Math.Max(1f, rounds)) * 0.75f;
            return float.IsNaN(total) ? 0f : Math.Min(total, attackerHp);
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

        /// <summary>
        /// Expected bonus damage from AddCumulativeDamageBonus (stacks +1 per hit within a horizon).
        /// </summary>
        public static float CumulativeHitDamageBonus(float avgHitsPerRound, float hitChance, float rounds)
        {
            if (!(avgHitsPerRound > 0f) || !(hitChance > 0f) || !(rounds > 0f))
                return 0f;
            if (float.IsNaN(avgHitsPerRound) || float.IsNaN(hitChance) || float.IsNaN(rounds))
                return 0f;

            float hits = Math.Min(6f, avgHitsPerRound);
            float hc = Math.Min(1f, Math.Max(0f, hitChance));
            float horizon = Math.Min(4f, Math.Max(1f, rounds));
            float landedHits = hits * hc * horizon;
            float avgStackPerHit = Math.Min(5f, 0.5f * landedHits);
            return landedHits * avgStackPerHit * 0.35f;
        }

        /// <summary>
        /// Expected sneak-attack bonus damage from temporary SneakAttack dice when flanking/flat-footed applies.
        /// </summary>
        public static float SneakDiceDamage(float sneakDice, float hitChance, float avgHitsPerRound, float flankShare, float rounds)
        {
            if (!(sneakDice > 0f) || !(hitChance > 0f) || !(avgHitsPerRound > 0f) || !(flankShare > 0f) || !(rounds > 0f))
                return 0f;
            if (float.IsNaN(sneakDice) || float.IsNaN(hitChance) || float.IsNaN(avgHitsPerRound) || float.IsNaN(flankShare) || float.IsNaN(rounds))
                return 0f;

            float diceDamage = Math.Min(10f, sneakDice) * 3.5f;
            float hc = Math.Min(1f, Math.Max(0f, hitChance));
            float hits = Math.Min(6f, avgHitsPerRound);
            float share = Math.Min(1f, Math.Max(0f, flankShare));
            float horizon = Math.Min(4f, Math.Max(1f, rounds));
            return diceDamage * hc * hits * share * horizon * 0.35f;
        }

        /// <summary>
        /// Expected attack-recovery DPR value from miss-triggered stacking attack bonuses (e.g. Third Eye).
        /// </summary>
        public static float MissEscalationAttackBonus(float bonusPerMiss, float hitChance, float baseDpr, float rounds)
        {
            if (!(bonusPerMiss > 0f) || !(baseDpr > 0f) || !(rounds > 0f) || hitChance >= 0.99f)
                return 0f;
            if (float.IsNaN(bonusPerMiss) || float.IsNaN(hitChance) || float.IsNaN(baseDpr) || float.IsNaN(rounds))
                return 0f;

            float hc = Math.Min(0.99f, Math.Max(0.05f, hitChance));
            float missRate = 1f - hc;
            float avgGain = Math.Min(6f, bonusPerMiss) * missRate;
            float horizon = Math.Min(3f, Math.Max(1f, rounds));
            return avgGain * 0.05f * baseDpr * horizon;
        }

        /// <summary>
        /// Defensive HP-reserve value of immunity to attacks of opportunity while repositioning or casting.
        /// </summary>
        public static float AoOImmunityValue(float expectedMovementAttacksAvoided, float threatIncomingPerHit)
        {
            if (!(expectedMovementAttacksAvoided > 0f) || !(threatIncomingPerHit > 0f))
                return 0f;
            if (float.IsNaN(expectedMovementAttacksAvoided) || float.IsNaN(threatIncomingPerHit))
                return 0f;

            float avoided = Math.Min(4f, expectedMovementAttacksAvoided);
            return avoided * threatIncomingPerHit * 0.35f;
        }

        /// <summary>
        /// Expected value of a death-triggered save/heal safety buff (e.g. Breath of Life on death).
        /// </summary>
        public static float DeathSaveNetValue(float deathRisk, float healAmount, float unitWorth)
        {
            if (!(deathRisk > 0.05f) || !(unitWorth > 0f))
                return 0f;
            if (float.IsNaN(deathRisk) || float.IsNaN(healAmount) || float.IsNaN(unitWorth))
                return 0f;

            float risk = Math.Min(1f, Math.Max(0f, deathRisk));
            float heal = Math.Max(0f, healAmount);
            return risk * (0.45f * unitWorth + 0.25f * heal);
        }

        /// <summary>
        /// Uplift value of guaranteeing a natural-20 roll on DispelMagic checks.
        /// </summary>
        public static float GuaranteedDispelValue(float expectedEnemyBuffWorth, float currentDispelSuccessChance)
        {
            if (!(expectedEnemyBuffWorth > 0f) || currentDispelSuccessChance >= 1f)
                return 0f;
            if (float.IsNaN(expectedEnemyBuffWorth) || float.IsNaN(currentDispelSuccessChance))
                return 0f;

            float current = Math.Min(1f, Math.Max(0f, currentDispelSuccessChance));
            float uplift = 1f - current;
            return expectedEnemyBuffWorth * uplift * 0.5f;
        }

        /// <summary>
        /// Value uplift from applying Empower and/or Maximize metamagic to potion/scroll casts.
        /// </summary>
        public static float ConsumableMetamagicValue(bool empower, bool maximize, float expectedConsumableWorth)
        {
            if ((!empower && !maximize) || !(expectedConsumableWorth > 0f))
                return 0f;
            if (float.IsNaN(expectedConsumableWorth))
                return 0f;

            float mult = (empower ? 0.35f : 0f) + (maximize ? 0.45f : 0f);
            return Math.Min(0.8f, mult) * expectedConsumableWorth;
        }

        /// <summary>
        /// Value of a combat-spawn infusion buff granted when allied summons/undead enter play.
        /// </summary>
        public static float SummonInfusionValue(float alliedSummonShare, float avgSummonAttackBenefit, int rounds)
        {
            if (!(alliedSummonShare > 0f) || !(avgSummonAttackBenefit > 0f) || rounds <= 0)
                return 0f;
            if (float.IsNaN(alliedSummonShare) || float.IsNaN(avgSummonAttackBenefit))
                return 0f;

            float share = Math.Min(1f, Math.Max(0f, alliedSummonShare));
            int horizon = Math.Min(4, Math.Max(1, rounds));
            return share * avgSummonAttackBenefit * horizon * 0.4f;
        }

        /// <summary>
        /// Expected bonus damage from adding caster Intelligence modifier to single-target alchemist bombs.
        /// </summary>
        public static float BombIntDamageValue(float intBonus, float expectedBombHits, float hitChance)
        {
            if (!(intBonus > 0f) || !(expectedBombHits > 0f) || !(hitChance > 0f))
                return 0f;
            if (float.IsNaN(intBonus) || float.IsNaN(expectedBombHits) || float.IsNaN(hitChance))
                return 0f;

            float cappedBonus = Math.Min(15f, intBonus);
            float hits = Math.Min(4f, expectedBombHits);
            float hc = Math.Min(1f, Math.Max(0.2f, hitChance));
            return cappedBonus * hits * hc * 0.5f;
        }

        /// <summary>
        /// Expected tactical value of granting swift-action area trap placement (e.g. Cave Fangs).
        /// </summary>
        public static float TrapGrantValue(float avgEnemyCountInRange, float expectedDamagePerTrigger, float enemyWeight)
        {
            if (!(avgEnemyCountInRange > 0f) || !(expectedDamagePerTrigger > 0f) || !(enemyWeight > 0f))
                return 0f;
            if (float.IsNaN(avgEnemyCountInRange) || float.IsNaN(expectedDamagePerTrigger) || float.IsNaN(enemyWeight))
                return 0f;

            float targets = Math.Min(4f, avgEnemyCountInRange);
            return targets * expectedDamagePerTrigger * 0.4f * Math.Max(0.5f, enemyWeight);
        }
    }
}
