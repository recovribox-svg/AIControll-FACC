using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.9.0 M4.3 (author request): a self-centred burst that goes off when a buff on its caster ends (Unholy Nimbus: the
    /// Nalfeshnee glows for one round, then every non-demon within 60 ft makes a Will save or is dazed for 1d10 rounds). The
    /// blast reaches friends and foes alike, and party companions are mostly not demons, so the cast is used only when no ally
    /// the blast can affect can be inside it when it goes off, whatever either side does during the delay. Pure and
    /// allocation-free; the game side is TacticalEngine.DelayedBurst.cs.
    /// </summary>
    public static class DelayedBurstRules
    {
        /// <summary>Extra distance on top of the radius, the travel of both units and their bodies.</summary>
        public const float SafetyMargin = 1.5f;

        /// <summary>A round is 6 s of walking in both modes (two move actions turn-based).</summary>
        public const float RoundSeconds = 6f;

        /// <summary>An enemy that can walk may leave the blast before it goes off; one that cannot (or is fighting the
        /// caster) stays.</summary>
        public const float MobileRetention = 0.5f;
        public const float HeldRetention = 1f;

        /// <summary>How far a unit can get in <paramref name="rounds"/> rounds at <paramref name="speedMps"/>.</summary>
        public static float Travel(float speedMps, float rounds)
        {
            if (float.IsNaN(speedMps) || float.IsNaN(rounds) || speedMps <= 0f || rounds <= 0f) return 0f;
            return speedMps * RoundSeconds * rounds;
        }

        /// <summary>
        /// The distance from the caster an ally must be at for the blast to miss it for certain: the blast's radius, the
        /// caster's and the ally's travel before it goes off, both bodies and the margin.
        /// </summary>
        public static float ClearDistance(float radius, float casterTravel, float allyTravel, float bodies)
        {
            return Positive(radius) + Positive(casterTravel) + Positive(allyTravel) + Positive(bodies) + SafetyMargin;
        }

        /// <summary>The ally is clear: farther than <paramref name="clearDistance"/>. Unknown distances are not clear.</summary>
        public static bool IsClear(float distance, float clearDistance)
        {
            if (float.IsNaN(distance) || float.IsNaN(clearDistance)) return false;
            return distance > clearDistance;
        }

        /// <summary>
        /// The share of the blast's present value still there when it goes off: enemies that cannot walk away (or are in
        /// melee with the caster) stay, the others may leave.
        /// </summary>
        public static float Retention(int held, int mobile)
        {
            if (held < 0) held = 0;
            if (mobile < 0) mobile = 0;
            int total = held + mobile;
            if (total == 0) return 0f;
            return (held * HeldRetention + mobile * MobileRetention) / total;
        }

        private static float Positive(float v) => float.IsNaN(v) || v < 0f ? 0f : v;
    }
}
