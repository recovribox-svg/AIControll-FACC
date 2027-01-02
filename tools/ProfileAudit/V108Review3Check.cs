using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Parts;

namespace ProfileAudit
{
    /// <summary>v1.0.8 review3 (review2 playtest): immunities that hold, frightened units, a rider's hit points, shadow line-ups.</summary>
    internal static class V108Review3Check
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V108-REVIEW3 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var engine = typeof(TacticalEngine);
                var chance = typeof(HitChanceCalculator);

                // ---- a target immune to a spell that ignores spell resistance ----
                var setter = (MethodInfo)chance.GetField("SetTargetIsImmune", Hidden).GetValue(null);
                Check(setter != null && setter.DeclaringType == typeof(RuleSpellResistanceCheck) && setter.GetParameters().Single().ParameterType == typeof(bool),
                    "the game's resistance check can be told that its target is immune");
                Check(Uses(typeof(RuleSpellResistanceCheck), "get_IsSpellResisted", "get_TargetIsImmune", "get_IgnoreSpellResistance") &&
                      Uses(chance, "ImmunityHoldsAgainstBypass", "set_IgnoreSpellResistance", "get_IsSpellResisted") && !Uses(chance, "ImmunityHoldsAgainstBypass", "Trigger"),
                    "whether an immunity stops such a spell is answered by the property the game (or Tabletop Tweaks) decides it with, without a roll");
                Check(Uses(chance, "CalculateSpellResistance", "ImmuneTo", "ImmunityHoldsAgainstBypass"), "the resistance reader asks it before it counts such a spell as certain");
                var outcome = typeof(TacticalEngine).Assembly.GetTypes().Where(t => t.Namespace == engine.Namespace)
                    .Where(t => t.GetMethods(Hidden).Any(m => m.Name == "OnEventDidTrigger" && m.GetParameters().Single().ParameterType == typeof(RuleSpellResistanceCheck)))
                    .Where(t => Uses(t, "OnEventDidTrigger", "MarkReached")).ToList();
                Check(outcome.Count == 1 && Uses(outcome[0], "OnEventDidTrigger", "get_TargetIsImmune"), "a cast stopped by an immunity counts as one that reached nothing");

                // ---- frightened ----
                Check(typeof(Kingmaker.Controllers.Units.UnitFearController).GetMethods(Hidden).Any(m => m.Name == "TickOnUnit") &&
                      BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Controllers.Units.UnitFearController), "TickOnUnit").Any(m => m.Name == "HasLOS") &&
                      BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Controllers.Units.UnitFearController), "TickOnUnit").Any(m => m.Name == "InterruptAll"),
                    "the game interrupts a frightened unit and makes it run as it sees an enemy");
                Check(Uses(typeof(UnitStatus), "Permissions", "PanicsAtSight", "get_IsPanicked") && Uses(engine, "NearsEnemy", "PanicsAtSight", "WalksBeforeActing", "AnchorEnemy", "IsEnemy"),
                    "a frightened unit is known, and so is an option that walks or teleports towards an enemy");
                Check(Uses(engine, "Affordable", "NearsEnemy", "Refusal") && Uses(engine, "IdleAdvanceCandidates", "Affordable") && Uses(engine, "MountedPermissions", "PanicsAtSight"),
                    "it is refused in the decision, in the advances offered when nothing else is left, and in the saddle");

                // ---- mounting, shadow line-ups ----
                var mounting = engine.GetMethods(Hidden).Single(m => m.Name == "AddMountCandidate");
                Check(!LoadsHundredth(mounting), "a rider's share of hit points is taken as it is (0 to 1)");
                var lineUps = (IDictionary)engine.GetField("ShadowLineUps", Hidden).GetValue(null);
                Check(lineUps.GetType().GetGenericArguments()[0] == typeof(ValueTuple<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, int>),
                    "a shadow spell's line-up is kept for each set of copies, so that two casters do not replace each other's");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V108-REVIEW3 checks: {checks}, failures: {bad}");
            return lines;
        }

        /// <summary>The method divides by a hundred (ldc.r4 100, div).</summary>
        private static bool LoadsHundredth(MethodInfo method)
        {
            var il = method.GetMethodBody().GetILAsByteArray();
            for (int i = 0; i + 5 < il.Length; i++)
                if (il[i] == 0x22 && BitConverter.ToSingle(il, i + 1) == 100f && il[i + 5] == 0x5B) return true;
            return false;
        }
    }
}
