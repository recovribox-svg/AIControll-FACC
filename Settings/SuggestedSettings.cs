using System;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Class.Kineticist;
using Kingmaker.UnitLogic.FactLogic;

namespace CompanionAI_Pathfinder.Settings
{
    /// <summary>
    /// ★ v0.3.70 features review (issue #115): reads a character's build for <see cref="SuggestedSettingsRules"/> and applies
    /// the suggestion - automatically to a character AI Control sees for the first time (never over saved choices), or on the
    /// player's request from the settings panel (one character or the whole party).
    /// </summary>
    internal static class SuggestedSettings
    {
        private const string PowerAttack = "9972f33f977fc724c838e59641b2fca5";
        private const string MonkClass = "e8f21e5b58e0569468e420ebea456124";

        /// <summary>★ v1.0.3 review5: feats taken only to strike with bare hands: Dragon, Pummeling and Shaitan Style. Crane Style is
        /// a defence that casters take too.</summary>
        private static bool IsUnarmedStyle(string guid) =>
            guid == "87ec6541cddfa394ab540dd13399d319" || guid == "c36562b8e7ae12d408487ba8b532d966" || guid == "c5e2aa13b1b6470d8ec70a962ddabdbd";

        private static bool IsControlSchool(SpellSchool school) =>
            school == SpellSchool.Conjuration ||
            school == SpellSchool.Enchantment ||
            school == SpellSchool.Illusion ||
            school == SpellSchool.Transmutation;

        /// <summary>A feat or mythic ability the player picked (Augment Summoning, Ascendant Summons), not a racial or class
        /// feature every character of that race or class gets.</summary>
        private static bool IsChosenFeat(Kingmaker.Blueprints.Classes.BlueprintFeature bp)
        {
            var groups = bp?.Groups;
            if (groups == null) return false;
            foreach (var g in groups)
                if (g == Kingmaker.Blueprints.Classes.FeatureGroup.Feat || g == Kingmaker.Blueprints.Classes.FeatureGroup.MythicFeat ||
                    g == Kingmaker.Blueprints.Classes.FeatureGroup.MythicAbility || g == Kingmaker.Blueprints.Classes.FeatureGroup.WizardFeat)
                    return true;
            return false;
        }

