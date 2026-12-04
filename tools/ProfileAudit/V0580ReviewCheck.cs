using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.5.80 playtest review (docs/V0580_PLAYTEST_REVIEW.md): offline checks for ally potion-healing safety and
    /// self-reserve, all 5 Dispel Magic variants (including DispelMagicGreaterArea and Corrupt Magic), Swift/Free
    /// teleport Full Attack payoff & coverage labels, Demonology shadow-spell discovery, and pending Mobility MoveRange.
    /// </summary>
    internal static class V0580ReviewCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V0580-REVIEW " + (valid ? "passed: " : "FAILED: ") + detail);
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
            object TeleportOf(AbilityProfile profile) => profile == null ? null : SummonEffectsCheck.Property(profile, "TeleportDelivery");

            var engine = typeof(TacticalEngine);
            var dispatcher = typeof(CommandDispatcher);
            var abilities = blueprints.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
            var buffs = blueprints.OfType<BlueprintBuff>().ToLookup(b => b.name, StringComparer.Ordinal);
            BlueprintAbility Ability(string name) => abilities[name].FirstOrDefault();
            BlueprintBuff BuffBp(string name) => buffs[name].FirstOrDefault();

            // --- 1. Pure value rules ---
            Check(PotionHandoffRules.KeepLastHealPotionForSelf(1) && !PotionHandoffRules.KeepLastHealPotionForSelf(2) &&
                  PotionHandoffRules.AllowApproach(true, backlineOrSquishy: true, targetDowned: false, provokeAttacks: 0, exposed: false, inArea: false, 0.1f, 1f) &&
                  !PotionHandoffRules.AllowApproach(true, backlineOrSquishy: true, targetDowned: true, provokeAttacks: 1, exposed: false, inArea: false, 0.1f, 1f) &&
                  !PotionHandoffRules.AllowApproach(true, backlineOrSquishy: true, targetDowned: true, provokeAttacks: 0, exposed: true, inArea: false, 0.3f, 1f) &&
                  !PotionHandoffRules.AllowApproach(true, backlineOrSquishy: true, targetDowned: false, provokeAttacks: 0, exposed: true, inArea: false, 0.1f, 1f) &&
                  !PotionHandoffRules.AllowApproach(true, backlineOrSquishy: false, targetDowned: false, provokeAttacks: 1, exposed: false, inArea: false, 0.1f, 1f) &&
                  PotionHandoffRules.AllowApproach(true, backlineOrSquishy: false, targetDowned: true, provokeAttacks: 1, exposed: true, inArea: false, 0.4f, 0.6f) &&
                  !PotionHandoffRules.AllowApproach(true, backlineOrSquishy: false, targetDowned: true, provokeAttacks: 0, exposed: false, inArea: true, 0.0f, 1.0f),
                  "PotionHandoffRules preserves last heal potion and blocks risky backline / AoO / area approaches");

            Check(Math.Abs(ValueModel.ExpectedDispelCount(new[] { 0.5f, 0.5f }, 1, false) - 0.75f) < 1e-4f &&
                  Math.Abs(ValueModel.ExpectedDispelCount(new[] { 0.5f, 0.5f }, 1, true) - 0.5f) < 1e-4f &&
                  Math.Abs(ValueModel.ExpectedDispelCount(new[] { 0.8f, 0.5f, 0.25f }, 0, false) - 1.55f) < 1e-4f,
                  "ValueModel.ExpectedDispelCount computes both independent and oneRollForAll removal expectations");

            Check(ToggleLockRules.EffectiveMoveRange(18f, false, 0.5f) == 18f &&
                  ToggleLockRules.EffectiveMoveRange(18f, true, 0.5f) == 9f &&
                  ToggleLockRules.EffectiveMoveRange(18f, true, 1.5f) == 18f &&
                  ToggleLockRules.EffectiveMoveRange(float.NaN, true, 0.5f) == 0f,
                  "ToggleLockRules.EffectiveMoveRange scales pending Mobility range by speed factor");

            // --- 2. Blueprint readings: All 5 Dispel Magic variants + CorruptMagicBuff + Demonology teleports/ShadowSpell ---
            var dispelUnsupported = engine.GetMethod("DispelUnsupported", all);
            var trySharedInc = engine.GetMethod("TryReadDispelSharedIncrement", all);
            Check(dispelUnsupported != null && trySharedInc != null, "TacticalEngine exposes DispelUnsupported and TryReadDispelSharedIncrement");

            string[] allFiveDispels = { "DispelMagicTarget", "DispelMagicPoint", "DispelMagicGreaterTarget", "DispelMagicGreaterArea", "CorruptMagic" };
            foreach (var name in allFiveDispels)
            {
                var bp = Ability(name);
                var prof = bp == null ? null : AbilityProfile.Get(bp);
                bool ok = bp != null && prof != null && prof.Dispels && prof.DispelActions.Count > 0 &&
                          dispelUnsupported != null &&
                          prof.DispelActions.All(d => (string)dispelUnsupported.Invoke(null, new object[] { d }) == null);
                Check(ok, name + ": all dispel actions readable (DispelUnsupported == null)");
            }

            // DispelMagicGreaterArea & Divine Dismissal / Radiance must NOT be treated as helpfulOnly
            foreach (var name in new[] { "DispelMagicGreaterArea", "DivineDismissalDispelMagicGreaterArea", "DivineDismissalDispelMagicGreaterTarget", "DispelMagicRadianceAbility" })
            {
                var bp = Ability(name);
                var p = bp == null ? null : AbilityProfile.Get(bp);
                bool helpfulOnly = p != null && p.HelpfulToAllies && !p.HarmfulEffects && !p.DealsDamage && !p.Dispels;
                Check(bp != null && p != null && p.Dispels && !helpfulOnly && (bp.CanTargetEnemies || bp.CanTargetPoint),
                      name + ": dispel overrides HelpfulToAllies exclusion so enemies are targeted");
            }
            // Ally-only dispels stay non-enemy
            foreach (var name in new[] { "NeutralizePoison", "RemoveCurse", "BreakEnchantment" })
            {
                var bp = Ability(name);
                Check(bp != null && !bp.CanTargetEnemies && !bp.CanTargetPoint && bp.CanTargetFriends,
                      name + ": ally-only dispel remains non-enemy");
            }

            // Corrupt Magic shared-value + penalty reading
            var cm = Ability("CorruptMagic");
            var cmProfile = cm == null ? null : AbilityProfile.Get(cm);
            bool cmInc = false;
            if (cmProfile != null && trySharedInc != null)
            {
                foreach (var d in cmProfile.DispelActions)
                {
                    var args = new object[] { d, default(AbilitySharedValue), 0 };
                    if ((bool)trySharedInc.Invoke(null, args) && (AbilitySharedValue)args[1] == AbilitySharedValue.Damage && (int)args[2] == 1)
                    {
                        cmInc = true;
                        break;
                    }
                }
            }
            var cmBuff = BuffBp("CorruptMagicBuff");
            var cmAnalysis = cmBuff == null ? null : BuffEffectAnalyzer.Analyze(cmBuff);
            var cmParts = cmBuff == null ? null : BuffPartsReader.Read(cmBuff);
            Check(cm != null && cmProfile != null && cmProfile.HarmfulEffects && cmProfile.AppliesHarmfulBuffs && cmInc,
                  "CorruptMagic: read as harmful dispel with Damage +1 OnSuccess shared-value increment");
            Check(cmBuff != null && cmAnalysis != null && cmAnalysis.DetectedComponents.Any(s => s.EndsWith("=Penalty", StringComparison.Ordinal)) &&
                  cmParts != null && cmParts.Parts.Any(p => p.Multiplier < 0),
                  "CorruptMagicBuff: AddContextStatBonus Shared with Multiplier -1 classified as Penalty");

            // Teleports & Demonology shadow containers
            var ddh = Ability("DimensionDoorHell");
            var vrockTp = Ability("Vrock_Ability_GreaterTeleport");
            var omoxTp = Ability("Omox_Ability_LiquidLeap");
            var shroud = Ability("WitchOfTheVeilShroudedStepAbility8");
            Check(ddh != null && TeleportOf(AbilityProfile.Get(ddh)) != null && ddh.CanTargetPoint,
                  "DimensionDoorHell (Derakni): recognized as point-capable teleport");
            Check(vrockTp != null && TeleportOf(AbilityProfile.Get(vrockTp)) != null && !vrockTp.CanTargetPoint && vrockTp.CanTargetEnemies,
                  "Vrock_Ability_GreaterTeleport: recognized as unit-targeted approach-only teleport");
            Check(omoxTp != null && TeleportOf(AbilityProfile.Get(omoxTp)) != null && !omoxTp.CanTargetPoint && omoxTp.CanTargetEnemies &&
                  omoxTp.ActionType == UnitCommand.CommandType.Swift,
                  "Omox_Ability_LiquidLeap: recognized as Swift unit-targeted approach-only teleport");
            Check(shroud != null && TeleportOf(AbilityProfile.Get(shroud)) != null && shroud.ActionType == UnitCommand.CommandType.Swift,
                  "WitchOfTheVeilShroudedStepAbility8: Swift teleport eligible for Full Attack payoff");

            var shadowConj = Ability("ShadowConjuration");
            var shadowEvoc = Ability("ShadowEvocation");
            Check(shadowConj != null && shadowConj.GetComponent<AbilityShadowSpell>() != null &&
                  shadowEvoc != null && shadowEvoc.GetComponent<AbilityShadowSpell>() != null,
                  "ShadowConjuration & ShadowEvocation carry AbilityShadowSpell component");

            // --- 3. Compiled routes ---
            Check(Calls(engine, "EvaluateAbility", "CountQuickSlotHealingPotions") &&
                  Calls(engine, "EvaluateAbility", "KeepLastHealPotionForSelf") &&
                  Calls(engine, "EvaluateAbility", "AllowHealItemApproach") &&
                  Calls(engine, "RepriceRealPaths", "AllowHealItemApproach") &&
                  Calls(engine, "AddMobilityCandidate", "IsGuardedHealItemUse") &&
                  Calls(engine, "RecipientDrinksOwn", "IsHealingPotion"),
                  "potion handoff route: reserves last heal potion, widens own-belt heal check, and gates risky approaches pre/post-path & in Mobility");

            Check(Calls(engine, "DispelUnsupported", "TryReadDispelSharedIncrement") &&
                  Calls(engine, "TryDispelValue", "DispelSharedDebuffWorth") &&
                  Calls(engine, "DispelSharedDebuffWorth", "TryReadDispelSharedIncrement") &&
                  Calls(engine, "DispelSharedDebuffWorth", "DebuffShare") &&
                  Calls(engine, "DispelValue", "ExpectedDispelCount") &&
                  Members(engine, "EvaluateAbility").Any(m => m.Name == "get_Dispels") &&
                  Members(typeof(Audit), "Classify").Any(m => m.Name == "get_Dispels"),
                  "dispel route: EvaluateAbility/Audit allow dispels past helpfulOnly and price Corrupt Magic shared-value penalty via ExpectedDispelCount");

            Check(Members(engine, "AddTeleportApproach").Any(m => m.Name == "TeleportFullPayoff") &&
                  Members(engine, "AddWeaponCandidates").Any(m => m.Name == "TeleportFullPayoff") &&
                  Members(engine, "AddAdvanceCandidate").Any(m => m.Name == "TeleportFullPayoff") &&
                  Members(typeof(CoverageReport), "ReportAbilities").Any(m => m.Name == "get_CanTargetPoint"),
                  "teleport route: Swift/Free teleports read TeleportFullPayoff and CoverageReport distinguishes point vs approach-only teleports");

            Check(Calls(engine, "BuildContext", "ApplyPendingMobilityMoveRange") &&
                  Calls(dispatcher, "TryPrepare", "ApplyPendingMobilityMoveRange") &&
                  Calls(engine, "ApplyPendingMobilityMoveRange", "EffectiveMoveRange"),
                  "mobility budget route: BuildContext and CommandDispatcher.TryPrepare apply pending Mobility speed scaling");

            Check(Members(typeof(AbilityDiscovery), "Gather").Any(m =>
                      m is MethodInfo mi && mi.IsGenericMethod &&
                      mi.GetGenericArguments().Any(t => t == typeof(AbilityShadowSpell))),
                  "discovery route: AbilityDiscovery expands AbilityShadowSpell conversions without adding uncastable bare container");

            lines.Add($"V0580-REVIEW {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
