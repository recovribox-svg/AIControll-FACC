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

        /// <summary>
        /// ★ v1.0.3 (review6 playtest): the game's area controller has never handled an area that has been there for a second
        /// (AreaEffectEntityData.LastTickFrame stays negative until its first tick). It handles its areas one after the other
        /// without a guard, so one that fails keeps every area behind it from taking anybody in, frame after frame. In the
        /// review6 playtest four Grease and two Entangle did nothing in two fights that way; the same spells worked in the
        /// other nine. Both a time and a frame count: game time stands still in a pause, frames do not, and a new
        /// round can move the time at once.
        /// </summary>
        public const double FirstTickSeconds = 1d;
        public const int FirstTickFrames = 30;

        public static bool NeverHandled(int lastTickFrame, int framesSinceSpawn, double secondsSinceSpawn) =>
            lastTickFrame < 0 && framesSinceSpawn >= FirstTickFrames && secondsSinceSpawn >= FirstTickSeconds;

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
