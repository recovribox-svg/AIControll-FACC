// ★ v1.0.5 review1 (playtest of choices2): a buff's damage bonus on the routine's own hits, teleports against a free walk, and the
// spot-independent reads of a walk's danger - on the compiled routes and an actor-free routine. No Game/Player, unit, context,
// Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;

namespace ProfileAudit
{
    internal static class V105ReviewCheck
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
                lines.Add("V105-REVIEW " + (ok ? "passed: " : "FAILED: ") + why);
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

                // A bite that damage reduction all but absorbs, then two claws of the kind that get through (the played Coloxus).
                var quote = Quote(math, (raw: 10.5f, game: 1f, reduction: 10), (raw: 30f, game: 30f, reduction: 0), (raw: 30f, game: 30f, reduction: 0));
                float hits = (float)math.GetMethod("HitsPerRound", Hidden).Invoke(null, new[] { quote });
                Check(hits > 1.4f && hits < 1.7f,
                    $"three attacks at half chance land {hits:0.##} hits, whatever damage reduction leaves of the first (read as {31f:0} before)");
                var gain = math.GetMethods(Hidden).First(m => m.Name == "PhysicalDamageGain" && m.GetParameters().Length == 3);   // ★ v1.0.6: one by weapon beside it
                float all = (float)gain.Invoke(null, new object[] { quote, 2f, false }), first = (float)gain.Invoke(null, new object[] { quote, 2f, true });
                Check(all > 0f && all <= 2f * hits + 0.01f && first > 0f && first < all,
                    $"+2 damage on them adds {all:0.##} a round, {first:0.##} on the first attack alone");
                var blocked = Quote(math, (raw: 5f, game: 0f, reduction: 15), (raw: 30f, game: 30f, reduction: 0));
                Check(Math.Abs((float)gain.Invoke(null, new object[] { blocked, 2f, true })) < 0.001f,
                    "a bonus that damage reduction still absorbs adds nothing");
                Check((float)gain.Invoke(null, new object[] { quote, -2f, false }) < 0f, "a damage penalty costs");
                Check(Uses(engine, "OffenceOf", "HitsPerRound") && Uses(engine, "AppraiseParts", "PhysicalDamageGain") &&
                      Uses(engine, "SacredWeaponGain", "PhysicalDamageGain"),
                    "buffs and the sacred weapon's dice are priced on them");

                Check(Uses(engine, "AddTeleportApproach", "WalkServesCast"),
                    "no teleport to a casting spot one free walk away while the cast waits for its action");

                Check(Uses(engine, "Threatens", "ThreatReach", "MechanicsDistance", "HasLOS") && Uses(engine, "ThreatReach", "GetThreatHand", "Calculate", "get_CanAct"),
                    "an enemy's threatening hand and concealment are read once a decision, its distance and sight at every spot");
                Check(Uses(danger, "EvaluateEffectDanger", "EvaluateEffectDangerCore") && Uses(danger, "EnteringDangerCore", "EvaluateEffectDanger", "Covers"),
                    "an area's danger to a unit is worked out once a decision, whether a spot is inside it every time");
                Check(Uses(math, "ClearAttackCache", "ClearThreatReads", "ClearDangerReads"), "both are forgotten with a new decision or a state preview");
            }
            catch (Exception ex) { Check(false, ex.ToString().Replace("\n", " ")); }
            failures = bad;
            lines.Insert(0, $"V105-REVIEW checks: {checks}, failures: {bad}");
            return lines;
        }

        /// <summary>A quote over an attack routine with these hits before and after damage reduction, each at 50 %, 20/x2.</summary>
        private static object Quote(Type math, params (float raw, float game, int reduction)[] hits)
        {
            var routineType = math.GetNestedType("AttackRoutine", Hidden);
            var lineType = math.GetNestedType("AttackLine", Hidden);
            var routine = Activator.CreateInstance(routineType, true);
            var list = (IList)routineType.GetField("Lines", Hidden).GetValue(routine);
            for (int i = 0; i < hits.Length; i++)
            {
                var line = Activator.CreateInstance(lineType, true);
                void Set(string name, object value) => lineType.GetField(name, Hidden).SetValue(line, value);
                Set("Index", i); Set("AttackBonus", 10); Set("ArmorClass", 21); Set("RawPerHit", hits[i].raw); Set("GameHit", hits[i].game);
                Set("DamageReduction", hits[i].reduction); Set("ThreatChance", 0.05f); Set("CritMultiplier", 2);
                list.Add(line);
            }
            var quote = new WeaponAttackEstimate { Attacks = hits.Length, FirstHitChance = 0.5f, FirstPerHit = hits[0].game };
            void Put(string name, object value) => typeof(WeaponAttackEstimate).GetField(name, Hidden).SetValue(quote, value);
            Put("RoutineIdentity", routine); Put("RoutineLands", 1f);
            Put("LineHits", hits.Select(h => 0.5f).ToArray()); Put("LineMisses", hits.Select(h => 0.5f).ToArray());
            return quote;
        }
    }
}
