using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using UnityModManagerNet;

namespace CompanionAI_Pathfinder.GameInterface
{
    // ★ v1.0.8 review2: what the player told Buff It 2 The Limit (1.23.0 read) to do with a character's toggles. Two of its rules
    // undid each other with AI Control's:
    //   - "Turn off after combat": it switched the toggle off as the fight ended, and AI Control, which puts every toggle back as it
    //     was before the fight, switched it on again (Piranha Strike after every fight in a player's log).
    //   - "Turn off after N rounds": the toggle went off when its rounds were used, and the next decision could start it again.
    // Nothing else of its plan binds the AI: a toggle it only starts with the fight is the AI's to choose in it. Read by reflection,
    // like Wrath Tactics; a member that is missing or throws ends the reading for the session, logged once.
    public static partial class ModInterop
    {
        [Flags]
        internal enum BuffItRule { None = 0, EndsAfterFight = 1, CountsRounds = 2 }

        /// <summary>Its plan changes only in its window; reading it walks every buff it knows.</summary>
        private const float BuffItPlanSeconds = 8f;

        private static bool _buffItBroken, _buffItBound;
        private static float _buffItReadAt = -100f;
        private static FieldInfo _buffItInstance, _buffItController, _buffItState, _buffItList, _buffItIsToggle, _buffItRounds, _buffItAfterCombat,
                                 _buffItAtStart, _buffItSource, _buffItCasters, _buffItWho, _buffItWhoSource, _buffItBanned;
        private static PropertyInfo _buffItRequested;
        private static readonly Dictionary<(string Unit, BlueprintScriptableObject Toggle), BuffItRule> BuffItRules =
            new Dictionary<(string, BlueprintScriptableObject), BuffItRule>();

        /// <summary>Buff It 2 The Limit switches this toggle of the unit off when a fight ends: nothing here puts it back on.</summary>
        internal static bool BuffItEndsAfterFight(UnitEntityData unit, ActivatableAbility toggle) =>
            (BuffItRuleOf(unit, toggle) & BuffItRule.EndsAfterFight) != 0;

        /// <summary>Buff It 2 The Limit runs this toggle of the unit for a number of rounds: the player gave it to that mod.</summary>
        internal static bool BuffItCountsRounds(UnitEntityData unit, ActivatableAbility toggle) =>
            (BuffItRuleOf(unit, toggle) & BuffItRule.CountsRounds) != 0;

        private static BuffItRule BuffItRuleOf(UnitEntityData unit, ActivatableAbility toggle)
        {
            if (_buffItBroken || unit == null || toggle?.Blueprint == null || !BuffItToTheLimitActive) return BuffItRule.None;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - _buffItReadAt >= BuffItPlanSeconds)
            {
                _buffItReadAt = now;
                ReadBuffItPlan();
            }
            return BuffItRules.Count > 0 && BuffItRules.TryGetValue((unit.UniqueId, toggle.Blueprint), out var rule) ? rule : BuffItRule.None;
        }

