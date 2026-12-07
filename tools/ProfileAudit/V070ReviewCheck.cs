using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.7.0 review (PRs #142-#146): the review's corrections, on the stock blueprints.
    /// 1. A control or summon "focus" for the build suggestion is a feat the player chose: racial school DC bonuses (Kitsune,
    ///    Gnome Magic) and the Abyssal/Celestial bloodline arcanas no longer make a caster a Controller.
    /// 2. Veil of Heaven's AC and save bonuses need every listed fact on the enemy (the game's *Multiple components).
    /// 3. Fact-gated on-hit damage and melee-only retaliation are scaled in AppraiseParts.
    /// </summary>
    internal static class V070ReviewCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V070-REVIEW " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            try
            {
                var list = blueprints.ToList();
                var byName = new Dictionary<string, SimpleBlueprint>();
                foreach (var bp in list) if (bp?.name != null && !byName.ContainsKey(bp.name)) byName[bp.name] = bp;
                T Get<T>(string name) where T : SimpleBlueprint => byName.TryGetValue(name, out var bp) ? bp as T : null;

                // 1. Chosen-feat focus.
                var suggested = typeof(TacticalEngine).Assembly.GetType("CompanionAI_Pathfinder.Settings.SuggestedSettings");
                var chosen = suggested?.GetMethod("IsChosenFeat", all);
                bool Chosen(string name)
                {
                    var bp = Get<BlueprintFeature>(name);
                    return bp != null && chosen != null && (bool)chosen.Invoke(null, new object[] { bp });
                }
                var racial = new[] { "KitsuneMagic", "GnomeMagic", "BloodlineAbyssalArcana", "BloodlineCelestialArcana" };
                var feats = new[] { "AugmentSummoning", "AscendantSummonsCaster", "SpellFocus" };
                // Racial features are outside the class/feat exports; the bloodline arcanas and the feats must be loaded.
                var racialHere = racial.Where(n => Get<BlueprintFeature>(n) != null).ToList();
                var featsHere = feats.Where(n => Get<BlueprintFeature>(n) != null).ToList();
                Check(chosen != null && racialHere.Contains("BloodlineAbyssalArcana") && featsHere.Contains("AugmentSummoning") &&
                      racialHere.All(n => !Chosen(n)) && featsHere.All(Chosen),
                      $"focus feats are chosen feats only: {string.Join(", ", featsHere)} count; {string.Join(", ", racialHere)} do not");

                // 2. Veil of Heaven: every fact (outsider and evil subtype).
                var veil = Get<BlueprintBuff>("VeilOfHeavenBuff");
                var parts = veil != null ? BuffPartsReader.Read(veil).Parts : new List<BuffPart>();
                var gated = parts.Where(p => p.FactConditions != null && p.FactConditions.Length == 2).ToList();
                Check(veil != null && gated.Count == 2 && gated.All(p => p.FactsAll) &&
                      gated.Any(p => p.Kind == BuffPartKind.ArmorClass) && gated.Any(p => p.Kind == BuffPartKind.Saves),
                      $"VeilOfHeavenBuff AC and saves need all of [{string.Join(", ", gated.FirstOrDefault()?.FactConditions?.Select(f => f?.name) ?? new string[0])}]");
                var single = Get<BlueprintBuff>("VeilOfPositiveEnergyBuff");
                var singleParts = single != null ? BuffPartsReader.Read(single).Parts.Where(p => p.FactConditions != null).ToList() : new List<BuffPart>();
                Check(single == null || singleParts.All(p => !p.FactsAll),
                      $"single-fact bonuses keep the any-fact test ({singleParts.Count} parts on VeilOfPositiveEnergyBuff)");

                // 3. Routes.
                var appraise = BuffSuppressCheck.BodyWithLambdas(typeof(TacticalEngine), "AppraiseParts").ToList();
                var matches = typeof(TacticalEngine).GetMethod("EnemyMatchesFact", all);
                Check(matches != null && matches.GetParameters().Length == 2 &&
                      SaveBoostCheck.ReferencedMembers(matches).Any(m => m.Name == nameof(BuffPart.FactsAll)) &&
                      appraise.Any(m => m.Name == nameof(BuffPart.RetaliationOnlyMelee)) &&
                      appraise.Any(m => m.Name == "AttackQuote"),
                      "EnemyMatchesFact reads FactsAll; AppraiseParts drops melee-only retaliation against a ranged attacker");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V070-REVIEW {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
