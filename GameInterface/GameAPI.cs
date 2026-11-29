using Kingmaker.EntitySystem.Entities;

namespace CompanionAI_Pathfinder.GameInterface
{
    /// <summary>
    /// ★ v0.2.113 / v0.5.0 audit (LEG-01): command-queue queries shared by TurnBasedController and RealTimeController.
    /// Unused legacy wrappers removed with the retired real-time engine.
    /// </summary>
    public static class GameAPI
    {
        /// <summary>True when the unit has neither a running/active command nor a queued follow-up command.</summary>
        public static bool IsCommandQueueEmpty(UnitEntityData unit)
        {
            if (unit?.Commands == null) return true;
            try { return !HasPendingCommands(unit); }
            catch { return true; }
        }

        /// <summary>
        /// ★ v0.3.19 (test5): a command in a slot, or one the game queued behind a command it put first. Gather Power and
        /// the Kinetic Blade's activation are put before a blast or an attack this way (UnitCommands.TryUseCustomHandler:
        /// ExecuteBefore runs, the order waits in UnitCommands.Queue). Deciding again then would issue a new order, and
        /// UnitCommands.Run clears the queue: the blast or attack was lost.
        /// </summary>
        public static bool HasPendingCommands(UnitEntityData unit)
        {
            if (unit?.Commands == null) return false;
            try { return !unit.Commands.Empty || unit.Commands.Queue.Count > 0; }
            catch { return !unit.Commands.Empty; }
        }

        /// <summary>True when the unit has no pending commands and can act.</summary>
        public static bool IsReadyForNextAction(UnitEntityData unit)
        {
            if (unit == null) return false;
            try
            {
                // ★ v0.3.19 (release): no log - it runs every frame while a command plays out.
                return !HasPendingCommands(unit) && unit.Descriptor.State.CanAct;
            }
            catch { return false; }
        }

        /// <summary>True when any command on the unit is currently running.</summary>
        public static bool HasRunningCommand(UnitEntityData unit)
        {
            if (unit?.Commands == null) return false;
            try { return unit.Commands.IsRunning(); }
            catch { return false; }
        }
    }
}
