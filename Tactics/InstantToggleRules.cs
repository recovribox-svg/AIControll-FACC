using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v1.0.3 (user reports 5 and 6): pure rules for toggles the game starts at once, without a command (ActivationType
    /// Immediately): Bloodrage, Rage, Demon Rage, special arrows, a rogue's debilitating injuries, automatic metamagic and
    /// Metakinesis. No game types, no allocation.
    /// </summary>
    public static class InstantToggleRules
    {
        /// <summary>One point of attack or armour moves one roll in twenty.</summary>
        private const float RollStep = 0.05f;

        /// <summary>
        /// The share of a spell's worth an automatic metamagic adds. Bits are the game's Metamagic flags. 0: not switched by
        /// the AI (Heighten, Completely Normal; Reach turns a touch into a ranged touch, which provokes).
        /// </summary>
        public static float MetamagicGain(int flag)
        {
            switch (flag)
            {
                case 0x1: return 0.5f;     // Empower
                case 0x2: return 0.5f;     // Maximize
                case 0x4: return 0.8f;     // Quicken: the action stays for another cast
                case 0x8: return 0.1f;     // Extend
                case 0x80: return 0.3f;    // Persistent
                case 0x100: return 0.2f;   // Selective
                case 0x200: return 0.2f;   // Bolstered
                case 0x400: return 0.1f;   // Piercing
                case 0x800: return 0.1f;   // Intensified
                default: return 0f;
            }
        }

        /// <summary>
        /// Extra damage a round against an enemy whose armour class drops: <paramref name="own"/> points against this unit.
        /// Hit chances stay within 5 % and 95 %.
        /// </summary>
        public static float ArmorDropGain(float own, float ownDamagePerRound, float ownHitChance)
        {
            if (!(own > 0f) || !(ownDamagePerRound > 0f) || !(ownHitChance > 0f)) return 0f;
            float after = Math.Min(0.95f, ownHitChance + own * RollStep);
            return ownDamagePerRound * Math.Max(0f, after / ownHitChance - 1f);
        }

        /// <summary>A sibling of an exclusive choice is worth switching only for a clear gain.</summary>
        public static bool WorthSwitching(float candidate, float current) =>
            candidate > 0f && candidate > Math.Max(0f, current) * 1.25f + 0.5f;

        /// <summary>The damage factor of Empower or Maximize on a blast; the reverse when it is switched off.</summary>
        public static float MetakinesisFactor(bool switchOn) => switchOn ? 1.5f : 1f / 1.5f;
    }
}
