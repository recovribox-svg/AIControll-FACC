// ★ v0.8.0 review2 (review1 playtest): judging a lingering area the AI cast for its effect on enemies (pure, unit-tested).
namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// A cast that spawns a lingering area valued for the buff it puts on units inside (Cloudkill, Stinking Cloud) is
    /// followed until its area puts that buff on an enemy, or one round after it spawned. Seelah's nine Cloudkill scrolls
    /// in the review1 playtest were valued at up to 320 and put nothing on anyone: no save, no Constitution damage, no
    /// kill in the combat log (as in the items2 and v0.6.70 playtests). An area that reaches no enemy twice in a fight is
    /// not cast again by that caster that fight (CastOutcome.FailuresBeforeBlock).
    /// </summary>
    public static class AreaDeliveryRules
    {
        /// <summary>One round of game time after the area spawned: units standing in it are reached on its first tick,
        /// units walking in within the round.</summary>
        public const double WatchSeconds = 6d;
        /// <summary>A cast whose area did not appear by then was interrupted or refused: not judged.</summary>
        public const double SpawnTimeoutSeconds = 15d;
        /// <summary>At most this many casts followed at once (the oldest is dropped unjudged).</summary>
        public const int MaxWatches = 16;

        public enum Step : byte { Wait, Drop, Reached, Missed }

        public static Step Judge(bool spawned, bool destroyed, double sinceIssued, double sinceSpawn, int enemiesAffected)
        {
            if (!spawned) return sinceIssued > SpawnTimeoutSeconds ? Step.Drop : Step.Wait;
            if (enemiesAffected > 0) return Step.Reached;
            if (destroyed || sinceSpawn >= WatchSeconds) return Step.Missed;
            return Step.Wait;
        }
    }
}
