using System;
using CompanionAI_Pathfinder.Tactics;
using HarmonyLib;
using Kingmaker.Controllers.Units;
using Kingmaker.UnitLogic.ActivatableAbilities;

namespace CompanionAI_Pathfinder.GameInterface
{
    /// <summary>
    /// ★ v1.0.6 review2 (player request): the game stops a toggle that "ends with the fight" at its first new round out of
    /// combat, because it remembers a fight (m_WasInCombat). For one that stays on (TacticalEngine.KeepsAfterFight) the memory
    /// is hidden for that round only and put back at once: the round runs as any other, everything else that ends a toggle
    /// (switched off, a restriction, unconsciousness, rest) still ends it, and without the setting the game ends it too.
    /// </summary>
    [HarmonyPatch(typeof(ActivatableAbility), nameof(ActivatableAbility.OnNewRound))]
    public static class UnlimitedToggleRoundPatch
    {
        private static readonly AccessTools.FieldRef<ActivatableAbility, bool> WasInCombat =
            AccessTools.FieldRefAccess<ActivatableAbility, bool>("m_WasInCombat");

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        public static void Prefix(ActivatableAbility __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance?.Blueprint == null || !__instance.Blueprint.DeactivateIfCombatEnded || !WasInCombat(__instance) ||
                    !TacticalEngine.KeepsAfterFight(__instance)) return;
                WasInCombat(__instance) = false;
                __state = true;
                if (CombatMemory.FirstThisFight($"keep-toggle|{__instance.UniqueId}"))
                    Main.Log($"[Toggle] {__instance.Owner?.CharacterName}: {__instance.Name} costs nothing - left on after the fight");
            }
            catch (Exception ex) { Main.Verbose($"[Toggle] keep on: {ex.Message}"); }
        }

        [HarmonyPostfix]
        public static void Postfix(ActivatableAbility __instance, bool __state)
        {
            if (__state) WasInCombat(__instance) = true;
        }
    }

    /// <summary>The same for a toggle the game stops at once out of combat (DeactivateImmediately).</summary>
    [HarmonyPatch(typeof(UnitActivatableAbilitiesController), "StopOutOfCombat")]
    public static class UnlimitedToggleStopPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(ActivatableAbility ability)
        {
            try
            {
                return ability?.Blueprint == null || !ability.IsStarted || !ability.Blueprint.DeactivateIfCombatEnded ||
                       !ability.Blueprint.DeactivateImmediately || !TacticalEngine.KeepsAfterFight(ability);
            }
            catch { return true; }
        }
    }
}
