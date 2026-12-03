using System;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Owlcat.Runtime.Core.Utils;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ Flash Step (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md §3): what the Stormwalker's attack after its
        /// teleport is worth at <paramref name="landing"/>, as the game delivers it (AbilityCustomFlashStep.Deliver):
        /// <list type="bullet">
        /// <item>The target is the enemy nearest the caster among those its group remembers (SelectTarget on
        ///   Caster.Memory.Enemies, mechanics distance from the landing). That list keeps corpses and any unit the game counts
        ///   as an enemy, so the attack goes wherever the game would send it, not to the enemy the teleport is for.</item>
        /// <item>The attack is a single one (AbilityDeliverAttackWithWeapon: UnitAttack, IsSingleAttack), started only when
        ///   the target is already within the first weapon's reach with sight (UnitCommand.Start checks IsUnitCloseEnough
        ///   and interrupts otherwise: it never walks).</item>
        /// <item>Flash Shot adds a second attack on the same enemy; after a kill the game picks the corpse again, so both
        ///   count on one target with the overkill lost (FlashStepRules.Attacks).</item>
        /// </list>
        /// Priced as the decision prices a single attack (DamageValue, AttackWeight, WakeFactor); a ranged attack in an enemy's
        /// reach provokes at the landing. Zero when no attack would land. <paramref name="refusal"/> names a target AI Control
        /// must never attack (a dominated ally): the teleport is then not offered there.
        /// </summary>
        private static float FlashStepAttackValue(TacticalContext ctx, AbilityData ability, Vector3 landing,
                                                  out UnitEntityData target, out string refusal)
        {
            target = null;
            refusal = null;
            var flash = AbilityProfile.Get(ability)?.FlashStep;
            if (flash == null) return 0f;
            var unit = ctx.Unit;
            target = FlashStepTarget(unit, landing);
            if (target == null) return 0f;
            if (ctx.TurnedAllies.Contains(target) || IsTurnedAlly(target))
            {
                refusal = $"its attack would strike {target.CharacterName}, a dominated ally";
                return 0f;
            }
            if (target.Descriptor.State.IsDead || target.View == null || unit.View == null) return 0f;
            var weapon = unit.GetFirstWeapon();
            if (weapon == null) return 0f;
            float radius = UnitAttack.GetApproachRadius(weapon, unit, target);
            var eye = unit.EyePosition - unit.Position;
            if (!UnitCommand.IsUnitCloseEnough(target.Position, landing, landing + eye, radius, true, 0f)) return 0f;
            var est = CombatMath.EstimateWeaponAttack(unit, target, full: false);
            if (est == null) return 0f;
            int attacks = FlashStepRules.Attacks(flash.FlashShot != null && unit.Descriptor.HasFact(flash.FlashShot));
            float value = DamageValue(target, est, attacks) * AttackWeight(ctx, target, est.IsRanged) *
                          WakeFactor(target, est.ExpectedDamage * attacks);
            if (est.IsRanged && ProvokeObserver.WeaponProvokes(unit, est.Weapon))
            {
                var provoke = AttackRollProvokeRisk(ctx, landing, attacks);
                if (provoke != null) value = value * (1f - provoke.StopChance) - provoke.Cost;
            }
            return value;
        }

        /// <summary>AbilityCustomFlashStep.SelectTarget from the landing (FlashStepRules.NearestIndex keeps its tie order).</summary>
        private static UnitEntityData FlashStepTarget(UnitEntityData caster, Vector3 landing)
        {
            var enemies = caster.Memory?.Enemies;
            if (enemies == null) return null;
            UnitEntityData nearest = null;
            float best = 0f;
            foreach (var info in enemies)
            {
                var unit = info?.Unit;
                if (unit == null) continue;
                float distance = GeometryUtils.MechanicsDistance(landing, unit.Position);
                if (nearest == null || best > distance) { nearest = unit; best = distance; }
            }
            return nearest;
        }

        /// <summary>
        /// The Flash Step's part of a teleport option at a spot, or null when its attack must not be made there.
        /// Zero value for any other teleport.
        /// </summary>
        private static float? FlashStepPart(TacticalContext ctx, AbilityData ability, Vector3 at, out UnitEntityData target,
                                             out string refusal)
        {
            target = null;
            refusal = null;
            if (AbilityProfile.Get(ability)?.FlashStep == null) return 0f;
            float value;
            try { value = FlashStepAttackValue(ctx, ability, at, out target, out refusal); }
            catch (Exception ex)
            {
                Main.Verbose($"[Teleport] {ability.Name}: Flash Step attack unread: {ex.Message}");
                refusal = "its attack could not be read";
                return null;
            }
            return refusal != null ? (float?)null : value;
        }

        private static string FlashStepTag(UnitEntityData target, float value) =>
            target == null ? ", no enemy to attack" :
            value > 0f ? $", attacks {target.CharacterName} {value:F1}" : $", its attack on {target.CharacterName} would not land";
    }
}
