using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;
using Kingmaker.Utility;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.0 review6 (Claude, items2 playtest): a drifting area (AbilityAreaEffectMovement: Cloudkill) is aimed away from
    /// its caster and its area buff counts only while the moving circle covers the bearer; a real-time cone or line being cast
    /// is a pending area for the other AI units' walks.
    /// </summary>
    internal static class V060Review6Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V060-REVIEW6 " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            bool Calls(Type owner, string method, string name) =>
                owner != null && owner.GetMethods(all).Where(m => m.Name == method)
                    .Any(m => SaveBoostCheck.ReferencedMembers(m).Any(r => r.Name == name));

            try
            {
                // --- 1. Native contracts ---
                var orientation = typeof(TargetWrapper).GetProperty(nameof(TargetWrapper.Orientation));
                var pointCtor = typeof(TargetWrapper).GetConstructor(new[] { typeof(UnityEngine.Vector3), typeof(float?), typeof(Kingmaker.EntitySystem.Entities.UnitEntityData) });
                Check(orientation != null && pointCtor != null &&
                      typeof(AbilityAreaEffectMovement).GetField(nameof(AbilityAreaEffectMovement.DistancePerRound)) != null,
                      "native contracts: TargetWrapper(point, orientation, unit), TargetWrapper.Orientation, AbilityAreaEffectMovement.DistancePerRound");

                // --- 2. Cloudkill: its area drifts 10 ft a round and its buff is read with that speed ---
                var cloudkill = blueprints.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "Cloudkill");
                var profile = cloudkill != null ? AbilityProfile.Get(cloudkill) : null;
                // The area-buff list is internal to the mod: read it by reflection.
                object areaBuff = (typeof(AbilityProfile).GetField("AreaBuffs", all)?.GetValue(profile) as System.Collections.IList)?
                    .Cast<object>().FirstOrDefault();
                T Field<T>(object o, string name) => o == null ? default : (T)o.GetType().GetField(name, all)?.GetValue(o);
                float speed = Field<float>(areaBuff, "MetersPerRound"), radius = Field<float>(areaBuff, "Radius");
                var buff = Field<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff>(areaBuff, "Buff");
                Check(profile != null && Math.Abs(profile.AreaMetersPerRound - 3.048f) < 0.01f && areaBuff != null &&
                      Math.Abs(speed - 3.048f) < 0.01f && radius > 6f && radius < 6.2f,
                      $"Cloudkill: area drifts {profile?.AreaMetersPerRound:0.###} m/round; its buff {buff?.name} radius " +
                      $"{radius:0.###} m, speed {speed:0.###} m/round");
                var still = blueprints.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "Grease");
                Check(still != null && AbilityProfile.Get(still).AreaMetersPerRound == 0f,
                      "Grease: a still area reads no drift");

                // --- 3. The stay rule ---
                float centre = MovingAreaRules.StayRounds(0f, 0f, 0f, 1f, 3.048f, 6.096f, 10f);
                float behind = MovingAreaRules.StayRounds(0f, -6.5f, 0f, 1f, 3.048f, 6.096f, 10f);
                Check(Math.Abs(centre - 2f) < 0.01f && behind == 0f && MovingAreaRules.StayRounds(0f, 0f, 0f, 0f, 0f, 6f, 7f) == 7f,
                      $"a Cloudkill cloud covers a unit at its centre {centre:0.##} rounds, one just behind it {behind:0.##}; a still area keeps the cap");

                // --- 4. Compiled routes ---
                Check(Calls(typeof(TacticalEngine), "TryPeriodicDamage", "MovingAreaStay") &&
                      Calls(typeof(TacticalEngine), "MovingAreaStay", "StayRounds") &&
                      Calls(typeof(TacticalEngine), "Execute", "MovingAreaAim") &&
                      Calls(typeof(TacticalEngine), "MovingAreaAim", "YawTowards"),
                      "the area-buff value caps rounds by MovingAreaStay, and Execute aims a drifting area away from its caster");
                Check(Calls(typeof(TacticalEngine), "Execute", "RegisterPendingProjectile") &&
                      Calls(typeof(AoeDangerAnalyzer), "PendingOnWay", "PendingCovers") &&
                      Calls(typeof(AoeDangerAnalyzer), "PendingCovers", "ReachesAt"),
                      "a real-time cone or line is registered as pending at issue and walks are tested by its native recipient query");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V060-REVIEW6 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
