// ★ v1.0.3 review2 (author request): the game's own AI button switches AI Control for the selected characters, and shows it.
//
// Evidence (decompiled Assembly-CSharp.dll):
//   - ControlCharactersVM.OnAiClick (action bar, both modes) flips UnitEntityData.IsAIEnabled of every selected unit: all on
//     -> off, else on. IsInAiState reads it back each frame: on when every selected unit has it on.
//   - The controller interface: PartyCharacterVM.SwitchAi / SetAi for one character, PartyVM.SetMassAi for the party (any on
//     -> off), PartyCharacterVM.UpdateStates for the mark.
//   - IsAIEnabled is only asked by the game's own brain (BlueprintAiAction), which AI Control replaces: the button did
//     nothing for a character AI Control plays. The game keeps it apart for real time (default on) and turn-based mode.
//
// The button now sets the character's "AI Control" row (Settings/AiSwitch.cs) and the game's value with it, so "off" hands the
// character to the player and not to the game's own AI. A command under way finishes. The game's button is left alone in army
// battles, for summoned creatures (their own setting) and in a combat mode AI Control is switched off for.
// Each class is patched on its own (Main.Load): a missing or changed method leaves the game's behaviour.
using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Settings;
using HarmonyLib;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UI.MVVM._VM.ActionBar;
using Kingmaker.UI.MVVM._VM.Party;

namespace CompanionAI_Pathfinder.GameInterface
{
    internal static class AiButton
    {
        private static bool GameTurnBased => Kingmaker.Settings.SettingsRoot.Game.TurnBased.EnableTurnBasedMode;

        /// <summary>The button is AI Control's now: the mod is on, for the combat mode in use, and it is no army battle.</summary>
        internal static bool Active
        {
            get
            {
                var settings = ModSettings.Instance;
                return Main.Enabled && settings != null && !Kingmaker.Armies.TacticalCombat.TacticalCombatHelper.IsActive &&
                       (GameTurnBased ? settings.EnableInTurnBased : settings.EnableInRealTime);
            }
        }

        internal static bool IsLit(UnitEntityData unit)
        {
            if (SummonControl.IsOrdinarySummon(unit)) return unit.IsAIEnabled;
            return AiSwitch.Lit(AiSwitch.IsOn(ModSettings.Instance, unit.UniqueId, unit.IsMainCharacter), unit.IsAIEnabled, GameTurnBased);
        }

        private static readonly AccessTools.FieldRef<UnitEntityData, bool> RealTimeAi = GameAiField("m_AiEnabled");
        private static readonly AccessTools.FieldRef<UnitEntityData, bool> TurnBasedAi = GameAiField("m_AiEnabledInTurnBased");

        private static AccessTools.FieldRef<UnitEntityData, bool> GameAiField(string name)
        {
            try { return AccessTools.FieldRefAccess<UnitEntityData, bool>(name); }
            catch { return null; }
        }

        /// <summary>
        /// ★ v1.0.6 (audit 10): the game keeps its own switch once for each combat mode (IsAIEnabled writes the one in use), AI
        /// Control's row holds for both. Switched off in turn-based mode, the character was the game's own AI's in real time.
        /// </summary>
        internal static void SetGameAi(UnitEntityData unit, bool on)
        {
            unit.IsAIEnabled = on;
            if (RealTimeAi != null) RealTimeAi(unit) = on;
            if (TurnBasedAi != null) TurnBasedAi(unit) = on;
        }

