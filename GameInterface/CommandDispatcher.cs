// ★ v0.2.119: Single entry point for every unit command the mod issues.
//
// Root cause this fixes (verified against Assembly-CSharp, WotR 2.x):
//   UnitCommand.TickApproaching(), in turn-based combat for a unit that is in combat, never path-finds on its
//   own. It follows `ForcedPath`, and if that is null it falls back to
//   `PathVisualizer.Instance.CurrentPathForUnit(view)` - the path the UI predicted to the MOUSE CURSOR for the
//   directly-controllable current unit (TurnController.UpdateActionPredictions -> DefaultPointerController.WorldPosition).
//   If neither exists the command is interrupted ("forcedPath was null or empty").
//   The game's own AI therefore always sets `ForcedPath` (AiBrainController.SelectAction: ForcedPath = context.BestPath,
//   computed by AiAction.ScorePath via UnitMovementAgent.FindPath + AstarPath.BlockUntilCalculated).
//   Commands issued by the mod had no ForcedPath, so companions either walked along the mouse-hover path or the
//   command was silently interrupted (Commands.Empty == true right after "Command registered").
//
// This class reproduces what native AI does - compute the path with the game's pathfinder and attach it as
// ForcedPath - and nothing more. Real-time combat and out-of-combat movement do not use ForcedPath
// (TickApproaching calls view.MoveTo there), so commands are passed through unchanged in those modes.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Pathfinding;
using Pathfinding.Util;
using TurnBased.Controllers;
using UnityEngine;

namespace CompanionAI_Pathfinder.GameInterface
{
    public static partial class CommandDispatcher
    {
        /// <summary>
        /// Native infusion transition, execution only. IsOn creates its own activation command; adopt that exact
        /// instance here without issuing another. Native command deduplication is Judgment-specific, so pre-queuing
        /// an infusion command makes OnDidTurnOn replace it and its interruption clears the activation request.
        /// Free, untargeted activations have no movement path to prepare. Off switches have no native unit command.
        /// </summary>
        internal static bool Run(UnitEntityData unit, ActivatableAbility activate, IList<ActivatableAbility> stop,
            string label, out UnitCommand command, out string failure)
        {
            command = null;
            failure = null;
            if (unit == null || !unit.IsInCombat) { failure = "infusion transition is combat-only"; return false; }
            // ★ v0.5.0 audit (MOD-02): enforce fresh summon/companion authority and CodexLib manual-lock sentinels on toggle dispatch.
            if (!SummonControl.AllowsIssue(unit, out string summonRefusal))
            { failure = summonRefusal ?? "unit is no longer driven by AI Control"; return false; }
            if (!(Settings.ModSettings.Instance?.AiManagesToggles ?? true))
            { failure = "AI toggle management is off"; return false; }
            // ★ user-ability-blacklist: a blocked start is refused before any infusion is stopped (nothing changes).
            if (activate != null && Tactics.UserAbilityPolicy.Blocks(unit, activate))
            { failure = Tactics.UserAbilityPolicy.Refusal(activate.Name); return false; }
            if (activate?.Blueprint != null && !Tactics.ToggleLockRules.CanSwitchOn(activate.Blueprint.WeightInGroup))
            { failure = "toggle is locked against manual activation"; return false; }
            if (stop != null)
            {
                foreach (var s in stop)
                    if (s?.Blueprint != null && !Tactics.ToggleLockRules.CanSwitchOff(s.Blueprint.WeightInGroup))
                    { failure = "toggle is locked against manual deactivation"; return false; }
            }
            try
            {
                if (activate != null)
                {
                    if (!activate.Blueprint.ActivateWithUnitCommand || activate.Blueprint.IsTargeted ||
                        UnitActivateAbility.GetCommandType(activate) != UnitCommand.CommandType.Free || activate.ResourceCount.HasValue)
                    { failure = "infusion activation no longer has the supported free/resource-free shape"; return false; }
                    if (!activate.IsAvailable) { failure = "infusion is no longer available"; return false; }
                }
                foreach (var toggle in stop) toggle.IsOn = false;
                if (activate != null)
                {
                    activate.IsOn = true;
                    if (!activate.IsOn && !activate.IsStarted)
                    { failure = "native activation request was refused"; return false; }
                    command = unit.Commands.Raw.Concat(unit.Commands.Queue)
                        .FirstOrDefault(c => c is UnitActivateAbility activation && activation.Ability == activate &&
                                             !c.IsFinished && unit.Commands.ContainsOrQueued(c));
                    if (command != null)
                    {
                        // Native Run has already initialized/accepted this instance. Running it again would replace
                        // or interrupt it. Track the real command so both drivers wait for its native DidAct/buff.
                        CommandTrace.Track(unit, command, label, null);
                    }
                    else
                    {
                        var installed = activate.AppliedBuff;
                        if (!activate.IsStarted || installed == null || !installed.Active || !installed.IsTurnedOn ||
                            installed.Context?.MaybeCaster != unit)
                        {
                            activate.IsOn = false; // A stale request is not a successful activation.
                            failure = "native activation produced neither a pending command nor an installed buff";
                            return false;
                        }
                    }
                }
                return true;
            }
            catch (Exception ex) { failure = ex.Message; return false; }
        }

        /// <summary>Claim key used while our path is being calculated (mirrors DecisionContext's claiming).</summary>
        private const string PathClaimKey = "companionai_dispatcher_path";

