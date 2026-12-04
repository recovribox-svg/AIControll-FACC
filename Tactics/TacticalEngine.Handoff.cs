using System;
using System.Linq;
using CompanionAI_Pathfinder.Settings;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.Items.Slots;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands.Base;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        // ★ v0.5.80 review: whether a potion blueprint restores HP (used to reserve last heal potion and avoid
        // handing a healing potion to an ally that still has one in its own belt).
        private static bool IsHealingPotion(BlueprintItemEquipmentUsable blueprint) =>
            blueprint != null && blueprint.Type == UsableItemType.Potion && blueprint.Ability != null &&
            (AbilityProfile.Get(blueprint.Ability)?.Heals.Count ?? 0) > 0;

        /// <summary>
        /// ★ v0.5.50 review (author request): <paramref name="target"/> holds the potion a hand-over would give (the same item,
        /// another potion of the same ability, or ★ v0.5.80: any healing potion when giving a healing potion) in one of its
        /// quick slots, and can drink it itself (PotionHandoffRules.RecipientDrinksOwn). A downed or helpless ally cannot
        /// drink: the hand-over stays. Read only: the recipient's quick slots, no list built.
        /// </summary>
        private static bool RecipientDrinksOwn(UnitEntityData target, AbilityData handoff)
        {
            try
            {
                if (target == null || handoff?.Blueprint == null) return false;
                var given = (handoff.SourceItem as ItemEntityUsable)?.Blueprint;
                bool isHeal = (AbilityProfile.Get(handoff.Blueprint)?.Heals.Count ?? 0) > 0;
                bool holds = false;
                var slots = target.Body?.QuickSlots;
                if (slots != null)
                    foreach (var slot in slots)
                    {
                        if (!(slot?.MaybeItem is ItemEntityUsable item) || item.Count <= 0) continue;
                        var blueprint = item.Blueprint;
                        if (blueprint == null || blueprint.Type != UsableItemType.Potion) continue;
                        if (blueprint == given || blueprint.Ability == handoff.Blueprint ||
                            (isHeal && IsHealingPotion(blueprint))) { holds = true; break; }
                    }
                return PotionHandoffRules.RecipientDrinksOwn(holds, holds && CanDrinkOwnPotion(target));
            }
            catch { return false; }
        }

        // ★ v0.5.80 review: count total healing potion charges in quick slots so a companion keeps at least its last one.
        private static int CountQuickSlotHealingPotions(UnitEntityData unit)
        {
            try
            {
                var slots = unit?.Body?.QuickSlots;
                if (slots == null) return 0;
                int total = 0;
                foreach (var slot in slots)
                {
                    if (!(slot?.MaybeItem is ItemEntityUsable item) || item.Count <= 0) continue;
                    if (IsHealingPotion(item.Blueprint)) total += item.Count;
                }
                return total;
            }
            catch { return 0; }
        }

        private static bool IsHealingPotionHandoff(AbilityData ability, AbilityProfile profile) =>
            ability != null && ability.PotionForOther && profile != null && profile.Heals.Count > 0;

        // ★ v0.5.80 review: backline/ranged/support/badly-hurt companions must not wade into melee to hand off a potion.
        private static bool IsBacklineOrSquishyForHandoff(TacticalContext ctx) =>
            PureMagePolicy.IsActive(ctx.Settings) || ctx.HasRangedWeapon ||
            ctx.Settings.RangePreference == RangePreference.Ranged ||
            ctx.Settings.Role == AIRole.Support || BadlyHurt(ctx);

        // ★ v0.5.80 review: gate healing-potion handoff approaches (pre-candidate and after RepriceRealPaths).
        private static bool AllowPotionHandoffApproach(TacticalContext ctx, UnitEntityData target, Disengage risk, Vector3 spot)
        {
            bool backlineOrSquishy = IsBacklineOrSquishyForHandoff(ctx);
            bool targetDowned = ctx.DownedAllies.Contains(target);
            int attacks = risk?.Attacks ?? 0;
            bool inArea = risk?.Area != null;
            bool exposed = (risk?.Exposed ?? false) || ExposureCost(ctx, spot) > 0f ||
                           ctx.Enemies.Any(e => Threatens(e, ctx.Unit, spot));
            float dropChance = Math.Max(risk?.DropChance ?? 0f, StandingDropChance(ctx, ctx.Unit, spot, ctx.Unit, spot));
            return PotionHandoffRules.AllowApproach(true, backlineOrSquishy, targetDowned, attacks, exposed, inArea,
                                                    dropChance, RiskTolerance(ctx));
        }

        /// <summary>
        /// The unit can drink a potion of its own now or on its next action: conscious, not helpless, panicked or held by a
        /// condition that stops it starting a standard action (UnitState.CanAct's conditions; Nauseated starts only movement,
        /// UnitCommandController.ShouldStartCommand). Lying prone does not count: it stands up first.
        /// </summary>
        private static bool CanDrinkOwnPotion(UnitEntityData unit)
        {
            var state = unit?.Descriptor?.State;
            if (state == null || !state.IsConscious || state.IsHelpless || state.IsPanicked) return false;
            return !state.HasCondition(UnitCondition.Paralyzed) && !state.HasCondition(UnitCondition.Petrified) &&
                   !state.HasCondition(UnitCondition.Stunned) && !state.HasCondition(UnitCondition.Dazed) &&
                   !state.HasCondition(UnitCondition.CantAct) && !state.HasCondition(UnitCondition.Nauseated);
        }

        /// <summary>
        /// ★ v0.5.50 review (real time): a single-target heal ordered on an ally is noted with its expected amount while the
        /// order (or the walk to it) runs (CombatMemory.NotePendingHeal); the other units' heal valuation counts that HP as
        /// already on its way.
        /// </summary>
        private static void NotePendingHeal(UnitEntityData unit, Candidate c, UnitCommand command)
        {
            try
            {
                if (!CombatMemory.IsRealTime || command == null || c?.Kind != CandidateKind.Ability || c.Ability == null) return;
                var target = c.Target;
                if (target == null || unit.IsEnemy(target)) return;
                var profile = AbilityProfile.Get(c.Ability);
                if (profile == null || profile.Heals.Count == 0 || profile.IsAoE) return;
                float heal = CombatMath.EstimateAbilityHeal(c.Ability, profile, target);
                if (heal > 0f) CombatMemory.NotePendingHeal(unit, target, heal, command);
            }
            catch (Exception ex) { Main.Verbose($"[Heal] pending heal note: {ex.Message}"); }
        }
    }
}
