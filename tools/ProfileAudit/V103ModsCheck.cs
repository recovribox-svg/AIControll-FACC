// ★ v1.0.3 (mod compatibility): the generic readers that other mods' content needs, checked on the game's own blueprints that use
// the same components, and the compiled routes that use them. The mods' own blueprints are read with --mod-content (ModContentCheck).
// Actor-free: no Game/Player, unit, context, Rulebook, cast or random roll.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class V103ModsCheck
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V103-MODS " + (ok ? "passed: " : "FAILED: ") + why);
            }
            try
            {
                var abilities = loaded.OfType<BlueprintAbility>().GroupBy(a => a.name).ToDictionary(g => g.Key, g => g.First());
                AbilityProfile Of(string name) => abilities.TryGetValue(name, out var a) ? AbilityProfile.Get(a) : null;
                object Read(string name, string property) => Of(name) is AbilityProfile p ? SummonEffectsCheck.Property(p, property) : null;
                bool Mark(string name, bool party, bool caster) =>
                    Read(name, "AttackMark") is object m && (bool)Field(m, "ForParty") == party && (bool)Field(m, "ForCaster") == caster;
                bool Parts(string ability, BuffPartKind kind) => Of(ability) is AbilityProfile p &&
                    p.TargetBuffs.Concat(p.CasterBuffs).Any(b => b != null && BuffPartsReader.Read(b).Parts.Any(x => x.Kind == kind));
                bool Uses(string method, params string[] names)
                {
                    var body = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), method);
                    return names.All(n => body.Any(m => m.Name == n));
                }

                Check(Mark("AuraOfJusticeAbility", true, false), "a mark for the party (Aura of Justice) is read, and not for its caster");
                Check(Mark("QuarryAbility", false, true), "a mark for the caster's own attacks (Quarry) stays one");
                Check(Uses("OwnAttackMarkWorth", "PartyMarkGain") && Uses("PartyMarkGain", "AttackMarkGain", "WeaponThreatOnParty", "get_GroupId"),
                    "a party mark is priced by the allies who attack the enemy and by its attacks turned away");
                Check(Of("FWDimensionDoor") != null && Read("DimensionDoor", "TeleportDelivery") != null &&
                      Read("DimensionDoorMassDLC_cutscene", "TeleportDelivery") == null && Read("FWDimensionDoor", "TeleportDelivery") == null,
                    "a Special ability on the native delivery is a teleport, the game's unlimited cutscene ones are not");
                Check(Parts("SenseiAdviceEvasionMass", BuffPartKind.Evasion) && Parts("ScrollOfAngelicKnowledgeAbility", BuffPartKind.NoCombatValue),
                    "Evasion and buffs that only help skill checks are read (the second is worth nothing in a fight)");
                var control = typeof(AbilityProfile).GetMethod("ClassifyCondition", Hidden);
                Check(control.Invoke(null, new object[] { Kingmaker.UnitLogic.UnitCondition.Unconscious }).ToString() == "Hard",
                    "a knock-out (Unconscious) is hard control, as sleep is");
                Check(Uses("ExpectedHold", "WakesPerRound") && Uses("WakesPerRound", "SkillCheckChance"),
                    "the game's plain sleep counts its Perception check each round");
                Check(Uses("ScoreAbility", "get_RefundsActions", "get_PlainBurnHeal") || Uses("ScoreAbility", "get_RefundsActions"),
                    "a new turn's actions is priced, once this turn's are spent");
                var specOf = typeof(AbilityProfile).Assembly.GetType("CompanionAI_Pathfinder.Tactics.ForgedEffects").GetMethod("SpecOf", Hidden);
                Check(abilities.Values.All(a => specOf.Invoke(null, new object[] { a }) == null),
                    $"none of the game's {abilities.Count} abilities is taken for a forged one");

                // Roles and ranges.
                bool Back(AIRole role, RangePreference range, bool ranged, bool melee) => RoleRules.PrefersBackline(role, range, ranged, melee, false);
                Check(new[] { AIRole.DPS, AIRole.Support, AIRole.Controller, AIRole.Balanced }.All(r => Back(r, RangePreference.Mixed, false, false) &&
                          !Back(r, RangePreference.Mixed, false, true) && !Back(r, RangePreference.Melee, false, false) && Back(r, RangePreference.Ranged, false, true)) &&
                      !Back(AIRole.Tank, RangePreference.Mixed, false, false),
                    "Mixed with nothing to fight with in melee keeps its distance in every role but Tank");
                Check(Uses("EvaluateCharge", "AttackWeight") && Uses("AddMovementCandidates", "AttackWeight"),
                    "a charge and a step-back shot carry the same role, range and protection weights as other attacks");
                Check(Uses("AddWeaponSetCandidate", "Offered", "PreferenceWeight"), "a Melee or Ranged preference switches back to its own weapon set");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex);
            }
            lines.Insert(0, $"V103-MODS: {checks} checks, {bad} failures");
            failures = bad;
            return lines;
        }

        private static object Field(object source, string name) => source.GetType().GetField(name, Hidden).GetValue(source);
    }
}