        private static void ReadBuffItPlan()
        {
            BuffItRules.Clear();
            try
            {
                if (!_buffItBound)
                {
                    var entry = UnityModManager.FindMod(BuffItToTheLimitId);
                    if (entry?.Assembly == null) return;   // not loaded yet: looked up again later
                    string missing = BindBuffIt(entry.Assembly);
                    if (missing != null) { BuffItFailed($"{entry.Info?.Version}: {missing} not found"); return; }
                }
                var root = _buffItInstance.GetValue(null);
                var controller = root == null ? null : _buffItController.GetValue(root);
                if (controller == null || controller is UnityEngine.Object o && o == null) return;
                var state = _buffItState.GetValue(controller);
                if (state == null || !(_buffItList.GetValue(state) is IEnumerable buffs)) return;
                foreach (var buff in buffs)
                {
                    if (buff == null || !(bool)_buffItIsToggle.GetValue(buff)) continue;
                    var rule = BuffItRuleFor((bool)_buffItAfterCombat.GetValue(buff), (int)_buffItRounds.GetValue(buff),
                                             (bool)_buffItAtStart.GetValue(buff), (int)_buffItRequested.GetValue(buff));
                    if (rule == BuffItRule.None || !(_buffItCasters.GetValue(buff) is IEnumerable casters)) continue;
                    foreach (var caster in casters)
                    {
                        if (caster == null || (bool)_buffItBanned.GetValue(caster) || !(_buffItWho.GetValue(caster) is UnitEntityData who)) continue;
                        var source = (_buffItWhoSource.GetValue(caster) ?? _buffItSource.GetValue(buff)) as ActivatableAbility;
                        if (source?.Blueprint == null) continue;
                        var key = (who.UniqueId, (BlueprintScriptableObject)source.Blueprint);
                        BuffItRules.TryGetValue(key, out var known);
                        BuffItRules[key] = known | rule;
                    }
                }
            }
            catch (Exception ex) { BuffItFailed($"its plan could not be read: {ex.Message}"); }
        }

        /// <summary>A rule binds only for a toggle that mod uses: one it starts with a fight, or one the player asked it for.</summary>
        internal static BuffItRule BuffItRuleFor(bool afterCombat, int rounds, bool atCombatStart, int requested)
        {
            if (!atCombatStart && requested <= 0) return BuffItRule.None;
            return (afterCombat ? BuffItRule.EndsAfterFight : BuffItRule.None) | (rounds > 0 ? BuffItRule.CountsRounds : BuffItRule.None);
        }

        /// <summary>Every member the reading uses, by name and type; the first missing one, or null (tools/ProfileAudit asks the real DLL).</summary>
        internal static string BindBuffIt(Assembly asm)
        {
            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            string missing = null;
            FieldInfo Field(Type owner, string name, Type type)
            {
                var field = owner?.GetField(name, Any);
                if (field == null || type != null && !type.IsAssignableFrom(field.FieldType)) missing = missing ?? $"{owner?.Name ?? "?"}.{name}";
                return field;
            }
            var root = asm.GetType("BuffIt2TheLimit.GlobalBubbleBuffer");
            var buff = asm.GetType("BuffIt2TheLimit.BubbleBuff");
            var provider = asm.GetType("BuffIt2TheLimit.BuffProvider");
            _buffItInstance = Field(root, "Instance", root);
            _buffItController = Field(root, "SpellbookController", null);
            _buffItState = Field(_buffItController?.FieldType, "state", null);
            _buffItList = Field(_buffItState?.FieldType, "BuffList", typeof(IEnumerable));
            _buffItIsToggle = Field(buff, "IsActivatable", typeof(bool));
            _buffItRounds = Field(buff, "DeactivateAfterRounds", typeof(int));
            _buffItAfterCombat = Field(buff, "DeactivateAfterCombat", typeof(bool));
            _buffItAtStart = Field(buff, "CastOnCombatStart", typeof(bool));
            _buffItSource = Field(buff, "ActivatableSource", typeof(ActivatableAbility));
            _buffItCasters = Field(buff, "CasterQueue", typeof(IEnumerable));
            _buffItWho = Field(provider, "who", typeof(UnitEntityData));
            _buffItWhoSource = Field(provider, "ActivatableSource", typeof(ActivatableAbility));
            _buffItBanned = Field(provider, "Banned", typeof(bool));
            _buffItRequested = buff?.GetProperty("Requested", Any);
            if (_buffItRequested?.PropertyType != typeof(int)) missing = missing ?? "BubbleBuff.Requested";
            _buffItBound = missing == null;
            return missing;
        }

        private static void BuffItFailed(string why)
        {
            if (_buffItBroken) return;
            _buffItBroken = true;
            BuffItRules.Clear();
            Main.Log($"[Interop] Buff It 2 The Limit {why} - its turn-off rules are not read (AI Control works as without them)");
        }
    }
}
