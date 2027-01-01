using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;

namespace ProfileAudit
{
    /// <summary>v1.0.8 (v1.0.7 playtest): teleports before a burst lands, and teleport spots no longer searched as walks.</summary>
    internal static class V108ReviewCheck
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
                lines.Add("V108-REVIEW " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var engine = typeof(TacticalEngine);
                var mod = engine.Assembly;
                Type Mod(string name) => mod.GetType("CompanionAI_Pathfinder." + name, true);
                var realTime = Mod("Tactics.RealTimeTactics");

                // ---- the game's side ----
                var state = typeof(UnitCombatState);
                Check(state.GetMember("LastTarget", Hidden).Length > 0 && state.GetMethods(Hidden).Any(m => m.Name == "IsEngage") &&
                      typeof(Kingmaker.UnitLogic.Commands.Base.UnitCommand).GetProperty("TargetUnit", Hidden) != null,
                    "whom an enemy goes for is read from its own commands and last target");

                // ---- which abilities this reaches ----
                var points = blueprints.OfType<BlueprintAbility>().Where(a =>
                {
                    try { return a.CanTargetPoint && AbilityProfile.Get(a) is AbilityProfile p && SummonEffectsCheck.Property(p, "TeleportDelivery") != null; } catch { return false; }
                }).ToList();
                Check(points.Count >= 10 && points.Any(a => a.name.StartsWith("DimensionDoor", StringComparison.Ordinal)),
                    $"{points.Count} teleports aimed at a point can take a unit away, Dimension Door among them");

                // ---- the forecast ----
                Check(Uses(engine, "AddTeleportEscape", "AddForeseenEscapes", "AddPressureEscapes", "NoteCanEscape"),
                    "a teleport is weighed before the enemies reach the unit, not only once they do");
                Check(Uses(engine, "AddForeseenEscapes", "Forecast", "Lethal", "PrefersBackline", "LandingSpot", "IsPositionDangerous", "JustEscaped") &&
                      !Uses(engine, "AddForeseenEscapes", "HpPct"),
                    "for a caster or archer at any hit points, to spots it can land on outside harmful areas, and not twice in a row");
                Check(Uses(engine, "Forecast", "RealTimeShare", "TurnShare", "PursuitChance", "DropChance") && Uses(engine, "ThreatenersOf", "StrikeOf", "DrainDeathChance", "AimOf"),
                    "both modes use one forecast: arrival, the whole routine, whom each enemy goes for, and levels drained");

                // ---- a teleport is not a walk ----
                var search = engine.GetMethods(Hidden).Single(m => m.Name == "FindRetreatPoint");
                Check(search.GetParameters().Any(p => p.Name == "teleports") && Uses(engine, "AddPressureEscapes", "FindRetreatPoint") && Uses(engine, "AddFarEscapes", "FindRetreatPoint"),
                    "areas and walls between the unit and the spot no longer rule a teleport out");

                // ---- between decisions, real time ----
                Check(Uses(engine, "Decide", "OrderForeseenEscape") && Uses(engine, "OrderForeseenEscape", "get_IsRealTime", "EscapeGoesFirst"),
                    "real time, it goes before an action the burst would interrupt; turn-based the order stays by value");
                Check(Uses(Mod("GameInterface.RealTimeController"), "ProcessUnit", "ShouldReplanOnConvergence") &&
                      Uses(realTime, "ShouldReplanOnConvergence", "CanEscape", "Converging", "DecideAgain", "Reconsider") && Uses(realTime, "SnapshotOf", "CanEscape", "Converging"),
                    "an action still waiting to start is decided again when melee enemies turn on a unit that can teleport away");
                Check(Uses(engine, "ClearCombatCaches", "ClearAnticipation"), "nothing of it is kept after the fight");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V108-REVIEW checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
