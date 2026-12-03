using System;
using System.Collections.Generic;
using System.Reflection;
using Kingmaker;
using Kingmaker.AreaLogic.SummonPool;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ v0.5.50 review: the summon cap of Isekai's Create High Tier Undead: Death Knight (and Shadow Extraction). The
        /// optional reader recognises only this exact type and field layout, as the Tome burn reader does; another shape
        /// is not read (the summon keeps its old price) and no Isekai code runs.
        /// </summary>
        internal const string IsekaiSummonCapType = "IsekaiMod.Components.ContextActionEnforceShadowExtractionCap";

        private sealed class SummonCapLayout
        {
            public FieldInfo FixedCap, Pool, Units, LegacyPools, AfterSpawn;
        }

        private static readonly Dictionary<Type, SummonCapLayout> s_SummonCapLayouts = new Dictionary<Type, SummonCapLayout>();

        private static SummonCapLayout SummonCapLayoutOf(Type type)
        {
            if (type == null || type.FullName != IsekaiSummonCapType) return null;
            if (s_SummonCapLayouts.TryGetValue(type, out var known)) return known;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var layout = new SummonCapLayout
            {
                FixedCap = type.GetField("FixedCap", flags),
                Pool = type.GetField("m_SummonPool", flags),
                Units = type.GetField("m_ShadowUnits", flags),
                LegacyPools = type.GetField("m_LegacySummonPools", flags),
                AfterSpawn = type.GetField("AfterSpawn", flags),
            };
            bool exact = layout.FixedCap?.FieldType == typeof(int) && layout.Pool?.FieldType == typeof(BlueprintSummonPoolReference) &&
                         layout.Units?.FieldType == typeof(BlueprintUnitReference[]) && layout.AfterSpawn?.FieldType == typeof(bool) &&
                         (layout.LegacyPools == null || layout.LegacyPools.FieldType == typeof(BlueprintSummonPoolReference[]));
            if (!exact)
            {
                layout = null;
                AbilityDiscovery.ReportOnce("summoncap|layout", $"[Summon] {IsekaiSummonCapType}: field layout not recognised - its cap is not read");
            }
            s_SummonCapLayouts[type] = layout;
            return layout;
        }

        /// <summary>
        /// The native pool limit (ContextActionSpawnMonster.RunAction): with UseLimitFromSummonPool and a pool limit, a
        /// full pool spawns nothing.
        /// </summary>
        private static bool SpawnPoolFull(ContextActionSpawnMonster spawn)
        {
            try
            {
                var pool = spawn?.SummonPool;
                if (pool == null || !spawn.UseLimitFromSummonPool || pool.Limit <= 0) return false;
                var live = Game.Instance?.SummonPools?.GetPool(pool);
                return live != null && live.Count >= pool.Limit;
            }
            catch { return false; }
        }

        /// <summary>
        /// What a cap on the caster's creatures takes away when <paramref name="count"/> new <paramref name="kind"/> arrive,
        /// in shares of a new one (SummonCapRules): the oldest it dismisses, each worth its hit points left for the rounds it
        /// still had of the new one's <paramref name="roundsNew"/>. The Death Knight's cap is 2 and a new one dismisses the
        /// oldest: with two healthy Death Knights standing (every overlord fight of the v0.5.50 log) a third adds nothing.
        /// 0 when the ability has no cap the reader knows.
        /// </summary>
        private static float SummonCapLoss(TacticalContext ctx, AbilityProfile profile, BlueprintUnit kind, float count, float roundsNew,
                                           out string note)
        {
            note = null;
            if (profile.SummonCaps.Count == 0 || kind == null) return 0f;
            float lost = 0f;
            try
            {
                foreach (var cap in profile.SummonCaps)
                {
                    var layout = SummonCapLayoutOf(cap?.GetType());
                    if (layout == null) continue;
                    var units = (BlueprintUnitReference[])layout.Units.GetValue(cap);
                    if (units != null && units.Length > 0 && Array.FindIndex(units, u => u != null && u.Guid == kind.AssetGuid) < 0) continue;
                    var poolBlueprint = ((BlueprintSummonPoolReference)layout.Pool.GetValue(cap))?.Get();
                    var pools = Game.Instance?.SummonPools;
                    var pool = poolBlueprint != null ? pools?.GetPool(poolBlueprint) : null;
                    if (pool == null) continue;   // the native action returns without a pool
                    var standing = new List<UnitEntityData>();
                    void Collect(ISummonPool source)
                    {
                        if (source?.Units == null) return;
                        foreach (var unit in source.Units)
                        {
                            if (unit?.Descriptor == null || unit.Descriptor.State.IsDead || standing.Contains(unit)) continue;
                            if (units != null && units.Length > 0 &&
                                Array.FindIndex(units, u => u != null && u.Guid == (unit.Blueprint?.AssetGuid ?? BlueprintGuid.Empty)) < 0) continue;
                            if (unit.Get<UnitPartSummonedMonster>()?.Summoner?.UniqueId != ctx.Unit.UniqueId) continue;
                            standing.Add(unit);
                        }
                    }
                    if (units != null && units.Length > 0 && layout.LegacyPools?.GetValue(cap) is BlueprintSummonPoolReference[] legacy)
                        foreach (var reference in legacy)
                        {
                            var other = reference?.Get();
                            if (other != null && other != poolBlueprint) Collect(pools.GetPool(other));
                        }
                    Collect(pool);
                    int limit = SummonCapRules.ResolveCap((int)layout.FixedCap.GetValue(cap), Level(ctx.Unit));
                    bool afterSpawn = (bool)layout.AfterSpawn.GetValue(cap);
                    int arriving = Math.Max(1, (int)Math.Round(count));
                    int dismissed = afterSpawn
                        ? SummonCapRules.CountToDismiss(standing.Count + arriving, limit, true)
                        : SummonCapRules.CountToDismiss(standing.Count, limit, false);
                    float share = 0f;
                    for (int i = 0; i < dismissed; i++)
                    {
                        if (i >= standing.Count) { share += 1f; continue; }   // the new ones go too
                        var old = standing[i];
                        float hp = CombatMath.RealHpBeforeDown(old) / Math.Max(1, old.MaxHP);
                        share += SummonCapRules.DismissedShare(hp, SummonRoundsLeft(old, roundsNew), roundsNew);
                    }
                    if (dismissed > 0)
                        note = $"cap {limit}: {standing.Count} standing, dismisses {Math.Min(dismissed, standing.Count)} (worth {share:0.##} of a new one)";
                    lost = Math.Max(lost, share);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Summon] cap unreadable: {ex.Message}");
                return 0f;
            }
            return Math.Min(lost, count);
        }

        /// <summary>The rounds a summoned creature has left (its SummonedUnitBuff), at most <paramref name="cap"/>.</summary>
        private static float SummonRoundsLeft(UnitEntityData unit, float cap)
        {
            try
            {
                var buff = unit.Buffs.GetBuff(Game.Instance.BlueprintRoot.SystemMechanics.SummonedUnitBuff);
                if (buff == null || buff.IsPermanent) return cap;
                return Math.Min(cap, (float)buff.TimeLeft.TotalSeconds / 6f);
            }
            catch { return cap; }
        }
    }
}
