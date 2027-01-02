namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.80 review2 (author request): where a heal comes from. Healing a party member in combat, an AI-driven unit uses
    /// its spells first, its abilities second, its potions third, its scrolls fourth and its wands last. Earlier sources come
    /// back with a rest; later ones are used up. Other used-up items go with potions; items whose uses return with a rest go
    /// with abilities.
    /// </summary>
    public enum HealSource : byte
    {
        Spell = 0,
        Ability = 1,
        Potion = 2,
        Scroll = 3,
        Wand = 4
    }

    /// <summary>
    /// ★ v0.5.80 review2 (author request): the order of heal sources for one recipient (pure, unit-tested). Among the heals a
    /// unit can give one recipient now, the earliest source whose best heal is worth at least <see cref="ComparableShare"/> of
    /// the best heal of any source is used: later sources wait, and the chosen one is ranked as that best heal. A source worth
    /// less than half of it is no comparable heal (a Cure Light Wounds slot against a dying ally and a Cure Critical potion),
    /// so the later one stays.
    /// </summary>
    public static class HealOrderRules
    {
        public const float ComparableShare = 0.5f;

        public const int SourceCount = 5;

        /// <summary>
        /// The source to heal from: the index into <paramref name="bestBySource"/> (indexed by <see cref="HealSource"/>), or -1
        /// when no source has a heal worth anything. A value of 0 or less (or NaN) means "no heal from that source".
        /// </summary>
        public static int ChosenSource(float[] bestBySource)
        {
            if (bestBySource == null) return -1;
            float best = 0f;
            foreach (float v in bestBySource)
                if (v > best) best = v;
            if (!(best > 0f)) return -1;
            for (int s = 0; s < bestBySource.Length; s++)
                if (bestBySource[s] > 0f && bestBySource[s] >= best * ComparableShare) return s;
            return -1;
        }

        /// <summary>
        /// ★ v1.0.8 release: a heal for someone this hurt (or down) goes before a free or swift action worth less (real time).
        /// </summary>
        public static bool UrgentBeforeQuick(float recipientHpRatio, float healValue, float quickValue) =>
            recipientHpRatio < RealTimePacing.CriticalAllyHpRatio && healValue > quickValue;

        /// <summary>The source's name in the decision log.</summary>
        public static string Name(HealSource source)
        {
            switch (source)
            {
                case HealSource.Spell: return "spell";
                case HealSource.Ability: return "ability";
                case HealSource.Potion: return "potion";
                case HealSource.Scroll: return "scroll";
                default: return "wand";
            }
        }
    }
}
