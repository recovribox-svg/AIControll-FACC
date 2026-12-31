using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using UnityEngine;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.GameInterface;

namespace CompanionAI_Pathfinder.UI
{
    /// <summary>
    /// 메인 UI (Unity Mod Manager)
    /// </summary>
    public static class MainUI
    {
        private static string _selectedCharacterId = "";
        private static CharacterSettings _editingSettings = null;
        private static Vector2 _scrollPosition = Vector2.zero;

        // ★ v0.5.0 audit (UI-01, UI-02): static enum arrays, short-TTL party cache (refreshed on Layout only so IMGUI
        // Layout/Repaint row counts always match), and debounced slider writes flushed on MouseUp/KeyUp/OnSaveGUI.
        private static readonly Language[] AllLanguages = (Language[])Enum.GetValues(typeof(Language));
        private static readonly AIRole[] DisplayRoles =
        {
            AIRole.Balanced, AIRole.DPS, AIRole.Tank, AIRole.Support, AIRole.Controller
        };
        private static readonly RangePreference[] AllRanges = (RangePreference[])Enum.GetValues(typeof(RangePreference));
        private static readonly SpellResourcePolicy[] AllSpellPolicies = (SpellResourcePolicy[])Enum.GetValues(typeof(SpellResourcePolicy));
        private static List<CharacterInfo> _cachedParty;
        private static float _partyCacheTime = -10f;
        private const float PARTY_CACHE_TTL = 0.25f;
        private static bool _sliderDirty;

        internal static void FlushPendingSave(bool saveAlways = false)
        {
            if (saveAlways || _sliderDirty)
            {
                _sliderDirty = false;
                ModSettings.Save();
            }
        }

        private static GUIStyle _headerStyle;
        private static GUIStyle _boldLabelStyle;
        private static GUIStyle _boxStyle;
        private static GUIStyle _descriptionStyle;

        private const float CHECKBOX_SIZE = 40f;
        private const float BUTTON_HEIGHT = 40f;
        private const float RANGE_BUTTON_WIDTH = 100f;
        private const float ROLE_BUTTON_WIDTH = 88f;
        private const float CHAR_NAME_WIDTH = 260f;  // v0.2.20: 펫 표시를 위해 확장
        private const float RANGE_LABEL_WIDTH = 80f;
        private const float ROLE_LABEL_WIDTH = 80f;
        private const float LANG_BUTTON_WIDTH = 120f;

        private static string L(string key) => Localization.Get(key);

        /// <summary>★ v0.8.0: on a first install the panel opens in the game's language (enGB, ruRU, deDE, frFR, zhCN, jaJP from the fan translation,
        /// esES, ptBR, itIT). The game has set its locale by the time the panel is drawn.</summary>
        private static void ApplyGameLanguageOnFirstRun()
        {
            var settings = ModSettings.Instance;
            if (!settings.LanguageFromGamePending) return;
            settings.LanguageFromGamePending = false;
            try
            {
                string locale = Kingmaker.Localization.LocalizationManager.CurrentLocale.ToString();
                settings.UILanguage = Localization.FromGameLocale(locale);
                Main.Log($"Settings: panel language {settings.UILanguage} from the game's language {locale}");
                ModSettings.Save();
            }
            catch (Exception ex)
            {
                Main.Log($"Settings: could not read the game's language ({ex.Message}); English kept");
            }
        }

        public static void OnGUI()
        {
            if (ModSettings.Instance == null) return;

            ApplyGameLanguageOnFirstRun();
            Localization.CurrentLanguage = ModSettings.Instance.UILanguage;
            InitStyles();

            try
            {
                _scrollPosition = GUILayout.BeginScrollView(_scrollPosition, UiScale.H(600));
                GUILayout.BeginVertical("box");

                DrawHeader();
                DrawDivider();
                DrawStatusSection();
                DrawDivider();
                DrawGlobalSettings();
                DrawDivider();
                DrawUnitControlSettings();
                DrawDivider();
                DrawCombatModeSettings();
                DrawDivider();
                DrawConsumableSettings();
                DrawDivider();
                AbilityBlocklistUI.DrawShared(_boxStyle, _boldLabelStyle, _descriptionStyle);   // ★ user-ability-blacklist
                DrawDivider();
                DrawCharacterSelection();

                GUILayout.EndVertical();
                GUILayout.EndScrollView();

                if (_sliderDirty && GUIUtility.hotControl == 0 && Event.current != null &&
                    (Event.current.type == EventType.Used || Event.current.type == EventType.Repaint ||
                     Event.current.type == EventType.MouseUp || Event.current.type == EventType.KeyUp))
                {
                    FlushPendingSave();
                }
            }
            catch (Exception ex)
            {
                GUILayout.Label($"<color=#FF0000>{string.Format(L("UIError"), ex.Message)}</color>");
            }
        }

        private static float _stylesScale = -1f;

