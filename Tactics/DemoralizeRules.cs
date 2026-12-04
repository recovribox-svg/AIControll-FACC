namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.80 review4: Pure guard predicate for Demoralize against targets already suffering
    /// from Shaken, Frightened, or Cowering from any source when no fear upgrade can trigger.
    /// Zero Unity/Kingmaker dependencies so unit tests exercise the exact production predicate.
    /// </summary>
    public static class DemoralizeRules
    {
        /// <summary>
        /// Native <c>Demoralize.RunAction()</c> extends Shaken duration without stacking the -2 penalty.
        /// Skip scoring Shaken on an enemy that already has Shaken/Frightened/Cowering unless the caster
        /// has an applicable Demoralize upgrade (Hellknight Fearsomeness, Frightening Thug, Shatter
        /// Confidence, or Trickster Persuasion paralysis).
        /// </summary>
        public static bool SkipAlreadyShaken(bool targetAlreadyShakenOrWorse, bool casterHasDemoralizeUpgrade) =>
            targetAlreadyShakenOrWorse && !casterHasDemoralizeUpgrade;
    }
}
