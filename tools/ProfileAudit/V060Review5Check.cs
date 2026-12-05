using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Utility;
using UnityEngine;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.0 review5 (Playtest v0.6.0 review4 diagnosis &amp; fixes):
    /// verifies permanent debilitating affliction detection on constructed and stock blueprints,
    /// non-summon companion veto &amp; turned-ally stat-damage cost wiring, main-target damage detection
    /// and DamageAimFlag, and FusionDamageMemo wiring in EstimateFusionDamage / ClearEstimateMemo.
    /// </summary>
    internal static class V060Review5Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V060-REVIEW5 " + (valid ? "passed: " : "FAILED: ") + detail);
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

            BlueprintBuffReference BuffRef(BlueprintBuff buff)
            {
                var r = new BlueprintBuffReference();
                typeof(BlueprintReferenceBase).GetProperty("Cached", all).SetValue(r, buff);
                typeof(BlueprintReferenceBase).GetField("deserializedGuid", all)?.SetValue(r, buff.AssetGuid);
                return r;
            }

            BlueprintAbility MakeApplyAbility(string name, BlueprintBuff buff, bool permanent, bool toCaster)
            {
                var apply = new ContextActionApplyBuff
                {
                    Permanent = permanent,
                    ToCaster = toCaster
                };
                typeof(ContextActionApplyBuff).GetField("m_Buff", all).SetValue(apply, BuffRef(buff));
                var run = new AbilityEffectRunAction
                {
                    SavingThrowType = SavingThrowType.Fortitude,
                    Actions = new ActionList { Actions = new GameAction[] { apply } }
                };
                return new BlueprintAbility
                {
                    name = name,
                    AssetGuid = BlueprintGuid.NewGuid(),
                    Range = AbilityRange.Long,
                    CanTargetEnemies = true,
                    CanTargetFriends = !toCaster,
                    ComponentsArray = new BlueprintComponent[] { run }
                };
            }

            try
            {
                // --- 1. Constructed Petrified / round-save / caster / non-permanent checks ---
                var petrifyBuff = new BlueprintBuff
                {
                    name = "V060R5_SyntheticPetrifiedBuff",
                    AssetGuid = BlueprintGuid.NewGuid(),
                    ComponentsArray = new BlueprintComponent[]
                    {
                        new BuffStatusCondition { Condition = UnitCondition.Petrified, SaveEachRound = false }
                    }
                };
                var roundSaveBuff = new BlueprintBuff
                {
                    name = "V060R5_SyntheticRoundSaveBuff",
                    AssetGuid = BlueprintGuid.NewGuid(),
                    ComponentsArray = new BlueprintComponent[]
                    {
                        new BuffStatusCondition { Condition = UnitCondition.Paralyzed, SaveEachRound = true }
                    }
                };

                var synPermPetrify = AbilityProfile.Get(MakeApplyAbility("V060R5_PermPetrify", petrifyBuff, permanent: true, toCaster: false));
                var synRoundSave = AbilityProfile.Get(MakeApplyAbility("V060R5_RoundSave", roundSaveBuff, permanent: true, toCaster: false));
                var synToCaster = AbilityProfile.Get(MakeApplyAbility("V060R5_ToCaster", petrifyBuff, permanent: true, toCaster: true));
                var synTemporary = AbilityProfile.Get(MakeApplyAbility("V060R5_Temporary", petrifyBuff, permanent: false, toCaster: false));

                Check(synPermPetrify.HasPermanentAfflictions &&
                      !synRoundSave.HasPermanentAfflictions &&
                      !synToCaster.HasPermanentAfflictions &&
                      !synTemporary.HasPermanentAfflictions,
                      "constructed checks: permanent non-caster Petrified flagged; SaveEachRound, ToCaster and Permanent=false excluded");

                var spells = blueprints.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
                BlueprintAbility Spell(string name) => spells[name].FirstOrDefault();

                // --- 2. Stock permanent affliction fixtures ---
                string[] permNames = { "BalefulPolymorph", "Insanity", "Blindness", "PrismaticSpray" };
                var permBad = new List<string>();
                int permFound = 0;
                foreach (string name in permNames)
                {
                    var bp = Spell(name);
                    if (bp == null) { permBad.Add(name + "=missing"); continue; }
                    permFound++;
                    if (!AbilityProfile.Get(bp).HasPermanentAfflictions) permBad.Add(name + "=false");
                }
                Check(permFound == permNames.Length && permBad.Count == 0,
                      $"stock permanent affliction spells ({permNames.Length}/{permNames.Length}) flagged" +
                      (permBad.Count > 0 ? ": " + string.Join(", ", permBad) : ""));

                // --- 3. Stock non-permanent / self-ending fixtures ---
                string[] safeNames = { "HoldPerson", "ColorSpray", "Daze", "HideousLaughter", "Haste", "StinkingCloud", "ObsidianFlow" };
                var safeBad = new List<string>();
                int safeFound = 0;
                foreach (string name in safeNames)
                {
                    var bp = Spell(name);
                    if (bp == null) { safeBad.Add(name + "=missing"); continue; }
                    safeFound++;
                    if (AbilityProfile.Get(bp).HasPermanentAfflictions) safeBad.Add(name + "=true");
                }
                Check(safeFound == safeNames.Length && safeBad.Count == 0,
                      $"stock non-permanent/round-save/safe spells ({safeNames.Length}/{safeNames.Length}) unflagged" +
                      (safeBad.Count > 0 ? ": " + string.Join(", ", safeBad) : ""));

                // --- 4. Permanent affliction veto wiring ---
                var engine = typeof(TacticalEngine);
                var watch = typeof(BurstWatch);
                Check(Calls(engine, "ScoreAbility", "get_HasPermanentAfflictions") &&
                      Calls(engine, "ScoreAbility", "AppliesPermanentAffliction") &&
                      Calls(engine, "ScoreAbility", nameof(TurnedAllyRules.VetoPermanentAfflictionOnCompanion)) &&
                      Calls(watch, "Evaluate", "get_HasPermanentAfflictions") &&
                      Calls(watch, "Evaluate", "PermanentAfflictionTo") &&
                      Calls(watch, "PermanentAfflictionTo", "AppliesPermanentAffliction"),
                      "TacticalEngine.ScoreAbility and BurstWatch wire HasPermanentAfflictions, AppliesPermanentAffliction and VetoPermanentAfflictionOnCompanion");

                // --- 5. Turned-ally stat-damage scoring wiring ---
                Check(Calls(engine, "ScoreAbility", nameof(TurnedAllyRules.TurnedAllyStatDamageCost)) &&
                      Calls(engine, "ScoreAbility", nameof(CombatMath.PoisonHpLoss)),
                      "TacticalEngine.ScoreAbility wires PoisonHpLoss and TurnedAllyStatDamageCost");

                // --- 6. Main-target damage detection & DamageAimFlag ---
                var alch = Spell("AlchemistsFireAbility");
                var molten = Spell("MoltenOrb");
                var fireball = Spell("Fireball");
                var runes = Spell("ExplosiveRunes");
                var readsMainProp = typeof(AbilityProfile).GetProperty("DamageReadsMainTarget", all);
                var damageAimMethod = typeof(AbilityProfile).GetMethod("DamageAimFlag", all);
                var aimedAtMethod = typeof(AbilityProfile).GetMethod("AimedAt", all);
                if (alch == null || molten == null || fireball == null || runes == null ||
                    readsMainProp == null || damageAimMethod == null || aimedAtMethod == null)
                {
                    Check(false, "fixtures & members: AlchemistsFireAbility, MoltenOrb, Fireball, ExplosiveRunes, DamageReadsMainTarget, DamageAimFlag, AimedAt present");
                }
                else
                {
                    var alchP = AbilityProfile.Get(alch);
                    var moltenP = AbilityProfile.Get(molten);
                    var fireballP = AbilityProfile.Get(fireball);
                    var runesP = AbilityProfile.Get(runes);
                    bool ReadsMain(AbilityProfile p) => (bool)readsMainProp.GetValue(p);
                    int AimFlag(AbilityProfile p) => (int)damageAimMethod.Invoke(null, new object[] { p, null });
                    int flagFire = AimFlag(fireballP);
                    int flagAlchOutside = AimFlag(alchP);
                    int flagAlchGround;
                    using ((IDisposable)aimedAtMethod.Invoke(null, new object[] { new TargetWrapper(Vector3.zero) }))
                        flagAlchGround = AimFlag(alchP);

                    Check(ReadsMain(alchP) && ReadsMain(moltenP) &&
                          !ReadsMain(fireballP) && !ReadsMain(runesP) &&
                          flagFire == 0 && flagAlchOutside == 2 && flagAlchGround == 1,
                          $"DamageReadsMainTarget & DamageAimFlag: Alch/Molten=true, Fireball/Runes=false, " +
                          $"flags(Fireball={flagFire}, AlchOut={flagAlchOutside}, AlchGround={flagAlchGround})");
                }

                // --- 7. Fusion damage memoization wiring ---
                var math = typeof(CombatMath);
                Check(Calls(math, "EstimateFusionDamage", "FusionDamageMemo") &&
                      Calls(math, "EstimateFusionDamage", "DamageAimFlag") &&
                      Calls(math, "EstimateFusionDamage", "RememberFusion") &&
                      Calls(math, "ClearEstimateMemo", "FusionDamageMemo"),
                      "CombatMath.EstimateFusionDamage and ClearEstimateMemo wire FusionDamageMemo and DamageAimFlag");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V060-REVIEW5 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
