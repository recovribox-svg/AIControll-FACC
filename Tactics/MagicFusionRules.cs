namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.7.0: pure, zero-allocation admission rules for the per-character "Magic Fusion only (offensive spells)"
    /// setting (linked into CompanionAI.Tests and verified offline by ProfileAudit).
    /// </summary>
    public static class MagicFusionRules
    {
        /// <summary>
        /// True when the option is an unfused, non-held-charge spellbook spell (including cantrips) while
        /// Magic Fusion only is enabled. Scrolls, potions, wands, class abilities, held touch charges, and Magic
        /// Fusion casts are never restricted.
        /// </summary>
        public static bool IsRestrictedSpellbookCast(bool magicFusionOnly, bool hasSpellbook, bool fromItem, bool isFusion, bool isHeldTouch) =>
            magicFusionOnly && hasSpellbook && !fromItem && !isFusion && !isHeldTouch;

        /// <summary>
        /// Stage-1 pre-scoring gate: skips purely offensive unfused spellbook spells before target loops and
        /// geometric probes run. Spells with any supportive, healing, buff, cleanse, summon, dispel, or utility
        /// potential remain eligible for target-level scoring.
        /// </summary>
        public static bool WithholdBeforeEvaluation(
            bool magicFusionOnly,
            bool hasSpellbook,
            bool fromItem,
            bool isFusion,
            bool isHeldTouch,
            bool hasOffensiveEffect,
            bool hasHelpfulPotential) =>
            IsRestrictedSpellbookCast(magicFusionOnly, hasSpellbook, fromItem, isFusion, isHeldTouch) &&
            hasOffensiveEffect &&
            !hasHelpfulPotential;

        /// <summary>
        /// Stage-2 per-target / post-scoring gate (and issue-time backup): withholds any unfused spellbook option
        /// whose realized value comes from offense on enemies or enemy-targeted offensive dispels, while sparing
        /// ally healing/buffing/cleansing, area-hazard dismissal, and freeing dominated allies.
        /// </summary>
        public static bool WithholdCandidate(
            bool magicFusionOnly,
            bool hasSpellbook,
            bool fromItem,
            bool isFusion,
            bool isHeldTouch,
            bool isOffensiveReason,
            bool targetsHostileEnemy,
            bool dispelsOrRemoves,
            bool freesTurnedAlly,
            bool healsOrBuffsAlly)
        {
            if (!IsRestrictedSpellbookCast(magicFusionOnly, hasSpellbook, fromItem, isFusion, isHeldTouch))
                return false;
            if (isOffensiveReason)
                return true;
            if (targetsHostileEnemy && dispelsOrRemoves && !freesTurnedAlly && !healsOrBuffsAlly)
                return true;
            return false;
        }

        /// <summary>
        /// Allocation-free scan of ScoreAbility reason string <paramref name="why"/> for offensive effect tokens
        /// (<c>dmg</c>, <c>cc</c>, <c>debuff</c>, <c>mark</c>, <c>maneuver</c>) or an enemy-only <c>aura</c>.
        /// </summary>
        public static bool HasOffensiveReason(string why)
        {
            if (string.IsNullOrEmpty(why)) return false;
            int i = 0;
            int n = why.Length;
            while (i < n)
            {
                int plus = why.IndexOf('+', i);
                int len = (plus < 0 ? n : plus) - i;
                if (len > 0)
                {
                    if (MatchesToken(why, i, len, "dmg") ||
                        MatchesToken(why, i, len, "cc") ||
                        MatchesToken(why, i, len, "debuff") ||
                        MatchesToken(why, i, len, "mark") ||
                        MatchesToken(why, i, len, "maneuver"))
                        return true;

                    if (StartsWith(why, i, len, "aura ") &&
                        EndsWith(why, i, len, " enemies") &&
                        !Contains(why, i, len, "allies"))
                        return true;
                }
                if (plus < 0) break;
                i = plus + 1;
            }
            return false;
        }

        /// <summary>
        /// Allocation-free scan of ScoreAbility reason string <paramref name="why"/> for supportive/ally-relief
        /// tokens (<c>heal</c>, <c>buff</c>, <c>cleanse</c>, <c>restore</c>, <c>summon</c>, <c>enchant</c>,
        /// <c>suppresses what hinders</c>, <c>ends areas</c>, <c>extends </c>, <c>regains </c>, <c>frees </c>,
        /// or an ally-reaching <c>aura</c>).
        /// </summary>
        public static bool HasSupportiveReason(string why)
        {
            if (string.IsNullOrEmpty(why)) return false;
            int i = 0;
            int n = why.Length;
            while (i < n)
            {
                int plus = why.IndexOf('+', i);
                int len = (plus < 0 ? n : plus) - i;
                if (len > 0)
                {
                    if (MatchesToken(why, i, len, "heal") ||
                        MatchesToken(why, i, len, "buff") ||
                        MatchesToken(why, i, len, "restore") ||
                        MatchesToken(why, i, len, "enchant") ||
                        StartsWith(why, i, len, "cleanse") ||
                        StartsWith(why, i, len, "summon") ||
                        StartsWith(why, i, len, "suppresses what hinders") ||
                        StartsWith(why, i, len, "ends areas") ||
                        StartsWith(why, i, len, "extends ") ||
                        StartsWith(why, i, len, "regains ") ||
                        StartsWith(why, i, len, "frees ") ||
                        (StartsWith(why, i, len, "aura ") && Contains(why, i, len, "allies")))
                        return true;
                }
                if (plus < 0) break;
                i = plus + 1;
            }
            return false;
        }

        /// <summary>Allocation-free scan for the turned-ally freeing reason emitted by FreeingValue.</summary>
        public static bool HasFreeingReason(string why)
        {
            if (string.IsNullOrEmpty(why)) return false;
            int i = 0;
            int n = why.Length;
            while (i < n)
            {
                int plus = why.IndexOf('+', i);
                int len = (plus < 0 ? n : plus) - i;
                if (len > 0 && StartsWith(why, i, len, "frees ")) return true;
                if (plus < 0) break;
                i = plus + 1;
            }
            return false;
        }

        private static bool MatchesToken(string s, int start, int len, string literal)
        {
            int colon = s.IndexOf(':', start, len);
            int tokenLen = colon >= 0 ? colon - start : len;
            return tokenLen == literal.Length && string.CompareOrdinal(s, start, literal, 0, tokenLen) == 0;
        }

        private static bool StartsWith(string s, int start, int len, string literal) =>
            len >= literal.Length && string.CompareOrdinal(s, start, literal, 0, literal.Length) == 0;

        private static bool EndsWith(string s, int start, int len, string literal) =>
            len >= literal.Length && string.CompareOrdinal(s, start + len - literal.Length, literal, 0, literal.Length) == 0;

        private static bool Contains(string s, int start, int len, string literal) =>
            len >= literal.Length && s.IndexOf(literal, start, len, System.StringComparison.Ordinal) >= 0;
    }
}
