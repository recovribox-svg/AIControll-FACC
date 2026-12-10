using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.8.0 review2 (review1 playtest): the corrections, on the stock blueprints and the compiled routes.
    /// 1. Area sides by the game's target rule (AreaEffectEntityData.IsSuitableTargetType): an enemy's area that targets only
    ///    its enemies reaches the party; the party's enemy-only areas reach the enemies inside them.
    /// 2. Swarm escape: about to drop at both spots, the danger avoided still separates them (Seelah and Camellia, nauseated
    ///    in a Tick Swarm, stood still and died).
    /// 3. A lingering area valued for the buff it puts on enemies (Cloudkill) is followed until it does; two misses in a
    ///    fight stop that caster casting it.
    /// </summary>
    internal static class V080Review2Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V080-REVIEW2 " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);

            try
            {
                var list = blueprints.ToList();
                var areas = list.OfType<BlueprintAbilityAreaEffect>().ToList();

                // 1. Sides by the native rule.
                var enemyOnly = areas.Where(a => !a.CanTargetAllies && a.AffectEnemies).Select(a => a.name).OrderBy(n => n).ToList();
                var harmBody = Body(typeof(AoeDangerAnalyzer), "IsEffectHarmfulToUnit");
                lines.Add($"V080-REVIEW2 note: {enemyOnly.Count} offensive areas target enemies only, e.g. " +
                          string.Join(", ", enemyOnly.Where(n => n.Contains("Bodak") || n.Contains("Frightful") || n.Contains("Repulsion") ||
                                                                 n.Contains("DeathKnell") || n.Contains("Sithhud")).Take(6)));
                Check(enemyOnly.Count > 0 &&
                      harmBody.Any(m => m.Name == "IsEnemy") && harmBody.Any(m => m.Name == "get_CanTargetEnemies") &&
                      harmBody.Any(m => m.Name == "get_CanTargetAllies") && harmBody.Any(m => m.Name == "LiveAreaAffectsAllies") &&
                      harmBody.Any(m => m.Name == "Neutral") && !harmBody.Any(m => m.Name == "get_IsPlayerFaction"),
                      "IsEffectHarmfulToUnit decides sides as IsSuitableTargetType does (caster.IsEnemy or neutral, then CanTargetEnemies; " +
                      "friends by CanTargetAllies and Selective), no longer by IsPlayerFaction");

                // 2. Saturated swarm escape.
                float seelah = ValueModel.SwarmEscapeGain(1f, 1f, 40f, 0f, 0f, 1f, 300.3f, 98.1f);
                float before = ValueModel.SwarmEscapeGain(1f, 1f, 40f, 0f, 0f, 1f);
                float unsat = ValueModel.SwarmEscapeGain(0.3f, 0.1f, 40f, 0f, 0f, 0.6f, 300f, 100f);
                var swarmBody = Body(typeof(TacticalEngine), "AddOutOfSwarmCandidate");
                Check(before == 0f && Math.Abs(seelah - 40f) < 1e-3f && Math.Abs(unsat - 4.8f) < 1e-4f &&
                      swarmBody.OfType<MethodInfo>().Any(m => m.Name == "SwarmEscapeGain" && m.GetParameters().Length == 8),
                      $"Tick Swarm escape at danger 300.3 -> 98.1, about to drop at both spots: {before:0.#} before, {seelah:0.#} now; " +
                      $"unsaturated drop chances unchanged ({unsat:0.#}); AddOutOfSwarmCandidate passes both dangers");

                // 3. Lingering-area delivery watch.
                var cloudkill = list.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "Cloudkill");
                var profile = cloudkill != null ? AbilityProfile.Get(cloudkill) : null;
                var areaBuffs = profile == null ? null :
                    typeof(AbilityProfile).GetField("AreaBuffs", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(profile) as System.Collections.ICollection;
                bool stockShape = profile != null && areaBuffs != null && areaBuffs.Count > 0 &&
                                  profile.SpawnedAreas.Any(a => a.name == "CloudkillArea") && (profile.HarmfulEffects || profile.DealsDamage);
                bool rules =
                    AreaDeliveryRules.Judge(false, false, 3, 0, 0) == AreaDeliveryRules.Step.Wait &&
                    AreaDeliveryRules.Judge(false, false, 16, 0, 0) == AreaDeliveryRules.Step.Drop &&
                    AreaDeliveryRules.Judge(true, false, 2, 1, 1) == AreaDeliveryRules.Step.Reached &&
                    AreaDeliveryRules.Judge(true, false, 3, 2, 0) == AreaDeliveryRules.Step.Wait &&
                    AreaDeliveryRules.Judge(true, false, 8, 6, 0) == AreaDeliveryRules.Step.Missed &&
                    AreaDeliveryRules.Judge(true, true, 3, 1, 0) == AreaDeliveryRules.Step.Missed;
                var outcome = typeof(CastOutcome);
                bool handlers = typeof(IAreaEffectHandler).IsAssignableFrom(outcome) && typeof(IAreaEffectEnterHandler).IsAssignableFrom(outcome);
                Check(stockShape && rules && handlers &&
                      Body(typeof(TacticalEngine), "Execute").Any(m => m.Name == "BeginArea") &&
                      Body(typeof(TacticalEngine), "SilentlyFailing").Any(m => m.Name == "AreaBlocked") &&
                      Body(outcome, "Settle").Any(m => m.Name == "SettleAreas") &&
                      Body(outcome, "HandleUnitEnterAreaEffect").Any(m => m.Name == "get_SourceAreaEffectId"),
                      "Cloudkill is valued by its area buff; such a cast is followed (spawn, enemy entry with the area's buff) for a round " +
                      "and blocked for the caster after two misses in a fight");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V080-REVIEW2 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
