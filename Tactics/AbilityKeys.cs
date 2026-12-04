using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.6.0 review4 (Claude): the key for caches that hold what one cast of an ability computes (its parameters, a
    /// damage, condition or spell-resistance context). The game's <c>AbilityData.Equals</c> (and its <c>==</c>) leaves out
    /// <c>MagicHackData</c>, so two Magic Deceiver fusions of the same level - one holder blueprint, one spellbook slot -
    /// compare equal although their school, descriptor, save, delivery and payloads differ: <c>AbilityData.SpellSchool</c>
    /// and <c>SpellDescriptor</c> read the fusion, and Spell Focus (<c>IncreaseSpellSchoolDC</c>) reads
    /// <c>evt.AbilityData.SpellSchool</c> in <c>RuleCalculateAbilityParams</c>, so even the DC can differ. These keys add
    /// the game's own fusion test (<c>MagicHackData.IsSameHack</c>, plus the extra area it leaves out) and the potion
    /// hand-over flag (in the game's hash, not in its equality). Value-equal ordinary abilities still share an entry,
    /// as the caches intend.
    /// </summary>
    public sealed class SameCast : IEqualityComparer<AbilityData>
    {
        public static readonly SameCast Instance = new SameCast();

        public bool Equals(AbilityData left, AbilityData right)
        {
            if (ReferenceEquals(left, right)) return true;
            if ((object)left == null || (object)right == null) return false;
            return left.Equals((object)right) && left.PotionForOther == right.PotionForOther &&
                   SameHack(left.MagicHackData, right.MagicHackData);
        }

        public int GetHashCode(AbilityData ability) => (object)ability == null ? 0 : ability.GetHashCode();

        internal static bool SameHack(MagicHackData left, MagicHackData right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return left.IsSameHack(right) && left.AdditionalAoeBlueprint == right.AdditionalAoeBlueprint;
        }
    }

    /// <summary>Reference identity for caches that must keep each ability object apart (boost and cost quotes).</summary>
    public sealed class AbilityIdentity : IEqualityComparer<AbilityData>
    {
        public static readonly AbilityIdentity Instance = new AbilityIdentity();
        public bool Equals(AbilityData left, AbilityData right) => ReferenceEquals(left, right);
        public int GetHashCode(AbilityData ability) => RuntimeHelpers.GetHashCode(ability);
    }
}