        /// <summary>
        /// Initialise, (in turn-based combat) attach a game-computed path, and run the command.
        /// Returns false with a reason when the command could not be issued or was rejected immediately.
        /// </summary>
        /// <param name="avoidAreas">★ v0.3.17: the AI priced this move as entering no harmful area: refuse it when the
        /// game's path does (turn-based, where the path is computed here). Camellia walked into Grease to touch a summon
        /// along a path that bent through it, while the move had been priced along a straight line that did not.</param>
        /// <param name="fiveFootOnly">★ v0.3.18 (test10): turn-based, the move was chosen as a 5-foot step (it provokes
        /// nothing and keeps the full attack): refused when the real path is longer than the step allows. The step was
        /// priced as a straight line; around an ally or a corner the path grew to 3.3 m and 6.6 m, became a normal move
        /// (ApplyTurnBasedMovementLimit) and provoked - Aeiluvetar went down from full HP.</param>
        /// <param name="pathAttackers">★ v0.3.20 (test8): counts the attacks of opportunity along a walk (the engine's own
        /// rule, TacticalEngine.PathAttackers); with <paramref name="pricedAttacks"/>, the number the move was priced for on
        /// the straight line. The walk the game will really take is counted, and a walk that provokes more is refused
        /// (<see cref="MoreAttacksOfOpportunityFailure"/>) so the engine prices the option again with it. A path around an
        /// ally or a corner can pass enemies the straight line did not.</param>
        public static bool Run(UnitEntityData unit, UnitCommand command, string label, out string failure, bool avoidAreas = false,
                               bool fiveFootOnly = false, Func<IList<Vector3>, List<UnitEntityData>> pathAttackers = null,
                               int pricedAttacks = 0, Func<IList<Vector3>, string> pathConstraint = null, bool oneMoveWalk = false)
        {
            failure = null;
            if (unit == null || command == null)
            {
                failure = "null unit or command";
                return false;
            }

            // ★ user-ability-blacklist: the last safeguard for every ability AI Control issues (only the mod calls this; the
            // game's own, the player's and other mods' commands never come here).
            if (command is UnitUseAbility use && Tactics.UserAbilityPolicy.Blocks(unit, use.Ability))
            {
                failure = Tactics.UserAbilityPolicy.Refusal(use.Ability?.Name);
                CommandTrace.LogRejected(unit, command, label, failure);
                return false;
            }
            // ★ summon control: the last safeguard for a summoned creature - the control conditions hold at issue too
            // (its summoner's AI switched off, the feature or the mode switched off since the decision), and it never
            // casts a summoning spell or spends an item or a material component.
            if (SummonControl.IsOrdinarySummon(unit))
            {
                if (!SummonControl.ShouldDriveForIssue(unit, out string notDriven))
                    failure = "summon not driven: " + notDriven;
                else if (command is UnitUseAbility cast)
                    failure = SummonControl.AbilityRefusal(unit, cast.Ability);
                if (failure != null)
                {
                    CommandTrace.LogRejected(unit, command, label, failure);
                    return false;
                }
            }

            try
            {
                if (!TryPrepare(unit, command, out float pathLength, out bool hasPath, out failure,
                                avoidAreas, fiveFootOnly, pathAttackers, pricedAttacks, preflight: false, pathConstraint: pathConstraint,
                                oneMoveWalk: oneMoveWalk))
                {
                    CommandTrace.LogRejected(unit, command, label, failure);
                    return false;
                }
                if (hasPath) ApplyTurnBasedMovementLimit(unit, pathLength);
                // ★ v1.0.6 review3: Wrath Tactics leaves a companion alone while it walks where the player sent it, which it tells from
                // the walk's AiCanInterruptMark. AI Control's own walks may be interrupted by its rules.
                if (command is UnitMoveTo && !CombatController.IsInTurnBasedCombat() && (Settings.ModSettings.Instance?.WrathTacticsFirst ?? true) &&
                    ModInterop.WrathTacticsActive && ModInterop.WrathManages(unit))
                    command.AiCanInterruptMark = true;

                unit.Commands.Run(command);
                RunMountWalk(unit, command);   // ★ v1.0.3: the walk prepared for its mount (turn-based)

                // UnitCommands.Run() returns silently when CanRunCommand() fails (unconscious, CantUseStandardActions)
                // or when a special handler consumed the command; in both cases our instance is not in a slot.
                // ★ v0.3.19 (test5): queued behind a command the game put first (Gather Power before a blast, the Kinetic
                // Blade's activation before an attack: UnitCommands.TryUseCustomHandler) is accepted - it runs when that
                // one ends. Read as refused, the engine issued its next option at once, and UnitCommands.Run cleared the
                // queue: the blast or attack was lost every time.
                if (!IsInSlots(unit, command) && unit.Commands.ContainsOrQueued(command) && !command.IsFinished)
                {
                    UnitCommand first = null;
                    foreach (var c in unit.Commands.Raw) if (c != null && !c.IsFinished) { first = c; break; }
                    Main.Log($"[Dispatch] {unit.CharacterName}: {label} queued behind {(first?.GetType().Name ?? "another command")}" +
                             (first is UnitUseAbility before ? $" ({before.Ability?.Name})" : ""));
                }
                else if (!IsInSlots(unit, command))
                {
                    failure = command.IsFinished ? $"command ended immediately ({command.Result})" : "command not accepted by UnitCommands.Run";
                    CommandTrace.LogRejected(unit, command, label, failure);
                    return false;
                }

                CommandTrace.Track(unit, command, label, hasPath ? pathLength : (float?)null);
                Tactics.CoupDeGraceDelivery.NoteIssued(unit, command);
                return true;
            }
            catch (Exception ex)
            {
                failure = $"exception: {ex.Message}";
                Main.Error($"[Dispatch] {unit.CharacterName}: {label}: {ex}");
                return false;
            }
        }

        /// <summary>
        /// ★ test1-scoring-fixes: validate one proposed approach without issuing a command, changing movement limits,
        /// activating a mode or retaining a path. Actual execution calls Run and validates again against current state.
        /// </summary>
        public static bool CanPrepare(UnitEntityData unit, UnitCommand command, out string failure, bool avoidAreas = false,
                                      bool fiveFootOnly = false, Func<IList<Vector3>, List<UnitEntityData>> pathAttackers = null,
                                      int pricedAttacks = 0, Func<IList<Vector3>, string> pathConstraint = null,
                                      bool oneMoveWalk = false) =>
            CanPrepareMeasured(unit, command, out _, out failure, avoidAreas, fiveFootOnly, pathAttackers, pricedAttacks, pathConstraint,
                               oneMoveWalk);

        /// <summary>
        /// ★ v0.5.80 review2: the same preview, with the length of the native path it prepared (0 when the command needs no
        /// walk). For a check the walk must pass beyond this preparation's own rules (Mobility's half speed:
        /// TacticalEngine.MobilityWalkFits).
        /// </summary>
        public static bool CanPrepareMeasured(UnitEntityData unit, UnitCommand command, out float pathLength, out string failure,
                                              bool avoidAreas = false, bool fiveFootOnly = false,
                                              Func<IList<Vector3>, List<UnitEntityData>> pathAttackers = null, int pricedAttacks = 0,
                                              Func<IList<Vector3>, string> pathConstraint = null, bool oneMoveWalk = false)
        {
            pathLength = 0f;
            failure = null;
            try
            {
                // Ordinary UnitAttack.Init configures animation handles/speed. The game's inspection mode does not;
                // restore only its native approach radius, which inspection intentionally leaves unset.
                if (command is UnitAttack attack && command.Executor == null)
                {
                    attack.OnlyForInspect = true;
                    attack.Init(unit);
                    attack.ApproachRadius = UnitAttack.GetApproachRadius(
                        attack.PlannedAttack?.Hand?.Weapon ?? unit.GetFirstWeapon(), unit, attack.Target);
                }
                return TryPrepare(unit, command, out pathLength, out _, out failure,
                                  avoidAreas, fiveFootOnly, pathAttackers, pricedAttacks, preflight: true, pathConstraint: pathConstraint,
                                  oneMoveWalk: oneMoveWalk);
            }
            catch (Exception ex)
            {
                failure = $"approach validation unavailable: {ex.Message}";
                return false;
            }
            finally
            {
                // ForcedPath owns a claim on the native path; the preview must release it on every exit.
                if (command != null) command.ForcedPath = null;
            }
        }

        private static bool NeedsTemporaryApproachPath(UnitEntityData unit, UnitCommand command) =>
            unit != null && unit.IsInCombat && unit.RiderPart == null && command.ForcedPath == null &&
            !(command is UnitMoveAlongPath) && command.ShouldUnitApproach;

