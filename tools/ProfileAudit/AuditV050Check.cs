using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Core.TurnBased;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Designers;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Commands.Base;
using Newtonsoft.Json;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.5.0 audit remediation checks (docs/AUDIT_V050_REMEDIATION.md): verifies native contracts, compiled routes,
    /// and pure value cases for every finding remediated in the v0.5.0 programme.
    /// </summary>
    internal static class AuditV050Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int failed = 0;
            void Check(bool valid, string detail)
            {
                if (!valid) failed++;
                lines.Add("AUDIT-V050 " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            IEnumerable<MemberInfo> Members(Type owner, string method)
            {
                if (owner == null) yield break;
                string tag = "<" + method + ">";
                foreach (var m in owner.GetMethods(all).Where(m => m.Name == method || m.Name.Contains(tag)))
                    foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                foreach (var nested in owner.GetNestedTypes(all))
                {
                    if (nested.Name.StartsWith(tag, StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                    else if (nested.Name.StartsWith("<>c", StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all).Where(m => m.Name.Contains(tag)))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                }
            }
            bool Calls(Type owner, string method, string name) => Members(owner, method).Any(member => member.Name == name);

            var engine = typeof(TacticalEngine);
            var rt = typeof(RealTimeController);
            var tb = typeof(TurnBasedController);
            var patches = typeof(TurnBasedPatches);
            var dispatcher = typeof(CommandDispatcher);
            var trace = typeof(CommandTrace);

            // --- LOGIC-01: Soul Power native AbilityTargetsAround parity + OOC no-progress guard ---
            var selectMembers = Members(typeof(AbilityTargetsAround), "Select").ToList();
            Check(selectMembers.Any(m => m.DeclaringType == typeof(GameHelper) && m.Name == "GetTargetsAround") &&
                  selectMembers.Any(m => m.Name == "get_EyePosition") &&
                  selectMembers.Any(m => m.Name == "CanTargetFriends"),
                  "LOGIC-01 native: AbilityTargetsAround.Select uses GameHelper.GetTargetsAround from EyePosition and checks CanTargetFriends");
            Check(Calls(engine, "ReadSoulHarvest", "GetTargetsAround") &&
                  Calls(engine, "ReadSoulHarvest", "get_EyePosition") &&
                  Calls(engine, "ReadSoulHarvest", "PassesCanTargetFriends") &&
                  Calls(engine, "ReadSoulHarvest", "AreaReaches") &&
                  Calls(rt, "HarvestMayStart", "MadeProgress") &&
                  Calls(rt, "HarvestMayStart", "MayRetryAfterNoProgress"),
                  "LOGIC-01 route: ReadSoulHarvest matches native GetTargetsAround/CanTargetFriends and HarvestMayStart guards no-progress casts");
            var stalled = new SoulHarvestSnapshot(1, 2, 1, 5, 47);
            Check(!SoulHarvestRules.MadeProgress(stalled, stalled) &&
                  !SoulHarvestRules.MayRetryAfterNoProgress(1, stalled, stalled) &&
                  SoulHarvestRules.MadeProgress(stalled, new SoulHarvestSnapshot(0, 0, 0, 2, 12)),
                  "LOGIC-01 value: Orvath's zero-progress OOC Soul Power stops at 1 acted cast and resets when burn/souls change");

            // --- LOGIC-02: TurnedAllies excluded from weapons, weapon sets, Mobility, OffenceOf, and Shifter's Fury ---
            Check(Calls(engine, "AddWeaponCandidates", "TurnedAllies") &&
                  Calls(engine, "AddWeaponSetCandidate", "TurnedAllies") &&
                  Calls(engine, "OffenceOf", "TurnedAllies") &&
                  Calls(engine, "AddShifterFuryCandidates", "TurnedAllies") &&
                  Calls(engine, "AddMobilityCandidate", "SparesTurnedAlly") &&
                  Calls(engine, "AddMobilityCandidate", "PolicyBlocks") &&
                  Calls(engine, "AddMobilityCandidate", "PointlessAgainstHelpless"),
                  "LOGIC-02 route: TurnedAllies filtered in weapon/weapon-set/OffenceOf/Shifter's Fury builders and AddMobilityCandidate mirrors Decide");

            // --- SAFE-01: Manual player orders (CreatedByPlayer) respected in TB & RT (Author Decision #1) ---
            Check(typeof(UnitCommand).GetProperty("CreatedByPlayer", all) != null &&
                  typeof(IUnitCommandActHandler).IsAssignableFrom(trace),
                  "SAFE-01 native: UnitCommand.CreatedByPlayer exists and CommandTrace subscribes to IUnitCommandActHandler");
            Check(Calls(dispatcher, "IsPlayerCommand", "get_CreatedByPlayer") &&
                  Calls(tb, "ProcessTurn", "TurnDecision") &&
                  Calls(typeof(TurnBasedPlayerOrderPatch), "Prefix", "IgnoreInTurnBased") &&
                  Calls(typeof(TurnBasedPlayerOrderPatch), "Prefix", "DrivesInTurnBased") &&
                  Calls(typeof(TurnBasedPlayerOrderPatch), "Prefix", "get_InPlayerClickScope") &&
                  Calls(tb, "ProcessTurn", "HasPlayerCommand") &&
                  Calls(tb, "IsClearableLeftover", "IsClearableLeftover") &&
                  Calls(rt, "ProcessUnit", "RealTimeShouldStandAside") &&
                  Calls(rt, "ProcessUnit", "CanDropUnstarted") &&
                  Calls(rt, "DropUnstartableWhileNauseated", "IsPlayerCommand"),
                  "SAFE-01 route (review3): TB drops player orders for AI-driven units at UnitCommands.Run and skips leftovers/auto-end while a player command runs; RT stands aside during and one interval after player orders");
            Check(PlayerOrderRules.ShouldSkipAutoEnd(true) && !PlayerOrderRules.ShouldSkipAutoEnd(false) &&
                  PlayerOrderRules.IgnoreInTurnBased(true, false, true, true) &&
                  !PlayerOrderRules.IgnoreInTurnBased(true, true, true, true) &&
                  !PlayerOrderRules.IgnoreInTurnBased(false, false, true, true) &&
                  !PlayerOrderRules.IgnoreInTurnBased(true, false, true, false) &&
                  !PlayerOrderRules.IsClearableLeftover(true, false, false, true, false, false, false) &&
                  PlayerOrderRules.RealTimeShouldStandAside(false, 10.3f, 10.0f, 0.5f) &&
                  !PlayerOrderRules.RealTimeShouldStandAside(false, 10.6f, 10.0f, 0.5f),
                  "SAFE-01 value (review3): TB ignores real (not simulated) player orders only for AI-driven units, never auto-ends over a running one, keeps player leftovers, and RT pauses one decision interval");

            // --- SAFE-02: CompleteTurn hang backstops (idle mount + stuck running after Finished, zero Status writes) ---
            var completeMembers = Members(patches, "CompleteTurn").ToList();
            Check(Calls(tb, "Wait", "InterruptStuckCommands") &&
                  completeMembers.Any(m => m.Name == "Decide" && m.DeclaringType == typeof(TurnCompletionRules)) &&
                  completeMembers.Any(m => m.Name == "HasPlayerCommand") &&
                  completeMembers.Any(m => m.Name == "ForceToEnd") &&
                  !completeMembers.Any(m => m.Name == "set_Status"),
                  "SAFE-02 route: Wait interrupts stuck non-player commands and CompleteTurn routes through TurnCompletionRules with zero Status writes");
            Check(TurnCompletionRules.Decide(true, true, false, true, false, false, 0f, false) == TurnCompletionRules.Action.InterruptIdleMount &&
                  TurnCompletionRules.Decide(true, false, true, false, true, false, 5f, false) == TurnCompletionRules.Action.InterruptStuckRunning &&
                  TurnCompletionRules.Decide(true, true, false, false, true, false, 5f, true) == TurnCompletionRules.Action.None,
                  "SAFE-02 value: idle mount and post-Finished stuck running commands recover while a running player command is left alone");

            // --- SAFE-03 (straight bugs): Diehard pending-queue check and PreBuffController mode guard ---
            var pendingMembers = Members(rt, "ProcessPendingUnitsQueue").ToList();
            Check(pendingMembers.Any(m => m.Name == "get_IsConscious") &&
                  !pendingMembers.Any(m => m.Name == "get_HPLeft") &&
                  Calls(typeof(PreBuffController), "Tick", "OutOfCombatModeBlock"),
                  "SAFE-03 route: ProcessPendingUnitsQueue checks IsConscious (Diehard safe) and PreBuffController.Tick checks OutOfCombatModeBlock");

            // --- MOD-01: Isolated optional attribute patching in Main.Load ---
            Check(Calls(typeof(Main), "Load", "PatchAttributeClassesIndividually") &&
                  !Calls(typeof(Main), "Load", "PatchAll") &&
                  Calls(typeof(Main), "PatchAttributeClassesIndividually", "CreateClassProcessor"),
                  "MOD-01 route: Main.Load patches each optional attribute patch class individually via CreateClassProcessor");

            // --- DIAG-01: [Faction] back transition + UnusedState companion-reason priority ---
            var witnessGroup = engine.Assembly.GetType("CompanionAI_Pathfinder.Tactics.UnusedWitness+Group");
            Check(Calls(engine, "BuildContext", "ObserveFaction") &&
                  witnessGroup != null && Calls(witnessGroup, "NoteIssued", "NoteIssued"),
                  "DIAG-01 route: BuildContext logs [Faction] back transitions and UnusedWitness uses UnusedState.NoteIssued");

            // --- HYG-01: Combat-boundary static cache clearing + CellFreeAt fail-closed logging ---
            Check(Calls(typeof(CombatMemory), "ResetCombat", "ClearCombatCaches") &&
                  Calls(engine, "CellFreeAt", "FirstThisFight"),
                  "HYG-01 route: ResetCombat clears CombatMath and TacticalEngine entity caches and CellFreeAt logs failures once per fight");

            // --- PERF-01: Hoisted ItemOnSummon + provably-invariant pre-approach scoring + castOrigin DemoralizeUpgrades ---
            var evalMembers = Members(engine, "EvaluateAbility").ToList();
            int summonIdx = evalMembers.FindIndex(m => m.Name == "IsSummon");
            int pruneIdx = evalMembers.FindIndex(m => m.Name == "CanScoreBeforeApproach");
            int approachIdx = evalMembers.FindIndex(m => m.Name == "PlanApproach");
            Check(summonIdx >= 0 && pruneIdx >= 0 && approachIdx >= 0 &&
                  summonIdx < approachIdx && pruneIdx < approachIdx &&
                  evalMembers.Any(m => m.Name == "ShouldSkipApproach") &&
                  Calls(engine, "DemoralizeUpgrades", "MechanicsDistance") &&
                  !Calls(engine, "DemoralizeUpgrades", "DistanceTo"),
                  "PERF-01 route: EvaluateAbility hoists ItemOnSummon and invariant pre-approach scoring ahead of PlanApproach; DemoralizeUpgrades uses castOrigin");
            Check(ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, false, false, false) &&
                  !ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, false, true, false) &&
                  !ApproachPruningRules.CanScoreBeforeApproach(false, false, false, false, false, false, true) &&
                  ApproachPruningRules.ShouldSkipApproach(0f, 1f, 0f) &&
                  ApproachPruningRules.ShouldSkipApproach(4f, 1f, 5f) &&
                  !ApproachPruningRules.ShouldSkipApproach(6f, 1f, 5f),
                  "PERF-01 value: ApproachPruningRules admits position-invariant abilities, excludes Fearsomeness/RT-disrupt, and skips non-positive/sub-itemBar approaches");

            // --- PERF-02: Allocation-free PoisonDoses & SnapshotOf, O(1) IsMountBeingRidden ---
            var snapshotMembers = Members(typeof(RealTimeTactics), "SnapshotOf").ToList();
            var riddenMembers = Members(rt, "IsMountBeingRidden").ToList();
            Check(snapshotMembers.Any(m => m.Name == "CountInsideDanger") &&
                  !snapshotMembers.Any(m => m.Name == "AreasAround") &&
                  riddenMembers.Any(m => m.Name == "get_Rider") &&
                  !riddenMembers.Any(m => m.Name == "get_Units"),
                  "PERF-02 route: SnapshotOf uses allocation-free CountInsideDanger and IsMountBeingRidden checks UnitPartSaddled.Rider in O(1)");
            ValueModel.PoisonDoses(0.65f, 6, 2);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            float doseSink = 0f;
            for (int i = 0; i < 10000; i++) doseSink += ValueModel.PoisonDoses(0.65f, 6, 2);
            long doseAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            Check(doseAlloc == 0 && Math.Abs(ValueModel.PoisonDoses(0.5f, 4, 2) - 2.625f) < 1e-4f && doseSink > 10000f,
                  $"PERF-02 value/alloc: ValueModel.PoisonDoses 10000 warm calls allocated {doseAlloc} bytes");

            // --- LOGIC-03: Refined slots-before-items BookCopyRules ---
            Check(Calls(engine, "HasAvailableBookCopy", "SlotCopyDominatesItem") &&
                  Calls(engine, "HasAvailableBookCopy", "ParamsOf") &&
                  Calls(engine, "HasAvailableBookCopy", "EffectiveSlotLevel") &&
                  Calls(engine, "Decide", "FilterDeferredBookCopyItems"),
                  "LOGIC-03 route: HasAvailableBookCopy checks slot affordability/speed/CL/DC via BookCopyRules and Decide resolves Progressive-deferred items");
            Check(BookCopyRules.SlotCopyDominatesItem(true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard, 10, 10, 18, 18, false, out bool def1) && !def1 &&
                  !BookCopyRules.SlotCopyDominatesItem(true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard, 8, 15, 16, 16, false, out _) &&
                  !BookCopyRules.SlotCopyDominatesItem(true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotMove, 10, 10, 18, 18, false, out _) &&
                  !BookCopyRules.SlotCopyDominatesItem(true, true, true, BookCopyRules.SlotStandard, BookCopyRules.SlotStandard, 10, 10, 18, 18, true, out bool def2) && def2,
                  "LOGIC-03 value: equal/stronger ready slot dominates item; higher CL, faster slot, or Progressive-scoped slot lets item compete");

            // --- LOGIC-04: NaN guards + RT critical-ally quiet wake ---
            Check(RiskMath.ChanceAtLeast(float.NaN, 10f) == 0f &&
                  RiskMath.RoundDropChance(10f, float.NaN) == 0f &&
                  !float.IsNaN(ValueModel.PoisonDoses(float.NaN, 3, 2)) &&
                  RealTimePacing.ShouldWake(10.0, 11.5,
                      new RealTimePacing.Snapshot { Hp = 50, Allies = 4, CriticalAllies = 0 },
                      new RealTimePacing.Snapshot { Hp = 50, Allies = 4, CriticalAllies = 1 }) &&
                  snapshotMembers.Any(m => m.Name == "CriticalAllies"),
                  "LOGIC-04 route/value: RiskMath/ValueModel guard NaN and RealTimePacing wakes immediately when an ally drops critical");

            // --- SUM-01: Unconscious summoner stays driven (Author Decision #3), pet-cast summons, PotionForOther threshold ---
            var summonRead = Members(typeof(SummonControl), "Read").ToList();
            var inParty = Members(typeof(SummonControl), "InParty").ToList();
            Check(summonRead.Any(m => m.Name == "get_IsFinallyDead") &&
                  inParty.Any(m => m.Name == "get_IsPet") &&
                  inParty.Any(m => m.Name == "get_PartyAndPets") &&
                  Calls(typeof(CombatMath), "HealThreshold", "HealThresholdFraction") &&
                  Math.Abs(BookCopyRules.HealThresholdFraction(true, 65, 30) - 0.65f) < 1e-4f &&
                  Math.Abs(BookCopyRules.HealThresholdFraction(false, 65, 30) - 0.50f) < 1e-4f,
                  "SUM-01 route/value: SummonControl drives summons of unconscious summoners and party pets; PotionForOther uses PotionHealThresholdPercent");

            // --- LEG-01: Legacy real-time engine removed; old settings.json stays compatible; Author Decision #5 ---
            var modAsm = typeof(TacticalEngine).Assembly;
            var retiredTypes = new[]
            {
                "CompanionAI_Pathfinder.Core.DecisionEngine.UnifiedDecisionEngine",
                "CompanionAI_Pathfinder.Core.DecisionEngine.CombatPhaseDetector",
                "CompanionAI_Pathfinder.Core.DecisionEngine.PendingActionTracker",
                "CompanionAI_Pathfinder.Core.CombatDataCache",
                "CompanionAI_Pathfinder.Core.FailedAbilityTracker",
                "CompanionAI_Pathfinder.Core.TeamBlackboard",
                "CompanionAI_Pathfinder.Analysis.SituationAnalyzer",
                "CompanionAI_Pathfinder.Analysis.TargetScorer",
                "CompanionAI_Pathfinder.Analysis.CombatRulesAnalyzer",
                "CompanionAI_Pathfinder.Analysis.LineOfSightChecker",
                "CompanionAI_Pathfinder.Planning.MovementPlanner",
                "CompanionAI_Pathfinder.GameInterface.MovementAPI",
                "CompanionAI_Pathfinder.Scoring.UtilityScorer",
                "CompanionAI_Pathfinder.Abstraction.PathfinderUnitAdapter"
            };
            Check(retiredTypes.All(name => modAsm.GetType(name) == null) &&
                  typeof(ModSettings).GetProperty("RealTimeLegacyEngine") == null &&
                  typeof(RealTimeController).GetMethod("ExecuteAIDecision", all) == null &&
                  Calls(typeof(RealTimeController), "ProcessUnit", "Act"),
                  "LEG-01 removal: all retired legacy-engine types, RealTimeLegacyEngine, and ExecuteAIDecision are absent; RT dispatches directly to RealTimeTactics.Act");

            var legacyJson = "{\"RealTimeLegacyEngine\":true,\"ControlCompanions\":false,\"ControlMainCharacter\":true," +
                             "\"EnableInRealTime\":true,\"CharacterSettings\":{\"seelah\":{\"CharacterId\":\"seelah\"," +
                             "\"CharacterName\":\"Seelah\",\"EnableCustomAI\":false}}}";
            var loadedLegacy = JsonConvert.DeserializeObject<ModSettings>(legacyJson);
            Check(loadedLegacy != null && !loadedLegacy.ControlCompanions && loadedLegacy.ControlMainCharacter &&
                  loadedLegacy.EnableInRealTime && loadedLegacy.PeekSettings("seelah") != null &&
                  !loadedLegacy.PeekSettings("seelah").EnableCustomAI,
                  "LEG-01 settings compatibility: legacy settings.json containing RealTimeLegacyEngine=true loads cleanly and preserves all player choices");

            var savedLang = Localization.CurrentLanguage;
            Localization.CurrentLanguage = Language.English;
            string summonDescEn = Localization.Get("ControlSummonsDesc");
            Localization.CurrentLanguage = Language.Korean;
            string summonDescKr = Localization.Get("ControlSummonsDesc");
            Localization.CurrentLanguage = savedLang;

            Check(typeof(GameAPI).GetMethod("GetCurrentRound", all) == null &&
                  typeof(BattlefieldGrid).GetMethod("CellAt", all) != null &&
                  typeof(BattlefieldGrid).GetMethod("ValidateTargetPosition", all) == null &&
                  !summonDescEn.Contains("old real-time engine") &&
                  !summonDescKr.Contains("이전 실시간 엔진"),
                  "LEG-01 stage-3/copy: dead GameAPI/BattlefieldGrid methods pruned (CellAt kept), and ControlSummonsDesc (EN/KR) omits old-engine caveat");

            // --- UI-01: Settings sanitization, null-row hardening, atomic save, retired legacy toggle flags omitted ---
            var corruptJson = "{\"RealTimeDecisionInterval\":-5.0,\"PotionHealThresholdPercent\":999," +
                              "\"CharacterSettings\":{\"bad\":null,\"ok\":{\"CharacterId\":\"\",\"HealAtHPPercent\":250}}," +
                              "\"AiStartsToggles\":true,\"AiSwitchesCombatModes\":false}";
            var sanitized = JsonConvert.DeserializeObject<ModSettings>(corruptJson);
            sanitized.Sanitize();
            var reserialized = JsonConvert.SerializeObject(sanitized, Formatting.None, new JsonSerializerSettings());
            var nullRowContainer = new ModSettings();
            nullRowContainer.CharacterSettings["null_id"] = null;
            var recoveredNull = nullRowContainer.GetOrCreateSettings("null_id", "Recovered");
            var nullDictContainer = new ModSettings { CharacterSettings = null };
            var recoveredDict = nullDictContainer.GetOrCreateSettings("fresh_id", "Fresh");
            Check(Math.Abs(sanitized.RealTimeDecisionInterval - SettingsSanitizer.MinDecisionInterval) < 1e-4f &&
                  sanitized.PotionHealThresholdPercent == SettingsSanitizer.MaxPotionHealPercent &&
                  !sanitized.CharacterSettings.ContainsKey("bad") &&
                  sanitized.CharacterSettings["ok"].HealAtHPPercent == SettingsSanitizer.MaxHealAtHpPercent &&
                  sanitized.CharacterSettings["ok"].CharacterId == "ok" &&
                  recoveredNull != null && recoveredNull.CharacterId == "null_id" &&
                  recoveredDict != null && recoveredDict.CharacterId == "fresh_id" &&
                  !reserialized.Contains("AiStartsToggles") && !reserialized.Contains("AiSwitchesCombatModes") &&
                  Calls(typeof(ModSettings), "Save", "WriteAtomicText") &&
                  Calls(typeof(ModSettings), "Load", "FromJson") && Calls(typeof(ModSettings), "FromJson", "Sanitize"),   // ★ v1.0.0 RC
                  "UI-01 settings safety: Sanitize clamps bounds & removes null rows, GetOrCreateSettings guards nulls, Save uses WriteAtomicText, retired toggle keys stop re-serializing");

            // --- UI-02: Debounced slider flush, debug-log save, PureMage checkbox, Author Decisions #2 & #4, EN/KR parity ---
            var mainUi = typeof(CompanionAI_Pathfinder.UI.MainUI);
            var mainUiDrawMethods = mainUi.GetMethods(all)
                .Where(m => m.Name.StartsWith("Draw", StringComparison.Ordinal) || m.Name == "OnGUI")
                .ToList();
            bool anyDrawCallsEnumGetValues = mainUiDrawMethods
                .SelectMany(m => SaveBoostCheck.ReferencedMembers(m))
                .Any(r => r.DeclaringType == typeof(Enum) && r.Name == "GetValues");
            bool allLangs = Localization.HasAllLanguages(out string missingLangKey);
            var savedLang2 = Localization.CurrentLanguage;
            Localization.CurrentLanguage = Language.English;
            string mcDescEn = Localization.Get("ControlMainCharacterDesc");
            string compDescEn = Localization.Get("ControlCompanionsDesc");
            string healDescEn = Localization.Get("HealAtHPPercentDesc");
            string ffDescEn = Localization.Get("AvoidFriendlyFireDesc");
            Localization.CurrentLanguage = Language.Korean;
            string compDescKr = Localization.Get("ControlCompanionsDesc");
            string healDescKr = Localization.Get("HealAtHPPercentDesc");
            string ffDescKr = Localization.Get("AvoidFriendlyFireDesc");
            Localization.CurrentLanguage = savedLang2;
            Check(allLangs && missingLangKey == null &&
                  !anyDrawCallsEnumGetValues &&
                  Calls(typeof(Main), "OnSaveGUI", "FlushPendingSave") &&
                  Calls(mainUi, "DrawGlobalSettings", "Save") &&
                  Calls(mainUi, "DrawRangePreferenceSelection", "DrawCheckbox") &&
                  Calls(mainUi, "DrawCharacterAISettings", "DrawCharacterSafetyAndHealSettings") &&
                  Calls(mainUi, "DrawCharacterSafetyAndHealSettings", "EffectiveHealSpellThresholdPercent") &&
                  mcDescEn.IndexOf("animal companion", StringComparison.OrdinalIgnoreCase) >= 0 &&
                  compDescEn.IndexOf("pet", StringComparison.OrdinalIgnoreCase) >= 0 &&
                  compDescKr.Contains("동물 동료") &&
                  healDescEn.Contains("35%") && healDescEn.Contains("50%") &&
                  healDescKr.Contains("35%") && healDescKr.Contains("50%") &&
                  ffDescEn.IndexOf("dominated", StringComparison.OrdinalIgnoreCase) >= 0 &&
                  ffDescKr.Contains("지배된"),
                  "UI-02 UI/copy/Author Decisions #2 & #4: EN/KR parity, zero per-frame Enum.GetValues, debounced flush, PureMage scaled checkbox, exposed HealAtHPPercent & AvoidFriendlyFire, MC pet clarity");

            // --- MOD-02: CodexLib toggle locks, Int64 group weight, ExecuteToggle/CommandDispatcher authority, MVID notices ---
            var runInfusion = typeof(CommandDispatcher).GetMethods(all)
                .FirstOrDefault(m => m.Name == "Run" && m.GetParameters().Any(p => p.ParameterType == typeof(Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility)));
            var runInfusionMembers = runInfusion != null ? SaveBoostCheck.ReferencedMembers(runInfusion).ToList() : new List<MemberInfo>();
            Check(Calls(typeof(TacticalEngine), "AddToggleCandidates", "FitsGroupWeight") &&
                  Calls(typeof(TacticalEngine), "StopIfPointless", "CanSwitchOff") &&
                  Calls(typeof(TacticalEngine), "ExecuteToggle", "AllowsIssue") &&
                  Calls(typeof(TacticalEngine), "ExecuteToggle", "CanSwitchOn") &&
                  Calls(typeof(TacticalEngine), "ExecuteToggle", "CanSwitchOff") &&
                  Calls(typeof(TacticalEngine), "ApplyModes", "CanSwitch") &&
                  Calls(typeof(TacticalEngine), "ChooseAttackModes", "CanSwitchOn") &&
                  Calls(typeof(TacticalEngine), "MobilityHousekeeping", "CanSwitchOff") &&
                  Calls(typeof(TacticalEngine), "AddMobilityCandidate", "CanSwitchOn") &&
                  Calls(typeof(TacticalEngine), "Decline", "CanSwitchOff") &&
                  Calls(typeof(TacticalEngine), "Reaccept", "CanSwitchOn") &&
                  Calls(typeof(TacticalEngine), "AddInfusionChoice", "FitsGroupWeight") &&
                  Calls(typeof(TacticalEngine), "RestoreEndedToggles", "CanSwitchOn") &&
                  Calls(typeof(TacticalEngine), "ExecuteShifterFury", "AllowsIssue") &&
                  Calls(typeof(CombatMemory), "SwitchOffAiToggles", "CanSwitch") &&
                  runInfusionMembers.Any(m => m.Name == "AllowsIssue") &&
                  runInfusionMembers.Any(m => m.Name == "CanSwitchOn") &&
                  Calls(typeof(TacticalEngine), "ReadToggleSpendPatches", "NoteToggleMvidMismatch") &&
                  !ToggleLockRules.FitsGroupWeight((long)ToggleLockRules.NoManualOff * 2L, ToggleLockRules.NoManualOff, 1),
                  "MOD-02 interop/authority: CodexLib lock rules + Int64 weight sum wired across all toggle sites, ExecuteToggle/infusion/Fury enforce fresh SummonControl authority, and MVID mismatch notices added");
            // ★ v0.5.0 review3: the review3 playtest refused all 100 party toggle starts ("not linked to a summoner"):
            // the issue-time authority check applies to ordinary summons only, as in CommandDispatcher.Run.
            Check(Calls(typeof(SummonControl), "AllowsIssue", "IsOrdinarySummon") &&
                  Calls(typeof(SummonControl), "AllowsIssue", "ShouldDriveForIssue") &&
                  !Calls(typeof(TacticalEngine), "ExecuteToggle", "ShouldDriveForIssue") &&
                  !Calls(typeof(TacticalEngine), "ExecuteShifterFury", "ShouldDriveForIssue") &&
                  !runInfusionMembers.Any(m => m.Name == "ShouldDriveForIssue"),
                  "MOD-02 review3: toggle/infusion/Fury issue checks gate only ordinary summons (party members are no longer refused as unlinked summons)");
            // ★ v0.5.50 review: the idle-advance recovery offers the refused walk-then-act's advance (TurnMemory.TooFar) in
            // the same decision that refused it; the ordinary next-decision route keeps using the same helper.
            Check(Calls(typeof(TacticalEngine), "IdleAdvanceCandidates", "AddTooFarAdvances") &&
                  Calls(typeof(TacticalEngine), "AddMovementCandidates", "AddTooFarAdvances"),
                  "v0.5.50 review: idle-advance recovery and the ordinary movement candidates share the refused-target advance (TooFar)");

            // --- SAFE-03 mounted RT walks + SAFE-01 action-bar click follow-up (Claude ee31585) ---
            var rtWalkMembers = Members(typeof(CommandDispatcher), "RealTimeWalkRefused").ToList();
            var tbPathMembers = Members(typeof(CommandDispatcher), "NeedsPrecomputedPath").ToList();
            Check(rtWalkMembers.Any(m => m.Name == "get_SaddledUnit") &&
                  rtWalkMembers.Any(m => m.Name == "EffectiveApproachRadius") &&
                  tbPathMembers.Any(m => m.Name == "get_RiderPart") &&
                  Math.Abs(MountedWalkRules.EffectiveApproachRadius(3.8f, 2.5f, true, true) - 2.5f) < 1e-4f &&
                  Math.Abs(MountedWalkRules.EffectiveApproachRadius(8.0f, 2.5f, false, true) - 8.0f) < 1e-4f,
                  "SAFE-03 mounted RT walks: RealTimeWalkRefused inspects SaddledUnit walk with MountedWalkRules while TB NeedsPrecomputedPath preserves MountPathHandler delegation");

            Check(typeof(CommandTrace).GetInterfaces().Contains(typeof(Kingmaker.PubSubSystem.IUnitRunCommandHandler)) &&
                  Calls(typeof(CommandDispatcher), "IsPlayerCommand", "IsPlayerClickCommand") &&
                  modAsm.GetType("CompanionAI_Pathfinder.GameInterface.PlayerClickWithAbilityPatch") != null &&
                  modAsm.GetType("CompanionAI_Pathfinder.GameInterface.PlayerCastSpellSlotPatch") != null &&
                  modAsm.GetType("CompanionAI_Pathfinder.GameInterface.PlayerCastAbilitySlotPatch") != null &&
                  modAsm.GetType("CompanionAI_Pathfinder.GameInterface.PlayerCastItemSlotPatch") != null,
                  "SAFE-01 action-bar follow-up: isolated PlayerOrderPatch records targeted and self-targeted action-bar clicks in CommandTrace without mutating CreatedByPlayer");

            // --- ROADMAP-7A: Victim grapple concentration, swallowed/held ally rescue TargetWorth, Bull Rush grapple break ---
            var grabTargetCast = Members(typeof(Kingmaker.UnitLogic.FactLogic.ShifterGrabTargetBuff), "OnEventAboutToTrigger")
                .ToList();
            var swallowDeath = Members(typeof(Kingmaker.UnitLogic.Parts.UnitPartSwallowWhole), "HandleUnitDeath").ToList();
            var grappleTick = Members(typeof(Kingmaker.Controllers.Units.UnitGrappleController), "TickForInitiator").ToList();
            Check(grabTargetCast.Any(m => m.DeclaringType == typeof(Kingmaker.RuleSystem.Rules.RuleCalculateCMB)) &&
                  grabTargetCast.Any(m => m.DeclaringType == typeof(Kingmaker.RuleSystem.Rules.Abilities.RuleCheckConcentration)) &&
                  swallowDeath.Any(m => m.Name == "SpitOut") &&
                  grappleTick.Any(m => m.Name == "get_HasMoved") &&
                  grappleTick.Any(m => m.Name == "ReleaseGrapple"),
                  "ROADMAP-7A native: ShifterGrabTargetBuff checks CMB+Concentration on RuleCastSpell, UnitPartSwallowWhole.HandleUnitDeath calls SpitOut, and UnitGrappleController releases grapple on HasMoved");

            Check(Calls(typeof(CombatMath), "CastingConcentrationChance", "GrappleConcentrationChance") &&
                  Calls(typeof(CombatMath), "TargetWorth", "HeldAllyRescueBonus") &&
                  !Calls(typeof(CombatMath), "ControlWorth", "HeldAllyRescueBonus") &&
                  Calls(engine, "ManeuverStrength", "EnemyHoldsPartyAlly") &&
                  Calls(engine, "ManeuverStrength", "BullRushReleaseStrength"),
                  "ROADMAP-7A route: CastingConcentrationChance wires GrappleConcentrationChance, TargetWorth (not ControlWorth) adds HeldAllyRescueBonus, and BullRush uses EnemyHoldsPartyAlly");

            float concEasy = VictimGrappleRules.GrappleConcentrationChance(25, 15, 3);
            float concHard = VictimGrappleRules.GrappleConcentrationChance(10, 25, 5);
            float swallowBonus = VictimGrappleRules.HeldAllyRescueBonus(40f, swallowed: true, pinned: false, isSummon: false);
            float pinBonus = VictimGrappleRules.HeldAllyRescueBonus(40f, swallowed: false, pinned: true, isSummon: false);
            float grabBonus = VictimGrappleRules.HeldAllyRescueBonus(40f, swallowed: false, pinned: false, isSummon: false);
            float summonSwallow = VictimGrappleRules.HeldAllyRescueBonus(40f, swallowed: true, pinned: false, isSummon: true);
            Check(Math.Abs(concEasy - 0.90f) < 1e-4f &&
                  Math.Abs(concHard - 0f) < 1e-4f &&
                  swallowBonus > pinBonus && pinBonus > grabBonus && grabBonus > 0f &&
                  Math.Abs(summonSwallow - swallowBonus * ValueModel.SummonFactor) < 1e-4f &&
                  Math.Abs(VictimGrappleRules.CapRescueBonus(200f, 80f) - 80f) < 1e-4f &&
                  VictimGrappleRules.BullRushReleaseStrength(true, true, false, 0f) > VictimGrappleRules.BullRushReleaseStrength(true, false, false, 0f) &&
                  Math.Abs(VictimGrappleRules.BullRushReleaseStrength(false, false, false, 0.2f) - 0.2f) < 1e-4f,
                  "ROADMAP-7A value: VictimGrappleRules matches exact grapple DC/chance, rescue ordering (swallowed > pinned > grappled, summons 0.5x, capped), and Bull Rush release strength");

            // --- ROADMAP-7B: Death-Trigger Safety (native IL, real Risen Follower fixtures, compiled routes, progress policy) ---
            var daType = typeof(Kingmaker.UnitLogic.Mechanics.Components.DeathActions);
            var castActionType = typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionCastSpell);
            var daMembers = Members(daType, "HandleEvent")
                .Concat(Members(daType, "HandleUnitDeath"))
                .Concat(Members(daType, "HandleUnitLifeStateChanged")).ToList();
            var castMembers = Members(castActionType, "RunAction").ToList();
            Check(daMembers.Any(m => m.Name == "m_DeathTrigger") &&
                  daMembers.Any(m => m.Name == "m_WithUnconsciousLifeState") &&
                  daMembers.Any(m => m.Name == "OnlyOnParty") &&
                  daMembers.Any(m => m.Name == "CheckResource") &&
                  daMembers.Any(m => m.Name == "OnlyNaturalDeath") &&
                  daMembers.Any(m => m.Name == "get_ForceKill") &&
                  daMembers.Any(m => m.Name == "RunActionInContext") &&
                  castMembers.Any(m => m.Name == "CastByTarget") &&
                  castMembers.Any(m => m.Name == "OverrideDC") &&
                  castMembers.Any(m => m.Name == "OverrideSpellLevel") &&
                  castMembers.Any(m => m.Name == "OverrideSpellbook"),
                  "ROADMAP-7B native: DeathActions gates (trigger/unconscious/party/resource/natural-death/ForceKill) and ContextActionCastSpell caster/override semantics verified in IL");

            var bpByGuid = new Dictionary<string, SimpleBlueprint>(StringComparer.OrdinalIgnoreCase);
            foreach (var bp in blueprints)
                if (bp != null) bpByGuid[bp.AssetGuid.ToString()] = bp;

            var electroBp = bpByGuid.TryGetValue("7aa80c279fba44be840b46e06f079e4f", out var eb) ? eb as BlueprintScriptableObject : null;
            var slashBp = bpByGuid.TryGetValue("912375890d1543ddbce40176d06bb85d", out var sb) ? sb as BlueprintScriptableObject : null;
            var dispelBp = bpByGuid.TryGetValue("31b0aa7101cc4009a02f563a2c8c0af2", out var db) ? db as BlueprintScriptableObject : null;
            var var3Bp = bpByGuid.TryGetValue("61cabd2ab6bf4699905407cf9e13a6eb", out var vb) ? vb as BlueprintScriptableObject : null;

            var electroTriggers = TacticalEngine.ReadBlueprintDeathTriggers(electroBp);
            var slashTriggers = TacticalEngine.ReadBlueprintDeathTriggers(slashBp);
            var dispelTriggers = TacticalEngine.ReadBlueprintDeathTriggers(dispelBp);
            var var3Triggers = TacticalEngine.ReadBlueprintDeathTriggers(var3Bp);

            bool HasFixedParams(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility spell, int dc, int cl)
            {
                var setParams = spell?.GetComponent<Kingmaker.UnitLogic.Mechanics.Components.ContextSetAbilityParams>();
                return setParams != null && setParams.DC != null && setParams.DC.Value == dc &&
                       setParams.CasterLevel != null && setParams.CasterLevel.Value == cl;
            }

            var electroCast = electroTriggers.Length == 1 && electroTriggers[0].CastSpells.Length == 1 ? electroTriggers[0].CastSpells[0] : null;
            var slashCast = slashTriggers.Length == 1 && slashTriggers[0].CastSpells.Length == 1 ? slashTriggers[0].CastSpells[0] : null;
            var dispelCast = dispelTriggers.Length == 1 && dispelTriggers[0].CastSpells.Length == 1 ? dispelTriggers[0].CastSpells[0] : null;

            Check(electroBp != null && slashBp != null && dispelBp != null && var3Bp != null &&
                  electroCast != null && electroCast.HasAoE && Math.Abs(electroCast.AoERadius - 3.048f) < 0.05f &&
                  electroCast.RecipientSide == DeathTriggerRules.BlastRecipientSide.EnemyOfSource &&
                  electroCast.StaticStatus == DeathTriggerRules.PayloadStatus.DamageOnly &&
                  HasFixedParams(electroCast.Spell, 30, 20) &&
                  slashCast != null && slashCast.HasAoE && Math.Abs(slashCast.AoERadius - 3.048f) < 0.05f &&
                  slashCast.RecipientSide == DeathTriggerRules.BlastRecipientSide.EnemyOfSource &&
                  slashCast.StaticStatus == DeathTriggerRules.PayloadStatus.DamageOnly &&
                  HasFixedParams(slashCast.Spell, 30, 20) &&
                  dispelCast != null && dispelCast.HasAoE && Math.Abs(dispelCast.AoERadius - 3.048f) < 0.05f &&
                  dispelCast.RecipientSide == DeathTriggerRules.BlastRecipientSide.Any &&
                  dispelCast.HasDispel &&
                  dispelCast.StaticStatus == DeathTriggerRules.PayloadStatus.DamageAndNonDamage &&
                  HasFixedParams(dispelCast.Spell, 30, 20) &&
                  var3Triggers.Length == 0,
                  "ROADMAP-7B fixtures: Risen Follower Electro/Slashing (DamageOnly, 10ft Enemy, DC30/CL20) & Dispel (DamageAndNonDamage, 10ft Any, DC30/CL20) parsed; ArchpriestBoss_ZombieStandardVar3 static metadata yields 0 triggers");

            var quoteMembers = Members(engine, "EvaluateEnemyDeathQuote").ToList();
            Check(Calls(engine, "DamageValue", "ComputeDeathTriggerPenalty") &&
                  Calls(engine, "DamageValue", "ApplyTerminalHarm") &&
                  Calls(engine, "CoupDeGraceValue", "ComputeDeathTriggerPenalty") &&
                  Calls(engine, "ScoreAbility", "ComputeDeathTriggerPenalty") &&
                  Calls(engine, "Decide", "EnterDeathTriggerScope") &&
                  Calls(engine, "Decide", "DeathTriggerProgressFallback") &&
                  Calls(engine, "Decide", "NoteDeathTriggerAvoided") &&
                  quoteMembers.Any(m => m.Name == "get_Active") &&
                  quoteMembers.Any(m => m.Name == "EstimateAbilityDamage") &&
                  quoteMembers.Any(m => m.Name == "EffectChance") &&
                  quoteMembers.Any(m => m.Name == "HasDispellableBuff") &&
                  Calls(engine, "HasDispellableBuff", "DispelTakes") &&
                  !quoteMembers.Any(m => m.Name == "RunAction") &&
                  !quoteMembers.Any(m => m.Name == "Spend"),
                  "ROADMAP-7B route: read-only live active-fact reader wired to DamageValue/CoupDeGrace/KillApplies/Decide fallback with zero RunAction or resource Spend calls");

            var fallbackSample = new[]
            {
                new DeathTriggerRules.SuppressedCandidate { Index = 0, PreDeathValue = 90f, DeathHarm = 350f, Affordable = true },
                new DeathTriggerRules.SuppressedCandidate { Index = 1, PreDeathValue = 70f, DeathHarm = 150f, Affordable = true }
            };
            Check(DeathTriggerRules.TerminalHarmPenalty(0f, 0f, 300f) == 0f &&
                  DeathTriggerRules.TerminalHarmPenalty(0.8f, 0.75f, 200f) < DeathTriggerRules.TerminalHarmPenalty(0.8f, 0f, 200f) &&
                  !DeathTriggerRules.AffectsPartyAlly(DeathTriggerRules.BlastRecipientSide.EnemyOfSource, false) &&
                  DeathTriggerRules.AllyBlastHarm(0f, 80f, 120f, false) == 0f &&
                  DeathTriggerRules.SelectProgressFallback(true, fallbackSample, 0.5f) == -1 &&
                  DeathTriggerRules.SelectProgressFallback(false, fallbackSample, 0.5f) == 1,
                  "ROADMAP-7B value: nonlethal chip unpenalized, pending lethal hits reduce marginal risk, party-cast Enemy blasts spared, immune allies zero harm, and last-enemy progress fallback picks least-harmful finish only when no safer action exists");

            // --- ROADMAP-7C: Sightless-archer bounded (<= 8 spots) local clear-sight step ---
            Check(Calls(engine, "AddWeaponCandidates", "FindLocalSightStep") &&
                  Calls(engine, "AddWeaponCandidates", "ShouldSearchLateralStep") &&
                  Calls(engine, "FindLocalSightStep", "IsUnitCloseEnough") &&
                  Calls(engine, "FindLocalSightStep", "CellFreeAt") &&
                  Calls(engine, "PreflightMainCandidates", "RequiresFiveFootOnlyGuard") &&
                  Calls(engine, "Execute", "RequiresFiveFootOnlyGuard"),
                  "ROADMAP-7C route: AddWeaponCandidates wires bounded FindLocalSightStep and both PreflightMainCandidates and Execute enforce fiveFootOnly on TB lateral full-attack sight steps");

            ClearSightStepRules.ComputeStepOffset(1f, 0f, 90f, 1.5f, out float csDx, out float csDz);
            Check(ClearSightStepRules.LateralAnglesDeg.Length + 1 == ClearSightStepRules.MaxLocalStepSpots &&
                  ClearSightStepRules.MaxLocalStepSpots <= 8 &&
                  Math.Abs(csDx) < 1e-4f && Math.Abs(csDz - 1.5f) < 1e-4f &&
                  ClearSightStepRules.ShouldSearchLateralStep(false, false, 8f, 13.8f, 1.275f) &&
                  !ClearSightStepRules.ShouldSearchLateralStep(true, false, 8f, 13.8f, 1.275f) &&
                  !ClearSightStepRules.ShouldSearchLateralStep(false, false, 15f, 13.8f, 1.275f) &&
                  ClearSightStepRules.RequiresFiveFootOnlyGuard(false, true, true, true, false) &&
                  !ClearSightStepRules.RequiresFiveFootOnlyGuard(false, true, true, true, true),
                  "ROADMAP-7C value: ClearSightStepRules caps at 8 local spots, activates only when in-range yet sight-blocked, and guards TB 5-ft full-attack steps");

            // --- ROADMAP-7D: Ability-drain cliff, Restoration & Death Ward triage + Shifter form Pounce ---
            var restBp = bpByGuid.TryGetValue("f2115ac1148256b4ba20788f7e966830", out var rBp) ? rBp as Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility : null;
            var restLesserBp = bpByGuid.TryGetValue("e84fc922ccf952943b5240293669b171", out var rlBp) ? rlBp as Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility : null;
            var restGreaterBp = bpByGuid.TryGetValue("fafd77c6bfa85c04ba31fdc1c962c914", out var rgBp) ? rgBp as Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility : null;
            var deathWardBuff = bpByGuid.TryGetValue("b0253e57a75b621428c1b89de5a937d1", out var dwBp) ? dwBp as Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff : null;
            var griffonBase = bpByGuid.TryGetValue("e76d475eb1f1470e9950a5fee99ddb40", out var g0Bp) ? g0Bp as Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff : null;
            var griffon9 = bpByGuid.TryGetValue("3a7511f1b8a94b11bbb21245e150c0b6", out var g9Bp) ? g9Bp as Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff : null;
            var griffon14 = bpByGuid.TryGetValue("821fa7f586ca44238a0894115824035c", out var g14Bp) ? g14Bp as Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff : null;
            var tiger8 = bpByGuid.TryGetValue("defa946808514ab0a1023192fa13ede3", out var t8Bp) ? t8Bp as Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff : null;

            var restProf = restBp != null ? AbilityProfile.Get(restBp) : null;
            var restLesserProf = restLesserBp != null ? AbilityProfile.Get(restLesserBp) : null;
            var restGreaterProf = restGreaterBp != null ? AbilityProfile.Get(restGreaterBp) : null;
            var deathWardParts = deathWardBuff != null ? BuffPartsReader.Read(deathWardBuff) : null;

            Check(restProf != null && restProf.StatDamageHeals.Count == 2 && restProf.EnergyDrainHeals.Count == 1 && restProf.RestoresStatsOrLevels &&
                  restLesserProf != null && restLesserProf.StatDamageHeals.Count == 1 && restLesserProf.EnergyDrainHeals.Count == 0 && restLesserProf.RestoresStatsOrLevels &&
                  restGreaterProf != null && restGreaterProf.StatDamageHeals.Count == 2 && restGreaterProf.EnergyDrainHeals.Count == 1 && restGreaterProf.RestoresStatsOrLevels &&
                  deathWardParts != null && deathWardParts.Parts.Any(p => p.Kind == BuffPartKind.EnergyDrainImmunity) && !deathWardParts.Unread.Contains("AddImmunityToEnergyDrain") &&
                  griffonBase != null && !ShifterFormProjection.GrantsPounce(griffonBase, griffonBase.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>()) &&
                  griffon9 != null && ShifterFormProjection.GrantsPounce(griffon9, griffon9.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>()) &&
                  griffon14 != null && ShifterFormProjection.GrantsPounce(griffon14, griffon14.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>()) &&
                  tiger8 != null && ShifterFormProjection.GrantsPounce(tiger8, tiger8.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>()),
                  "ROADMAP-7D fixtures: Restoration/Lesser/Greater stat & level heals parsed, DeathWardBuff models EnergyDrainImmunity without unread AddImmunityToEnergyDrain, and Shifter Pounce detects Griffon9/14 + Tiger8 (not base Griffon)");

            Check(Calls(engine, "BuildContext", "IsCriticallyStatDrained") &&
                  Members(engine, "BadlyHurt").Any(m => m.Name == "CriticallyStatDrained") &&
                  Calls(engine, "ScoreAbility", "RestorationRelief") &&
                  Calls(engine, "TypedProtectionPerRound", "OnHitEnergyDrainHp") &&
                  Calls(engine, "TypedProtectionPerRound", "OnlyEnergyDrain") &&
                  Calls(engine, "AppraiseShifterForm", "GrantsPounce") &&
                  Calls(engine, "AppraiseShifterForm", "ShifterPounceCredit"),
                  "ROADMAP-7D route: CriticallyStatDrained feeds BadlyHurt, RestorationRelief wired in ScoreAbility, EnergyDrainImmunity priced in TypedProtectionPerRound, and Shifter Pounce wired in AppraiseShifterForm");

            Check(DrainAndPounceRules.IsCriticallyStatDrained(3, 5) &&
                  !DrainAndPounceRules.IsCriticallyStatDrained(3, 0) &&
                  !DrainAndPounceRules.IsCriticallyStatDrained(12, 2) &&
                  DrainAndPounceRules.StatRestorationValue(3, 5, 2.5f, 100f) > DrainAndPounceRules.StatRestorationValue(12, 5, 2.5f, 100f) &&
                  DrainAndPounceRules.EnergyDrainRestoredCount(3, 2, 1) == 3 &&
                  DrainAndPounceRules.EnergyDrainRestoredCount(3, 0, 1) == 1 &&
                  DrainAndPounceRules.NegativeLevelRestorationValue(6, 4, 4f, 100f) > DrainAndPounceRules.NegativeLevelRestorationValue(10, 1, 1f, 100f) &&
                  DrainAndPounceRules.ShifterPounceCredit(60f, 4, true, false, false, 8f, 2f, 2) > 0f &&
                  DrainAndPounceRules.ShifterPounceCredit(60f, 4, true, true, false, 8f, 2f, 2) == 0f &&
                  DrainAndPounceRules.ShifterPounceCredit(60f, 4, true, false, true, 8f, 2f, 2) == 0f,
                  "ROADMAP-7D value: stat-drain cliff, negative-level restoration triage, and melee Shifter Pounce credit monotonic and guarded");

            failures = failed;
            lines.Add($"AUDIT-V050 {lines.Count} checks, {failed} failures");
            return lines;
        }
    }
}
