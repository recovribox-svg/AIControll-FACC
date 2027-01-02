using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Utility;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Core;
using UnityEngine;

namespace CompanionAI_Pathfinder.GameInterface
{
    /// <summary>
    /// Real-time combat AI controller (★ v0.5.0 audit LEG-01: unified tactical engine only; legacy engine removed).
    /// </summary>
    public class RealTimeController
    {
        private static readonly DiagnosticChangeLog<string> ActionStateLog = new DiagnosticChangeLog<string>();

        // ★ v0.3.52: report a blocked-state transition, not the same Prone line every decision interval.
        // Callers retain native checks/throttles. Ready resets only diagnostic state, without emitting a line.
        private static void NoteActionState(string unitId, string unitName, string reason)
        {
            if (Main.VerboseOn && ActionStateLog.Observe(Tactics.CombatMemory.Fight, unitId, reason) && reason != null)
                Main.Verbose($"[RT] {unitName}: Cannot act - {reason}");
        }

        #region Constants

        // Decision interval (seconds). ★ v0.3.12: the "Real-Time Decision Interval" setting (0.2-2 s; 0.3 by default since
        // v1.0.8, RealTimePacing.Wait), which the UI offered but nothing read.
        private static float DecisionInterval =>
            Mathf.Clamp(Settings.ModSettings.Instance?.RealTimeDecisionInterval ?? Settings.SettingsSanitizer.DefaultDecisionInterval, 0.2f, 2f);

        // ★ v0.2.32: 위상 분산 - 유닛별 최대 오프셋 (0~0.45초 분산)
        private const float MAX_PHASE_OFFSET = 0.45f;
        private const int PHASE_DIVISIONS = 10;  // 10개 위상으로 분산

        // ★ v0.2.32: 시간 예산 - 프레임당 최대 AI 처리 시간 (ms)
        private const float MAX_AI_TIME_MS = 3.0f;

        #endregion

        #region State

        // Last decision time per unit
        private readonly Dictionary<string, float> _lastDecisionTime = new Dictionary<string, float>();

        /// <summary>★ v1.0.8 release: units whose last look issued or dropped an action: they look again after the interval alone.</summary>
        private readonly HashSet<string> _acted = new HashSet<string>(StringComparer.Ordinal);

        private void Looked(string unitId, float now, bool acted)
        {
            _lastDecisionTime[unitId] = now;
            if (acted) _acted.Add(unitId);
            else _acted.Remove(unitId);
        }

        // ★ v0.2.32: 유닛별 위상 오프셋 (Phase Staggering)
        // 캐시: 유닛 ID → 오프셋 값
        private readonly Dictionary<string, float> _unitPhaseOffsets = new Dictionary<string, float>();

        // ★ v0.2.32: 시간 예산 시스템
        // 프레임당 AI 처리 시간 제한용 스톱워치
        private readonly Stopwatch _frameBudget = new Stopwatch();
        private int _lastBudgetFrame = -1;  // 마지막으로 스톱워치 리셋한 프레임

        // ★ v0.2.32: 처리 못한 유닛 대기열
        private readonly Queue<string> _pendingProcessUnits = new Queue<string>();

        // ★ summon control: ids of summoned creatures that were given pacing entries (_lastDecisionTime,
        // _unitPhaseOffsets). Those two are keyed by id and never emptied in production (ClearCache has no caller), so
        // every summon of a session would stay in them; the entries of summons are dropped when a fight starts or ends.
        private readonly HashSet<string> _summonPacingIds = new HashSet<string>();

        /// <summary>
        /// ★ summon control: a fight started or ended - forget the pacing entries of summoned creatures and the units
        /// still waiting for service (a waiting entry is a request to decide later, not a command that was issued).
        /// Party members and pets keep their entries: they also pace the out-of-combat upkeep.
        /// </summary>
        public void ForgetSummonPacing()
        {
            int removed = Tactics.SummonRules.Prune(_lastDecisionTime, _summonPacingIds);
            Tactics.SummonRules.Prune(_unitPhaseOffsets, _summonPacingIds);
            _acted.Clear();
            if (removed > 0 && Main.VerboseOn) Main.Verbose($"[RT] pacing entries of {removed} summoned creatures dropped");
            _summonPacingIds.Clear();
            _pendingProcessUnits.Clear();
        }

        // v0.2.2: Pending buff queue (units that left combat with commands in progress)
        private readonly HashSet<string> _pendingBuffUnits = new HashSet<string>();
        private const float PENDING_BUFF_RETRY_INTERVAL = 1.0f;
        private readonly Dictionary<string, float> _pendingBuffLastCheck = new Dictionary<string, float>();
        /// <summary>★ v1.0.7: (unit, ability) pairs already cast since the last fight: each long self buff once per break.</summary>
        private readonly HashSet<string> _upkeepIssued = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>★ v1.0.7: a fight starts - what was still waiting belongs to the last break.</summary>
        public void ClearUpkeep()
        {
            _pendingBuffUnits.Clear();
            _pendingBuffLastCheck.Clear();
            _upkeepIssued.Clear();
        }


        #endregion

        #region Singleton

        private static RealTimeController _instance;
        public static RealTimeController Instance => _instance ?? (_instance = new RealTimeController());

        private RealTimeController() { }

        #endregion

        #region Main Entry Point

        /// <summary>
        /// Process unit's real-time AI
        /// ★ v0.2.32: 위상 분산 + 시간 예산 시스템
        /// </summary>
        public void ProcessUnit(UnitEntityData unit)
        {
            if (unit == null)
                return;

            // ★ v0.2.32: 시간 예산 체크 - 프레임당 처리 시간 제한
            if (!CheckAndUpdateTimeBudget())
            {
                // 시간 예산 초과 - 대기열에 추가
                if (unit.UniqueId != null && !_pendingProcessUnits.Contains(unit.UniqueId))
                {
                    _pendingProcessUnits.Enqueue(unit.UniqueId);
                }
                return;
            }

            // v0.2.2: 대기 중인 영구 버프 처리
            ProcessPendingBuffs();

            string unitName = unit.Descriptor?.CharacterName ?? "Unknown";
            string unitId = unit.UniqueId;
            float currentTime = Time.time;
            // ★ summon control: same pacing as everyone; its entries are dropped with the fight (ForgetSummonPacing).
            if (unitId != null && SummonControl.IsOrdinarySummon(unit)) _summonPacingIds.Add(unitId);

            // ★ v0.2.32: 위상 분산 적용된 Decision throttling
            // ★ v1.0.8 release: the spread over units is for those that found nothing to do; one that acted looks again after the
            // interval alone (RealTimePacing.Wait).
            float effectiveInterval = Tactics.RealTimePacing.Wait(DecisionInterval, GetUnitPhaseOffset(unitId), !_acted.Contains(unitId));

            if (_lastDecisionTime.TryGetValue(unitId, out float lastTime))
            {
                if (currentTime - lastTime < effectiveInterval)
                    return;
            }

            // ★ v0.3.14: no per-tick line (35 000 of a 110 000-line log); decisions and commands are logged anyway.

            // ★ v0.2.45: NextCommandTime 체크 추가 (움찔거림 방지)
            // 이전에 발행한 명령의 쿨다운이 끝나지 않았으면 새 결정 안함
            if (!IsNextCommandTimeReady(unit))
            {
                return;
            }

            // Check if can act
            // ★ v0.2.43: 실시간 전투에서는 핵심 조건만 체크
            // 기존 CanAct는 IsInExclusiveState(애니메이션)를 체크하는데, 이것이 stuck되면 AI 전체가 멈춤
            // 대신 치명적인 상태만 체크하고, 애니메이션 상태는 Commands.Empty 체크로 커버
            // ★ v0.2.52: 탑승된 마운트 체크를 최상단으로 이동 (stuck command 오탐 방지)
            // 마운트는 라이더가 제어하므로 자체 명령이 시작되지 않음 → "stuck" 오탐 발생
            // ★ v0.2.60: _lastDecisionTime 업데이트하여 매 프레임 호출 방지 (스터터링 수정)
            if (IsMountBeingRidden(unit))
            {
                Looked(unitId, currentTime, false);
                return;
            }

            var state = unit.Descriptor?.State;
            if (state == null)
            {
                NoteActionState(unitId, unitName, "State=null");
                Looked(unitId, currentTime, false);  // ★ v0.2.54: Throttle even on early return
                return;
            }

            // ★ v0.2.54: 행동 불가 상태 체크를 하나의 블록으로 통합
            // 불가 상태에서도 _lastDecisionTime을 업데이트하여 매 프레임 체크 방지
            string cannotActReason = GetCannotActReason(state);
            if (cannotActReason != null)
            {
                NoteActionState(unitId, unitName, cannotActReason);
                Looked(unitId, currentTime, false);  // Throttle even when can't act
                return;
            }
            // ★ v0.3.23 (build3 logs): after lying prone the unit plays its get-up animation, and the game starts no command
            // until it ends (the turn-based controller counts View.IsGetUp as running, as the game's ContinueActing does).
            // Decided then, every order ended "Interrupt" after 0.0 s: Aeiluvetar's Aid Another eight times, Seelah's three.
            if (unit.View?.IsGetUp ?? false)
            {
                NoteActionState(unitId, unitName, "getting up");
                Looked(unitId, currentTime, false);
                return;
            }
            // ★ v0.2.43: IsInExclusiveState는 체크하지 않음 - Commands.Empty 체크가 커버함
            NoteActionState(unitId, unitName, null);

            // ★ v0.5.0 audit (SAFE-01, author decision #1): never cancel, replace, or replan over a player-issued
            // command in real time (nausea cleanup, BurstWatch, threat replans, stuck checks included); resume one
            // decision interval after the player's command finishes.
            bool hasPlayerCommand = CommandDispatcher.HasPlayerCommand(unit);
            if (hasPlayerCommand) NotePlayerCommandActivity(unit);
            float lastPlayerAt = unitId != null && _lastPlayerCommandAt.TryGetValue(unitId, out float pa) ? pa : -1f;
            if (Tactics.PlayerOrderRules.RealTimeShouldStandAside(hasPlayerCommand, currentTime, lastPlayerAt,
                                                                  Mathf.Max(DecisionInterval, Tactics.RealTimePacing.IdleSeconds)))
                return;

            // ★ v0.3.14: nauseated: the game still starts UnitMoveTo, nothing else (UnitCommandController.ShouldStartCommand).
            // It used to count as "cannot act" before the AoE escape below: Orvath stood 26 s in the Stinking Cloud that
            // nauseated him, his queued Gather Power waiting to start (docs/STATUS_AWARE_PLAN.md, F2). Now the escape runs,
            // commands that cannot start are dropped, and the tactical engine picks movement only (ActionRules).
            bool nauseated = state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Nauseated);
            if (nauseated) DropUnstartableWhileNauseated(unit);

