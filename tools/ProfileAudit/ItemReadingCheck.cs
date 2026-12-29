using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Assets.UnitLogic.Mechanics.Actions;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Controllers;
using Kingmaker.Corruption;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Items;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Conditions;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Parts;

namespace ProfileAudit
{
    /// <summary>
    /// Item reading programme (docs/ITEM_READING_PLAN.md): tracks usable items, equipment use powers,
    /// feature-granted weapon powers, keeps-unread mechanisms, and per-slice worklist progress under the live item rule.
    /// </summary>
    internal static class ItemReadingCheck
    {
        private const BindingFlags AllFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly FieldInfo EquipmentAbilityRefField = FindField(typeof(BlueprintItemEquipment), "m_Ability");
        private static readonly FieldInfo WeaponEnchantmentsField = FindField(typeof(BlueprintItemWeapon), "m_Enchantments");
        private static readonly FieldInfo RandomActionsField = typeof(ContextActionRandomize).GetField("m_Actions", AllFlags);
        private static readonly FieldInfo RandomBranchActionField = RandomActionsField?.FieldType.GetElementType()?.GetField("Action", AllFlags);

        private static FieldInfo FindField(Type type, string name)
        {
            for (; type != null; type = type.BaseType)
            {
                var f = type.GetField(name, AllFlags | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>
        /// Evaluates an item's ability using the item scoring rule (TacticalEngine.BuffQuality with item = true),
        /// expanding AbilityVariants and AbilityShadowSpell conversions as AbilityDiscovery.Gather does.
        /// Never reads by item name or GUID.
        /// </summary>
        internal static string ResolveItemVerdict(BlueprintAbility ability, Dictionary<BlueprintAbility, string> cache) =>
            ResolveItemVerdict(ability, cache, new HashSet<BlueprintAbility>());

        private static string ResolveItemVerdict(BlueprintAbility ability, Dictionary<BlueprintAbility, string> cache,
                                                 HashSet<BlueprintAbility> visiting)
        {
            if (ability == null) return "no combat action";
            if (cache != null && cache.TryGetValue(ability, out string cached)) return cached;
            if (!visiting.Add(ability)) return "nothing: cyclic variant/conversion";

            string verdict;
            try
            {
                if (ability.HasVariants)
                {
                    var variantsComp = ability.GetComponent<AbilityVariants>();
                    var variants = variantsComp != null
                        ? variantsComp.Variants.Where(v => v != null).Distinct().ToList()
                        : null;
                    if (variants != null && variants.Count > 0)
                    {
                        int vRead = 0, vGuessed = 0, vUnread = 0;
                        foreach (var v in variants)
                        {
                            string vv = ResolveItemVerdict(v, cache, visiting);
                            if (IsReadVerdict(vv)) vRead++;
                            else if (IsGuessedVerdict(vv)) vGuessed++;
                            else vUnread++;
                        }
                        verdict = vRead > 0
                            ? $"valued: variants ({vRead} read, {vGuessed} guessed, {vUnread} unread of {variants.Count})"
                            : vGuessed > 0
                                ? $"GUESSED: variants ({vGuessed} guessed, {vUnread} unread of {variants.Count})"
                                : $"nothing: variants ({vUnread} unread of {variants.Count})";
                        if (cache != null) cache[ability] = verdict;
                        return verdict;
                    }
                }

                var shadow = ability.GetComponent<AbilityShadowSpell>();
                if (shadow != null)
                {
                    var conversions = ShadowConversions(shadow);
                    if (conversions.Count == 0)
                    {
                        verdict = "nothing: shadow spell list unresolved or empty";
                    }
                    else
                    {
                        int cRead = 0, cGuessed = 0, cUnread = 0;
                        foreach (var c in conversions)
                        {
                            string cv = ResolveItemVerdict(c, cache, visiting);
                            if (IsReadVerdict(cv)) cRead++;
                            else if (IsGuessedVerdict(cv)) cGuessed++;
                            else cUnread++;
                        }
                        verdict = cRead > 0
                            ? $"valued: shadow conversions ({cRead} read, {cGuessed} guessed, {cUnread} unread of {conversions.Count})"
                            : cGuessed > 0
                                ? $"GUESSED: shadow conversions ({cGuessed} guessed, {cUnread} unread of {conversions.Count})"
                                : $"nothing: shadow conversions ({cUnread} unread of {conversions.Count})";
                    }
                    if (cache != null) cache[ability] = verdict;
                    return verdict;
                }

                verdict = Audit.VerdictOf(ability, isItem: true).Verdict ?? "nothing: no verdict";
                if (cache != null) cache[ability] = verdict;
                return verdict;
            }
            finally
            {
                visiting.Remove(ability);
            }
        }

        internal static bool IsReadVerdict(string verdict) =>
            verdict != null && verdict.StartsWith("valued:", StringComparison.Ordinal);

        internal static bool IsGuessedVerdict(string verdict) =>
            verdict != null && verdict.StartsWith("GUESSED:", StringComparison.Ordinal);

        private static List<BlueprintAbility> ShadowConversions(AbilityShadowSpell shadow)
        {
            var result = new List<BlueprintAbility>();
            var seen = new HashSet<BlueprintAbility>();
            BlueprintSpellList list = null;
            try { list = shadow.SpellList?.Get(); } catch { }
            if (list?.SpellsByLevel == null) return result;
            foreach (var bucket in list.SpellsByLevel)
            {
                if (bucket == null || bucket.SpellLevel < 1 || bucket.SpellLevel > shadow.MaxSpellLevel) continue;
                var spells = bucket.Spells;
                if (spells == null) continue;
                foreach (var spell in spells)
                {
                    if (spell == null) continue;
                    var spellComp = spell.GetComponent<SpellComponent>();
                    var school = spellComp != null ? spellComp.School : spell.School;
                    if (!shadow.AnySchool && school != shadow.School) continue;
                    if (seen.Add(spell)) result.Add(spell);
                }
            }
            return result;
        }

        private static bool HasNonEmptyAbilityRef(BlueprintItemEquipment item)
        {
            if (item == null || EquipmentAbilityRefField == null) return false;
            try
            {
                var r = EquipmentAbilityRefField.GetValue(item) as BlueprintReferenceBase;
                return r != null && r.Guid != BlueprintGuid.Empty;
            }
            catch { return false; }
        }

        /// <summary>
        /// Identifies items that must remain unread/unspent on purpose, strictly by component type and action graph
        /// (never by item name or GUID). Returns null when the item does not match a keep-unread mechanism.
        /// </summary>
        private const string ShapelessArea = "only a lasting area the game has no shape for";

        internal static string KeepUnreadMechanism(BlueprintItemEquipment item, BlueprintAbility ability)
        {
            if (ability == null)
                return HasNonEmptyAbilityRef(item) ? "dangling missing ability ref" : null;
            return KeepUnreadMechanism(item, ability, new HashSet<BlueprintAbility>());
        }

        private static string KeepUnreadMechanism(BlueprintItemEquipment item, BlueprintAbility ability,
                                                  HashSet<BlueprintAbility> visiting)
        {
            if (ability == null || !visiting.Add(ability)) return null;
            try
            {
                if (ability.HasVariants)
                {
                    var variantsComp = ability.GetComponent<AbilityVariants>();
                    var variants = variantsComp != null
                        ? variantsComp.Variants.Where(v => v != null).Distinct().ToList()
                        : null;
                    if (variants == null || variants.Count == 0) return null;
                    var reasons = new List<string>();
                    foreach (var v in variants)
                    {
                        var vr = KeepUnreadMechanism(item, v, visiting);
                        if (vr == null) return null;
                        if (!reasons.Contains(vr)) reasons.Add(vr);
                    }
                    return string.Join(" + ", reasons);
                }

                if (ability.GetComponent<AbilityRestoreSpellSlot>() != null)
                    return "spell-slot restore (AbilityRestoreSpellSlot)";

                bool hasAddFeature = false;
                bool hasDecreaseCorruption = false;
                bool hasResetAlignment = false;
                bool hasGainExp = false;
                bool hasDealDamage = false;
                bool hasRandomize = false;
                bool hasNonBuffMechanicalAction = false;
                bool hasShapelessArea = false;
                var appliedBuffs = new List<BlueprintBuff>();

                void WalkActions(ActionList list)
                {
                    if (list?.Actions == null) return;
                    foreach (var action in list.Actions)
                        WalkAction(action);
                }

                void WalkAction(GameAction action)
                {
                    if (action == null) return;
                    if (action is ContextActionAddFeature) { hasAddFeature = true; return; }
                    if (action is DecreaseCorruptionLevelAction) { hasDecreaseCorruption = true; return; }
                    if (action is ContextActionResetAlignment) { hasResetAlignment = true; return; }
                    if (action is GainExp) { hasGainExp = true; return; }
                    if (action is ContextActionDealDamage) hasDealDamage = true;

                    if (action is Conditional cond)
                    {
                        WalkActions(cond.IfTrue);
                        WalkActions(cond.IfFalse);
                        return;
                    }
                    if (action is ContextActionConditionalSaved saved)
                    {
                        WalkActions(saved.Succeed);
                        WalkActions(saved.Failed);
                        return;
                    }
                    if (action is ContextActionRandomize rand)
                    {
                        hasRandomize = true;
                        if (RandomActionsField?.GetValue(rand) is Array branches && RandomBranchActionField != null)
                            foreach (var branch in branches)
                                if (branch != null) WalkActions(RandomBranchActionField.GetValue(branch) as ActionList);
                        return;
                    }
                    if (action is ContextActionOnContextCaster onCaster)
                    {
                        WalkActions(onCaster.Actions);
                        return;
                    }
                    if (action is ContextActionsOnPet onPet)
                    {
                        WalkActions(onPet.Actions);
                        return;
                    }
                    if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSpawnAreaEffect spawn &&
                        !CompanionAI_Pathfinder.Tactics.AreaEntry.CanHoldUnits(spawn.AreaEffect)) { hasShapelessArea = true; return; }
                    if (action is ContextActionApplyBuff apply)
                    {
                        if (apply.Buff != null) appliedBuffs.Add(apply.Buff);
                        return;
                    }
                    if (!(action is ContextActionSpawnFx) && !(action is ContextActionRemoveSelf))
                        hasNonBuffMechanicalAction = true;
                }

                foreach (var run in ability.GetComponents<AbilityEffectRunAction>())
                    WalkActions(run.Actions);

                if (hasAddFeature) return "permanent feature grant (ContextActionAddFeature)";
                if (hasDecreaseCorruption) return "rest/corruption action (DecreaseCorruptionLevelAction)";
                if (hasResetAlignment) return "alignment reset (ContextActionResetAlignment)";
                if (hasShapelessArea && appliedBuffs.Count == 0 && !hasDealDamage && !hasNonBuffMechanicalAction) return ShapelessArea;
                if (hasGainExp) return "experience grant (GainExp)";

                bool selfOnlyNoAoE = !ability.CanTargetPoint && !ability.CanTargetEnemies && !ability.CanTargetFriends &&
                                     ability.CanTargetSelf && ability.GetComponent<AbilityTargetsAround>() == null;

                if (selfOnlyNoAoE && hasDealDamage)
                    return "self-harming drug (self-only + ContextActionDealDamage)";

                if (selfOnlyNoAoE && hasRandomize)
                    return "randomized self/story item (self-only + ContextActionRandomize)";

                if (appliedBuffs.Count > 0 && !hasNonBuffMechanicalAction && !hasDealDamage && !hasRandomize)
                {
                    if (appliedBuffs.All(IsOutOfCombatSkillBuff))
                        return "out-of-combat skill buff";

                    if (item != null && !(item is BlueprintItemEquipmentUsable) && !ability.IsSpell &&
                        appliedBuffs.All(b => (b.ComponentsArray == null || b.ComponentsArray.All(c => c == null))))
                        return "cosmetic/story marker buff (empty equipment buff)";
                }

                return null;
            }
            finally
            {
                visiting.Remove(ability);
            }
        }

        private static bool IsOutOfCombatSkillBuff(BlueprintBuff buff)
        {
            if (buff == null || BuffPartsReader.Read(buff).Parts.Any(p => p.Kind != BuffPartKind.NoCombatValue)) return false;
            bool hasSkillBonus = false;
            foreach (var c in buff.ComponentsArray ?? Array.Empty<BlueprintComponent>())
            {
                if (c == null || c is ContextRankConfig || c is SpellDescriptorComponent || c is UniqueBuff) continue;
                if (c is BuffAllSkillsBonus) { hasSkillBonus = true; continue; }
                if (c is AddStatBonus addStat && IsOutOfCombatSkillStat(addStat.Stat)) { hasSkillBonus = true; continue; }
                if (c is AddContextStatBonus addCtx && IsOutOfCombatSkillStat(addCtx.Stat)) { hasSkillBonus = true; continue; }
                return false;
            }
            return hasSkillBonus;
        }

        private static bool IsOutOfCombatSkillStat(StatType stat)
        {
            switch (stat)
            {
                case StatType.SkillAthletics:
                case StatType.SkillMobility:
                case StatType.SkillThievery:
                case StatType.SkillStealth:
                case StatType.SkillKnowledgeArcana:
                case StatType.SkillKnowledgeWorld:
                case StatType.SkillLoreNature:
                case StatType.SkillLoreReligion:
                case StatType.SkillPerception:
                case StatType.SkillPersuasion:
                case StatType.SkillUseMagicDevice:
                case StatType.CheckIntimidate:
                case StatType.CheckDiplomacy:
                case StatType.CheckBluff:
                    return true;
                default:
                    return false;
            }
        }

        private sealed class TrackedEntry
        {
            internal string Group;
            internal string KindLabel;
            internal string Name;
            internal BlueprintItemEquipment Item;
            internal BlueprintAbility Ability;
            internal string Verdict;
            internal string KeepMechanism;
        }

        private sealed class WorklistSpec
        {
            internal readonly string ItemName;
            internal readonly string Group;
            internal readonly string PathContains;
            internal WorklistSpec(string itemName, string group, string pathContains = null)
            {
                ItemName = itemName;
                Group = group;
                PathContains = pathContains;
            }
        }

        // Slice 0 triaged roster covering all 170 entries from docs/competence/ITEM_READING_INVENTORY.json.
        private static readonly string[] GroupOrder =
        {
            "S0-resolved",
            "S1-misread-attack",
            "S1-drawback",
            "S2-shadow",
            "S2-debuff",
            "S3-shape",
            "S4-hit-crit-defence",
            "later-resurrection",
            "later-movement-exploration",
            "keep-unread"
        };

        private static readonly WorklistSpec[] Worklist =
        {
            // S0-resolved (24): 18 audit-stale items + 6 variant-parent items resolved without supplements
            new WorklistSpec("PotionOfCharisma", "S0-resolved"),
            new WorklistSpec("PotionOfEaglesSplendor", "S0-resolved"),
            new WorklistSpec("PotionOfFoxsCunning", "S0-resolved"),
            new WorklistSpec("PotionOfMagicalVestmentArmor", "S0-resolved"),
            new WorklistSpec("PotionOfMagicalVestmentShield", "S0-resolved"),
            new WorklistSpec("PotionOfOwlsWisdom", "S0-resolved"),
            new WorklistSpec("ScrollOfEaglesSplendor", "S0-resolved"),
            new WorklistSpec("ScrollOfEaglesSplendorMass", "S0-resolved"),
            new WorklistSpec("ScrollOfFoxsCunning", "S0-resolved"),
            new WorklistSpec("ScrollOfFoxsCunningMass", "S0-resolved"),
            new WorklistSpec("ScrollOfMagicalVestmentArmor", "S0-resolved"),
            new WorklistSpec("ScrollOfMagicalVestmentShield", "S0-resolved"),
            new WorklistSpec("ScrollOfOwlsWisdom", "S0-resolved"),
            new WorklistSpec("ScrollOfOwlsWisdomMass", "S0-resolved"),
            new WorklistSpec("WandOfEaglesSplendor", "S0-resolved"),
            new WorklistSpec("WandOfFoxsCunning", "S0-resolved"),
            new WorklistSpec("WandOfFoxsCunning7ChargesCL15", "S0-resolved"),
            new WorklistSpec("WandOfOwlsWisdom", "S0-resolved"),
            new WorklistSpec("RingofMagicDevices", "S0-resolved"),
            new WorklistSpec("RunelordsHatefulRanseur", "S0-resolved"),
            new WorklistSpec("XavornsCrossItem", "S0-resolved"),
            new WorklistSpec("ScrollOfProtectionFromChaosEvilCommunal", "S0-resolved"),
            new WorklistSpec("ScrollOfTidalSurge", "S0-resolved"),
            new WorklistSpec("WandOfDimensionDoor", "S0-resolved"),

            // S1-misread-attack (3)
            new WorklistSpec("DecayingDaggerItem", "S1-misread-attack"),
            new WorklistSpec("NaturesAgonyAbility", "S1-misread-attack"),
            new WorklistSpec("ParalyzingBombItem", "S1-misread-attack"),

            // S1-drawback (2)
            new WorklistSpec("ScrollOfInstantRecovery", "S1-drawback"),
            new WorklistSpec("PotionOfInvincibility", "S1-drawback"),

            // S2-shadow (6): 5 scrolls + DLC5_TangibleShadow equipment use power
            new WorklistSpec("ScrollOfShades", "S2-shadow"),
            new WorklistSpec("ScrollOfShadowConjuration", "S2-shadow"),
            new WorklistSpec("ScrollOfShadowConjurationGreater", "S2-shadow"),
            new WorklistSpec("ScrollOfShadowEvocation", "S2-shadow"),
            new WorklistSpec("ScrollOfShadowEvocationGreater", "S2-shadow"),
            new WorklistSpec("DLC5_TangibleShadow", "S2-shadow"),

            // S2-debuff (15): 14 debuffs + RovagugSpawnCloakItem equipment use power
            new WorklistSpec("Briar", "S2-debuff"),
            new WorklistSpec("ScrollOfCloudkill", "S2-debuff"),
            new WorklistSpec("ScrollOfFaerieFire", "S2-debuff"),
            new WorklistSpec("ScrollOfFester", "S2-debuff"),
            new WorklistSpec("ScrollOfFesterMass", "S2-debuff"),
            new WorklistSpec("ScrollOfGlitterdust", "S2-debuff"),
            new WorklistSpec("ScrollOfJoltingPortent", "S2-debuff"),
            new WorklistSpec("ScrollOfResonatingWord", "S2-debuff"),
            new WorklistSpec("ScrollOfSymbolOfRevelation", "S2-debuff"),
            new WorklistSpec("ScrollOfTouchOfSlime", "S2-debuff"),
            new WorklistSpec("WandOfGlitterdust", "S2-debuff"),
            new WorklistSpec("WandOfInstantEnemyCL13", "S2-debuff"),
            new WorklistSpec("WandOfSymbolOfRevelation", "S2-debuff"),
            new WorklistSpec("WandOfTouchOfSlime", "S2-debuff"),
            new WorklistSpec("RovagugSpawnCloakItem", "S2-debuff"),

            // S3-shape (23): 22 shape-changing + StoicWolfLeathArmorItem equipment use power
            new WorklistSpec("Artifact_TigerArmorItem", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectGorilla", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectGreaterMonkey", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectGreaterRacoon", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectGreaterRaptor", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectMonkey", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectRacoon", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalAspectRaptor", "S3-shape"),
            new WorklistSpec("ScrollOfAnimalShapes", "S3-shape"),
            new WorklistSpec("ScrollOfAspectOfTheStag", "S3-shape"),
            new WorklistSpec("ScrollOfBeastShapeI", "S3-shape"),
            new WorklistSpec("ScrollOfBeastShapeII", "S3-shape"),
            new WorklistSpec("ScrollOfBeastShapeIII", "S3-shape"),
            new WorklistSpec("ScrollOfBeastShapeIVSmilodon", "S3-shape"),
            new WorklistSpec("ScrollOfBeastShapeIVWyvern", "S3-shape"),
            new WorklistSpec("ScrollOfPolymorphAnimal", "S3-shape"),
            new WorklistSpec("ScrollOfPolymorphGreaterSmilodon", "S3-shape"),
            new WorklistSpec("ScrollOfPolymorphGreaterWyvern", "S3-shape"),
            new WorklistSpec("ScrollOfShapechangeShapeSmilodon", "S3-shape"),
            new WorklistSpec("ScrollOfShapechangeShapeWevern", "S3-shape"),
            new WorklistSpec("WandOfBeastShapeI", "S3-shape"),
            new WorklistSpec("WandOfBeastShapeII", "S3-shape"),
            new WorklistSpec("StoicWolfLeathArmorItem", "S3-shape"),

            // S4-hit-crit-defence (34)
            new WorklistSpec("GogglesOfPureSightItem", "S4-hit-crit-defence"),
            new WorklistSpec("KnightsEmblemSunsetShortswordItem", "S4-hit-crit-defence"),
            new WorklistSpec("RingOfFoeFocusItem", "S4-hit-crit-defence"),
            new WorklistSpec("WhiteWindsCloakItem", "S4-hit-crit-defence"),
            new WorklistSpec("DLC5_MinorNightglassItem", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfResourcefulRageItem", "S4-hit-crit-defence"),
            new WorklistSpec("SecretIngredientItem", "S4-hit-crit-defence"),
            new WorklistSpec("PotionOfDisruptingWeapon", "S4-hit-crit-defence"),
            new WorklistSpec("PotionOfLifeKiss", "S4-hit-crit-defence"),
            new WorklistSpec("PotionOfSharpRazor", "S4-hit-crit-defence"),
            new WorklistSpec("PotionOfShieldOfDawn", "S4-hit-crit-defence"),
            new WorklistSpec("PotionOfSwiftDeath", "S4-hit-crit-defence"),
            new WorklistSpec("PotionOfThirdEye", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfBestowGrace", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfBombersEye", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfCaveFangsStalactites", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfCaveFangsStalagmites", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfDisruptingWeapon", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfEffortlessArmor", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfGrace", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfHurricaneBow", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfNaturalRythm", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfProfaneNimbus", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfSacredNimbus", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfSenseVitals", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfShieldOfDawn", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfStrandOfTheTangledKnot", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfTargetedBombAdmixture", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfVampiricShadowShield", "S4-hit-crit-defence", "Artisan"),
            new WorklistSpec("ScrollOfVampiricShadowShield", "S4-hit-crit-defence", "Level5"),
            new WorklistSpec("ScrollOfVeilOfHeaven", "S4-hit-crit-defence"),
            new WorklistSpec("ScrollOfVeilOfPositiveEnergy", "S4-hit-crit-defence"),
            new WorklistSpec("WandOfHurricaneBow", "S4-hit-crit-defence"),
            new WorklistSpec("WandOfSenseVitals", "S4-hit-crit-defence"),

            // later-resurrection (7): 6 resurrection + BladeOfBloodKnightFalcionItem dead-target blast
            new WorklistSpec("SarenraeLifeSourceScalemailItem", "later-resurrection"),
            new WorklistSpec("TerendelevScaleItem", "later-resurrection"),
            new WorklistSpec("PotionOfRaiseDead", "later-resurrection"),
            new WorklistSpec("ScrollOfRaiseAnimalCompanion", "later-resurrection"),
            new WorklistSpec("ScrollOfRaiseDead", "later-resurrection"),
            new WorklistSpec("ScrollOfResurrection", "later-resurrection"),
            new WorklistSpec("BladeOfBloodKnightFalcionItem", "later-resurrection"),

            // later-movement-exploration (15): 14 movement/exploration + RoguesCompanionItem
            new WorklistSpec("StaffofMovement", "later-movement-exploration"),
            new WorklistSpec("DLC5_LiquidShadow", "later-movement-exploration"),
            new WorklistSpec("PotionOfFeatherStep", "later-movement-exploration"),
            new WorklistSpec("ScrollOfDayLight", "later-movement-exploration"),
            new WorklistSpec("ScrollOfExpeditiousRetreat", "later-movement-exploration"),
            new WorklistSpec("ScrollOfFeatherStep", "later-movement-exploration"),
            new WorklistSpec("ScrollOfFeatherStepMass", "later-movement-exploration"),
            new WorklistSpec("ScrollOfFindTraps", "later-movement-exploration"),
            new WorklistSpec("ScrollOfLongstrider", "later-movement-exploration"),
            new WorklistSpec("ScrollOfLongstriderGreater", "later-movement-exploration"),
            new WorklistSpec("ScrollOfWalkThroughSpace", "later-movement-exploration"),
            new WorklistSpec("WandOfExpeditiousRetreat", "later-movement-exploration"),
            new WorklistSpec("WandOfFindTraps", "later-movement-exploration"),
            new WorklistSpec("WandOfMageLight", "later-movement-exploration"),
            new WorklistSpec("RoguesCompanionItem", "later-movement-exploration"),

            // keep-unread (41): 38 original + RobeOfRunes + SignetOfHouseVespertilioItem + BardicheRodOfRazors
            new WorklistSpec("SeelahWeddingShinyRingItem", "keep-unread"),
            new WorklistSpec("BloodyMeatItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerEighthLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerFirstLevelDoubleItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerFirstLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerFithLevelDoubleItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerFithLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerFourthLevelDoubleItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerFourthLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerNinthLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerSecondLevelDoubleItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerSecondLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerSeventhLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerSixthLevelDoubleItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerSixthLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerThirdLevelDoubleItem", "keep-unread"),
            new WorklistSpec("DLC5_PearlOfPowerThirdLevelItem", "keep-unread"),
            new WorklistSpec("DLC5_Storasta_WildFlower", "keep-unread"),
            new WorklistSpec("ElixirMasterpiece", "keep-unread"),
            new WorklistSpec("FlayleafItem", "keep-unread"),
            new WorklistSpec("GrandOwlOfWisdomItem", "keep-unread"),
            new WorklistSpec("LuckyDicesItem", "keep-unread"),
            new WorklistSpec("ManualOfBodilyHealthPlus2", "keep-unread"),
            new WorklistSpec("ManualOfGainfulExercisePlus2", "keep-unread"),
            new WorklistSpec("ManualOfQuicknessOfActionPlus2", "keep-unread"),
            new WorklistSpec("MhakaraccasMaleficManuscriptItem", "keep-unread"),
            new WorklistSpec("PotionOfHumanityItem", "keep-unread"),
            new WorklistSpec("SacredStatuetteItem", "keep-unread"),
            new WorklistSpec("ScrollOfAngelicKnowledgeItem", "keep-unread"),
            new WorklistSpec("ScrollOfAtonement", "keep-unread"),
            new WorklistSpec("ScrollOfDarkLore", "keep-unread"),
            new WorklistSpec("ScrollOfDemonicIntimidationItem", "keep-unread"),
            new WorklistSpec("ScrollOfResourcefulSmiteItem", "keep-unread"),
            new WorklistSpec("ShadowBloodItem", "keep-unread"),
            new WorklistSpec("TomeOfClearThoughtPlus2", "keep-unread"),
            new WorklistSpec("TomeOfLeadershipAndInfluencePlus2", "keep-unread"),
            new WorklistSpec("TomeOfPerfection", "keep-unread"),
            new WorklistSpec("TomeOfUnderstandingPlus2", "keep-unread"),
            new WorklistSpec("RobeOfRunes", "keep-unread"),
            new WorklistSpec("SignetOfHouseVespertilioItem", "keep-unread"),
            new WorklistSpec("BardicheRodOfRazors", "keep-unread")
        };

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int bad = 0;
            try
            {
                var all = blueprints as IList<SimpleBlueprint> ?? blueprints.ToList();
                var cache = new Dictionary<BlueprintAbility, string>();
                var corpus = new List<TrackedEntry>();

                var usables = all.OfType<BlueprintItemEquipmentUsable>()
                    .OrderBy(i => i.name, StringComparer.Ordinal).ThenBy(i => i.AssetGuid.ToString(), StringComparer.Ordinal).ToList();
                foreach (var u in usables)
                {
                    var ab = u.Ability;
                    var verdict = ResolveItemVerdict(ab, cache);
                    string mech = (!IsReadVerdict(verdict) && !IsGuessedVerdict(verdict) && ab != null) || (ab == null && HasNonEmptyAbilityRef(u))
                        ? KeepUnreadMechanism(u, ab) : null;
                    corpus.Add(new TrackedEntry
                    {
                        KindLabel = "Usable " + u.Type,
                        Name = u.name,
                        Item = u,
                        Ability = ab,
                        Verdict = verdict,
                        KeepMechanism = mech
                    });
                }

                var equipUses = all.OfType<BlueprintItemEquipment>()
                    .Where(i => !(i is BlueprintItemEquipmentUsable) && (i.Ability != null || HasNonEmptyAbilityRef(i)))
                    .OrderBy(i => i.name, StringComparer.Ordinal).ThenBy(i => i.AssetGuid.ToString(), StringComparer.Ordinal).ToList();
                foreach (var eq in equipUses)
                {
                    var ab = eq.Ability;
                    var verdict = ResolveItemVerdict(ab, cache);
                    string mech = (!IsReadVerdict(verdict) && !IsGuessedVerdict(verdict)) || ab == null
                        ? KeepUnreadMechanism(eq, ab) : null;
                    corpus.Add(new TrackedEntry
                    {
                        KindLabel = "Equipment use power",
                        Name = eq.name,
                        Item = eq,
                        Ability = ab,
                        Verdict = verdict,
                        KeepMechanism = mech
                    });
                }

                // Feature-granted weapon combat-start abilities: weapon -> enchantment -> AddUnitFeatureEquipment -> CombatStateTrigger -> ContextActionCastSpell
                var featureWeaponAbilities = new HashSet<BlueprintAbility>();
                if (WeaponEnchantmentsField == null) throw new MissingFieldException(typeof(BlueprintItemWeapon).FullName, "m_Enchantments");
                foreach (var w in all.OfType<BlueprintItemWeapon>())
                {
                    if (!(WeaponEnchantmentsField.GetValue(w) is Array refs)) continue;
                    foreach (var elem in refs)
                    {
                        if (!(elem is BlueprintReferenceBase r) || r.Guid == BlueprintGuid.Empty) continue;
                        if (!(ResourcesLibrary.TryGetBlueprint(r.Guid) is BlueprintScriptableObject ench)) continue;
                        foreach (var comp in ench.GetComponents<AddUnitFeatureEquipment>())
                        {
                            var feat = comp?.Feature;
                            if (feat == null) continue;
                            foreach (var trig in feat.GetComponents<CombatStateTrigger>())
                            {
                                var acts = trig?.CombatStartActions?.Actions;
                                if (acts == null) continue;
                                foreach (var cast in acts.OfType<ContextActionCastSpell>())
                                    if (cast.Spell != null) featureWeaponAbilities.Add(cast.Spell);
                            }
                        }
                    }
                }
                foreach (var ab in featureWeaponAbilities.OrderBy(a => a.name, StringComparer.Ordinal))
                {
                    var verdict = ResolveItemVerdict(ab, cache);
                    string mech = !IsReadVerdict(verdict) && !IsGuessedVerdict(verdict) ? KeepUnreadMechanism(null, ab) : null;
                    corpus.Add(new TrackedEntry
                    {
                        KindLabel = "Feature weapon power",
                        Name = ab.name,
                        Item = null,
                        Ability = ab,
                        Verdict = verdict,
                        KeepMechanism = mech
                    });
                }

                // Emit corpus kind summaries
                foreach (var kg in corpus.GroupBy(e => e.KindLabel))
                {
                    int read = 0, guess = 0, zero = 0, kept = 0, noAction = 0;
                    foreach (var e in kg)
                    {
                        if (e.Ability == null && e.KeepMechanism == null) noAction++;
                        else if (e.KeepMechanism != null) kept++;
                        else if (IsReadVerdict(e.Verdict)) read++;
                        else if (IsGuessedVerdict(e.Verdict)) guess++;
                        else zero++;
                    }
                    lines.Add($"ITEM-READING kind {kg.Key}: {read} read, {guess} flat guess, {zero} worth 0, {kept} kept unread, {noAction} no combat action of {kg.Count()}");
                }

                // Match each WorklistSpec to its unique corpus entry
                var usedEntries = new HashSet<TrackedEntry>();
                var byGroup = GroupOrder.ToDictionary(g => g, _ => new List<TrackedEntry>());
                int missingWorklist = 0;
                foreach (var spec in Worklist)
                {
                    TrackedEntry match = null;
                    foreach (var e in corpus)
                    {
                        if (usedEntries.Contains(e)) continue;
                        if (e.Item != null)
                        {
                            if (!string.Equals(e.Item.name, spec.ItemName, StringComparison.Ordinal)) continue;
                            if (spec.PathContains != null)
                            {
                                var path = Audit.Paths.TryGetValue(e.Item, out var p) ? p : "";
                                if (path.IndexOf(spec.PathContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            }
                            match = e;
                            break;
                        }
                        else if (e.Ability != null && string.Equals(e.Ability.name, spec.ItemName, StringComparison.Ordinal))
                        {
                            match = e;
                            break;
                        }
                    }
                    if (match == null)
                    {
                        missingWorklist++;
                        bad++;
                        lines.Add($"ITEM-READING FAILED: missing worklist entry {spec.ItemName} ({spec.Group})");
                        continue;
                    }
                    usedEntries.Add(match);
                    match.Group = spec.Group;
                    byGroup[spec.Group].Add(match);
                }

                // Check for any untracked non-read items outside the 170-entry worklist
                var untracked = new List<TrackedEntry>();
                foreach (var e in corpus)
                {
                    if (usedEntries.Contains(e)) continue;
                    if (e.Ability == null && e.KeepMechanism == null) continue; // ordinary 111 no-combat-action usables
                    if (IsReadVerdict(e.Verdict)) continue;
                    if (e.KeepMechanism == ShapelessArea) continue; // ★ v1.0.4 choices2: the item does nothing in the game
                    untracked.Add(e);
                }
                if (untracked.Count > 0)
                {
                    bad++;
                    foreach (var u in untracked.Take(20))
                        lines.Add($"ITEM-READING FAILED: untracked non-read item {u.KindLabel} {u.Name} -> {u.Ability?.name} ({u.Verdict})");
                }

                // Emit per-group progress and assert Slice 0 guarantees
                int totalRead = 0, totalGuess = 0, totalZero = 0, totalKept = 0;
                foreach (var g in GroupOrder)
                {
                    int read = 0, guess = 0, zero = 0, kept = 0;
                    foreach (var e in byGroup[g])
                    {
                        if (g == "keep-unread")
                        {
                            if (IsReadVerdict(e.Verdict) || IsGuessedVerdict(e.Verdict) || e.KeepMechanism == null)
                            {
                                bad++;
                                lines.Add($"ITEM-READING FAILED: keep-unread item {e.Name} verdict='{e.Verdict}' mech='{e.KeepMechanism ?? "none"}'");
                            }
                            if (e.KeepMechanism != null) kept++;
                            else if (IsReadVerdict(e.Verdict)) read++;
                            else if (IsGuessedVerdict(e.Verdict)) guess++;
                            else zero++;
                        }
                        else
                        {
                            if (e.KeepMechanism != null)
                            {
                                bad++;
                                lines.Add($"ITEM-READING FAILED: non-keep-unread item {e.Name} ({g}) falsely matched KeepUnreadMechanism='{e.KeepMechanism}'");
                            }
                            if (IsReadVerdict(e.Verdict)) read++;
                            else if (IsGuessedVerdict(e.Verdict)) guess++;
                            else zero++;
                        }
                    }
                    totalRead += read; totalGuess += guess; totalZero += zero; totalKept += kept;
                    lines.Add($"ITEM-READING group {g}: {read} read, {guess} flat guess, {zero} worth 0, {kept} kept unread of {byGroup[g].Count}");

                    if (g == "S0-resolved" && read != byGroup[g].Count)
                    {
                        bad++;
                        foreach (var e in byGroup[g].Where(x => !IsReadVerdict(x.Verdict)))
                            lines.Add($"ITEM-READING FAILED: S0-resolved {e.Name} resolved to '{e.Verdict}' instead of valued");
                    }
                    if (g == "S1-misread-attack" && read != byGroup[g].Count)
                    {
                        bad++;
                        foreach (var e in byGroup[g].Where(x => !IsReadVerdict(x.Verdict)))
                            lines.Add($"ITEM-READING FAILED: S1-misread-attack {e.Name} resolved to '{e.Verdict}' instead of valued");
                    }
                    if (g == "S1-drawback" && read != byGroup[g].Count)
                    {
                        bad++;
                        foreach (var e in byGroup[g].Where(x => !IsReadVerdict(x.Verdict)))
                            lines.Add($"ITEM-READING FAILED: S1-drawback {e.Name} resolved to '{e.Verdict}' instead of valued");
                    }
                    if (g == "S2-shadow" && read != byGroup[g].Count)
                    {
                        bad++;
                        foreach (var e in byGroup[g].Where(x => !IsReadVerdict(x.Verdict)))
                            lines.Add($"ITEM-READING FAILED: S2-shadow {e.Name} did not expand read shadow conversions ('{e.Verdict}')");
                    }
                    if (g == "S2-debuff" && read != byGroup[g].Count)
                    {
                        bad++;
                        foreach (var e in byGroup[g].Where(x => !IsReadVerdict(x.Verdict)))
                            lines.Add($"ITEM-READING FAILED: S2-debuff {e.Name} resolved to '{e.Verdict}' instead of valued");
                    }
                }

                // Mechanism breakdown for keep-unread
                var mechSummary = string.Join("; ",
                    byGroup["keep-unread"]
                        .Where(e => e.KeepMechanism != null)
                        .GroupBy(e => e.KeepMechanism)
                        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                        .Select(g => $"{g.Key}={g.Count()}"));
                lines.Add($"ITEM-READING keep-unread mechanisms: {mechSummary}");

                // Ensure no already-valued usable/equipment item matches KeepUnreadMechanism
                foreach (var e in corpus)
                {
                    if (e.Ability != null && IsReadVerdict(e.Verdict) && KeepUnreadMechanism(e.Item, e.Ability) != null)
                    {
                        bad++;
                        lines.Add($"ITEM-READING FAILED: valued item {e.Name} matched KeepUnreadMechanism");
                    }
                }

                int checks = 4; // S0-resolved all read, S2-shadow conversions, keep-unread mechanisms, 0 untracked
                void Check(bool ok, string why)
                {
                    checks++;
                    if (!ok)
                    {
                        bad++;
                        lines.Add("ITEM-READING FAILED: " + why);
                    }
                }

                // Slice 1 + Slice 2 worklist enforcement counts
                checks += 3; // S1-misread-attack (3/3), S1-drawback (2/2), S2-debuff (15/15) enforced above
                var touchOfSlimeItems = byGroup["S2-debuff"]
                    .Where(x => x.Name == "ScrollOfTouchOfSlime" || x.Name == "WandOfTouchOfSlime").ToList();
                Check(touchOfSlimeItems.Count == 2 && touchOfSlimeItems.All(x => x.Verdict == "valued: damage over time"),
                    "ScrollOfTouchOfSlime and WandOfTouchOfSlime resolve as 'valued: damage over time'");

                // --- Slice 1 native IL contracts ---
                var selectIl = BuffSuppressCheck.BodyWithLambdas(typeof(AbilityTargetsAround), "Select");
                Check(selectIl.Any(m => m.DeclaringType == typeof(AbilityTargetsAround) && m.Name == "get_Targets"),
                    "native IL: AbilityTargetsAround.Select reads Targets (Enemy vs Ally vs Any)");

                var execIl = BuffSuppressCheck.BodyWithLambdas(typeof(AbilityExecutionProcess), "ApplyEffect");
                Check(execIl.Any(m => m.DeclaringType == typeof(AbilityEffectMiss) && m.Name == "UseTargetSelector") &&
                      execIl.Any(m => m.DeclaringType == typeof(Kingmaker.UnitLogic.Abilities.Components.Base.AbilityApplyEffect) && m.Name == "Apply") &&
                      execIl.Any(m => m is MethodInfo mi && mi.IsGenericMethod && mi.Name == "GetComponent" &&
                                      mi.GetGenericArguments()[0] == typeof(AbilityEffectMiss)),
                    "native IL: AbilityExecutionProcess.ApplyEffect gates miss branch strictly on AbilityEffectMiss");

                var immunityIl = BuffSuppressCheck.BodyWithLambdas(typeof(CompleteDamageImmunity), "OnEventAboutToTrigger");
                Check(immunityIl.Any(m => m.Name == "AddDecline") &&
                      immunityIl.Any(m => m is ConstructorInfo ci && ci.DeclaringType == typeof(DamageDecline)),
                    "native IL: CompleteDamageImmunity.OnEventAboutToTrigger adds total DamageDecline");

                var healUnitIl = BuffSuppressCheck.BodyWithLambdas(typeof(HealUnit), "RunAction");
                Check(healUnitIl.Any(m => m.DeclaringType == typeof(HealUnit) && m.Name == "ToFullHP") &&
                      healUnitIl.Any(m => m.Name == "get_Damage") &&
                      healUnitIl.Any(m => m is ConstructorInfo ci && ci.DeclaringType == typeof(RuleHealDamage)),
                    "native IL: HealUnit.RunAction reads ToFullHP/Unit.Damage and triggers RuleHealDamage directly");

                // --- Slice 1 blueprint / mod-contract fixtures ---
                var abilitiesByName = all.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
                var buffsByName = all.OfType<BlueprintBuff>().ToLookup(b => b.name, StringComparer.Ordinal);
                var onlyAroundEnemiesProp = typeof(AbilityProfile).GetProperty("OnlyAroundEnemies", AllFlags);
                var actionSavesProp = typeof(AbilityProfile).GetProperty("ActionSaves", AllFlags);
                var hasHarmfulFactsMethod = typeof(AbilityProfile).GetMethod("HasHarmfulFactActions", AllFlags);
                var childActionListsMethod = typeof(AbilityProfile).GetMethod("ChildActionLists", AllFlags);
                var carrierPlanMethod = typeof(CombatMath).GetMethod("CarrierPlanOf", AllFlags);
                var drawbackPlanMethod = typeof(TacticalEngine).GetMethod("DrawbackPlanOf", AllFlags);
                var isOrdinaryPricedMethod = typeof(TacticalEngine).GetMethod("IsOrdinaryCarrierPriced", AllFlags);
                var buffAppsProp = typeof(AbilityProfile).GetProperty("BuffApplications", AllFlags);

                bool OnlyAroundEnemies(AbilityProfile p) => p != null && (bool)onlyAroundEnemiesProp.GetValue(p);
                bool HasHarmfulFacts(BlueprintBuff b) => b != null && (bool)hasHarmfulFactsMethod.Invoke(null, new object[] { b });
                bool AllPeriodicPriced(AbilityProfile p)
                {
                    if (p == null) return false;
                    var apps = ((System.Collections.IEnumerable)buffAppsProp.GetValue(p)).Cast<object>()
                        .Where(a => (bool)a.GetType().GetField("PeriodicDamageOnly", AllFlags).GetValue(a)).ToList();
                    return apps.Count > 0 && apps.All(a => (bool)isOrdinaryPricedMethod.Invoke(null, new[] { p, a }));
                }
                bool HasActionSave(AbilityProfile p, SavingThrowType expectedSave, int? expectedDc)
                {
                    if (p == null || !(actionSavesProp.GetValue(p) is System.Collections.IDictionary dict) || dict.Count == 0)
                        return false;
                    foreach (System.Collections.DictionaryEntry entry in dict)
                    {
                        var link = entry.Value;
                        var save = link?.GetType().GetField("Save", AllFlags)?.GetValue(link) as ContextActionSavingThrow;
                        if (save != null && save.Type == expectedSave &&
                            (!expectedDc.HasValue || (save.HasCustomDC && save.CustomDC != null &&
                             save.CustomDC.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Simple &&
                             save.CustomDC.Value == expectedDc.Value)))
                            return true;
                    }
                    return false;
                }

                var pbAb = abilitiesByName["ParalyzingBombAbility"].FirstOrDefault();
                var pbProf = pbAb != null ? AbilityProfile.Get(CasterPolicyCheck.Data(pbAb)) : null;
                Check(pbProf != null && OnlyAroundEnemies(pbProf) && !pbProf.HelpfulToAllies && pbProf.AppliesHarmfulBuffs &&
                      pbProf.NeedsAttackRoll && pbProf.SelectsAround && !pbProf.HasMissEffect &&
                      ResolveItemVerdict(pbAb, cache) == "valued: control Hard",
                    "Slice 1a/1c ParalyzingBombAbility: OnlyAroundEnemies, !HelpfulToAllies, attack-gated splash without AbilityEffectMiss, valued: control Hard");

                var naAb = abilitiesByName["NaturesAgonyAbility"].FirstOrDefault();
                var naProf = naAb != null ? AbilityProfile.Get(CasterPolicyCheck.Data(naAb)) : null;
                Check(naProf != null && OnlyAroundEnemies(naProf) && naProf.AppliesHarmfulBuffs &&
                      HasActionSave(naProf, SavingThrowType.Will, 23) && AllPeriodicPriced(naProf) &&
                      ResolveItemVerdict(naAb, cache) == "valued: damage over time",
                    "Slice 1a/1b NaturesAgonyAbility: OnlyAroundEnemies, Will DC 23 ActionSave, priced periodic carrier, valued: damage over time");

                var ddAb = abilitiesByName["DecayingDaggerAbility"].FirstOrDefault();
                var ddProf = ddAb != null ? AbilityProfile.Get(CasterPolicyCheck.Data(ddAb)) : null;
                var ddBuff = buffsByName["DecayingDaggerBuff"].FirstOrDefault();
                var ddCarrier = ddBuff != null ? carrierPlanMethod.Invoke(null, new object[] { ddBuff }) : null;
                Check(ddProf != null && OnlyAroundEnemies(ddProf) && ddProf.AppliesHarmfulBuffs &&
                      ddCarrier?.GetType().GetField("Kind", AllFlags)?.GetValue(ddCarrier)?.ToString() == "Damage" &&
                      ddBuff != null && BuffPartsReader.Read(ddBuff).Unread.Contains("SufferFromHealing") &&
                      HasActionSave(ddProf, SavingThrowType.Will, null) && AllPeriodicPriced(ddProf) &&
                      ResolveItemVerdict(ddAb, cache) == "valued: damage over time",
                    "Slice 1a/1b DecayingDaggerAbility: OnlyAroundEnemies, CarrierKind.Damage with SufferFromHealing hindered, Will ActionSave, valued: damage over time");

                var invAb = abilitiesByName["Invincibility"].FirstOrDefault();
                var invBuff = buffsByName["InvincibilityBuff"].FirstOrDefault();
                var invPlan = invBuff != null ? drawbackPlanMethod.Invoke(null, new object[] { invBuff }) : null;
                var invDeact = (invPlan?.GetType().GetField("DeactivatedDamage", AllFlags)?.GetValue(invPlan) as System.Collections.IEnumerable)
                    ?.Cast<object>().ToList();
                Check(invAb != null && invBuff != null &&
                      BuffPartsReader.Read(invBuff).Parts.Any(pt => pt.Kind == BuffPartKind.CompleteDamageImmunity) &&
                      HasHarmfulFacts(invBuff) &&
                      invDeact != null && invDeact.Any(d =>
                          (SavingThrowType)d.GetType().GetField("Save", AllFlags).GetValue(d) == SavingThrowType.Fortitude &&
                          (bool)d.GetType().GetField("HasCustomDc", AllFlags).GetValue(d) &&
                          (int)d.GetType().GetField("CustomDc", AllFlags).GetValue(d) == 35) &&
                      ResolveItemVerdict(invAb, cache) == "valued: buff parts",
                    "Slice 1d Invincibility: CompleteDamageImmunity part read, HasHarmfulFactActions guard preserved, Fort DC 35 Deactivated damage plan, valued: buff parts");

                var irAb = abilitiesByName["InstantRecovery"].FirstOrDefault();
                var irProf = irAb != null ? AbilityProfile.Get(CasterPolicyCheck.Data(irAb)) : null;
                var irBuff = buffsByName["InstanRecoveryDamageBuff"].FirstOrDefault();
                var irPlan = irBuff != null ? drawbackPlanMethod.Invoke(null, new object[] { irBuff }) : null;
                var irActDmg = (irPlan?.GetType().GetField("ActivatedDamage", AllFlags)?.GetValue(irPlan) as System.Collections.IEnumerable)
                    ?.Cast<object>().ToList();
                var irActCond = (irPlan?.GetType().GetField("ActivatedConditions", AllFlags)?.GetValue(irPlan) as System.Collections.IEnumerable)
                    ?.Cast<object>().ToList();
                Check(irAb != null && irProf != null && irAb.ActionType.ToString() == "Free" &&
                      irProf.Heals.OfType<HealUnit>().Any(h => h.ToFullHP) &&
                      irActDmg != null && irActDmg.Any(d =>
                          (SavingThrowType)d.GetType().GetField("Save", AllFlags).GetValue(d) == SavingThrowType.Fortitude &&
                          (bool)d.GetType().GetField("HasCustomDc", AllFlags).GetValue(d) &&
                          (int)d.GetType().GetField("CustomDc", AllFlags).GetValue(d) == 35) &&
                      irActCond != null && irActCond.Any(c =>
                          (bool)c.GetType().GetField("Permanent", AllFlags).GetValue(c) &&
                          c.GetType().GetField("Buff", AllFlags).GetValue(c) is BlueprintBuff fb &&
                          fb.GetComponents<AddCondition>().Any(ac => ac.Condition == Kingmaker.UnitLogic.UnitCondition.Fatigued)) &&
                      ResolveItemVerdict(irAb, cache) == "valued: heal",
                    "Slice 1e InstantRecovery: Free action HealUnit(ToFullHP), Fort DC 35 Activated self-damage + permanent Fatigued plan, valued: heal");

                var ceAb = abilitiesByName["CausticEruption"].FirstOrDefault();
                var tsAb = abilitiesByName["TouchOfSlimeCast"].FirstOrDefault();
                var ruAb = abilitiesByName["RestoreUndead"].FirstOrDefault();
                var rvAb = abilitiesByName["Revival"].FirstOrDefault();
                Check(ceAb != null && ResolveItemVerdict(ceAb, cache) == "valued: damage, damage over time" &&
                      tsAb != null && ResolveItemVerdict(tsAb, cache) == "valued: damage over time" &&
                      ruAb != null && ResolveItemVerdict(ruAb, cache) == "valued: heal" &&
                      rvAb != null && ResolveItemVerdict(rvAb, cache) == "valued: heal, cleanse, restore, dispel",
                    "Slice 1 secondary fixtures: CausticEruption & TouchOfSlimeCast priced as damage over time; RestoreUndead & Revival read as heal");

                // Export-wide HealUnit scan
                bool HasHealUnitAction(GameAction[] acts, int depth)
                {
                    if (acts == null || depth > 10) return false;
                    foreach (var a in acts)
                    {
                        if (a == null) continue;
                        if (a is HealUnit) return true;
                        if (childActionListsMethod?.Invoke(null, new object[] { a }) is IEnumerable<GameAction[]> lists)
                            foreach (var sub in lists)
                                if (HasHealUnitAction(sub, depth + 1)) return true;
                    }
                    return false;
                }
                int healUnitTotal = 0, healUnitRead = 0;
                var healUnitReadNames = new List<string>();
                foreach (var ab in all.OfType<BlueprintAbility>())
                {
                    if (!ab.GetComponents<AbilityEffectRunAction>().Any(r => HasHealUnitAction(r?.Actions?.Actions, 0)))
                        continue;
                    healUnitTotal++;
                    AbilityProfile p = null;
                    try { p = AbilityProfile.Get(CasterPolicyCheck.Data(ab)); } catch { }
                    if (p != null && p.Heals.OfType<HealUnit>().Any())
                    {
                        healUnitRead++;
                        healUnitReadNames.Add(ab.name);
                    }
                }
                Check(healUnitRead == 3 && healUnitTotal >= 3,
                    $"HealUnit export scan: {healUnitRead}/{healUnitTotal} read ({string.Join(", ", healUnitReadNames)})");
                lines.Add($"ITEM-READING HealUnit abilities: {healUnitRead}/{healUnitTotal} read ({string.Join(", ", healUnitReadNames)})");

                // --- Slice 1 compiled routes ---
                bool CallsMember(IEnumerable<MemberInfo> body, Type t, string name) => body.Any(m => m.DeclaringType == t && m.Name == name);
                var scoreBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "ScoreAbility");
                Check(CallsMember(scoreBody, typeof(CombatMath), "SplashGatedEffectChance") &&
                      CallsMember(scoreBody, typeof(TacticalEngine), "CasterDrawbackCost"),
                    "compiled route: ScoreAbility calls CombatMath.SplashGatedEffectChance and TacticalEngine.CasterDrawbackCost");

                var appraiseBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "AppraiseParts");
                Check(CallsMember(appraiseBody, typeof(TacticalEngine), "DeactivatedDrawbackCost"),
                    "compiled route: TacticalEngine.AppraiseParts calls DeactivatedDrawbackCost");

                var evalDmgBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "EvaluateDrawbackDamage");
                Check(CallsMember(evalDmgBody, typeof(DrawbackItemRules), "SelfDamageCost") &&
                      CallsMember(evalDmgBody, typeof(CombatMath), "AfterTargetReduction"),
                    "compiled route: EvaluateDrawbackDamage calls DrawbackItemRules.SelfDamageCost and CombatMath.AfterTargetReduction");

                var evalCondBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "EvaluateDrawbackConditions");
                Check(CallsMember(evalCondBody, typeof(DrawbackItemRules), "FatigueCost"),
                    "compiled route: EvaluateDrawbackConditions calls DrawbackItemRules.FatigueCost");

                var periodicBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "TryPeriodicDamage");
                Check(CallsMember(periodicBody, typeof(AbilityProfile), "TryActionSave") &&
                      CallsMember(periodicBody, typeof(CombatMath), "ActionSaveFactor"),
                    "compiled route: TryPeriodicDamage calls AbilityProfile.TryActionSave and CombatMath.ActionSaveFactor");

                // --- Slice 2 native IL contracts ---
                var getConvIl = BuffSuppressCheck.BodyWithLambdas(typeof(AbilityData), "GetConversions");
                Check(getConvIl.Any(m => m.DeclaringType == typeof(AbilityShadowSpell) && m.Name == "GetAvailableSpells") &&
                      getConvIl.Any(m => m.DeclaringType == typeof(AbilityData) && m.Name == "set_OverrideDC"),
                    "native IL: AbilityData.GetConversions expands AbilityShadowSpell.GetAvailableSpells with OverrideDC");

                var chargesIl = SaveBoostCheck.ReferencedMembers(typeof(AbilityCastRateUtils).GetMethod("GetChargesCount", AllFlags)).ToList();
                var spendIl = BuffSuppressCheck.BodyWithLambdas(typeof(AbilityData), "Spend");
                Check(chargesIl.Any(m => m.DeclaringType == typeof(AbilityData) && m.Name == "get_ConvertedFrom") &&
                      chargesIl.Any(m => m.DeclaringType == typeof(AbilityData) && m.Name == "get_SourceItem") &&
                      chargesIl.Any(m => m.DeclaringType == typeof(ItemEntity) && m.Name == "get_Charges") &&
                      spendIl.Any(m => m.DeclaringType == typeof(ItemEntity) && m.Name == "SpendCharges"),
                    "native IL: AbilityCastRateUtils.GetChargesCount & AbilityData.Spend read ConvertedFrom/SourceItem charges");

                var favAtkIl = SaveBoostCheck.ReferencedMembers(
                    BuffSuppressCheck.Method(typeof(UnitPartFavoredEnemy), "OnEventAboutToTrigger", typeof(RuleCalculateAttackBonus))).ToList();
                var favDmgIl = SaveBoostCheck.ReferencedMembers(
                    BuffSuppressCheck.Method(typeof(UnitPartFavoredEnemy), "OnEventAboutToTrigger", typeof(RuleCalculateWeaponStats))).ToList();
                var favNestedIl = typeof(UnitPartFavoredEnemy).GetNestedTypes(AllFlags)
                    .SelectMany(nt => nt.GetMethods(AllFlags | BindingFlags.DeclaredOnly))
                    .SelectMany(SaveBoostCheck.ReferencedMembers)
                    .ToList();
                Check(favAtkIl.Any(m => m.DeclaringType == typeof(UnitPartFavoredEnemy) && m.Name == "Entries") &&
                      favAtkIl.Any(m => m.DeclaringType == typeof(RuleCalculateAttackBonus) && m.Name == "AddModifier") &&
                      favDmgIl.Any(m => m.DeclaringType == typeof(RuleCalculateWeaponStats) && m.Name == "AddDamageModifier") &&
                      favNestedIl.Any(m => m.DeclaringType == typeof(UnitPartFavoredEnemy.FavoredEntry) && m.Name == "CheckedFeatures") &&
                      favNestedIl.Any(m => m.Name == "HasFact"),
                    "native IL: UnitPartFavoredEnemy.OnEventAboutToTrigger checks CheckedFeatures HasFact and adds FavoredEnemy bonus");

                var randIl = BuffSuppressCheck.BodyWithLambdas(typeof(ContextActionRandomize), "RunAction");
                Check(randIl.Any(m => m.DeclaringType == typeof(ContextActionRandomize) && m.Name == "CalculateSeed") &&
                      randIl.Any(m => m.DeclaringType == typeof(ContextActionRandomize) && m.Name == "m_Actions"),
                    "native IL: ContextActionRandomize.RunAction branches by CalculateSeed and m_Actions weights");

                var offTrigIl = BuffSuppressCheck.BodyWithLambdas(typeof(AddOffensiveActionTrigger), "HandleUnitMakeOffensiveAction");
                Check(offTrigIl.Any(m => m.Name == "RunActionInContext"),
                    "native IL: AddOffensiveActionTrigger.HandleUnitMakeOffensiveAction invokes RunActionInContext");

                var roundCondIl = BuffSuppressCheck.BodyWithLambdas(typeof(BuffConditionCheckRoundNumber), "CheckCondition");
                Check(roundCondIl.Any(m => m.Name == "get_RoundNumber") &&
                      roundCondIl.Any(m => m.DeclaringType == typeof(BuffConditionCheckRoundNumber) && m.Name == "RoundNumber"),
                    "native IL: BuffConditionCheckRoundNumber.CheckCondition compares Buff.RoundNumber to RoundNumber");

                var srDescIl = BuffSuppressCheck.BodyWithLambdas(typeof(SpellResistanceAgainstSpellDescriptor), "OnTurnOn");
                Check(srDescIl.Any(m => m.DeclaringType == typeof(UnitPartSpellResistance) && m.Name == "AddResistance") &&
                      srDescIl.Any(m => m.DeclaringType == typeof(SpellResistanceAgainstSpellDescriptor) && m.Name == "SpellDescriptor"),
                    "native IL: SpellResistanceAgainstSpellDescriptor.OnTurnOn registers SpellDescriptor SR on UnitPartSpellResistance");

                // --- Slice 2 worklist & blueprint fixtures ---
                var shadowItems = byGroup["S2-shadow"];
                Check(shadowItems.Count == 6 && shadowItems.All(x => IsReadVerdict(x.Verdict)),
                    "Slice 2a S2-shadow (6/6): ScrollOfShadowEvocation/Greater, ScrollOfShadowConjuration/Greater, ScrollOfShades, DLC5_TangibleShadow");

                var shadowEvocAb = abilitiesByName["ShadowEvocation"].FirstOrDefault();
                var shadesAb = abilitiesByName["Shades"].FirstOrDefault();
                var fireballAb = abilitiesByName["Fireball"].FirstOrDefault();
                var magicMissAb = abilitiesByName["MagicMissile"].FirstOrDefault();
                var conversionKeyMethod = typeof(AbilityDiscovery).GetMethod("ConversionKey", AllFlags);
                if (shadowEvocAb != null && shadesAb != null && fireballAb != null && magicMissAb != null && conversionKeyMethod != null)
                {
                    AbilityData MakeAbilityData(BlueprintAbility bp, AbilityData convertedFrom, Ability fact)
                    {
                        var data = (AbilityData)RuntimeHelpers.GetUninitializedObject(typeof(AbilityData));
                        typeof(AbilityData).GetField("Blueprint", AllFlags).SetValue(data, bp);
                        typeof(AbilityData).GetField("m_ConvertedFrom", AllFlags).SetValue(data, convertedFrom);
                        typeof(AbilityData).GetField("m_Fact", AllFlags).SetValue(data, fact);
                        return data;
                    }
                    Ability MakeItemFact(string uniqueId)
                    {
                        var item = (ItemEntityUsable)RuntimeHelpers.GetUninitializedObject(typeof(ItemEntityUsable));
                        typeof(EntityDataBase).GetField("<UniqueId>k__BackingField", AllFlags).SetValue(item, uniqueId);
                        var fact = (Ability)RuntimeHelpers.GetUninitializedObject(typeof(Ability));
                        typeof(EntityFact).GetField("<SourceItem>k__BackingField", AllFlags).SetValue(fact, item);
                        return fact;
                    }
                    var factA = MakeItemFact("shadow-item-a");
                    var factB = MakeItemFact("shadow-item-b");
                    var sEvocA = MakeAbilityData(fireballAb, MakeAbilityData(shadowEvocAb, null, factA), null);
                    var sEvocB = MakeAbilityData(fireballAb, MakeAbilityData(shadowEvocAb, null, factB), null);
                    var sShadesA = MakeAbilityData(fireballAb, MakeAbilityData(shadesAb, null, factA), null);
                    var plainA = MakeAbilityData(fireballAb, MakeAbilityData(magicMissAb, null, factA), null);
                    var plainB = MakeAbilityData(fireballAb, MakeAbilityData(magicMissAb, null, factB), null);
                    string k1 = conversionKeyMethod.Invoke(null, new object[] { sEvocA }) as string;
                    string k2 = conversionKeyMethod.Invoke(null, new object[] { sEvocB }) as string;
                    string k3 = conversionKeyMethod.Invoke(null, new object[] { sShadesA }) as string;
                    string p1 = conversionKeyMethod.Invoke(null, new object[] { plainA }) as string;
                    string p2 = conversionKeyMethod.Invoke(null, new object[] { plainB }) as string;
                    Check(k1 != null && k1 != k2 && k1 != k3 && p1 != null && p1 == p2,
                        "Slice 2a AbilityDiscovery.ConversionKey separates shadow conversions by shadow spell and item while keeping non-shadow keys equal");
                }
                else
                {
                    Check(false, "Slice 2a AbilityDiscovery.ConversionKey fixture blueprints missing");
                }

                var expectedS2Debuffs = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Briar"] = "valued: randomized enemy control, attack-nearest redirect",
                    ["ScrollOfCloudkill"] = "valued: damage over time",
                    ["ScrollOfFaerieFire"] = "valued: concealment removal (reveal)",
                    ["ScrollOfFester"] = "valued: anti-healing spell resistance",
                    ["ScrollOfFesterMass"] = "valued: anti-healing spell resistance",
                    ["ScrollOfGlitterdust"] = "valued: activated/periodic control carrier",
                    ["ScrollOfJoltingPortent"] = "valued: damage over time",
                    ["ScrollOfResonatingWord"] = "valued: round-scheduled damage and control",
                    ["ScrollOfSymbolOfRevelation"] = "valued: concealment removal (reveal)",
                    ["ScrollOfTouchOfSlime"] = "valued: damage over time",
                    ["WandOfGlitterdust"] = "valued: activated/periodic control carrier",
                    ["WandOfInstantEnemyCL13"] = "valued: favored-enemy mark (0 without matching feature)",
                    ["WandOfSymbolOfRevelation"] = "valued: concealment removal (reveal)",
                    ["WandOfTouchOfSlime"] = "valued: damage over time",
                    ["RovagugSpawnCloakItem"] = "valued: randomized enemy control",
                };
                var s2DebuffByName = byGroup["S2-debuff"].ToDictionary(e => e.Name, StringComparer.Ordinal);
                Check(s2DebuffByName.Count == 15 &&
                      expectedS2Debuffs.All(kv => s2DebuffByName.TryGetValue(kv.Key, out var entry) && entry.Verdict == kv.Value),
                    "Slice 2b S2-debuff (15/15): all expected exact valued verdicts confirmed");

                string PlanKindOf(BlueprintBuff buff)
                {
                    if (buff == null) return null;
                    var plan = carrierPlanMethod.Invoke(null, new object[] { buff });
                    return plan?.GetType().GetField("Kind", AllFlags)?.GetValue(plan)?.ToString();
                }
                object PlanField(BlueprintBuff buff, string field)
                {
                    if (buff == null) return null;
                    var plan = carrierPlanMethod.Invoke(null, new object[] { buff });
                    return plan?.GetType().GetField(field, AllFlags)?.GetValue(plan);
                }

                var gdBuff = buffsByName["GlitterdustBuff"].FirstOrDefault();
                var ckBuff = buffsByName["CloudkillBuff"].FirstOrDefault();
                var rwBuff = buffsByName["ResonatingWordBuff"].FirstOrDefault();
                var jpBuff = buffsByName["JoltingPortentBuff"].FirstOrDefault();
                var feBuff = buffsByName["FesterBuff"].FirstOrDefault();
                var disBuff = buffsByName["DisintegrateBuff"].FirstOrDefault();
                Check(PlanKindOf(gdBuff) == "ActivatedControl" &&
                      PlanKindOf(ckBuff) == "Damage" && (bool)PlanField(ckBuff, "HasKill") &&
                      PlanKindOf(rwBuff) == "ScheduledRound" &&
                      (PlanField(rwBuff, "RoundSchedule") as System.Collections.ICollection)?.Count == 3 &&
                      PlanKindOf(jpBuff) == "Damage" && PlanField(jpBuff, "OnOffensiveAction") != null &&
                      PlanKindOf(feBuff) == "AntiHeal" && PlanField(feBuff, "AntiHealSr") != null &&
                      PlanKindOf(disBuff) == "None",
                    "Slice 2b CarrierPlanOf fixtures: GlitterdustBuff ActivatedControl, CloudkillBuff Damage+HasKill, ResonatingWordBuff ScheduledRound(3), JoltingPortentBuff Damage+OnOffensiveAction, FesterBuff AntiHeal, DisintegrateBuff None");

                var randField = typeof(AbilityProfile).GetField("RandomizedOutcomes", AllFlags);
                var attackNearestMethod = typeof(AbilityProfile).GetMethod("BuffHasAttackNearestOnly", AllFlags);
                var briarAb = abilitiesByName["BriarAbility"].FirstOrDefault();
                var briarProf = briarAb != null ? AbilityProfile.Get(CasterPolicyCheck.Data(briarAb)) : null;
                var briarGroups = briarProf != null ? randField?.GetValue(briarProf) as System.Collections.IList : null;
                var briarBranches = briarGroups != null && briarGroups.Count == 1
                    ? briarGroups[0].GetType().GetField("Branches", AllFlags)?.GetValue(briarGroups[0]) as System.Collections.ICollection
                    : null;
                var discordEnragedBuff = buffsByName["SongOfDiscordEnragedBuff"].FirstOrDefault();
                var cloakAb = abilitiesByName["RovagugSpawnCloakCorruptAbility"].FirstOrDefault();
                var cloakProf = cloakAb != null ? AbilityProfile.Get(CasterPolicyCheck.Data(cloakAb)) : null;
                var cloakGroups = cloakProf != null ? randField?.GetValue(cloakProf) as System.Collections.IList : null;
                var cloakBranches = cloakGroups != null && cloakGroups.Count == 1
                    ? cloakGroups[0].GetType().GetField("Branches", AllFlags)?.GetValue(cloakGroups[0]) as System.Collections.ICollection
                    : null;
                Check(briarProf != null && briarBranches?.Count == 3 &&
                      discordEnragedBuff != null && briarProf.TargetBuffs.Contains(discordEnragedBuff) &&
                      (bool)attackNearestMethod.Invoke(null, new object[] { discordEnragedBuff }) &&
                      cloakProf != null && cloakBranches?.Count == 6 && cloakProf.HarmfulEffects && cloakProf.AppliesHarmfulBuffs,
                    "Slice 2b randomized & AttackNearest fixtures: BriarAbility (3 random branches + AttackNearest) and RovagugSpawnCloakCorruptAbility (6 random branches)");

                var keptRandNames = new[] { "LuckyDicesItem", "DLC5_Storasta_WildFlower", "MhakaraccasMaleficManuscriptItem" };
                var keptRandEntries = byGroup["keep-unread"].Where(e => keptRandNames.Contains(e.Name)).ToList();
                Check(keptRandEntries.Count == 3 &&
                      keptRandEntries.All(e => !IsReadVerdict(e.Verdict) && !IsGuessedVerdict(e.Verdict) &&
                          e.Ability != null &&
                          (randField.GetValue(AbilityProfile.Get(CasterPolicyCheck.Data(e.Ability))) as System.Collections.ICollection)?.Count == 0),
                    "Slice 2b keep-unread guard: LuckyDices/Storasta_WildFlower/MhakaraccasMaleficManuscript keep RandomizedOutcomes=0 and unread verdict");

                string SpellVerdict(string name)
                {
                    var a = abilitiesByName[name].FirstOrDefault();
                    return a != null ? Audit.VerdictOf(a, isItem: false).Verdict : null;
                }
                Check(SpellVerdict("PrismaticSpray") == "valued: control Soft" &&
                      SpellVerdict("SongOfDiscord") == "valued: chance to redirect an attack" &&
                      SpellVerdict("SongOfDiscordGreater") == "valued: debuff by its penalties (at least 0.25: some unread)" &&
                      SpellVerdict("HuntersSurpriseAbility") == "GUESSED: debuff (0.25 of worth)" &&
                      SpellVerdict("ImminentAttackAbility") == "GUESSED: debuff (0.25 of worth)" &&
                      SpellVerdict("BloodlineCelestialHeavenlyFireAbility") == "valued: damage, heal (+ guessed debuff (0.25 of worth))" &&
                      SpellVerdict("Disintegrate") == "valued: damage (+ guessed debuff (0.25 of worth))",
                    "Slice 2b non-collateral guards: PrismaticSpray, SongOfDiscord/Greater, HuntersSurprise, ImminentAttack, BloodlineCelestialHeavenlyFire, Disintegrate unchanged");

                // --- Slice 2 compiled routes ---
                var convKeyBody = BuffSuppressCheck.BodyWithLambdas(typeof(AbilityDiscovery), "ConversionKey");
                Check(convKeyBody.Any(m => m.DeclaringType == typeof(AbilityData) && m.Name == "get_ShadowSpellSettings") &&
                      convKeyBody.Any(m => m.DeclaringType == typeof(AbilityData) && m.Name == "get_SourceItem"),
                    "compiled route: AbilityDiscovery.ConversionKey reads ShadowSpellSettings and SourceItem");

                Check(CallsMember(scoreBody, typeof(TacticalEngine), "AntiHealValue") &&
                      CallsMember(scoreBody, typeof(TacticalEngine), "TryFavoredEnemyMarkWorth") &&
                      CallsMember(scoreBody, typeof(TacticalEngine), "RandomizedEnemyValue") &&
                      CallsMember(scoreBody, typeof(TacticalEngine), "RandomizedAllyCost") &&
                      CallsMember(scoreBody, typeof(AbilityProfile), "BuffHasAttackNearestOnly"),
                    "compiled route: ScoreAbility calls AntiHealValue, TryFavoredEnemyMarkWorth, RandomizedEnemyValue, RandomizedAllyCost, BuffHasAttackNearestOnly");

                var tickBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "TickControl");
                Check(CallsMember(tickBody, typeof(DebuffCarrierRules), "ActivatedRepeatControlRounds") &&
                      CallsMember(tickBody, typeof(DebuffCarrierRules), "ScheduledControlRounds"),
                    "compiled route: TickControl calls DebuffCarrierRules.ActivatedRepeatControlRounds and ScheduledControlRounds");

