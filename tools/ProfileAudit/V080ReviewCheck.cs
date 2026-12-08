using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Enums.Damage;
using Kingmaker.UnitLogic.FactLogic;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.8.0 review (PRs #147-#150): the review's corrections, on the stock blueprints and the compiled routes.
    /// 1. The incorporeal subtype strips criticals by GhostCriticalAndPrecisionImmunity (never AddImmunityToCriticalHits), and
    ///    a ghost touch weapon carries a WeaponReality(Ghost) enchantment: the hit reading now reads both.
    /// 2. Undead and constructs carry no critical-hit or precision immunity in this game.
    /// 3. Coup de Grace: sneak attack counts on a crit-immune target that is not precision-immune.
    /// 4. The combat resurrection switch covers resurrection spells; it is read before the item switches.
    /// </summary>
    internal static class V080ReviewCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V080-REVIEW " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);

            try
            {
                var list = blueprints.ToList();
                var byName = new Dictionary<string, SimpleBlueprint>();
                foreach (var bp in list) if (bp?.name != null && !byName.ContainsKey(bp.name)) byName[bp.name] = bp;
                T Get<T>(string name) where T : SimpleBlueprint => byName.TryGetValue(name, out var bp) ? bp as T : null;

                // 1. Incorporeal and ghost touch, as the hit reading uses them.
                var incorporeal = Get<BlueprintFeature>("Incorporeal");
                var ghostTouch = Get<BlueprintWeaponEnchantment>("GhostTouch");
                bool incorporealShape = incorporeal != null &&
                    incorporeal.ComponentsArray.Any(c => c is GhostCriticalAndPrecisionImmunity) &&
                    !incorporeal.ComponentsArray.Any(c => c is AddImmunityToCriticalHits);
                bool ghostShape = ghostTouch != null &&
                    ghostTouch.ComponentsArray.OfType<Kingmaker.Designers.Mechanics.Facts.WeaponReality>()
                        .Any(r => (r.Reality & DamageRealityType.Ghost) != 0);
                var readBody = Body(typeof(CombatMath), "ReadHitOnTarget");
                var fakeBody = Body(typeof(CombatMath), "FakeWeaponDamage");
                Check(incorporealShape && ghostShape &&
                      readBody.Any(m => m.Name == "GhostStripsCriticals") && readBody.Any(m => m.Name == "WeaponRealityOf") &&
                      fakeBody.Any(m => m.Name == "set_Reality"),
                      "Incorporeal strips criticals by GhostCriticalAndPrecisionImmunity, GhostTouch adds WeaponReality(Ghost); " +
                      "ReadHitOnTarget reads both and the fake weapon damage carries the weapon's reality");

                // 2. Undead and constructs: no critical or precision immunity (their immunity features, one AddFacts level deep).
                bool Grants(BlueprintUnitFact fact, int depth)
                {
                    if (fact?.ComponentsArray == null || depth > 2) return false;
                    foreach (var c in fact.ComponentsArray)
                    {
                        if (c is AddImmunityToCriticalHits || c is AddImmunityToPrecisionDamage) return true;
                        if (c is AddFacts add && add.Facts.Any(f => Grants(f, depth + 1))) return true;
                    }
                    return false;
                }
                var immunities = new[] { "UndeadImmunities", "ConstructImmunities" }
                    .Select(n => Get<BlueprintFeature>(n)).Where(f => f != null).ToList();
                if (immunities.Count == 0)
                    lines.Add("V080-REVIEW note: UndeadImmunities/ConstructImmunities not in the loaded blueprints; check 2 reads the routes only");
                var cdgBody = Body(typeof(CombatMath), "EstimateCoupDeGrace");
                Check(immunities.All(f => !Grants(f, 0)) &&
                      cdgBody.Any(m => m.Name == "CritImmuneByFacts") && cdgBody.Any(m => m.Name == "ImmuneToPrecision") &&
                      cdgBody.OfType<MethodInfo>().Any(m => m.Name == "ImmuneToPrecision" && m.GetParameters().Length == 2),
                      $"{string.Join(" and ", immunities.Select(f => f.name))} grant no critical or precision immunity; " +
                      "Coup de Grace reads crit immunity from the hit and precision immunity by weapon");

                // 3. Sneak attack apart from the critical.
                ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 0f, true, false, false, 100f, 10, out float critOnly, out _);
                ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 0f, true, true, false, 100f, 10, out float bothImmune, out _);
                ValueModel.CoupDeGraceEstimate(0f, 0f, 1f, false, 10f, 3, 2, 0f, true, false, false, 100f, 10, out float unread, out _);
                Check(Math.Abs(critOnly - 13f) < 1e-4f && Math.Abs(bothImmune - 6f) < 1e-4f && Math.Abs(unread - 17f) < 1e-4f,
                      $"crit-immune, not precision-immune: hit 6 + sneak 7 = {critOnly:0.#}; both immune {bothImmune:0.#}; unread hit {unread:0.#}");

                // 4. The resurrection switch is read in the consumable policy (spells and items alike).
                var policyBody = Body(typeof(ConsumablePolicy), "IsAllowed");
                Check(policyBody.Any(m => m.Name == "get_UseResurrectionItems") && policyBody.Any(m => m.Name == "get_IsResurrection"),
                      "ConsumablePolicy.IsAllowed reads IsResurrection and the resurrection switch before the item switches");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V080-REVIEW {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
