// ★ v1.0.7 review2 (v1.0.7 review1 playtest): bond properties that end each other, reach for a unit that is held, and sleep on an enemy
// under attack. No Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace ProfileAudit
{
    internal static class V107Review2Check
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
                lines.Add("V107-REVIEW2 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var engine = typeof(TacticalEngine);

                // ---- bonds: what Tabletop Tweaks writes on the energy properties and their burst versions ----
                var toggles = blueprints.OfType<BlueprintActivatableAbility>().ToList();
                var bonds = toggles.Where(t => t.Buff?.GetComponent<AddBondProperty>() != null).ToList();
                var removedOnStart = engine.GetMethod("RemovedOnStart", Hidden);
                BlueprintBuff[] Removed(BlueprintActivatableAbility t) => (BlueprintBuff[])removedOnStart.Invoke(null, new object[] { t });
                Check(bonds.Count > 10 && bonds.All(t => Removed(t).Length == 0),
                    $"in the unmodded game none of the {bonds.Count} bond properties ends another: the plans there are unchanged");

                BlueprintBuff Plain() => new BlueprintBuff { ComponentsArray = new BlueprintComponent[] { new AddBondProperty() } };
                BlueprintActivatableAbility Toggle(BlueprintBuff buff)
                {
                    var toggle = new BlueprintActivatableAbility();
                    typeof(BlueprintActivatableAbility).GetField("m_Buff", Hidden).SetValue(toggle, Reference(buff));
                    return toggle;
                }
                var normal = Plain();
                var burst = Plain();
                var other = Plain();
                burst.ComponentsArray = burst.ComponentsArray.Concat(new BlueprintComponent[] { Ends(normal) }).ToArray();
                var options = engine.GetNestedType("BondOption", Hidden);
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(options));
                foreach (var buff in new[] { normal, burst, other })
                {
                    var option = Activator.CreateInstance(options, true);
                    var ability = (ActivatableAbility)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ActivatableAbility));
                    SetBlueprint(ability, Toggle(buff));
                    options.GetField("Toggle", Hidden).SetValue(option, ability);
                    list.Add(option);
                }
                var excludes = (int[])engine.GetMethod("BondExclusions", Hidden).Invoke(null, new object[] { list });
                Check(excludes != null && excludes.SequenceEqual(new[] { 2, 1, 0 }),
                    "a property whose buff ends another's as it starts excludes it, both ways, whichever of the two carries the rule");
                Check(Uses(engine, "PlanBond", "BondExclusions", "Choose", "CastWorth"), "compiled route: the bond's plan leaves such pairs out");

                // ---- reach ----
                Check(Uses(engine, "ReadBuffExtras", "ReachValue", "CanAttackWith", "CanWalkOn", "MoveMetersOf") && Uses(engine, "CanAttackWith", "get_CanAct", "HasCondition"),
                    "reach is worth nothing to a unit that holds a grapple or is pinned");
                Check(Uses(engine, "AppraiseParts", "MoveMetersOf", "CanWalkOn", "CanAttackWith"), "speed by the same test, and by a whole move also once this turn's is spent");

                // ---- sleep ----
                Check(Uses(engine, "ScoreAbility", "SleepKept") && Uses(engine, "TryFusionControlRounds", "SleepKept") &&
                      Uses(engine, "SleepKept", "get_IsFinished", "get_TargetUnit", "get_IsAttackFull", "EstimateWeaponAttack"),
                    "sleep, ordinary and fused, counts the attacks party members have already begun on its target");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V107-REVIEW2 checks: {checks}, failures: {bad}");
            return lines;
        }

        private static BlueprintBuffReference Reference(BlueprintBuff buff)
        {
            var reference = new BlueprintBuffReference();
            typeof(BlueprintReferenceBase).GetProperty("Cached", Hidden).SetValue(reference, buff);
            return reference;
        }

        private static AddFactContextActions Ends(BlueprintBuff buff)
        {
            var remove = new ContextActionRemoveBuff();
            typeof(ContextActionRemoveBuff).GetField("m_Buff", Hidden).SetValue(remove, Reference(buff));
            return new AddFactContextActions { Activated = new ActionList { Actions = new GameAction[] { remove } } };
        }

        private static void SetBlueprint(object fact, SimpleBlueprint blueprint)
        {
            for (var type = fact.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetFields(Hidden | BindingFlags.DeclaredOnly).FirstOrDefault(f => f.Name.IndexOf("Blueprint", StringComparison.Ordinal) >= 0 && f.FieldType.IsInstanceOfType(blueprint));
                if (field == null) continue;
                field.SetValue(fact, blueprint);
                return;
            }
            throw new MissingFieldException(fact.GetType().Name, "Blueprint");
        }
    }
}
