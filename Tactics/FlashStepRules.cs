namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ Flash Step (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md §3): the game's rules for the Stormwalker's attack,
    /// kept pure for the unit tests. Native: AbilityCustomFlashStep.Deliver and SelectTarget.
    /// </summary>
    public static class FlashStepRules
    {
        /// <summary>
        /// The enemy the game attacks: the first one in the caster's remembered enemies (UnitGroupMemory.Enemies, in that
        /// list's order) nearer than every earlier one. A later enemy at the same distance does not replace it. -1 when the
        /// list is empty. The list holds every enemy unit still in the game that the party saw in the last 9 seconds, corpses
        /// included: a corpse nearer the landing takes the attack, and nothing lands.
        /// </summary>
        public static int NearestIndex(float[] distances)
        {
            if (distances == null) return -1;
            int best = -1;
            for (int i = 0; i < distances.Length; i++)
                if (best < 0 || distances[best] > distances[i]) best = i;
            return best;
        }

        /// <summary>
        /// The attacks that can land on the chosen enemy: one single attack, a second with Flash Shot (the caster has the
        /// delivery's FlashShot fact). After a kill the game picks the nearest remembered enemy again, which is the corpse
        /// itself where it fell, so the second attack only lands on an enemy the first did not kill: both attacks count on
        /// the same target, overkill lost.
        /// </summary>
        public static int Attacks(bool flashShot) => flashShot ? 2 : 1;
    }
}