        /// <summary>Shared preparation rules. This method never changes live movement limits or command slots.</summary>
        private static bool TryPrepare(UnitEntityData unit, UnitCommand command, out float pathLength, out bool hasPath,
                                       out string failure, bool avoidAreas, bool fiveFootOnly,
                                       Func<IList<Vector3>, List<UnitEntityData>> pathAttackers, int pricedAttacks,
                                       bool preflight, Func<IList<Vector3>, string> pathConstraint, bool oneMoveWalk = false)
        {
            pathLength = 0f;
            hasPath = false;
            failure = null;
            LastTooFarEnd = null;   // belongs to this preparation only
            if (unit == null || command == null)
            {
                failure = "null unit or command";
                return false;
            }
            // UnitCommands.Run() calls Init() only when Executor is null; Init() is where commands compute
            // ApproachRadius (UnitAttack/UnitUseAbility.Init), which we need before path-finding.
            if (command.Executor == null)
                command.Init(unit);

            if (!Tactics.CoupDeGraceDelivery.TryPrepare(unit, command, out failure)) return false;

            // ★ v1.0.3 (user feedback: mounted characters): in turn-based combat a rider's walk is its mount's, on the
            // mount's own movement and path (MountedWalks.cs). `walker` and `walk` are who walks and with which command.
            UnitEntityData walker = unit;
            UnitCommand walk = command;
            if (NeedsMountWalk(unit, command))
            {
                walk = CreateMountWalk(unit, command, out walker, out failure);
                if (walk == null) return false;
            }

            if (NeedsPrecomputedPath(walker, walk) || (preflight && NeedsTemporaryApproachPath(walker, walk)))
            {
                // Native AiAction.ScorePath rejects actions that need movement when none is left
                // (GetRemainingMovementRange(total: true) <= 0). Without this the command is accepted, cannot
                // move, and UnitCommandController force-finishes it as "Success" without acting.
                TurnController turn = CombatController.IsInTurnBasedCombat()
                    ? Game.Instance?.TurnBasedCombatController?.CurrentTurn : null;
                if (turn != null && turn.Rider == unit && turn.GetRemainingMovementRange(walker, true, false) <= 0f)
                {
                    failure = walker == unit ? "target out of reach and no movement left this turn"
                                             : "target out of reach and its mount has no movement left this turn";
                    return false;
                }

                if (!TryAttachPath(walker, walk, out pathLength, out failure, out int trimmed))
                {
                    return false;
                }
                if (pathConstraint != null && (failure = PathConstraintFailure(pathConstraint, walk.ForcedPath?.vectorPath)) != null)
                {
                    walk.ForcedPath = null;
                    return false;
                }

                // ★ v0.3.29 test 8 (v0.3.29 test 7 turn-based log): a walk whose path goes nowhere - cut back to where the
                // unit stands (the cells ahead held by allies: TrimAllyBlockedEnd) - never ends: the game's walk waits on
                // it until the turn's 4 s command wait gives up. Seelah lost three turns so (an advance on the Neophyte
                // Wizard from the door, one on the Cultist Archer, and the touch of a Cure Light Wounds for Camellia at
                // 58 % HP), 0.0 m each. Refused here, the engine takes its next best option; the target counts as out
                // of reach this turn (TacticalDriver.RecordRejected).
                // Attacks and spells are refused at their path's end below (PathEndVerdict).
                if (turn != null && command is UnitMoveTo && pathLength < NowhereWalk &&
                    FlatDistance(unit.Position, command.ApproachPoint) - command.ApproachRadius > NowhereWalk + 0.3f)
                {
                    walk.ForcedPath = null;
                    failure = $"{OutOfReachFailure} (the walk goes nowhere: {pathLength:F1}m, held where it stands)";
                    return false;
                }

                if (fiveFootOnly && turn != null && turn.Rider == unit &&
                    (!turn.HasFiveFootStep(walker) || pathLength > turn.GetRemainingFiveFootStepRange(walker) + 0.05f))
                {
                    walk.ForcedPath = null;
                    failure = $"the 5-foot step's path is {pathLength:F1}m - longer than the step";
                    return false;
                }

                // ★ v0.3.10: once a 5-foot step was taken, the game allows no other movement this turn
                // (TurnController.ShouldRestrictNormalMovement). Lann stepped out of melee and then had three commands
                // force-finished without acting; Albedo issued the same Advance fifteen times.
                if (turn != null && turn.Rider == unit && turn.GetMetersMovedByFiveFootStep(walker) > 0f &&
                    pathLength > turn.GetRemainingFiveFootStepRange(walker) + 0.05f)
                {
                    walk.ForcedPath = null;
                    failure = $"a 5-foot step was taken this turn: {pathLength:F1}m of movement is not allowed";
                    return false;
                }

                // ★ v0.3.20 (0.3.19 release logs): a standard action after the walk - the walk must fit one move action
                // (TurnController.GetRemainingMovementTime with singleActionMove, the game's own split). A longer
                // path is walked with the standard action too, and the attack or spell is then force-finished
                // unstarted: Aeiluvetar (15.0 m), Lann (16.3 m), Orvath (15.7 m) and Camellia's Grease (13.0 m) lost
                // their turns in one round of the turn-based log, the navmesh path being far longer than the line
                // the option was priced on. Refused here, the engine takes its next best option.
                // ★ S2: and a walk to a free side of a crowded target, whose action follows on the next decision
                // (oneMoveWalk: TacticalEngine.OneMoveWalk) - the same split, asked for by the caller.
                bool actsAfterWalk = command.Type == UnitCommand.CommandType.Standard &&
                    !(command is UnitAttack fullAttack && fullAttack.ForceFullAttack) &&
                    !(command is UnitUseAbility walkThenCast && (walkThenCast.Ability.RequireFullRoundAction ||
                                                                  Analysis.AbilityClassifier.IsChargeAbility(walkThenCast.Ability)));
                if (turn != null && turn.Rider == unit && (actsAfterWalk || oneMoveWalk && command is UnitMoveTo) &&
                    !(turn.HasFiveFootStep(walker) && pathLength <= turn.GetRemainingFiveFootStepRange(walker) + 0.05f))
                {
                    // ★ v1.0.3: the mount's walk leaves the rider's actions alone (both of its moves, then the rider's attack
                    // or spell - the game's own "two actions, rider only" full attack).
                    float oneMove = Tactics.TacticalEngine.ApplyPendingMobilityMoveRange(
                        unit, (walker != unit ? turn.GetRemainingTime(walker)
                                                              : turn.GetRemainingMovementTime(walker, false, true)) * walker.CurrentSpeedMps);
                    if (pathLength > oneMove + 0.3f)
                    {
                        // ★ v1.0.3 review5: the path's end, when the action would work from there: a unit with nothing else to
                        // do walks on to it (TacticalEngine.AddTooFarAdvances).
                        var points = walk.ForcedPath?.vectorPath;
                        if (walker == unit && points != null && points.Count > 0 && !(command is UnitMoveTo) &&
                            PathEndVerdict(walker, walk, out _, out _) == Tactics.SpotRules.PathEnd.InReach)
                            LastTooFarEnd = points[points.Count - 1];
                        walk.ForcedPath = null;
                        failure = $"the path ({pathLength:F1}m) is {LongerThanOneMoveFailure} ({oneMove:F1}m)";
                        return false;
                    }
                }

                // ★ v0.3.10: the path must end within reach, as native AI checks (AiAction.ScorePath:
                // UnitCommand.IsUnitCloseEnough on the last waypoint). A path trimmed short by an ally standing at its
                // end left Seelah, Albedo and Camellia next to their target with the attack force-finished unstarted.
                // ★ S2: a walk to a free side of a crowded target is held to its spot the same way - a path that cannot get
                // to that cell ends on another, and the action priced from the spot would not follow.
                if (!(command is UnitMoveTo) || oneMoveWalk || fiveFootOnly)
                {
                    var end = PathEndVerdict(walker, walk, out float shortBy, out var witness);
                    if (end != Tactics.SpotRules.PathEnd.InReach)
                    {
                        walk.ForcedPath = null;
                        // ★ v0.3.20: within range at the end but no line of sight read "0.0m short".
                        // ★ S2: by the game's own distance (flat while the height differs little): the straight distance
                        // read a sight failure on a slope as a shortfall.
                        failure = end == Tactics.SpotRules.PathEnd.NoSight
                            ? NoSightAtPathEndFailure : $"{OutOfReachFailure} ({Math.Max(0.1f, shortBy):F1}m short)";
                        // What the next log needs to tell a crowded target from a blocked sight line; from values already
                        // read, on a refusal only.
                        LogPathEndRefusal(unit, end, witness, trimmed, pathLength, failure);
                        return false;
                    }
                }

                if (avoidAreas && (PathEntersArea(walker, walk, out string area) ||
                                   walker != unit && PathEntersArea(unit, walker, walk.ForcedPath?.vectorPath, walk, walk.ApproachRadius,
                                                                    out area, out _, out _, out _)))
                {
                    walk.ForcedPath = null;
                    failure = $"the path walks into {area}";
                    return false;
                }

                // ★ v0.3.0: a full attack is only legal after at most a 5-foot step; ForceFullAttack bypasses the
                // game's own check, so enforce it here before anything moves.
                // ★ v1.0.3: a rider's full attack survives its mount's walk (UnitAttack reads the rider's own move action; the
                // smart cursor's full attack after two actions of movement is offered to riders only): two moves at most.
                if (walker != unit && command is UnitAttack && turn != null &&
                    pathLength > turn.GetRemainingTime(walker) * walker.CurrentSpeedMps + 0.3f)
                {
                    walk.ForcedPath = null;
                    failure = $"the mount's path ({pathLength:F1}m) is longer than its movement this turn";
                    return false;
                }
                if (walker == unit && command is UnitAttack forcedFull && forcedFull.ForceFullAttack && turn != null &&
                    (!turn.HasFiveFootStep(walker) || pathLength > turn.GetRemainingFiveFootStepRange(walker) + 0.05f))
                {
                    walk.ForcedPath = null;
                    failure = $"full attack needs {pathLength:F1}m of movement (more than a 5-foot step)";
                    return false;
                }

                // A walk the game makes as a 5-foot step provokes nothing (ApplyTurnBasedMovementLimit below); a longer
                // one (an advance) goes only as far as this turn's movement. Its time left, not GetRemainingMovementRange:
                // that answers the 5-foot step's range while the limit set for the last command is still the step.
                bool ownTurn = turn != null && turn.Rider == unit;
                if (pathAttackers != null &&
                    !(ownTurn && turn.HasFiveFootStep(walker) && pathLength <= turn.GetRemainingFiveFootStepRange(walker)) &&
                    WalkProvokesMore(walker, walk.ForcedPath?.vectorPath, walk, pathAttackers, pricedAttacks, out failure,
                                     ownTurn ? turn.GetRemainingTime(walker) * walker.CurrentSpeedMps : float.MaxValue))
                {
                    walk.ForcedPath = null;
                    return false;
                }
                hasPath = true;
                if (walker != unit && !preflight) KeepMountWalk(command, walker, walk, pathLength, turn);
            }
            // ★ v0.3.18 (test10): real time checks the walk against harmful areas too. The game's real-time approach
            // follows its own navmesh path, which bends around obstacles where the straight line the move was priced
            // on did not: Seelah and Camellia walked into Grease that the straight line missed and lay prone for most
            // of the fight (0.3.18-test9 real-time log). The path is asked of the pathfinder on its own (not the
            // unit's seeker, which may be steering the unit right now) and only checked, never attached: the game
            // still walks its own path; a refused option makes the engine take the next best one.
            // ★ v0.3.20 (test8): and against attacks of opportunity, on the same walk (asked once for both checks).
            else if ((avoidAreas || pathAttackers != null || pathConstraint != null) && RealTimeWalkRefused(unit, command, avoidAreas, pathAttackers,
                pricedAttacks, out failure, diagnostics: !preflight, pathConstraint: pathConstraint))
            {
                return false;
            }
            if (pathConstraint != null && !command.ShouldUnitApproach &&
                (failure = PathConstraintFailure(pathConstraint, new[] { unit.Position })) != null) return false;
            return true;
        }

