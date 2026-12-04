using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.80 review4: Pure decision rules keeping AI-driven companions and AI-driven summons from
    /// killing or harming dominated party allies via native combat mechanics or `-AC`/unread marks.
    /// Zero Unity/Kingmaker dependencies so unit tests exercise the exact production predicates.
    /// </summary>
    public static class TurnedAllyRules
    {
        /// <summary>
        /// When a unit's full-attack target dies mid-sequence, native <c>UnitAttack.UpdateTarget()</c>
        /// picks the closest enemy in 5 ft — including a dominated companion. For AI-driven units
        /// (companions or driven summons) executing non-player orders, block retargeting onto a
        /// turned ally so the patch substitutes a real enemy or stops the remaining swings.
        /// </summary>
        public static bool BlockFollowUpRetarget(bool aiDriven, bool isPlayerCommand, bool targetChanged, bool newTargetIsTurnedAlly) =>
            aiDriven && !isPlayerCommand && targetChanged && newTargetIsTurnedAlly;

        /// <summary>
        /// Skip Attacks of Opportunity triggered against a dominated companion when the attacker is
        /// currently driven by AI Control (party companion or AI-driven summon).
        /// </summary>
        public static bool SkipOpportunityAttack(bool aiDriven, bool targetIsTurnedAlly) =>
            aiDriven && targetIsTurnedAlly;

        /// <summary>
        /// ★ v0.6.0 review3: Vanilla <c>UnitCombatState.AttackOfOpportunity</c> and <c>UnitEngagementExtension.IsEngage</c>
        /// never check <c>IsEnemy</c>, and <c>ChangeFaction.OnTurnOff</c> never clears <c>m_EngagedUnits</c>/<c>m_EngagedBy</c>.
        /// Skip any AoO against a non-enemy so stale post-domination engagements never hit friendly allies.
        /// </summary>
        public static bool SkipNonEnemyOpportunityAttack(bool attackerIsEnemyOfTarget) => !attackerIsEnemyOfTarget;

        /// <summary>
        /// Filter enemy-targeted buffs, debuffs, and marks aimed at a dominated companion:
        /// - Keep abilities with crowd control (<paramref name="hasControl"/>) so the turned ally is stopped.
        /// - When buff stat/save penalties were read (<paramref name="readParts"/>), skip debuffs that
        ///   only lower AC or carry no attack/damage/save penalty; keeping attack/damage/save debuffs
        ///   reduces the dominated ally's threat.
        /// - When parts cannot be read, skip unread marks and own-attack marks while keeping unread
        ///   harmful debuffs (e.g. Demoralize).
        /// </summary>
        public static bool SkipEnemyBuffOnTurnedAlly(bool targetIsTurnedAlly, bool hasControl, bool isMark, bool readParts,
                                                      float attackPenalty, float damagePenalty, float armorPenalty, float savesPenalty)
        {
            if (!targetIsTurnedAlly || hasControl) return false;
            if (readParts) return !(attackPenalty > 0f || damagePenalty > 0f || savesPenalty > 0f);
            return isMark;
        }

        /// <summary>
        /// ★ v0.6.0 review1: Release a grapple immediately when holding a friendly party member (e.g. an ally
        /// whose Domination just expired, since native <c>ShifterGrabInitiatorBuff.HandleNewRound</c> keeps
        /// pinning and queueing <c>UnitGrappleInitiatorAttack</c> without checking <c>IsEnemy</c>), or when a
        /// damaging hold (<c>ShifterGrabInitiatorBuff</c>) attacks a dominated companion every round.
        /// </summary>
        public static float NonEnemyGrappleReleaseValue(bool victimIsEnemy, bool victimIsTurnedAlly, bool holdDealsFreeDamage,
                                                        float holderWorth, float victimWorth, float freeDamage, out string reason)
        {
            float holder = SafeNonNegative(holderWorth);
            float victim = SafeNonNegative(victimWorth);
            float free = SafeNonNegative(freeDamage);
            if (!victimIsEnemy)
            {
                reason = "release friendly ally";
                return Math.Max(10f, holder + victim + free * 2f);
            }
            if (victimIsTurnedAlly && holdDealsFreeDamage)
            {
                reason = "release damaging hold on turned ally";
                return Math.Max(10f, holder + free * 2f);
            }
            reason = null;
            return 0f;
        }

        /// <summary>
        /// ★ v0.6.0 review1: Friendly-fire damage cost when a multi-target melee action (Cleave, Blade Whirlwind)
        /// spills onto a dominated ally, matching <c>ScoreAbility</c>'s <c>coverage3</c> <c>turnedCost</c> rule:
        /// twice expected damage capped at HP left plus the ally's full worth if expected damage can finish it.
        /// </summary>
        public static float TurnedAllyDamageCost(float expectedDamage, float hpLeft, float allyWorth)
        {
            if (!(expectedDamage > 0f) || float.IsNaN(expectedDamage) || float.IsInfinity(expectedDamage)) return 0f;
            float hp = SafeNonNegative(hpLeft);
            float worth = SafeNonNegative(allyWorth);
            return Math.Min(expectedDamage, hp) * 2f + (expectedDamage >= hp ? worth : 0f);
        }

        /// <summary>
        /// ★ v0.6.0 review5: Never cast an ability that inflicts a permanent debilitating affliction
        /// (e.g. permanent Petrified, Baleful Polymorph, Insanity, Blindness, Paralyzed) onto a non-summon
        /// companion, whether dominated or caught in an area.
        /// </summary>
        public static bool VetoPermanentAfflictionOnCompanion(bool isNonSummonCompanion, bool appliesPermanentAffliction) =>
            isNonSummonCompanion && appliesPermanentAffliction;

        /// <summary>
        /// ★ v0.6.0 review5: Stat-damage / ability-drain buffs (e.g. poison/disease stat drain) on a
        /// dominated ally are friendly-fire harm, never positive offense.
        /// </summary>
        public static float TurnedAllyStatDamageCost(float expectedStatDamageHpEquivalent, float hpLeft, float allyWorth) =>
            TurnedAllyDamageCost(expectedStatDamageHpEquivalent, hpLeft, allyWorth);

        private static float SafeNonNegative(float x) =>
            x > 0f && !float.IsNaN(x) && !float.IsInfinity(x) ? x : 0f;
    }
}
