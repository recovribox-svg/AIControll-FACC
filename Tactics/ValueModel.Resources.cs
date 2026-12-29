using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class ValueModel
    {
        /// <summary>
        /// ★ v0.3.28 (codex review): the fallback for a buff whose parts were not modelled. Shared with the offline
        /// audit so an unread marker cannot appear useful there after the live engine has rejected its resource cost.
        /// Day-long markers and recipient-specific stacking/role adjustments are handled by the caller.
        /// </summary>
        public static float BuffFallbackQuality(bool recognized, float combatValue, bool enchants,
                                                bool onlyUnrecognized, bool limitedUse, bool item)
        {
            float quality = recognized ? combatValue
                : enchants ? 0.8f
                : onlyUnrecognized ? (item || limitedUse ? 0f : 0.5f)
                : limitedUse ? 0f : 0.05f;
            return item && quality < 0.5f ? 0f : quality;
        }

        /// <summary>
        /// ★ v0.6.0 review2: unreadable non-enchanting buffs whose AddFactContextActions carry damaging, lethal,
        /// saving-throw, or harmful-spell/area payloads must never earn the 0.5f / 0.05f fallback credit.
        /// </summary>
        public static float BuffFallbackQuality(bool recognized, float combatValue, bool enchants,
                                                bool onlyUnrecognized, bool limitedUse, bool item,
                                                bool harmfulFactActions)
        {
            if (!recognized && !enchants && harmfulFactActions) return 0f;
            return BuffFallbackQuality(recognized, combatValue, enchants, onlyUnrecognized, limitedUse, item);
        }

        /// <summary>
        /// The share of a daily resource's damage and control that an easy fight takes off its value: levelled spell
        /// slots since v0.3.17, ★ v0.3.23 (bombs task) an Alchemist's daily bombs too. 1 - clamp(0.55 + 0.45 x difficulty,
        /// 0.55, 1): 41 % at the easiest fights (difficulty 0.1), 22.5 % at 0.5, nothing once the enemies' threat reaches the
        /// party's power (difficulty 1). An AI policy, not a game rule: a day's slots and bombs are kept for the fights that
        /// need them, so a limited option must clearly beat a reusable one (the weapon) when little is at stake. The value
        /// of the option's other parts (a buff, a heal) is not discounted. No count of uses: a later cast or throw in the
        /// same fight is judged the same way.
        /// </summary>
        public static float LimitedUseDiscount(float difficulty)
        {
            if (float.IsNaN(difficulty)) return 0f;
            return 1f - Clamp(MinLimitedUseShare + (1f - MinLimitedUseShare) * difficulty, MinLimitedUseShare, 1f);
        }

        /// <summary>★ caster policies: only the daily-slot price of an offensive book spell changes in Aggressive.
        /// Its native expected effect has already accounted for resistance/overkill; do not multiply those a second time.
        /// Bombs, items, heals and other class resources keep their existing prices.</summary>
        public static float OffensiveSlotDiscount(float difficulty, bool aggressive, bool bookSpell, bool item) =>
            aggressive && bookSpell && !item ? 0f : LimitedUseDiscount(difficulty);

        /// <summary>The restraint on a caster's lowest and highest slots against its middle ones.</summary>
        public const float LowestSlotRestraint = 0.6f, HighestSlotRestraint = 1.4f;

        /// <summary>How much more the Conservative spell use holds back than the Standard one; Aggressive holds nothing back.</summary>
        public const float ConservativeRestraint = 1.25f;

        /// <summary>
        /// ★ v1.0.4 choices2 (author request: the three spell uses): the share of a book spell's worth an easy fight takes off, by the
        /// slot it spends. <see cref="LimitedUseDiscount"/> took the same share from a first-level slot as from the caster's
        /// highest one, so a ninth-level spell a little better than a first-level one was cast at an all but beaten enemy. The
        /// lowest level now pays 0.6 of it, the highest <paramref name="topLevel"/> 1.4, the middle as before (and a book with one
        /// level). <paramref name="weight"/>: 0 Aggressive, 1 Standard, <see cref="ConservativeRestraint"/> Conservative. Nothing
        /// in a hard fight, whatever the level.
        /// </summary>
        public static float SpellSlotDiscount(float difficulty, float weight, int level, int topLevel)
        {
            if (!(weight > 0f)) return 0f;
            int top = Math.Max(level, topLevel);
            float height = top <= 1 ? 0.5f : (Math.Max(1, level) - 1f) / (top - 1f);
            return Clamp(LimitedUseDiscount(difficulty) * weight *
                         (LowestSlotRestraint + (HighestSlotRestraint - LowestSlotRestraint) * height), 0f, 0.8f);
        }

        /// <summary>
        /// ★ v1.0.4 choices2: how hard the fight is for the restraint on what comes back only with a rest: its difficulty, or how
        /// long it still lasts when that is more - a fight against one weak enemy that nobody can finish is not an easy one.
        /// Six more rounds count as an even fight, one as none.
        /// </summary>
        public static float RestraintDifficulty(float difficulty, float expectedRounds) =>
            float.IsNaN(expectedRounds) ? difficulty : Math.Max(difficulty, Clamp((expectedRounds - 1f) / 5f, 0f, 1f));

        /// <summary>
        /// ★ v0.3.25 (test1 logs): a used-up healing item's worth - its HP-restoring part (<paramref name="restoring"/>) with
        /// the easy-fight restraint of <see cref="LimitedUseDiscount"/>, what else it does (<paramref name="other"/>: the
        /// lower chance the ally drops, a revive) in full.
        /// </summary>
        public static float SpentHealValue(float restoring, float other, float difficulty) =>
            Math.Max(0f, restoring) * (1f - LimitedUseDiscount(difficulty)) + Math.Max(0f, other);

        /// <summary>Below this chance it stays up, a used-up item is not spent bringing a downed ally back
        /// (<see cref="SpentReviveChance"/>).</summary>
        public const float MinSpentReviveStaysUp = 0.5f;

        /// <summary>
        /// ★ v0.5.50 review (author request): the share of a revive's worth a used-up item (a potion handed over, a scroll,
        /// a wand charge) earns, from the chance the ally stays up once it stands (<paramref name="staysUp"/>,
        /// TacticalEngine.ReviveStaysUp: the attacks of opportunity for standing and the next round). A spell slot earns
        /// that chance; an item is gone if the ally drops again at once, so it is extremely reluctant: 0 below an even
        /// chance, and the chance counted twice above it (staysUp²).
        /// </summary>
        public static float SpentReviveChance(float staysUp)
        {
            if (float.IsNaN(staysUp) || staysUp < MinSpentReviveStaysUp) return 0f;
            float chance = Math.Min(1f, staysUp);
            return chance * chance;
        }

        /// <summary>Price the discretionary benefit only. The signed remainder contains already priced healing,
        /// relief from present harm and costs that an easy fight does not make cheaper.</summary>
        public static float ConsumableWorth(float net, float outsideRestraint, float difficulty) =>
            net - Math.Max(0f, net - outsideRestraint) * LimitedUseDiscount(difficulty);

        /// <summary>What an easy fight leaves of a limited option's damage and control at the least.</summary>
        public const float MinLimitedUseShare = 0.55f;
    }
}
