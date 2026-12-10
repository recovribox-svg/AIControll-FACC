// ★ v0.8.0: Pure, allocation-free rules for proactive Dismiss Area Effect / Dismiss Infusion in combat and post-combat cleanup.
namespace CompanionAI_Pathfinder.Tactics
{
    public static class AreaDismissRules
    {
        public const int MaxOocRetriesPerArea = 3;
        public const float OocCasterCooldownSeconds = 1.0f;
        public const float BlockedLaneWeightFactor = 0.65f;
        public const float MaxBlockedLaneBonusAboveFloor = 6.0f;
        public const float LaneBlockMaxMoveMeters = 1.5f;
        /// <summary>★ v0.8.0 review2: an ally that settled for less than this share of its best approach through the area
        /// was held back by it.</summary>
        public const float LaneBlockSettleShare = 0.5f;

        /// <summary>
        /// ★ v0.8.0 review2: an ally's lane through an area counts as blocked only when its own decision was defeated by it:
        /// it waited, only moved, walked through the area anyway (taking its harm), or settled for less than
        /// <see cref="LaneBlockSettleShare"/> of its best approach through it. Before, every approach the planner priced
        /// across the area noted a block, chosen or not, and in-combat dismissals read 5-8 blocked allies (review1 log).
        /// </summary>
        public static bool IsLaneBlockConfirmed(bool waited, bool onlyMoved, bool walkedThroughSameArea, float chosenValue,
                                                float approachValue)
        {
            if (float.IsNaN(approachValue) || !(approachValue > 0f)) return false;
            if (waited || onlyMoved || walkedThroughSameArea) return true;
            if (float.IsNaN(chosenValue)) return false;
            return chosenValue < approachValue * LaneBlockSettleShare;
        }

        /// <summary>★ v0.8.0 review2: a blocked ally weighs its worth per round times how much the area works against it
        /// (AoeDangerAnalyzer.AreaDangerOn, 0..1): a low-save ally who must cross weighs more than one who shrugs it off.</summary>
        public static float BlockedAllyWeight(float perRound, float danger)
        {
            if (float.IsNaN(perRound) || float.IsInfinity(perRound) || !(perRound > 0f)) return 0f;
            if (float.IsNaN(danger) || !(danger > 0f)) return 0f;
            return perRound * (danger < 1f ? danger : 1f);
        }

        /// <summary>
        /// Combat value of dismissing an owned area effect:
        /// - When conscious non-disabled harmed enemies remain inside (enemiesInside &gt; 0), only net positive relief counts
        ///   (allies suffering inside outweigh enemy harm; never adds a blocked-lane bonus).
        /// - When zero harmed enemies remain inside (enemiesInside &lt;= 0) and at least one friendly melee unit has an active
        ///   lane refusal through that area, adds a bounded lane-unblock bonus at least minMainValue + buffMargin (so a
        ///   standard-action dismissal clears BuffBeatsImmediate restraint and MinMainValue).
        /// </summary>
        public static float CombatDismissWorth(
            float netAreaWorth,
            int enemiesInside,
            int blockedMeleeAllies,
            float blockedAllyWeight,
            float minMainValue,
            float buffMargin)
        {
            if (float.IsNaN(netAreaWorth) || float.IsInfinity(netAreaWorth)) return 0f;
            if (enemiesInside > 0)
                return netAreaWorth > 0f ? netAreaWorth : 0f;

            float laneBonus = 0f;
            if (blockedMeleeAllies > 0)
            {
                float safeMinMain = minMainValue > 0f && !float.IsNaN(minMainValue) && !float.IsInfinity(minMainValue) ? minMainValue : 0f;
                float safeMargin = buffMargin > 0f && !float.IsNaN(buffMargin) && !float.IsInfinity(buffMargin) ? buffMargin : 0f;
                float floor = safeMinMain + safeMargin;
                float safeWeight = blockedAllyWeight > 0f && !float.IsNaN(blockedAllyWeight) && !float.IsInfinity(blockedAllyWeight)
                    ? blockedAllyWeight : 0f;
                float scaled = safeWeight * BlockedLaneWeightFactor;
                float cap = floor + MaxBlockedLaneBonusAboveFloor;
                laneBonus = scaled > floor ? (scaled < cap ? scaled : cap) : floor;
            }

            float total = netAreaWorth + laneBonus;
            return total > 0f ? total : 0f;
        }

        /// <summary>
        /// Out-of-combat automatic dismissal gate for a caster's lingering harmful/difficult party area.
        /// Fails closed whenever the opt-in toggle is off, combat is active, the caster cannot act, the area is no longer
        /// live/harmful/owned, the dismiss ability is unavailable or blocklisted, or per-area retry budget is exhausted.
        /// </summary>
        public static bool ShouldAutoDismissOutOfCombat(
            bool toggleEnabled,
            bool modEnabled,
            bool anyUnitInCombat,
            bool casterCanAct,
            bool areaIsLive,
            bool areaOwnedByCaster,
            bool areaHarmfulOrDifficult,
            bool abilityAvailable,
            bool abilityBlockedByUser,
            int failedAttemptsForArea)
        {
            return toggleEnabled &&
                   modEnabled &&
                   !anyUnitInCombat &&
                   casterCanAct &&
                   areaIsLive &&
                   areaOwnedByCaster &&
                   areaHarmfulOrDifficult &&
                   abilityAvailable &&
                   !abilityBlockedByUser &&
                   failedAttemptsForArea >= 0 &&
                   failedAttemptsForArea < MaxOocRetriesPerArea;
        }

        /// <summary>True while an out-of-combat dismissal caster must wait before issuing another attempt.</summary>
        public static bool ShouldThrottleOocAttempt(
            float nowSeconds,
            float lastAttemptSeconds,
            float cooldownSeconds = OocCasterCooldownSeconds)
        {
            if (float.IsNaN(nowSeconds) || float.IsNaN(lastAttemptSeconds) || float.IsNaN(cooldownSeconds) || cooldownSeconds <= 0f)
                return false;
            if (float.IsNegativeInfinity(lastAttemptSeconds))
                return false;
            return (nowSeconds - lastAttemptSeconds) < cooldownSeconds;
        }

        /// <summary>True while a unit's recorded approach refusal through an area remains fresh in TB or RT combat.</summary>
        public static bool IsLaneBlockActive(
            bool isRealTime,
            double nowSeconds,
            double blockUntilSeconds,
            int currentRound,
            int blockRound,
            float movedDistanceMeters)
        {
            if (float.IsNaN(movedDistanceMeters) || movedDistanceMeters < 0f || movedDistanceMeters > LaneBlockMaxMoveMeters)
                return false;
            if (isRealTime)
                return !double.IsNaN(nowSeconds) && !double.IsNaN(blockUntilSeconds) && nowSeconds <= blockUntilSeconds;
            return currentRound >= blockRound && (currentRound - blockRound) <= 1;
        }
    }
}
