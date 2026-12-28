// ★ v1.0.3 mod compatibility: what the buff effects first met in other mods (Expanded Content's blessings and domains,
// Psionics' powers, WorldCrawl's spells) and also used by the base game are worth. Pure: no game assembly, unit-tested.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class BuffExtraRules
    {
        /// <summary>
        /// Evasion turns the half damage of a passed save into none, Improved Evasion also halves a failed one. Of what comes
        /// at the recipient other than attacks, about half allows that save, and half of those saves pass:
        /// 0.5 x 0.5 x 0.5 = an eighth; a failed one adds as much again, 0.25 in all.
        /// </summary>
        public static float EvasionPerRound(float spellIncoming, bool hasEvasion, bool hasImproved, bool improved)
        {
            if (!(spellIncoming > 0f) || hasImproved) return 0f;
            float share = improved ? (hasEvasion ? 0.125f : 0.25f) : (hasEvasion ? 0f : 0.125f);
            return spellIncoming * share;
        }

        /// <summary>The chance of negating a critical that <paramref name="granted"/> percent of fortification adds to
        /// <paramref name="present"/> percent (fortification adds up in the game, at most 100).</summary>
        public static float FortificationGain(float granted, float present)
        {
            float before = Math.Min(100f, Math.Max(0f, present));
            float after = Math.Min(100f, Math.Max(0f, present + Math.Max(0f, granted)));
            return (after - before) / 100f;
        }

        /// <summary>
        /// Pounce: the rest of a full attack at the end of a charge, once, for a melee unit out of reach of its enemy but
        /// within a charge (twice its move) of it.
        /// </summary>
        public static float PounceOnce(float fullAttack, float firstAttack, float gapMeters, float moveMeters, bool ranged, bool hasPounce)
        {
            if (ranged || hasPounce || !(gapMeters > 0.25f) || !(moveMeters > 0f) || gapMeters > 2f * moveMeters) return 0f;
            return Math.Max(0f, fullAttack - firstAttack);
        }

        /// <summary>The damage a routine gains when the miss chance its target's concealment gives it goes away.</summary>
        public static float WithoutConcealment(float damagePerRound, float missChance)
        {
            if (!(damagePerRound > 0f) || !(missChance > 0f)) return 0f;
            float miss = Math.Min(0.95f, missChance);
            return damagePerRound / (1f - miss) * miss;
        }

        /// <summary>
        /// Damage each round from the first hit on (a bleeding enchantment): once it has landed, by the chance that a round
        /// lands one. The wound does not add to itself.
        /// </summary>
        public static float WoundOverRounds(float perRound, float landsEachRound, float rounds)
        {
            if (!(perRound > 0f) || !(landsEachRound > 0f) || !(rounds > 0f)) return 0f;
            float open = 1f, sum = 0f;
            float lands = Math.Min(1f, landsEachRound);
            for (float left = Math.Min(rounds, 20f); left > 0f; left -= 1f)
            {
                open *= 1f - lands;
                sum += (1f - open) * Math.Min(1f, left);
            }
            // It deals its first damage at the next round, so the last round's hit gives nothing.
            return perRound * Math.Max(0f, sum - (1f - open));
        }

        /// <summary>The share of a routine's attacks made with the off hand (or a creature's other limbs).</summary>
        public static float HandShare(int own, int all) => all <= 0 || own <= 0 ? 0f : Math.Min(1f, own / (float)all);

        /// <summary>Psionics: the bonus its Psychic Warrior trances and the Soulknife's psychic strike dice follow, by class
        /// level (1 at 3rd, one more every 4 levels, 5 at 19th).</summary>
        public static int PsionicStep(int classLevel) =>
            classLevel < 3 ? 0 : Math.Min(5, 1 + (classLevel - 3) / 4);

        /// <summary>Tabletop Tweaks' Black Blade: Strike: +1 damage, one more from the 5th blade level and every 4 after, 5 at most.</summary>
        public static int BlackBladeStrike(int bladeLevel) =>
            bladeLevel < 5 || bladeLevel > 20 ? 1 : 2 + (bladeLevel - 5) / 4;

        /// <summary>The damage Isekai's Reflect sends back a round, of <paramref name="incoming"/> damage a round.</summary>
        public static float Reflected(float incoming, int level, bool fullCounter) =>
            Math.Max(0f, incoming) * (fullCounter ? (level >= 15 ? 0.75f : 0.5f) : (level >= 15 ? 0.5f : 0.25f));

        /// <summary>The share a spell's dice gain when the smallest becomes <paramref name="sides"/>-sided: most spells roll d6.</summary>
        public static float SpellDiceGain(int sides, float bonusPerDie) =>
            sides > 6 ? (sides + 1f) / 7f - 1f : Math.Max(0f, bonusPerDie) / 3.5f;

        /// <summary>
        /// Time out of the fight (Chronomancy's Elude Time: nothing can be done to the bearer, and the bearer can do nothing):
        /// what it is spared less the turns it loses. Without the danger of dropping, standing out only costs.
        /// </summary>
        public static float TimeOutWorth(float prevented, float ownTurnsLost) => prevented - Math.Max(0f, ownTurnsLost);
    }
}
