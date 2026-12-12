using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    // ★ v1.0.2: the buff immunities TabletopTweaks-Core and IsekaiMod add, as their own code decides them.
    public class ModdedImmunityRulesTests
    {
        private const long Poison = 0x100, Fear = 0x40, Evil = 1L << 30;

        [Theory]
        // immuneTo, effect, pierces, hasCaster, ignoreFeat, checkFact, checkedFact, alignmentMatch, effectAlignment, expected
        [InlineData(Poison, Poison, false, true, false, false, false, true, false, true)]    // evil caster, poison: refused
        [InlineData(Poison, Poison, false, true, false, false, false, false, false, false)]  // caster of another alignment
        [InlineData(Poison, Poison | Evil, false, true, false, false, false, false, true, true)] // the effect carries the alignment
        [InlineData(Poison, Fear, false, true, false, false, false, true, false, false)]     // descriptors do not meet
        [InlineData(Poison, Poison, true, true, false, false, false, true, false, false)]    // the caster pierces resistances
        [InlineData(Poison, Poison, false, true, true, false, false, true, false, false)]    // the caster has the ignore feature
        [InlineData(Poison, Poison, false, true, false, true, false, true, false, false)]    // the checked fact is missing
        [InlineData(Poison, Poison, false, true, false, true, true, true, false, true)]      // the checked fact is there
        [InlineData(Poison, Poison, false, false, false, false, false, false, false, false)] // no caster, no alignment descriptor
        [InlineData(Poison, Poison | Evil, false, false, false, false, false, false, true, true)]
        public void AgainstAlignment_MirrorsTabletopTweaks(long immuneTo, long effect, bool pierces, bool hasCaster, bool ignoreFeat,
            bool checkFact, bool checkedFact, bool alignment, bool effectAlignment, bool expected) =>
            Assert.Equal(expected, ModdedImmunityRules.AgainstAlignmentRefuses(immuneTo, effect, pierces, hasCaster, ignoreFeat,
                                                                               checkFact, checkedFact, alignment, effectAlignment));

        [Theory]
        [InlineData(Poison, Poison, false, false, false, true)]   // no caster: refused
        [InlineData(Poison, Poison, true, true, false, true)]     // hostile caster
        [InlineData(Poison, Poison, true, true, true, false)]     // hostile caster piercing resistances
        [InlineData(Poison, Poison, true, false, false, false)]   // a friend's buff goes on
        [InlineData(Poison, Fear, false, false, false, false)]    // descriptors do not meet
        public void Hostile_MirrorsIsekai(long immuneTo, long effect, bool hasCaster, bool hostile, bool pierces, bool expected) =>
            Assert.Equal(expected, ModdedImmunityRules.HostileRefuses(immuneTo, effect, hasCaster, hostile, pierces));
    }
}
