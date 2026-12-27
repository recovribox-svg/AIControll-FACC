// ★ v0.3.50 review2: Per-evaluation bounds on the custom leap's expensive native reads. No actor or game dependency.
namespace CompanionAI_Pathfinder.Tactics
{
    public struct GriffonQueryBudget
    {
        public const int MaxLandingAttempts = 24, MaxWeaponQuotes = 8;
        public int LandingAttempts { get; private set; }
        public int WeaponQuotes { get; private set; }
        public bool Exhausted => LandingAttempts >= MaxLandingAttempts || WeaponQuotes >= MaxWeaponQuotes;

        /// <remarks>★ v1.0.3 review5: all landings are looked at before the first quote, so that the quotes go to the best targets
        /// with a landing. Eight landings and four quotes, nearest first, ended with no leap priced at all when the nearest eight
        /// enemies stood in Grease (review4 log, 22 enemies).</remarks>
        public bool TryLanding()
        {
            if (LandingAttempts >= MaxLandingAttempts) return false;
            LandingAttempts++;
            return true;
        }

        public bool TryWeaponQuote()
        {
            if (WeaponQuotes >= MaxWeaponQuotes || WeaponQuotes >= LandingAttempts) return false;
            WeaponQuotes++;
            return true;
        }
    }
}
