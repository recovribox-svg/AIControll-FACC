// ★ v0.3.28 test 13 (author's request): ability damage and negative levels read by the game's rules (ValueModel.Drain.cs
// says what they are worth). A ContextActionDealDamage is one of three kinds (its private m_Type): hit-point damage, ability
// damage (RuleDealStatDamage: AbilityType, Drain) or energy drain (RuleDrainEnergy: negative levels). Until test 12 every one
// was estimated as hit-point damage of its dice, through the target's damage reduction and energy resistance.
using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Mechanics.Actions;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        internal enum DealKind { HitPoints, AbilityDamage, EnergyDrain }

        private static readonly Dictionary<ContextActionDealDamage, DealKind> s_DealKinds = new Dictionary<ContextActionDealDamage, DealKind>();

        /// <summary>The kind of <paramref name="deal"/> (its m_Type), once per action; hit points when it cannot be read.</summary>
        internal static DealKind KindOf(ContextActionDealDamage deal)
        {
            if (deal == null || DealDamageType == null) return DealKind.HitPoints;
            if (s_DealKinds.TryGetValue(deal, out var kind)) return kind;
            string type = DealDamageType.GetValue(deal)?.ToString();
            kind = type == "AbilityDamage" ? DealKind.AbilityDamage : type == "EnergyDrain" ? DealKind.EnergyDrain : DealKind.HitPoints;
            if (s_DealKinds.Count > 4096) s_DealKinds.Clear();
            s_DealKinds[deal] = kind;
            return kind;
        }

        /// <summary>The target's current score of <paramref name="stat"/>; 0 when it has none (a disabled score).</summary>
        internal static int AbilityScore(UnitEntityData unit, StatType stat)
        {
            try
            {
                // RuleDealStatDamage needs an enabled attribute (ModifiableValueAttributeStat.Enabled).
                var value = unit?.Stats?.GetStat(stat) as ModifiableValueAttributeStat;
                return value == null || !value.Enabled ? 0 : Math.Max(0, value.ModifiedValue);
            }
            catch { return 0; }
        }

        /// <summary>★ v0.3.70 features6 review: the unit's negative levels and character level (0 and 1 when unread).</summary>
        internal static void ReadDrain(UnitEntityData unit, out int drained, out int level)
        {
            drained = 0;
            level = 1;
            try
            {
                level = Math.Max(1, unit?.Descriptor?.Progression?.CharacterLevel ?? 1);
                drained = unit?.Get<Kingmaker.UnitLogic.Parts.UnitPartNegativeLevels>()?.Count ?? 0;
            }
            catch { }
        }

        /// <summary>Read the native accumulated count without creating a part or caching mutable victim state.</summary>
        internal static int LevelsBeforeDrainDeath(UnitEntityData unit)
        {
            int level = Math.Max(1, unit?.Descriptor?.Progression?.CharacterLevel ?? 1);
            int drained = unit?.Get<Kingmaker.UnitLogic.Parts.UnitPartNegativeLevels>()?.Count ?? 0;
            return ValueModel.LevelsBeforeDrainDeath(level, drained);
        }

        /// <summary>
        /// The game would refuse <paramref name="unit"/> this ability damage (AddImmunityToAbilityScoreDamage on its facts: the
        /// score listed, or every score when none is; damage, or drain too when it says so). A component with an ignore rule
        /// (some casters or descriptors get through) is read as not immune - the estimate keeps the damage rather than miss it.
        /// </summary>
        internal static bool AbilityDamageImmune(UnitEntityData unit, StatType stat, bool drain)
        {
            if (unit == null) return false;
            return FrameCached($"stat-immune|{unit.UniqueId}|{stat}|{drain}", () =>
            {
                bool immune = false;
                try
                {
                    Kingmaker.Utility.UnitDescription.UnitDescriptionHelper.VisitComponents<Kingmaker.UnitLogic.FactLogic.AddImmunityToAbilityScoreDamage>(
                        unit, (c, f) =>
                        {
                            if (c.UseIgnoreRule || drain && !c.Drain) return;
                            if (c.StatTypes == null || c.StatTypes.Length == 0 || Array.IndexOf(c.StatTypes, stat) >= 0) immune = true;
                        });
                }
                catch { }
                return immune ? 1 : 0;
            }) != 0;
        }

        /// <summary>The game would refuse <paramref name="unit"/> negative levels (AddImmunityToEnergyDrain on its facts: Death Ward,
        /// undead and construct traits).</summary>
        internal static bool EnergyDrainImmune(UnitEntityData unit)
        {
            if (unit == null) return false;
            return FrameCached($"drain-immune|{unit.UniqueId}", () =>
            {
                bool immune = false;
                try
                {
                    Kingmaker.Utility.UnitDescription.UnitDescriptionHelper.VisitComponents<Kingmaker.UnitLogic.FactLogic.AddImmunityToEnergyDrain>(
                        unit, (c, f) => immune = true);
                }
                catch { }
                return immune ? 1 : 0;
            }) != 0;
        }

        /// <summary>
        /// What <paramref name="amount"/> (the action's dice average: points of ability damage, or negative levels) of a
        /// non-hit-point <paramref name="deal"/> is worth in hit points on <paramref name="target"/> (ValueModel.Drain.cs);
        /// 0 when the target is immune or has no such score.
        /// </summary>
        internal static float DrainEquivalent(ContextActionDealDamage deal, DealKind kind, float amount, UnitEntityData target)
        {
            if (target == null || !(amount > 0f)) return 0f;
            try
            {
                if (kind == DealKind.AbilityDamage)
                {
                    if (AbilityDamageImmune(target, deal.AbilityType, deal.Drain)) return 0f;
                    return ValueModel.AbilityDamageEquivalent(amount, AbilityScore(target, deal.AbilityType), target.HPLeft);
                }
                if (kind == DealKind.EnergyDrain)
                {
                    if (EnergyDrainImmune(target)) return 0f;
                    return ValueModel.EnergyDrainEquivalent(amount, LevelsBeforeDrainDeath(target), target.HPLeft);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] drain estimate on {target.CharacterName}: {ex.Message}");
            }
            return 0f;
        }

        private static readonly StatType[] DrainableAttributes =
        {
            StatType.Strength, StatType.Dexterity, StatType.Constitution,
            StatType.Intelligence, StatType.Wisdom, StatType.Charisma
        };

        /// <summary>
        /// ★ v0.5.0 roadmap (Batch 7D): true when any enabled attribute score has suffered ability damage/drain and
        /// stands at the lethality cliff (&lt;= 4) or half+ lost (UnitState.MarkedForDeath kills at score &lt;= 0).
        /// </summary>
        internal static bool IsCriticallyStatDrained(UnitEntityData unit, out StatType worstStat, out int worstScore, out int worstLoss)
        {
            worstStat = StatType.Unknown;
            worstScore = int.MaxValue;
            worstLoss = 0;
            if (unit?.Stats == null) return false;
            bool critical = false;
            try
            {
                for (int i = 0; i < DrainableAttributes.Length; i++)
                {
                    var statType = DrainableAttributes[i];
                    var attr = unit.Stats.GetStat(statType) as ModifiableValueAttributeStat;
                    if (attr == null || !attr.Enabled) continue;
                    int loss = Math.Max(0, attr.Damage) + Math.Max(0, attr.Drain);
                    if (loss <= 0) continue;
                    int score = Math.Max(0, attr.ModifiedValue);
                    if (DrainAndPounceRules.IsCriticallyStatDrained(score, loss) &&
                        (!critical || score < worstScore))
                    {
                        critical = true;
                        worstStat = statType;
                        worstScore = score;
                        worstLoss = loss;
                    }
                }
            }
            catch { }
            return critical;
        }

        /// <summary>★ v1.0.3 review4: the negative levels one weapon hit of <paramref name="attacker"/>'s is expected to give
        /// <paramref name="victim"/>; 0 for none or when it is immune.</summary>
        internal static float OnHitNegativeLevels(UnitEntityData attacker, UnitEntityData victim)
        {
            if (attacker == null || victim == null || EnergyDrainImmune(victim) || !HasHitAfflictions(attacker)) return 0f;
            return Math.Max(0f, OnHitAffliction(attacker, victim)?.NegativeLevels ?? 0f);
        }

        /// <summary>
        /// ★ v0.5.0 roadmap (Batch 7D): expected per-round negative-level HP equivalent from <paramref name="attacker"/>'s
        /// weapon hits on <paramref name="victim"/> (for Death Ward / EnergyDrainImmunity protection pricing).
        /// Returns 0 when <paramref name="victim"/> is already immune to energy drain.
        /// </summary>
        internal static float OnHitEnergyDrainHp(UnitEntityData attacker, UnitEntityData victim)
        {
            if (attacker == null || victim == null || EnergyDrainImmune(victim) || !HasHitAfflictions(attacker)) return 0f;
            try
            {
                var aff = OnHitAffliction(attacker, victim);
                if (aff == null || !(aff.NegativeLevels > 0f)) return 0f;
                var est = EstimateWeaponAttack(attacker, victim, full: true);
                if (est == null) return 0f;
                float hits = 0f;
                if (est.LineHits != null && est.LineHits.Length > 0)
                {
                    for (int i = 0; i < est.LineHits.Length; i++) hits += est.LineHits[i];
                }
                else
                {
                    hits = est.FirstHitChance;
                }
                if (!(hits > 0f)) return 0f;
                return ValueModel.EnergyDrainEquivalent(aff.NegativeLevels * hits, LevelsBeforeDrainDeath(victim), Math.Max(1f, victim.HPLeft));
            }
            catch
            {
                return 0f;
            }
        }
    }
}
