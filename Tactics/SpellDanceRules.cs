using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ Spell Dance (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md §2): the price of using one choice of a set that
    /// ends them all, kept pure for the unit tests.
    /// </summary>
    public static class SpellDanceRules
    {
        /// <summary>
        /// What a choice used in a later round is still worth, as a share of its value now: the rounds left minus the one
        /// given up, over the rounds left. Zero when no later round is left (use it or lose it).
        /// </summary>
        public static float LaterShare(float roundsLeft) =>
            float.IsNaN(roundsLeft) || !(roundsLeft > 1f) ? 0f : (roundsLeft - 1f) / roundsLeft;

        /// <summary>
        /// The charge on using choice <paramref name="own"/> now: the most any other held choice would still be worth in a
        /// later round of this dance (its value now times <see cref="LaterShare"/>), which using this one gives up.
        /// <list type="bullet">
        /// <item>The other choices' values now are not charged: they compete in the same decision, and charging them would
        ///   count them twice.</item>
        /// <item>The choice's own later use is not charged either: using it now moves it, it does not lose it. A lone
        ///   choice pays nothing, so a dance with one talent uses it as before.</item>
        /// <item>Between two choices the better one now still wins when their values keep their order later.</item>
        /// </list>
        /// </summary>
        public static float Charge(float[] nowValues, int own, float roundsLeft)
        {
            if (nowValues == null) return 0f;
            float share = LaterShare(roundsLeft);
            if (!(share > 0f)) return 0f;
            float best = 0f;
            for (int i = 0; i < nowValues.Length; i++)
            {
                if (i == own || float.IsNaN(nowValues[i])) continue;
                best = Math.Max(best, Math.Max(0f, nowValues[i]) * share);
            }
            return best;
        }

        /// <summary>
        /// What starting a dance is worth through its choices: the best of them, usable from a later round (the dance takes
        /// this round's swift action, as every choice does). Zero when none of them is worth anything.
        /// </summary>
        public static float OptionValue(float[] choiceValues, float roundsLeft)
        {
            if (choiceValues == null) return 0f;
            float best = 0f;
            foreach (float v in choiceValues)
                if (!float.IsNaN(v)) best = Math.Max(best, v);
            return best * LaterShare(roundsLeft);
        }
    }
}