        internal static SuggestedSettingsRules.BuildFacts Read(UnitEntityData unit)
        {
            var f = new SuggestedSettingsRules.BuildFacts();
            if (unit?.Descriptor == null) return f;
            try
            {
                var weapon = unit.GetFirstWeapon();
                f.RangedWeapon = weapon?.Blueprint?.IsRanged ?? false;
                f.Shield = unit.Body?.SecondaryHand?.MaybeShield != null;
                int level = Math.Max(1, unit.Descriptor.Progression?.CharacterLevel ?? 1);
                foreach (var book in unit.Descriptor.Spellbooks)
                {
                    if (book?.Blueprint == null) continue;
                    // The character's main progression: its caster level at least half its character level.
                    if (book.CasterLevel * 2 < level) continue;
                    if (book.Blueprint.MaxSpellLevel >= 9)
                    {
                        f.FullCaster = true;
                        f.Divine |= !book.Blueprint.IsArcane;
                    }
                    else if (book.Blueprint.MaxSpellLevel >= 6)
                    {
                        f.PartCaster = true;
                    }
                }
                var category = weapon?.Blueprint?.Category;
                // ★ v1.0.3 review5: a full caster built to strike with bare hands. One or two monk levels are the usual dip for
                // armour class and saves and say nothing; four of them, or an unarmed style feat, do (Weapon Focus counts below).
                bool bareHands = weapon?.Blueprint != null && weapon.Blueprint.IsUnarmed;
                if (bareHands && unit.Descriptor.Progression?.Classes != null)
                    foreach (var data in unit.Descriptor.Progression.Classes)
                        if (data?.CharacterClass != null && data.CharacterClass.AssetGuidThreadSafe == MonkClass)
                            f.WeaponFeats |= SuggestedSettingsRules.TrainedBareHands(data.Level);
                var features = unit.Descriptor.Progression?.Features?.Enumerable;
                if (features != null)
                    foreach (var feature in features)
                    {
                        var bp = feature?.Blueprint;
                        if (bp == null) continue;
                        // ★ v1.0.3: Power Attack with a melee weapon in hand. Of AutoLevelUpPro's twelve full-caster builds only the two
                        // that fight in melee take it (the greataxe Angel Oracle and the Eldritch Knight Lich).
                        if (!f.RangedWeapon && bp.AssetGuidThreadSafe == PowerAttack) f.WeaponFeats = true;
                        if (bareHands && IsUnarmedStyle(bp.AssetGuidThreadSafe)) f.WeaponFeats = true;
                        if (!f.WeaponFeats &&
                            (bp.GetComponent<AttackStatReplacement>() != null ||
                             category.HasValue && bp.GetComponent<WeaponFocusParametrized>() != null &&
                             feature.Param?.WeaponCategory == category))
                        {
                            f.WeaponFeats = true;
                        }
                        if (!f.ControlOrSummonFocus)
                        {
                            // ★ v0.7.0 review: a focus is a feat the player chose. Kitsune and Gnome Magic, a tiefling
                            // heritage (IncreaseSpellSchoolDC, group Racial) and the Abyssal and Celestial bloodline
                            // arcanas (OnSpawnBuff, class features every such sorcerer gets) made any kitsune or gnome
                            // wizard and every Abyssal or Celestial sorcerer a Controller.
                            var paramSchool = feature.Param?.SpellSchool;
                            var schoolDc = bp.GetComponent<IncreaseSpellSchoolDC>();
                            bool chosen = IsChosenFeat(bp);
                            if ((bp.GetComponent<SpellFocusParametrized>() != null && paramSchool.HasValue && IsControlSchool(paramSchool.Value)) ||
                                (chosen && schoolDc != null && schoolDc.BonusDC > 0 && IsControlSchool(schoolDc.School)) ||
                                (chosen && bp.GetComponent<OnSpawnBuff>() != null))
                            {
                                f.ControlOrSummonFocus = true;
                            }
                        }
                        if (f.WeaponFeats && f.ControlOrSummonFocus) break;
                    }
                f.BlastKineticist = unit.Get<UnitPartKineticist>() != null &&
                    (weapon?.Blueprint == null || Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<WeaponKineticBlade>(weapon.Blueprint) == null) &&
                    !f.RangedWeapon;
            }
            catch (Exception ex) { Main.Verbose($"[Settings] build of {unit.CharacterName}: {ex.Message}"); }
            return f;
        }

        internal static SuggestedSettingsRules.Suggestion For(UnitEntityData unit) => SuggestedSettingsRules.Suggest(Read(unit));

        /// <summary>Sets <paramref name="settings"/>' role and range from <paramref name="unit"/>'s build; returns the reason.</summary>
        internal static string Apply(UnitEntityData unit, CharacterSettings settings)
        {
            var s = For(unit);
            settings.Role = s.Role;
            settings.RangePreference = s.Range;
            settings.SuggestionPending = false;
            return s.Why;
        }

        /// <summary>A character's settings made in this session get the suggestion once, the first time its unit is at hand.</summary>
        internal static void EnsureApplied(UnitEntityData unit, CharacterSettings settings)
        {
            if (settings == null || !settings.SuggestionPending || unit?.Descriptor == null) return;
            try
            {
                string why = Apply(unit, settings);
                Main.Log($"[Settings] {unit.CharacterName}: role {settings.Role}, range {settings.RangePreference} suggested from its build ({why})");
                ModSettings.Save();
            }
            catch (Exception ex)
            {
                settings.SuggestionPending = false;
                Main.Verbose($"[Settings] suggestion for {unit.CharacterName}: {ex.Message}");
            }
        }
    }
}
