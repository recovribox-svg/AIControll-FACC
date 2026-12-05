using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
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
        /// <summary>
        /// ★ v0.5.80 review2 (author request): <paramref name="ability"/> heals <paramref name="recipient"/>, read as the heal
        /// value reads it (ScoreAbility's healing block): one of its heals is on no branch the game rules out for that unit
        /// (AbilityProfile.AppliesTo), and an undead or construct recipient needs a branch that says it heals them (positive
        /// energy harms the undead). A Cure potion heals a living companion, an Inflict potion an undead one (a Lich, an undead
        /// companion), never the other way round. Without a recipient or an ability to read the branch with, a heal counts.
        /// </summary>
        internal static bool HealsRecipient(AbilityData ability, AbilityProfile profile, UnitEntityData recipient)
        {
            if (profile == null || profile.Heals.Count == 0) return false;
            if (recipient == null || ability == null) return true;
            bool any = false, branchSaysYes = false, directUnitHeal = false;
            foreach (var heal in profile.Heals)
            {
                var applies = profile.AppliesTo(heal, ability, recipient);
                if (applies == EffectApplies.No) continue;
                any = true;
                if (applies == EffectApplies.Yes) branchSaysYes = true;
                if (heal is Kingmaker.Designers.EventConditionActionSystem.Actions.HealUnit) directUnitHeal = true;
            }
            if (!any) return false;
            return branchSaysYes || directUnitHeal || !AbilityClassifier.IsUndeadOrConstruct(recipient);
        }

        // ★ v0.5.80 review: whether a quick-slot potion restores HP (used to reserve the last heal potion and to avoid
        // handing a healing potion to an ally that still has one in its own belt).
        // ★ v0.5.80 review2: one that heals its holder (HealsRecipient: an Inflict potion is no healing potion for the living).
        private static bool IsHealingPotion(ItemEntityUsable item, UnitEntityData holder)
        {
            var blueprint = item?.Blueprint;
            if (blueprint == null || blueprint.Type != UsableItemType.Potion || blueprint.Ability == null) return false;
            return HealsRecipient(item.Ability?.Data, AbilityProfile.Get(blueprint.Ability), holder);
        }

        /// <summary>
        /// ★ v0.5.50 review (author request): <paramref name="target"/> holds the potion a hand-over would give (the same item,
        /// another potion of the same ability, or ★ v0.5.80: any healing potion when giving a healing potion) in one of its
        /// quick slots, and can drink it itself (PotionHandoffRules.RecipientDrinksOwn). A downed or helpless ally cannot
        /// drink: the hand-over stays. Read only: the recipient's quick slots, no list built.
        /// ★ v0.5.80 review2: "healing" for that recipient (HealsRecipient), on both sides.
        /// </summary>
        private static bool RecipientDrinksOwn(UnitEntityData target, AbilityData handoff)
        {
            try
            {
                if (target == null || handoff?.Blueprint == null) return false;
                var given = (handoff.SourceItem as ItemEntityUsable)?.Blueprint;
                bool isHeal = HealsRecipient(handoff, AbilityProfile.Get(handoff.Blueprint), target);
                bool holds = false;
                var slots = target.Body?.QuickSlots;
                if (slots != null)
                    foreach (var slot in slots)
                    {
                        if (!(slot?.MaybeItem is ItemEntityUsable item) || item.Count <= 0) continue;
                        var blueprint = item.Blueprint;
                        if (blueprint == null || blueprint.Type != UsableItemType.Potion) continue;
                        if (blueprint == given || blueprint.Ability == handoff.Blueprint ||
                            (isHeal && IsHealingPotion(item, target))) { holds = true; break; }
                    }
                return PotionHandoffRules.RecipientDrinksOwn(holds, holds && CanDrinkOwnPotion(target));
            }
            catch { return false; }
        }

        // ★ v0.5.80 review: count total healing potion charges in quick slots so a companion keeps at least its last one.
        // ★ v0.5.80 review2: potions that heal this unit (IsHealingPotion).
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
                    if (IsHealingPotion(item, unit)) total += item.Count;
                }
                return total;
            }
            catch { return 0; }
        }

        // ★ v0.5.80 review2: the hand-over gives away a potion that heals the giver (the one the reserve keeps).
        private static bool IsHealingPotionHandoff(AbilityData ability, AbilityProfile profile, UnitEntityData giver) =>
            ability != null && ability.PotionForOther && HealsRecipient(ability, profile, giver);

        /// <summary>
        /// ★ v0.5.80 review2 (author request): healing an ally with an item the giver must walk up to use: a potion handed
        /// over, a healing scroll or a healing wand (a scroll's Cure is a touch spell, as is a wand's). These take the hand-over's
        /// walking rules (AllowHealItemApproach, the unexposed-side search, no Mobility for them). Not on an enemy (a Cure scroll
        /// used against undead is an attack), not on the giver itself (no walk). Spellbook spells and abilities are not items:
        /// their walks keep the ordinary risk price.
        /// </summary>
        private static bool IsGuardedHealItemUse(TacticalContext ctx, AbilityData ability, AbilityProfile profile, UnitEntityData target)
        {
            if (ability == null || target == null || target == ctx.Unit || ctx.Unit.IsEnemy(target)) return false;
            if (!HealsRecipient(ability, profile, target)) return false;
            if (ability.PotionForOther) return true;
            var type = (ability.SourceItem as ItemEntityUsable)?.Blueprint?.Type;
            return type == UsableItemType.Scroll || type == UsableItemType.Wand;
        }

        // ★ v0.5.80 review: backline/ranged/support/badly-hurt companions must not wade into melee to hand off a potion.
        private static bool IsBacklineOrSquishyForHandoff(TacticalContext ctx) =>
            PureMagePolicy.IsActive(ctx.Settings) || ctx.HasRangedWeapon ||
            ctx.Settings.RangePreference == RangePreference.Ranged ||
            ctx.Settings.Role == AIRole.Support || BadlyHurt(ctx);

        // ★ v0.5.80 review: gate healing-potion handoff approaches (pre-candidate and after RepriceRealPaths).
        // ★ v0.5.80 review2 (author request): and healing scrolls and wands used on an ally (IsGuardedHealItemUse).
        private static bool AllowHealItemApproach(TacticalContext ctx, UnitEntityData target, Disengage risk, Vector3 spot)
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
        /// ★ v0.5.80 review2 (author request): an area heal too, for each hurt ally it reaches (AreaHealRecipients).
        /// </summary>
        private static void NotePendingHeal(UnitEntityData unit, Candidate c, UnitCommand command)
        {
            try
            {
                if (!CombatMemory.IsRealTime || command == null || c?.Kind != CandidateKind.Ability || c.Ability == null) return;
                var profile = AbilityProfile.Get(c.Ability);
                if (profile == null || profile.Heals.Count == 0) return;
                if (profile.IsAoE)
                {
                    var heals = AreaHealRecipients(unit, c, profile);
                    if (heals.Count > 0) CombatMemory.NotePendingHeals(unit, heals, command);
                    return;
                }
                var target = c.Target;
                if (target == null || unit.IsEnemy(target)) return;
                float heal = CombatMath.EstimateAbilityHeal(c.Ability, profile, target);
                if (heal > 0f) CombatMemory.NotePendingHeal(unit, target, heal, command);
            }
            catch (Exception ex) { Main.Verbose($"[Heal] pending heal note: {ex.Message}"); }
        }

        /// <summary>
        /// ★ v0.5.80 review2: the hurt party members an area heal reaches where it lands, with what it is expected to heal each
        /// (the heal value's own reading): within its radius of where it is aimed (a ground-aimed burst's point, the target, the
        /// point, or the caster), allowed by its target filter (AbilityProfile.AreaReaches) and on a branch that heals them
        /// (HealsRecipient: an undead ally in a positive-energy burst is not healed). Downed allies count; projectile-shaped
        /// areas (cones, lines) are left out. Read once, when the order is issued.
        /// </summary>
        private static List<KeyValuePair<UnitEntityData, float>> AreaHealRecipients(UnitEntityData unit, Candidate c, AbilityProfile profile)
        {
            var result = new List<KeyValuePair<UnitEntityData, float>>();
            if (profile.IsProjectileArea || !(profile.AoERadius > 0f) ||
                profile.AoETargets == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy) return result;
            Vector3 center = c.Burst?.Point ?? c.Target?.Position ?? c.Point ?? unit.Position;
            foreach (var ally in Kingmaker.Game.Instance.State.Units)
            {
                if (ally?.Descriptor?.State == null || ally.Descriptor.State.IsDead) continue;
                if (ally != unit && (unit.IsEnemy(ally) || !ally.IsPlayerFaction)) continue;
                if (ally.HPLeft >= ally.MaxHP) continue;
                if (Vector3.Distance(ally.Position, center) > profile.AoERadius + ally.Corpulence) continue;
                if (!profile.AreaReaches(c.Ability, ally) || !HealsRecipient(c.Ability, profile, ally)) continue;
                float heal = CombatMath.EstimateAbilityHeal(c.Ability, profile, ally);
                if (heal > 0f) result.Add(new KeyValuePair<UnitEntityData, float>(ally, heal));
            }
            return result;
        }
    }
}
