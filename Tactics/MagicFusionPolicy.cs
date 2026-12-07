using System;
using CompanionAI_Pathfinder.Settings;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.7.0: per-character "Magic Fusion only (offensive spells)" policy, shared by TB and RT modes.
    /// Restricts unfused, non-held-charge spellbook casts that deal damage, control, debuff, or offensively dispel enemies,
    /// while leaving ally buffs/heals/cleanses/dispels, dominated-ally rescues, summons, items, weapons, and non-spell
    /// abilities unaffected.
    /// </summary>
    public static class MagicFusionPolicy
    {
        public static bool IsActive(CharacterSettings settings) => settings?.MagicFusionOnly == true;

        public static bool IsActive(UnitEntityData unit) => IsActive(PureMagePolicy.SettingsFor(unit));

        /// <summary>
        /// True when the unit has a Magic Fusion spellbook (<see cref="MagicHackSpellbookComponent"/>) or already
        /// knows at least one custom fused spell (<see cref="AbilityData.MagicHackData"/>).
        /// </summary>
        public static bool HasMagicFusionCapability(UnitEntityData unit)
        {
            if (unit?.Spellbooks == null) return false;
            foreach (var book in unit.Spellbooks)
            {
                if (book == null) continue;
                try
                {
                    if (book.Blueprint?.GetComponent<MagicHackSpellbookComponent>() != null) return true;
                }
                catch { }
                try
                {
                    foreach (var custom in book.GetAllCustomSpells())
                        if (custom?.MagicHackData != null) return true;
                }
                catch { }
            }
            return false;
        }

        internal static bool WithholdBeforeEvaluation(CharacterSettings settings, AbilityData ability, AbilityProfile profile)
        {
            if (settings?.MagicFusionOnly != true || ability == null || profile == null) return false;
            var targeting = ability.GetDeliverBlueprint() ?? ability.Blueprint;
            bool hasOffensiveEffect = profile.DealsDamage || profile.HarmfulEffects ||
                                      profile.ControlStrength != ControlStrength.None || profile.Maneuvers.Count > 0 ||
                                      profile.IsWeaponAttack || profile.RandomizedOutcomes.Count > 0 || profile.Pit != null ||
                                      (profile.TargetBuffs.Count > 0 && AbilityProfile.AimsAtEnemiesOnly(targeting));
            bool hasHelpfulPotential = profile.HelpfulToAllies || profile.Heals.Count > 0 || profile.CasterHeals.Count > 0 ||
                                       profile.CasterBuffs.Count > 0 || profile.Summons || profile.Dispels ||
                                       profile.RemovesAnything || profile.RestoresStatsOrLevels || profile.Enchants ||
                                       profile.Extensions.Count > 0 || profile.Auras.Count > 0 ||
                                       profile.TeleportDelivery != null || profile.GrantsChoices.Count > 0;
            return MagicFusionRules.WithholdBeforeEvaluation(
                magicFusionOnly: true,
                hasSpellbook: ability.Spellbook != null,
                fromItem: ability.SourceItem != null,
                isFusion: ability.MagicHackData != null,
                isHeldTouch: ability.StickyTouch != null,
                hasOffensiveEffect: hasOffensiveEffect,
                hasHelpfulPotential: hasHelpfulPotential);
        }

        internal static bool WithholdScoredTarget(
            CharacterSettings settings,
            UnitEntityData unit,
            AbilityData ability,
            AbilityProfile profile,
            UnitEntityData target,
            bool targetIsTurnedAlly,
            string why)
        {
            if (settings?.MagicFusionOnly != true || ability == null) return false;
            bool isOffensiveReason = MagicFusionRules.HasOffensiveReason(why);
            bool targetsHostileEnemy = SafeIsEnemy(unit, target) && !targetIsTurnedAlly;
            bool dispelsOrRemoves = profile != null && (profile.Dispels || profile.RemovesBuffs);
            bool freesTurnedAlly = targetIsTurnedAlly || MagicFusionRules.HasFreeingReason(why);
            bool healsOrBuffsAlly = MagicFusionRules.HasSupportiveReason(why);
            return MagicFusionRules.WithholdCandidate(
                magicFusionOnly: true,
                hasSpellbook: ability.Spellbook != null,
                fromItem: ability.SourceItem != null,
                isFusion: ability.MagicHackData != null,
                isHeldTouch: ability.StickyTouch != null,
                isOffensiveReason: isOffensiveReason,
                targetsHostileEnemy: targetsHostileEnemy,
                dispelsOrRemoves: dispelsOrRemoves,
                freesTurnedAlly: freesTurnedAlly,
                healsOrBuffsAlly: healsOrBuffsAlly);
        }

        internal static bool AllowsBookCopy(CharacterSettings settings, AbilityData copy, AbilityProfile copyProfile) =>
            !WithholdBeforeEvaluation(settings, copy, copyProfile);

        internal static bool AllowsIssue(UnitEntityData unit, Candidate candidate)
        {
            var settings = PureMagePolicy.SettingsFor(unit);
            if (!IsActive(settings) || candidate == null || candidate.Kind != CandidateKind.Ability || candidate.Ability == null)
                return true;
            var ability = candidate.Ability;
            if (!MagicFusionRules.IsRestrictedSpellbookCast(true, ability.Spellbook != null, ability.SourceItem != null,
                    ability.MagicHackData != null, ability.StickyTouch != null))
                return true;
            if (candidate.Offensive)
                return false;
            var profile = AbilityProfile.Get(ability);
            if (WithholdBeforeEvaluation(settings, ability, profile))
                return false;
            if (SafeIsEnemy(unit, candidate.Target) && !TacticalEngine.IsTurnedAlly(candidate.Target))
            {
                return !MagicFusionRules.WithholdCandidate(
                    magicFusionOnly: true,
                    hasSpellbook: true,
                    fromItem: false,
                    isFusion: false,
                    isHeldTouch: false,
                    isOffensiveReason: false,
                    targetsHostileEnemy: true,
                    dispelsOrRemoves: profile != null && (profile.Dispels || profile.RemovesBuffs),
                    freesTurnedAlly: false,
                    healsOrBuffsAlly: candidate.PureBuff);
            }
            return true;
        }

        private static bool SafeIsEnemy(UnitEntityData unit, UnitEntityData target)
        {
            if (unit == null || target == null) return false;
            try { return unit.IsEnemy(target); }
            catch { return false; }
        }
    }
}
