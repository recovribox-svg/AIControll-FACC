using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;
using TurnBased.Controllers;
using CompanionAI_Pathfinder.Tactics;

namespace CompanionAI_Pathfinder.GameInterface
{
    /// <summary>
    /// ★ v0.5.80 review4: Skip Attacks of Opportunity triggered against dominated companions
    /// when the attacker is currently driven by AI Control (party companion or AI-driven summon).
    /// Native <c>UnitCombatState.AttackOfOpportunity</c> otherwise swings automatically as soon
    /// as the dominated ally's temporary faction swap adds hostility.
    /// </summary>
    [HarmonyPatch(typeof(UnitCombatState), nameof(UnitCombatState.AttackOfOpportunity))]
    public static class TurnedAllyOpportunityAttackPatch
    {
        [ThreadStatic] internal static bool SuppressNonEnemyAooLog;

        [HarmonyPrefix]
        public static bool Prefix(UnitCombatState __instance, UnitEntityData target, bool simulate, ref bool __result)
        {
            if (__instance == null || target == null || !Main.Enabled) return true;
            try
            {
                var attacker = __instance.Unit;
                if (attacker == null) return true;
                // ★ v1.0.6 review2: a unit leaving the scene has no group any more; asking for it logs an error each time.
                if (attacker.IsDisposed || target.IsDisposed) return true;
                if (attacker.Group != null && target.Group != null &&
                    TurnedAllyRules.SkipNonEnemyOpportunityAttack(attacker.IsEnemy(target)))
                {
                    if (!simulate && !SuppressNonEnemyAooLog &&
                        CombatMemory.FirstThisFight($"nonenemy-aoo|{attacker.UniqueId}|{target.UniqueId}"))
                        Main.Log($"[Tactics] {attacker.CharacterName} skipped stale non-enemy attack of opportunity against {target.CharacterName} (first per fight)");

                    __result = false;
                    return false;
                }
                if (!TacticalEngine.IsTurnedAlly(target)) return true;
                if (!TurnedAllyRules.SkipOpportunityAttack(CustomBrainPatch.DrivesUnitNow(attacker), true)) return true;

                if (!simulate && CombatMemory.FirstThisFight($"turned-aoo|{attacker.UniqueId}|{target.UniqueId}"))
                    Main.Log($"[Tactics] {attacker.CharacterName} skipped attack of opportunity against dominated ally {target.CharacterName} (first per fight)");

                __result = false;
                return false;
            }
            catch
            {
                return true;
            }
        }

        internal static int ClearStaleNonEnemyEngagements(UnitEntityData unit)
        {
            var combatState = unit?.CombatState;
            if (combatState == null || unit.Group == null) return 0;

            List<UnitEntityData> outgoing = null;
            foreach (var other in combatState.EngagedUnits)
            {
                if (other != null && other.Group != null && !unit.IsEnemy(other))
                    (outgoing ?? (outgoing = new List<UnitEntityData>())).Add(other);
            }

            List<UnitEntityData> incoming = null;
            foreach (var other in combatState.EngagedBy)
            {
                if (other != null && other.Group != null && !other.IsEnemy(unit))
                    (incoming ?? (incoming = new List<UnitEntityData>())).Add(other);
            }

            if (outgoing == null && incoming == null) return 0;

            int cleared = 0;
            bool prev = SuppressNonEnemyAooLog;
            SuppressNonEnemyAooLog = true;
            // ★ v0.6.0 review4 (Claude): native Disengage calls AttackOfOpportunity(disengaging: true) from the
            // engager, and AttackOfOpportunity refuses when either side has PreventAttacksOfOpporunityNextFrame
            // set. The unit is one side of every pair cleared here, so setting its flag refuses those swings
            // natively even if the prefix above failed to load. The previous value is restored at once, so the
            // unit's own attacks of opportunity later in this frame are unchanged (the game clears the flag
            // every tick in UnitCombatEngagementController).
            bool prevPrevent = combatState.PreventAttacksOfOpporunityNextFrame;
            combatState.PreventAttacksOfOpporunityNextFrame = true;
            try
            {
                if (outgoing != null)
                {
                    foreach (var other in outgoing)
                    {
                        try { combatState.Disengage(other); cleared++; }
                        catch { }
                    }
                }
                if (incoming != null)
                {
                    foreach (var other in incoming)
                    {
                        try { other.CombatState?.Disengage(unit); cleared++; }
                        catch { }
                    }
                }
            }
            finally
            {
                combatState.PreventAttacksOfOpporunityNextFrame = prevPrevent;
                SuppressNonEnemyAooLog = prev;
            }
            return cleared;
        }
    }

    /// <summary>
    /// ★ v0.5.80 review4: Prevent native <c>UnitAttack.UpdateTarget</c> from auto-retargeting remaining
    /// iterative full-attack swings onto a dominated companion when the original target dies mid-sequence
    /// (AI-driven companions and AI-driven summons under non-player orders). Picks the next real enemy
    /// in reach, or stops remaining iterative swings when none remain.
    /// </summary>
    [HarmonyPatch(typeof(UnitAttack), "UpdateTarget")]
    public static class TurnedAllyAttackRetargetPatch
    {
        private static readonly Func<UnitAttack, UnitEntityData, bool> s_InFiveFeet;
        private static readonly Func<UnitAttack, UnitEntityData, float> s_ApproachRadius;

