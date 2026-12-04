using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.5.80 review4 (Playtest v0.5.80 review3 fixes &amp; summon dominated-ally protection):
    /// checks the pure rules (<see cref="TurnedAllyRules"/>, <see cref="EnemyMarkRules"/>,
    /// <see cref="DemoralizeRules"/>), the native game signatures behind the Harmony patches and fear
    /// checks, attribute patch discovery and wiring, and the compiled tactical routes.
    /// </summary>
    internal static class V0580Review3Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V0580-REVIEW3 " + (valid ? "passed: " : "FAILED: ") + detail);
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
            bool HasAnyMember(Type owner, string method, params string[] names) =>
                Members(owner, method).Any(member => Array.IndexOf(names, member.Name) >= 0);

            var engine = typeof(TacticalEngine);
            var brain = typeof(CustomBrainPatch);
            var aooPatch = typeof(TurnedAllyOpportunityAttackPatch);
            var retargetPatch = typeof(TurnedAllyAttackRetargetPatch);

            // --- 1. Pure rules ---
            Check(TurnedAllyRules.BlockFollowUpRetarget(true, false, true, true) &&
                  !TurnedAllyRules.BlockFollowUpRetarget(false, false, true, true) &&
                  !TurnedAllyRules.BlockFollowUpRetarget(true, true, true, true) &&
                  !TurnedAllyRules.BlockFollowUpRetarget(true, false, false, true) &&
                  !TurnedAllyRules.BlockFollowUpRetarget(true, false, true, false) &&
                  TurnedAllyRules.SkipOpportunityAttack(true, true) &&
                  !TurnedAllyRules.SkipOpportunityAttack(false, true) &&
                  !TurnedAllyRules.SkipOpportunityAttack(true, false),
                  "TurnedAllyRules: blocks AI non-player full-attack retargeting onto dominated allies and skips AoOs for AI-driven attackers");

            Check(!TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(true, true, true, false, 0f, 0f, 0f, 0f) &&
                  TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(true, false, false, true, 0f, 0f, 2f, 0f) &&
                  !TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(true, false, false, true, 2f, 0f, 0f, 0f) &&
                  !TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(true, false, false, true, 0f, 0f, 0f, 2f) &&
                  TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(true, false, true, false, 0f, 0f, 0f, 0f) &&
                  !TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(true, false, false, false, 0f, 0f, 0f, 0f),
                  "TurnedAllyRules.SkipEnemyBuffOnTurnedAlly: skips -AC-only debuffs and unread marks on dominated allies while keeping control and -Atk/-Dmg/-Save debuffs");

            Check(Math.Abs(EnemyMarkRules.UnreadStandardMarkShare(0.1f, true, true, true) - 0.06f) < 1e-5f &&
                  Math.Abs(EnemyMarkRules.UnreadStandardMarkShare(0.1f, true, true, false) - 0.03f) < 1e-5f &&
                  Math.Abs(EnemyMarkRules.UnreadStandardMarkShare(0.03f, true, true, true) - 0.03f) < 1e-5f &&
                  Math.Abs(EnemyMarkRules.UnreadStandardMarkShare(0.15f, false, true, false) - 0.15f) < 1e-5f &&
                  Math.Abs(EnemyMarkRules.UnreadStandardMarkShare(0.15f, true, false, false) - 0.15f) < 1e-5f &&
                  EnemyMarkRules.BlockRangedMeleeMarkWalk(true, true, 1.8f, false, false, false, false, true) &&
                  !EnemyMarkRules.BlockRangedMeleeMarkWalk(false, true, 1.8f, false, false, false, false, true) &&
                  !EnemyMarkRules.BlockRangedMeleeMarkWalk(true, true, 1.8f, true, false, false, false, true) &&
                  !EnemyMarkRules.AllowTeleportForMark(true, true, true, false, false, false, false) &&
                  EnemyMarkRules.AllowTeleportForMark(true, true, false, false, false, false, false) &&
                  EnemyMarkRules.AllowTeleportForMark(true, true, true, false, false, false, true),
                  "EnemyMarkRules: costless unread one-round Standard/FullRound marks cap at 0.06 (0.03 unengaged), lasting ones keep their share; ranged melee walks and pure mark teleports blocked");

            Check(DemoralizeRules.SkipAlreadyShaken(true, false) &&
                  !DemoralizeRules.SkipAlreadyShaken(true, true) &&
                  !DemoralizeRules.SkipAlreadyShaken(false, false),
                  "DemoralizeRules.SkipAlreadyShaken: skips bare Shaken when already Shaken/Frightened/Cowering unless caster has a Demoralize upgrade");

            // --- 2. Native signatures ---
            var aooMethods = typeof(UnitCombatState).GetMethods(all).Where(m => m.Name == nameof(UnitCombatState.AttackOfOpportunity)).ToArray();
            var aooParams = aooMethods.Length == 1 ? aooMethods[0].GetParameters() : Array.Empty<ParameterInfo>();
            var combatUnitField = typeof(UnitCombatState).GetField("Unit", all);
            Check(aooMethods.Length == 1 && aooMethods[0].ReturnType == typeof(bool) &&
                  aooParams.Length >= 3 && aooParams[0].ParameterType == typeof(UnitEntityData) &&
                  aooParams.Any(p => p.Name == "simulate" && p.ParameterType == typeof(bool)) &&
                  combatUnitField?.FieldType == typeof(UnitEntityData),
                  "native AoO signature: UnitCombatState.AttackOfOpportunity(UnitEntityData, ..., simulate, ...) -> bool and UnitCombatState.Unit");

            var updateTarget = typeof(UnitAttack).GetMethod("UpdateTarget", BindingFlags.NonPublic | BindingFlags.Instance);
            var inFiveFeet = typeof(UnitAttack).GetMethod("IsUnitInFiveFeetRange", BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(UnitEntityData) }, null);
            var getApproach = typeof(UnitAttack).GetMethod("GetApproachRadius", BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(UnitEntityData) }, null);
            var attackTargetProp = typeof(UnitAttack).GetProperty("Target", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            Check(updateTarget != null && updateTarget.ReturnType == typeof(bool) && updateTarget.GetParameters().Length == 0 &&
                  inFiveFeet != null && inFiveFeet.ReturnType == typeof(bool) &&
                  getApproach != null && getApproach.ReturnType == typeof(float) &&
                  attackTargetProp?.GetGetMethod(true)?.ReturnType == typeof(UnitEntityData),
                  "native UnitAttack signatures: private UpdateTarget() -> bool, IsUnitInFiveFeetRange(UnitEntityData), GetApproachRadius(UnitEntityData), Target");

            var setTargetForce = typeof(UnitCommand).GetMethod("SetTargetForce", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(TargetWrapper) }, null);
            var approachRadiusProp = typeof(UnitCommand).GetProperty("ApproachRadius", BindingFlags.Public | BindingFlags.Instance);
            var isCloseEnough = typeof(UnitCommand).GetMethod("IsUnitCloseEnough", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            var untargetable = typeof(UnitCommand).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "CommandTargetUntargetable");
            Check(setTargetForce != null &&
                  approachRadiusProp != null && approachRadiusProp.PropertyType == typeof(float) && approachRadiusProp.GetSetMethod(true) != null &&
                  isCloseEnough != null && isCloseEnough.ReturnType == typeof(bool) &&
                  untargetable != null && untargetable.ReturnType == typeof(bool) &&
                  Enum.IsDefined(typeof(UnitCondition), nameof(UnitCondition.Shaken)) &&
                  Enum.IsDefined(typeof(UnitCondition), nameof(UnitCondition.Frightened)) &&
                  Enum.IsDefined(typeof(UnitCondition), nameof(UnitCondition.Cowering)),
                  "native UnitCommand & condition signatures: SetTargetForce, ApproachRadius, IsUnitCloseEnough, CommandTargetUntargetable, and UnitCondition fear states");

            // --- 3. Harmony patch discovery & wiring ---
            Check(aooPatch.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0 &&
                  retargetPatch.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0,
                  "Harmony discovery: TurnedAllyOpportunityAttackPatch and TurnedAllyAttackRetargetPatch declare [HarmonyPatch] for Main.Load auto-patching");

            Check(Calls(brain, "DrivesUnitNow", "IsInTurnBasedCombat") &&
                  HasAnyMember(brain, "DrivesUnitNow", "EnableInTurnBased", "get_EnableInTurnBased") &&
                  HasAnyMember(brain, "DrivesUnitNow", "EnableInRealTime", "get_EnableInRealTime") &&
                  Calls(brain, "DrivesUnitNow", "ShouldControlUnit"),
                  "CustomBrainPatch.DrivesUnitNow gates both TB and RT modes and routes through ShouldControlUnit (companions & AI-driven summons)");

            Check(Calls(aooPatch, "Prefix", "DrivesUnitNow") &&
                  Calls(aooPatch, "Prefix", "IsTurnedAlly") &&
                  Calls(aooPatch, "Prefix", "SkipOpportunityAttack"),
                  "TurnedAllyOpportunityAttackPatch.Prefix skips AoOs against IsTurnedAlly targets for DrivesUnitNow attackers");

            Check(retargetPatch.GetMethod("Prefix", all) != null &&
                  Calls(retargetPatch, "Postfix", "DrivesUnitNow") &&
                  Calls(retargetPatch, "Postfix", "IsTurnedAlly") &&
                  Calls(retargetPatch, "Postfix", "IsPlayerCommand") &&
                  Calls(retargetPatch, "Postfix", "BlockFollowUpRetarget") &&
                  Calls(retargetPatch, "Postfix", "SetTargetForce") &&
                  Calls(retargetPatch, "Postfix", "set_ApproachRadius") &&
                  Calls(retargetPatch, "Postfix", "IsUnitCloseEnough") &&
                  Calls(retargetPatch, "Postfix", "CommandTargetUntargetable"),
                  "TurnedAllyAttackRetargetPatch redirects or stops non-player UnitAttack.UpdateTarget retargets onto dominated allies");

            // ★ v0.5.80 review5: the cap is for one-round marks only. The stock costless Standard unread marks that last
            // longer (Shaman hexes, the Assassin's Mark of Death) read as lasting, so they keep their value.
            var lasting = new[] { "ShamanHexBeckoningChillAbility", "ShamanHexMetalCurseAbility", "ShamanHexFlameCurseAbility", "AssassinMarkOfDeathAbility" };
            var found = blueprints.OfType<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility>().Where(b => Array.IndexOf(lasting, b.name) >= 0).ToList();
            if (found.Count == 0) lines.Add("V0580-REVIEW3 lasting-mark fixtures outside scope");
            else
                Check(found.All(b => { var p = AbilityProfile.Get(b); return p != null && p.TargetBuffs.Count > 0 && !p.IsOneShot; }),
                      "lasting unread marks keep their value: " + string.Join(", ", found.Select(b => b.name).OrderBy(n => n)) + " are not one-round marks");

            // --- 4. Compiled tactical routes ---
            Check(Calls(engine, "EvaluateCharge", "TurnedAllies") &&
                  Calls(engine, "AddClosingCandidates", "TurnedAllies") &&
                  Calls(engine, "AddTooFarAdvances", "TurnedAllies") &&
                  Calls(engine, "SparesTurnedAlly", "get_IsCharge"),
                  "turned-ally approach route: Charge, Closing advances, TooFar advances, and SparesTurnedAlly skip dominated allies");

            Check(Calls(engine, "ScoreAbility", "SkipAlreadyShaken") &&
                  Calls(engine, "ScoreAbility", "AlreadyShakenOrWorse") &&
                  Calls(engine, "ScoreAbility", "HasDemoralizeUpgrade") &&
                  Calls(engine, "ScoreAbility", "SkipEnemyBuffOnTurnedAlly") &&
                  Calls(engine, "ScoreAbility", "UnreadStandardMarkShare") &&
                  Calls(engine, "ScoreAbility", "DebuffShareOfWithPenalties"),
                  "ScoreAbility route: wired DemoralizeRules.SkipAlreadyShaken, TurnedAllyRules.SkipEnemyBuffOnTurnedAlly, DebuffShareOfWithPenalties, and EnemyMarkRules caps");

            Check(Calls(engine, "EvaluateAbility", "BlockRangedMeleeMarkWalk") &&
                  Calls(engine, "EvaluateAbility", "AllowTeleportForMark"),
                  "EvaluateAbility route: wired EnemyMarkRules.BlockRangedMeleeMarkWalk and AllowTeleportForMark");

            lines.Add($"V0580-REVIEW3 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
