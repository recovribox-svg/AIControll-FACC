// ★ v1.0.6 review3 (Kitchen Sink): how much of a pool of channel dice a routine delivers, without game types (unit-tested).
using System.Collections.Generic;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ChannelSmiteRules
    {
        /// <summary>
        /// Greater Channel Smite: each attack is given its even share of the dice left (all of them with <paramref name="focus"/>, or
        /// on the last attack), and what misses stays for the next one. The expected share of the pool that lands.
        /// </summary>
        public static float PoolShare(IReadOnlyList<float> hits, bool focus)
        {
            float left = 1f;
            int count = hits?.Count ?? 0;
            for (int i = 0; i < count; i++) left *= 1f - hits[i] / (focus ? 1 : count - i);
            return 1f - left;
        }
    }
}
