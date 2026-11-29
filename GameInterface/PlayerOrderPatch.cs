// ★ v0.5.0 audit (SAFE-01 follow-up from Claude's ee31585 review): record commands issued by player action-bar clicks
// and targeted ability/item clicks, which Owlcat runs without setting UnitCommand.CreatedByPlayer = true.
//
// Evidence (decompiled Assembly-CSharp.dll):
//   - ClickWithSelectedAbilityHandler.CreateCommand returns UnitMoveTo/UnitAttack/UnitUseAbility without setting
//     CreatedByPlayer, then immediately passes it to ability.Caster.Unit.Commands.Run(unitCommand).
//   - MechanicActionBarSlot{Spell,Ability,Item}.OnClick run UnitUseAbility on self-targeted abilities/items directly via
//     Unit.Commands.Run(...) without setting CreatedByPlayer.
//
// Each [HarmonyPatch] class is isolated by Main.Load's per-class patching (MOD-01), never mutates native UnitCommand
// fields, and degrades gracefully back to CreatedByPlayer if a third-party mod conflicts with an action-bar slot.
using System;
using HarmonyLib;
using Kingmaker.Controllers.Clicks;
using Kingmaker.Controllers.Clicks.Handlers;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UI.UnitSettings;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using TurnBased.Controllers;

namespace CompanionAI_Pathfinder.GameInterface
{
    [HarmonyPatch(typeof(ClickWithSelectedAbilityHandler), "CreateCommand")]
    public static class PlayerClickWithAbilityPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UnitCommand __result)
        {
            if (Main.Enabled && __result != null)
                CommandTrace.NotePlayerClickCommand(__result);
        }
    }

    [HarmonyPatch(typeof(MechanicActionBarSlotSpell), nameof(MechanicActionBarSlotSpell.OnClick))]
    public static class PlayerCastSpellSlotPatch
    {
        [HarmonyPrefix]
        public static void Prefix() => CommandTrace.EnterPlayerClickScope();

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            CommandTrace.ExitPlayerClickScope();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(MechanicActionBarSlotAbility), nameof(MechanicActionBarSlotAbility.OnClick))]
    public static class PlayerCastAbilitySlotPatch
    {
        [HarmonyPrefix]
        public static void Prefix() => CommandTrace.EnterPlayerClickScope();

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            CommandTrace.ExitPlayerClickScope();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(MechanicActionBarSlotItem), nameof(MechanicActionBarSlotItem.OnClick))]
    public static class PlayerCastItemSlotPatch
    {
        [HarmonyPrefix]
        public static void Prefix() => CommandTrace.EnterPlayerClickScope();

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            CommandTrace.ExitPlayerClickScope();
            return __exception;
        }
    }

    /// <summary>
    /// ★ v0.5.0 review3 (author request): turn-based, a player order for a character AI Control drives is not run. The
    /// click handlers create the command (ground, unit, object clicks set CreatedByPlayer before Run; a selected ability's
    /// target click is marked by PlayerClickWithAbilityPatch; a self-targeted action-bar click runs inside the OnClick
    /// scope) and hand it to UnitCommands.Run: this prefix drops it there, so the AI's own command keeps running and the
    /// turn is not handed to the player. The game's simulated clicks (TB cursor previews) and every command AI Control or
    /// the game issues pass untouched. Real time keeps the SAFE-01 rule (AI stands aside for the player's order).
    /// </summary>
    [HarmonyPatch(typeof(UnitCommands), nameof(UnitCommands.Run), new Type[] { typeof(UnitCommand) })]
    public static class TurnBasedPlayerOrderPatch
    {
        private static string s_LastIgnored;

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(UnitCommand cmd, UnitEntityData ___m_Owner)
        {
            try
            {
                if (!Main.Enabled || cmd == null || ___m_Owner == null) return true;
                // Cheap gates first: this prefix sees every command every unit runs.
                bool turnBased = CombatController.IsInTurnBasedCombat();
                if (!turnBased || PointerController.SimulatingClick) return true;
                bool playerOrder = CommandDispatcher.IsPlayerCommand(cmd) || CommandTrace.InPlayerClickScope;
                if (!playerOrder) return true;
                bool aiDrives = CustomBrainPatch.DrivesInTurnBased(___m_Owner);
                if (!Tactics.PlayerOrderRules.IgnoreInTurnBased(turnBased, false, playerOrder, aiDrives)) return true;

                string key = $"{___m_Owner.UniqueId}|{Tactics.CombatMemory.Fight}|{Tactics.CombatMemory.Round}|{cmd.GetType().Name}";
                if (key != s_LastIgnored)
                {
                    s_LastIgnored = key;
                    Main.Log($"[TBController] {___m_Owner.CharacterName}: player order ignored ({cmd.GetType().Name}) - " +
                             "AI Control decides this character's turns (switch its AI off to command it)");
                }
                return false;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[TBController] player-order check skipped: {ex.Message}");
                return true;
            }
        }
    }
}