        private static string PathConstraintFailure(Func<IList<Vector3>, string> constraint, IList<Vector3> path)
        {
            if (constraint == null) return null;
            try { return constraint(path); }
            catch (Exception ex) { return "exit path validation unavailable: " + ex.GetType().Name; }
        }

        /// <summary>Convenience overload for call sites that only log failures.</summary>
        public static bool Run(UnitEntityData unit, UnitCommand command, string label)
        {
            return Run(unit, command, label, out _);
        }

        /// <summary>
        /// ★ v0.3.0: Attach a game-computed path to a command the GAME created for a unit (e.g. the mount command
        /// SaddledUnitController builds from a rider's order). Same rules as for our own commands.
        /// </summary>
        public static bool AttachPathIfNeeded(UnitEntityData executor, UnitCommand command, out float pathLength, out string failure)
        {
            pathLength = 0f;
            failure = null;
            if (executor == null || command == null) return false;
            if (!NeedsPrecomputedPath(executor, command)) return false;
            if (!TryAttachPath(executor, command, out pathLength, out failure, out _)) return false;
            ApplyTurnBasedMovementLimit(executor, pathLength);
            return true;
        }

        /// <summary>
        /// ★ v0.3.10 / S2: what the path's last point is to the command, by the game's own test
        /// (UnitCommand.IsUnitCloseEnough: its mechanics distance and, where the command needs it, eye-level sight).
        /// </summary>
        private static Tactics.SpotRules.PathEnd PathEndVerdict(UnitEntityData unit, UnitCommand command, out float shortBy,
                                                              out Core.PathEndDiagnosticLog.Snapshot witness)
        {
            shortBy = 0f;
            witness = default;
            try
            {
                var points = command.ForcedPath?.vectorPath;
                if (points == null || points.Count == 0) return Tactics.SpotRules.PathEnd.InReach;
                Vector3 end = points[points.Count - 1];
                Vector3 eye = end + (unit.EyePosition - unit.Position);
                Vector3 goal = command.ApproachPoint;
                float radius = command.ApproachRadius;
                bool needSight = command.NeedLoS;
                bool close = UnitCommand.IsUnitCloseEnough(goal, end, eye, radius, needSight,
                                                           command.GetTargetLOSObjectFudgeRadius());
                float distance = Owlcat.Runtime.Core.Utils.GeometryUtils.MechanicsDistance(goal, end);
                var verdict = Tactics.SpotRules.JudgePathEnd(close, distance, radius, needSight, out shortBy);
                witness = new Core.PathEndDiagnosticLog.Snapshot
                {
                    EndX = end.x, EndY = end.y, EndZ = end.z, GoalX = goal.x, GoalY = goal.y, GoalZ = goal.z,
                    Distance = distance, Radius = radius, NeedSight = needSight
                };
                return verdict;
            }
            catch (Exception ex)
            {
                LogPathEndError(unit, ex);
                return Tactics.SpotRules.PathEnd.InReach;
            }
        }

