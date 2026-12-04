using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Controllers.Combat;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Parts;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.0 review3 (Playtest v0.6.0 review2 diagnosis &amp; fixes): verifies non-enemy stale-engagement cleanup
    /// on faction change and AoO gating, aim-free condition-checker caching and ConditionContext reuse, shared SR
    /// context and zero-immunity fast-path, and ProjectileCone horizontal distance pre-check.
    /// </summary>
    internal static class V060Review3Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V060-REVIEW3 " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            IEnumerable<MemberInfo> Members(Type owner, string method)
            {
                if (owner == null) yield break;
                string tag = "<" + method + ">";
                foreach (var m in owner.GetMethods(all).Where(m => m.Name == method || m.Name.Contains(tag)))
                    foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                foreach (var nested in owner.GetNestedTypes(all))
                {
                    if (nested.Name.StartsWith(tag, StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                    else if (nested.Name.StartsWith("<>c", StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all).Where(m => m.Name.Contains(tag)))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                }
            }
            bool Calls(Type owner, string method, string name) => Members(owner, method).Any(member => member.Name == name);

            // --- 1. Pure rule ---
            Check(TurnedAllyRules.SkipNonEnemyOpportunityAttack(false) &&
                  !TurnedAllyRules.SkipNonEnemyOpportunityAttack(true),
                  "TurnedAllyRules.SkipNonEnemyOpportunityAttack skips non-enemies and allows real enemies");

            // --- 2. Native contracts ---
            var handleFactionChanged = typeof(IUnitFactionHandler).GetMethod(nameof(IUnitFactionHandler.HandleFactionChanged), new[] { typeof(UnitEntityData) });
            var disengage = typeof(UnitCombatState).GetMethod(nameof(UnitCombatState.Disengage), new[] { typeof(UnitEntityData) });
            var engagedUnits = typeof(UnitCombatState).GetProperty(nameof(UnitCombatState.EngagedUnits));
            var engagedBy = typeof(UnitCombatState).GetProperty(nameof(UnitCombatState.EngagedBy));
            var srImmunities = typeof(UnitPartSpellResistance).GetProperty(nameof(UnitPartSpellResistance.Immunities));
            Check(handleFactionChanged != null && disengage != null && engagedUnits != null && engagedBy != null && srImmunities != null,
                  "native contracts: IUnitFactionHandler.HandleFactionChanged, UnitCombatState.{Disengage,EngagedUnits,EngagedBy}, UnitPartSpellResistance.Immunities");

            // --- 3. Engagement cleanup & non-enemy AoO route ---
            var eventHandler = typeof(CombatEventHandler);
            var aooPatch = typeof(TurnedAllyOpportunityAttackPatch);
            Check(typeof(IUnitFactionHandler).IsAssignableFrom(eventHandler) &&
                  Calls(eventHandler, nameof(CombatEventHandler.HandleFactionChanged), "ClearStaleNonEnemyEngagements") &&
                  Calls(aooPatch, "ClearStaleNonEnemyEngagements", nameof(UnitCombatState.Disengage)) &&
                  Calls(aooPatch, "ClearStaleNonEnemyEngagements", nameof(UnitEntityData.IsEnemy)) &&
                  Calls(aooPatch, nameof(TurnedAllyOpportunityAttackPatch.Prefix), nameof(TurnedAllyRules.SkipNonEnemyOpportunityAttack)) &&
                  Calls(aooPatch, nameof(TurnedAllyOpportunityAttackPatch.Prefix), nameof(UnitEntityData.IsEnemy)),
                  "CombatEventHandler clears stale non-enemy engagements via Disengage and TurnedAllyOpportunityAttackPatch skips non-enemy AoOs");

            // --- 4. Condition checker aim-free key & shared ConditionContext route ---
            var profile = typeof(AbilityProfile);
            Check(Calls(profile, "CheckFor", "CheckerReadsMainTarget") &&
                  Calls(profile, "CheckFor", "CheckerHasSharedHitDice") &&
                  Calls(profile, "CheckFor", "ConditionContext") &&
                  Calls(profile, nameof(AbilityProfile.ClearConditionCache), "ConditionContexts"),
                  "AbilityProfile.CheckFor uses CheckerReadsMainTarget/CheckerHasSharedHitDice with ConditionContext, cleared in ClearConditionCache");

            // --- 5. Stock blueprint fixtures for CheckerReadsMainTarget ---
            var abilities = blueprints.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
            var readsMainTargetMethod = profile.GetMethod("CheckerReadsMainTarget", all);
            bool ReadsMainTarget(ConditionsChecker c) =>
                readsMainTargetMethod != null && (bool)readsMainTargetMethod.Invoke(null, new object[] { c });

            var guardsField = profile.GetField("m_Guards", BindingFlags.NonPublic | BindingFlags.Instance);
            var buffGuardsField = profile.GetField("m_BuffGuards", BindingFlags.NonPublic | BindingFlags.Instance);
            IEnumerable<ConditionsChecker> GuardCheckers(BlueprintAbility bp)
            {
                var p = AbilityProfile.Get(bp);
                if (p == null) yield break;
                IEnumerable<ConditionsChecker> ReadArray(Array arr)
                {
                    foreach (var guard in arr)
                    {
                        var prop = guard.GetType().GetProperty("Checker", all) ?? (MemberInfo)guard.GetType().GetField("Checker", all);
                        ConditionsChecker chk = prop is PropertyInfo pi
                            ? pi.GetValue(guard) as ConditionsChecker
                            : ((FieldInfo)prop)?.GetValue(guard) as ConditionsChecker;
                        if (chk != null) yield return chk;
                    }
                }
                if (guardsField?.GetValue(p) is System.Collections.IDictionary map)
                    foreach (var vals in map.Values)
                        if (vals is Array arr)
                            foreach (var chk in ReadArray(arr)) yield return chk;
                if (buffGuardsField?.GetValue(p) is System.Collections.IDictionary buffMap)
                    foreach (var listObj in buffMap.Values)
                        if (listObj is System.Collections.IEnumerable list)
                            foreach (var arrObj in list)
                                if (arrObj is Array arr)
                                    foreach (var chk in ReadArray(arr)) yield return chk;
            }

            var colorSpray = abilities["ColorSpray"].FirstOrDefault();
            var alchFire = abilities["AlchemistsFireAbility"].FirstOrDefault();
            var nonMainCheckers = colorSpray != null ? GuardCheckers(colorSpray).ToList() : new List<ConditionsChecker>();
            var mainCheckers = alchFire != null ? GuardCheckers(alchFire).ToList() : new List<ConditionsChecker>();
            Check(colorSpray != null && nonMainCheckers.Count > 0 && nonMainCheckers.All(c => !ReadsMainTarget(c)) &&
                  alchFire != null && mainCheckers.Count > 0 && mainCheckers.Any(ReadsMainTarget),
                  "stock fixtures: ColorSpray checkers ignore MainTarget while AlchemistsFireAbility triggers CheckerReadsMainTarget");

            // --- 6. Shared SR context & zero-immunity fast-path route ---
            var hc = typeof(HitChanceCalculator);
            var math = typeof(CombatMath);
            Check(Calls(hc, nameof(HitChanceCalculator.CalculateSpellResistance), "SrContext") &&
                  Calls(hc, nameof(HitChanceCalculator.CalculateSpellResistance), "get_Immunities") &&
                  Calls(math, "ClearCombatCaches", "SrContexts") &&
                  Calls(math, "InfusionStateChanged", "SrContexts"),
                  "HitChanceCalculator.CalculateSpellResistance fast-paths zero-immunity non-SR checks and shares CombatMath.SrContext (cleared on combat/infusion reset)");

            // --- 7. ProjectileCone horizontal distance pre-check ---
            var coneQuery = typeof(CombatMath).Assembly.GetType("CompanionAI_Pathfinder.Tactics.ProjectileCone+Query", false);
            Check(coneQuery != null && Calls(coneQuery, "Reaches", "HorizontalDistance"),
                  "ProjectileCone.Query.Reaches guards native sight raycast with HorizontalDistance pre-check");

            lines.Add($"V060-REVIEW3 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
