// ★ v1.0.3 mod compatibility: what TacticalEngine.BuffExtras.cs needs of the attack routine already read and of the target.
using System;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Parts;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        /// <summary>The share of the read routine's attacks made with the off hand's weapon, or with weapons of no hand.</summary>
        internal static float HandShareOf(WeaponAttackEstimate quote, UnitEntityData unit, EnchantedHand hand)
        {
            if (!(quote?.RoutineIdentity is AttackRoutine routine) || unit?.Body == null) return 0f;
            var main = unit.Body.PrimaryHand?.MaybeWeapon;
            var off = unit.Body.SecondaryHand?.MaybeWeapon;
            int own = 0;
            foreach (var line in routine.Lines)
                if (hand == EnchantedHand.Off ? off != null && line.Weapon == off : line.Weapon != main && line.Weapon != off) own++;
            return BuffExtraRules.HandShare(own, routine.Lines.Count);
        }

        /// <summary>The damage reduction the read routine's first attack loses on each hit.</summary>
        internal static float ReductionLost(WeaponAttackEstimate quote)
        {
            if (!(quote?.RoutineIdentity is AttackRoutine routine) || routine.Lines.Count == 0) return 0f;
            var line = routine.Lines[0];
            return Math.Max(0f, Math.Min(line.DamageReduction, line.RawPerHit) * line.PhysicalFactor);
        }

        /// <summary>The miss chance concealment gives the target against this attacker now, by the game's own rule.</summary>
        internal static float ConcealmentMiss(UnitEntityData attacker, UnitEntityData target)
        {
            try
            {
                switch (UnitPartConcealment.Calculate(attacker, target, attack: true))
                {
                    case Concealment.Partial: return 0.2f;
                    case Concealment.Total: return 0.5f;
                }
            }
            catch { }
            return 0f;
        }

        /// <summary>The target halves what the weapon deals because the weapon is not ghost touch (AddIncorporealDamageDivisor).</summary>
        internal static bool GhostHalves(UnitEntityData target, Kingmaker.Items.ItemEntityWeapon weapon) =>
            (WeaponRealityOf(weapon) & Kingmaker.Enums.Damage.DamageRealityType.Ghost) == 0 &&
            HasFactComponent<Kingmaker.UnitLogic.FactLogic.AddIncorporealDamageDivisor>(target);

        /// <summary>The armour class a brilliant energy weapon ignores (RuleCalculateAC with BrilliantEnergy).</summary>
        internal static int ArmourAgainstBrilliant(UnitEntityData target)
        {
            int sum = 0;
            try
            {
                foreach (var m in target.Stats.AC.Modifiers)
                    switch (m.ModDescriptor)
                    {
                        case ModifierDescriptor.Armor:
                        case ModifierDescriptor.ArmorEnhancement:
                        case ModifierDescriptor.ArmorFocus:
                        case ModifierDescriptor.Shield:
                        case ModifierDescriptor.ShieldEnhancement:
                        case ModifierDescriptor.ShieldFocus:
                            sum += Math.Max(0, m.ModValue);
                            break;
                    }
            }
            catch { }
            return sum;
        }

        /// <summary>What a wound buff deals to the target each round, a save against it passed half the time.</summary>
        internal static float WoundPerRound(BlueprintBuff wound, UnitEntityData victim, int casterLevel, UnitEntityData source)
        {
            try
            {
                var plan = PeriodicPlanOf(wound);
                if (plan == null || !plan.Supported || plan.Round == null || victim == null || BuffBlockedFor(victim, wound, source)) return 0f;
                var tick = ReadPeriodicTick(plan.Round, save => 0.5f,
                    deal => new Affliction { HitPoints = KindOf(deal) == DealKind.HitPoints ? AfterTargetReduction(victim, deal, EvaluateDice(deal.Value, null, casterLevel)) : 0f },
                    apply => new Affliction());
                return Math.Max(0f, tick.Harm.HitPoints);
            }
            catch { return 0f; }
        }
    }
}
