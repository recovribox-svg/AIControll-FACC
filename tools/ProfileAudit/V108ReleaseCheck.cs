using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.AI;
using Kingmaker.UnitLogic.Abilities.Components;
using Newtonsoft.Json;

namespace ProfileAudit
{
    /// <summary>v1.0.8 release (review3 playtest): cones read while they are cast, urgent heals first, the pace of decisions, defaults.</summary>
    internal static class V108ReleaseCheck
    {
        internal static List<string> Run(out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V108-RELEASE " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var engine = typeof(TacticalEngine);
                var rt = typeof(RealTimeController);
                var watch = engine.Assembly.GetType(engine.Namespace + ".SweepWatch");

                Check(Uses(engine, "Execute", "RegisterPendingProjectile", "Track") && Uses(rt, "ProcessUnit", "ShouldCancel", "Interrupt") &&
                      BuffSuppressCheck.BodyWithLambdas(rt, "ProcessUnit").Any(m => m.DeclaringType == watch),
                    "a cone or line issued in real time is read again while it is cast, and interrupted before it goes off");
                Check(Uses(watch, "Evaluate", "Judge", "TryCreate", "get_Position", "MayEndForGood", "SweepCost") && Uses(watch, "ShouldCancel", "MayCancel", "get_IsStarted") &&
                      Uses(watch, "Over", "get_IsActed", "get_IsFinished"),
                    "aimed from where the caster stands at where its target will be, judged by the bursts' own rule and limit, and only until it went off");
                Check(typeof(CustomBrainPatch).Assembly.GetTypes().Where(t => t.Namespace == rt.Namespace)
                          .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly), (t, m) => (t, m.Name)).Distinct()
                          .Where(x => x.t.Name.StartsWith("C", StringComparison.Ordinal) && !x.t.IsGenericType)
                          .Any(x => BuffSuppressCheck.BodyWithLambdas(x.t, x.Name).Any(m => m.DeclaringType == watch && m.Name == "Clear")),
                    "the watch is emptied with the fight");

                Check(Uses(engine, "Decide", "UrgentHealFirst") && Uses(engine, "UrgentHealFirst", "get_IsRealTime", "IsPartyHeal", "UrgentBeforeQuick"),
                    "in real time a heal for an ally in danger of going down comes before a free or swift action");
                Check(Uses(engine, "Decide", "NoteWeaponTarget") && Uses(engine, "AttackedEnemy", "get_LastTarget", "IsDisabled"),
                    "a unit's bonuses are weighed against the enemy it attacks, not the one nearest to it");

                Check(Uses(rt, "ProcessUnit", "Wait", "Looked", "Act"), "a unit that acted looks again after the interval alone, one that found nothing at the old pace");
                var tick = typeof(AiBrainController).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).FirstOrDefault(f => f.Name == "TickTime");
                Check(Math.Abs(SettingsSanitizer.DefaultDecisionInterval - 0.3f) < 1e-4f && (tick == null || !tick.IsLiteral || Math.Abs(Convert.ToSingle(tick.GetRawConstantValue()) - 0.3f) < 1e-4f),
                    "the default interval is the pace of the game's own AI (0.3 s)");
                Check(!Uses(rt, "TryPrepareQuiver", "get_AiRecastsSelfBuffs") && Uses(rt, "TryPrepareQuiver", "OutOfCombatModeBlock") && Uses(rt, "TryHarvestSouls", "OutOfCombatModeBlock"),
                    "quivers and soul harvests do not hang on the self-buff switch");

                var fresh = new ModSettings();
                Check(!fresh.AiRecastsSelfBuffs && !fresh.SteerPlayerWalksAroundTraps && fresh.PotionHealThresholdPercent == 60 && Math.Abs(fresh.RealTimeDecisionInterval - 0.3f) < 1e-4f,
                    "new settings: no recasting of self buffs, no steering of the player's walks, potions below 60 %, 0.3 s");
                const string old = "{\"AiRecastsSelfBuffs\":true,\"SteerPlayerWalksAroundTraps\":true,\"PotionHealThresholdPercent\":50,\"RealTimeDecisionInterval\":0.5,\"PetsUseItems\":false}";
                var moved = ModSettings.FromJson(old);
                var kept = ModSettings.FromJson("{\"PotionHealThresholdPercent\":35,\"RealTimeDecisionInterval\":0.8}");
                Check(!moved.AiRecastsSelfBuffs && !moved.SteerPlayerWalksAroundTraps && moved.PotionHealThresholdPercent == 60 && Math.Abs(moved.RealTimeDecisionInterval - 0.3f) < 1e-4f &&
                      !moved.PetsUseItems && kept.PotionHealThresholdPercent == 35 && Math.Abs(kept.RealTimeDecisionInterval - 0.8f) < 1e-4f,
                    "an older file takes them once; a number the player had chosen stays");
                moved.AiRecastsSelfBuffs = true;
                moved.SteerPlayerWalksAroundTraps = true;
                moved.PotionHealThresholdPercent = 50;
                var again = ModSettings.FromJson(JsonConvert.SerializeObject(moved));
                Check(again.AiRecastsSelfBuffs && again.SteerPlayerWalksAroundTraps && again.PotionHealThresholdPercent == 50, "what the player switches back on afterwards is kept");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V108-RELEASE checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
