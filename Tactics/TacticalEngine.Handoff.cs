using System;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.Items.Slots;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands.Base;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ v0.5.50 review (author request): <paramref name="target"/> holds the potion a hand-over would give (the same item,
        /// or another potion of the same ability) in one of its quick slots, and can drink it itself
        /// (PotionHandoffRules.RecipientDrinksOwn). In the v0.5.50 log Wenduag, who carried Cure Critical Wounds and was
        /// fighting, was handed one by Camellia, the Cambion Bard and Lann at once. A downed or helpless ally cannot drink:
        /// the hand-over stays. Read only: the recipient's quick slots, no list built.
        /// </summary>
        private static bool RecipientDrinksOwn(UnitEntityData target, AbilityData handoff)
        {
            try
            {
                if (target == null || handoff?.Blueprint == null) return false;
                var given = (handoff.SourceItem as ItemEntityUsable)?.Blueprint;
                bool holds = false;
                var slots = target.Body?.QuickSlots;
                if (slots != null)
                    foreach (var slot in slots)
                    {
                        if (!(slot?.MaybeItem is ItemEntityUsable item) || item.Count <= 0) continue;
                        var blueprint = item.Blueprint;
                        if (blueprint == null || blueprint.Type != UsableItemType.Potion) continue;
                        if (blueprint == given || blueprint.Ability == handoff.Blueprint) { holds = true; break; }
                    }
                return PotionHandoffRules.RecipientDrinksOwn(holds, holds && CanDrinkOwnPotion(target));
            }
            catch { return false; }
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