        internal static void Set(IEnumerable<UnitEntityData> units, bool on)
        {
            var settings = ModSettings.Instance;
            var player = Game.Instance.Player;
            string mainId = player.MainCharacter.Value?.UniqueId;
            var switched = new List<string>();
            foreach (var unit in units.Where(u => u != null && !u.IsDisposed).ToList())
            {
                SetGameAi(unit, on);
                if (SummonControl.IsOrdinarySummon(unit)) continue;   // decided by the summon setting and its summoner's row
                bool main = unit.IsMainCharacter;
                string name = unit.Descriptor?.CharacterName;
                bool companionsOff = on && !main && !settings.ControlCompanions, mainOff = on && main && !settings.ControlMainCharacter;
                AiSwitch.Set(settings, unit.UniqueId, name, main, on,
                    companionsOff ? player.PartyAndPets.Where(u => u != null && !u.IsMainCharacter)
                        .Select(u => new KeyValuePair<string, string>(u.UniqueId, u.Descriptor?.CharacterName)) : null, mainId);
                switched.Add(name + (mainOff ? " (main character control switched on)" : companionsOff ? " (companion control switched on)" : ""));
            }
            if (switched.Count == 0) return;
            ModSettings.Save();
            Main.Log($"[AIButton] AI Control {(on ? "on" : "off")}: {string.Join(", ", switched)}");
        }

        /// <summary>Runs AI Control's part; false when the game's own method should run (not active, or something failed).</summary>
        internal static bool Handled(string where, Action act)
        {
            try
            {
                if (!Active) return false;
                act();
                return true;
            }
            catch (Exception ex)
            {
                Tactics.AbilityDiscovery.ReportOnce($"aibutton|{where}", $"[AIButton] {where}: {ex.Message} - the game's own button is used");
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(ControlCharactersVM), nameof(ControlCharactersVM.OnAiClick))]
    public static class AiButtonClickPatch
    {
        [HarmonyPrefix]
        public static bool Prefix() => !AiButton.Handled("click", () =>
        {
            var selected = Game.Instance.SelectionCharacter.SelectedUnits;
            AiButton.Set(selected, !selected.All(AiButton.IsLit));
        });
    }

    [HarmonyPatch(typeof(ControlCharactersVM), "IsInAiState")]
    public static class AiButtonStatePatch
    {
        // Every frame: no closure, no list.
        [HarmonyPrefix]
        public static bool Prefix(ref bool __result)
        {
            try
            {
                if (!AiButton.Active) return true;
                bool lit = true;
                foreach (var unit in Game.Instance.SelectionCharacter.SelectedUnits)
                    if (!unit.IsDisposed && !AiButton.IsLit(unit)) { lit = false; break; }
                __result = lit;
                return false;
            }
            catch { return true; }
        }
    }

    [HarmonyPatch(typeof(PartyCharacterVM), nameof(PartyCharacterVM.SwitchAi))]
    public static class AiButtonConsoleSwitchPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PartyCharacterVM __instance) => !AiButton.Handled("controller switch", () =>
        {
            var unit = __instance.UnitEntityData;
            AiButton.Set(new[] { unit }, !AiButton.IsLit(unit));
            __instance.IsAiEnabled.Value = AiButton.IsLit(unit);
        });
    }

    [HarmonyPatch(typeof(PartyVM), nameof(PartyVM.SetMassAi))]
    public static class AiButtonConsolePartyPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PartyVM __instance) => !AiButton.Handled("controller party switch", () =>
        {
            var party = __instance.FullCharactersVM.Where(c => c?.UnitEntityData != null).ToList();
            AiButton.Set(party.Select(c => c.UnitEntityData), !party.Any(c => AiButton.IsLit(c.UnitEntityData)));
            foreach (var character in party) character.IsAiEnabled.Value = AiButton.IsLit(character.UnitEntityData);
        });
    }

    [HarmonyPatch(typeof(PartyCharacterVM), nameof(PartyCharacterVM.UpdateStates))]
    public static class AiButtonConsoleStatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(PartyCharacterVM __instance)
        {
            try
            {
                if (__instance.UnitEntityData != null && AiButton.Active)
                    __instance.IsAiEnabled.Value = AiButton.IsLit(__instance.UnitEntityData);
            }
            catch { /* the game's own mark stays */ }
        }
    }
}
