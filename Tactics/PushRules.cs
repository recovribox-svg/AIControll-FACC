// ★ v1.0.3 review4 (feedback brief 2, item 5): pure rules for a shove into or out of an area. Linked into CompanionAI.Tests.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class PushRules
    {
        /// <summary>
        /// How a shove changes an area's hold on the enemy: 1 it goes in, -1 it comes out, by halves when only the sure distance
        /// or only the longer one does.
        /// </summary>
        public static float Change(bool insideNow, bool insideNear, bool insideFar) =>
            ((insideNear ? 0.5f : 0f) + (insideFar ? 0.5f : 0f)) - (insideNow ? 1f : 0f);

        /// <summary>One round of an enemy's worth at most either way, however many areas overlap; 0 for an unread danger.</summary>
        public static float Bound(float share) => float.IsNaN(share) ? 0f : Math.Max(-1f, Math.Min(1f, share));
    }
}