            // Check combat state
            if (!(unit.CombatState?.IsInCombat ?? false))
            {
                // v0.2.2: 전투 외 상황에서 영구 버프 자동 적용
                // ★ v0.3.19 (release review): throttled like a decision - this returned before the timer was set, so the
                // check (every ability's profile) could run every frame for each party member out of combat.
                Looked(unitId, currentTime, false);
                ApplyPermanentBuffsOutOfCombat(unit);
                return;
            }

            // ★ v0.2.47: 명령 상태 상세 체크 + Stuck 명령 감지/취소
            // ★ v0.3.19 (test5): a command the game queued behind one it put first (Gather Power, Kinetic Blade) counts.
            if (GameAPI.HasPendingCommands(unit))
            {
                // ★ v0.3.21: Wrath Tactics first - a unit with a command starts a new handoff when it is idle again.
                if (_wrathHandoff.Count > 0) NoteCommandForHandoff(unit, unitName);

                // ★ burst aim (A3, author-approved): a ground-aimed burst whose landing spot now catches an ally the decision
                // did not count, or no enemy any more, is cancelled before its cast goes off - nothing is spent before then
                // (UnitUseAbility.OnAction, UnitCommandController) - and the unit decides again (Tactics.BurstWatch).
                if (Tactics.BurstWatch.ShouldCancel(unit, out var burstCommand, out string burstWhy) &&
                    !CommandDispatcher.IsPlayerCommand(burstCommand))
                {
                    Main.Log($"[Burst] {unitName}: {burstWhy} - deciding again");
                    burstCommand.Interrupt();
                    Looked(unitId, currentTime, true);
                    return;
                }
                // ★ v1.0.8 release: the same for a cone or line being cast (Tactics.SweepWatch).
                if (Tactics.SweepWatch.ShouldCancel(unit, out var sweep, out string sweepWhy) && !CommandDispatcher.IsPlayerCommand(sweep))
                {
                    Main.Log($"[Burst] {unitName}: {sweepWhy} - deciding again");
                    sweep.Interrupt();
                    Looked(unitId, currentTime, true);
                    return;
                }

                // ★ v0.3.14 (test5): a command chosen at full health that has not started yet (still walking to its target,
                // waiting for a cooldown) is dropped when the unit has since lost a lot of HP, so the engine can heal or
                // withdraw now. Seelah went from 100 % to 9 % while a Smite Evil waited 5 s to start.
                if (Tactics.RealTimeTactics.ShouldReplanAfterDamage(unit, out string replanWhy) ||
                    Tactics.RealTimeTactics.ShouldReplanInArea(unit, out replanWhy) ||
                    // ★ v0.3.27 (0.3.26 log): an enemy the walk did not count is in its way now.
                    Tactics.RealTimeTactics.ShouldReplanOnNewThreat(unit, out replanWhy) ||
                    // ★ v1.0.8 (author request): melee enemies turned on a caster or archer that can teleport away.
                    Tactics.RealTimeTactics.ShouldReplanOnConvergence(unit, out replanWhy) ||
                    // ★ v1.0.7: an action chosen in place is walking after a target that has walked off.
                    Tactics.RealTimeTactics.ShouldReplanOnChase(unit, out replanWhy) ||
                    // ★ v0.3.29 test 3: a walk to touch range whose target is in reach of the touch already.
                    // ★ v0.3.29 test 4: or a walk to a free side of an enemy that is in reach of the weapon already.
                    Tactics.RealTimeTactics.ShouldEndArrivedWalk(unit, out replanWhy))
                {
                    Main.Log($"[RT] {unitName}: {replanWhy} - dropping the commands that have not started, deciding again");
                    // ★ v0.3.70 features3 review: dropped to decide again, not failed - none of them is barred for the turn.
                    Tactics.RealTimeTactics.ReconsiderPending(unit);
                    unit.Commands.InterruptAll(c => c != null && Tactics.PlayerOrderRules.CanDropUnstarted(
                        CommandDispatcher.IsPlayerCommand(c), c.IsStarted, c.IsFinished, c.IsInterruptible, c.Cutscene));
                    Looked(unitId, currentTime, true);
                    return;
                }

                try
                {
                    var rawCommands = unit.Commands.Raw;
                    bool hasStuckCommand = false;
                    UnitCommand stuckCommand = null;
                    string stuckReason = null;
                    bool stuckOnTarget = false;

                    foreach (var cmd in rawCommands)
                    {
                        if (cmd == null || cmd.IsFinished || CommandDispatcher.IsPlayerCommand(cmd)) continue;

                        // ★ v0.2.119: Started=False alone is NOT "stuck". UnitCommandController.ShouldStartCommand
                        // starts UnitMoveTo / melee attacks only once IsUnitCloseEnough() is true, i.e. on arrival,
                        // and commands legitimately wait for a real-time action cooldown. Interrupting every
                        // not-started command cancelled all walks longer than one decision interval.
                        // ★ v0.3.21: a Wrath Tactics command is its rules' to end, never cancelled here as stuck.
                        if (!cmd.IsStarted && !(WrathFirst && ModInterop.IsWrathCommand(unit, cmd)) &&
                            IsCommandStuck(unit, cmd, out stuckReason, out stuckOnTarget))
                        {
                            hasStuckCommand = true;
                            stuckCommand = cmd;
                            break;
                        }
                    }

                    if (hasStuckCommand && stuckCommand != null)
                    {
                        // ★ v0.2.47: Stuck 명령 감지 - 강제 취소 및 블랙리스트
                        string cmdType = stuckCommand.GetType().Name;
                        Main.Log($"[RT] {unitName}: Stuck command ({cmdType}) - {stuckReason} - cancelling");
                        LogStuckNavigation(unit, stuckCommand);

                        Tactics.RealTimeTactics.RecordStuck(unit, stuckCommand, stuckOnTarget,
                                                            NativePathFallsShort(unit, stuckCommand),
                                                            walkGotNowhere: WalkGotNowhere(stuckReason));

                        // 명령 강제 취소
                        try
                        {
                            unit.Commands.InterruptAll(c => c != null && !CommandDispatcher.IsPlayerCommand(c));
                            Main.Verbose($"[RT] {unitName}: Commands interrupted");
                        }
                        catch (Exception cancelEx)
                        {
                            Main.Verbose($"[RT] {unitName}: Failed to interrupt: {cancelEx.Message}");
                        }

                        return;
                    }

                    // 정상 진행 중인 명령 (Started=True)
                    // ★ v0.3.14: not logged every tick (33 000 lines); [Cmd] ISSUED / ENDED trace each command.
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[RT] {unitName}: Commands check error: {ex.Message}");
                }
                return;
            }

            // ★ v0.3.21: Wrath Tactics first (setting on, the mod installed, rules for this unit): it is asked before AI
            // Control decides for an idle unit, and AI Control decides only once it had its turn (Tactics/WrathHandoff).
            // Off, or without Wrath Tactics, this is one cached check and nothing changes.
            if (WrathFirst && !WrathHadItsTurn(unit, unitName, currentTime))
                return;

            try
            {
                // ★ v0.5.0 audit (LEG-01): unified tactical engine decides real-time combat (legacy engine removed).
                Looked(unitId, currentTime, Tactics.RealTimeTactics.Act(unit));
            }
            catch (Exception ex)
            {
                Main.Error($"[RT] ProcessUnit error ({unitName}): {ex.Message}\n{ex.StackTrace}");
            }
        }

        #region Wrath Tactics first (★ v0.3.21)

        private static readonly Dictionary<string, Tactics.WrathHandoff.State> _wrathHandoff =
            new Dictionary<string, Tactics.WrathHandoff.State>();
        private static readonly HashSet<string> _wrathHandoffNoted = new HashSet<string>();

        /// <summary>The setting is on and Wrath Tactics is installed and usable (cached by ModInterop).</summary>
        private static bool WrathFirst =>
            (Settings.ModSettings.Instance?.WrathTacticsFirst ?? true) && ModInterop.WrathTacticsActive;

        /// <summary>
        /// An idle unit Wrath Tactics manages: true once Wrath Tactics had its turn for this idle stretch (it evaluated,
        /// or did not answer within <see cref="Tactics.WrathHandoff.TimeoutSeconds"/>), false while it is asked or awaited.
        /// A unit it does not manage is never held.
        /// </summary>
        private static bool WrathHadItsTurn(UnitEntityData unit, string unitName, float now)
        {
            if (!ModInterop.WrathManages(unit)) return true;
            if (!_wrathHandoff.TryGetValue(unit.UniqueId, out var state))
                _wrathHandoff[unit.UniqueId] = state = new Tactics.WrathHandoff.State();
            int tick = ModInterop.WrathTick();
            switch (Tactics.WrathHandoff.Next(state, now, tick))
            {
                case Tactics.WrathHandoff.Step.Ask:
                    Tactics.WrathHandoff.MarkAsked(state, now, tick);
                    ModInterop.RequestWrathTick($"AI Control: {unitName} is idle");
                    if (_wrathHandoffNoted.Add(unit.UniqueId))
                        Main.Log($"[RT] {unitName}: Wrath Tactics has rules for it - they go first whenever it is idle, AI Control fills the gaps");
                    return false;
                case Tactics.WrathHandoff.Step.Wait:
                    // ★ v1.0.6 review3: its request may have been dropped (WrathHandoff.TimeoutSeconds).
                    if (Tactics.WrathHandoff.AskAgain(state, now)) ModInterop.RequestWrathTick($"AI Control: {unitName} is still idle");
                    return false;
                default:
                    Main.Verbose($"[RT] {unitName}: Wrath Tactics gave no command - AI Control decides");
                    return true;
            }
        }

