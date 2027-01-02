// ★ v1.0.3 (user feedback: mounted characters are much weaker): what riding changes for a rider's options.
//
// By the game's rules (TurnController, SaddledUnitController, UnitAttack):
//   - A walk is the mount's. In turn-based combat it spends the mount's move actions and 5-foot step; the rider keeps its own.
//     Read from the rider, the budget offered walks a mount had no movement for (v1.0.2 session 2: four advances in two rounds
//     that moved nowhere), and never one a rider could still make.
//   - So a rider makes a full attack after its mount's walk, of up to both of its moves: the smart cursor offers exactly that to
//     riders only (MovementLimit.TwoActions, AttackMode.FullAttack, RiderOnly). v1.0.2 session 2 shows it: Seelah's horse walked
//     6.7 m around a dog and she then struck twice. The engine priced every such approach as one attack.
//   - The mount attacks along with its rider's melee attack (a bow only with the enemy in the mount's own reach), and with no
//     other action of the rider's. Left out, a rider's attack was undervalued against anything else it could do.
using System;
using Kingmaker.EntitySystem.Entities;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The creature <paramref name="unit"/> rides, or null.</summary>
        private static UnitEntityData MountOf(UnitEntityData unit)
        {
            try
            {
                var mount = unit?.RiderPart?.SaddledUnit;
                return mount?.Descriptor?.State != null ? mount : null;
            }
            catch { return null; }
        }

        /// <summary>The rider's permissions with its mount's walking: whether it can walk, and that a walk takes none of the
        /// rider's own actions (a staggered rider still attacks after its mount moved).</summary>
        private static ActionPermissions MountedPermissions(ActionPermissions rider, UnitEntityData mount) => rider == null ? null :
            new ActionPermissions
            {
                CanWalk = mount.Descriptor.State.CanMove,
                MovementOnly = rider.MovementOnly,
                OneActionOnly = false,
                PanicsAtSight = rider.PanicsAtSight,
                Notes = rider.Notes
            };

        /// <summary>What the mount's own attack adds to its rider's weapon attack on <paramref name="enemy"/> after a walk of
        /// <paramref name="walk"/> metres; 0 when it makes none.</summary>
        private static float MountAttackWorth(TacticalContext ctx, UnitEntityData enemy, bool riderRanged, float walk, out string tag)
        {
            tag = null;
            var mount = ctx.Mount;
            if (mount == null || !GameInterface.CommandDispatcher.MountCanAttack(mount)) return 0f;
            try
            {
                bool walks = walk > 0.05f;
                if (riderRanged && (walks || mount.DistanceTo(enemy) > GameInterface.CommandDispatcher.MountReach(mount, enemy))) return 0f;
                if (walks && !CombatMemory.IsRealTime && walk > ctx.MoveRange) return 0f;   // both moves: no attack of its own left
                var est = CombatMath.EstimateWeaponAttack(mount, enemy, full: !walks && (CombatMemory.IsRealTime || mount.HasFullRoundAction()));
                float worth = DamageValue(enemy, est) * AttackWeight(ctx, enemy, false);
                if (!(worth > 0f)) return 0f;
                tag = $" [{mount.CharacterName} attacks too +{worth:F1}]";
                return worth;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Mounted] {ctx.Unit.CharacterName}: {mount.CharacterName}'s attack not priced: {ex.Message}");
                return 0f;
            }
        }
    }
}
