using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.70 (Claude, author question on PR #137): the companion veto holds only debilitating buffs that outlast the fight.
    /// One that ends with the fight (CombatStateTrigger end-of-combat self-removal, an out-of-combat NewRound self-removal) or
    /// on any heal (RemovedByHeal) is ordinary control; RemoveWhenCombatEnded follows the game's difficulty option.
    /// </summary>
    internal static class V0670AfflictionCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V0670-AFFLICTION " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            bool Calls(Type owner, string method, string name) =>
                owner != null && owner.GetMethods(all).Where(m => m.Name == method)
                    .Any(m => SaveBoostCheck.ReferencedMembers(m).Any(r => r.Name == name));
            var lastingOf = typeof(AbilityProfile).GetMethod("PermanentAfflictionLasting", all);
            AfflictionLasting Lasting(BlueprintBuff buff) => (AfflictionLasting)lastingOf.Invoke(null, new object[] { buff });

            BlueprintBuffReference BuffRef(BlueprintBuff buff)
            {
                var r = new BlueprintBuffReference();
                typeof(BlueprintReferenceBase).GetProperty("Cached", all).SetValue(r, buff);
                typeof(BlueprintReferenceBase).GetField("deserializedGuid", all)?.SetValue(r, buff.AssetGuid);
                return r;
            }
            BlueprintBuff Buff(string name, params BlueprintComponent[] extra)
            {
                var components = new List<BlueprintComponent> { new AddCondition { Condition = UnitCondition.Petrified } };
                components.AddRange(extra);
                return new BlueprintBuff { name = name, AssetGuid = BlueprintGuid.NewGuid(), ComponentsArray = components.ToArray() };
            }
            BlueprintAbility Apply(string name, BlueprintBuff buff)
            {
                var apply = new ContextActionApplyBuff { Permanent = true };
                typeof(ContextActionApplyBuff).GetField("m_Buff", all).SetValue(apply, BuffRef(buff));
                return new BlueprintAbility
                {
                    name = name, AssetGuid = BlueprintGuid.NewGuid(), Range = AbilityRange.Long, CanTargetEnemies = true,
                    ComponentsArray = new BlueprintComponent[]
                    {
                        new AbilityEffectRunAction { Actions = new ActionList { Actions = new GameAction[] { apply } } }
                    }
                };
            }
            ActionList Actions(params GameAction[] actions) => new ActionList { Actions = actions };

            try
            {
                // --- 1. Native contracts ---
                Check(Calls(typeof(CombatStateTrigger), "HandleUnitLeaveCombat", "RunActionInContext") &&
                      Calls(typeof(UnitEntityData), "LeaveCombat", "RemoveAnnoyingBuffs") &&
                      Calls(typeof(UnitEntityData), "LeaveCombat", "RemoveAnnoyingBuffsAfterCombat") &&
                      Calls(typeof(RemovedByHeal), "OnEventDidTrigger", "Remove") &&
                      typeof(RemovedByHeal).GetInterfaces().Any(i => i.IsGenericType && i.GetGenericArguments()[0] == typeof(RuleHealDamage)),
                      "native contracts: CombatStateTrigger runs its end actions when its owner leaves combat; LeaveCombat clears " +
                      "RemoveWhenCombatEnded buffs only under RemoveAnnoyingBuffsAfterCombat; RemovedByHeal removes on any heal");

                // --- 2. Constructed buffs ---
                var plain = Buff("V0670_Petrified");
                var combatEnd = Buff("V0670_EndsWithFight", new CombatStateTrigger
                {
                    CombatStartActions = Actions(), CombatEndActions = Actions(new ContextActionRemoveSelf())
                });
                var gatedEnd = Buff("V0670_GatedEnd", new CombatStateTrigger
                {
                    CombatStartActions = Actions(),
                    CombatEndActions = Actions(new Conditional
                    {
                        ConditionsChecker = new ConditionsChecker { Conditions = new Condition[] { new ContextConditionIsInCombat() } },
                        IfTrue = Actions(new ContextActionRemoveSelf()), IfFalse = Actions()
                    })
                });
                var healed = Buff("V0670_RemovedByHeal", new RemovedByHeal());
                var bySetting = Buff("V0670_RemoveWhenCombatEnded", new RemoveWhenCombatEnded());
                var outOfCombat = Buff("V0670_OutOfCombatTick");
                var removeSame = new ContextActionRemoveBuff();
                typeof(ContextActionRemoveBuff).GetField("m_Buff", all).SetValue(removeSame, BuffRef(outOfCombat));
                outOfCombat.ComponentsArray = outOfCombat.ComponentsArray.Concat(new BlueprintComponent[]
                {
                    new AddFactContextActions
                    {
                        Activated = Actions(), Deactivated = Actions(), Dispose = Actions(),
                        NewRound = Actions(new Conditional
                        {
                            ConditionsChecker = new ConditionsChecker { Conditions = new Condition[] { new ContextConditionIsInCombat() } },
                            IfTrue = Actions(), IfFalse = Actions(removeSame)
                        })
                    }
                }).ToArray();
                Check(Lasting(plain) == AfflictionLasting.Permanent && AbilityProfile.Get(Apply("V0670_A1", plain)).HasPermanentAfflictions &&
                      Lasting(gatedEnd) == AfflictionLasting.Permanent,
                      "constructed: a Petrified buff nothing ends is permanent; a removal at combat end behind a condition is not trusted");
                Check(Lasting(combatEnd) == AfflictionLasting.NotPermanent && Lasting(healed) == AfflictionLasting.NotPermanent &&
                      Lasting(outOfCombat) == AfflictionLasting.NotPermanent &&
                      !AbilityProfile.Get(Apply("V0670_A2", combatEnd)).HasPermanentAfflictions &&
                      !AbilityProfile.Get(Apply("V0670_A3", healed)).HasPermanentAfflictions &&
                      !AbilityProfile.Get(Apply("V0670_A4", outOfCombat)).HasPermanentAfflictions,
                      "constructed: a self-removal at combat end, on any heal, or on an out-of-combat round is not permanent");
                Check(Lasting(bySetting) == AfflictionLasting.PermanentUnlessRemovedAfterCombat &&
                      AbilityProfile.Get(Apply("V0670_A5", bySetting)).HasPermanentAfflictions &&
                      PermanentAfflictionRules.IsPermanentNow(Lasting(bySetting), false) &&
                      !PermanentAfflictionRules.IsPermanentNow(Lasting(bySetting), true),
                      "constructed: RemoveWhenCombatEnded is permanent only while the difficulty option is off");

                // --- 3. Stock blueprints ---
                var abilities = blueprints.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
                var flagged = blueprints.OfType<BlueprintAbility>().Where(a =>
                {
                    try { return AbilityProfile.Get(a).HasPermanentAfflictions; } catch { return false; }
                }).Select(a => a.name).ToList();
                string Status(string name, Func<AbilityProfile, bool> wanted)
                {
                    var bp = abilities[name].FirstOrDefault();
                    if (bp == null) return name + "=missing";
                    return wanted(AbilityProfile.Get(bp)) ? null : name + "=wrong";
                }
                string[] stillPermanent =
                {
                    "BalefulPolymorph", "Insanity", "Blindness", "PrismaticSpray", "Sunburst", "PowerWordBlind",
                    "RetrieverEyerRay_Petrify", "BalefulPolymorphFrog", "DLC5_FrostBreathOfSithhudAbilityLEFT"
                };
                var bad = stillPermanent.Select(n => Status(n, p => p.HasPermanentAfflictions)).Where(s => s != null).ToList();
                Check(bad.Count == 0, $"stock spells that outlast the fight stay vetoed ({stillPermanent.Length - bad.Count}/{stillPermanent.Length})" +
                                      (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));
                string[] endsWithFight =
                {
                    "MantisZealotDeadlyFascinationAbility", "AslynnRestlessSlumberMassAbility", "Gallu_Ability_RainOfBlood",
                    "DemonicFormIVGallu_Rain", "DLC5_FrostBreathOfSithhudAbility", "DLC5_BiteOfSithhudAbilityCENTER"
                };
                bad = endsWithFight.Select(n => Status(n, p => !p.HasPermanentAfflictions)).Where(s => s != null).ToList();
                Check(bad.Count == 0, $"stock effects that end with the fight or on a heal are no longer vetoed ({endsWithFight.Length - bad.Count}/{endsWithFight.Length})" +
                                      (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));
                var paralyzed = blueprints.OfType<BlueprintBuff>().FirstOrDefault(b => b.AssetGuid.ToString() == "af1e2d232ebbb334aaf25e2a46a92591");
                bad = new[] { "Vinetrap", "ZachariusParalyzingTouchAbility" }.Select(n => Status(n, p => p.HasPermanentAfflictions)).Where(s => s != null).ToList();
                Check(paralyzed != null && Lasting(paralyzed) == AfflictionLasting.PermanentUnlessRemovedAfterCombat && bad.Count == 0,
                      "stock Paralyzed (Vinetrap, Zacharius's touch: RemoveWhenCombatEnded) follows the difficulty option" +
                      (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));
                Check(flagged.Count > 0, $"{flagged.Count} stock abilities can put a permanent affliction on a companion");

                // --- 4. Compiled routes ---
                Check(Calls(typeof(AbilityProfile), "AppliesPermanentAffliction", "IsPermanentAfflictionNow") &&
                      Calls(typeof(AbilityProfile), "IsPermanentAfflictionNow", "RemovesAnnoyingBuffsAfterCombat") &&
                      Calls(typeof(AbilityProfile), "RemovesAnnoyingBuffsAfterCombat", "RemoveAnnoyingBuffsAfterCombat") &&
                      Calls(typeof(AbilityProfile), "PermanentAfflictionLasting", "BuffEndsWithFightOrHeal"),
                      "the veto reads the difficulty option live and the buff's own end conditions");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V0670-AFFLICTION {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