        static TurnedAllyAttackRetargetPatch()
        {
            try
            {
                var miFive = AccessTools.Method(typeof(UnitAttack), "IsUnitInFiveFeetRange", new[] { typeof(UnitEntityData) });
                if (miFive != null)
                    s_InFiveFeet = (Func<UnitAttack, UnitEntityData, bool>)Delegate.CreateDelegate(typeof(Func<UnitAttack, UnitEntityData, bool>), miFive);
            }
            catch { }
            try
            {
                var miRadius = AccessTools.Method(typeof(UnitAttack), "GetApproachRadius", new[] { typeof(UnitEntityData) });
                if (miRadius != null)
                    s_ApproachRadius = (Func<UnitAttack, UnitEntityData, float>)Delegate.CreateDelegate(typeof(Func<UnitAttack, UnitEntityData, float>), miRadius);
            }
            catch { }
        }

        [HarmonyPrefix]
        public static void Prefix(UnitAttack __instance, out UnitEntityData __state)
        {
            __state = __instance?.Target;
        }

        [HarmonyPostfix]
        public static void Postfix(UnitAttack __instance, UnitEntityData __state, ref bool __result)
        {
            if (!__result || __instance == null || !Main.Enabled) return;
            try
            {
                var picked = __instance.Target;
                if (picked == null || ReferenceEquals(picked, __state)) return;
                if (!TacticalEngine.IsTurnedAlly(picked)) return;

                var executor = __instance.Executor;
                if (executor == null) return;
                if (!TurnedAllyRules.BlockFollowUpRetarget(
                        CustomBrainPatch.DrivesUnitNow(executor),
                        CommandDispatcher.IsPlayerCommand(__instance),
                        targetChanged: true,
                        newTargetIsTurnedAlly: true))
                    return;

                bool inTurnBased = CombatController.IsInTurnBasedCombat();
                var candidates = new List<UnitEntityData>();
                var memoryEnemies = executor.Group?.Memory?.Enemies;
                if (memoryEnemies != null)
                {
                    foreach (var info in memoryEnemies)
                    {
                        var u = info?.Unit;
                        if (u == null || ReferenceEquals(u, picked)) continue;
                        var state = u.Descriptor?.State;
                        if (state == null || !state.IsConscious || state.HasCondition(UnitCondition.Sleeping)) continue;
                        if (TacticalEngine.IsTurnedAlly(u)) continue;
                        if (UnitCommand.CommandTargetUntargetable(executor, u)) continue;
                        if (!IsInFiveFeet(__instance, executor, u)) continue;
                        candidates.Add(u);
                    }
                }
                candidates.Sort((u1, u2) => executor.DistanceTo(u1).CompareTo(executor.DistanceTo(u2)));

                foreach (var u in candidates)
                {
                    __instance.SetTargetForce(new TargetWrapper(u));
                    __instance.ApproachRadius = GetApproachRadiusSafe(__instance, executor, u);
                    if (__instance.IsUnitCloseEnough() || (!inTurnBased && IsInFiveFeet(__instance, executor, u)))
                    {
                        if (CombatMemory.FirstThisFight($"turned-retarget-swap|{executor.UniqueId}|{picked.UniqueId}"))
                            Main.Log($"[Tactics] {executor.CharacterName} redirected remaining attacks to {u.CharacterName} instead of dominated ally {picked.CharacterName} (first per fight)");
                        return;
                    }
                }

                if (__state != null)
                {
                    __instance.SetTargetForce(new TargetWrapper(__state));
                    __instance.ApproachRadius = GetApproachRadiusSafe(__instance, executor, __state);
                    if (!TacticalEngine.IsTurnedAlly(__state) &&
                        (__state.Descriptor?.State?.IsUnconscious ?? false) &&
                        (__instance.IsUnitCloseEnough() || (!inTurnBased && IsInFiveFeet(__instance, executor, __state))))
                        return;
                }

                if (CombatMemory.FirstThisFight($"turned-retarget-stop|{executor.UniqueId}|{picked.UniqueId}"))
                    Main.Log($"[Tactics] {executor.CharacterName} stopped remaining follow-up attacks rather than retargeting onto dominated ally {picked.CharacterName} (first per fight)");
                __result = false;
            }
            catch { }
        }

        private static bool IsInFiveFeet(UnitAttack attack, UnitEntityData executor, UnitEntityData unit)
        {
            if (s_InFiveFeet != null) return s_InFiveFeet(attack, unit);
            float dist = (executor.Get<UnitPartRider>()?.SaddledUnit ?? executor).DistanceTo(unit);
            return dist <= 5.Feet().Meters + GetApproachRadiusSafe(attack, executor, unit);
        }

        private static float GetApproachRadiusSafe(UnitAttack attack, UnitEntityData executor, UnitEntityData unit)
        {
            if (s_ApproachRadius != null) return s_ApproachRadius(attack, unit);
            return UnitAttack.GetApproachRadius(executor.GetFirstWeapon(), executor, unit);
        }
    }
}
