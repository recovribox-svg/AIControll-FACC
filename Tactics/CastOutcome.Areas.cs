// ★ v0.8.0 review2 (review1 playtest): did a lingering area the AI cast put its effect on any enemy? (AreaDeliveryRules)
using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class CastOutcome : IAreaEffectHandler, IAreaEffectEnterHandler
    {
        private sealed class AreaWatch
        {
            public UnitEntityData Caster;
            public string Name;
            public string Key;
            public HashSet<BlueprintAbilityAreaEffect> Blueprints;
            public double IssuedAt;
            public Vector3 Aim;
            public AreaEffectEntityData Area;
            public double SpawnedAt;
            public Vector3 SpawnedAt3;
            public bool Destroyed;
            public int EnemiesEntered, EnemiesAffected, AlliesAffected;
        }

        private static readonly List<AreaWatch> AreaWatches = new List<AreaWatch>();
        /// <summary>"caster|ability" → lingering areas of it that reached no enemy this fight.</summary>
        private static readonly Dictionary<string, int> AreaFailures = new Dictionary<string, int>();

        private static void ClearAreas()
        {
            AreaWatches.Clear();
            AreaFailures.Clear();
        }

        private static string AreaKey(UnitEntityData caster, AbilityData ability) =>
            $"{caster?.UniqueId}|{ability?.Blueprint?.AssetGuid}{FusionOf(ability)}";

        /// <summary>
        /// Follow a cast whose lingering area is valued for the buff it puts on enemies inside (AbilityProfile.AreaBuffs):
        /// Cloudkill, Stinking Cloud. Judged once the area spawned: reached as soon as that buff is on an enemy; missed
        /// when a round passed (or the area ended) without it.
        /// </summary>
        public static void BeginArea(UnitEntityData caster, AbilityData ability, AbilityProfile profile, Vector3 aim)
        {
            try
            {
                if (caster == null || ability?.Blueprint == null || profile == null || profile.AreaBuffs.Count == 0) return;
                if (!(profile.HarmfulEffects || profile.DealsDamage)) return;
                var blueprints = new HashSet<BlueprintAbilityAreaEffect>(profile.SpawnedAreas);
                if (blueprints.Count == 0) return;
                if (AreaWatches.Count >= AreaDeliveryRules.MaxWatches) AreaWatches.RemoveAt(0);
                AreaWatches.Add(new AreaWatch
                {
                    Caster = caster, Name = ability.Name, Key = AreaKey(caster, ability), Blueprints = blueprints,
                    IssuedAt = Now, Aim = aim
                });
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Cast] area watch: {ex.Message}");
            }
        }

        /// <summary>The caster's lingering area of this ability reached no enemy twice this fight: not cast again by it.</summary>
        public static bool AreaBlocked(UnitEntityData caster, AbilityData ability)
        {
            if (caster == null || ability?.Blueprint == null || AreaFailures.Count == 0) return false;
            return AreaFailures.TryGetValue(AreaKey(caster, ability), out int n) && n >= FailuresBeforeBlock;
        }

        public void HandleAreaEffectSpawned(AreaEffectEntityData area)
        {
            if (AreaWatches.Count == 0 || area?.Blueprint == null) return;
            try
            {
                var caster = area.Context?.MaybeCaster;
                if (caster == null) return;
                foreach (var w in AreaWatches)
                {
                    if (w.Area != null || w.Caster != caster || !w.Blueprints.Contains(area.Blueprint)) continue;
                    w.Area = area;
                    w.SpawnedAt = Now;
                    w.SpawnedAt3 = area.Position;
                    return;
                }
            }
            catch { }
        }

        public void HandleAreaEffectDestroyed(AreaEffectEntityData area)
        {
            if (AreaWatches.Count == 0 || area == null) return;
            foreach (var w in AreaWatches)
                if (w.Area == area) w.Destroyed = true;
        }

        public void HandleUnitEnterAreaEffect(AreaEffectEntityData effect, UnitEntityData unit, bool wasAffected)
        {
            if (AreaWatches.Count == 0 || effect == null || unit == null) return;
            try
            {
                foreach (var w in AreaWatches)
                {
                    if (w.Area != effect) continue;
                    // AbilityAreaEffectBuff marks the buff it applies with the area (Buff.SourceAreaEffectId) before the
                    // enter event is raised: a unit immune to it carries none.
                    bool got = false;
                    foreach (var buff in unit.Buffs.RawFacts)
                        if (buff?.SourceAreaEffectId == effect.UniqueId) { got = true; break; }
                    if (w.Caster.IsEnemy(unit))
                    {
                        w.EnemiesEntered++;
                        if (got) w.EnemiesAffected++;
                    }
                    else if (got) w.AlliesAffected++;
                    return;
                }
            }
            catch { }
        }

        private static void SettleAreas()
        {
            if (AreaWatches.Count == 0) return;
            double now = Now;
            for (int i = AreaWatches.Count - 1; i >= 0; i--)
            {
                var w = AreaWatches[i];
                var step = AreaDeliveryRules.Judge(w.Area != null, w.Destroyed || (w.Area?.IsEnded ?? false), now - w.IssuedAt,
                                                   now - w.SpawnedAt, w.EnemiesAffected);
                if (step == AreaDeliveryRules.Step.Wait) continue;
                AreaWatches.RemoveAt(i);
                if (step == AreaDeliveryRules.Step.Drop) continue;
                if (step == AreaDeliveryRules.Step.Reached)
                {
                    Main.Verbose($"[Cast] {w.Caster.CharacterName}: {w.Name}'s area reached {w.EnemiesAffected} enemies" +
                                 (w.AlliesAffected > 0 ? $" and {w.AlliesAffected} allies" : ""));
                    continue;
                }
                AreaFailures.TryGetValue(w.Key, out int n);
                AreaFailures[w.Key] = ++n;
                string now3 = "";
                try { if (w.Area != null && !w.Area.IsEnded) now3 = $", now at {Fmt(w.Area.Position)}"; } catch { }
                Main.Log($"[Cast] {w.Caster.CharacterName}: {w.Name}'s area put its effect on no enemy in {now - w.SpawnedAt:0.#} s " +
                         $"({w.EnemiesEntered} enemies entered{(w.AlliesAffected > 0 ? $", {w.AlliesAffected} allies affected" : "")}; " +
                         $"aimed at {Fmt(w.Aim)}, spawned at {Fmt(w.SpawnedAt3)}{now3}) ({n}/{FailuresBeforeBlock}" +
                         (n >= FailuresBeforeBlock ? "; not cast again this fight" : "") + ")");
            }
        }

        private static string Fmt(Vector3 v) => $"({v.x:0.0},{v.y:0.0},{v.z:0.0})";
    }
}
