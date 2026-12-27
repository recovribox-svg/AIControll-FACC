using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>A bonus the recipient already has against one alignment (Protection from Evil's armour class or saves).</summary>
        private struct AlignmentCover
        {
            public EntityFact Fact;
            public AlignmentComponent Alignment;
            public ModifierDescriptor Descriptor;
            public bool Saves;
            public int Value;
        }

        /// <summary>Per recipient, for one frame (cleared with the other appraisal reads).</summary>
        private static readonly Dictionary<string, List<AlignmentCover>> s_AlignmentCover = new Dictionary<string, List<AlignmentCover>>();

        /// <summary>
        /// ★ v1.0.3 (code review, v1.0.2 logs): what a bonus that works only against some effects or creatures adds to what the
        /// recipient has. The game adds it to the roll as an ordinary modifier (ArmorClassBonusAgainstAlignment,
        /// SavingThrowBonusAgainstAlignment, SavingThrowBonusAgainstDescriptor), so the same descriptor does not stack: a ring of
        /// protection's deflection or a cloak's resistance covers Protection from Evil, and Protection from Evil covers
        /// Protection from Chaos against a chaotic evil demon. All of them had counted in full.
        /// <paramref name="whole"/>: the bonus itself; <paramref name="counted"/>: after the share of the enemies it works against.
        /// </summary>
        private static float ConditionalGain(TacticalContext ctx, UnitEntityData ally, StatType stat, BuffPart p, float whole, float counted)
        {
            if (!(whole > 0f) || !(counted > 0f)) return counted;
            float free = Increment(ally, stat, p, whole);   // against what always applies
            if (!(free > 0f)) return 0f;
            float share = counted / whole;
            if (!p.AgainstAlignment.HasValue || ctx?.Enemies == null || ctx.Enemies.Count == 0) return free * share;
            try
            {
                if (ModifierDescriptorHelper.IsStackable(p.Descriptor)) return counted;
                float sum = 0f;
                int matching = 0;
                foreach (var enemy in ctx.Enemies)
                {
                    var alignment = enemy.Descriptor.Alignment.ValueRaw;
                    if (!alignment.HasComponent(p.AgainstAlignment.Value)) continue;
                    matching++;
                    sum += Math.Min(free, Math.Max(0f, whole - CoverAgainst(ally, stat != StatType.AC, p, alignment)));
                }
                return matching == 0 ? 0f : sum / matching * share;
            }
            catch
            {
                return free * share;
            }
        }

        /// <summary>The largest bonus of the part's descriptor the recipient has against an enemy of this alignment, from another
        /// buff (the same buff cast again is the stacking rule's question).</summary>
        private static int CoverAgainst(UnitEntityData ally, bool saves, BuffPart p, Alignment enemy)
        {
            int best = 0;
            foreach (var cover in AlignmentCoversOf(ally))
                if (cover.Saves == saves && cover.Descriptor == p.Descriptor && cover.Value > best && enemy.HasComponent(cover.Alignment) &&
                    cover.Fact != s_AppraiseWithout && cover.Fact.Blueprint != p.Owner)
                    best = cover.Value;
            return best;
        }

        private static List<AlignmentCover> AlignmentCoversOf(UnitEntityData ally)
        {
            if (s_AlignmentCover.TryGetValue(ally.UniqueId, out var covers)) return covers;
            covers = new List<AlignmentCover>();
            foreach (var fact in ally.Facts.List)
            {
                if (fact == null || !fact.Active || fact.Blueprint == null) continue;
                foreach (var component in fact.Blueprint.ComponentsArray)
                {
                    if (component is ArmorClassBonusAgainstAlignment ac)
                        covers.Add(new AlignmentCover { Fact = fact, Alignment = ac.alignment, Descriptor = ac.Descriptor, Value = ac.Value + (ac.Bonus?.Calculate(fact.MaybeContext) ?? 0) });
                    else if (component is SavingThrowBonusAgainstAlignment save)
                        covers.Add(new AlignmentCover { Fact = fact, Saves = true, Alignment = save.Alignment, Descriptor = save.Descriptor, Value = save.Value + (save.Bonus?.Calculate(fact.MaybeContext) ?? 0) });
                }
            }
            s_AlignmentCover[ally.UniqueId] = covers;
            return covers;
        }
    }
}
