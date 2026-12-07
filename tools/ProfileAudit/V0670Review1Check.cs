using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.70 review1: verifies native contracts and compiled routes for the five v0.6.70 playtest fixes
    /// (projectile cone/line WithAim reuse, Magus toggle guard/invalidation, preflight LastAreaCrossing + detour margin,
    /// DefenceOf spellcaster exclusion, and non-control AreaBuff mobile stay cap).
    /// </summary>
    internal static class V0670Review1Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V0670-REVIEW1 " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            bool Calls(IEnumerable<MemberInfo> members, string name) => members.Any(m => m.Name == name);
            bool MethodCalls(Type owner, string method, string name) =>
                owner != null && owner.GetMethods(all).Where(m => m.Name == method)
                    .Any(m => SaveBoostCheck.ReferencedMembers(m).Any(r => r.Name == name));

            try
            {
                // 1. Native cone/line query context invariance & WithAim reuse
                var deliverType = typeof(AbilityDeliverProjectile);
                string[] coneLineMethods = { "WouldTargetUnitCone", "WouldTargetUnitLine", "CanTargetUnit", "GetProjectileRange" };
                bool contextTargetFree = coneLineMethods.All(name =>
                {
                    var mi = deliverType.GetMethod(name, all);
                    if (mi == null) return false;
                    var refs = SaveBoostCheck.ReferencedMembers(mi).ToList();
                    return !refs.Any(r => r.Name.Contains("MainTarget") || r.Name.Contains("ClickedTarget"));
                });
                var modAsm = typeof(TacticalEngine).Assembly;
                var coneQueryType = modAsm.GetType("CompanionAI_Pathfinder.Tactics.ProjectileCone+Query");
                var lineQueryType = modAsm.GetType("CompanionAI_Pathfinder.Tactics.ProjectileLine+Query");
                Check(contextTargetFree &&
                      coneQueryType?.GetMethods(all).Any(m => m.Name == "WithAim") == true &&
                      lineQueryType?.GetMethods(all).Any(m => m.Name == "WithAim") == true &&
                      MethodCalls(typeof(TacticalEngine), "ConeAimPastAllies", "WithAim") &&
                      MethodCalls(typeof(TacticalEngine), "ScoreAbility", "WithAim"),
                      "native cone/line predicates never read MainTarget/ClickedTarget; WithAim reuses single same-origin context");

                // 2. Magus Spell Combat / Spellstrike lifecycle guard & post-toggle invalidation
                Check(MethodCalls(typeof(TacticalEngine), "AddMagusCastPlansCore", nameof(MagusToggleRules.CanChangeNow)) &&
                      MethodCalls(typeof(TacticalEngine), "ExecuteToggle", "MagusStateChanged") &&
                      !MagusToggleRules.CanChangeNow(true, true, false, false, true) &&
                      MagusToggleRules.CanChangeNow(true, true, true, true, true),
                      "Magus toggle guard blocks unstarted/buffless off-switches and ExecuteToggle checks/invalidates Magus state");

                // 3. Preflight LastAreaCrossing handoff & detour lateral clearance margin
                var preflightBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "PreflightMainCandidates");
                Check(Calls(preflightBody, nameof(CombatMemory.NoteAreaCrossing)) &&
                      Calls(preflightBody, nameof(CommandDispatcher.LastAreaCrossing)) &&
                      MethodCalls(typeof(TacticalEngine), "PlanApproachMiss", nameof(SpotRules.DetourCost)) &&
                      SpotRules.DetourCost(0f, 12f, false) < SpotRules.DetourCost(0f, 4f, true),
                      "PreflightMainCandidates records LastAreaCrossing on area refusals and PlanApproachMiss prefers non-grazing detours");

                // 4. DefenceOf spellcaster threat exclusion
                Check(MethodCalls(typeof(TacticalEngine), "DefenceOf", "AttackThreatShare") &&
                      MethodCalls(typeof(EnemyThreat), "AttackThreatShare", nameof(ValueModel.AttackThreatShare)) &&
                      ValueModel.AttackThreatShare(0f, 35f) == 0f &&
                      ValueModel.AttackThreatShare(20f, 0f) == 1f,
                      "DefenceOf weights weapon threat and attackTop by AttackThreatShare, keeping pure casters out of AC mitigation");

                // 5. Non-control AreaBuff mobile stay cap + Cloudkill still read
                var cloudkill = blueprints.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "Cloudkill");
                var profile = cloudkill != null ? AbilityProfile.Get(cloudkill) : null;
                var areaBuffs = typeof(AbilityProfile).GetField("AreaBuffs", all)?.GetValue(profile) as System.Collections.ICollection;
                Check(MethodCalls(typeof(TacticalEngine), "TryPeriodicDamage", nameof(MovingAreaRules.AreaBuffMobileStay)) &&
                      MethodCalls(typeof(TacticalEngine), "TryPeriodicDamage", nameof(MovingAreaRules.MobileAreaBuffTickWeight)) &&
                      profile != null && areaBuffs?.Count > 0 && profile.ControlStrength == ControlStrength.None &&
                      MovingAreaRules.AreaBuffMobileStay(6f, false, false) == 1f,
                      "non-control AreaBuffs cap mobile ticks via AreaBuffMobileStay/MobileAreaBuffTickWeight while Cloudkill stays read");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V0670-REVIEW1 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