        private static void InitStyles()
        {
            // ★ v0.3.70 features review (issue #114): the styles follow UMM's UI scale, and are made again when it changes.
            float scale = UiScale.Factor;
            if (_headerStyle != null && Mathf.Approximately(scale, _stylesScale)) return;
            _stylesScale = scale;
            int pad = Mathf.RoundToInt(UiScale.Px(10));
            _headerStyle = new GUIStyle(GUI.skin.label) { fontSize = UiScale.Font(18), fontStyle = FontStyle.Bold, richText = true };
            _boldLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = UiScale.Font(14), fontStyle = FontStyle.Bold, richText = true };
            _descriptionStyle = new GUIStyle(GUI.skin.label) { fontSize = UiScale.Font(12), richText = true, wordWrap = true };
            _boxStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(pad, pad, pad, pad) };
        }

        private static void DrawDivider() => UiScale.Space(10);

        private static void DrawHeader()
        {
            GUILayout.Label($"<color=#00FFFF><b>{L("Title")}</b></color>", _headerStyle);
            GUILayout.Label($"<color=#D8D8D8>{L("Subtitle")}</color>", _descriptionStyle);
        }

        /// <summary>
        /// 상태 정보 표시
        /// </summary>
        private static void DrawStatusSection()
        {
            GUILayout.BeginVertical(_boxStyle);
            GUILayout.Label($"<b>{L("Status")}</b>", _boldLabelStyle);
            UiScale.Space(5);

            // 모드 활성화 상태
            string enabledColor = Main.Enabled ? "#00FF00" : "#FF0000";
            string enabledText = Main.Enabled ? L("Enabled") : L("Disabled");
            GUILayout.Label($"{L("Status")}: <color={enabledColor}><b>{enabledText}</b></color>");

            // 패치 상태
            string patchColor = Main.TickBrainPatched ? "#00FF00" : "#FF0000";
            GUILayout.Label($"{L("TickBrainPatch")}: <color={patchColor}><b>{Main.PatchStatus}</b></color>");

            // 전투 모드
            string combatModeText = GetCurrentCombatModeString();
            GUILayout.Label($"{L("CombatMode")}: <color=#FFFF00><b>{combatModeText}</b></color>");

            // 통계
            GUILayout.Label($"{L("AITickCount")}: <color=#00BFFF>{Main.TickCount}</color>");
            GUILayout.Label($"{L("ProcessedUnits")}: <color=#00BFFF>{Main.ProcessedUnits}</color>");

            // ★ v0.2.38: Pre-Buff 버튼
            UiScale.Space(10);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"<color=#FFD700><b>⚔ {L("PreBuffParty")}</b></color>", UiScale.W(200), UiScale.H(35)))
            {
                PreBuffController.TriggerPartyBuff();
            }
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("PreBuffPartyDesc")}</size></color>", _descriptionStyle);
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private static string GetCurrentCombatModeString()
        {
            try
            {
                var state = Abstraction.PathfinderCombatStateAdapter.Instance;
                return state.CurrentMode switch
                {
                    Abstraction.CombatMode.TurnBased => L("CombatMode_TurnBased"),
                    Abstraction.CombatMode.RealTime => L("CombatMode_RealTime"),
                    _ => L("CombatMode_None")
                };
            }
            catch
            {
                return "Unknown";
            }
        }

        private static void DrawGlobalSettings()
        {
            GUILayout.BeginVertical(_boxStyle);
            GUILayout.Label($"<b>{L("GlobalSettings")}</b>", _boldLabelStyle);
            UiScale.Space(5);

            // Language
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>{L("Language")}:</b>", _boldLabelStyle, UiScale.W(80));

            // ★ v0.8.0: nine languages, five buttons a row, each named in its own script.
            int col = 0;
            foreach (Language lang in AllLanguages)
            {
                if (col == 5)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    UiScale.Space(80);
                    col = 0;
                }
                col++;
                bool isSelected = ModSettings.Instance.UILanguage == lang;
                string langName = Localization.NativeName(lang);
                string buttonText = isSelected ? $"<color=#00FF00><b>{langName}</b></color>" : $"<color=#D8D8D8>{langName}</color>";

                if (GUILayout.Button(buttonText, GUI.skin.button, UiScale.W(LANG_BUTTON_WIDTH), UiScale.H(30)))
                {
                    ModSettings.Instance.UILanguage = lang;
                    Localization.CurrentLanguage = lang;
                    ModSettings.Save();
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            UiScale.Space(5);

            // Debug Logging
            // ★ v0.5.0 audit (UI-01): persist EnableDebugLogging toggle immediately like every other checkbox.
            bool prevDebug = ModSettings.Instance.EnableDebugLogging;
            ModSettings.Instance.EnableDebugLogging = DrawCheckbox(prevDebug, L("EnableDebugLogging"));
            if (prevDebug != ModSettings.Instance.EnableDebugLogging)
                ModSettings.Save();

            GUILayout.EndVertical();
        }

        /// <summary>
        /// 유닛 제어 설정 (주인공/동료 제어 여부)
        /// </summary>
        private static void DrawUnitControlSettings()
        {
            GUILayout.BeginVertical(_boxStyle);
            GUILayout.Label($"<b>{L("UnitControlSettings")}</b>", _boldLabelStyle);
            UiScale.Space(5);

            // 주인공 제어
            bool prevControlMain = ModSettings.Instance.ControlMainCharacter;
            ModSettings.Instance.ControlMainCharacter = DrawCheckbox(ModSettings.Instance.ControlMainCharacter, L("ControlMainCharacter"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("ControlMainCharacterDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            // 동료 제어
            bool prevControlCompanions = ModSettings.Instance.ControlCompanions;
            ModSettings.Instance.ControlCompanions = DrawCheckbox(ModSettings.Instance.ControlCompanions, L("ControlCompanions"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("ControlCompanionsDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            // ★ summon control: one global switch, off by default; no per-summon rows.
            bool prevControlSummons = ModSettings.Instance.ControlSummons;
            ModSettings.Instance.ControlSummons = DrawCheckbox(ModSettings.Instance.ControlSummons, L("ControlSummons"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("ControlSummonsDesc")}</size></color>", _descriptionStyle);

            // 변경시 저장
            if (prevControlMain != ModSettings.Instance.ControlMainCharacter ||
                prevControlSummons != ModSettings.Instance.ControlSummons ||
                prevControlCompanions != ModSettings.Instance.ControlCompanions)
            {
                ModSettings.Save();
            }

            GUILayout.EndVertical();
        }

        /// <summary>
        /// 전투 모드 설정
        /// </summary>
        private static void DrawCombatModeSettings()
        {
            GUILayout.BeginVertical(_boxStyle);
            GUILayout.Label($"<b>{L("CombatModeSettings")}</b>", _boldLabelStyle);
            UiScale.Space(5);

            bool prevBossBypass = ModSettings.Instance.ProgressiveBossBypass;
            bool prevTurnBased = ModSettings.Instance.EnableInTurnBased;
            bool prevRealTime = ModSettings.Instance.EnableInRealTime;
            float prevInterval = ModSettings.Instance.RealTimeDecisionInterval;

            // 턴제 모드
            ModSettings.Instance.EnableInTurnBased = DrawCheckbox(ModSettings.Instance.EnableInTurnBased, L("EnableInTurnBased"));
            UiScale.Space(3);

            // 실시간 모드
            ModSettings.Instance.EnableInRealTime = DrawCheckbox(ModSettings.Instance.EnableInRealTime, L("EnableInRealTime"));
            UiScale.Space(3);

            // 실시간 결정 간격
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{L("RealTimeDecisionInterval")}:", UiScale.W(200));
            ModSettings.Instance.RealTimeDecisionInterval = GUILayout.HorizontalSlider(
                ModSettings.Instance.RealTimeDecisionInterval, 0.2f, 2.0f, UiScale.W(150));
            GUILayout.Label($"<color=#00FF00>{ModSettings.Instance.RealTimeDecisionInterval:F1}s</color>", UiScale.W(50));
            GUILayout.EndHorizontal();
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("RealTimeDecisionIntervalDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(3);

            // ★ v0.3.7: Progressive boss bypass (global)
            ModSettings.Instance.ProgressiveBossBypass = DrawCheckbox(ModSettings.Instance.ProgressiveBossBypass, L("ProgressiveBossBypass"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("ProgressiveBossBypassDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(3);

            // ★ v0.3.19: one switch for activatable abilities; the player-click rule only matters while it is on.
            bool prevToggles = ModSettings.Instance.AiManagesToggles;
            ModSettings.Instance.AiManagesToggles = DrawCheckbox(ModSettings.Instance.AiManagesToggles, L("AiManagesToggles"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("AiManagesTogglesDesc")}</size></color>", _descriptionStyle);
            bool prevRespect = ModSettings.Instance.RespectPlayerToggles;
            bool prevKeepUnlimited = ModSettings.Instance.KeepUnlimitedToggles;
            if (ModSettings.Instance.AiManagesToggles)
            {
                GUILayout.BeginHorizontal();
                UiScale.Space(25);
                GUILayout.BeginVertical();
                ModSettings.Instance.RespectPlayerToggles = DrawCheckbox(ModSettings.Instance.RespectPlayerToggles, L("RespectPlayerToggles"));
                GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("RespectPlayerTogglesDesc")}</size></color>", _descriptionStyle);
                // ★ v1.0.6 review2 (player request)
                ModSettings.Instance.KeepUnlimitedToggles = DrawCheckbox(ModSettings.Instance.KeepUnlimitedToggles, L("KeepUnlimitedToggles"));
                GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("KeepUnlimitedTogglesDesc")}</size></color>", _descriptionStyle);
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
            }
            UiScale.Space(3);

            // ★ v0.3.19
            bool prevSelfBuffs = ModSettings.Instance.AiRecastsSelfBuffs;
            ModSettings.Instance.AiRecastsSelfBuffs = DrawCheckbox(ModSettings.Instance.AiRecastsSelfBuffs, L("AiRecastsSelfBuffs"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("AiRecastsSelfBuffsDesc")}</size></color>", _descriptionStyle);
            if (GameInterface.ModInterop.BuffItToTheLimitActive &&
                (ModSettings.Instance.AiManagesToggles || ModSettings.Instance.AiRecastsSelfBuffs))
                GUILayout.Label($"<color=#FFD700>{UiScale.Size(12)}{L("BuffItDetected")}</size></color>", _descriptionStyle);
            UiScale.Space(3);

            // ★ v0.8.0: opt-in post-combat dismissal of lingering party-owned hazards
            bool prevAutoDismiss = ModSettings.Instance.AutoDismissPartyHazardsAfterCombat;
            ModSettings.Instance.AutoDismissPartyHazardsAfterCombat = DrawCheckbox(
                ModSettings.Instance.AutoDismissPartyHazardsAfterCombat, L("AutoDismissPartyHazardsAfterCombat"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("AutoDismissPartyHazardsAfterCombatDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(3);

            // ★ v0.8.0 review2 (author request): mid-combat dismissal has its own switch, off by default
            bool prevCombatDismiss = ModSettings.Instance.DismissPartyHazardsInCombat;
            ModSettings.Instance.DismissPartyHazardsInCombat = DrawCheckbox(
                ModSettings.Instance.DismissPartyHazardsInCombat, L("DismissPartyHazardsInCombat"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("DismissPartyHazardsInCombatDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(3);

            // ★ v0.3.20 (audit INT-001)
            bool prevTrapSteer = ModSettings.Instance.SteerPlayerWalksAroundTraps;
            ModSettings.Instance.SteerPlayerWalksAroundTraps = DrawCheckbox(ModSettings.Instance.SteerPlayerWalksAroundTraps, L("SteerPlayerWalksAroundTraps"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("SteerPlayerWalksAroundTrapsDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(3);

            // ★ v0.3.21
            bool prevWrathFirst = ModSettings.Instance.WrathTacticsFirst;
            ModSettings.Instance.WrathTacticsFirst = DrawCheckbox(ModSettings.Instance.WrathTacticsFirst, L("WrathTacticsFirst"));
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("WrathTacticsFirstDesc")}</size></color>", _descriptionStyle);
            if (GameInterface.ModInterop.WrathTacticsActive)
                GUILayout.Label($"<color=#FFD700>{UiScale.Size(12)}{L("WrathTacticsDetected")}</size></color>", _descriptionStyle);

            // 변경시 저장 (sliders debounce until MouseUp/KeyUp/OnSaveGUI)
            if (Math.Abs(prevInterval - ModSettings.Instance.RealTimeDecisionInterval) > 0.01f)
                _sliderDirty = true;

            if (prevBossBypass != ModSettings.Instance.ProgressiveBossBypass ||
                prevToggles != ModSettings.Instance.AiManagesToggles ||
                prevRespect != ModSettings.Instance.RespectPlayerToggles ||
                prevKeepUnlimited != ModSettings.Instance.KeepUnlimitedToggles ||
                prevSelfBuffs != ModSettings.Instance.AiRecastsSelfBuffs ||
                prevAutoDismiss != ModSettings.Instance.AutoDismissPartyHazardsAfterCombat ||
                prevCombatDismiss != ModSettings.Instance.DismissPartyHazardsInCombat ||
                prevTrapSteer != ModSettings.Instance.SteerPlayerWalksAroundTraps ||
                prevWrathFirst != ModSettings.Instance.WrathTacticsFirst ||
                prevTurnBased != ModSettings.Instance.EnableInTurnBased ||
                prevRealTime != ModSettings.Instance.EnableInRealTime)
            {
                _sliderDirty = false;
                ModSettings.Save();
            }

            GUILayout.EndVertical();
        }

        /// <summary>
        /// ★ v0.3.0: 소모품 사용 설정
        /// </summary>
        private static void DrawConsumableSettings()
        {
            var settings = ModSettings.Instance;
            GUILayout.BeginVertical(_boxStyle);
            GUILayout.Label($"<b>{L("ConsumableSettings")}</b>", _boldLabelStyle);
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("ConsumableSettingsDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            bool changed = false;
            bool v;
            v = DrawCheckbox(settings.UseConsumables, L("UseConsumables")); changed |= v != settings.UseConsumables; settings.UseConsumables = v;
            if (settings.UseConsumables)
            {
                GUILayout.BeginHorizontal(); UiScale.Space(20);
                v = DrawCheckbox(settings.UsePotions, L("UsePotions")); changed |= v != settings.UsePotions; settings.UsePotions = v;
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); UiScale.Space(20);
                v = DrawCheckbox(settings.UseScrollsAndWands, L("UseScrollsAndWands")); changed |= v != settings.UseScrollsAndWands; settings.UseScrollsAndWands = v;
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); UiScale.Space(20);
                v = DrawCheckbox(settings.UseThrownItems, L("UseThrownItems")); changed |= v != settings.UseThrownItems; settings.UseThrownItems = v;
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label($"{L("PotionHealThreshold")}:", UiScale.W(260));
                int threshold = Mathf.RoundToInt(GUILayout.HorizontalSlider(settings.PotionHealThresholdPercent, 10f, 90f, UiScale.W(150)));
                GUILayout.Label($"<color=#00FF00>{threshold}%</color>", UiScale.W(50));
                GUILayout.EndHorizontal();
                if (threshold != settings.PotionHealThresholdPercent)
                {
                    settings.PotionHealThresholdPercent = threshold;
                    _sliderDirty = true;
                }
            }
            // ★ v0.8.0 review: outside the consumables switch, as it also covers resurrection spells.
            v = DrawCheckbox(settings.UseResurrectionItems, L("UseResurrectionItems")); changed |= v != settings.UseResurrectionItems; settings.UseResurrectionItems = v;
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("UseResurrectionItemsDesc")}</size></color>", _descriptionStyle);
            // ★ v0.3.13
            v = DrawCheckbox(settings.PetsUseItems, L("PetsUseItems")); changed |= v != settings.PetsUseItems; settings.PetsUseItems = v;
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("PetsUseItemsDesc")}</size></color>", _descriptionStyle);

            if (changed) { _sliderDirty = false; ModSettings.Save(); }
            GUILayout.EndVertical();
        }

        private static bool DrawCheckbox(bool value, string label)
        {
            GUILayout.BeginHorizontal();
            string checkIcon = value ? $"{UiScale.Size(18)}<b><color=green>☑</color></b></size>" : $"{UiScale.Size(18)}<b>☐</b></size>";

            if (GUILayout.Button(checkIcon, GUI.skin.box, UiScale.W(CHECKBOX_SIZE), UiScale.H(CHECKBOX_SIZE)))
                value = !value;

            UiScale.Space(5);
            if (GUILayout.Button($"{UiScale.Size(13)}{label}</size>", GUI.skin.label, UiScale.H(CHECKBOX_SIZE)))
                value = !value;

            GUILayout.EndHorizontal();
            return value;
        }

        private static void DrawCharacterSelection()
        {
            GUILayout.BeginVertical(_boxStyle);
            GUILayout.Label($"<b>{L("PartyMembers")}</b>", _boldLabelStyle);
            UiScale.Space(5);

            var characters = GetPartyMembers();
            if (characters.Count == 0)
            {
                GUILayout.Label($"<color=#D8D8D8><i>{L("NoCharacters")}</i></color>", _descriptionStyle);
                GUILayout.EndVertical();
                return;
            }

            // Header
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>{L("AI")}</b>", UiScale.W(50));
            GUILayout.Label($"<b>{L("Character")}</b>", UiScale.W(CHAR_NAME_WIDTH));
            GUILayout.Label($"<b>{L("Role")}</b>", UiScale.W(ROLE_LABEL_WIDTH));
            GUILayout.Label($"<b>{L("Range")}</b>", UiScale.W(RANGE_LABEL_WIDTH));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            UiScale.Space(5);

            // ★ v0.3.70 features review (issue #115): the role and range each character's build suggests, for the whole party.
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L("SuggestPartyFromBuild"), GUI.skin.button, UiScale.W(300), UiScale.H(30)))
            {
                foreach (var character in characters)
                {
                    if (character.Unit == null) continue;
                    var s = ModSettings.Instance.GetOrCreateSettings(character.Id, character.Name);
                    string why = SuggestedSettings.Apply(character.Unit, s);
                    Main.Log($"[Settings] {character.Name}: role {s.Role}, range {s.RangePreference} suggested from its build ({why})");
                }
                ModSettings.Save();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("SuggestFromBuildDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            foreach (var character in characters)
                DrawCharacterRow(character);

            GUILayout.EndVertical();
        }

        private static void DrawCharacterRow(CharacterInfo character)
        {
            var settings = ModSettings.Instance.GetOrCreateSettings(character.Id, character.Name);
            if (settings.SuggestionPending && character.Unit != null) SuggestedSettings.EnsureApplied(character.Unit, settings);

            GUILayout.BeginHorizontal("box");

            // AI Toggle
            string checkIcon = settings.EnableCustomAI ? $"{UiScale.Size(16)}<b><color=green>☑</color></b></size>" : $"{UiScale.Size(16)}<b>☐</b></size>";
            if (GUILayout.Button(checkIcon, GUI.skin.box, UiScale.W(CHECKBOX_SIZE), UiScale.H(CHECKBOX_SIZE)))
            {
                settings.EnableCustomAI = !settings.EnableCustomAI;
                ModSettings.Save();
            }

            // Character name (주인공/펫 표시)
            bool isSelected = _selectedCharacterId == character.Id;
            string marker = character.IsMainCharacter ? " <color=#FFD700>★</color>" :
                           character.IsPet ? $" <color=#90EE90>(Pet: {character.OwnerName})</color>" : "";
            string buttonText = isSelected ? $"<b>▼ {character.Name}{marker}</b>" : $"▶ {character.Name}{marker}";
            if (GUILayout.Button(buttonText, GUI.skin.button, UiScale.W(CHAR_NAME_WIDTH), UiScale.H(CHECKBOX_SIZE)))
            {
                if (isSelected) { _selectedCharacterId = ""; _editingSettings = null; }
                else { _selectedCharacterId = character.Id; _editingSettings = settings; }
            }

            // v0.2.3: Role
            string roleColor = GetRoleColor(settings.Role);
            GUILayout.Label($"<color={roleColor}><b>{Localization.GetRoleName(settings.Role)}</b></color>", UiScale.W(ROLE_LABEL_WIDTH), UiScale.H(CHECKBOX_SIZE));

            // Range
            string rangeColor = GetRangeColor(settings.RangePreference);
            GUILayout.Label($"<color={rangeColor}><b>{Localization.GetRangeName(settings.RangePreference)}</b></color>", UiScale.W(RANGE_LABEL_WIDTH), UiScale.H(CHECKBOX_SIZE));

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (isSelected && _editingSettings != null)
            {
                GUILayout.BeginVertical("box");
                // ★ v0.3.70 features review (issue #115): this character's role and range from its build.
                if (character.Unit != null && GUILayout.Button(L("SuggestFromBuild"), GUI.skin.button, UiScale.W(220), UiScale.H(30)))
                {
                    string why = SuggestedSettings.Apply(character.Unit, _editingSettings);
                    Main.Log($"[Settings] {character.Name}: role {_editingSettings.Role}, range {_editingSettings.RangePreference} suggested from its build ({why})");
                    ModSettings.Save();
                }
                DrawCharacterAISettings(character.Unit);
                // ★ user-ability-blacklist: the character's "Abilities AI must not use" (collapsed until opened).
                AbilityBlocklistUI.DrawForCharacter(character.Unit, character.Id, character.Name, _boldLabelStyle, _descriptionStyle);
                GUILayout.EndVertical();
            }
        }

        private static string GetRangeColor(RangePreference range) => range switch
        {
            RangePreference.Mixed => "#98FB98",   // Light Green
            RangePreference.Melee => "#FF6347",   // Red
            RangePreference.Ranged => "#32CD32",  // Green
            _ => "#FFFFFF"
        };

        // v0.2.3: AI Role color
        private static string GetRoleColor(AIRole role) => role switch
        {
            AIRole.DPS => "#FF4500",         // Orange Red
            AIRole.Tank => "#4169E1",        // Royal Blue
            AIRole.Support => "#32CD32",     // Lime Green
            AIRole.Balanced => "#E6C229",    // Gold
            AIRole.Controller => "#BA55D3",  // Orchid
            _ => "#FFFFFF"
        };

        private static void DrawCharacterAISettings(UnitEntityData unit)
        {
            if (_editingSettings == null) return;

            UiScale.Space(5);
            DrawRoleSelection();
            UiScale.Space(5);
            DrawRangePreferenceSelection();
            UiScale.Space(5);
            DrawSpellPolicySelection(unit);
            UiScale.Space(5);
            DrawCharacterSafetyAndHealSettings(unit);
            UiScale.Space(5);
        }

        /// <summary>
        /// ★ v0.5.0 audit (UI-02, Author Decision #4): expose per-character HealAtHPPercent and AvoidFriendlyFire
        /// labeled by their exact gameplay effect.
        /// </summary>
        private static void DrawCharacterSafetyAndHealSettings(UnitEntityData unit)
        {
            // Per-character heal threshold (spells/abilities/scrolls/wands: value + 20%p, min 35%)
            int currentHeal = SettingsSanitizer.ClampHealAtHpPercent(_editingSettings.HealAtHPPercent);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>{L("HealAtHPPercent")}:</b>", _boldLabelStyle, UiScale.W(240));
            int nextHeal = Mathf.RoundToInt(GUILayout.HorizontalSlider(
                currentHeal, SettingsSanitizer.MinHealAtHpPercent, SettingsSanitizer.MaxHealAtHpPercent, UiScale.W(150)));
            GUILayout.Label($"<color=#00FF00>{string.Format(L("HealAtHPPercentValue"), nextHeal, SettingsSanitizer.EffectiveHealSpellThresholdPercent(nextHeal))}</color>", _descriptionStyle);
            GUILayout.EndHorizontal();
            if (nextHeal != _editingSettings.HealAtHPPercent)
            {
                _editingSettings.HealAtHPPercent = nextHeal;
                _sliderDirty = true;
            }
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("HealAtHPPercentDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            // ★ v1.0.3 review2 (author request): no hit points for anybody else
            bool prevNoHeal = _editingSettings.NoAllyHealing;
            bool nextNoHeal = DrawCheckbox(prevNoHeal, L("NoAllyHealing"));
            if (nextNoHeal != prevNoHeal)
            {
                _editingSettings.NoAllyHealing = nextNoHeal;
                _sliderDirty = false;
                ModSettings.Save();
            }
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("NoAllyHealingDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            // ★ v1.0.6 review2 (player request): no buffs for anybody else
            bool prevNoBuff = _editingSettings.NoAllyBuffing;
            bool nextNoBuff = DrawCheckbox(prevNoBuff, L("NoAllyBuffing"));
            if (nextNoBuff != prevNoBuff)
            {
                _editingSettings.NoAllyBuffing = nextNoBuff;
                _sliderDirty = false;
                ModSettings.Save();
            }
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("NoAllyBuffingDesc")}</size></color>", _descriptionStyle);
            UiScale.Space(5);

            // ★ v1.0.3 review4: shown only for a character that can ride (or has it on), so the panel grows for nobody else.
            if (_editingSettings.MountUpOutsideFights || Tactics.TacticalEngine.MountToggle(unit) != null)
            {
                bool prevMount = _editingSettings.MountUpOutsideFights;
                bool nextMount = DrawCheckbox(prevMount, L("MountUpOutsideFights"));
                if (nextMount != prevMount)
                {
                    _editingSettings.MountUpOutsideFights = nextMount;
                    _sliderDirty = false;
                    ModSettings.Save();
                }
                GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("MountUpOutsideFightsDesc")}</size></color>", _descriptionStyle);
                UiScale.Space(5);
            }

            // Per-character AvoidFriendlyFire
            bool prevAvoid = _editingSettings.AvoidFriendlyFire;
            bool nextAvoid = DrawCheckbox(prevAvoid, L("AvoidFriendlyFire"));
            if (nextAvoid != prevAvoid)
            {
                _editingSettings.AvoidFriendlyFire = nextAvoid;
                _sliderDirty = false;
                ModSettings.Save();
            }
            GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("AvoidFriendlyFireDesc")}</size></color>", _descriptionStyle);
        }

        /// <summary>★ v0.3.7: per-character spell-resource policy (Standard / Progressive).</summary>
        private static void DrawSpellPolicySelection(UnitEntityData unit)
        {
            GUILayout.Label($"<b>{L("SpellPolicy")}</b>", _boldLabelStyle);
            GUILayout.Label($"<color=#D8D8D8><i>{L("SpellPolicyDescHeader")}</i></color>", _descriptionStyle);
            UiScale.Space(5);

            GUILayout.BeginHorizontal();
            foreach (SpellResourcePolicy policy in AllSpellPolicies)
            {
                bool isSelected = _editingSettings.SpellPolicy == policy;
                string name = Localization.GetSpellPolicyName(policy);
                string btnText = isSelected ? $"<color=#87CEEB><b>{name}</b></color>" : $"<color=#D8D8D8>{name}</color>";
                if (GUILayout.Toggle(isSelected, btnText, GUI.skin.button, UiScale.W(RANGE_BUTTON_WIDTH), UiScale.H(BUTTON_HEIGHT)) && !isSelected)
                {
                    _editingSettings.SpellPolicy = policy;
                    ModSettings.Save();
                }
            }
            GUILayout.EndHorizontal();
            UiScale.Space(5);
            GUILayout.Label($"<color=#D8D8D8><i>{Localization.GetSpellPolicyDescription(_editingSettings.SpellPolicy)}</i></color>", _descriptionStyle);
            if (_editingSettings.MagicFusionOnly || Tactics.MagicFusionPolicy.HasMagicFusionCapability(unit))
            {
                UiScale.Space(5);
                bool nextFusionOnly = DrawCheckbox(_editingSettings.MagicFusionOnly, L("MagicFusionOnly"));
                if (nextFusionOnly != _editingSettings.MagicFusionOnly)
                {
                    _editingSettings.MagicFusionOnly = nextFusionOnly;
                    ModSettings.Save();
                }
                GUILayout.Label($"<color=#888888>{UiScale.Size(11)}{L("MagicFusionOnlyDesc")}</size></color>", _descriptionStyle);
            }
        }

        // v0.2.3: Role selection UI
        private static void DrawRoleSelection()
        {
            GUILayout.Label($"<b>{L("RolePreference")}</b>", _boldLabelStyle);
            GUILayout.Label($"<color=#D8D8D8><i>{L("RolePreferenceDesc")}</i></color>", _descriptionStyle);
            UiScale.Space(5);

            GUILayout.BeginHorizontal();
            foreach (AIRole role in DisplayRoles)
            {
                string roleColor = GetRoleColor(role);
                bool isSelected = _editingSettings.Role == role;
                string roleName = Localization.GetRoleName(role);
                string btnText = isSelected ? $"<color={roleColor}><b>{roleName}</b></color>" : $"<color=#D8D8D8>{roleName}</color>";

                if (GUILayout.Toggle(isSelected, btnText, GUI.skin.button, UiScale.W(ROLE_BUTTON_WIDTH), UiScale.H(BUTTON_HEIGHT)) && !isSelected)
                {
                    _editingSettings.Role = role;
                    ModSettings.Save();
                }
            }
            GUILayout.EndHorizontal();
            UiScale.Space(5);
            GUILayout.Label($"<color=#D8D8D8><i>{Localization.GetRoleDescription(_editingSettings.Role)}</i></color>", _descriptionStyle);
        }

        private static void DrawRangePreferenceSelection()
        {
            GUILayout.Label($"<b>{L("RangePreference")}</b>", _boldLabelStyle);
            GUILayout.Label($"<color=#D8D8D8><i>{L("RangePreferenceDesc")}</i></color>", _descriptionStyle);
            UiScale.Space(5);

            GUILayout.BeginHorizontal();
            foreach (RangePreference range in AllRanges)
            {
                string rangeColor = GetRangeColor(range);
                bool isSelected = _editingSettings.RangePreference == range;
                string rangeName = Localization.GetRangeName(range);
                string btnText = isSelected ? $"<color={rangeColor}><b>{rangeName}</b></color>" : $"<color=#D8D8D8>{rangeName}</color>";

                if (GUILayout.Toggle(isSelected, btnText, GUI.skin.button, UiScale.W(RANGE_BUTTON_WIDTH), UiScale.H(BUTTON_HEIGHT)) && !isSelected)
                {
                    _editingSettings.RangePreference = range;
                    ModSettings.Save();
                }
            }
            GUILayout.EndHorizontal();
            UiScale.Space(5);
            GUILayout.Label($"<color=#D8D8D8><i>{Localization.GetRangeDescription(_editingSettings.RangePreference)}</i></color>", _descriptionStyle);
            if (_editingSettings.RangePreference == RangePreference.Ranged)
            {
                // ★ v0.5.0 audit (UI-02): use scaled DrawCheckbox instead of raw unscaled GUILayout.Toggle.
                bool pureMage = DrawCheckbox(_editingSettings.PureMage, L("PureMage"));
                if (pureMage != _editingSettings.PureMage)
                {
                    _editingSettings.PureMage = pureMage;
                    ModSettings.Save();
                }
                GUILayout.Label($"<color=#D8D8D8><i>{L("PureMageDesc")}</i></color>", _descriptionStyle);
            }
        }

        private static List<CharacterInfo> GetPartyMembers()
        {
            // ★ v0.5.0 audit (UI-02): reuse party list for 0.25 s and only refresh on Layout so Layout/Repaint passes match.
            float now = Time.realtimeSinceStartup;
            bool isLayout = Event.current == null || Event.current.type == EventType.Layout;
            if (_cachedParty != null && (!isLayout || now - _partyCacheTime < PARTY_CACHE_TTL))
                return _cachedParty;

            try
            {
                if (Game.Instance?.Player == null)
                {
                    _cachedParty = new List<CharacterInfo>();
                    _partyCacheTime = now;
                    return _cachedParty;
                }

                var partyMembers = Game.Instance.Player.PartyCharacters;
                if (partyMembers == null || partyMembers.Count == 0)
                {
                    _cachedParty = new List<CharacterInfo>();
                    _partyCacheTime = now;
                    return _cachedParty;
                }

                var result = new List<CharacterInfo>();
                var addedIds = new HashSet<string>();

                // 1. 파티 멤버 추가
                foreach (var unitRef in partyMembers)
                {
                    var unit = unitRef.Value;
                    if (unit == null) continue;
                    // ★ summon control: a summoned creature another mod lists as a party character gets no row here
                    // (a row would be saved under its id); pets are listed below, as before.
                    if (GameInterface.SummonControl.IsOrdinarySummon(unit)) continue;

                    string unitId = unit.UniqueId ?? "unknown";
                    if (addedIds.Contains(unitId)) continue;
                    addedIds.Add(unitId);

                    result.Add(new CharacterInfo
                    {
                        Id = unitId,
                        Name = unit.Descriptor?.CharacterName ?? "Unnamed",
                        Unit = unit,
                        IsMainCharacter = unit.IsMainCharacter,
                        IsPet = false
                    });

                    // 2. v0.2.20: 각 파티 멤버의 펫/동물 동료 추가
                    try
                    {
                        var pets = unit.Pets;
                        if (pets != null && pets.Count > 0)
                        {
                            foreach (var petRef in pets)
                            {
                                var pet = petRef.Entity;
                                if (pet == null) continue;

                                string petId = pet.UniqueId ?? "pet_unknown";
                                if (addedIds.Contains(petId)) continue;

                                addedIds.Add(petId);
                                result.Add(new CharacterInfo
                                {
                                    Id = petId,
                                    Name = pet.Descriptor?.CharacterName ?? "Pet",
                                    Unit = pet,
                                    IsMainCharacter = false,
                                    IsPet = true,
                                    OwnerName = unit.Descriptor?.CharacterName ?? "Unknown"
                                });
                            }
                        }
                    }
                    catch { /* 펫 조회 실패 무시 */ }
                }

                _cachedParty = result;
                _partyCacheTime = now;
                return _cachedParty;
            }
            catch
            {
                _cachedParty = new List<CharacterInfo>();
                _partyCacheTime = now;
                return _cachedParty;
            }
        }

        private class CharacterInfo
        {
            public string Id { get; set; } = "";
            public string Name { get; set; } = "Unknown";
            public UnitEntityData Unit { get; set; }
            public bool IsMainCharacter { get; set; } = false;
            public bool IsPet { get; set; } = false;  // v0.2.20: 펫/동물 동료
            public string OwnerName { get; set; } = "";  // v0.2.20: 펫 주인 이름
        }
    }
}