        /// <summary>The unit has a command: the next idle stretch is offered to Wrath Tactics again; say when it is theirs.</summary>
        private static void NoteCommandForHandoff(UnitEntityData unit, string unitName)
        {
            if (!_wrathHandoff.TryGetValue(unit.UniqueId, out var state) || !state.Asked) return;
            Tactics.WrathHandoff.Reset(state);
            try
            {
                foreach (var cmd in unit.Commands.Raw)
                {
                    if (cmd == null || cmd.IsFinished || !ModInterop.IsWrathCommand(unit, cmd)) continue;
                    Main.Log($"[RT] {unitName}: Wrath Tactics acted - {(cmd is UnitUseAbility use ? use.Ability?.Name : cmd.GetType().Name)}; " +
                             "AI Control waits until it ends");
                    break;
                }
            }
            catch { }
        }

        /// <summary>At combat start.</summary>
        public static void ClearWrathHandoff()
        {
            _wrathHandoff.Clear();
            _wrathHandoffNoted.Clear();
            ModInterop.ClearWrathCache();
        }

        #endregion

        /// <summary>
        /// ★ v0.2.32: 유닛별 위상 오프셋 계산
        /// 유닛 ID 해시를 기반으로 0~MAX_PHASE_OFFSET 범위의 오프셋 생성
        /// 모든 유닛이 동시에 업데이트되는 것을 방지
        /// </summary>
        private float GetUnitPhaseOffset(string unitId)
        {
            if (string.IsNullOrEmpty(unitId))
                return 0f;

            // 캐시 확인
            if (_unitPhaseOffsets.TryGetValue(unitId, out float cachedOffset))
                return cachedOffset;

            // 해시 기반 오프셋 계산
            int hash = unitId.GetHashCode();
            int phaseIndex = (hash & 0x7fffffff) % PHASE_DIVISIONS;   // ★ v1.0.7: Math.Abs(int.MinValue) throws
            float offset = (phaseIndex / (float)PHASE_DIVISIONS) * MAX_PHASE_OFFSET;

            // 캐시 저장
            _unitPhaseOffsets[unitId] = offset;

            return offset;
        }

        /// <summary>
        /// ★ v0.2.32: 시간 예산 확인 및 업데이트
        /// 새 프레임이면 스톱워치 리셋, 예산 초과면 false 반환
        /// </summary>
        private bool CheckAndUpdateTimeBudget()
        {
            int currentFrame = Time.frameCount;

            // 새 프레임이면 스톱워치 리셋 + 대기열 처리
            if (currentFrame != _lastBudgetFrame)
            {
                _frameBudget.Restart();
                _lastBudgetFrame = currentFrame;

                // 이전 프레임에서 처리 못한 유닛 먼저 처리
                ProcessPendingUnitsQueue();
            }

            // 시간 예산 확인
            return _frameBudget.ElapsedMilliseconds < MAX_AI_TIME_MS;
        }

        /// <summary>
        /// ★ v0.2.32: 대기열 처리 - 이전 프레임에서 처리 못한 유닛
        /// </summary>
        private void ProcessPendingUnitsQueue()
        {
            if (_pendingProcessUnits.Count == 0) return;

            int processed = 0;
            while (_pendingProcessUnits.Count > 0 && _frameBudget.ElapsedMilliseconds < MAX_AI_TIME_MS)
            {
                var unitId = _pendingProcessUnits.Dequeue();

                // 유닛 찾기
                var unit = Kingmaker.Game.Instance?.State?.Units?
                    .FirstOrDefault(u => u?.UniqueId == unitId);

                // ★ v0.3.12: through ProcessUnit, not straight to ExecuteAIDecision: the queue skipped the readiness gates
                // (NextCommandTime, a command still running, cannot act, ridden mount) and the control check, so a queued
                // unit could be given a new command that replaced the one it was carrying out. Same frame, so ProcessUnit
                // does not re-enter this queue; over budget it simply queues the unit again.
                // ★ v0.5.0 audit (SAFE-03): use IsConscious instead of HPLeft > 0 so conscious Diehard / Orc Ferocity
                // units are not silently dropped from the pending queue.
                if (unit != null && (unit.Descriptor?.State?.IsConscious ?? false) && (unit.CombatState?.IsInCombat ?? false) &&
                    CustomBrainPatch.ShouldControlUnit(unit))
                {
                    try
                    {
                        ProcessUnit(unit);
                        processed++;
                    }
                    catch (Exception ex)
                    {
                        Main.Verbose($"[RT] Pending queue process error: {ex.Message}");
                    }
                }
            }

        }

        // ★ v0.5.0 audit (SAFE-01): last real-time game timestamp when each unit had an active or just-finished player order.
        private static readonly Dictionary<string, float> _lastPlayerCommandAt = new Dictionary<string, float>();

        internal static void NotePlayerCommandActivity(UnitEntityData unit)
        {
            string id = unit?.UniqueId;
            if (string.IsNullOrEmpty(id)) return;
            if (_lastPlayerCommandAt.Count >= 256 && !_lastPlayerCommandAt.ContainsKey(id))
                _lastPlayerCommandAt.Clear();
            _lastPlayerCommandAt[id] = Time.time;
        }

        #endregion

        /// <summary>Seconds a not-started command may sit without the unit moving before it is treated as stuck.</summary>
        private const float STUCK_COMMAND_SECONDS = 3f;

        /// <summary>★ v0.3.14: when each pending command last had a reason to wait (see <see cref="IsCommandStuck"/>).</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnitCommand, WaitMark> LastWait =
            new System.Runtime.CompilerServices.ConditionalWeakTable<UnitCommand, WaitMark>();

        private sealed class WaitMark
        {
            public TimeSpan Time;
            /// <summary>★ v0.3.18 (test10): the nearest the unit has come to the command's approach point, and when.</summary>
            public float Nearest = float.MaxValue;
            public TimeSpan NearestAt;
            /// <summary>Where the command's approach point was when first seen (a target that walks away moves it).</summary>
            public Vector3 FirstPoint;
            /// <summary>★ v0.3.18 (test11): since when the unit has been within the approach radius and still walking.</summary>
            public TimeSpan? InsideSince;
            /// <summary>★ v0.3.29 test 2 (author-approved, R2): where the walking unit last was 0.5 m away from, and when.</summary>
            public Vector3 MovedFrom;
            public TimeSpan MovedAt;
        }

        /// <summary>★ v0.3.29 test 6: the stuck rule that ended the walk says it got nowhere (blocked, no nearer, not moving) -
        /// not that it arrived or could not start.</summary>
        private static bool WalkGotNowhere(string reason) =>
            reason != null && (reason.StartsWith("blocked") || reason.StartsWith("walking for") || reason.StartsWith("not in range or sight"));

        /// <summary>★ v0.3.18 (test10): seconds of walking (a round) without getting 0.5 m nearer before "moving" stops counting.</summary>
        private const float NO_PROGRESS_SECONDS = 6f;

        /// <summary>★ v0.3.18 (test11): seconds a unit may keep walking once within its command's approach radius.</summary>
        private const float ARRIVED_WALKING_SECONDS = 2f;

        /// <summary>
        /// ★ v0.3.29 test 2 (author-approved, R2): seconds a walking unit may stay on the spot (under 0.5 m) before its walk is
        /// blocked. Lann's walk to heal Seelah moved 0.4 m in 6.8 s, boxed in by bodies, and only the 6 s no-progress rule
        /// ended it - a whole round lost (v0.3.28 test 15 real-time log). A walk round a wall still moves, so it is not
        /// caught; time spent waiting for something else (a cooldown, an animation, standing up) does not count.
        /// </summary>
        private const float BLOCKED_WALK_SECONDS = 2f;

        // These native fields are private in the shipped assemblies. Cache metadata only; never publicize a game DLL.
        private static readonly System.Reflection.FieldInfo NavigationNextPoint = NavigationField("m_NextPointIndex", typeof(int));
        private static readonly System.Reflection.FieldInfo NavigationDestination = NavigationField("m_Destination", typeof(Vector3?));

