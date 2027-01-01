using System;
using System.Reflection;
using HarmonyLib;
using UnityModManagerNet;
using Kingmaker.AI;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using TurnBased.Controllers;

namespace CompanionAI_Pathfinder
{
    /// <summary>
    /// CompanionAI Pathfinder 모드 진입점
    /// Unity Mod Manager에서 호출됨
    /// </summary>
    public class Main
    {
        public static bool Enabled { get; private set; }
        public static UnityModManager.ModEntry ModEntry { get; private set; }
        public static Harmony HarmonyInstance { get; private set; }
        public static ModSettings Settings => ModSettings.Instance;

        // 통계
        public static int TickCount { get; set; } = 0;
        public static int ProcessedUnits { get; set; } = 0;
        public static bool TickBrainPatched { get; set; } = false;
        // ★ v0.5.0 audit (UI-02): back PatchStatus with localization keys so EN/KR switching updates the status line.
        private static string _patchStatusKey = "PatchStatus_Pending";
        private static string _patchStatusDetail = "";
        public static string PatchStatus
        {
            get => string.IsNullOrEmpty(_patchStatusDetail)
                ? Localization.Get(_patchStatusKey)
                : string.Format(Localization.Get(_patchStatusKey), _patchStatusDetail);
            set
            {
                _patchStatusKey = "PatchStatus_Failed";
                _patchStatusDetail = value ?? "";
            }
        }
        internal static void SetPatchStatus(string key, string detail = "")
        {
            _patchStatusKey = key;
            _patchStatusDetail = detail ?? "";
        }

        /// <summary>
        /// 모드 로드 시 호출됨
        /// </summary>
        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            ModEntry = modEntry;

            try
            {
                Log($"{modEntry.Info.DisplayName} starting...");   // ★ v0.3.12: name from Info.json
                Log($"[Build] v{modEntry.Info.Version} module={typeof(Main).Module.ModuleVersionId:D}");

                // 설정 로드
                ModSettings.Load(modEntry);

                // Harmony 패치 적용
                HarmonyInstance = new Harmony(modEntry.Info.Id);

                // ★ v0.5.0 audit (MOD-01): apply each attribute-patched optional class in its own try/catch so a game
                // hotfix or third-party UI/item/trap patch clash degrades only that feature instead of aborting Load.
                PatchAttributeClassesIndividually();

                // ★ 수동 패치: AiBrainController.TickBrain (private static 메서드)
                PatchTickBrainManually();

                // 패치 확인
                var patchedMethods = HarmonyInstance.GetPatchedMethods();
                int patchCount = 0;
                foreach (var method in patchedMethods)
                {
                    Log($"  patched: {method.DeclaringType?.Name}.{method.Name}");
                    patchCount++;
                }
                Log($"{patchCount} methods patched");

                // 콜백 등록
                modEntry.OnToggle = OnToggle;
                modEntry.OnGUI = OnGUI;
                modEntry.OnSaveGUI = OnSaveGUI;

                // v0.2.2: 전투 이벤트 핸들러 구독
                CombatEventHandler.Subscribe();

                // ★ v0.2.119: log the outcome of every command the mod issues (movement diagnostics)
                CommandTrace.Subscribe();
                // ★ v0.3.0: give mount commands of AI-controlled riders a ForcedPath (turn-based)
                MountPathHandler.Subscribe();
                MountKeeper.Subscribe();   // ★ v1.0.3 review4: riders thrown off, and mounting up outside fights
                // ★ v0.3.14: what enemies actually take from each damage type (spell damage estimates)
                Tactics.DamageObserver.Subscribe();
                // ★ v0.3.15: whether the game did anything with each ability the AI used; real save bonuses seen
                Tactics.CastOutcome.Subscribe();
                Tactics.SaveObserver.Subscribe();
                // ★ v0.3.17: per-fight timing and calibration numbers ([Perf], [Calib])
                Tactics.FightStats.Subscribe();
                // ★ v0.3.18: whether a party member's ranged attack rolls provoke (Point Blank Master and the like)
                Tactics.ProvokeObserver.Subscribe();
                // ★ v0.3.30 competence3: where the party saw enemies vanish into invisibility
                Tactics.HiddenEnemies.Subscribe();
                Tactics.BurstWatch.Subscribe();   // ★ burst aim
                Tactics.TimelineObserver.Subscribe();   // ★ evidence for the next playtest (docs/R_ITEMS_PLAN.md)

                // ★ v0.2.38: Pre-Buff Controller 초기화
                PreBuffController.Initialize();

                Enabled = true;
                Log($"{modEntry.Info.DisplayName} v{modEntry.Info.Version} loaded");

                return true;
            }
            catch (Exception ex)
            {
                Error($"the mod could not load: {ex}");
                return false;
            }
        }

