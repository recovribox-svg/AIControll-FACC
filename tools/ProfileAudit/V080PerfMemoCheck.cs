using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.8.0 Slice 3.2: verifies HasTargetRestrictions on stock summon/restricted blueprints,
    /// IProjectileArea.FootprintKey / SparesAllies contracts, compiled IL memoization/tiering routes
    /// (preserving WithAim and SummonWorth direct calls), and zero-allocation warm DecisionMemoRules checks.
    /// </summary>
    internal static class V080PerfMemoCheck
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float WarmPass(SummonSiblingInput[] scratch, int seed)
        {
            int bits = DecisionMemoRules.CanonicalFloatBits((seed & 1) == 0 ? 0f : -0f);
            var fp1 = new ProjectileFootprintKey((seed & 2) == 0, (seed & 4) == 0, 1.2f, 0f, -3.4f, 0.6f, 0.8f, 18f, 0.75f);
            var fp2 = new ProjectileFootprintKey((seed & 2) == 0, (seed & 4) == 0, 1.2f, -0f, -3.4f, 0.6f, 0.8f, 18f, 0.75f);
            var tk = new SummonTierKey(1, 0, 4, 18, bits, 0, 1, 2, 3, DecisionMemoRules.FlagPointSummon);
            int h = fp1.GetHashCode() ^ fp2.GetHashCode() ^ tk.GetHashCode();
            DecisionMemoRules.SelectTierWinners(scratch, scratch.Length, out int p, out int f);
            float raw = DecisionMemoRules.SummonRawValue(18f, 1f, (seed & 1) == 0, 0.8f, 0.9f, 1.1f);
            float scored = DecisionMemoRules.ApplyAffinePostScore(raw, 0.9f, 0.1f, 0.5f, 0.95f);
            return scored + p + f + (fp1.Equals(fp2) ? 1f : 0f) + (h & 1);
        }

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            var lines = new List<string>();
            int failed = 0;
            void Check(bool valid, string detail)
            {
                if (!valid) failed++;
                lines.Add("V080-PERF-MEMO " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            try
            {
                var abilities = loaded.OfType<BlueprintAbility>().ToList();
                var spawnActionsField = typeof(AbilityProfile).GetField("SpawnActions", All);
                string[] summonNames = { "SummonMonsterISingle", "SummonMonsterIISingle", "SummonNaturesAllyI", "AnimateDead" };
                bool summonsOk = true;
                int checkedSummons = 0;
                foreach (var name in summonNames)
                {
                    var bp = abilities.FirstOrDefault(a => a.name == name);
                    if (bp == null) { summonsOk = false; break; }
                    var p = AbilityProfile.Get(bp);
                    var spawnActions = p != null ? spawnActionsField?.GetValue(p) as System.Collections.ICollection : null;
                    if (p == null || !p.Summons || spawnActions == null || spawnActions.Count == 0 || p.HasTargetRestrictions)
                    {
                        summonsOk = false;
                        break;
                    }
                    checkedSummons++;
                }
                var restrictedBp = abilities.FirstOrDefault(a => a.AssetGuid.ToString() == "97a23111df7547fd8f6417f9ba9b9775")
                                   ?? abilities.FirstOrDefault(a => a.TargetRestrictions != null && a.TargetRestrictions.Length > 0);
                var restrictedProfile = restrictedBp != null ? AbilityProfile.Get(restrictedBp) : null;
                Check(summonsOk && checkedSummons == summonNames.Length && restrictedProfile != null && restrictedProfile.HasTargetRestrictions,
                    $"Stock blueprints: {checkedSummons}/4 summon blueprints read without TargetRestrictions and restricted blueprint ({restrictedBp?.name ?? "none"}) flags HasTargetRestrictions=true");

                var engine = typeof(TacticalEngine);
                var asm = engine.Assembly;
                var iArea = asm.GetType("CompanionAI_Pathfinder.Tactics.IProjectileArea");
                var projArea = asm.GetType("CompanionAI_Pathfinder.Tactics.ProjectileArea");
                var coneQuery = asm.GetType("CompanionAI_Pathfinder.Tactics.ProjectileCone+Query");
                var lineQuery = asm.GetType("CompanionAI_Pathfinder.Tactics.ProjectileLine+Query");

                Check(iArea?.GetProperty("FootprintKey", All)?.PropertyType == typeof(ProjectileFootprintKey) &&
                      projArea?.GetMethod("SparesAllies", All) != null &&
                      coneQuery?.GetProperty("FootprintKey", All)?.PropertyType == typeof(ProjectileFootprintKey) &&
                      lineQuery?.GetProperty("FootprintKey", All)?.PropertyType == typeof(ProjectileFootprintKey) &&
                      coneQuery.GetMethods(All).Any(m => m.Name == "WithAim") &&
                      lineQuery.GetMethods(All).Any(m => m.Name == "WithAim"),
                    "Projectile contract: IProjectileArea/Cone/Line expose FootprintKey, ProjectileArea exposes SparesAllies, and WithAim remains intact");

                bool Calls(Type t, string method, string targetName) =>
                    BuffSuppressCheck.BodyWithLambdas(t, method).Any(m => m.Name == targetName);

                Check(Calls(engine, "Decide", "ClearDecisionMemos") &&
                      Calls(engine, "ScoreAbility", "TryGetProjectileFootprint") &&
                      Calls(engine, "ScoreAbility", "WithAim") &&
                      Calls(engine, "ConeAimPastAllies", "TryGetProjectileFootprint") &&
                      Calls(engine, "ConeAimPastAllies", "WithAim") &&
                      Calls(engine, "SummonPoint", nameof(DecisionMemoRules.CanonicalFloatBits)) &&
                      Calls(engine, "SummonPoint", "EnsureSummonStats") &&
                      Calls(engine, "SummonWorth", "EnsureSummonStats") &&
                      Calls(engine, "AddAbilityCandidates", "IsPureSummonForTiering") &&
                      Calls(engine, "AddAbilityCandidates", "EvaluatePureSummonTiers") &&
                      Calls(engine, "EvaluatePureSummonTiers", nameof(DecisionMemoRules.SelectTierWinners)) &&
                      Calls(engine, "EvaluatePureSummonTiers", nameof(DecisionMemoRules.ApplyAffinePostScore)) &&
                      Calls(engine, "ScoreAbility", "SummonWorth") &&
                      Calls(engine, "ScoreAbility", nameof(DecisionMemoRules.SummonRawValue)),
                    "IL routes: Decide clears memos, ScoreAbility/ConeAimPastAllies share TryGetProjectileFootprint + WithAim, SummonPoint/SummonWorth use EnsureSummonStats, and tier pre-ranking routes SelectTierWinners/ApplyAffinePostScore cleanly");

                var scratch = new[]
                {
                    new SummonSiblingInput(0, 18f, hasLegalAim: true, blocked: true),
                    new SummonSiblingInput(1, 14f, hasLegalAim: true, blocked: false),
                    new SummonSiblingInput(2, 22f, hasLegalAim: true, blocked: false),
                    new SummonSiblingInput(3, 5f, hasLegalAim: false, blocked: false),
                };
                DecisionMemoRules.SelectTierWinners(scratch, scratch.Length, out int primary, out int fallback);
                float rawDretch = DecisionMemoRules.SummonRawValue(24f, 0.5f, true, 0.75f, 0.9f, 1.1f);
                float finalDretch = DecisionMemoRules.ApplyAffinePostScore(rawDretch, 0.85f, 0.1f, 1.25f, 0.95f);
                float expectedFinal = (rawDretch * 0.85f - (rawDretch * 0.85f * 0.1f + 1.25f)) * 0.95f;
                var coneKey1 = new ProjectileFootprintKey(false, false, 1f, 0f, 2f, 0.6f, 0.8f, 9f, 0.5f);
                var coneKey2 = new ProjectileFootprintKey(false, false, 1f, -0f, 2f, 0.6f, 0.8f, 9f, 3.0f);

                bool mathOk = primary == 2 && fallback == 1 &&
                              DecisionMemoRules.CanonicalFloatBits(0f) == DecisionMemoRules.CanonicalFloatBits(-0f) &&
                              coneKey1.Equals(coneKey2) && coneKey1.GetHashCode() == coneKey2.GetHashCode() &&
                              Math.Abs(finalDretch - expectedFinal) < 1e-4f;

                float sink = 0f;
                for (int i = 0; i < 64; i++) sink += WarmPass(scratch, i);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) sink += WarmPass(scratch, i);
                long alloc = GC.GetAllocatedBytesForCurrentThread() - before;

                Check(mathOk && alloc == 0L && sink > 0f,
                    $"Value & allocation: DecisionMemoRules contracts hold (primary={primary}, fallback={fallback}) and 10,000 warm calls allocated {alloc} bytes");
            }
            catch (Exception ex)
            {
                Check(false, $"unexpected exception: {ex.GetType().Name}: {ex.Message}");
            }

            failures = failed;
            return lines;
        }
    }
}
