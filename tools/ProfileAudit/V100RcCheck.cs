using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v1.0.0 release candidate (roadmap Milestone 5.1) and the m4c playtest review:
    /// - a Quicken rod's cast takes the swift action, so a swift action taken first is weighed against it;
    /// - settings files saved by v0.3.19, v0.5.50, v0.6.70 and v0.9.0 load through the real reader (ModSettings.FromJson):
    ///   the player's choices kept, the one-time default changes applied, bounds and unknown numbers sanitized;
    /// - the settings panel sizes everything through UMM's UI scale, and every language has every string;
    /// - the release gate itself is written by Program.cs after every section (RELEASE-GATE).
    /// </summary>
    internal static class V100RcCheck
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // v0.3.19 (f5557c6): two toggle switches (one off), the old real-time engine, out-of-range numbers, a role number
        // this version never had, a row with no id and a null row.
        internal const string V0319 =
            "{\"EnableDebugLogging\":false,\"UILanguage\":1,\"ControlMainCharacter\":true,\"ControlCompanions\":true," +
            "\"EnableInTurnBased\":true,\"EnableInRealTime\":false,\"RealTimeLegacyEngine\":true,\"RealTimeDecisionInterval\":-1.0," +
            "\"UseConsumables\":true,\"UsePotions\":false,\"UseScrollsAndWands\":true,\"UseThrownItems\":false," +
            "\"PotionHealThresholdPercent\":5,\"PetsUseItems\":false,\"ProgressiveBossBypass\":false,\"AiStartsToggles\":true," +
            "\"AiSwitchesCombatModes\":false,\"AiRecastsSelfBuffs\":false,\"RespectPlayerToggles\":true,\"CharacterSettings\":{" +
            "\"seelah\":{\"CharacterId\":\"seelah\",\"CharacterName\":\"Seelah\",\"EnableCustomAI\":true,\"RangePreference\":1,\"Role\":1," +
            "\"HealAtHPPercent\":200,\"SpellPolicy\":1,\"AvoidFriendlyFire\":false}," +
            "\"lann\":{\"CharacterId\":\"lann\",\"CharacterName\":\"Lann\",\"RangePreference\":2,\"Role\":0}," +
            "\"ember\":{\"CharacterId\":\"ember\",\"CharacterName\":\"Ember\",\"Role\":2,\"SpellPolicy\":0}," +
            "\"broken\":{\"CharacterId\":\"\",\"CharacterName\":\"Broken\",\"Role\":7}," +
            "\"gone\":null}}";

        // v0.5.50 (and v0.6.70, the same fields): summon control saved off after its default changed, Pure Mage, blocklists,
        // the unified toggle switch present, no after-combat dismissal marker.
        internal const string V0550 =
            "{\"EnableDebugLogging\":true,\"UILanguage\":0,\"ControlMainCharacter\":false,\"ControlCompanions\":true," +
            "\"ControlSummons\":false,\"SummonControlDefaultApplied\":true,\"EnableInTurnBased\":true,\"EnableInRealTime\":true," +
            "\"RealTimeDecisionInterval\":0.8,\"UseConsumables\":true,\"UsePotions\":true,\"UseScrollsAndWands\":false," +
            "\"UseThrownItems\":true,\"PotionHealThresholdPercent\":40,\"PetsUseItems\":true,\"ProgressiveBossBypass\":true," +
            "\"AiManagesToggles\":true,\"AiStartsToggles\":false,\"AiSwitchesCombatModes\":false,\"AiRecastsSelfBuffs\":true," +
            "\"RespectPlayerToggles\":true,\"SteerPlayerWalksAroundTraps\":false,\"WrathTacticsFirst\":false," +
            "\"CharacterSettings\":{\"arueshalae\":{\"CharacterId\":\"arueshalae\",\"CharacterName\":\"Arueshalae\"," +
            "\"EnableCustomAI\":true,\"RangePreference\":2,\"PureMage\":false,\"Role\":0,\"SuggestionPending\":false," +
            "\"HealAtHPPercent\":30,\"SpellPolicy\":1,\"AvoidFriendlyFire\":true,\"BlockedAbilities\":[" +
            "{\"Guid\":\"2d81362af43aeac4387a3d4fced489c3\",\"Name\":\"Fireball\",\"Kind\":\"Ability\"}]}," +
            "\"nenio\":{\"CharacterId\":\"nenio\",\"CharacterName\":\"Nenio\",\"RangePreference\":2,\"PureMage\":true,\"Role\":2," +
            "\"SuggestionPending\":true}},\"SharedBlockedAbilities\":[{\"Guid\":\"not-a-guid\",\"Name\":\"Broken\",\"Kind\":\"Ability\"}," +
            "{\"Guid\":\"4ac47ddb9fa1eaf43a1b6809980cfbd2\",\"Name\":\"Magic Missile\",\"Kind\":\"Ability\"}]}";

        // v0.6.70: as v0.5.50, Korean panel, Aggressive spell policy (2).
        internal const string V0670 =
            "{\"UILanguage\":1,\"ControlSummons\":true,\"SummonControlDefaultApplied\":true,\"AiManagesToggles\":false," +
            "\"CharacterSettings\":{\"camellia\":{\"CharacterId\":\"camellia\",\"CharacterName\":\"Camellia\",\"RangePreference\":1," +
            "\"Role\":2,\"SpellPolicy\":2,\"HealAtHPPercent\":45}}}";

        // v0.9.0: both dismissal switches and the after-combat marker saved, in-combat dismissal off (its default then),
        // after-combat dismissal switched off by the player, the Controller role; no in-combat dismissal marker.
        internal const string V090 =
            "{\"UILanguage\":0,\"ControlSummons\":true,\"SummonControlDefaultApplied\":true,\"AiManagesToggles\":true," +
            "\"AutoDismissPartyHazardsAfterCombat\":false,\"AfterCombatDismissDefaultApplied\":true," +
            "\"DismissPartyHazardsInCombat\":false,\"UseResurrectionItems\":false,\"CharacterSettings\":{\"nenio\":{" +
            "\"CharacterId\":\"nenio\",\"CharacterName\":\"Nenio\",\"RangePreference\":2,\"Role\":4,\"MagicFusionOnly\":false}}}";

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V100-RC " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            void CheckAll(string detail, params bool[] parts) =>
                Check(parts.All(p => p), parts.All(p => p) ? detail : detail + " [" + string.Concat(parts.Select(p => p ? "T" : "F")) + "]");
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);
            bool Calls(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);

            try
            {
                var engine = typeof(TacticalEngine);
                var candidate = typeof(Candidate);

                // (1) m4c playtest: vlad cast Cold Ice Strike (236, swift) over a quickened Chain Lightning with Stormbolts
                // after it (2,404); Orvath's swift Grease (412) and then Eruption (488) rightly beat a quickened Blindness (557).
                var decide = Body(engine, "Decide");
                var over = Body(engine, "QuickenedOverSwift");
                var couple = Body(engine, "CoupleMetamagicRods");
                var quickens = candidate.GetField(nameof(Candidate.RodQuickens), Hidden);
                CheckAll("a spell a Quicken rod is on for takes the swift action: a swift action taken first is weighed against it " +
                         "(the quickened turn against the swift action and the best main action left), and the played numbers come " +
                         "out as they should (Chain Lightning over Cold Ice Strike; swift Grease and Eruption over a quickened Blindness)",
                    quickens != null, decide.Contains(engine.GetMethod("QuickenedOverSwift", Hidden)),
                    Calls(over, typeof(MetamagicRodRules), nameof(MetamagicRodRules.QuickenedTurnWins)),
                    couple.Contains(quickens), Calls(couple, typeof(Kingmaker.UnitLogic.Abilities.AbilityData), "HasMetamagic"),
                    MetamagicRodRules.QuickenedTurnWins(2403.9f, 235.9f, 1315.0f),
                    !MetamagicRodRules.QuickenedTurnWins(557.0f, 411.7f, 488.2f));

                // ★ v1.0.0 (author question: are rods used carefully?). A rod's charges are its item's (three a day, restored on
                // rest; ActivatableAbilityResourceLogic spends the item's charge when it names no resource), and a charge is
                // kept for hard fights and big spells (MetamagicRodRules.ChargeKeep), in both the paired and the probed rods.
                var rodItems = new List<Kingmaker.Blueprints.Items.Equipment.BlueprintItemEquipment>();
                foreach (var bp in blueprints)
                {
                    if (!(bp is Kingmaker.Blueprints.Items.Equipment.BlueprintItemEquipment equipment)) continue;
                    var toggle = equipment.ActivatableAbility;
                    if (toggle == null || TacticalEngine.RodMechanicsOf(toggle) == null) continue;
                    rodItems.Add(equipment);
                }
                bool Resource(Kingmaker.Blueprints.Items.Equipment.BlueprintItemEquipment i) =>
                    i.ActivatableAbility.GetComponent<Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityResourceLogic>()?.RequiredResource != null;
                int resourced = rodItems.Count(Resource);
                int unlimited = rodItems.Count(i => !Resource(i) && !i.SpendCharges);
                int restored = rodItems.Count(i => !Resource(i) && i.SpendCharges && i.RestoreChargesOnRest);
                int lasting = rodItems.Count(i => !Resource(i) && i.SpendCharges && !i.RestoreChargesOnRest);
                int three = rodItems.Count(i => !Resource(i) && i.SpendCharges && i.RestoreChargesOnRest && i.Charges == 3);
                var charges = Body(engine, "RodCharges");
                var keepBody = Body(engine, "RodChargeKeep");
                var probes = Body(engine, "AddRodProbes");
                var rodRules = typeof(MetamagicRodRules);
                CheckAll($"rod charges: {rodItems.Count} rod items - {restored} spend item charges restored on rest ({three} of them " +
                         $"three), {lasting} item charges that never come back (priced as the last one), {resourced} an ability " +
                         $"resource, {unlimited} nothing; the engine reads them so, a boss and the spell level against the rod's and " +
                         "the caster's top, in the paired and the probed rods",
                    rodItems.Count >= 46, three >= 30, restored + lasting + resourced + unlimited == rodItems.Count,
                    lasting > 0 && unlimited > 0 && resourced > 0,
                    charges.Any(m => m.Name == "get_Charges") && charges.Any(m => m.Name == "get_RequiredResource") &&
                    charges.Any(m => m.Name == "GetResourceAmount") && charges.Any(m => m.Name == "RestoreChargesOnRest") &&
                    charges.Any(m => m.Name == "SpendCharges"),
                    // ★ v1.0.2: the caster's top is the highest level it can still cast with the rod (RodCastLevels, V101-REVIEW).
                    Calls(keepBody, rodRules, nameof(MetamagicRodRules.ChargeKeep)) && Calls(keepBody, engine, "RodCastLevels") &&
                    Calls(keepBody, engine, "ResourcesEndWithUnit"),
                    Calls(couple, engine, "RodChargeKeep") && Calls(couple, engine, "BossFight"),
                    Calls(probes, engine, "RodChargeKeep") && Calls(probes, rodRules, nameof(MetamagicRodRules.WithRodValue)));
                CheckAll("rc1 rod uses: kept for harder fights - Maximize on Cure Moderate Wounds (difficulty 0.13), Quicken on " +
                         "Magic Missile (0.29, level 1 of 6), Empower on Fire Snake at 0.32 (+25.3, under a point kept); spent at " +
                         "full value - quickened Controlled Fireball (2.0, 36 enemies), quickened Cure Moderate Wounds (1.72), any " +
                         "boss fight",
                    MetamagicRodRules.ChargeKeep(0.13f, false, 3, 3, 2, 6) == 0f,
                    MetamagicRodRules.ChargeKeep(0.29f, false, 3, 3, 1, 6) == 0f,
                    !MetamagicRodRules.Pays(MetamagicRodRules.Worth(25.3f, MetamagicRodRules.ChargeKeep(0.32f, false, 3, 3, 5, 6)), 50f),
                    MetamagicRodRules.ChargeKeep(2.0f, false, 1, 3, 5, 6) == 1f,
                    MetamagicRodRules.ChargeKeep(1.72f, false, 2, 3, 2, 6) == 1f,
                    MetamagicRodRules.ChargeKeep(0.3f, true, 1, 3, 1, 6) == 1f,
                    MetamagicRodRules.ChargeKeep(0.6f, false, 5, 5, 6, 6, false) < MetamagicRodRules.ChargeKeep(0.6f, false, 5, 5, 6, 6));

                // (2) Settings files of earlier versions through the reader the game uses (Load -> FromJson).
                var load = Body(typeof(ModSettings), "Load");
                Check(Calls(load, typeof(ModSettings), nameof(ModSettings.FromJson)),
                      "ModSettings.Load reads settings.json through FromJson (the one-time default changes and Sanitize in one place)");

                var a = ModSettings.FromJson(V0319);
                var seelah = a?.PeekSettings("seelah");
                var lann = a?.PeekSettings("lann");
                var ember = a?.PeekSettings("ember");
                var broken = a?.PeekSettings("broken");
                CheckAll("v0.3.19 settings: the player's choices kept (Korean panel, main character controlled, real time off, no " +
                         "potions, pets without items), the two old toggle switches read as one (one was off: the AI manages none), " +
                         "summon control and after-combat and in-combat dismissal switched on once, the old real-time engine ignored",
                    a != null, a?.UILanguage == Language.Korean, a?.ControlMainCharacter == true, a?.EnableInRealTime == false,
                    a?.UsePotions == false, a?.PetsUseItems == false, a?.AiManagesToggles == false,
                    a?.ControlSummons == true, a?.SummonControlDefaultApplied == true,
                    a?.AutoDismissPartyHazardsAfterCombat == true, a?.AfterCombatDismissDefaultApplied == true,
                    a?.DismissPartyHazardsInCombat == true, a?.InCombatDismissDefaultApplied == true);
                CheckAll("v0.3.19 characters: roles 0/1/2 stay DPS/Tank/Support with their ranges, spell policies and friendly-fire " +
                         "choice; a heal threshold of 200 is clamped to 80, a decision interval of -1 to 0.2 s, a potion threshold of 5 to " +
                         "10; a role number never defined becomes DPS, a row without an id takes its key, a null row is dropped",
                    seelah?.Role == AIRole.Tank, seelah?.RangePreference == RangePreference.Melee, seelah?.HealAtHPPercent == 80,
                    seelah?.SpellPolicy == SpellResourcePolicy.Progressive, seelah?.AvoidFriendlyFire == false,
                    lann?.Role == AIRole.DPS, lann?.RangePreference == RangePreference.Ranged,
                    ember?.Role == AIRole.Support, ember?.SpellPolicy == SpellResourcePolicy.Standard,
                    broken?.Role == AIRole.DPS, broken?.CharacterId == "broken",
                    a?.CharacterSettings != null && !a.CharacterSettings.ContainsKey("gone"),
                    Math.Abs((a?.RealTimeDecisionInterval ?? 0f) - SettingsSanitizer.MinDecisionInterval) < 1e-4f,
                    a?.PotionHealThresholdPercent == SettingsSanitizer.MinPotionHealPercent);

                var b = ModSettings.FromJson(V0550);
                var arueshalae = b?.PeekSettings("arueshalae");
                var nenio = b?.PeekSettings("nenio");
                CheckAll("v0.5.50 settings: summon control saved off after its default changed stays off, the unified toggle switch " +
                         "is kept, after-combat and in-combat dismissal are switched on once, Pure Mage, a pending suggestion, ranges, roles and " +
                         "the trap and Wrath Tactics switches are kept; a blocklist entry without a blueprint GUID is dropped, the " +
                         "valid ones kept",
                    b != null, b?.ControlSummons == false, b?.AiManagesToggles == true, b?.AutoDismissPartyHazardsAfterCombat == true,
                    b?.DismissPartyHazardsInCombat == true,
                    b?.SteerPlayerWalksAroundTraps == false, b?.WrathTacticsFirst == false, b?.EnableDebugLogging == true,
                    Math.Abs((b?.RealTimeDecisionInterval ?? 0f) - 0.8f) < 1e-4f, b?.PotionHealThresholdPercent == 40,
                    arueshalae?.Role == AIRole.DPS, arueshalae?.RangePreference == RangePreference.Ranged,
                    arueshalae?.BlockedAbilities?.Count == 1, nenio?.PureMage == true, nenio?.Role == AIRole.Support,
                    nenio?.SuggestionPending == true, b?.SharedBlockedAbilities?.Count == 1);

                var c = ModSettings.FromJson(V0670);
                var camellia = c?.PeekSettings("camellia");
                CheckAll("v0.6.70 settings: Korean panel, toggles left to the player, a Support in melee with the Aggressive " +
                         "spell policy and a 45 % heal threshold kept; after-combat and in-combat dismissal switched on once",
                    c != null, c?.UILanguage == Language.Korean, c?.AiManagesToggles == false, camellia?.Role == AIRole.Support,
                    camellia?.RangePreference == RangePreference.Melee, camellia?.SpellPolicy == SpellResourcePolicy.Aggressive,
                    camellia?.HealAtHPPercent == 45, c?.AutoDismissPartyHazardsAfterCombat == true,
                    c?.DismissPartyHazardsInCombat == true);

                // ★ v1.0.0: a v0.9.0 file saved in-combat dismissal off (then the default) without the marker: switched on once.
                var d = ModSettings.FromJson(V090);
                CheckAll("v0.9.0 settings: in-combat dismissal saved off under the old default is switched on once (it is on by " +
                         "default from v1.0.0); after-combat dismissal left off by the player stays off; the Controller role kept",
                    d != null, d?.DismissPartyHazardsInCombat == true, d?.InCombatDismissDefaultApplied == true,
                    d?.AutoDismissPartyHazardsAfterCombat == false, d?.PeekSettings("nenio")?.Role == AIRole.Controller);

                // v1.0.0, written by this version: every choice survives a save and a load, the new roles included; a
                // language or role number from a newer file falls back.
                var fresh = new ModSettings { UILanguage = Language.Japanese, AutoDismissPartyHazardsAfterCombat = false,
                                              DismissPartyHazardsInCombat = false, UseResurrectionItems = true };
                fresh.GetOrCreateSettings("woljif", "Woljif").Role = AIRole.Balanced;
                var nenioNow = fresh.GetOrCreateSettings("nenio", "Nenio");
                nenioNow.Role = AIRole.Controller;
                nenioNow.MagicFusionOnly = true;
                var round = ModSettings.FromJson(Newtonsoft.Json.JsonConvert.SerializeObject(fresh));
                var newer = ModSettings.FromJson("{\"UILanguage\":42,\"CharacterSettings\":{\"x\":{\"CharacterId\":\"x\",\"Role\":9}}}");
                CheckAll("v1.0.0 settings saved and loaded by this version: Japanese panel, after-combat and in-combat dismissal left " +
                         "off by the player, resurrection items on, Balanced and Controller roles and Magic Fusion only " +
                         "kept; a newer file's unknown language falls back to English and its unknown role to DPS",
                    round != null, round?.UILanguage == Language.Japanese, round?.AutoDismissPartyHazardsAfterCombat == false,
                    round?.DismissPartyHazardsInCombat == false, round?.UseResurrectionItems == true,
                    round?.PeekSettings("woljif")?.Role == AIRole.Balanced, round?.PeekSettings("nenio")?.Role == AIRole.Controller,
                    round?.PeekSettings("nenio")?.MagicFusionOnly == true,
                    newer?.UILanguage == Language.English, newer?.PeekSettings("x")?.Role == AIRole.DPS);

                // (3) The settings panel at any UI scale: every size goes through UiScale (UMM's factor), so text and boxes grow
                // together from 0.8x to 1.5x; no fixed GUILayout size, no font size or rich-text size set without it.
                var modAssembly = typeof(ModSettings).Assembly;
                var uiTypes = new[] { "CompanionAI_Pathfinder.UI.MainUI", "CompanionAI_Pathfinder.UI.AbilityBlocklistUI" }
                    .Select(n => modAssembly.GetType(n)).ToList();
                var uiScale = modAssembly.GetType("CompanionAI_Pathfinder.UI.UiScale");
                var fixedSizes = new HashSet<string> { "Width", "Height", "MinWidth", "MaxWidth", "MinHeight", "MaxHeight", "Space" };
                var direct = new List<string>();
                int fontSetters = 0, scaledFonts = 0, uiMethods = 0;
                foreach (var type in uiTypes.Where(t => t != null))
                    foreach (var holder in new[] { type }.Concat(type.GetNestedTypes(Hidden)))
                        foreach (var method in holder.GetMethods(Hidden).Cast<MethodBase>().Concat(holder.GetConstructors(Hidden)))
                        {
                            List<MemberInfo> body;
                            try { body = SaveBoostCheck.ReferencedMembers(method).ToList(); }
                            catch { continue; }
                            uiMethods++;
                            foreach (var m in body)
                                if (m.DeclaringType?.FullName == "UnityEngine.GUILayout" && fixedSizes.Contains(m.Name))
                                    direct.Add(holder.Name + "." + method.Name + " -> GUILayout." + m.Name);
                            if (body.Any(m => m.DeclaringType?.FullName == "UnityEngine.GUIStyle" && m.Name == "set_fontSize"))
                            {
                                fontSetters++;
                                if (body.Any(m => m.DeclaringType == uiScale && m.Name == "Font")) scaledFonts++;
                            }
                        }
                CheckAll($"the settings panel at UMM's UI scale: {uiMethods} panel methods read, no fixed GUILayout size outside " +
                         $"UiScale{(direct.Count > 0 ? " (" + string.Join(", ", direct.Take(4)) + ")" : "")}, {scaledFonts} of " +
                         $"{fontSetters} font sizes set through UiScale.Font",
                    uiTypes.All(t => t != null), uiScale != null, uiMethods > 50, direct.Count == 0, fontSetters > 0,
                    scaledFonts == fontSetters);

                bool complete = Localization.HasAllLanguages(out string missing);
                Check(complete, "every panel string exists in all ten languages with the same format placeholders, and no " +
                                "translation names a key the panel does not have" + (complete ? "" : " - missing: " + missing));
            }
            catch (Exception ex)
            {
                Check(false, "V100-RC check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Insert(0, $"V100-RC: {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }

        /// <summary>
        /// ★ v1.0.0 RC: the release gate over the whole report - no FAILED line in any section, the load within its
        /// allowance, and every section the roadmap names present (ITEM-READING with 0 flat guesses).
        /// </summary>
        internal static string Gate(string report, int sectionFailures, int loadFailures, int allowedLoadFailures)
        {
            var required = new[] { "ITEM-READING", "FUSION-COVERAGE", "SUMMON-KITS", "V070-ROLES", "V080-DISMISS-AREA",
                                   "V090-M4 ", "V090-M4B", "V090-M4C", "V100-RC", "V101-REVIEW", "V103-FEEDBACK", "V103-MODS", "V103-REVIEW4", "V103-REVIEW5", "V103-REVIEW6", "V103-RELEASE", "V104-CHOICES", "V104-CHOICES2", "V105-REVIEW", "V106-REVIEW", "V106-REVIEW2", "V106-REVIEW3", "V106-RELEASE", "V107-REVIEW", "V107-REVIEW2", "V107-REVIEW3", "V108-REVIEW", "V108-SHADOW", "V108-REVIEW3", "V108-RELEASE", "UNREAD-REASONS" };
            var absent = required.Where(r => report.IndexOf(Environment.NewLine + r, StringComparison.Ordinal) < 0 &&
                                             !report.StartsWith(r, StringComparison.Ordinal)).ToList();
            int failedLines = report.Split('\n').Count(l => l.Contains(" FAILED") || l.Contains("FAILED:"));
            bool flatGuesses = report.Contains(" 0 flat guess,");
            bool rodsLingering = report.Contains("metamagic rods read by their MetamagicRodMechanics") &&
                                 report.Contains("Lingering Performance");
            bool onMiss = report.Contains("on-miss triggers read");
            bool teamCombo = report.IndexOf("partner", StringComparison.OrdinalIgnoreCase) >= 0;
            bool ok = sectionFailures == 0 && failedLines == 0 && loadFailures <= allowedLoadFailures && absent.Count == 0 &&
                      flatGuesses && rodsLingering && onMiss && teamCombo;
            return "RELEASE-GATE " + (ok ? "passed" : "FAILED") + $": section failures {sectionFailures}, FAILED lines {failedLines}, " +
                   $"blueprints failing to load {loadFailures} (allowed {allowedLoadFailures}), required sections " +
                   (absent.Count == 0 ? "all present" : "missing " + string.Join(", ", absent)) +
                   $", item reading with 0 flat guesses {(flatGuesses ? "yes" : "no")}, rods and lingering {(rodsLingering ? "yes" : "no")}, " +
                   $"on-miss {(onMiss ? "yes" : "no")}, team plays {(teamCombo ? "yes" : "no")}";
        }
    }
}
