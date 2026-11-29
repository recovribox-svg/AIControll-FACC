using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.0 audit (LOGIC-03 &amp; SUM-01): pure rules for spellbook-copy suppression of consumables ("slots before
    /// items", docs/SUMMONS_CONSUMABLES_PLAN.md) and potion vs spell heal thresholds.
    /// </summary>
    public static class BookCopyRules
    {
        /// <summary>Action-economy speed rank (lower is faster: Free &lt; Swift &lt; Move &lt; Standard &lt; FullRound).</summary>
        public const int SlotFree = 0;
        public const int SlotSwift = 1;
        public const int SlotMove = 2;
        public const int SlotStandard = 3;
        public const int SlotFullRound = 4;

        /// <summary>
        /// Decides whether an available spellbook copy dominates a consumable copy (potion, scroll, wand) of the same
        /// spell blueprint under the author's "slots before items" policy.
        /// Keeps preferring the spellbook slot whenever it is ready and at least as strong/fast; lets the item through
        /// when the slot is unavailable/unaffordable right now, slower (e.g. Standard slot vs Move/Swift potion),
        /// strictly weaker in caster level or DC, or withheld this decision by the Conservative (Progressive) policy.
        /// </summary>
        public static bool SlotCopyDominatesItem(
            bool copyAvailable,
            bool copyAllowed,
            bool copySlotAffordable,
            int copySlotRank,
            int itemSlotRank,
            int copyCasterLevel,
            int itemCasterLevel,
            int copyDc,
            int itemDc,
            bool copyMayBeWithheldByPolicy,
            out bool deferUntilPolicy)
        {
            deferUntilPolicy = false;
            if (!copyAvailable || !copyAllowed || !copySlotAffordable) return false;
            if (copySlotRank > itemSlotRank) return false;
            if (itemCasterLevel > copyCasterLevel) return false;
            if (itemDc > copyDc) return false;
            if (copyMayBeWithheldByPolicy)
            {
                deferUntilPolicy = true;
                return false;
            }
            return true;
        }

        /// <summary>
        /// ★ v0.5.0 audit (SUM-01): HP fraction below which a heal is considered worth casting.
        /// Potions (both self-drunk and PotionForOther handoffs to adjacent allies) use PotionHealThresholdPercent;
        /// spells, abilities, scrolls, and wands use the healer's HealAtHPPercent + 20 percentage points (min 35%).
        /// </summary>
        public static float HealThresholdFraction(bool isPotion, int potionHealThresholdPercent, int healAtHpPercent)
        {
            if (isPotion)
            {
                float p = potionHealThresholdPercent / 100f;
                return p < 0.10f ? 0.10f : p > 0.95f ? 0.95f : p;
            }
            float h = healAtHpPercent / 100f;
            if (h < 0.05f) h = 0.05f;
            else if (h > 0.95f) h = 0.95f;
            return Math.Max(0.35f, h + 0.20f);
        }
    }
}
