using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v1.0.4 (author request): pure rules for switches that were left to the player: bombs thrown as a full attack, a
    /// spell's element, a weapon's dice. No game types, no allocation.
    /// </summary>
    public static class StandingToggleRules
    {
        /// <summary>Bomb throws in a full attack: one per iterative attack, one more with haste.</summary>
        public static int Throws(int baseAttack, bool hasted) =>
            Math.Min(4, 1 + Math.Max(0, baseAttack - 1) / 5) + (hasted ? 1 : 0);

        /// <summary>
        /// The bombs a throw may take now, the first one included. All of them in a fight that needs them or while enough are
        /// left for the rounds the fight should still last; one in an easy fight.
        /// </summary>
        public static int BombsToThrow(int throws, int left, float rounds, float difficulty, bool boss)
        {
            int most = Math.Min(Math.Max(1, throws), Math.Max(0, left));
            if (most <= 1) return most;
            if (boss || difficulty >= 1f) return most;
            if (difficulty < 0.35f) return 1;
            return left >= most * Math.Min(3f, Math.Max(1f, rounds)) ? most : 1;
        }

        /// <summary>What the further throws add to one throw's worth: each at the next attack's lower bonus, some at an enemy the
        /// first has all but killed.</summary>
        public static float FurtherThrows(float oneThrow, int throws)
        {
            if (!(oneThrow > 0f)) return 0f;
            float sum = 0f, share = 0.75f;
            for (int i = 1; i < throws; i++) { sum += oneThrow * share; share *= 0.75f; }
            return sum;
        }

        /// <summary>
        /// ★ v1.0.6 (audit 8): a spell's worth with another element: the part that is in it already by what each enemy then takes
        /// (<paramref name="dealt"/> and <paramref name="changed"/>, over those it hurts now), and what it does to those it could not hurt.
        /// </summary>
        public static float WithElement(float value, float dealt, float changed, float fresh) =>
            (dealt > 0f ? value * Math.Min(4f, Math.Max(0f, changed / dealt)) : value) + Math.Max(0f, fresh);

        /// <summary>A change that costs nothing is still made only for a clear gain, so it does not go back and forth.</summary>
        public static bool WorthChanging(float after, float before) => after > before * 1.1f + 1f;

        /// <summary>
        /// ★ v1.0.6 (audit 3, 5, 9): the share of a change's worth that is left when what it switches off stays until the next round,
        /// as the game keeps most fighting styles and some switches: nothing in a fight that ends with this one.
        /// </summary>
        public static float LateShare(bool stopsNow, float rounds)
        {
            if (stopsNow) return 1f;
            return rounds > 1f ? (rounds - 1f) / rounds : 0f;
        }

        /// <summary>The mean of a warpriest's sacred weapon dice at <paramref name="level"/> (SacredWeaponDamageOverride).</summary>
        public static float SacredDice(int level) => level < 5 ? 3.5f : level < 10 ? 4.5f : level < 15 ? 5.5f : level < 20 ? 7f : 9f;
    }
}