                var perCarrierBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "CarrierDamage");
                Check(CallsMember(perCarrierBody, typeof(DebuffCarrierRules), "OffensiveActionTriggerChance") &&
                      CallsMember(perCarrierBody, typeof(EnemyThreat), "HasOffensiveSpell"),
                    "compiled route: CarrierDamage calls DebuffCarrierRules.OffensiveActionTriggerChance and EnemyThreat.HasOffensiveSpell");

                var harmBody = BuffSuppressCheck.BodyWithLambdas(typeof(CombatMath), "CarrierListHarm");
                Check(CallsMember(harmBody, typeof(DebuffCarrierRules), "HalfOnSaveMultiplier"),
                    "compiled route: CarrierListHarm calls DebuffCarrierRules.HalfOnSaveMultiplier");

                var antiHealBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "AntiHealValue");
                Check(CallsMember(antiHealBody, typeof(EnemyThreat), "BestEnemySpellHeal") &&
                      CallsMember(antiHealBody, typeof(DebuffCarrierRules), "SpellResistanceBlockChance") &&
                      CallsMember(antiHealBody, typeof(DebuffCarrierRules), "AntiHealDebuffValue"),
                    "compiled route: AntiHealValue calls BestEnemySpellHeal, SpellResistanceBlockChance, AntiHealDebuffValue");

                var favBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "TryFavoredEnemyMarkWorth");
                Check(CallsMember(favBody, typeof(DebuffCarrierRules), "FavoredEnemyMarginalBonus"),
                    "compiled route: TryFavoredEnemyMarkWorth calls DebuffCarrierRules.FavoredEnemyMarginalBonus");

                var randValBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "RandomizedEnemyValue");
                Check(CallsMember(randValBody, typeof(DebuffCarrierRules), "RandomizedExpectedValue"),
                    "compiled route: RandomizedEnemyValue calls DebuffCarrierRules.RandomizedExpectedValue");

                // --- Slice 3 worklist, native IL contracts & fixtures ---
                var s3Shape = byGroup["S3-shape"];
                Check(s3Shape.Count == 23 && s3Shape.All(e => IsReadVerdict(e.Verdict)),
                    $"Slice 3 S3-shape ({s3Shape.Count(e => IsReadVerdict(e.Verdict))}/23 read, 0 flat guess)");

                var speedItems = byGroup["later-movement-exploration"];
                int speedRead = speedItems.Count(e => IsReadVerdict(e.Verdict));
                int speedGuess = speedItems.Count(e => IsGuessedVerdict(e.Verdict));
                Check(speedItems.Count == 15 && speedGuess == 0 && speedRead == 5,
                    $"Slice 3 later-movement-exploration BuffMovementSpeed ({speedRead}/5 read, {speedGuess} flat guess, {speedItems.Count - speedRead} worth 0)");

                var polyActivateIl = BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.UnitLogic.Buffs.Polymorph), "OnActivate");
                Check(polyActivateIl.Any(m => m.DeclaringType == typeof(Kingmaker.Items.UnitBody) && m.Name == "ApplyPolymorphEffect"),
                    "native IL: Polymorph.OnActivate calls UnitBody.ApplyPolymorphEffect");

                var polyBonusIl = BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.UnitLogic.Buffs.PolymorphBonuses), "OnActivate");
                Check(polyBonusIl.Any(m => m.Name == "MasterShapeshifter") &&
                      polyBonusIl.Any(m => m.Name == "AddModifier"),
                    "native IL: PolymorphBonuses.OnActivate checks MasterShapeshifter and adds stat modifiers");

                var wcatIl = BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Designers.Mechanics.Facts.WeaponCategoryAttackBonus), "OnEventAboutToTrigger");
                Check(wcatIl.Any(m => m.DeclaringType == typeof(Kingmaker.Designers.Mechanics.Facts.WeaponCategoryAttackBonus) && m.Name == "Category") &&
                      wcatIl.Any(m => m.DeclaringType == typeof(RuleCalculateAttackBonusWithoutTarget) && m.Name == "AddModifier"),
                    "native IL: WeaponCategoryAttackBonus checks Category and adds attack modifier");

                var speedIl = BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Designers.Mechanics.Buffs.BuffMovementSpeed), "OnTurnOn");
                Check(speedIl.Any(m => m.Name == "Speed") && speedIl.Any(m => m.Name == "AddModifierUnique"),
                    "native IL: BuffMovementSpeed.OnTurnOn adds Speed stat modifier");

                var formSupportsMethod = typeof(ShifterFormProjection).GetMethod("Supports", AllFlags);
                bool FormSupported(string buffName)
                {
                    var b = buffsByName[buffName].FirstOrDefault();
                    var f = b?.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>();
                    return f != null && (bool)formSupportsMethod.Invoke(null, new object[] { f });
                }
                Check(FormSupported("BeastShapeIBuff") && FormSupported("BeastShapeIIBuff") &&
                      FormSupported("BeastShapeIIIBuff") && FormSupported("BeastShapeIVSmilodonBuff") &&
                      FormSupported("BeastShapeIVWyvernBuff") && FormSupported("PolymorphAnimalBuff") &&
                      FormSupported("PolymorphGreaterSmilodonBuff") && FormSupported("PolymorphGreaterWyvernBuff") &&
                      FormSupported("Artifact_TigerArmorSmilodonBuff"),
                    "Slice 3 ShifterFormProjection.Supports admits exported BeastShapeI..IV, PolymorphAnimal/Greater, TigerArmor forms (MainHand/OffHand + AdditionalLimbs)");

                var keepSlotsPoly = all.OfType<BlueprintBuff>().Select(b => b.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>())
                    .FirstOrDefault(f => f != null && f.KeepSlots);
                Check(keepSlotsPoly != null && !(bool)formSupportsMethod.Invoke(null, new object[] { keepSlotsPoly }),
                    "Slice 3 ShifterFormProjection.Supports rejects KeepSlots polymorph forms");

                var monkeyBuff = buffsByName["AnimalAspectGreaterMonkeyBuff"].FirstOrDefault();
                var stagBuff = buffsByName["AspectOfTheStagBuff"].FirstOrDefault();
                var erBuff = buffsByName["ExpeditiousRetreatBuff"].FirstOrDefault();
                var monkeyParts = monkeyBuff != null ? BuffPartsReader.Read(monkeyBuff).Parts : null;
                var stagParts = stagBuff != null ? BuffPartsReader.Read(stagBuff).Parts : null;
                var erParts = erBuff != null ? BuffPartsReader.Read(erBuff).Parts : null;
                Check(monkeyParts != null && monkeyParts.Count(p => p.RequiresMasterShapeshifter) == 3 &&
                      monkeyParts.Any(p => p.Kind == BuffPartKind.Attack && p.Weapon != null) &&
                      stagParts != null && stagParts.Any(p => p.Kind == BuffPartKind.MovementSpeed && p.Fixed == 20) &&
                      stagParts.Count(p => p.RequiresMasterShapeshifter) == 3 &&
                      erParts != null && erParts.Any(p => p.Kind == BuffPartKind.MovementSpeed && p.Fixed == 30),
                    "Slice 3 BuffPartsReader: AnimalAspectGreaterMonkey (3 MasterShapeshifter + Bomb WeaponCategoryAttackBonus), AspectOfTheStag (MovementSpeed +20 + MasterShapeshifter), ExpeditiousRetreat (+30)");

                var appraiseBuffBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "AppraiseBuff");
                Check(CallsMember(appraiseBuffBody, typeof(TacticalEngine), "AppraiseShifterForm") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "MovementSpeedValue"),
                    "compiled route: AppraiseBuff routes all Polymorph buffs to AppraiseShifterForm; AppraiseParts calls MovementSpeedValue");

                // Slice 4b (Milestone 2 complete): 0 flat guesses across the entire 1,407-item corpus
                var s4Group = byGroup["S4-hit-crit-defence"];
                var resGroup = byGroup["later-resurrection"];
                Check(s4Group.Count == 34 &&
                      s4Group.Count(x => IsReadVerdict(x.Verdict)) == 33 &&
                      s4Group.Count(x => IsGuessedVerdict(x.Verdict)) == 0 &&
                      resGroup.Count == 7 &&
                      resGroup.Count(x => IsReadVerdict(x.Verdict)) == 5 &&
                      resGroup.Count(x => IsGuessedVerdict(x.Verdict)) == 0 &&
                      totalRead == 116 && totalGuess == 0 && totalZero == 13 && totalKept == 41 && untracked.Count == 0,
                    $"Slice 4b Milestone 2 complete: S4 {s4Group.Count(x => IsReadVerdict(x.Verdict))}/34 read (0 flat guess, 1 intentional worth 0), " +
                    $"later-resurrection {resGroup.Count(x => IsReadVerdict(x.Verdict))}/7 read (0 flat guess, 2 worth 0); worklist {totalRead} read, {totalGuess} flat guess, {totalZero} worth 0, {totalKept} kept unread");

                var dispelModIl = BuffSuppressCheck.BodyWithLambdas(typeof(ModifyD20), "IsSuitableDispelMagic");
                var cumDmgIl = BuffSuppressCheck.BodyWithLambdas(typeof(AddCumulativeDamageBonus), "OnEventAboutToTrigger");
                var bowSizeIl = BuffSuppressCheck.BodyWithLambdas(typeof(RangedWeaponSizeChange), "OnEventAboutToTrigger");
                var grpAtkIl = BuffSuppressCheck.BodyWithLambdas(typeof(WeaponGroupAttackBonus), "OnEventAboutToTrigger");
                var resActIl = BuffSuppressCheck.BodyWithLambdas(typeof(ContextActionResurrect), "RunAction");
                var deadTgtIl = BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.UnitLogic.Abilities.Components.TargetCheckers.AbilityTargetIsDeadCompanion), "IsTargetRestrictionPassed");
                Check(dispelModIl.Any(m => m.Name.Contains("Dispel") || m.DeclaringType == typeof(ModifyD20)) &&
                      cumDmgIl.Any(m => m.Name == "OnlyNaturalAttacks") &&
                      bowSizeIl.Any(m => m.Name == "SizeCategoryChange" || m.Name == "WeaponTypes") &&
                      grpAtkIl.Any(m => m.Name == "WeaponGroup" || m.Name == "AttackBonus") &&
                      resActIl.Any(m => m.Name == "FullRestore" || m.Name == "Resurrect") &&
                      deadTgtIl.Any(m => m.Name == "get_IsDead" || m.Name == "IsInCompanionRoster"),
                    "native IL (Slice 4b & resurrection): ModifyD20.IsSuitableDispelMagic, AddCumulativeDamageBonus, RangedWeaponSizeChange, WeaponGroupAttackBonus, ContextActionResurrect, AbilityTargetIsDeadCompanion");

                bool HasPartKind(string buffName, BuffPartKind kind)
                {
                    var b = buffsByName[buffName].FirstOrDefault();
                    return b != null && BuffPartsReader.Read(b).Parts.Any(p => p.Kind == kind);
                }
                Check(HasPartKind("GogglesOfPureSightBuff", BuffPartKind.GuaranteedDispel) &&
                      HasPartKind("NaturalRythmBuff", BuffPartKind.CumulativeHitDamage) &&
                      HasPartKind("DLC5_MinorNightglassBuff", BuffPartKind.SummonInfusion) &&
                      HasPartKind("SecretIngredientItemBuff", BuffPartKind.ConsumableMetamagic) &&
                      HasPartKind("LifeKissBuff", BuffPartKind.DeathSaveNet) &&
                      HasPartKind("ThirdEyeBuff", BuffPartKind.MissStackAttack) &&
                      HasPartKind("BombersEyeBuff", BuffPartKind.Attack) &&
                      HasPartKind("CaveFangsStalactitesBuff", BuffPartKind.GrantedTrapAbility) &&
                      HasPartKind("CaveFangsStalagmitesBuff", BuffPartKind.GrantedTrapAbility) &&
                      HasPartKind("EffortlessArmorBuff", BuffPartKind.ArmorSpeedImmunity) &&
                      HasPartKind("GraceBuff", BuffPartKind.AoOImmunity) &&
                      HasPartKind("HurricaneBowBuff", BuffPartKind.WeaponDiceUp) &&
                      HasPartKind("SenseVitalsBuff", BuffPartKind.SneakAttack) &&
                      HasPartKind("TargetedBombAdmixtureBuff", BuffPartKind.BombIntDamage),
                    "Slice 4b BuffPartsReader fixtures: all 14 remaining S4b buffs read with exact BuffPartKinds");

                AbilityProfile ProfileOf(string abName)
                {
                    var ab = abilitiesByName[abName].FirstOrDefault();
                    return ab != null ? AbilityProfile.Get(CasterPolicyCheck.Data(ab)) : null;
                }
                var raiseProf = ProfileOf("RaiseDead");
                var raisePetProf = ProfileOf("RaiseAnimalCompanion");
                var resProf = ProfileOf("Resurrection");
                var sarenraeProf = ProfileOf("SarenraeLifeSourceScalemailAbility");
                var breakProf = ProfileOf("BreakEnchantment");
                var stoneProf = ProfileOf("StoneToFlesh");
                var trueFormProf = ProfileOf("TrueForm");
                var rageEntry = byGroup["S4-hit-crit-defence"].FirstOrDefault(x => x.Name == "ScrollOfResourcefulRageItem");
                Check(raiseProf != null && raiseProf.IsResurrection && !raiseProf.ResurrectionKillsAfter && !raiseProf.DealsDamage &&
                      raisePetProf != null && raisePetProf.IsResurrection && raisePetProf.ResurrectionPetOnly &&
                      resProf != null && resProf.IsResurrection && resProf.ResurrectionFullRestore &&
                      sarenraeProf != null && sarenraeProf.IsResurrection && sarenraeProf.ResurrectionKillsAfter &&
                      breakProf != null && !breakProf.IsResurrection &&
                      stoneProf != null && !stoneProf.IsResurrection &&
                      trueFormProf != null && !trueFormProf.IsResurrection &&
                      rageEntry != null && !IsReadVerdict(rageEntry.Verdict) && !IsGuessedVerdict(rageEntry.Verdict),
                    "Slice 4b resurrection & non-collateral guards: RaiseDead/RaiseAnimalCompanion/Resurrection ready, Sarenrae KillsAfter refused, BreakEnchantment/StoneToFlesh/TrueForm unchanged, ScrollOfResourcefulRage kept worth 0");

                var resScoreBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "ScoreResurrectionAbility");
                var consAllowedBody = BuffSuppressCheck.BodyWithLambdas(typeof(ConsumablePolicy), "IsAllowed");
                var defaultSettings = new CompanionAI_Pathfinder.Settings.ModSettings();
                Check(!defaultSettings.UseResurrectionItems &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "CumulativeHitDamageBonus") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "SneakDiceDamage") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "MissEscalationAttackBonus") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "AoOImmunityValue") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "DeathSaveNetValue") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "GuaranteedDispelValue") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "ConsumableMetamagicValue") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "SummonInfusionValue") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "BombIntDamageValue") &&
                      CallsMember(appraiseBody, typeof(ItemReadingRules), "TrapGrantValue") &&
                      CallsMember(resScoreBody, typeof(ResurrectionRules), "ScoreResurrection") &&
                      CallsMember(consAllowedBody, typeof(AbilityProfile), "get_IsResurrection"),
                    "compiled route: AppraiseParts wires all Slice 4b evaluators, ScoreResurrectionAbility calls ResurrectionRules, ConsumablePolicy gates IsResurrection, ModSettings.UseResurrectionItems defaults false");

                lines.Insert(0, $"ITEM-READING: corpus {usables.Count} usable + {equipUses.Count} equipment + {featureWeaponAbilities.Count} feature weapon; " +
                                $"worklist {Worklist.Length - missingWorklist}/{Worklist.Length} ({totalRead} read, {totalGuess} flat guess, {totalZero} worth 0, {totalKept} kept unread), " +
                                $"{untracked.Count} untracked, {checks} checks, {bad} failures");
            }
            catch (Exception ex)
            {
                bad++;
                var root = ex.GetBaseException();
                var topFrame = root.StackTrace?.Split('\n').FirstOrDefault()?.Trim() ?? "";
                lines.Add($"ITEM-READING FAILED: {root.Message} ({topFrame})");
            }
            failures = bad;
            return lines;
        }
    }
}
