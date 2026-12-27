// ★ v1.0.3 review2 (author request): a character's "AI Control" setting as one on/off switch, for the game's own AI button
// (GameInterface/AiButtonPatch.cs). The same row the settings panel shows. No game types: checked offline (ProfileAudit).
using System.Collections.Generic;

namespace CompanionAI_Pathfinder.Settings
{
    public static class AiSwitch
    {
        /// <summary>AI Control plays this character: its row, and the switch for its kind. Read only: no row is created.</summary>
        public static bool IsOn(ModSettings settings, string id, bool mainCharacter) =>
            settings != null && (settings.PeekSettings(id)?.EnableCustomAI ?? true) &&
            (mainCharacter ? settings.ControlMainCharacter : settings.ControlCompanions);

        /// <summary>
        /// The button is lit while something plays the character: AI Control, or in real time the game's own AI (which never
        /// plays a controllable character in turn-based mode).
        /// </summary>
        public static bool Lit(bool aiControl, bool gameAi, bool turnBased) => aiControl || gameAi && !turnBased;

        /// <summary>
        /// Switches the character. On also switches on the setting for its kind when that is off (main character, companions).
        /// The other companions keep what they had: with the companions' setting off nobody else was played, so their rows are
        /// switched off when it goes on.
        /// </summary>
        /// <param name="companions">Ids and names of the companions and pets in the party (the main character left out).</param>
        /// <param name="mainId">The main character's id: its row is not a companion's.</param>
        public static void Set(ModSettings settings, string id, string name, bool mainCharacter, bool on,
                               IEnumerable<KeyValuePair<string, string>> companions, string mainId)
        {
            if (settings == null || string.IsNullOrEmpty(id)) return;
            if (on && mainCharacter) settings.ControlMainCharacter = true;
            else if (on && !settings.ControlCompanions)
            {
                if (companions != null)
                    foreach (var other in companions) settings.GetOrCreateSettings(other.Key, other.Value);
                if (settings.CharacterSettings != null)
                    foreach (var row in settings.CharacterSettings)
                        if (row.Value != null && row.Key != id && row.Key != mainId) row.Value.EnableCustomAI = false;
                settings.ControlCompanions = true;
            }
            settings.GetOrCreateSettings(id, name).EnableCustomAI = on;
        }
    }
}