        private static void LogPathEndError(UnitEntityData unit, Exception ex)
        {
            // ★ v0.5.0 audit (HYG-01): retain the existing InReach fallback while reporting once per fight at normal
            // level so a systematic geometry/navmesh exception is visible in playtest logs.
            if (Tactics.CombatMemory.FirstThisFight("path-end-err|" + ex.GetType().Name))
                Main.Log($"[Dispatch] {unit?.CharacterName}: reach check skipped ({ex.GetType().Name}: {ex.Message}); keeping existing fallback");
            else if (Main.VerboseOn)
                Main.Verbose($"[Dispatch] {unit?.CharacterName}: reach check skipped: {ex.Message}");
        }

        /// <summary>★ v0.5.0 audit (SAFE-01 + Claude ee31585 follow-up): true when a command (or the rider command it
        /// delegates) was issued by the player via ground/unit click (CreatedByPlayer) or action-bar/ability click.</summary>
        internal static bool IsPlayerCommand(UnitCommand command) =>
            command != null && (command.CreatedByPlayer || (command.RiderCommand?.CreatedByPlayer ?? false) ||
                                CommandTrace.IsPlayerClickCommand(command) ||
                                (command.RiderCommand != null && CommandTrace.IsPlayerClickCommand(command.RiderCommand)));

        /// <summary>★ v0.5.0 audit (SAFE-01): true when <paramref name="unit"/> or its mount has an unfinished player-issued command.</summary>
        internal static bool HasPlayerCommand(UnitEntityData unit)
        {
            if (unit == null) return false;
            try
            {
                if (HasActivePlayerCommand(unit.Commands)) return true;
                var mount = unit.RiderPart?.SaddledUnit;
                if (mount != null && HasActivePlayerCommand(mount.Commands)) return true;
            }
            catch { }
            return false;
        }

        private static bool HasActivePlayerCommand(UnitCommands commands)
        {
            if (commands == null || commands.Empty) return false;
            var raw = commands.Raw;
            if (raw != null)
            {
                for (int i = 0; i < raw.Length; i++)
                {
                    var cmd = raw[i];
                    if (cmd != null && !cmd.IsFinished && IsPlayerCommand(cmd)) return true;
                }
            }
            var queue = commands.Queue;
            if (queue != null)
            {
                foreach (var cmd in queue)
                {
                    if (cmd != null && !cmd.IsFinished && IsPlayerCommand(cmd)) return true;
                }
            }
            return false;
        }

        private static readonly Core.PathEndDiagnosticLog PathEndNotes = new Core.PathEndDiagnosticLog();

        private static void LogPathEndRefusal(UnitEntityData unit, Tactics.SpotRules.PathEnd reason,
            Core.PathEndDiagnosticLog.Snapshot witness, int trimmed, float pathLength, string failure)
        {
            if (!Main.VerboseOn) return;
            // Only the detailed witness is bounded. Do not change native checks, failure text, retries or dispatch.
            try
            {
                witness.Reason = (int)reason; witness.Trimmed = trimmed; witness.PathLength = pathLength;
                if (!PathEndNotes.Observe(Tactics.CombatMemory.Fight, unit.UniqueId, witness)) return;
                Main.Verbose($"[Dispatch] {unit.CharacterName}: path end refused ({failure}) - {FormatPathEnd(witness)}, " +
                    $"{trimmed} ally-held end point(s) trimmed, {pathLength:F1}m path (detail bounded per fight/unit/query)");
            }
            catch { } // Diagnostic state cannot turn a native refusal into an accepted command or exception.
        }

        private static string FormatPathEnd(Core.PathEndDiagnosticLog.Snapshot s) =>
            $"end ({s.EndX:F1},{s.EndY:F1},{s.EndZ:F1}) to goal ({s.GoalX:F1},{s.GoalY:F1},{s.GoalZ:F1}): " +
            $"{s.Distance:F2}m by the game's distance, radius {s.Radius:F2}m, " +
            $"height apart {Math.Abs(s.EndY - s.GoalY):F1}m, sight needed={s.NeedSight}";

        /// <summary>
        /// ★ v0.3.17: the command's ForcedPath, up to where the unit arrives (its own approach radius), walks into a
        /// harmful area it is not already in (AoeDangerAnalyzer.EnteringDanger, the same test the AI prices moves with).
        /// </summary>
        private static bool PathEntersArea(UnitEntityData unit, UnitCommand command, out string area) =>
            PathEntersArea(unit, command.ForcedPath?.vectorPath, command, out area);

        /// <summary>The start of the failure text of a real-time walk refused for a harmful area.</summary>
        public const string WalksIntoAreaFailure = "the path walks into";

        /// <summary>★ v0.3.20: failure texts the engine reads (TacticalDriver.RecordRejected) - the path ends short of the
        /// target, or in range without seeing it; a walk-then-act path longer than one move action.</summary>
        public const string OutOfReachFailure = "path ends out of reach";
        public const string NoSightAtPathEndFailure = "path ends without line of sight to the target";
        public const string LongerThanOneMoveFailure = "longer than one move action";

        /// <summary>★ v0.3.29 test 8: metres below which a turn-based walk's path goes nowhere (TryPrepare).</summary>
        private const float NowhereWalk = 0.1f;

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>★ v0.3.20 (test8): the failure text of a walk refused for provoking more attacks of opportunity than
        /// the move was priced for (TacticalDriver.RecordRejected reads it).</summary>
        public const string MoreAttacksOfOpportunityFailure = "the walk provokes more attacks of opportunity";

