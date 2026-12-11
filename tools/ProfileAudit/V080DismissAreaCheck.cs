using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using CompanionAI_Pathfinder.UI;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Newtonsoft.Json;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.8.0 Slice 3.1: verifies stock DismissAreaEffect &amp; DismissInfusionAbility blueprint detection,
    /// AutoDismissPartyHazardsAfterCombat settings + EN/KO localization, compiled IL routes for combat and post-combat
    /// dismissal + lane-block tracking, and zero-allocation warm AreaDismissRules checks.
    /// </summary>
    internal static class V080DismissAreaCheck
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float WarmPass(int seed)
        {
            float sum = AreaDismissRules.CombatDismissWorth((seed & 1) == 0 ? 4f : 0f, (seed & 2) == 0 ? 0 : 1, 1, 7.5f, 1f, 0.15f);
            if (AreaDismissRules.ShouldAutoDismissOutOfCombat(true, true, false, true, true, true, true, true, false, seed & 1))
                sum += 1f;
            if (!AreaDismissRules.ShouldThrottleOocAttempt(12f, 10f))
                sum += 1f;
            if (AreaDismissRules.IsLaneBlockActive((seed & 4) == 0, 10d, 20d, 3, 3, 0.3f))
                sum += 1f;
            return sum;
        }

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            var lines = new List<string>();
            int failed = 0;
            void Check(bool valid, string detail)
            {
                if (!valid) failed++;
                lines.Add("V080-DISMISS-AREA " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            try
            {
                var abilities = loaded.OfType<BlueprintAbility>().ToList();
                var dismissSpell = abilities.FirstOrDefault(a => a.AssetGuid.ToString() == "97a23111df7547fd8f6417f9ba9b9775"); // DismissAreaEffect
                var dismissInfusion = abilities.FirstOrDefault(a => a.AssetGuid.ToString() == "feba4322f7614276a69efece6d5093c3"); // DismissInfusionAbility
                var fireball = abilities.FirstOrDefault(a => a.name == "Fireball");
                var dispelPoint = abilities.FirstOrDefault(a => a.name == "DispelMagicPoint");
                var grease = abilities.FirstOrDefault(a => a.name == "Grease");
                var mageArmor = abilities.FirstOrDefault(a => a.name == "MageArmor");

                var pSpell = dismissSpell != null ? AbilityProfile.Get(dismissSpell) : null;
                var pInfusion = dismissInfusion != null ? AbilityProfile.Get(dismissInfusion) : null;
                var pFire = fireball != null ? AbilityProfile.Get(fireball) : null;
                var pDispel = dispelPoint != null ? AbilityProfile.Get(dispelPoint) : null;
                var pGrease = grease != null ? AbilityProfile.Get(grease) : null;
                var pArmor = mageArmor != null ? AbilityProfile.Get(mageArmor) : null;

                Check(pSpell != null && pSpell.IsAreaDismiss && pSpell.HasDetectableEffect &&
                      pInfusion != null && pInfusion.IsAreaDismiss && pInfusion.HasDetectableEffect &&
                      (pFire == null || !pFire.IsAreaDismiss) &&
                      (pDispel == null || !pDispel.IsAreaDismiss) &&
                      (pGrease == null || !pGrease.IsAreaDismiss) &&
                      (pArmor == null || !pArmor.IsAreaDismiss),
                    "Stock blueprints: DismissAreaEffect and DismissInfusionAbility detected as IsAreaDismiss with HasDetectableEffect while Fireball/DispelMagicPoint/Grease/MageArmor remain false");

                // ★ v0.8.0 review2 (author request): after-combat dismissal on by default, in-combat dismissal its own
                // setting; an older file is switched on once (SettingsSanitizer.SavedBefore). ★ v1.0.0 (author request):
                // in-combat dismissal on by default too, older files switched on once.
                var fresh = new ModSettings();
                var legacy = JsonConvert.DeserializeObject<ModSettings>("{}");
                fresh.AutoDismissPartyHazardsAfterCombat = false;
                fresh.DismissPartyHazardsInCombat = false;
                var roundTrip = JsonConvert.DeserializeObject<ModSettings>(JsonConvert.SerializeObject(fresh));

                var savedLang = Localization.CurrentLanguage;
                bool stringsOk;
                try
                {
                    Localization.CurrentLanguage = Language.English;
                    stringsOk = true;
                    foreach (Language lang in Enum.GetValues(typeof(Language)))
                    {
                        Localization.CurrentLanguage = lang;
                        foreach (var key in new[] { "AutoDismissPartyHazardsAfterCombat", "AutoDismissPartyHazardsAfterCombatDesc",
                                                    "DismissPartyHazardsInCombat", "DismissPartyHazardsInCombatDesc" })
                        {
                            string text = Localization.Get(key);
                            stringsOk &= !string.IsNullOrEmpty(text) && text != key;
                        }
                    }
                }
                finally
                {
                    Localization.CurrentLanguage = savedLang;
                }

                var oldOff = ModSettings.FromJson("{\"AutoDismissPartyHazardsAfterCombat\":false,\"DismissPartyHazardsInCombat\":false}");
                var chosenOff = ModSettings.FromJson("{\"AfterCombatDismissDefaultApplied\":true,\"InCombatDismissDefaultApplied\":true," +
                                                     "\"AutoDismissPartyHazardsAfterCombat\":false,\"DismissPartyHazardsInCombat\":false}");
                Check(new ModSettings().AutoDismissPartyHazardsAfterCombat && new ModSettings().DismissPartyHazardsInCombat &&
                      legacy != null && legacy.AutoDismissPartyHazardsAfterCombat && legacy.DismissPartyHazardsInCombat &&
                      roundTrip != null && !roundTrip.AutoDismissPartyHazardsAfterCombat && !roundTrip.DismissPartyHazardsInCombat &&
                      oldOff != null && oldOff.AutoDismissPartyHazardsAfterCombat && oldOff.DismissPartyHazardsInCombat &&
                      chosenOff != null && !chosenOff.AutoDismissPartyHazardsAfterCombat && !chosenOff.DismissPartyHazardsInCombat &&
                      SettingsSanitizer.SavedBefore("{\"AutoDismissPartyHazardsAfterCombat\":false}", nameof(ModSettings.AfterCombatDismissDefaultApplied)) &&
                      !SettingsSanitizer.SavedBefore("{\"AfterCombatDismissDefaultApplied\":true}", nameof(ModSettings.AfterCombatDismissDefaultApplied)) &&
                      SettingsSanitizer.SavedBefore("{\"DismissPartyHazardsInCombat\":false}", nameof(ModSettings.InCombatDismissDefaultApplied)) &&
                      stringsOk,
                    "Settings & UI strings (review2, v1.0.0): after-combat and in-combat dismissal default on (older files switched on once, a file with the markers keeps the player's off), both round-trip a player's choice and have strings in every language");

                var engine = typeof(TacticalEngine);
                var rt = typeof(RealTimeController);
                var patches = typeof(CombatPatches);
                var updater = typeof(PreBuffUpdater);
                var mainUi = typeof(MainUI);

                bool Calls(Type t, string method, string targetName)
                {
                    string tag = "<" + method + ">";
                    foreach (var m in t.GetMethods(All).Where(m => m.Name == method || m.Name.Contains(tag)))
                        if (SaveBoostCheck.ReferencedMembers(m).Any(r => r.Name == targetName))
                            return true;
                    return false;
                }

                Check(Calls(engine, "EvaluateAbility", "EvaluateAreaDismiss") &&
                      Calls(engine, "EvaluateAreaDismiss", "CollectDismissPoints") &&
                      Calls(engine, "EvaluateAreaDismiss", "AreaDismissValue") &&
                      Calls(engine, "AreaDismissValue", "TryResolveDismissedAreas") &&
                      Calls(engine, "AreaDismissValue", "AreaRemovalWorth") &&
                      Calls(engine, "AreaDismissValue", "CombatDismissWorth") &&
                      Calls(engine, "AreaDismissValue", "BlockedAllyWeight") &&
                      Calls(engine, "EvaluateAbility", "get_DismissPartyHazardsInCombat") &&
                      !Calls(engine, "PlanApproachMiss", "NoteAreaLaneBlock") &&
                      Calls(engine, "Decide", "NoteConfirmedLaneBlocks") &&
                      Calls(engine, "NoteConfirmedLaneBlocks", "IsLaneBlockConfirmed") &&
                      Calls(engine, "NoteConfirmedLaneBlocks", "NoteAreaLaneBlock"),
                    "Combat IL routes (review2): EvaluateAbility reads DismissPartyHazardsInCombat -> EvaluateAreaDismiss -> CollectDismissPoints/AreaDismissValue -> TryResolveDismissedAreas/CombatDismissWorth/BlockedAllyWeight; lane blocks only from Decide -> NoteConfirmedLaneBlocks (not PlanApproachMiss)");

                Check(Calls(patches, "OnPartyCombatEnd", "DismissPartyHazardsOutOfCombat") &&
                      Calls(updater, "Update", "DismissPartyHazardsOutOfCombat") &&
                      Calls(rt, "DismissPartyHazardsOutOfCombat", "ShouldAutoDismissOutOfCombat") &&
                      Calls(rt, "DismissPartyHazardsOutOfCombat", "IsPartyHazardForPostCombatDismiss") &&
                      Calls(rt, "DismissPartyHazardsOutOfCombat", "Blocks") &&
                      Calls(mainUi, "DrawCombatModeSettings", "set_AutoDismissPartyHazardsAfterCombat") &&
                      Calls(mainUi, "DrawCombatModeSettings", "set_DismissPartyHazardsInCombat"),
                    "Post-combat & UI IL routes: OnPartyCombatEnd/PreBuffUpdater -> DismissPartyHazardsOutOfCombat -> ShouldAutoDismissOutOfCombat/IsPartyHazardForPostCombatDismiss/UserAbilityPolicy.Blocks, and MainUI persists AutoDismissPartyHazardsAfterCombat");

                bool mathOk = AreaDismissRules.CombatDismissWorth(-4f, 1, 2, 20f, 1f, 0.15f) == 0f &&
                              Math.Abs(AreaDismissRules.CombatDismissWorth(12f, 1, 2, 20f, 1f, 0.15f) - 12f) < 1e-4f &&
                              Math.Abs(AreaDismissRules.CombatDismissWorth(0f, 0, 1, 1f, 1f, 0.15f) - 1.15f) < 1e-4f &&
                              !AreaDismissRules.ShouldAutoDismissOutOfCombat(false, true, false, true, true, true, true, true, false, 0) &&
                              AreaDismissRules.ShouldAutoDismissOutOfCombat(true, true, false, true, true, true, true, true, false, 2) &&
                              !AreaDismissRules.ShouldAutoDismissOutOfCombat(true, true, false, true, true, true, true, true, false, 3);

                float sink = 0f;
                for (int i = 0; i < 64; i++) sink += WarmPass(i);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) sink += WarmPass(i);
                long alloc = GC.GetAllocatedBytesForCurrentThread() - before;

                Check(mathOk && alloc == 0L && sink > 0f,
                    $"Value & allocation: AreaDismissRules contracts match and 10,000 warm calls allocated {alloc} bytes");
            }
            catch (Exception ex)
            {
                Check(false, $"unexpected exception: {ex.GetType().Name}: {ex.Message}");
            }

            failures = failed;
            return lines;
        }
    }
}
