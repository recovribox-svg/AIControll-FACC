// ★ v1.0.3 (user feedback: mounted characters are much weaker): a rider's turn-based walk, made by its mount.
//
// Evidence (Assembly-CSharp, SaddledUnitController.TickDelegateRiderToMount): a rider never walks itself
// (UnitCommand.TickApproaching returns for a rider). The game builds a command for the mount from the rider's, but in
// turn-based combat only while PathVisualizer holds a path to the MOUSE CURSOR: with the cursor over the interface the rider's
// command is interrupted at once, before a mount command exists. The mod left the whole walk to that code, so nothing about
// it was checked either: v1.0.2 session 2 ordered four advances in two rounds from a horse that had already moved and bitten.
//
// Here the mount's command is made with the rider's, by the same rules, with a path of the mount's own. The controller finds
// the rider's MountCommand among the mount's commands and leaves both alone. The path is checked like any other walk
// (TryPrepare), on the mount's movement.
using System;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;
using TurnBased.Controllers;
using UnityEngine;

namespace CompanionAI_Pathfinder.GameInterface
{
    public static partial class CommandDispatcher
    {
        /// <summary>A turn-based command of a rider whose mount has to walk for it.</summary>
        private static bool NeedsMountWalk(UnitEntityData unit, UnitCommand command) =>
            CombatController.IsInTurnBasedCombat() && unit.IsInCombat && unit.RiderPart != null && command.MountCommand == null &&
            !(command is UnitMoveAlongPath) && command.ShouldUnitApproach;

        /// <summary>
        /// The walk the mount makes for <paramref name="command"/>: to its point, stopping where the game's own mount command
        /// would (MountedWalkRules.EffectiveApproachRadius: a mount that attacks too walks into its own reach). Null with the
        /// reason when the mount cannot walk.
        /// </summary>
        private static UnitCommand CreateMountWalk(UnitEntityData rider, UnitCommand command, out UnitEntityData mount, out string failure)
        {
            failure = null;
            mount = rider.RiderPart?.SaddledUnit;
            var state = mount?.Descriptor?.State;
            if (state == null || !mount.IsDirectlyControllable || !state.CanMove)
            {
                failure = "target out of reach and its mount cannot walk";
                return null;
            }
            float radius = command.ApproachRadius;
            if (command is UnitAttack attack && !attack.HasRangedAttack && attack.TargetUnit != null)
                radius = Tactics.MountedWalkRules.EffectiveApproachRadius(radius, MountReach(mount, attack.TargetUnit),
                                                                          isMeleeAttack: true, mountCanAttack: MountCanAttack(mount));
            var walk = new UnitMoveTo(command.ApproachPoint, radius) { NeedLoS = command.NeedLoS };
            walk.Init(mount);
            return walk;
        }

        /// <summary>SaddledUnitController: the mount attacks along with its rider's weapon attack.</summary>
        internal static bool MountCanAttack(UnitEntityData mount)
        {
            var state = mount?.Descriptor?.State;
            if (state == null || state.HasCondition(UnitCondition.CanNotAttack)) return false;
            return CombatController.IsInTurnBasedCombat()
                ? state.CanActInTurnBased && !mount.IsStandardActionRestricted() && mount.HasStandardAction()
                : state.CanAct;
        }

        /// <summary>The distance the mount attacks <paramref name="target"/> from (SaddledUnitController).</summary>
        internal static float MountReach(UnitEntityData mount, UnitEntityData target) =>
            (mount.GetFirstWeapon()?.AttackRange.Meters ?? GameConsts.MinWeaponRange.Meters) + mount.Corpulence + target.Corpulence;

        /// <summary>
        /// Attaches the prepared walk to the rider's command, as the mount's own attack where the game would make it one (a
        /// weapon attack within the mount's reach, one move away at most: a longer walk spends its attack).
        /// </summary>
        private static void KeepMountWalk(UnitEntityData rider, UnitCommand command, UnitEntityData mount, UnitCommand walk,
                                          float pathLength, TurnController turn)
        {
            var mountCommand = walk;
            if (command is UnitAttack attack && attack.TargetUnit != null && MountCanAttack(mount) && turn != null &&
                pathLength <= turn.GetRemainingMovementTime(mount, false, true) * mount.CurrentSpeedMps + 0.05f &&
                walk.ApproachRadius <= MountReach(mount, attack.TargetUnit) + 0.01f)
            {
                var bite = new UnitAttack(attack.TargetUnit, walk.ApproachRadius);
                bite.Init(mount);
                if (mount.HasFullRoundAction() || !bite.IsFullRoundAction())
                {
                    bite.ForcedPath = walk.ForcedPath;   // the setter claims it for the attack before the walk lets it go
                    walk.ForcedPath = null;
                    bite.NeedLoS = command.NeedLoS;
                    mountCommand = bite;
                }
            }
            mountCommand.AddRiderCommand(command);
            command.AddMountCommand(mountCommand);
        }

        /// <summary>Runs the mount's prepared command right after its rider's was accepted.</summary>
        private static void RunMountWalk(UnitEntityData rider, UnitCommand command)
        {
            var mountCommand = command.MountCommand;
            if (mountCommand?.ForcedPath == null || mountCommand.IsFinished || command.IsFinished) return;
            var mount = rider.RiderPart?.SaddledUnit;
            if (mount == null || mountCommand.Executor != mount || !IsInSlots(rider, command)) return;
            // As the controller does: what the mount was doing gives way to its rider's order.
            foreach (var running in mount.Commands.Raw)
                if (running != null && running != mountCommand && !running.IsFinished && !(running is UnitAttackOfOpportunity))
                    running.Interrupt();
            mount.Commands.Run(mountCommand);
            Main.Log($"[Cmd] {mount.CharacterName}: {mountCommand.GetType().Name} for rider {rider.CharacterName} " +
                     $"forcedPath={GetLength(mountCommand.ForcedPath?.vectorPath ?? new System.Collections.Generic.List<Vector3>()):F1}m");
        }
    }
}