        private static System.Reflection.FieldInfo NavigationField(string name, Type expected)
        {
            try
            {
                var field = typeof(Kingmaker.View.UnitMovementAgent).GetField(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
                return field?.FieldType == expected ? field : null;
            }
            catch { return null; } // Unknown metadata is diagnostic data unavailable, not a controller failure.
        }

        /// <summary>
        /// ★ v0.3.24 (build1 logs): the unit's current native path ends more than 1 m beyond the command's arrival radius
        /// from its goal - the ground does not lead there (a ledge), as opposed to a walk blocked by units on the way, whose
        /// path reaches the goal. The agent's existing path only; no new path query.
        /// </summary>
        private static bool NativePathFallsShort(UnitEntityData unit, UnitCommand command)
        {
            try
            {
                var points = unit.View?.AgentASP?.Path?.vectorPath;
                if (points == null || points.Count == 0) return false;
                return Vector3.Distance(points[points.Count - 1], command.ApproachPoint) > command.ApproachRadius + 1f;
            }
            catch { return false; }
        }

        // v0.3.22 fixes review: one scalar snapshot at an existing cancellation, with no new path/LoS query.
        private static void LogStuckNavigation(UnitEntityData unit, UnitCommand command)
        {
            try
            {
                var position = unit.Position;
                var goal = command.ApproachPoint;
                var agent = unit.View?.AgentASP;
                var points = agent?.Path?.vectorPath;
                int count = points?.Count ?? 0;
                int nextIndex = agent != null && NavigationNextPoint?.GetValue(agent) is int index ? index : -1;
                Vector3? destination = agent != null ? NavigationDestination?.GetValue(agent) as Vector3? : null;
                Vector3? end = count > 0 ? points[count - 1] : (Vector3?)null;
                Vector3? next = nextIndex >= 0 && nextIndex < count ? points[nextIndex] : (Vector3?)null;
                string at(Vector3? point) => point.HasValue
                    ? $"({point.Value.x:F2},{point.Value.y:F2},{point.Value.z:F2})" : "unknown";
                string endGap = end.HasValue ? $"{Vector3.Distance(end.Value, goal):F2}m" : "unknown";
                Main.Log($"[Walk] {unit.CharacterName}: stuck navigation snapshot for {command.GetType().Name}; " +
                    $"position={at(position)}, command goal={at(goal)}, arrival radius={command.ApproachRadius:F2}m, " +
                    $"current-to-goal 3D gap={Vector3.Distance(position, goal):F2}m; native destination={at(destination)}, " +
                    $"native path points={count}, endpoint={at(end)}, endpoint-to-goal 3D gap={endGap}, " +
                    $"next waypoint={nextIndex}/{count} {at(next)}; current agent data only; no path or range/LoS query");
            }
            catch { } // Diagnostic failure must not change the existing stuck-memory/cancellation flow.
        }

        /// <summary>
        /// ★ v0.2.119: A not-started command is stuck only if the unit is not walking towards it, it is not waiting
        /// for a real-time action cooldown, and it has been pending for a while.
        /// ★ v0.3.14: "a while" counts from the last moment the command had a reason to wait, not from when it was
        /// issued, and the reasons are the game's own (UnitCommandController.ShouldStartCommand): moving, action
        /// cooldown, hands busy with an animation, an equipment update, waiting for initiative, unable to act,
        /// nauseated. 0.3.13 measured from the issue time, so on the frame a 6-second cooldown ran out, before the
        /// game started the command, it was "3 s old and not waiting": Aeiluvetar's every second attack, Orvath's
        /// cantrips and Seelah's Charge were cancelled that way and the abilities blacklisted (90 times in one log).
        /// <paramref name="reason"/> says what blocks a stuck command; <paramref name="targetProblem"/> is true when it
        /// is about reaching or seeing the target (the only case worth blacklisting the ability on that target).
        /// </summary>
        private static bool IsCommandStuck(UnitEntityData unit, UnitCommand cmd, out string reason, out bool targetProblem)
        {
            reason = null;
            targetProblem = false;
            try
            {
                var now = Kingmaker.Game.Instance.TimeController.GameTime;
                string wait = WaitReason(unit, cmd);
                // ★ v1.0.6 review2 (review1 log, real-time fight 11): a command still approaching is held only by what holds the
                // walk. The game walks on through cooldowns, initiative, nausea and busy hands (UnitCommandController: only the
                // start waits for them, TickApproaching does not); each of them restarted the clocks below, so a 1.5 m step
                // pushed aside by another body stood for 13.7 s, and an attack's walk for 11.5 s.
                string held = wait;
                if (cmd.ShouldUnitApproach && !Tactics.ArrivalRule.HoldsWalk(wait)) wait = null;
                // First seen counts as a wait: a command needs 3 s of observed nothing-to-wait-for to be stuck.
                var mark = LastWait.GetValue(cmd, _ => new WaitMark
                {
                    Time = now, NearestAt = now, FirstPoint = cmd.ApproachPoint, MovedFrom = unit.Position, MovedAt = now
                });
                // ★ v0.3.28 (v0.3.27 real-time log, fight 5): the command's aim point became the world origin - Orvath's
                // Color Spray on a Vermlek walked towards (0, 0, 0), "108.2 m to go", until the no-progress rule ended it
                // 6 s later. No target stands there; end it at once (the target itself is not marked).
                var aim = cmd.ApproachPoint;
                if (Math.Abs(aim.x) < 0.001f && Math.Abs(aim.y) < 0.001f && Math.Abs(aim.z) < 0.001f &&
                    unit.Position.sqrMagnitude > 1f)
                {
                    reason = "its aim point is lost (the world origin)";
                    return true;
                }
                // ★ v0.3.18 (test10): walking only counts as a reason to wait while it brings the unit nearer. Orvath
                // chased his own moving Dretch with the game's touch delivery of a Cure Light Wounds item for about 75 s
                // (the command the game queues for a held touch charge), "moving" every check, and nothing ever ended it;
                // Lann's Move+Attack waited 37 s for 3 m. Chasing a target that keeps away now ends as stuck, and the
                // engine decides again.
                if (wait == "moving" && cmd.ShouldUnitApproach)
                {
                    float gap = Vector3.Distance(unit.Position, cmd.ApproachPoint) - Math.Max(0f, cmd.ApproachRadius);
                    // ★ v0.3.18 (test11): within the radius and still walking (circling for sight or a free spot): Seelah
                    // "-0.4 m to go" and Lann "-3.9 m to go" walked another 6 s before the rule above ended it. Not while
                    // the walk is looking for line of sight (it may have to go round a corner: Aeiluvetar did, and shot).
                    // ★ v0.3.27 (test 5 log, author-approved): in range by the game's own test, or within a small
                    // tolerance past the radius (Tactics/ArrivalRule). Measured as "3D gap <= 0", a unit pushing against a
                    // body wobbled around 0 and every tick above it restarted the 2 s clock: Seelah walked 6.6 s, within
                    // 2.01 m of a Vermlek, until the no-progress rule below ended it.
                    bool sightOk = !cmd.NeedLoS || cmd.SightIsClear();
                    if (Tactics.ArrivalRule.InRange(cmd.IsUnitCloseEnough(), gap, sightOk))
                    {
                        if (!mark.InsideSince.HasValue) mark.InsideSince = now;
                        else if ((now - mark.InsideSince.Value).TotalSeconds > ARRIVED_WALKING_SECONDS)
                        {
                            reason = $"in range for {(now - mark.InsideSince.Value).TotalSeconds:F0} s and still walking";
                            return true;
                        }
                    }
                    else mark.InsideSince = null;
                    // ★ v0.3.29 test 2 (R2): walking on the spot - pushed against bodies - for 2 s ends the walk.
                    if (Tactics.TacticalEngine.HorizontalDistance(unit.Position, mark.MovedFrom) > 0.5f)
                    {
                        mark.MovedFrom = unit.Position;
                        mark.MovedAt = now;
                    }
                    else if ((now - mark.MovedAt).TotalSeconds > BLOCKED_WALK_SECONDS)
                    {
                        reason = $"blocked: walking on the spot for {(now - mark.MovedAt).TotalSeconds:F0} s ({gap:F1} m to go)";
                        targetProblem = false;
                        return true;
                    }
                    if (gap < mark.Nearest - 0.5f)
                    {
                        mark.Nearest = gap;
                        mark.NearestAt = now;
                    }
                    else if ((now - mark.NearestAt).TotalSeconds > NO_PROGRESS_SECONDS)
                    {
                        // A target that keeps moving is a reason to try another one; a fixed point the walk does not
                        // get nearer to is a path problem (blockers, crowding), not a reason to mark the target.
                        bool chased = Vector3.Distance(mark.FirstPoint, cmd.ApproachPoint) > 1f;
                        // ★ v0.3.19 (test2): in range but no line of sight - the game's walk is looking for a spot to see the
                        // target from and not finding one (Aeiluvetar, -9.3 m to go, six times): a problem with that target.
                        bool noSight = gap <= 0f && cmd.NeedLoS && !cmd.SightIsClear();
                        reason = $"walking for {(now - mark.NearestAt).TotalSeconds:F0} s without getting nearer ({gap:F1} m to go" +
                                 (chased ? ", the target keeps moving)" : noSight ? ", no line of sight)" : ")");
                        targetProblem = chased || noSight;
                        return true;
                    }
                }
                // ★ v0.3.29 test 8 (v0.3.29 test 7 real-time log): only time spent waiting for something else restarts the
                // clocks. A walk to a dead end - the path ends at a closed door - stops, asks for its path again and moves
                // a little, over and over; every stopped tick restarted the 2 s on-the-spot and the 6 s no-progress clocks,
                // and every moving tick the 3 s standing-still one, so none ever ran out: Lann and Aeiluvetar stood at the
                // door (113.0, 71.2) for 11.8 s and 10.8 s, until the fight ended. Standing still on an approach with
                // nothing to wait for is no progress either.
                else if (wait != null || !cmd.ShouldUnitApproach)
                {
                    // Time spent waiting for something else (a cooldown, an animation) is not time without progress.
                    mark.NearestAt = now;
                    mark.MovedFrom = unit.Position;   // ★ v0.3.29 test 2 (R2): nor time walking on the spot
                    mark.MovedAt = now;
                }
                if (wait != null)
                {
                    mark.Time = now;
                    return false;
                }
                if ((now - mark.Time).TotalSeconds <= STUCK_COMMAND_SECONDS) return false;

                if (!cmd.CanStart)
                {
                    reason = "the game says it cannot start (e.g. cannot cast now)";
                    targetProblem = true;
                }
                else if (!cmd.IsUnitCloseEnough())
                {
                    float dist = Vector3.Distance(unit.Position, cmd.ApproachPoint);
                    bool sight = cmd.SightIsClear();
                    reason = $"not in range or sight and not moving (distance {dist:F1} m, range {cmd.ApproachRadius:F1} m" +
                             (held != null ? $", start waits for: {held}" : "") +
                             (cmd.NeedLoS ? $", line of sight {(sight ? "clear" : "blocked")}" : "") + ")";
                    targetProblem = true;
                }
                else
                {
                    reason = "in range, nothing to wait for, but not started";
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>★ v0.3.14: why the game is legitimately holding a command back, or null.</summary>
        private static string WaitReason(UnitEntityData unit, UnitCommand cmd)
        {
            if (unit.View != null && unit.View.IsMoving()) return "moving";
            if (cmd.AwaitMovementFinish && (unit.View?.MovementAgent?.IsReallyMoving ?? false)) return "finishing a move";
            if (unit.AreHandsBusyWithAnimation && !cmd.DontWaitForHands) return "hands busy";
            var state = unit.Descriptor?.State;
            // ★ v1.0.6 review2: lying down or getting up holds the walk too (UnitCommandController skips the unit's commands).
            if (unit.View != null && unit.View.IsGetUp || state?.Prone != null && state.Prone.Active) return "getting up";
            if (state == null || !state.CanAct) return "cannot act";
            if (!state.CanMove && cmd.ShouldUnitApproach) return "cannot move";
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Nauseated)) return "nauseated";
            if (Kingmaker.Game.Instance.HandsEquipmentController?.IsUpdateScheduledFor(unit) ?? false) return "equipment update";
            var combat = unit.CombatState;
            if (combat != null && unit.IsInCombat && !cmd.IsIgnoreCooldown)
            {
                if (!combat.CanActInCombat) return "waiting for initiative";
                if (combat.HasCooldownForCommand(cmd)) return "action cooldown";
            }
            return null;
        }

        /// <summary>
        /// ★ v0.3.14: commands a nauseated unit cannot start (anything but a walk) are dropped while it is nauseated, so
        /// it can walk instead (out of the cloud, out of melee). Started commands and walks are left alone; the engine
        /// decides again when the nausea ends.
        /// </summary>
        private static void DropUnstartableWhileNauseated(UnitEntityData unit)
        {
            try
            {
                if (unit.Commands.Empty || !unit.IsInCombat) return;
                var waiting = unit.Commands.Raw.Where(c => c != null && !c.IsFinished).ToList();
                if (waiting.Count == 0 || waiting.Any(c => c.IsStarted || c is UnitMoveTo || CommandDispatcher.IsPlayerCommand(c))) return;
                if (!waiting.All(c => Tactics.PlayerOrderRules.CanDropUnstarted(
                    CommandDispatcher.IsPlayerCommand(c), c.IsStarted, c.IsFinished, c.IsInterruptible, c.Cutscene))) return;
                Main.Log($"[RT] {unit.CharacterName}: nauseated - dropping {string.Join(", ", waiting.Select(c => c.GetType().Name))} " +
                         "(cannot start while nauseated; only walking can)");
                unit.Commands.InterruptAll(c => c != null && !CommandDispatcher.IsPlayerCommand(c));
            }
            catch (Exception ex)
            {
                Main.Verbose($"[RT] {unit.CharacterName}: nauseated command check: {ex.Message}");
            }
        }

        /// <summary>
        /// ★ v0.2.54: 행동 불가 상태 체크 (통합)
        /// </summary>
        /// <returns>불가 사유 문자열, 행동 가능시 null</returns>
        private string GetCannotActReason(Kingmaker.UnitLogic.UnitState state)
        {
            if (state.IsDead) return "Dead";
            if (!state.IsConscious) return "NotConscious";
            if (state.IsUnconscious) return "Unconscious";
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Paralyzed)) return "Paralyzed";
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Petrified)) return "Petrified";
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Stunned)) return "Stunned";
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.CantAct)) return "CantAct";
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Dazed)) return "Dazed";
            // ★ v0.3.14: not Nauseated - a nauseated unit can still walk (handled in ProcessUnit).
            // ★ v0.3.18 (B9, from the game code): Dazed, Stunned and lying prone make UnitState.IsAble false, so the game
            // starts nothing (CanAct, CanMove); in real time UnitProneController stands a prone unit up by itself after
            // 3 s. A frightened unit that sees an enemy panics (UnitFearController): the game takes it out of direct
            // control and runs it away, and the controller never reaches this unit (CustomBrainPatch.ShouldControlUnit).
            // Frightened without panic (no enemy in sight) may act, and was refused here. The Cowering condition blocks
            // nothing in the game's code by itself; only when the game says the unit cannot act.
            if (state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Cowering) && !state.CanAct) return "Cowering";
            if (state.IsPanicked) return "Panicked";
            if (state.Prone?.Active == true) return "Prone";
            return null;  // Can act
        }

        #region Helper Methods

        /// <summary>
        /// v0.2.19: 게임의 NextCommandTime 체크 (AiBrainController.TickBrain 참조)
        /// AI 명령 스팸 방지용 내부 쿨다운
        /// v0.2.20: 소환수/펫 - AIData 없으면 허용 (자체 쿨다운 사용)
        /// </summary>
        private bool IsNextCommandTimeReady(UnitEntityData unit)
        {
            try
            {
                // 게임 로직: unit.CombatState.AIData.NextCommandTime >= Time.time 이면 대기
                var aiData = unit.CombatState?.AIData;

                // v0.2.20: 소환수/펫은 AIData가 없을 수 있음
                if (aiData == null)
                {
                    Main.Verbose($"[RT] {unit.Descriptor?.CharacterName ?? "Unknown"}: AIData is null, allowing command");
                    return true;
                }

                var nextTime = aiData.NextCommandTime;
                bool ready = nextTime < Time.time || LeavesReload(unit);

                if (!ready)
                {
                    Main.Verbose($"[RT] {unit.Descriptor?.CharacterName ?? "Unknown"}: NextCommandTime={nextTime:F2}, Current={Time.time:F2}, wait {nextTime - Time.time:F2}s");
                }

                return ready;
            }
            catch { return true; }
        }

        /// <summary>★ v1.0.6 review3: Kitchen Sink holds a unit's AI while it reloads its gun. The hold is kept, unless the unit stands in
        /// a harmful area or is badly hurt: then it decides at once.</summary>
        internal static bool LeavesReload(UnitEntityData unit)
        {
            if (!Tactics.ModdedFirearms.IsReloading(unit)) return false;
            return unit.HPLeft < unit.MaxHP * 0.5f || Analysis.AoeDangerAnalyzer.CountInsideDanger(unit) > 0;
        }

        /// <summary>
        /// Clear cache
        /// ★ v0.2.32: 위상 오프셋, 대기열, CombatDataCache도 초기화
        /// ★ v0.2.65: MovementPlanner 이동 기록 초기화 추가
        /// </summary>
        public void ClearCache()
        {
            _lastDecisionTime.Clear();

            // ★ v0.2.32: 위상 오프셋과 대기열 초기화
            _unitPhaseOffsets.Clear();
            _pendingProcessUnits.Clear();
        }

        /// <summary>
        /// v0.2.21: 명령 실행 후 NextCommandTime 설정
        /// 게임의 AiBrainController.TickBrain과 동일한 로직
        /// 이렇게 해야 게임 AI와 우리 AI가 같은 쿨다운 시스템을 공유함
        /// ★ v0.2.28: Free/Swift action에도 최소 딜레이 추가 (무한 루프 방지)
        /// </summary>
        private void SetNextCommandTime(UnitEntityData unit, UnitCommand command)
        {
            try
            {
                var aiData = unit?.CombatState?.AIData;
                if (aiData == null) return;

                // 게임 로직: Time.time + 명령 타입별 딜레이
                float held = Tactics.ModdedFirearms.IsReloading(unit) ? aiData.NextCommandTime : 0f;   // ★ v1.0.6 review3
                aiData.NextCommandTime = Time.time;

                if (command != null)
                {
                    if (command.Type != UnitCommand.CommandType.Free &&
                        command.Type != UnitCommand.CommandType.Swift)
                    {
                        // Standard/Move: 0.3~0.4초 딜레이
                        aiData.NextCommandTime += 0.3f + UnityEngine.Random.Range(0f, 0.1f);
                    }
                    else
                    {
                        // ★ v0.2.28: Free/Swift: 최소 0.15초 딜레이 (무한 루프 방지)
                        // 이전에는 딜레이 없어서 Free action 후 무한 호출됨
                        aiData.NextCommandTime += 0.15f;
                    }
                }
                if (held > aiData.NextCommandTime) aiData.NextCommandTime = held;

                Main.Verbose($"[RT] {unit.Descriptor?.CharacterName ?? "Unknown"}: NextCommandTime set to {aiData.NextCommandTime:F2} (cmdType={command?.Type})");
            }
            catch (Exception ex)
            {
                Main.Verbose($"[RT] SetNextCommandTime error: {ex.Message}");
            }
        }

        /// <summary>
        /// ★ v0.2.41: 이 유닛이 누군가의 마운트인지 확인
        /// 마운트가 탑승된 상태면 라이더가 명령을 내리므로 마운트 자체는 AI 처리 불필요
        /// </summary>
        private bool IsMountBeingRidden(UnitEntityData unit)
        {
            // ★ v0.5.0 audit (PERF-02): read native UnitPartSaddled.Rider in O(1) instead of scanning State.Units O(U)
            // on every pet tick (matches SummonControl.cs:145).
            try
            {
                return unit?.Get<Kingmaker.UnitLogic.Parts.UnitPartSaddled>()?.Rider != null;
            }
            catch { return false; }
        }

        #endregion

        #region Out-of-Combat Buffs

        // ★ v0.3.28 (codex review): shared by the combat-end path and the independent exploration updater.
        // Default mode excludes dialogue, cutscenes, rest and UI modes; loading and fake pause have separate flags.
        /// <summary>
        /// ★ v0.5.0 audit (SAFE-03): mode/pause/loading/combat gate shared by out-of-combat pre-buffing and quiver prep.
        /// </summary>
        internal static string OutOfCombatModeBlock()
        {
            var game = Kingmaker.Game.Instance;
            if (!Main.Enabled) return "the mod is switched off";
            if (game?.Player == null) return "no game";
            if (game.CurrentMode != Kingmaker.GameModes.GameModeType.Default) return $"game mode {game.CurrentMode}";
            if (game.IsPaused || game.IsFakePause) return "paused";
            if (game.IsUnloading || game.IsLoadingSave ||
                (Kingmaker.EntitySystem.Persistence.LoadingProcess.Instance?.IsLoadingInProcess ?? false)) return "loading";
            if (game.Player.IsInCombat) return "the party is in combat";
            return null;
        }

        /// <summary>★ v0.3.28 test 7: (unit, reason) pairs already logged - each reason once a session per unit.</summary>
        private static readonly HashSet<string> QuiverBlockNotes = new HashSet<string>();

        private static void NoteQuiverBlock(UnitEntityData unit, string reason)
        {
            if (unit == null || reason == null || !QuiverBlockNotes.Add(unit.UniqueId + "|" + reason)) return;
            Main.Log($"[Kinetic] {unit.CharacterName}: quiver not prepared out of combat - {reason}");
        }

        /// <summary>Only kineticists that can make arrows (Create Quiver: the Kinetic Sharpshooter's archer blasts).</summary>
        private static bool QuiverMaker(UnitEntityData unit)
        {
            var part = unit?.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            if (part == null) return false;
            try
            {
                if (!part.CanUseArcherBlast()) return false;
                // ★ v0.3.28 test 8: an archer kineticist whose part names no quiver (test 7: Orvath) - said once, not skipped
                // in silence.
                if (part.QuiverBuff == null) { NoteQuiverBlock(unit, Tactics.TacticalEngine.NoQuiverBuffNote(unit, part)); return false; }
                return true;
            }
            catch { return false; }
        }

        // ★ v0.8.0: bounded post-combat dismissal retry and caster cooldown tracking (cleared at combat end)
        private readonly Dictionary<string, int> _oocDismissAttempts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> _oocDismissCooldown = new Dictionary<string, float>(StringComparer.Ordinal);

        internal void ResetPostCombatDismissAttempts()
        {
            _oocDismissAttempts.Clear();
            _oocDismissCooldown.Clear();
        }

        internal void DismissPartyHazardsOutOfCombat()
        {
            if (!Main.Enabled || !(ModSettings.Instance?.AutoDismissPartyHazardsAfterCombat ?? false)) return;
            try
            {
                var game = Kingmaker.Game.Instance;
                var player = game?.Player;
                var party = player?.PartyAndPets;
                var areas = game?.State?.AreaEffects;
                if (party == null || areas == null) return;
                if (OutOfCombatModeBlock() != null) return;
                if (TurnBased.Controllers.CombatController.IsInTurnBasedCombat()) return;
                if (Kingmaker.Armies.TacticalCombat.TacticalCombatHelper.IsActive) return;

                UnitEntityData fighting = party.FirstOrDefault(u => u != null && u.IsInCombat);
                if (fighting != null) return;

                var partyCasters = new HashSet<UnitEntityData>();
                int scanned = 0;
                foreach (var aoe in areas)
                {
                    if (++scanned > Tactics.AreaQuoteRules.MaxAreas) break;
                    if (aoe == null) continue;
                    var owner = Tactics.TacticalEngine.AreaExecutionContext(aoe)?.MaybeCaster;
                    if (owner == null || !party.Contains(owner)) continue;
                    if (AoeDangerAnalyzer.IsPartyHazardForPostCombatDismiss(aoe, owner))
                        partyCasters.Add(owner);
                }
                if (partyCasters.Count == 0) return;

                var resolved = new List<AreaEffectEntityData>(4);
                foreach (var unit in partyCasters)
                {
                    if (QuiverUnitBlock(unit) != null) continue;
                    float lastAttempt = _oocDismissCooldown.TryGetValue(unit.UniqueId, out float recorded)
                        ? recorded : float.NegativeInfinity;
                    if (Tactics.AreaDismissRules.ShouldThrottleOocAttempt(UnityEngine.Time.time, lastAttempt))
                        continue;

                    AbilityData dismissAbility = null;
                    foreach (var ability in Tactics.AbilityDiscovery.Gather(unit, includePotionHandoffs: false))
                    {
                        if (ability == null || !ability.IsAvailableForCast) continue;
                        if (Tactics.UserAbilityPolicy.Blocks(unit, ability)) continue;
                        var profile = Tactics.AbilityProfile.Get(ability);
                        if (profile != null && profile.IsAreaDismiss)
                        {
                            dismissAbility = ability;
                            break;
                        }
                    }
                    if (dismissAbility == null) continue;

                    var points = Tactics.TacticalEngine.CollectDismissPoints(unit, dismissAbility);
                    if (points.Count == 0) continue;

                    float range = 0f;
                    try { range = dismissAbility.GetApproachDistance(); } catch { }
                    foreach (var pt in points)
                    {
                        if (!Tactics.TacticalEngine.TryResolveDismissedAreas(unit, pt, resolved) || resolved.Count == 0)
                            continue;
                        bool allHarmful = true;
                        foreach (var candidateArea in resolved)
                        {
                            if (!AoeDangerAnalyzer.IsPartyHazardForPostCombatDismiss(candidateArea, unit))
                            {
                                allHarmful = false;
                                break;
                            }
                        }
                        if (!allHarmful) continue;

                        var primary = resolved[0];
                        int attempts = !string.IsNullOrEmpty(primary.UniqueId) && _oocDismissAttempts.TryGetValue(primary.UniqueId, out int prior)
                            ? prior : 0;
                        if (!Tactics.AreaDismissRules.ShouldAutoDismissOutOfCombat(
                                toggleEnabled: ModSettings.Instance?.AutoDismissPartyHazardsAfterCombat ?? false,
                                modEnabled: Main.Enabled,
                                anyUnitInCombat: false,
                                casterCanAct: true,
                                areaIsLive: true,
                                areaOwnedByCaster: true,
                                areaHarmfulOrDifficult: true,
                                abilityAvailable: dismissAbility.IsAvailableForCast,
                                abilityBlockedByUser: Tactics.UserAbilityPolicy.Blocks(unit, dismissAbility),
                                failedAttemptsForArea: attempts))
                            continue;

                        var wrapper = new TargetWrapper(pt);
                        if (!Tactics.TacticalEngine.InRangeNow(unit, pt, range, needLos: true))
                        {
                            if (Vector3.Distance(unit.Position, pt) > range + 12f ||
                                AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, pt, out _) > 0f)
                                continue;
                        }

                        var cmd = new UnitUseAbility(dismissAbility, wrapper);
                        if (!string.IsNullOrEmpty(primary.UniqueId))
                        {
                            if (_oocDismissAttempts.Count >= 128) _oocDismissAttempts.Clear();
                            _oocDismissAttempts[primary.UniqueId] = attempts + 1;
                        }
                        if (_oocDismissCooldown.Count >= 32) _oocDismissCooldown.Clear();
                        _oocDismissCooldown[unit.UniqueId] = UnityEngine.Time.time;

                        if (CommandDispatcher.Run(unit, cmd, "RT DismissPartyHazardsOutOfCombat", out string failure, avoidAreas: true))
                        {
                            SetNextCommandTime(unit, cmd);
                            Main.Log($"[RT] ★ {unit.CharacterName}: Post-combat dismiss ({dismissAbility.Name} -> {primary.Blueprint?.name ?? "area"})");
                            break;
                        }
                        else
                        {
                            Main.Verbose($"[RT] {unit.CharacterName}: post-combat dismiss {dismissAbility.Name} not issued - {failure}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[RT] post-combat hazard dismissal unavailable: {ex.Message}");
            }
        }

        /// <summary>★ v1.0.8 release: independent of "recast self buffs after fights" (off by default now): arrows and the corpses'
        /// souls are ammunition for the next fight, no self buff.</summary>
        internal void PrepareQuiversOutOfCombat()
        {
            try
            {
                var player = Kingmaker.Game.Instance?.Player;
                var party = player?.PartyAndPets;
                // In combat the engine decides (TryQuiverRefill); nothing to note twice a second.
                if (party == null || player.IsInCombat) return;
                string mode = OutOfCombatModeBlock();
                UnitEntityData fighting = mode == null ? party.FirstOrDefault(u => u != null && u.IsInCombat) : null;
                foreach (var unit in party)
                {
                    // ★ v0.3.28 test 10: a Dark Elementalist harvests the corpses around it first (Soul Power heals burn).
                    if (mode == null && fighting == null && TryHarvestSouls(unit)) continue;
                    if (!QuiverMaker(unit)) continue;
                    if (mode != null) { NoteQuiverBlock(unit, mode); continue; }
                    if (fighting != null) { NoteQuiverBlock(unit, $"{fighting.CharacterName} is still in combat"); continue; }
                    TryPrepareQuiver(unit);
                }
            }
            catch (Exception ex) { Main.Verbose($"[Kinetic] out-of-combat preparation unavailable: {ex.Message}"); }
        }

        /// <summary>
        /// ★ v0.3.28 test 10: out of combat, a burn healer whose harvest would succeed and give something
        /// (Tactics.TacticalEngine.SoulHarvestToCast): the corpses of the fight still lie around and no combat turn is spent.
        /// Same gates as the quiver; quiet for units without a kineticist part.
        /// </summary>
        private bool TryHarvestSouls(UnitEntityData unit)
        {
            if (unit?.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>() == null) return false;
            // ★ v0.3.28 test 11: Soul Power is a full-round cast (6 s). Started while the party walks on after a fight, the
            // walk cancelled it and the harvest started again 1.5 s later - test 10: 21 casts issued for Orvath after fights,
            // 14 of them cancelled, Orvath halting behind the party each time. It starts once the party has stood still
            // (sampled before the unit's own gates: its own walk counts too).
            bool moving = PartyOnTheMove();
            bool idle = IdleFor(unit, HarvestIdleSeconds);
            if (OutOfCombatModeBlock() != null || QuiverUnitBlock(unit) != null || moving || !idle) return false;
            if (!HarvestMayStart(unit)) return false;
            var ability = Tactics.TacticalEngine.SoulHarvestToCast(unit, out var before);
            if (ability == null) return false;
            if (Harvests.TryGetValue(unit.UniqueId, out var existing) &&
                !Tactics.SoulHarvestRules.MayRetryAfterNoProgress(existing.NoProgressActed, existing.StalledAt, before))
                return false;
            var command = IssueOutOfCombatBuff(unit, ability, unit.Descriptor?.CharacterName ?? "Unknown");
            if (command != null) Harvests[unit.UniqueId] = HarvestTry.Started(existing, command, ability, before);
            return true;
        }

        /// <summary>
        /// ★ v0.3.28 test 12: the harvest starts only once the unit has had no order at all for 3 s, and one cut off before it
        /// acted waits longer each time; after five it is left to the player until the next fight. Test 11: 23 harvests
        /// issued after fights, 16 ended "Interrupt" without acting and without the unit moving. Orvath is the player's own
        /// character, and the author casts Dispel Magic with him after fights: each cast replaced the harvest, which started
        /// again in the gap before the next one. The 2 s "party standing still" wait did not help, as nobody was walking.
        /// ★ v0.5.0 audit (LOGIC-01): also track pre-cast (Burn, Overflow, Units, Souls) so an acted cast that changes
        /// nothing stops automatic retries instead of draining every daily Soul Power use.
        /// </summary>
        private sealed class HarvestTry
        {
            public Kingmaker.UnitLogic.Commands.Base.UnitCommand Command;
            public AbilityData Ability;
            public Tactics.SoulHarvestSnapshot Before;
            public Tactics.SoulHarvestSnapshot StalledAt;
            public int Interrupted;
            public int NoProgressActed;
            public float RetryAt;

            public static HarvestTry Started(HarvestTry before, Kingmaker.UnitLogic.Commands.Base.UnitCommand command,
                                             AbilityData ability, Tactics.SoulHarvestSnapshot snapshot) =>
                new HarvestTry
                {
                    Command = command,
                    Ability = ability,
                    Before = snapshot,
                    StalledAt = before?.StalledAt ?? default,
                    Interrupted = before?.Interrupted ?? 0,
                    NoProgressActed = 0,
                    RetryAt = before?.RetryAt ?? 0f
                };
        }

        private const int HarvestTries = 5;
        private const float HarvestIdleSeconds = 3f;
        private static readonly Dictionary<string, HarvestTry> Harvests = new Dictionary<string, HarvestTry>();
        private static readonly Dictionary<string, float> LastBusyAt = new Dictionary<string, float>();

        /// <summary>A fight started: harvest attempts and prior RT player-order timestamps reset.</summary>
        internal static void ClearHarvestTries()
        {
            Harvests.Clear();
            LastBusyAt.Clear();
            _lastPlayerCommandAt.Clear();
        }

        /// <summary>
        /// The unit has had no command (its own, the player's or another mod's) for <paramref name="seconds"/> - sampled at
        /// every out-of-combat check (the exploration driver's every 0.5 s); the first sample counts as busy.
        /// </summary>
        private static bool IdleFor(UnitEntityData unit, float seconds)
        {
            float now = UnityEngine.Time.time;
            if (GameAPI.HasPendingCommands(unit) || !LastBusyAt.ContainsKey(unit.UniqueId)) LastBusyAt[unit.UniqueId] = now;
            return now - LastBusyAt[unit.UniqueId] >= seconds;
        }

        private static bool HarvestMayStart(UnitEntityData unit)
        {
            if (!Harvests.TryGetValue(unit.UniqueId, out var t)) return true;
            float now = UnityEngine.Time.time;
            if (t.Command != null && t.Command.IsFinished)
            {
                if (t.Command.IsActed)
                {
                    // ★ v0.5.0 audit (LOGIC-01): verify the acted cast actually changed burn, Overflow, or harvestable
                    // souls before clearing the retry guard. Without this, Orvath cast Soul Power 10 times in a row.
                    var profile = t.Ability != null ? Tactics.AbilityProfile.Get(t.Ability) : null;
                    var after = profile != null ? Tactics.TacticalEngine.ReadSoulHarvest(unit, t.Ability, profile).ToSnapshot() : default;
                    if (profile == null || Tactics.SoulHarvestRules.MadeProgress(t.Before, after))
                    {
                        Harvests.Remove(unit.UniqueId);
                        return true;
                    }
                    t.NoProgressActed++;
                    t.StalledAt = after;
                    t.Command = null;
                    Main.Log($"[Kinetic] {unit.CharacterName}: out of combat, {t.Ability.Name} completed without changing " +
                             $"burn ({after.Burn}), Overflow (+{after.OverflowDamage}), or harvestable souls ({after.Souls} from {after.Units} unit(s)) " +
                             "- stopped until conditions change or the next fight");
                    return false;
                }
                t.Interrupted++;
                t.RetryAt = now + 4f * t.Interrupted;
                t.Command = null;
                if (t.Interrupted == HarvestTries)
                    Main.Log($"[Kinetic] {unit.CharacterName}: out of combat, Soul Power was cut off {HarvestTries} times before it was " +
                             "cast (other orders replaced it) - left to the player until the next fight");
            }
            if (t.Command != null) return false;
            if (t.NoProgressActed >= Tactics.SoulHarvestRules.MaxNoProgressActed)
            {
                var profile = t.Ability != null ? Tactics.AbilityProfile.Get(t.Ability) : null;
                if (profile == null) return false;
                var current = Tactics.TacticalEngine.ReadSoulHarvest(unit, t.Ability, profile).ToSnapshot();
                return Tactics.SoulHarvestRules.MayRetryAfterNoProgress(t.NoProgressActed, t.StalledAt, current);
            }
            return t.Interrupted < HarvestTries && now >= t.RetryAt;
        }

        private static float _partyMovedAt = -100f;

        /// <summary>
        /// ★ v0.3.28 test 11: true while a party member moves or moved within the last 2 s (sampled by the exploration
        /// updater every 0.5 s and by every out-of-combat check).
        /// </summary>
        internal static bool PartyOnTheMove()
        {
            float now = UnityEngine.Time.time;
            try
            {
                var party = Kingmaker.Game.Instance?.Player?.PartyAndPets;
                if (party != null)
                    foreach (var member in party)
                        if (member != null && member.IsInGame && (member.View?.IsMoving() ?? false)) { _partyMovedAt = now; break; }
            }
            catch { _partyMovedAt = now; }
            return now - _partyMovedAt < 2f;
        }

        private bool TryPrepareQuiver(UnitEntityData unit)
        {
            if (unit == null || !QuiverMaker(unit)) return false;
            string block = OutOfCombatModeBlock() ?? QuiverUnitBlock(unit);
            if (block != null) { NoteQuiverBlock(unit, block); return false; }
            var quiver = Tactics.TacticalEngine.QuiverToPrepare(unit);
            if (quiver == null) return false;
            IssueOutOfCombatBuff(unit, quiver, unit.Descriptor?.CharacterName ?? "Unknown");
            return true;
        }

        /// <summary>★ v0.3.28 test 7: why this unit cannot start a cast out of combat now (null when it can).</summary>
        private static string QuiverUnitBlock(UnitEntityData unit)
        {
            if (!unit.IsInGame) return "not in the game";
            if (unit.IsSleeping) return "asleep (out of the game's update)";
            if (unit.IsInCombat) return "in combat";
            if (!(unit.Descriptor?.State?.CanAct ?? false)) return "cannot act";
            if (unit.View?.IsGetUp ?? false) return "getting up";
            if (!CustomBrainPatch.ShouldControlUnit(unit, out string why)) return why ?? "not controlled by AI Control";
            // A walk or any other order: the cast waits, as it always did (an exploration walk ends; logged once).
            if (GameAPI.HasPendingCommands(unit)) return "busy with a command";
            return null;
        }

        /// <summary>
        /// Queue a unit for pending buff application
        /// v0.2.2: 명령 실행 중인 유닛은 대기열에 추가
        /// </summary>
        public void QueuePendingBuff(UnitEntityData unit)
        {
            if (unit == null) return;
            string unitId = unit.UniqueId;
            if (!_pendingBuffUnits.Contains(unitId))
            {
                _pendingBuffUnits.Add(unitId);
                Main.Verbose($"[RT] {unit.Descriptor?.CharacterName}: its self buffs wait until it is free");
            }
        }

        /// <summary>
        /// Process pending buff queue (called from ProcessUnit)
        /// </summary>
        public void ProcessPendingBuffs()
        {
            if (_pendingBuffUnits.Count == 0) return;
            // ★ v1.0.7 (review): nobody is served in a fight, a dialogue, a cutscene, a pause or a load, nor while the party
            // walks; the units keep their place.
            if (OutOfCombatModeBlock() != null || PartyOnTheMove()) return;

            float currentTime = UnityEngine.Time.time;
            var unitsToRemove = new List<string>();

            foreach (var unitId in _pendingBuffUnits.ToList())
            {
                // 재시도 간격 체크
                if (_pendingBuffLastCheck.TryGetValue(unitId, out float lastCheck))
                {
                    if (currentTime - lastCheck < PENDING_BUFF_RETRY_INTERVAL)
                        continue;
                }
                _pendingBuffLastCheck[unitId] = currentTime;

                // 유닛 찾기
                var unit = Kingmaker.Game.Instance.State.Units
                    .FirstOrDefault(u => u != null && u.UniqueId == unitId);

                if (unit == null || !(unit.Descriptor?.State?.IsConscious ?? false))
                {
                    unitsToRemove.Add(unitId);
                    continue;
                }

                // 아직 명령 실행 중이면 대기
                // ★ v0.3.28 (codex review): queued commands count too; Run would otherwise clear the waiting order.
                if (GameAPI.HasPendingCommands(unit))
                    continue;

                // 전투 중이면 대기열에서 제거
                if (unit.CombatState?.IsInCombat ?? false)
                {
                    unitsToRemove.Add(unitId);
                    continue;
                }

                // ★ v1.0.7: taken off first; the call puts the unit back when more is left to cast or switch on.
                _pendingBuffUnits.Remove(unitId);
                ApplyPermanentBuffsOutOfCombat(unit, queueOnBusy: true);
            }

            foreach (var unitId in unitsToRemove)
            {
                _pendingBuffUnits.Remove(unitId);
                _pendingBuffLastCheck.Remove(unitId);
            }
        }

        /// <summary>
        /// Apply permanent buffs out of combat
        /// v0.2.2: 로깅 개선 + 대기열 지원
        /// </summary>
        public void ApplyPermanentBuffsOutOfCombat(UnitEntityData unit, bool queueOnBusy = false)
        {
            if (unit == null)
                return;
            // ★ v0.3.19: the one gate of the out-of-combat self-buff routine (after fights, between real-time decisions,
            // the busy-unit queue): off when the player buffs by hand or with a buff mod (Buff It 2 The Limit).
            // ★ v0.3.25: a toggle the AI's own spending ended (a trance with the focus) is put back under the toggle
            // setting instead (TacticalEngine.RestoreEndedToggles).
            bool recasts = Settings.ModSettings.Instance?.AiRecastsSelfBuffs ?? false;
            if (!recasts && !Tactics.TacticalEngine.HasEndedToggles(unit))
            {
                _pendingBuffUnits.Remove(unit.UniqueId);
                return;
            }
            // ★ v0.3.17: only units the AI controls (main character / companions / per-character AI settings); every
            // party member was buffed after combat, whatever the settings said.
            if (!CustomBrainPatch.ShouldControlUnit(unit) || SummonControl.IsOrdinarySummon(unit))   // ★ v1.0.7: a summon leaves with its fight
                return;

            string unitName = unit.Descriptor?.CharacterName ?? "Unknown";
            string unitId = unit.UniqueId;

            // ★ v1.0.7 (review): not into the dialogue or cutscene that often follows a fight, nor while others still fight.
            if (OutOfCombatModeBlock() != null)
            {
                if (queueOnBusy) QueuePendingBuff(unit);
                return;
            }

            if (!(unit.Descriptor?.State?.CanAct ?? false))
            {
                Main.Verbose($"[RT] {unitName}: Cannot act, skipping permanent buffs");
                return;
            }

            // ★ v0.3.28 (codex review): Empty checks slots only, not the game's waiting command queue.
            if (GameAPI.HasPendingCommands(unit))
            {
                Main.Verbose($"[RT] {unitName}: Commands in progress, skipping permanent buffs");
                if (queueOnBusy)
                {
                    QueuePendingBuff(unit);
                }
                return;
            }

            // 대기열에서 제거 (성공적으로 처리됨)
            _pendingBuffUnits.Remove(unitId);

            // ★ v0.3.25 (Psionics): a trance the AI's spending ended goes back on once its focus is back (one per call:
            // the next call sees the toggle's command running and waits).
            if (Tactics.TacticalEngine.RestoreEndedToggles(unit)) { QueuePendingBuff(unit); return; }
            if (!recasts) { WaitForEndedToggles(unit); return; }

            // ★ v0.3.28 test 10: Soul Power on the fight's corpses, before they are left behind (heals burn first).
            if (TryHarvestSouls(unit)) return;
            // ★ v0.3.28 (codex review): quiver preparation costs no combat turn; its native cast is still standard.
            if (TryPrepareQuiver(unit)) return;

            // ★ v0.3.3: never flip an on/off switch outside combat. Isekai's "Shift Form: Overlord / Mortal Guise" applies
            // its form buff when absent and REMOVES it when present; recast after every fight, it left Orvath's form to
            // chance. Such toggles are the player's choice out of combat (the turn-based engine still uses them in combat).
            // ★ user-ability-blacklist: listed ones are left out before the first castable is picked, so one cannot hold up
            // the others.
            var unappliedPermanentBuffs = AbilityClassifier.GetUnappliedPermanentBuffs(unit)
                .Where(c => c.Ability != null && !_upkeepIssued.Contains(UpkeepKey(unit, c.Ability)) &&
                            !Tactics.UserAbilityPolicy.Blocks(unit, c.Ability) && IsWorthKeepingUp(c.Ability, unit))
                .ToList();
            if (unappliedPermanentBuffs.Count > 0)
                Main.Verbose($"[RT] {unitName}: Found {unappliedPermanentBuffs.Count} unapplied permanent buffs");

            if (unappliedPermanentBuffs.Count == 0)
            {
                WaitForEndedToggles(unit);
                return;
            }

            // ★ v0.3.19 (release review): the first castable one. Only the first was tried: one that could not target
            // the caster stopped every other buff after it from ever being cast.
            var target = new TargetWrapper(unit);
            var nativeAbility = unappliedPermanentBuffs.Select(c => c.Ability)
                .FirstOrDefault(a => a.IsAvailableForCast && a.CanTarget(target) && !ModInterop.ContingencyWouldTake(unit, a, unit));   // ★ v1.0.6 (audit 6)
            if (nativeAbility == null)
            {
                Main.Verbose($"[RT] {unitName}: no unapplied permanent buff can be cast on itself now");
                WaitForEndedToggles(unit);
                return;
            }

            // ★ v1.0.7 (review): the game's brain tick skips groups out of combat, so the one call at the end of a fight cast
            // one buff and nobody came back for the next. The unit stays in the queue (PreBuffUpdater serves it) until
            // nothing is left; each ability once per break, so a buff that does not show as active is not cast again.
            _upkeepIssued.Add(UpkeepKey(unit, nativeAbility));
            IssueOutOfCombatBuff(unit, nativeAbility, unitName);
            QueuePendingBuff(unit);
        }

        private static string UpkeepKey(UnitEntityData unit, AbilityData ability) =>
            unit.UniqueId + "|" + Tactics.CombatMemory.AbilityKey(ability);

        /// <summary>★ v1.0.7: a toggle the AI's spending ended goes on again once its state is back: looked at every 5 s.</summary>
        private void WaitForEndedToggles(UnitEntityData unit)
        {
            if (!(Settings.ModSettings.Instance?.AiManagesToggles ?? true) || !Tactics.TacticalEngine.HasEndedToggles(unit)) return;
            QueuePendingBuff(unit);
            _pendingBuffLastCheck[unit.UniqueId] = UnityEngine.Time.time + 4f;
        }

        private UnitUseAbility IssueOutOfCombatBuff(UnitEntityData unit, AbilityData nativeAbility, string unitName)
        {
            try
            {
                var useAbilityCommand = new UnitUseAbility(nativeAbility, new TargetWrapper(unit));
                // ★ user-ability-blacklist: a refused command is not counted, nor does it delay the next one.
                if (!CommandDispatcher.Run(unit, useAbilityCommand, "RT ApplyPermanentBuffsOutOfCombat", out string failure))
                {
                    Main.Verbose($"[RT] {unitName}: out-of-combat buff {nativeAbility.Name} not issued - {failure}");
                    return null;
                }
                SetNextCommandTime(unit, useAbilityCommand);  // v0.2.21
                Main.Log($"[RT] ★ {unitName}: Out-of-combat permanent buff ({nativeAbility.Name})");
                return useAbilityCommand;
            }
            catch (Exception ex)
            {
                Main.Error($"[RT] Out-of-combat buff failed ({nativeAbility.Name}): {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// ★ v0.3.5: what the out-of-combat routine may cast, judged by what the ability actually does (Tactics.AbilityProfile)
        /// rather than by the classifier's "permanent buff" label. After 0.3.3 hid the Shift Form toggle, the label let
        /// through Soul Power (spends a daily use and corpses), Perfect Strike (a daily-use, next-attack buff) and an
        /// Inflict Light Wounds item cast on Camellia herself. Allowed: no item, no toggle, no damage/heal/burn effect, and a
        /// buff on the caster lasting hours or permanently, with a recognised combat effect, not already active.
        /// </summary>
        private static bool IsWorthKeepingUp(Kingmaker.UnitLogic.Abilities.AbilityData ability, UnitEntityData unit)
        {
            try
            {
                if (ability.SourceItem != null) return false;
                var profile = Tactics.AbilityProfile.Get(ability);
                if (profile == null || profile.IsToggle || profile.IsOneShot || profile.HealsBurn || profile.RestoresDailyUses) return false;
                // ★ v0.3.30: major forms are deliberate combat/pre-buff choices. A suppressed or expired transformation is
                // never an instruction for the automatic out-of-combat upkeep loop to apply it again (Ulbrig report).
                if (PolymorphFacts.GivesForm(profile)) return false;
                if (profile.DealsDamage || profile.Heals.Count > 0 || profile.Summons || profile.HarmfulEffects) return false;   // ★ v0.3.12: HarmfulEffects

                foreach (var buff in profile.CasterBuffs.Concat(profile.TargetBuffs).Distinct())
                {
                    if (!profile.IsPersistent(buff)) continue;
                    if (unit.Buffs.HasFact(buff)) continue;
                    if (profile.BuffAppliesTo(buff, ability, unit) == Tactics.EffectApplies.No) continue;
                    // ★ suppressed buffs (slice C1): no upkeep for a buff the unit's form would suppress on arrival.
                    if (Tactics.BuffSuppression.OnArrival(ability, buff, unit)) continue;
                    if (Tactics.RideSafety.EndsRide(buff, unit)) return false;   // ★ v1.0.3 (issue 10): it would throw the rider
                    // ★ v0.3.25 (Psionics): a held state the unit depends on (psionic focus: the feats that work only while
                    // it is held, the trance and the maneuvers that require it), though it has no effect of its own.
                    if (Tactics.TacticalEngine.RestoresHeldState(unit, profile, buff)) return true;
                    var analysis = BuffEffectAnalyzer.Analyze(buff);
                    if (analysis.Recognized && analysis.CombatValue >= 0.5f) return true;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[RT] IsWorthKeepingUp {ability?.Name}: {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// Apply permanent buffs to entire party
        /// </summary>
        public void ApplyPermanentBuffsToParty()
        {
            try
            {
                foreach (var unit in Kingmaker.Game.Instance.State.Units)
                {
                    if (unit == null) continue;
                    if (!unit.IsPlayerFaction) continue;
                    if (!(unit.Descriptor?.State?.IsConscious ?? false)) continue;
                    if (unit.CombatState?.IsInCombat ?? false) continue;

                    ApplyPermanentBuffsOutOfCombat(unit, queueOnBusy: true);
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[RT] ApplyPermanentBuffsToParty error: {ex.Message}");
            }
        }

        #endregion
    }
}
