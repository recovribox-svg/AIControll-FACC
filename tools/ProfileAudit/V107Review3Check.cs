// ★ v1.0.7 review3 (v1.0.7 review2 playtest): an aura that takes the actions of whoever enters it, as the game and as Tabletop Tweaks
// write it, and allies that lose their rounds. No Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace ProfileAudit
{
    internal static class V107Review3Check
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V107-REVIEW3 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var math = typeof(CombatMath);
                var engine = typeof(TacticalEngine);
                var danger = typeof(AoeDangerAnalyzer);
                var hard = math.GetNestedType("Affliction", Hidden).GetField("HardChance", Hidden);
                bool Read(BlueprintAbilityAreaEffect area) => (bool)math.GetMethod("AuraIsRead", Hidden).Invoke(null, new object[] { area });
                // The chance that entering (or a round) takes every action, at an even save: no unit is given.
                float Stop(BlueprintAbilityAreaEffect area, bool entering)
                {
                    var args = new object[] { area, null, 20, null, null, false, null, null };
                    math.GetMethod("ReadAuraActions", Hidden).Invoke(null, args);
                    return Convert.ToSingle(hard.GetValue(args[entering ? 7 : 6]));
                }

                // ---- the game's own ----
                var areas = blueprints.OfType<BlueprintAbilityAreaEffect>().ToList();
                var gibber = areas.First(a => a.name == "VescavorQueenGibberAreaEffect");
                float enter = Stop(gibber, true);
                Check(Read(gibber) && Math.Abs(enter - 0.5f) < 0.001f, $"entering a Vescavor's gibber takes the actions of one that fails its save ({enter:0.##} at an even save)");
                var gaze = areas.First(a => a.name == "BodakDeathGazeAreaEffect");
                Check(Read(gaze) && Stop(gaze, true) == 0f, "a gaze that drains levels takes no action");

                // ---- as Tabletop Tweaks writes it: the old actions left beside the new, and the immunity cast as a marker ----
                var run = gibber.ComponentsArray.OfType<AbilityAreaEffectRunAction>().Single();
                var marker = new BlueprintBuff
                {
                    ComponentsArray = new BlueprintComponent[]
                    {
                        new CombatStateTrigger { CombatStartActions = new ActionList(), CombatEndActions = List(new ContextActionRemoveSelf()) }
                    }
                };
                BlueprintAbilityAreaEffect Modded(BlueprintAbility cast, bool oldBeside)
                {
                    var now = new AbilityAreaEffectRunAction
                    {
                        UnitEnter = Plus(run.UnitEnter, Cast(cast)), Round = Plus(run.Round, Cast(cast)),
                        UnitExit = run.UnitExit, UnitMove = run.UnitMove
                    };
                    var components = new List<BlueprintComponent> { now };
                    if (oldBeside)
                        components.Insert(0, new AbilityAreaEffectRunAction { UnitEnter = run.UnitEnter, Round = run.Round, UnitExit = run.UnitExit, UnitMove = run.UnitMove, Disabled = true });
                    return new BlueprintAbilityAreaEffect { ComponentsArray = components.ToArray() };
                }
                var modded = Modded(Ability(Apply(marker)), true);
                Check(Read(modded) && Math.Abs(Stop(modded, true) - enter) < 0.001f && Math.Abs(Stop(modded, false) - Stop(gibber, false)) < 0.001f,
                    "the same gibber with the old actions left beside the new and its immunity cast as a marker is read, and counts once");
                Check(!Read(Modded(Ability(new ContextActionDealDamage()), false)) && !Read(Modded(new BlueprintAbility { ComponentsArray = new BlueprintComponent[0] }, false)),
                    "an aura that casts anything more, or something with no effect to read, stays unread");

                // ---- who it takes nothing from, and whom it sets on its own side ----
                object[] Over(BlueprintBuff buff) { var a = new object[] { buff, null, 0f }; return new[] { typeof(AbilityProfile).GetMethod("BuffControlOver", Hidden).Invoke(null, a), a[2] }; }
                var all = blueprints.OfType<BlueprintBuff>().ToList();
                var plain = typeof(AbilityProfile).GetMethod("BuffControl", Hidden);
                string Before(BlueprintBuff b) => plain.Invoke(null, new object[] { b }).ToString();
                var controls = all.Where(b => Before(b) != "None").ToList();
                Check(controls.Count > 100 && controls.All(b => Over(b)[0].ToString() == Before(b)), $"for a victim with no immunity the {controls.Count} controlling buffs read as before");
                var turned = Over(all.First(b => b.AssetGuid.ToString() == "886c7407dc629dc499b9f1465ff382df"));
                Check(Math.Abs(Convert.ToSingle(turned[1]) - 0.25f) < 0.001f, "one confused round in four goes to whoever stands nearest, as the game rolls it");
                Check(Uses(typeof(AbilityProfile), "BuffControlOver", "HasConditionImmunity") && Uses(math, "AddBuffAffliction", "BuffControlOver", "BuffImmune") &&
                      Uses(typeof(AbilityProfile), "IsSafeInArea", "get_Current"),
                    "a unit immune to the condition or the buff, or that passed this area's save before, is not stopped by it");
                Check(Uses(engine, "MoveRisk", "EntryTurnChance", "OwnSideHarm", "OwnSideNearest"), "what a confused unit may do to its own side is part of the price");
                Check(Uses(engine, "NoteConfirmedLaneBlocks", "WalkingBearer", "NoteKeptOut") && Uses(danger, "EvaluateEffectDangerCore", "AvoidedShare", "RoundsKeptOut", "Patience"),
                    "a round lost by keeping out of an aura that comes along with its bearer halves what keeping out is worth, a second one ends it");

                // ---- any aura a unit is immune to (author rule) ----
                var auras = blueprints.OfType<BlueprintScriptableObject>().SelectMany(b => b.ComponentsArray ?? Array.Empty<BlueprintComponent>())
                    .OfType<Kingmaker.UnitLogic.Buffs.Components.AddAreaEffect>().Select(a => a.AreaEffect)
                    .Where(a => a != null && a.CanTargetEnemies).Distinct().ToList();
                var open = auras.Where(a => AoeDangerAnalyzer.AreaEffectsOf(a) == null && !(bool)typeof(CombatMath).GetMethod("AuraIsRead", Hidden).Invoke(null, new object[] { a })).ToList();
                Check(auras.Count > 300 && open.Count <= 60, $"{auras.Count} auras reach enemies; {open.Count} (encounter triggers, party items) do something no reader follows");
                var gazes = new[] { "VescavorQueenGibberAreaEffect", "WildGazeAreaEffect", "DeepestFearAreaEffect" }.Select(n => auras.FirstOrDefault(a => a.name == n)).ToList();
                Check(gazes.All(a => a != null && AoeDangerAnalyzer.AreaEffectsOf(a)?.Buffs.Length > 0), "a gibber's, a gaze's and a fear aura's buffs are each asked of the unit's immunities");
                Check(Uses(danger, "ImmuneToAreaEffects", "ImmuneToEffects", "AuraDanger") && Uses(danger, "ImmuneToEffects", "BuffImmune", "OnlyImmuneConditions", "ImmuneToDamagePacket") &&
                      Uses(danger, "IsEffectHarmfulToUnit", "ImmuneToAreaEffects", "Admits"),
                    "an area or aura a unit is immune to is no danger to it, on any route that asks: buffs, conditions, energy, negative levels, ability damage, a save passed before");

                // ---- where it counts ----
                Check(Uses(danger, "EvaluateEffectDangerCore", "AuraDanger", "set_EntryStop") && Uses(danger, "EnteringDangerCore", "get_EntryStop", "get_EntryDanger"),
                    "a walk into one is priced by the chance that what it was for does not happen");
                Check(Uses(math, "AuraDanger", "ReadAuraActions", "AuraIsRead", "AfflictionShare") && Uses(math, "ReadAuraActions", "WalkAffliction"),
                    "its round and its entry are read by the same walk");
                Check(Uses(engine, "OffenceOf", "ActsShare") && Uses(typeof(AbilityProfile).Assembly.GetType("CompanionAI_Pathfinder.Tactics.UnitStatus", true), "ActsShare", "IsDisabled", "BuffControl", "ActsShare"),
                    "help with attacks is worth the rounds an ally still makes them for its side");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V107-REVIEW3 checks: {checks}, failures: {bad}");
            return lines;
        }

        private static ActionList List(params GameAction[] actions) => new ActionList { Actions = actions };

        private static ActionList Plus(ActionList list, GameAction action) =>
            new ActionList { Actions = (list?.Actions ?? new GameAction[0]).Concat(new[] { action }).ToArray() };

        private static BlueprintAbility Ability(GameAction action) =>
            new BlueprintAbility { ComponentsArray = new BlueprintComponent[] { new AbilityEffectRunAction { Actions = List(action) } } };

        private static ContextActionApplyBuff Apply(BlueprintBuff buff)
        {
            var apply = new ContextActionApplyBuff();
            typeof(ContextActionApplyBuff).GetField("m_Buff", Hidden).SetValue(apply, Reference(new BlueprintBuffReference(), buff));
            return apply;
        }

        private static ContextActionCastSpell Cast(BlueprintAbility ability)
        {
            var cast = new ContextActionCastSpell();
            typeof(ContextActionCastSpell).GetField("m_Spell", Hidden).SetValue(cast, Reference(new BlueprintAbilityReference(), ability));
            return cast;
        }

        private static T Reference<T>(T reference, SimpleBlueprint blueprint) where T : BlueprintReferenceBase
        {
            typeof(BlueprintReferenceBase).GetProperty("Cached", Hidden).SetValue(reference, blueprint);
            return reference;
        }
    }
}