        /// <summary>
        /// ★ v0.3.18 (test10): real time - the walk the game would take, asked of the pathfinder directly, checked against
        /// harmful areas (<paramref name="avoidAreas"/>) and ★ v0.3.20 (test8) attacks of opportunity
        /// (<paramref name="pathAttackers"/>). The path is asked only when a check needs it: a harmful area or an enemy
        /// near the straight line.
        /// </summary>
        private static bool RealTimeWalkRefused(UnitEntityData unit, UnitCommand command, bool avoidAreas,
                                                Func<IList<Vector3>, List<UnitEntityData>> pathAttackers, int pricedAttacks,
                                                out string failure, bool diagnostics, Func<IList<Vector3>, string> pathConstraint)
        {
            LastAreaCrossing = null; // A refusal belongs to this exact preparation attempt.
            failure = null;
            if (CombatController.IsInTurnBasedCombat() || !unit.IsInCombat) return false;
            if (command is UnitMoveAlongPath || !command.ShouldUnitApproach) return false;
            // ★ v0.5.0 audit (SAFE-03): in real time SaddledUnitController delegates the rider's approach walk to its
            // mount (SaddledUnit). Validate the mount's actual navmesh walk against harmful areas for BOTH rider and
            // mount, and against AoOs up to the mount's stopping distance.
            bool mounted = unit.RiderPart != null;
            var mover = mounted ? unit.RiderPart.SaddledUnit : unit;
            if (mover == null) return false;
            try
            {
                float effectiveRadius = command.ApproachRadius;
                if (mounted && command is UnitAttack attack && !attack.HasRangedAttack && attack.TargetUnit != null)
                {
                    bool mountCanAttack = mover.Descriptor?.State != null && mover.Descriptor.State.CanAct &&
                                          !mover.Descriptor.State.HasCondition(Kingmaker.UnitLogic.UnitCondition.CanNotAttack);
                    float mountMeleeReach = (mover.GetFirstWeapon()?.AttackRange.Meters ?? Kingmaker.Utility.GameConsts.MinWeaponRange.Meters) +
                                            mover.Corpulence + attack.TargetUnit.Corpulence;
                    effectiveRadius = Tactics.MountedWalkRules.EffectiveApproachRadius(
                        command.ApproachRadius, mountMeleeReach, isMeleeAttack: true, mountCanAttack);
                }

                // The circle around the midpoint covers every walk that does not detour far, and a far detour leaves
                // the check unneeded.
                Vector3 start = mover.Position, goal = command.ApproachPoint;
                Vector3 middle = (start + goal) * 0.5f;
                float half = Vector3.Distance(start, goal) * 0.5f;
                bool riderAreaCheck = avoidAreas && Analysis.AoeDangerAnalyzer.HarmfulAreaNear(unit, middle, half + 3f);
                bool mountAreaCheck = avoidAreas && mounted && Analysis.AoeDangerAnalyzer.HarmfulAreaNear(mover, middle, half + 3f);
                bool areaCheck = riderAreaCheck || mountAreaCheck;
                bool attackCheck = pathAttackers != null && EnemyNear(mover, middle, half + 4f);
                if (!areaCheck && !attackCheck && pathConstraint == null)
                {
                    if (diagnostics) LogWalkPath(mover, command, null, "nearby-risk gate skipped path query", areaCheck, attackCheck, pricedAttacks);
                    return false;
                }
                var walk = RealTimeWalk(start, goal);
                if (diagnostics) LogWalkPath(mover, command, walk, walk == null
                    ? pathConstraint == null ? "no native path answer; existing policy permits move" : "no native path answer; exit cannot be validated"
                    : "native path returned",
                    areaCheck, attackCheck, pricedAttacks);
                if (pathConstraint != null && (failure = PathConstraintFailure(pathConstraint, walk)) != null) return true;
                if (walk == null) return false;   // Other moves retain their existing no-answer policy.
                if (riderAreaCheck && PathEntersArea(unit, mover, walk, command, effectiveRadius, out string area, out Vector3 enterFrom, out Vector3 enterTo, out Kingmaker.EntitySystem.Entities.AreaEffectEntityData blockingArea))
                {
                    failure = $"{WalksIntoAreaFailure} {area}";
                    // ★ coverage7 follow-ups: where the game's own path enters it, for a priced crossing next
                    // (TacticalEngine: "[through X]" advances - unmounted only per Coverage8ReviewCheck).
                    if (!mounted) LastAreaCrossing = new AreaCrossing { Unit = unit, From = enterFrom, To = enterTo, Area = blockingArea };
                    return true;
                }
                if (mountAreaCheck && PathEntersArea(mover, mover, walk, command, effectiveRadius, out string mountArea, out _, out _, out _))
                {
                    failure = $"{WalksIntoAreaFailure} {mountArea} (mount)";
                    return true;
                }
                return attackCheck && WalkProvokesMore(mover, walk, command, pathAttackers, pricedAttacks, out failure,
                    approachRadiusOverride: effectiveRadius);
            }
            catch (Exception ex)
            {
                // ★ v0.5.0 audit (HYG-01): retain the documented fallback for ordinary walks while reporting once per
                // fight at normal level so systematic path-check exceptions are visible in playtest logs.
                if (Tactics.CombatMemory.FirstThisFight("rt-walk-err|" + ex.GetType().Name))
                    Main.Log($"[Dispatch] {unit.CharacterName}: real-time " +
                        (pathConstraint == null ? "path check skipped" : "exit validation unavailable") +
                        $" ({ex.GetType().Name}: {ex.Message})");
                else
                    Main.Verbose($"[Dispatch] {unit.CharacterName}: real-time " +
                        (pathConstraint == null ? "path check skipped: " : "exit validation unavailable: ") + ex.Message);
                if (diagnostics) LogWalkPath(mover, command, null, "path check exception: " + ex.GetType().Name,
                    false, false, pricedAttacks);
                if (pathConstraint != null) { failure = "exit path validation unavailable: " + ex.GetType().Name; return true; }
                return false;
            }
        }

        /// <summary>Test[3]: diagnostics only, using the existing selected-path result; never asks for another path.</summary>
        private static void LogWalkPath(UnitEntityData unit, UnitCommand command, IList<Vector3> walk, string status,
            bool areaCheck, bool attackCheck, int pricedAttacks)
        {
            if (!Main.VerboseOn) return;   // ★ v0.3.25 (log review): debug log only, nothing built otherwise
            try
            {
                float length = 0f;
                if (walk != null) for (int i = 1; i < walk.Count; i++) length += Vector3.Distance(walk[i - 1], walk[i]);
                string travel = walk == null ? "unknown" : $"{length:F1}m, ~{length / Math.Max(0.1f, unit.CurrentSpeedMps):F1}s at current speed";
                // v0.3.22 fixes review: inspect the existing answer only, never request or attach another path.
                var goal = command.ApproachPoint;
                Vector3? end = walk != null && walk.Count > 0 ? walk[walk.Count - 1] : (Vector3?)null;
                string at(Vector3 point) => $"({point.x:F2},{point.y:F2},{point.z:F2})";
                string endpoint = end.HasValue ? at(end.Value) : "unknown";
                string gap = end.HasValue ? $"{Vector3.Distance(end.Value, goal):F2}m" : "unknown";
                // ★ v0.3.25 (log review): debug log only - point-by-point inspection data from the real-time walk investigation
                // (141 such lines, 58 KB, in the v0.3.24-build1 real-time log); the decision's own [Walk] line stays.
                Main.Verbose($"[Walk] {unit.CharacterName}: {command.GetType().Name} path status={status}; queried path={travel}; " +
                    $"from={at(unit.Position)}, requested goal={at(goal)}, inspection endpoint={endpoint}, endpoint-to-goal 3D gap={gap}; " +
                    $"arrival radius={command.ApproachRadius:F2}m; areaCheck={areaCheck}, AoOCheck={attackCheck}, priced AoOs={pricedAttacks}; " +
                    "inspection only; native execution route not recorded; range/LoS not re-queried");
            }
            catch { } // A logging failure must not change whether the action is accepted.
        }

        /// <summary>The walk the pathfinder gives a real-time unit from <paramref name="start"/> to <paramref name="goal"/>
        /// (not the unit's seeker, which may be steering it right now); null without an answer.</summary>
        private static List<Vector3> RealTimeWalk(Vector3 start, Vector3 goal)
        {
            ABPath path = null;
            try
            {
                path = ABPath.Construct(start, goal, null);
                path.nnConstraint.graphMask = 1;   // the walkable navmesh, as the game's own movement queries
                path.Claim(PathClaimKey);
                AstarPath.StartPath(path, pushToFront: true);
                AstarPath.BlockUntilCalculated(path);
                if (path.error || path.CompleteState != PathCompleteState.Complete || path.vectorPath == null || path.vectorPath.Count == 0)
                    return null;
                return GameWalk(path, start);
            }
            finally
            {
                path?.Release(PathClaimKey, false);
            }
        }

