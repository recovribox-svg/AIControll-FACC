// ★ v1.0.6 (review3 playtest): auras that travel with an enemy read from their own actions, and bursts that reach no further than the
// game's line of sight. Real blueprints, the compiled mod's readers and routes, and the game's own methods. No Game/Player, unit,
// context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;

namespace ProfileAudit
{
    internal static class V106ReleaseCheck
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V106-RELEASE " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var danger = typeof(AoeDangerAnalyzer);
                var sight = typeof(AbilityProfile).Assembly.GetType("CompanionAI_Pathfinder.Tactics.BurstSight", true);
                var areas = loaded.OfType<BlueprintAbilityAreaEffect>().ToList();
                BlueprintAbilityAreaEffect Area(string name) => areas.FirstOrDefault(a => a.name == name);
                bool Read(BlueprintAbilityAreaEffect area) => area != null && (bool)math.GetMethod("AuraIsRead", Hidden).Invoke(null, new object[] { area });
                var walk = math.GetMethod("WalkAffliction", Hidden);
                var affliction = math.GetNestedType("Affliction", Hidden);
                // One round for a creature that passes its save half the time (no unit is given), conditions by their larger branch.
                object Round(BlueprintAbilityAreaEffect area, Func<AbilityAreaEffectRunAction, ActionList> list)
                {
                    object into = Activator.CreateInstance(affliction, true);
                    foreach (var run in area.ComponentsArray.OfType<AbilityAreaEffectRunAction>())
                        walk.Invoke(null, new object[] { list(run), null, 20, 1f, null, into, 0, null, false, null });
                    return into;
                }

                float Value(object of, string field) => Convert.ToSingle(affliction.GetField(field, Hidden).GetValue(of));

                // ---- what the auras do ----
                var bodak = Area("BodakDeathGazeAreaEffect");
                var nabasu = Area("NabasuDeathStealingGazeAreaEffect");
                Check(Read(bodak) && Read(nabasu), "a Bodak's and a Nabasu's gaze are read from their own actions");
                float bodakLevels = Value(Round(bodak, r => r.Round), "NegativeLevels"), nabasuLevels = Value(Round(nabasu, r => r.Round), "NegativeLevels");
                Check(Math.Abs(bodakLevels - 0.625f) < 0.001f && Math.Abs(nabasuLevels - 0.25f) < 0.001f,
                    $"an even chance of nothing, then a save: {bodakLevels:0.###} and {nabasuLevels:0.###} levels a round at an even save (1d4 and 1 on a failed one)");
                Check(new[] { "VescavorSwarmGibberAreaEffect", "VescavorQueenGibberAreaEffect" }.All(n => Read(Area(n)) &&
                          Value(Round(Area(n), r => r.UnitEnter), "ControlChance") > 0f && Value(Round(Area(n), r => r.Round), "ControlChance") > 0f),
                    "a Vescavor's gibber confuses on entering and again each round, behind a save");
                var runs = areas.Where(a => a.ComponentsArray.OfType<AbilityAreaEffectRunAction>().Any()).ToList();
                int read = runs.Count(Read);
                Check(read >= 60 && read < runs.Count, $"{read} of {runs.Count} areas with actions are read whole; the others keep the earlier reading");
                Check(!Read(Area("AzataGhaelGazeAreaEffect")) && !Read(Area("MaddeningBuzzAreaEffect")), "one that kills or casts a spell is not called read");
                var equal = bodak.ComponentsArray.OfType<AbilityAreaEffectRunAction>().SelectMany(r => r.Round.Actions)
                    .OfType<Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional>().SelectMany(c => c.IfTrue.Actions)
                    .OfType<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRandomize>().Single();
                var branches = (List<KeyValuePair<ActionList, float>>)typeof(AbilityProfile).GetMethod("RandomBranchesOf", Hidden).Invoke(null, new object[] { equal });
                Check(branches.Count == 2 && branches.All(b => Math.Abs(b.Value - 0.5f) < 0.001f), "a random choice without weights is an even one, as the game picks");

                // ---- where it counts ----
                Check(Uses(danger, "EvaluateEffectDangerCore", "AuraDanger", "WalkingBearer", "AvoidedShare", "SourceProfile"),
                    "an aura no analysed spell explains is as dangerous as its round is to this unit (its save, its immunities)");
                Check(Uses(math, "AuraDanger", "AfflictionShare", "ReadAuraActions", "Max") && Uses(math, "ReadAuraActions", "WalkAffliction") && Uses(math, "AfflictionShare", "EnergyDrainImmune"), "a creature immune to energy drain is not in danger from a gaze");
                Check(Uses(danger, "EnteringDangerCore", "get_EntryDanger", "RoundsToStay", "WalkingBearer") && Uses(engine, "ThroughAreaPathFailure", "get_EntryDanger") &&
                      Uses(danger, "TryQuotePathAreas", "RoundsToStay"), "walking into one costs what the spot before it really avoided, one round at a time");
                Check(Uses(engine, "AddLeaveAreaCandidate", "AvoidedAt"), "leaving one is worth what its bearer cannot bring back");
                Check(Uses(typeof(CommandDispatcher), "PathEntersArea", "EnteringPlacedDanger") && !Uses(typeof(CommandDispatcher), "PathEntersArea", "EnteringDanger") &&
                      Uses(typeof(RealTimeTactics), "AreasAround", "WalkingBearer"),
                    "real time: no walk is refused and no waiting cast dropped because an enemy brought its aura along");
                Check(typeof(AreaEffectEntityData).GetField("m_Target", Hidden)?.FieldType == typeof(Kingmaker.Utility.TargetWrapper) &&
                      typeof(AreaEffectEntityData).GetMethods(Hidden | BindingFlags.DeclaredOnly).Select(m => m.Name).Distinct()
                          .Any(n => BuffSuppressCheck.BodyWithLambdas(typeof(AreaEffectEntityData), n).Any(m => m.Name == "set_position")),
                    "the game moves an attached area to its bearer");

                // ---- bursts and walls ----
                Check(BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Designers.GameHelper), "IsUnitInRange").Any(m => m.Name == "CheckLOS") &&
                      BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Designers.GameHelper), "CheckLOS").Any(m => m.Name == "HasObstacle"),
                    "the game takes a burst's targets in a clear line from its centre");
                Check(Uses(sight, "Line", "CheckLOS"), "AI Control asks the same test, once a frame for each line");
                Check(Uses(engine, "ScoreAbility", "UnitsReached") && Uses(engine, "UnitsReached", "Reaches") && Uses(engine, "BurstEnemiesInside", "Clear") &&
                      Uses(engine, "WeaponAbilityValue", "UnitsReached") && Uses(engine, "AreaHealRecipients", "Reaches") && Uses(engine, "GatherSpots", "Reaches") &&
                      Uses(engine, "IncludeDownedTurnedRecipients", "Reaches"),
                    "enemies hit, allies hurt or healed and the spots to gather the party all ask it");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V106-RELEASE checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
