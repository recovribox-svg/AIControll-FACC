// ★ v1.0.6 review3 (Kitchen Sink compatibility): the numbers of a firearm's rules, without game types (unit-tested).
//  - The first range increment is resolved against touch armour class, the others against ordinary armour class.
//  - A roll of the misfire number or lower misses: it breaks the gun, and a gun already broken explodes.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class FirearmRules
    {
        /// <summary>The save against an exploding gun (Kitchen Sink's Firearms.Explode).</summary>
        public const int ExplosionDC = 12;
        /// <summary>What repairing a broken gun gives back on attack and on damage.</summary>
        public const int BrokenPenalty = 2;

        public static bool AgainstTouch(int increment) => increment <= 1;

        /// <summary>A shot's hit chance: a roll within the misfire range misses whatever the bonus.</summary>
        public static float HitChance(float chance, int misfire) =>
            Math.Min(Math.Max(0f, chance), 1f - Math.Min(20, Math.Max(0, misfire)) / 20f);

        /// <summary>The chance that at least one of <paramref name="shots"/> misfires.</summary>
        public static float MisfireChance(int misfire, int shots)
        {
            if (misfire <= 0 || shots <= 0) return 0f;
            return 1f - (float)Math.Pow(1f - Math.Min(20, misfire) / 20f, shots);
        }

        /// <summary>
        /// What shooting a broken gun risks, in hit points: the chance it explodes times what the blast does to the shooter and
        /// the allies beside it, and - for a gun that is not magical, which the blast destroys - the shots lost with it.
        /// </summary>
        public static float ShotRisk(int misfire, bool broken, int shots, float blastHarm, bool destroyed, float perRound, float rounds)
        {
            if (!broken) return 0f;
            float chance = MisfireChance(misfire, shots);
            return chance * (Math.Max(0f, blastHarm) + (destroyed ? Math.Max(0f, perRound) * Math.Max(0f, rounds) : 0f));
        }

        /// <summary>Repairing a broken gun: how much better its attacks are, for the rounds after this one.</summary>
        public static float RepairWorth(float repaired, float broken, float rounds) =>
            Math.Max(0f, repaired - Math.Max(0f, broken)) * Math.Max(0f, Math.Min(rounds, 4f) - 1f);

        /// <summary>
        /// Dead Shot: every attack roll of a full attack for one shot. Any hit deals a normal hit, each further one the gun's
        /// dice again.
        /// </summary>
        public static float DeadShotDamage(float anyHit, float expectedHits, float perHit, float dice) =>
            Math.Max(0f, anyHit) * Math.Max(0f, perHit) + Math.Max(0f, expectedHits - Math.Max(0f, anyHit)) * Math.Max(0f, dice);
    }
}