        /// <summary>A conscious enemy of <paramref name="unit"/> within <paramref name="radius"/> of <paramref name="point"/>.</summary>
        private static bool EnemyNear(UnitEntityData unit, Vector3 point, float radius)
        {
            foreach (var other in Game.Instance.State.Units)
            {
                if (other == null || other == unit || !other.IsInGame || other.Descriptor?.State == null ||
                    !other.Descriptor.State.IsConscious || !unit.IsEnemy(other)) continue;
                if (Vector3.Distance(other.Position, point) <= radius + other.Corpulence) return true;
            }
            return false;
        }

        /// <summary>
        /// ★ v0.3.20 (test8): the walk along <paramref name="points"/>, up to where the unit arrives, provokes more attacks of
        /// opportunity than <paramref name="pricedAttacks"/> (counted by <paramref name="pathAttackers"/>).
        /// </summary>
        private static bool WalkProvokesMore(UnitEntityData unit, List<Vector3> points, UnitCommand command,
                                             Func<IList<Vector3>, List<UnitEntityData>> pathAttackers, int pricedAttacks,
                                             out string failure, float maxLength = float.MaxValue,
                                             float? approachRadiusOverride = null)
        {
            failure = null;
            try
            {
                if (points == null || points.Count == 0) return false;
                var arrival = approachRadiusOverride.HasValue
                    ? WalkToArrival(unit, points, command, approachRadiusOverride.Value)
                    : WalkToArrival(unit, points, command);
                var found = pathAttackers(Truncate(arrival, maxLength));
                if (found == null || found.Count <= pricedAttacks) return false;
                failure = $"{MoreAttacksOfOpportunityFailure} ({found.Count}, priced for {pricedAttacks}: " +
                          $"{string.Join(", ", found.ConvertAll(e => e.CharacterName))})";
                return true;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Dispatch] {unit.CharacterName}: attack of opportunity check of the path skipped: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// ★ v0.3.18 (test11): the walk a real-time unit takes along a computed path. A path without the seeker's modifiers
        /// is the centres of the navmesh triangles it crosses, from the centre of the unit's own triangle to the centre of
        /// the goal's - a zigzag that cut into the Stinking Cloud beside spots placed at its edge, and refused 22 approaches
        /// the straight line had cleared (Lann idle for two rounds). The game's movement agent starts at the unit's own
        /// position, ends at the closest point to the goal on the last triangle (Seeker.startEndModifier) and pulls the
        /// corners tight with the funnel modifier out of turn-based combat (UnitMovementAgent): the same here.
        /// </summary>
        private static List<Vector3> GameWalk(ABPath path, Vector3 start)
        {
            var points = path.vectorPath;
            if (points.Count == 1) points.Add(points[0]);
            points[0] = start;
            points[points.Count - 1] = path.endPoint;
            var walk = new List<Vector3>();
            List<Funnel.PathPart> parts = null;
            try
            {
                parts = Funnel.SplitIntoParts(path);
                if (parts.Count == 0) return points;
                for (int i = 0; i < parts.Count; i++)
                {
                    var part = parts[i];
                    if (!part.isLink)
                    {
                        var funnel = Funnel.ConstructFunnelPortals(path.path, part);
                        var corners = Funnel.Calculate(funnel, true, false);
                        walk.AddRange(corners);
                        ListPool<Vector3>.Release(ref funnel.left);
                        ListPool<Vector3>.Release(ref funnel.right);
                        ListPool<Vector3>.Release(ref corners);
                    }
                    else
                    {
                        if (i == 0 || parts[i - 1].isLink) walk.Add(part.startPoint);
                        if (i == parts.Count - 1 || parts[i + 1].isLink) walk.Add(part.endPoint);
                    }
                }
                return walk.Count > 0 ? walk : points;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Dispatch] funnel skipped: {ex.Message}");
                return points;
            }
            finally
            {
                if (parts != null) ListPool<Funnel.PathPart>.Release(ref parts);
            }
        }

        private static bool PathEntersArea(UnitEntityData unit, List<Vector3> points, UnitCommand command, out string area) =>
            PathEntersArea(unit, unit, points, command, command.ApproachRadius, out area, out _, out _, out _);

        /// <summary>coverage7 follow-ups: a real-time walk the dispatcher refused because the game's own path enters a
        /// harmful area: the unit and the path segment that enters it. Read and cleared by the real-time driver.</summary>
        public sealed class AreaCrossing
        {
            public UnitEntityData Unit;
            public Vector3 From, To;
            public Kingmaker.EntitySystem.Entities.AreaEffectEntityData Area;
        }

        public static AreaCrossing LastAreaCrossing;

        /// <summary>★ v1.0.3 review5: where the walk last refused as longer than one move would have ended, when the action would
        /// have worked from there; taken and cleared by the caller that reads the refusal.</summary>
        private static Vector3? LastTooFarEnd;

        public static Vector3? TakeTooFarEnd()
        {
            var end = LastTooFarEnd;
            LastTooFarEnd = null;
            return end;
        }

