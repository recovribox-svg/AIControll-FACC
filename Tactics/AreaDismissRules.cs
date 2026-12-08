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
