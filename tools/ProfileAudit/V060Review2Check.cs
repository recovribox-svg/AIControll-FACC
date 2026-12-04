using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.0 review2 (Playtest v0.6.0 diagnosis &amp; fixes): verifies HasHarmfulFactActions against stock harmful and
    /// safe AddFactContextActions buffs, compiled BuffQuality/Toggles/Audit routes, ApproachPruningRules walk bounds
    /// in EvaluateAbility, and per-row swarm tracking in MoverChangedRows/ChangeTouches.
    /// </summary>
    internal static class V060Review2Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V060-REVIEW2 " + (valid ? "passed: " : "FAILED: ") + detail);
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

            var engine = typeof(TacticalEngine);
            var buffs = blueprints.OfType<BlueprintBuff>().ToLookup(b => b.name, StringComparer.Ordinal);
            var hasHarmful = typeof(AbilityProfile).GetMethod("HasHarmfulFactActions", all);
            Check(hasHarmful != null, "AbilityProfile.HasHarmfulFactActions method is present");

            bool ReadHarmful(string buffName, out bool found)
            {
                var buff = buffs[buffName].FirstOrDefault();
                found = buff != null;
                return buff != null && hasHarmful != null && (bool)hasHarmful.Invoke(null, new object[] { buff });
            }

            // --- 1. Stock harmful/kamikaze AddFactContextActions buffs must be flagged ---
            string[] harmfulNames =
            {
                "DretchKamikadzeAcidBuff",
                "DretchKamikadzeDispelBuff",
                "DretchKamikadzeElectricBuff",
                "ModifiedMandragoraSuicideBuff",
                "SarenraeLifeSourceScalemailBuff",
                "NaturesAgonyBuff",
                "InstanRecoveryDamageBuff",
                "DecayingDaggerBuff"
            };
            var badHarmful = new List<string>();
            int harmfulFound = 0;
            foreach (string name in harmfulNames)
            {
                bool flagged = ReadHarmful(name, out bool found);
                if (found) harmfulFound++;
                if (!found || !flagged) badHarmful.Add(name + (found ? "=false" : "=missing"));
            }
            Check(harmfulFound == harmfulNames.Length && badHarmful.Count == 0,
                  $"stock harmful/self-damage AddFactContextActions buffs ({harmfulNames.Length}/{harmfulNames.Length}) flagged" +
                  (badHarmful.Count > 0 ? ": " + string.Join(", ", badHarmful) : ""));

            // --- 2. Stock legitimate helpful AddFactContextActions buffs must NOT be flagged ---
            string[] safeNames =
            {
                "KineticSharpshooterObtainQuiverBuff",
                "AngelPhoenixGiftBuff",
                "ElementalSwarmAirSecondWaveBuff",
                "GatherPowerBuffI",
                "ThirdEyeBuff",
                "ThunderingRageDelayBuff"
            };
            var badSafe = new List<string>();
            int safeFound = 0;
            foreach (string name in safeNames)
            {
                bool flagged = ReadHarmful(name, out bool found);
                if (found) safeFound++;
                if (!found || flagged) badSafe.Add(name + (found ? "=true" : "=missing"));
            }
            Check(safeFound == safeNames.Length && badSafe.Count == 0,
                  $"stock helpful AddFactContextActions buffs ({safeNames.Length}/{safeNames.Length}) preserved" +
                  (badSafe.Count > 0 ? ": " + string.Join(", ", badSafe) : ""));

            // --- 3. Recognized buff with AFCA keeps recognized CombatValue via BuffFallbackQuality ---
            var rage = buffs["StandartRageBuff"].FirstOrDefault();
            var rageAnalysis = rage != null ? CompanionAI_Pathfinder.Analysis.BuffEffectAnalyzer.Analyze(rage) : null;
            float rageQuality = rageAnalysis != null
                ? ValueModel.BuffFallbackQuality(rageAnalysis.Recognized, rageAnalysis.CombatValue, false,
                    rageAnalysis.OnlyUnrecognized, true, false, true)
                : 0f;
            Check(rage != null && rageAnalysis.Recognized && rageQuality > 0f,
                  $"recognized StandartRageBuff keeps quality {rageQuality:0.##} regardless of harmfulFactActions flag");

            // --- 4. Compiled routes: BuffQuality, Toggles, EvaluateAbility 2-pass pruning, Swarm DropModel ---
            Check(Calls(engine, "BuffQuality", "HasHarmfulFactActions") &&
                  Calls(engine, "BuffQuality", "BuffFallbackQuality") &&
                  Calls(engine, "ToggleValue", "HasHarmfulFactActions"),
                  "TacticalEngine.BuffQuality and ToggleValue reject unread buffs with harmful AddFactContextActions");

            Check(Calls(engine, "EvaluateAbility", "CanScoreBeforeApproach") &&
                  Calls(engine, "EvaluateAbility", "ShouldSkipApproach") &&
                  Calls(engine, "EvaluateAbility", "WalkUpperBound") &&
                  Calls(engine, "EvaluateAbility", "ShouldSkipWalkBelowBar") &&
                  Calls(engine, "EvaluateAbility", "CanImproveWalkTargets") &&
                  Calls(engine, "EvaluateAbility", "CompareDeferredWalks"),
                  "TacticalEngine.EvaluateAbility wires upper-bound walk bar and sorted branch-and-bound deferred walks");

            Check(Calls(engine, "MoverChangedRows", "SwarmRowChanged") &&
                  Calls(engine, "ChangeTouches", "SwarmRowTouchesAlly"),
                  "TacticalEngine.MoverChangedRows and ChangeTouches track ordinary area swarms per row via ValueModel");

            lines.Add($"V060-REVIEW2 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
