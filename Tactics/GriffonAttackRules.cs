// ★ v0.3.51: AbilityGriffinAttack queues an IsCharge attack with IgnoreCooldown, not an ordinary full-round attack.
namespace CompanionAI_Pathfinder.Tactics
{
    internal static class GriffonAttackRules
    {
        /// <summary>
        /// ★ v1.0.3 review5: two bodies nearer than this share of their summed radii: the landing is refused. The leap puts the unit
        /// down body to body with its target, on the nearest free node, and the game moves it there whoever stands beside: the
        /// nine tenths a walk keeps refused most landings in a crowd.
        /// </summary>
        internal const float LandingOverlap = 0.5f;

        /// <summary>
        /// ★ v1.0.3 review5 (author's brief): the share by which reaching an archer or a caster nobody holds in melee is worth more
        /// than its damage. Beside an enemy it provokes or casts defensively, or spends its turn getting away.
        /// </summary>
        internal const float BacklineCredit = 0.15f;

        /// <summary><paramref name="armed"/>: the share of the enemy's danger that is weapon attacks.</summary>
        internal static float BacklineFactor(float armed, bool rangedWeapon, bool heldInMelee)
        {
            if (heldInMelee || float.IsNaN(armed)) return 1f;
            float melee = rangedWeapon ? 0f : System.Math.Max(0f, System.Math.Min(1f, armed));
            return 1f + BacklineCredit * (1f - melee);
        }

        /// <summary>
        /// A charge ends where the leap does, after a run the leap does not make: the leap to the same enemy is worth no less.
        /// </summary>
        internal static float OverCharge(float leap, float charge) => leap > 0f ? System.Math.Max(leap, charge) : leap;

        /// <summary>
        /// With Pounce the leap is a full attack on any enemy in its range. A unit that has to wait for it (its turn's actions
        /// are spent, or its real-time cooldown runs) keeps its place: a walk up to one enemy brings it inside the leap's
        /// least range, and in real time costs it the full attack.
        /// </summary>
        internal static bool WaitsForLeap(bool pounce, bool affordableNow, bool badlyHurt, bool landing) =>
            pounce && !affordableNow && !badlyHurt && landing;

        // UnitAttack.InitAttacks / IsFullAttackRestricted, for the native delivery's default single/full flags.
        // TB IgnoreCooldown bypasses spent actions, but not restricted movement. Its surprise-Pounce branch
        // precedes both restrictions. RT retains the native recent-move restriction. No future cooldown credit.
        internal static bool FullAttack(bool pounce, bool turnBased, bool surprise, bool staggered,
                                         bool movementRestricted, bool recentMove) =>
            pounce && (turnBased && surprise || !staggered && !(turnBased ? movementRestricted : recentMove));
    }
}
