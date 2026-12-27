// ★ Mod compatibility: the numbers of Maiar's own effects (SpellForge.DiceCount / PowerBonus / Hit, MaiarFormStrike,
// MaiarDevastationStrike in Maiar 1.6.1). Pure, linked into the unit tests; read by ForgedEffects.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>Dice, sides and a flat bonus.</summary>
    internal struct ForgedRoll
    {
        internal int Dice, Sides, Bonus;
        internal ForgedRoll(int dice, int sides, int bonus) { Dice = dice; Sides = sides; Bonus = bonus; }
        internal float Average => Dice <= 0 ? 0f : Dice * (Sides + 1) * 0.5f + Bonus;
    }

    internal static class ForgedRules
    {
        private const int MostDice = 60;
        private static readonly int[] Dies = { 2, 3, 4, 6, 8, 10, 12 };

        /// <summary>The real die nearest to <paramref name="sides"/>, a d6 on a tie with it (SpellForge.SnapDie).</summary>
        internal static int SnapDie(int sides)
        {
            int best = 6;
            foreach (int die in Dies)
                if (Math.Abs(die - sides) < Math.Abs(best - sides)) best = die;
            return best;
        }

        /// <summary>Charisma counts once and a half on every forged roll.</summary>
        internal static int PowerBonus(int charisma) => Math.Max(0, charisma) + Math.Max(0, charisma) / 2;

        internal static ForgedRoll SpellDice(bool cantrip, int dice, int perLevel, int perMythic, int sides, int spellLevel,
                                             int level, int mythic, int charisma)
        {
            level = Math.Max(1, level);
            mythic = Math.Max(0, mythic);
            charisma = Math.Max(0, charisma);
            int count = cantrip
                ? Math.Max(1, dice) + level / 2 + level / 4 + charisma / 2
                : dice + perLevel * level + perMythic * mythic + level / 3 + Math.Max(0, spellLevel) +
                  mythic + (perMythic <= 0 ? mythic : 0) + charisma / 2;
            return new ForgedRoll(Math.Min(MostDice, Math.Max(1, count)), SnapDie(sides), PowerBonus(charisma));
        }

        internal static ForgedRoll FormStrike(int baseDice, int sides, int bonus, int maiarLevel, int charisma)
        {
            charisma = Math.Max(0, charisma);
            int count = baseDice + Math.Max(1, maiarLevel) * 3 / 4 + charisma / 2;
            return new ForgedRoll(Math.Min(MostDice, Math.Max(1, count)), sides >= 10 ? 10 : sides >= 8 ? 8 : 6, bonus + PowerBonus(charisma));
        }

        internal static ForgedRoll Devastation(int maiarLevel, int charisma) =>
            new ForgedRoll(Math.Min(30, 8 + Math.Max(1, maiarLevel) / 2), 6, Math.Max(0, charisma));

        /// <summary>
        /// How many of a storm's blasts are expected to reach one unit inside it: each lands at a random point of the circle and
        /// covers a third of its radius (at least 5 feet), plus half a meter of body.
        /// </summary>
        internal static float MeteorHits(int strikes, int radiusFeet)
        {
            float circle = Math.Max(5, radiusFeet) * 0.3048f, blast = Math.Max(5, radiusFeet / 3) * 0.3048f + 0.5f;
            float share = Math.Min(1f, blast * blast / (circle * circle));
            return Math.Max(1, Math.Min(12, strikes)) * share;
        }

        /// <summary>
        /// The further rounds of a lasting zone that still find a creature free to walk out: a third of a round each, two at
        /// most (the same weight a drifting cloud's later rounds have: MovingAreaRules).
        /// </summary>
        internal static float ZoneRounds(int rounds) => 0.35f * Math.Max(0, Math.Min(2, rounds));

        /// <summary>SpellForge.Hit: at most two levels above the caster.</summary>
        internal static bool DominationHolds(int challenge, int level, int casterLevel) => Math.Max(challenge, level) <= casterLevel + 2;
    }
}
