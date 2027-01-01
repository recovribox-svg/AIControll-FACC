// ★ v1.0.6 review3: damage reads for mods' own attacks (TacticalEngine.ModActions.cs), by the game's damage rule on the target
// (DamagePreview: nothing is dealt and no protection is spent).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        /// <summary>The first damage of a weapon's hit on <paramref name="target"/> without its attack roll: the blast of an exploding gun,
        /// or (<paramref name="diceOnly"/>) the dice a further hit of a Dead Shot adds.</summary>
        internal static float WeaponDiceDamage(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, bool diceOnly = false)
        {
            try
            {
                var first = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon)).DamageDescription.FirstOrDefault();
                if (first == null) return 0f;
                if (diceOnly) return Average(first.Dice) * (HitsOnTarget.TryGetValue($"{unit.UniqueId}|{target.UniqueId}|{weapon.UniqueId}", out var hit) && hit.Read ? hit.PhysicalFactor : 1f);
                return MeanDamage(unit, target, weapon, () => first.CreateDamage());
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] weapon dice {unit?.CharacterName}->{target?.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>Energy dice that reach the target whatever roll delivers them, after its resistances.</summary>
        internal static float EnergyDiceDamage(UnitEntityData unit, UnitEntityData target, DamageEnergyType energy, DiceFormula dice)
        {
            try
            {
                return MeanDamage(unit, target, null, () => new DamageTypeDescription { Type = DamageType.Energy, Energy = energy }.CreateDamage(dice, 0));
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] energy dice {unit?.CharacterName}->{target?.CharacterName}: {ex.Message}");
                return Average(dice);
            }
        }

        private static float MeanDamage(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, Func<BaseDamage> create)
        {
            float sum = 0f;
            foreach (var calculation in new[] { DamageCalculationType.Minimized, DamageCalculationType.Maximized })
            {
                var damage = create();
                if (damage == null) return 0f;
                damage.CalculationType.Set(calculation, null);
                var bundle = weapon != null ? new DamageBundle(weapon, damage) : new DamageBundle(damage);
                sum += DamagePreview.Calculate(unit, target, bundle).CalculatedDamage.Sum(v => v.FinalValue);
            }
            return sum / 2f;
        }

        /// <summary>A blow with the butt of a gun: the wielder's melee bonus and the gun's enhancement against ordinary armour class.</summary>
        internal static float GunButtHitChance(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon gun)
        {
            int bonus = unit.Stats.BaseAttackBonus.ModifiedValue + unit.Stats.Strength.Bonus + unit.Stats.AdditionalAttackBonus.ModifiedValue + gun.EnchantmentValue;
            int armor = Rulebook.Trigger(new RuleCalculateAC(unit, target, AttackType.Melee)).Result;
            return HitProbability(bonus, armor) * LandsPastDefences(unit, target);
        }

        /// <summary>The chance the shot of a gunslinger's deed lets its effects through: they need the hit, and - some of them - a target
        /// sneak attacks work on. 1 for a deed that needs no hit.</summary>
        /// <summary>★ v1.0.8 review2: the chance of the attack roll an ability makes as a condition of its effects, with the weapon the
        /// condition names or the one in hand.</summary>
        private static float RollConditionChance(UnitEntityData caster, UnitEntityData target, AbilityProfile profile)
        {
            if (target == null) return 0f;
            var weapon = Made((AbilityProfile.ModField(profile.RollCondition, "Weapon") as Kingmaker.Blueprints.BlueprintItemWeaponReference)?.Get()) ??
                         (AbilityProfile.ModField(profile.RollCondition, "CanBeRanged") is true ? caster.GetFirstWeapon() : caster.GetThreatHandMelee()?.Weapon);
            if (weapon == null) return 0f;
            int bonus = Rulebook.Trigger(new RuleCalculateAttackBonus(caster, target, weapon, 0)).Result;
            int armor = Rulebook.Trigger(new RuleCalculateAC(caster, target, ModdedFirearms.AttackTypeOf(caster, target, weapon))).Result;
            return UnityEngine.Mathf.Clamp(HitProbability(bonus, armor), 0.05f, 0.95f) * LandsPastDefences(caster, target);
        }

        internal static float GunShotDelivery(UnitEntityData caster, UnitEntityData target, AbilityProfile profile)
        {
            if (profile.GunShot == GunShotKind.None || profile.GunShot == GunShotKind.Miss || profile.GunShot == GunShotKind.Air) return 1f;
            if (profile.GunShot == GunShotKind.Weapon) return target == null ? 0f : EstimateWeaponAttack(caster, target, full: false)?.FirstHitChance ?? 0f;
            var gun = ModdedFirearms.HeldGun(caster);
            if (gun == null || target == null) return 0f;
            if (profile.GunShotNeedsSneak && ImmuneToPrecision(target)) return 0f;
            if (profile.GunShot == GunShotKind.Whip) return GunButtHitChance(caster, target, gun);
            return EstimateWeaponAttack(caster, target, full: false)?.FirstHitChance ?? 0f;
        }
    }
}
