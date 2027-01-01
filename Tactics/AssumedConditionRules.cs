using System.Collections.Generic;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>★ v1.0.8 review2 (pure, unit-tested): a test with some answers known beforehand: the whole test's answer, or what is left to evaluate.</summary>
    public static class AssumedConditionRules
    {
        /// <param name="any">The test needs one true condition (Or) instead of all.</param>
        /// <param name="known">The known answers.</param>
        /// <param name="rest">How many conditions stay unanswered.</param>
        /// <returns>The test's answer, or null when the rest decides.</returns>
        public static bool? Decide(bool any, IEnumerable<bool> known, int rest)
        {
            foreach (bool answer in known) if (answer == any) return any;
            return rest == 0 ? !any : (bool?)null;
        }
    }
}
