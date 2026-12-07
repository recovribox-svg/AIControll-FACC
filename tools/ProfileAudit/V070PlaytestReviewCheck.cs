using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.7.0 review2: verifies native contracts and compiled routes for the four v0.7.0 review1 playtest fixes
    /// (zero-chance UMD scroll pricing, Coup de Grace crit-immune/incorporeal/single-DR pricing, Shadow buff disbelief
    /// and melee-only retaliation separation, and clear-sight MoveFirst guard without 0.0 m loops).
    /// </summary>
    internal static class V070PlaytestReviewCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V070-PLAYTEST-REVIEW1 " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            bool MethodCalls(Type owner, string method, string name) =>
                owner != null && owner.GetMethods(all).Where(m => m.Name == method)
                    .Any(m => SaveBoostCheck.ReferencedMembers(m).Any(r => r.Name == name));

            try
            {
                var list = blueprints.ToList();
                var byName = new Dictionary<string, SimpleBlueprint>();
                foreach (var bp in list) if (bp?.name != null && !byName.ContainsKey(bp.name)) byName[bp.name] = bp;
                T Get<T>(string name) where T : SimpleBlueprint => byName.TryGetValue(name, out var bp) ? bp as T : null;

                // 1. UMD native route + pure math (no natural-20 floor).
                Check(MethodCalls(typeof(CombatMath), nameof(CombatMath.UseMagicDeviceChance), "AdjustDCByDifficulty") &&
                      MethodCalls(typeof(CombatMath), nameof(CombatMath.UseMagicDeviceChance), "FoolMagicFeature") &&
                      MethodCalls(typeof(CombatMath), nameof(CombatMath.UseMagicDeviceChance), "SkillPersuasion") &&
                      MethodCalls(typeof(CombatMath), nameof(CombatMath.UseMagicDeviceChance), nameof(ValueModel.SkillCheckChance)) &&
                      ValueModel.SkillCheckChance(9, 37) == 0f &&
                      Math.Abs(ValueModel.SkillCheckChance(17, 37) - 0.05f) < 1e-5f,
                      "UseMagicDeviceChance applies difficulty DC, FoolMagicFeature/Persuasion, and SkillCheckChance (no nat-20 floor)");

                // 2. Coup de Grace crit-immunity, incorporeal, and single-DR pricing.
                ValueModel.CoupDeGraceEstimate(0f, 10f, 0f, true, 10f, 3, 2, 5f, true, true, false, 75f, 7, out float incDmg, out float incKill);
                ValueModel.CoupDeGraceEstimate(6f, 10f, 1f, true, 10f, 3, 2, 4f, false, false, false, 100f, 10, out float singleDrDmg, out _);
                Check(MethodCalls(typeof(CombatMath), nameof(CombatMath.EstimateCoupDeGrace), "ReadHitOnTarget") &&
                      MethodCalls(typeof(CombatMath), nameof(CombatMath.EstimateCoupDeGrace), "ImmuneToPrecision") &&
                      MethodCalls(typeof(CombatMath), nameof(CombatMath.EstimateCoupDeGrace), nameof(ValueModel.CoupDeGraceEstimate)) &&
                      incDmg == 0f && Math.Abs(incKill - 0.10f) < 1e-5f && Math.Abs(singleDrDmg - 33f) < 1e-4f,
                      "EstimateCoupDeGrace uses ReadHitOnTarget, ImmuneToPrecision, and CoupDeGraceEstimate");

                // 3. Shadow buff disbelief + melee-only retaliation separation + RetaliationValue bounds.
                var scoreBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "ScoreAbility").ToList();
                var retalDmgBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "EstimateRetaliationDamage").ToList();
                var defenceBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "DefenceOf").ToList();
                Check(scoreBody.Any(m => m.Name == nameof(CombatMath.ShadowShare)) &&
                      retalDmgBody.Any(m => m.Name == "AfterTargetReduction") &&
                      retalDmgBody.Any(m => m.Name == nameof(CombatMath.ShadowShare)) &&
                      defenceBody.Any(m => m.Name == "MeleeAttackIncoming") &&
                      defenceBody.Any(m => m.Name == "MeleeAttacker") &&
                      Math.Abs(ItemReadingRules.RetaliationValue(3f, 15f, 12.5f, 5f) - 9.375f) < 1e-5f &&
                      ItemReadingRules.RetaliationValue(20f, 0f, 12.5f, 5f) == 0f,
                      "buff loop and retaliation apply ShadowShare, AfterTargetReduction, melee-only threat, and no 0.5-hit floor");

                // 4. Stock melee-only retaliation blueprints read with RetaliationOnlyMelee.
                var dawn = Get<BlueprintBuff>("ShieldOfDawnBuff");
                var vamp = Get<BlueprintBuff>("VampiricShadowShieldBuff");
                bool dawnOk = dawn != null && BuffPartsReader.Read(dawn).Parts.Any(p => p.Kind == BuffPartKind.Retaliation && p.RetaliationOnlyMelee);
                bool vampOk = vamp != null && BuffPartsReader.Read(vamp).Parts.Any(p => p.Kind == BuffPartKind.Retaliation && p.RetaliationOnlyMelee);
                Check(dawnOk && vampOk,
                      "ShieldOfDawnBuff and VampiricShadowShieldBuff read with RetaliationOnlyMelee == true");

                // 5. Clear-sight & MoveFirst guard routes.
                var evalBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "EvaluateAbility").ToList();
                var resolveBody = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "ResolveAbilityApproach").ToList();
                Check(evalBody.Any(m => m.Name == "ResolveAbilityApproach") &&
                      evalBody.Any(m => m.Name == nameof(ClearSightStepRules.IsEffectiveMoveFirst)) &&
                      resolveBody.Any(m => m.Name == nameof(ClearSightStepRules.NeedsAbilitySightSpot)) &&
                      resolveBody.Any(m => m.Name == "CachedSightSpot") &&
                      !ClearSightStepRules.IsEffectiveMoveFirst(0.25f, 0.3f) &&
                      ClearSightStepRules.IsEffectiveMoveFirst(0.25f, 0.1f) &&
                      ClearSightStepRules.NeedsAbilitySightSpot(false, true, 4f, 9f, 0f, 0.3f),
                      "EvaluateAbility routes through ResolveAbilityApproach and IsEffectiveMoveFirst to prevent 0.0 m loops");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V070-PLAYTEST-REVIEW1 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
