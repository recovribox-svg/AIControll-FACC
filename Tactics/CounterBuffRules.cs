// ★ v1.0.3 review4 (feature brief, batch B): pure rules for buffs that answer what the enemies can really do. Linked into
// CompanionAI.Tests.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class CounterBuffRules
    {
        /// <summary>
        /// What is left of the old flat price of a save bonus (2.5 % of the danger a point) for what the round's assessment does
        /// not see: an aura, a trap, an ability used up last round. The casts it does see are priced one by one.
        /// </summary>
        public const float UnseenShare = 0.25f;
        /// <summary>The flat price itself, per point, of all the danger; still used before anything is assessed.</summary>
        public const float FlatPerPoint = 0.025f;
        /// <summary>A save point's share of what a hit carries with it (poison, drain): 5 % against an even save.</summary>
        public const float RiderPerPoint = 0.1f;
        /// <summary>Harmful casts kept per enemy, and enemies looked at for one recipient.</summary>
        public const int CastsPerEnemy = 3, Enemies = 8;

        /// <summary>The chance an enemy's cast comes at this ally: its likely victim, one beside that victim in an area, or any.</summary>
        public static float AimShare(bool victim, bool inArea, int party) =>
            victim ? 1f : inArea ? 0.5f : 1f / Math.Max(2, party);

        /// <summary>How much of an effect a change of its chance prevents: 1 all of it, negative when it lands more often.</summary>
        public static float Prevented(float before, float after)
        {
            if (!(before > 0f) || float.IsNaN(after)) return 0f;
            return Math.Max(-1f, Math.Min(1f, 1f - after / before));
        }

        /// <summary>
        /// What a lower chance of losing an ally is worth: <paramref name="loss"/> (its output while it is held or fights for the
        /// enemy) times the fall in the chance that it happens at all within <paramref name="rounds"/>.
        /// </summary>
        public static float LossPrevented(float loss, float before, float after, float rounds)
        {
            if (!(loss > 0f) || !(rounds > 0f) || float.IsNaN(before) || float.IsNaN(after)) return 0f;
            return loss * (Within(before, rounds) - Within(after, rounds));
        }

        private static float Within(float perRound, float rounds) =>
            1f - (float)Math.Pow(1f - Math.Max(0f, Math.Min(1f, perRound)), rounds);

        /// <summary>The save bonuses' price: the casts and riders read, or the unseen share of the flat price if that is more.</summary>
        public static float SavesKept(float read, float flat) =>
            flat >= 0f ? Math.Max(read, flat * UnseenShare) : Math.Min(read, flat * UnseenShare);

        /// <summary>
        /// ★ v1.0.3 review5: the share of an enemy's worth a curse takes. <paramref name="penalties"/>: what its penalties take.
        /// <paramref name="missed"/>: the share of its own attacks that no longer land (Misfortune, a miss chance on its attacks),
        /// of the part of its worth that is weapon attacks (<paramref name="armed"/>). <paramref name="silenced"/>: it casts nothing
        /// (Order of the Rack), the other part. Never more than nine tenths: it still stands in the way.
        /// </summary>
        public static float CurseShare(float penalties, float missed, float armed, bool silenced)
        {
            float a = Unit(armed), left = 1f - Unit(penalties);
            left *= 1f - Unit(missed) * a - (silenced ? 0.8f * (1f - a) : 0f);
            return Math.Min(0.9f, 1f - left);
        }

        private static float Unit(float x) => float.IsNaN(x) ? 0f : Math.Max(0f, Math.Min(1f, x));

        /// <summary>
        /// The share of an enemy's worth a penalty to its armour class takes, from how much more damage the party's weapon users
        /// then do to it. At a 60 % hit chance a point is 8 % more hits and was a flat 4 %; the same rate for any other chance.
        /// </summary>
        public static float ArmorPenaltyShare(float moreDamage) =>
            float.IsNaN(moreDamage) ? 0f : 0.48f * Math.Max(0f, moreDamage);
    }
}
