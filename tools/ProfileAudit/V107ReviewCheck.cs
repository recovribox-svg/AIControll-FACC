// ★ v1.0.7 (v1.0.6 playtest and the adversarial review of the whole mod): the compiled mod's routes against the game's own methods.
// No Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UnitLogic.Commands;

namespace ProfileAudit
{
    internal static class V107ReviewCheck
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
                lines.Add("V107-REVIEW " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            int Count(Type type, string method, string name) => BuffSuppressCheck.BodyWithLambdas(type, method).Count(m => m.Name == name);
            try
            {
                var mod = typeof(AbilityProfile).Assembly;
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var realTime = typeof(RealTimeController);
                Type Of(string name) => mod.GetType("CompanionAI_Pathfinder." + name, true);

                // ---- the playtest ----
                Check(Uses(typeof(UnitUseAbility), "Init", "m_CastTime") &&
                      BuffSuppressCheck.BodyWithLambdas(typeof(Kingmaker.Visual.Animation.Kingmaker.Actions.UnitAnimationActionCastSpell), "OnStart").Count > 0,
                    "the game's cast time is the length the cast animation is stretched to");
                Check(Uses(Of("Tactics.CastClock"), "Note", "Plausible", "Blend", "get_TimeSinceStart") && Uses(Of("Tactics.BurstWatch"), "CastTimeOf", "Seconds"),
                    "real time: a cast's time to go off is measured from its start to its act, and later casts of the kind are forecast by it");
                Check(Uses(realTime, "ProcessUnit", "ShouldReplanOnChase") && Uses(typeof(RealTimeTactics), "ShouldReplanOnChase", "ReplanForChase"),
                    "real time: an action chosen within reach is decided again when its target has walked off");
                var shares = (float[])engine.GetField("RetreatShares", Hidden).GetValue(null);
                Check(shares.Length == 3 && shares[0] == 1f && shares.Zip(shares.Skip(1), (a, b) => a > b).All(b => b),
                    "a withdrawal is also tried at shorter distances when the far spot is no good");
                Check(Uses(engine, "AddTeleportApproach", "KeepTeleportAim", "QuoteTeleportLanding") && Uses(engine, "AddTeleportEscape", "KeepTeleportAim", "QuoteTeleportLanding"),
                    "a teleport whose best landing is not safe tries the next ones");
                Check(Uses(engine, "PartyHitsOn", "get_Round", "get_Fight", "get_ModifiedValue") && Uses(engine, "ClearCombatCaches", "ForgetPartyHits") &&
                      engine.GetNestedType("PartyHits", Hidden).GetFields(Hidden).All(f => f.FieldType != typeof(UnitEntityData)),
                    "the party's attacks on an enemy are read once a round and armour class, not in every decision; no unit is kept");

                // ---- after the fight ----
                Check(Uses(typeof(Kingmaker.AI.AiBrainController), "ForceTick", "get_IsInCombat"),
                    "the game's brain controller passes groups out of combat by");
                Check(Uses(Of("GameInterface.PreBuffUpdater"), "Update", "ProcessPendingBuffs") && Uses(realTime, "ProcessPendingBuffs", "OutOfCombatModeBlock", "PartyOnTheMove", "ApplyPermanentBuffsOutOfCombat"),
                    "so the self buffs that wait for a free unit are served from the mod's own update, never in a dialogue, cutscene, pause or on the walk");
                Check(Uses(realTime, "ApplyPermanentBuffsOutOfCombat", "UpkeepKey", "WaitForEndedToggles", "OutOfCombatModeBlock", "IsOrdinarySummon"),
                    "each self buff once a break, ended toggles looked at again, no summons");
                Check(mod.GetTypes().Any(t => t.GetMethod("OnPartyCombatStart", Hidden) != null && Uses(t, "OnPartyCombatStart", "ClearUpkeep")), "a new fight drops what was still waiting");
                Check(mod.GetTypes().Any(t => t.GetMethod("HandleObjectLeaveCombat", Hidden) != null && Uses(t, "HandleObjectLeaveCombat", "IsPlayerCommand")),
                    "the end of a fight cancels the AI's commands only, not an order of the player");
                Check(Uses(typeof(PreBuffController), "IsUp", "get_IsConscious") && Uses(realTime, "ProcessPendingBuffs", "get_IsConscious"),
                    "who is up is asked of the game, not of the hit points (Diehard)");

                // ---- state left behind ----
                Check(Count(engine, "GatherFor", "FriendlyFireVeto") >= 2, "a spot to gather the party that is not taken leaves no friendly-fire veto behind");
                var crit = math.GetField("CritStats", Hidden).FieldType.GetGenericArguments()[0].GetGenericArguments();
                Check(crit.Contains(typeof(UnitEntityData)) && crit.Contains(typeof(ItemEntityWeapon)), "critical ranges are kept per attacker and weapon");
                Check(Uses(engine, "ChooseBlastModes", "CanSwitchOn", "CanSwitchOff"), "another mod's toggle locks hold for the modes of a blast too");
                Check(engine.GetMethod("ForgetOtherGame", Hidden) != null && engine.GetMethods(Hidden | BindingFlags.DeclaredOnly).Any(m => m.Name != "ForgetOtherGame" && Uses(engine, m.Name, "ForgetOtherGame")),
                    "toggles ended by the AI in one game are not switched on in another");

                // ---- log text ----
                var korean = new[] { Of("Main"), typeof(CustomBrainPatch) }.Concat(mod.GetTypes().Where(t => t.Namespace == "CompanionAI_Pathfinder.GameInterface"))
                    .Distinct().SelectMany(Texts).Where(s => s.Any(c => c >= 0xAC00 && c <= 0xD7A3)).ToList();
                Check(korean.Count == 0, $"log texts of the entry points are English ({korean.Count} in Korean)");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V107-REVIEW checks: {checks}, failures: {bad}");
            return lines;
        }

        /// <summary>The literal texts of a type's methods. A byte that only looks like the instruction resolves to nothing or to
        /// another real literal of the same module, which is then checked as well.</summary>
        private static IEnumerable<string> Texts(Type type)
        {
            foreach (var method in type.GetMethods(Hidden | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(Hidden | BindingFlags.DeclaredOnly)))
            {
                byte[] il = null;
                try { il = method.GetMethodBody()?.GetILAsByteArray(); } catch { }
                if (il == null) continue;
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x72 || il[i + 4] != 0x70) continue;
                    string text = null;
                    try { text = type.Module.ResolveString(BitConverter.ToInt32(il, i + 1)); } catch { }
                    if (text == null) continue;
                    yield return text;
                    i += 4;
                }
            }
        }
    }
}
