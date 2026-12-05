using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Assets.UnitLogic.Mechanics.Actions;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Corruption;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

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
            if (buff == null || BuffPartsReader.Read(buff).Parts.Count > 0) return false;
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
                    if (g == "S2-shadow" && read != byGroup[g].Count)
                    {
                        bad++;
                        foreach (var e in byGroup[g].Where(x => !IsReadVerdict(x.Verdict)))
                            lines.Add($"ITEM-READING FAILED: S2-shadow {e.Name} did not expand read shadow conversions ('{e.Verdict}')");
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
