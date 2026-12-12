// ★ v1.0.2: pure rules of the buff immunities two installed mods add (linked into CompanionAI.Tests). They mirror the mods'
// own IsImmune / ShouldRefuse logic, as read from TabletopTweaks-Core and IsekaiMod; the game side (ModdedBuffImmunity.cs)
// reads the component fields and the actors and passes them in.
namespace CompanionAI_Pathfinder.Tactics
{
    public static class ModdedImmunityRules
    {
        /// <summary>
        /// TabletopTweaks-Core BuffDescriptorImmunityAgainstAlignment and SpellImmunityToSpellDescriptorAgainstAlignment
        /// (OnEventAboutToTrigger(RuleCanApplyBuff) -> IsImmune): refused when the caster does not pierce resistances, the
        /// immunity's descriptors (<paramref name="immuneTo"/>; for the buff variant less those the owner's
        /// UnitPartIgnoreBuffDescriptorImmunity lists) meet the buff context's (<paramref name="effect"/>), the ignore
        /// feature and the fact check pass, and either the caster's alignment has the component or the effect carries its
        /// alignment descriptor (<paramref name="effectHasAlignmentDescriptor"/>).
        /// </summary>
        public static bool AgainstAlignmentRefuses(long immuneTo, long effect, bool casterPierces, bool hasCaster,
            bool casterHasIgnoreFeature, bool checkFact, bool casterHasCheckedFact, bool casterAlignmentMatches,
            bool effectHasAlignmentDescriptor)
        {
            if (casterPierces) return false;
            if ((immuneTo & effect) == 0) return false;
            if (hasCaster && casterHasIgnoreFeature) return false;
            if (checkFact && !(hasCaster && casterHasCheckedFact)) return false;
            return (hasCaster && casterAlignmentMatches) || effectHasAlignmentDescriptor;
        }

        /// <summary>
        /// IsekaiMod HostileBuffDescriptorImmunity.ShouldRefuse: refused when the descriptors meet and there is no caster, or
        /// the caster is hostile to the owner and does not pierce resistances; never from a friendly caster.
        /// </summary>
        public static bool HostileRefuses(long immuneTo, long effect, bool hasCaster, bool casterIsHostile, bool casterPierces)
        {
            if ((immuneTo & effect) == 0) return false;
            if (!hasCaster) return true;
            return casterIsHostile && !casterPierces;
        }
    }
}
