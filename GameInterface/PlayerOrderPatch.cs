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
using Kingmaker.Controllers.Clicks.Handlers;
using Kingmaker.UI.UnitSettings;
using Kingmaker.UnitLogic.Commands.Base;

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
}
