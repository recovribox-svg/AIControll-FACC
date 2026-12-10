using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.9.0 Milestone 4, on the stock blueprints and the compiled routes.
    /// 4.3 Unholy Nimbus: the glow is cast only when every unit on the caster's side the blast could reach is certainly
    /// beyond it when it goes off; the blast is never cast on its own; a second glow is not cast while one lasts.
    /// </summary>
    internal static class V090M4Check
    {
        private const string Cast = "c5b6fdcee6ff4e843a02dabc247210ca";
        private const string Delay = "ec14c8e821c460b42bb925a2320ddf0c";
        private const string Blast = "ba3e6e4f918d15f4b8858758610e0e2e";
        private const string SubtypeDemon = "dc960a234d365cb4f905bdc5937e623a";

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V090-M4 " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);
            bool Calls(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);

            try
            {
                var list = blueprints.ToList();
                T Find<T>(string guid) where T : SimpleBlueprint => list.OfType<T>().FirstOrDefault(b => b.AssetGuid.ToString() == guid);
                var cast = Find<BlueprintAbility>(Cast);
                var delay = Find<BlueprintBuff>(Delay);
                var blast = Find<BlueprintAbility>(Blast);

                // 4.3 (1) The stock shape the engine relies on.
                var castProfile = cast != null ? AbilityProfile.Get(cast) : null;
                var blastProfile = blast != null ? AbilityProfile.Get(blast) : null;
                var around = blast?.GetComponent<AbilityTargetsAround>();
                var condition = typeof(AbilityTargetsAround).GetField("m_Condition", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(around) as Kingmaker.ElementsSystem.ConditionsChecker;
                var notDemon = condition?.Conditions?.OfType<ContextConditionHasFact>()
                    .FirstOrDefault(c => c.Not && c.Fact?.AssetGuid.ToString() == SubtypeDemon);
                Check(castProfile != null && blastProfile != null && delay != null &&
                      SummonEffectsCheck.Property(castProfile, "DelayedControlBurst") == (object)blast &&
                      SummonEffectsCheck.Property(castProfile, "DelayedBurstCarrier") == (object)delay &&
                      Math.Abs(blastProfile.AoERadius - 18.288f) < 0.01f && blastProfile.AoETargets == TargetType.Any &&
                      blastProfile.SelectsAround && notDemon != null,
                      $"Unholy Nimbus: the glow ({cast?.name}) carries {delay?.name}, whose end casts {blast?.name}: " +
                      $"{blastProfile?.AoERadius:F3} m around the caster, targets {blastProfile?.AoETargets}, every non-demon (allies too)");

                // 4.3 (2) What the report and the summon kits show.
                var castRow = cast != null ? Audit.VerdictOf(cast) : null;
                var blastRow = blast != null ? Audit.VerdictOf(blast) : null;
                Check(castRow?.Verdict?.StartsWith("valued: delayed blast", StringComparison.Ordinal) == true &&
                      blastRow?.Verdict == "not offered: expiry payload",
                      $"the glow reads '{castRow?.Verdict}', the blast '{blastRow?.Verdict}' ({blastRow?.Detail})");

                // 4.3 (3) The safe distance: the blast, a round of walking for both, bodies and margin.
                float nalfeshnee = DelayedBurstRules.Travel(40f * 0.3048f / 3f, 1f);   // 40 ft
                float companion = DelayedBurstRules.Travel(30f * 0.3048f / 3f, 1f);    // 30 ft
                float need = DelayedBurstRules.ClearDistance(18.288f, nalfeshnee, companion, 1.5f);
                Check(Math.Abs(nalfeshnee - 24.384f) < 1e-3f && Math.Abs(companion - 18.288f) < 1e-3f &&
                      !DelayedBurstRules.IsClear(30f, need) && !DelayedBurstRules.IsClear(need, need) &&
                      DelayedBurstRules.IsClear(need + 0.5f, need) && !DelayedBurstRules.IsClear(float.NaN, need) &&
                      Math.Abs(DelayedBurstRules.Retention(2, 2) - 0.75f) < 1e-5f,
                      $"a 30 ft companion must be over {need:F1} m from a 40 ft Nalfeshnee (18.3 m blast + 24.4 + 18.3 m of walking " +
                      "+ bodies + margin); enemies that stay count in full, those that may walk out half");

                // 4.3 (4) The compiled routes.
                var engine = typeof(TacticalEngine);
                var evaluate = Body(engine, "EvaluateAbility");
                var delayed = Body(engine, "EvaluateDelayedBurst");
                var clear = Body(engine, "DelayedBurstClear");
                var rules = typeof(DelayedBurstRules);
                Check(Calls(evaluate, engine, "IsExpiryPayload") && Calls(evaluate, engine, "EvaluateDelayedBurst") &&
                      Calls(delayed, engine, "DelayedBurstClear") && Calls(delayed, engine, "CountBlastEnemies") &&
                      Calls(delayed, rules, "Retention") && delayed.Any(m => m.Name == "GetBuff") &&
                      Calls(clear, rules, "ClearDistance") && Calls(clear, rules, "IsClear") &&
                      clear.Any(m => m.Name == "AreaReaches") && clear.Any(m => m.Name == "TurnedAllies") &&
                      clear.Any(m => m.Name == "get_CurrentSpeedMps") && clear.Any(m => m.Name == "get_CombatSpeedMps"),
                      "EvaluateAbility withholds the blast as a payload and routes the glow to EvaluateDelayedBurst: not while the " +
                      "glow lasts, the clear distance for every non-enemy unit the blast's own condition reaches (turned allies too), " +
                      "then the blast's value times the enemies that stay");

                // 4.3 (5) Smite Evil: one buff from two alignment branches is one own-attack mark, a unique mark in a big fight.
                var smite = list.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "SmiteEvilAbility");
                var smiteProfile = smite != null ? AbilityProfile.Get(smite) : null;
                var smiteMark = smiteProfile != null ? SummonEffectsCheck.Property(smiteProfile, "AttackMark") : null;
                bool Field(object o, string name) => o?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) is FieldInfo f &&
                                                       f.GetValue(o) is bool b && b;
                object FieldValue(object o, string name) => o?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(o);
                var smiteRow = smite != null ? Audit.VerdictOf(smite) : null;
                var worth = Body(engine, "OwnAttackMarkWorth");
                Check(smiteProfile != null && smiteProfile.TargetBuffs.Count == 2 && smiteProfile.TargetBuffs.Distinct().Count() == 1 &&
                      smiteMark != null && FieldValue(smiteMark, "Attack") != null && FieldValue(smiteMark, "Damage") != null &&
                      Field(smiteMark, "BypassesReduction") && Field(smiteMark, "Unique") &&
                      smiteRow?.Verdict == "valued: caster weapon mark" &&
                      Calls(worth, engine, "OwnMarkHolder") && Body(engine, "OwnMarkHolder").Any(m => m.Name == "OwnMarkHolders"),
                      $"Smite Evil applies {smiteProfile?.TargetBuffs.FirstOrDefault()?.name} from both alignment branches and reads as an " +
                      $"own-attack mark (attack, damage, DR bypass, unique): '{smiteRow?.Verdict}'; the unique copy's holder is found once " +
                      "per decision, so more than eight enemies no longer zero it");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V090-M4 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