        private static bool PathEntersArea(UnitEntityData subject, UnitEntityData mover, List<Vector3> points,
                                           UnitCommand command, float approachRadius, out string area,
                                           out Vector3 enterFrom, out Vector3 enterTo,
                                           out Kingmaker.EntitySystem.Entities.AreaEffectEntityData blockingArea)
        {
            area = null;
            enterFrom = enterTo = Vector3.zero;
            blockingArea = null;
            try
            {
                if (points == null || points.Count == 0) return false;
                var walk = WalkToArrival(mover, points, command, approachRadius);
                for (int i = 1; i < walk.Count; i++)
                {
                    if (Analysis.AoeDangerAnalyzer.EnteringPlacedDanger(subject, walk[i - 1], walk[i], out string name, out var worstArea) > 0f)
                    {
                        area = name ?? "a harmful area";
                        enterFrom = walk[i - 1];
                        enterTo = walk[i];
                        blockingArea = worstArea;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Dispatch] {subject.CharacterName}: area check of the path skipped: {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// The walk from the unit along <paramref name="points"/>, up to where it arrives: the first spot on a segment within
        /// the command's approach radius of the target (flat), sampled every 0.25 m - an enemy standing in an area at the
        /// path's end is attacked from outside it. ★ v0.3.20 (test8): shared by the area and attack of opportunity checks.
        /// </summary>
        internal static List<Vector3> WalkToArrival(UnitEntityData unit, List<Vector3> points, UnitCommand command) =>
            WalkToArrival(unit, points, command, command.ApproachRadius);

        internal static List<Vector3> WalkToArrival(UnitEntityData unit, List<Vector3> points, UnitCommand command, float approachRadius)
        {
            Vector3 target = command.ApproachPoint;
            float radius = Mathf.Max(0f, approachRadius);
            Vector3 from = unit.Position;
            var walk = new List<Vector3> { from };
            foreach (var to in points)
            {
                Vector3 end = to;
                bool arrives = false;
                float length = Vector3.Distance(from, to);
                int steps = Math.Max(1, Mathf.CeilToInt(length / 0.25f));
                for (int i = 1; i <= steps; i++)
                {
                    Vector3 p = Vector3.Lerp(from, to, i / (float)steps);
                    Vector3 flat = p - target;
                    flat.y = 0f;
                    if (flat.magnitude > radius) continue;
                    end = p;
                    arrives = true;
                    break;
                }
                walk.Add(end);
                if (arrives) break;
                from = end;
            }
            return walk;
        }

        /// <summary>The first <paramref name="maxLength"/> metres of <paramref name="walk"/>.</summary>
        private static List<Vector3> Truncate(List<Vector3> walk, float maxLength)
        {
            float left = maxLength;
            for (int i = 1; i < walk.Count; i++)
            {
                float length = Vector3.Distance(walk[i - 1], walk[i]);
                if (length < left) { left -= length; continue; }
                var cut = walk.GetRange(0, i);
                cut.Add(Vector3.Lerp(walk[i - 1], walk[i], length > 0f ? left / length : 0f));
                return cut;
            }
            return walk;
        }

        private static bool IsInSlots(UnitEntityData unit, UnitCommand command)
        {
            foreach (var cmd in unit.Commands.Raw)
            {
                if (ReferenceEquals(cmd, command))
                    return !cmd.IsFinished;
            }
            return false;
        }

        /// <summary>
        /// Same condition under which UnitCommand.TickApproaching() requires ForcedPath:
        /// turn-based combat, executor in combat, command not a UnitMoveAlongPath, and the unit has to move.
        /// </summary>
        private static bool NeedsPrecomputedPath(UnitEntityData unit, UnitCommand command)
        {
            if (!CombatController.IsInTurnBasedCombat()) return false;
            if (!unit.IsInCombat) return false;
            if (command.ForcedPath != null) return false;
            if (command is UnitMoveAlongPath) return false;
            // Riders do not move themselves (TickApproaching sets IsMoveUnit and returns); the mount's command
            // is generated by SaddledUnitController. Leave mounted units to the game.
            if (unit.RiderPart != null) return false;
            return command.ShouldUnitApproach;
        }

        /// <summary>
        /// Path-finds exactly like AiAction.ScorePath: UnitMovementAgent.FindPath(destination, cb, approachRadius, needLOS)
        /// followed by AstarPath.BlockUntilCalculated, then attaches it as the command's ForcedPath.
        /// </summary>
        private static bool TryAttachPath(UnitEntityData unit, UnitCommand command, out float pathLength, out string failure,
                                          out int trimmed)
        {
            pathLength = 0f;
            failure = null;
            trimmed = 0;

            var agent = unit.View?.AgentASP;
            if (agent == null)
            {
                failure = "unit has no movement agent";
                return false;
            }

            Vector3 destination = command.ApproachPoint;
            float approachRadius = Mathf.Max(0f, command.ApproachRadius);

            // FindPath combines the callback with its own via Delegate.Combine, so null is valid.
            Path path = agent.FindPath(destination, null, approachRadius, command.NeedLoS, command.GetTargetLOSObjectFudgeRadius());
            if (path == null)
            {
                // FindPath returns null while a previous request of this agent is still pending.
                failure = "path request already pending for this unit";
                return false;
            }

            path.Claim(PathClaimKey);
            try
            {
                AstarPath.BlockUntilCalculated(path);

                if (path.error || path.CompleteState != PathCompleteState.Complete || path.vectorPath == null || path.vectorPath.Count == 0)
                {
                    failure = $"no path to ({destination.x:F1},{destination.z:F1}) state={path.CompleteState}";
                    return false;
                }

                path = FixPathIfTooShort(unit, path, destination, approachRadius);
                trimmed = TrimAllyBlockedEnd(path);

                if (path.vectorPath.Count == 0)
                {
                    failure = "path empty after trimming";
                    return false;
                }

                pathLength = GetLength(path.vectorPath);
                command.ForcedPath = path; // ForcedPath setter claims the path for the command
                return true;
            }
            finally
            {
                path.Release(PathClaimKey, false);
            }
        }

        /// <summary>
        /// Port of AiAction.FixPathIfTooShort: when start and end resolve to the same node, the seeker returns a
        /// degenerate path; replace it with a straight two-point path that stops at the approach radius.
        /// </summary>
        private static Path FixPathIfTooShort(UnitEntityData unit, Path path, Vector3 destination, float approachRadius)
        {
            var points = path.vectorPath;
            if (points.Count > 2) return path;

            Vector3 delta = points.Count == 2 ? points[0] - points[1] : Vector3.zero;
            if (delta.x * delta.x + delta.z * delta.z > 0.01f) return path;

            Vector3 start = unit.View.AgentASP.transform.position;
            Vector3 toDest = destination - start;
            float distance = toDest.magnitude;
            if (distance > 0.01f)
            {
                float travel = Mathf.Clamp(distance - approachRadius + 0.01f, 0f, distance);
                destination = start + toDest.normalized * travel;
            }

            path.Release(PathClaimKey, false);
            Path fake = ABPath.FakePath(new List<Vector3> { start, destination }, null);
            fake.Claim(PathClaimKey);
            return fake;
        }

        /// <summary>
        /// Native ScorePath never lets a unit end its move on an ally-occupied node; drop such trailing points.
        /// </summary>
        private static int TrimAllyBlockedEnd(Path path)
        {
            var points = path.vectorPath;
            int trimmed = 0;
            try
            {
                while (points.Count > 1)
                {
                    // ★ v0.3.16: the cell itself. With NNConstraint.Default the lookup skips ally-blocked nodes (Suitable:
                    // constrainAllyBlocked), so the end was never found blocked and this trim never happened.
                    var node = Analysis.BattlefieldGrid.CellAt(points[points.Count - 1]);
                    if (node == null || node.AllyBlocked <= 0) break;
                    points.RemoveAt(points.Count - 1);
                    trimmed++;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Dispatch] TrimAllyBlockedEnd skipped: {ex.Message}");
            }
            return trimmed;
        }

        /// <summary>
        /// For the directly-controllable current unit, UnitMovementAgent clamps movement through
        /// TurnController.TickMovement using CurrentMovementLimit - a UI value that the smart cursor changes while the
        /// mouse hovers enemies (UpdateSmartCursorVariants may select FiveFootStep). Choose the limit the way native
        /// AI does (AiAction.ScorePath: five-foot step when the whole path fits in it) instead of inheriting it from
        /// the cursor. TwoActions + TickMovement(total:false) still spends only the move action while the standard
        /// action is unused, so a following attack/spell is preserved.
        /// </summary>
        private static void ApplyTurnBasedMovementLimit(UnitEntityData unit, float pathLength)
        {
            TurnController turn = Game.Instance?.TurnBasedCombatController?.CurrentTurn;
            if (turn == null || turn.IsMoving || turn.Rider != unit && turn.Mount != unit) return;
            // ★ v1.0.3: a mounted unit's walk is its mount's: the limit is chosen on the mount's step and movement. It was
            // left as the mouse cursor had set it, so a mount could stop after a 5-foot step.
            var walker = turn.Mount ?? unit;

            TurnController.MovementLimit limit =
                (turn.HasFiveFootStep(walker) && pathLength <= turn.GetRemainingFiveFootStepRange(walker))
                    ? TurnController.MovementLimit.FiveFootStep
                    : TurnController.MovementLimit.TwoActions;

            if (turn.CurrentMovementLimit != limit)
            {
                Main.Verbose($"[Dispatch] {unit.CharacterName}: movement limit {turn.CurrentMovementLimit} -> {limit} (path {pathLength:F1}m)");
                turn.SetMovementLimit(limit);
            }
        }

        private static float GetLength(List<Vector3> points)
        {
            float total = 0f;
            for (int i = 1; i < points.Count; i++)
                total += Vector3.Distance(points[i - 1], points[i]);
            return total;
        }
    }
}
