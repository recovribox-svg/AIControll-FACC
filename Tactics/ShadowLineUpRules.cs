using System;
using System.Collections.Generic;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>What one copy of a shadow spell is for, as far as comparing it with the others needs.</summary>
    internal enum ShadowCopyUse : byte { Damage, Control, Other }

    internal struct ShadowCopy
    {
        /// <summary>The copied spell's level on the list the shadow spell copies from.</summary>
        public int Level;
        public ShadowCopyUse Use;
        public bool Area;
        /// <summary>What makes it a different tool among its like: element or condition, shape, save.</summary>
        public int Kind;
    }

    /// <summary>
    /// ★ v1.0.8 review2: which copies of one shadow spell are worth pricing (pure, unit-tested). All are cast from the same slot, at
    /// the same save DC and share of reality, so the copied spell's level tells them apart: a Shadow Evocation is a better
    /// Fireball than it is Burning Hands. Shades copies 72 spells; priced one by one they would cost an Oracle with four such
    /// spells about a third of a second a decision. Cantrips are never worth the slot.
    /// </summary>
    internal static class ShadowLineUpRules
    {
        internal const int AreaDamage = 4, SingleDamage = 3, AreaControl = 4, SingleControl = 3, Others = 4;

        internal static int Places(ShadowCopyUse use, bool area) =>
            use == ShadowCopyUse.Damage ? (area ? AreaDamage : SingleDamage) :
            use == ShadowCopyUse.Control ? (area ? AreaControl : SingleControl) : Others;

        /// <summary>
        /// Marks in <paramref name="kept"/> the copies to price: per use and shape the highest levels, different kinds first. A kind
        /// not yet taken goes before a second copy of one that is, whatever its level: a fire cone beside the cold burst.
        /// </summary>
        internal static void Choose(IReadOnlyList<ShadowCopy> copies, bool[] kept)
        {
            Array.Clear(kept, 0, kept.Length);
            var order = new int[copies.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => copies[a].Level != copies[b].Level ? copies[b].Level.CompareTo(copies[a].Level) : a.CompareTo(b));
            var taken = new Dictionary<(ShadowCopyUse, bool), int>();
            var kinds = new HashSet<(ShadowCopyUse, bool, int)>();
            for (int pass = 0; pass < 2; pass++)
                foreach (int i in order)
                {
                    var copy = copies[i];
                    if (kept[i] || copy.Level <= 0) continue;
                    var group = (copy.Use, copy.Use != ShadowCopyUse.Other && copy.Area);
                    taken.TryGetValue(group, out int count);
                    if (count >= Places(copy.Use, group.Item2)) continue;
                    if (!kinds.Add((group.Item1, group.Item2, copy.Kind)) && pass == 0) continue;
                    kept[i] = true;
                    taken[group] = count + 1;
                }
        }
    }
}
