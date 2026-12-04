namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.80 review4: Pure valuation and movement guard rules for enemy marks and minor debuffs
    /// (for example mod-added Aid Another distracts that read as unread non-harmful marks).
    /// Zero Unity/Kingmaker dependencies so unit tests exercise the exact production predicates.
    /// </summary>
    public static class EnemyMarkRules
    {
        /// <summary>Maximum per-round threat share for a costless, unread Standard/FullRound enemy mark.</summary>
        public const float CostlessStandardMarkShare = 0.06f;

        /// <summary>Multiplier applied when no other party unit is currently engaging the marked enemy.</summary>
        public const float UnengagedMarkFactor = 0.5f;

        /// <summary>Cast range ceiling considered a melee approach for ranged companions (~8 ft).</summary>
        public const float MeleeApproachRangeMeters = 2.5f;

        /// <summary>
        /// Cap the per-round share of a costless unread Standard/FullRound mark at
        /// <see cref="CostlessStandardMarkShare"/> (0.06), and halve it when no other ally is engaging.
        /// </summary>
        public static float UnreadStandardMarkShare(float share, bool costlessUnreadStandardMark, bool otherAllyEngaging)
        {
            if (!costlessUnreadStandardMark) return share;
            if (float.IsNaN(share) || share <= 0f) return 0f;
            float capped = share < CostlessStandardMarkShare ? share : CostlessStandardMarkShare;
            return otherAllyEngaging ? capped : capped * UnengagedMarkFactor;
        }

        /// <summary>
        /// Cap the scored duration of a costless unread Standard/FullRound mark at 1 round.
        /// </summary>
        public static float UnreadStandardMarkRounds(float rounds, bool costlessUnreadStandardMark)
        {
            if (!costlessUnreadStandardMark) return rounds;
            if (float.IsNaN(rounds) || rounds <= 0f) return 0f;
            return rounds < 1f ? rounds : 1f;
        }

        /// <summary>
        /// Prevent a ranged-weapon companion from walking into melee (cast range &lt;= 2.5 m) solely
        /// to apply an enemy mark or minor debuff with no damage, hard/soft control, maneuver, or dispel.
        /// </summary>
        public static bool BlockRangedMeleeMarkWalk(bool usesRangedWeapon, bool targetIsEnemy, float castRangeMeters,
                                                    bool dealsDamage, bool hasHardOrSoftControl, bool hasManeuvers,
                                                    bool dispels, bool isMarkOrMinorDebuff) =>
            usesRangedWeapon && targetIsEnemy && castRangeMeters <= MeleeApproachRangeMeters &&
            !dealsDamage && !hasHardOrSoftControl && !hasManeuvers && !dispels && isMarkOrMinorDebuff;

        /// <summary>
        /// Do not offer a teleport approach solely to place a costless enemy mark.
        /// </summary>
        public static bool AllowTeleportForMark(bool targetIsEnemy, bool isMark, bool costsNothing, bool dealsDamage,
                                                bool hasControl, bool hasManeuvers, bool hasAttackMark) =>
            !(targetIsEnemy && isMark && costsNothing && !dealsDamage && !hasControl && !hasManeuvers && !hasAttackMark);
    }
}