        /// <summary>
        /// ★ v0.5.0 audit (MOD-01): patch each attribute-marked Harmony class individually so a signature clash on an
        /// optional UI, pet-item, or trap patch degrades only that patch instead of disabling the entire mod.
        /// </summary>
        private static void PatchAttributeClassesIndividually()
        {
            foreach (var type in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
            {
                try
                {
                    if (type == null) continue;
                    bool hasPatchAttr = type.GetCustomAttributes(typeof(HarmonyPatch), inherit: false).Length > 0;
                    if (!hasPatchAttr)
                    {
                        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                        {
                            if (m.GetCustomAttributes(typeof(HarmonyPatch), inherit: false).Length > 0)
                            {
                                hasPatchAttr = true;
                                break;
                            }
                        }
                    }
                    if (!hasPatchAttr) continue;
                    HarmonyInstance.CreateClassProcessor(type).Patch();
                }
                catch (Exception ex)
                {
                    Error($"[Harmony] Optional patch class {type?.FullName ?? "unknown"} failed and was skipped: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// AiBrainController.TickBrain 수동 패치
        /// private static 메서드이므로 AccessTools 사용
        /// </summary>
        private static void PatchTickBrainManually()
        {
            try
            {
                // private static 메서드 찾기
                var targetMethod = AccessTools.Method(
                    typeof(AiBrainController),
                    "TickBrain",
                    new Type[] { typeof(UnitEntityData) }
                );

                if (targetMethod == null)
                {
                    SetPatchStatus("PatchStatus_MissingTickBrain");
                    Error("TickBrain was not found!");

                    // 모든 메서드 나열해서 디버깅
                    Log("All methods of AiBrainController:");
                    foreach (var m in typeof(AiBrainController).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                    {
                        Log($"  - {m.Name} ({(m.IsStatic ? "static" : "instance")}, {(m.IsPrivate ? "private" : "public")})");
                    }
                    return;
                }

                Log($"TickBrain found: {targetMethod.DeclaringType?.Name}.{targetMethod.Name}");

                // Prefix 메서드 찾기
                var prefixMethod = AccessTools.Method(
                    typeof(GameInterface.CustomBrainPatch),
                    "TickBrain_Prefix"
                );

                if (prefixMethod == null)
                {
                    SetPatchStatus("PatchStatus_MissingPrefix");
                    Error("TickBrain_Prefix was not found!");
                    return;
                }

                // 패치 적용
                HarmonyInstance.Patch(
                    targetMethod,
                    prefix: new HarmonyMethod(prefixMethod)
                );

                TickBrainPatched = true;
                SetPatchStatus("PatchStatus_Success");
                Log("★ TickBrain patched");

                // ★ v0.2.78: CombatController 패치 추가
                PatchCombatControllerManually();
            }
            catch (Exception ex)
            {
                SetPatchStatus("PatchStatus_Failed", ex.Message);
                Error($"TickBrain could not be patched: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// ★ v0.2.78: CombatController 메서드들 수동 패치
        /// 턴제 전투 시작/종료 감지를 위해 필요
        /// </summary>
        private static void PatchCombatControllerManually()
        {
            try
            {
                // 1. StartTurn(UnitEntityData unit) 패치
                var startTurnMethod = AccessTools.Method(
                    typeof(CombatController),
                    "StartTurn",
                    new Type[] { typeof(UnitEntityData) }
                );

                if (startTurnMethod != null)
                {
                    var startTurnPostfix = AccessTools.Method(
                        typeof(TurnBasedPatches),
                        "StartTurn_Postfix"
                    );

                    if (startTurnPostfix != null)
                    {
                        HarmonyInstance.Patch(
                            startTurnMethod,
                            postfix: new HarmonyMethod(startTurnPostfix)
                        );
                        Log("  patched: CombatController.StartTurn");
                    }
                    else
                    {
                        Error("StartTurn_Postfix was not found!");
                    }
                }
                else
                {
                    Error("CombatController.StartTurn was not found!");
                }

                // ★ v0.3.14: CombatController.Activate/Deactivate are no longer patched. They are the controller's
                // lifecycle, called on every game-mode switch (dialogue, UI screens, cutscenes), not combat start/end:
                // a real-time session logged 62 "combat ended" resets, several mid-fight, each wiping the combat memory.
                // Combat start/end now come from the game's party-combat event (CombatEventHandler).

                // ★ v0.2.86: TurnController.Tick() 패치 추가
                // IsDirectlyControllable 유닛에게 AI를 호출하기 위해 필요
                PatchTurnControllerTickManually();

                Log("★ CombatController patched");
            }
            catch (Exception ex)
            {
                Error($"CombatController could not be patched: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// ★ v0.2.86: TurnController.Tick() 수동 패치
        /// 게임은 IsDirectlyControllable 유닛에게 ForceTick()을 호출하지 않음
        /// 우리가 Preparing/Acting 상태에서 직접 AI를 호출해야 함
        /// </summary>
        private static void PatchTurnControllerTickManually()
        {
            try
            {
                var tickMethod = AccessTools.Method(
                    typeof(TurnController),
                    "Tick"
                );

                if (tickMethod != null)
                {
                    var tickPostfix = AccessTools.Method(
                        typeof(TurnBasedPatches),
                        "TurnControllerTick_Postfix"
                    );

                    if (tickPostfix != null)
                    {
                        HarmonyInstance.Patch(
                            tickMethod,
                            postfix: new HarmonyMethod(tickPostfix)
                        );
                        Log("  patched: TurnController.Tick");
                        // ★ summon control: the turn-based bridge needs this patch, the brain prefix and Prepare.
                        PatchTurnControllerPrepareManually();
                    }
                    else
                    {
                        Error("TurnControllerTick_Postfix was not found!");
                    }
                }
                else
                {
                    Error("TurnController.Tick was not found!");
                }
            }
            catch (Exception ex)
            {
                Error($"TurnController.Tick could not be patched: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// ★ summon control: TurnController.Prepare() prefix + postfix (GameInterface/SummonTurnBridge). The game's
        /// brain call for a unit that is not directly controllable happens inside Prepare, before the turn's status is
        /// set; the postfix takes a driven summon's first decision once the turn is prepared. Bound only after the
        /// brain prefix and the Tick postfix are: without all three no summon is claimed in turn-based combat and the
        /// game's AI keeps it (SummonControl.TurnBridgeBound stays false).
        /// </summary>
        private static void PatchTurnControllerPrepareManually()
        {
            try
            {
                var prepare = AccessTools.Method(typeof(TurnController), "Prepare");
                var prefix = AccessTools.Method(typeof(GameInterface.SummonTurnBridge), "Prepare_Prefix");
                var postfix = AccessTools.Method(typeof(GameInterface.SummonTurnBridge), "Prepare_Postfix");
                if (prepare == null || prefix == null || postfix == null)
                {
                    Error("TurnController.Prepare was not found - turn-based summon control stays off");
                    return;
                }
                HarmonyInstance.Patch(prepare, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                GameInterface.SummonControl.TurnBridgeBound = TickBrainPatched;
                Log("  patched: TurnController.Prepare (summon turn bridge" +
                    (GameInterface.SummonControl.TurnBridgeBound ? ")" : " - not bound: TickBrain patch missing)"));
            }
            catch (Exception ex)
            {
                GameInterface.SummonControl.TurnBridgeBound = false;
                Error($"TurnController.Prepare could not be patched (turn-based summon control stays off): {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// 모드 활성화/비활성화 토글
        /// </summary>
        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool value)
        {
            Enabled = value;

            if (value)
            {
                Log($"{ModEntry?.Info?.DisplayName} switched on");
                CombatEventHandler.Subscribe();
                CommandTrace.Subscribe();
                MountPathHandler.Subscribe();
                MountKeeper.Subscribe();
                Tactics.DamageObserver.Subscribe();
                Tactics.CastOutcome.Subscribe();
                Tactics.SaveObserver.Subscribe();
                Tactics.FightStats.Subscribe();
                Tactics.ProvokeObserver.Subscribe();
                Tactics.HiddenEnemies.Subscribe();
                Tactics.BurstWatch.Subscribe();   // ★ burst aim
                Tactics.TimelineObserver.Subscribe();
            }
            else
            {
                Log($"{ModEntry?.Info?.DisplayName} switched off");
                CombatEventHandler.Unsubscribe();
                CommandTrace.Unsubscribe();
                Tactics.DamageObserver.Unsubscribe();
                Tactics.CastOutcome.Unsubscribe();
                Tactics.SaveObserver.Unsubscribe();
                Tactics.FightStats.Unsubscribe();
                Tactics.ProvokeObserver.Unsubscribe();
                Tactics.HiddenEnemies.Unsubscribe();
                Tactics.BurstWatch.Unsubscribe();   // ★ burst aim
                Tactics.TimelineObserver.Unsubscribe();
                MountPathHandler.Unsubscribe();
                MountKeeper.Unsubscribe();
            }

            return true;
        }

        /// <summary>
        /// 설정 GUI 렌더링
        /// </summary>
        private static void OnGUI(UnityModManager.ModEntry modEntry)
        {
            UI.MainUI.OnGUI();
        }

        /// <summary>
        /// 설정 저장
        /// </summary>
        private static void OnSaveGUI(UnityModManager.ModEntry modEntry)
        {
            // ★ v0.5.0 audit (UI-01): clear any pending debounced slider flag and persist cleanly.
            UI.MainUI.FlushPendingSave(saveAlways: true);
        }

        // === 로깅 ===
        public static void Log(string message)
        {
            ModEntry?.Logger?.Log(message);
        }

        public static void Warning(string message)
        {
            ModEntry?.Logger?.Warning(message);
        }

        public static void Error(string message)
        {
            ModEntry?.Logger?.Error(message);
        }

        /// <summary>
        /// ★ v0.3.17: verbose logging is on. Hot paths check this before building their message: the string was built
        /// (and thrown away) on every evaluation even with debug logging off.
        /// </summary>
        public static bool VerboseOn => Settings?.EnableDebugLogging ?? true;

        /// <summary>
        /// 상세 로깅 (EnableDebugLogging이 true일 때만)
        /// </summary>
        public static void Verbose(string message)
        {
            if (VerboseOn)
            {
                ModEntry?.Logger?.Log($"[V] {message}");
            }
        }
    }
}
