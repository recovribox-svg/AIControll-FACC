// ★ v1.0.6 (review3 playtest): what an aura does to a unit each round, read from the area's own actions. An aura comes from a
// buff or feature, not from a spell the engine has analysed, so its danger was its descriptor's ("Death": 0.8) at 100 %
// ("no save known"): a Bodak's gaze read the same for a Ferocious Skeletal Champion, immune to energy drain, as for Orvath,
// although the game first picks one of two outcomes (the other does nothing) and then rolls a Fortitude save.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        private static readonly Dictionary<BlueprintAbilityAreaEffect, bool> s_AuraReads = new Dictionary<BlueprintAbilityAreaEffect, bool>();

        /// <summary>Everything the aura does to a unit is read by the affliction walk: damage, drains, control and poisons, behind
        /// saves, conditions and random branches. Once per blueprint.</summary>
        internal static bool AuraIsRead(BlueprintAbilityAreaEffect blueprint)
        {
            if (blueprint == null) return false;
            if (s_AuraReads.TryGetValue(blueprint, out bool known)) return known;
            bool read = true, harm = false;
            try
            {
                foreach (var component in blueprint.ComponentsArray)
                {
                    if (component == null) continue;
                    if (component.GetType() == typeof(AbilityAreaEffectRunAction))
                    {
                        var run = (AbilityAreaEffectRunAction)component;
                        read &= AuraActionsRead(run.UnitEnter, ref harm, 0) && AuraActionsRead(run.UnitExit, ref harm, 0) &&
                                AuraActionsRead(run.UnitMove, ref harm, 0) && AuraActionsRead(run.Round, ref harm, 0);
                    }
                    else read &= Analysis.AoeDangerAnalyzer.IsAreaSetupComponent(component.GetType());
                    if (!read) break;
                }
            }
            catch
            {
                read = false;
            }
            return s_AuraReads[blueprint] = read && harm;
        }

        private static bool AuraActionsRead(ActionList list, ref bool harm, int depth)
        {
            if (list?.Actions == null) return true;
            if (depth > 8) return false;
            foreach (var action in list.Actions)
            {
                switch (action)
                {
                    case null:
                    case ContextActionRemoveBuff _:
                    case ContextActionRemoveBuffSingleStack _:
                    case ContextActionRemoveSelf _:
                    case ContextActionSpawnFx _:
                        break;
                    // ★ v1.0.7 review3: an ability cast only to leave a marker (Tabletop Tweaks gives a Vescavor's gibber immunity so).
                    case ContextActionCastSpell cast:
                        if (!CastOnlyMarks(cast.Spell, depth)) return false;
                        break;
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional:
                        if (!AuraActionsRead(conditional.IfTrue, ref harm, depth + 1) || !AuraActionsRead(conditional.IfFalse, ref harm, depth + 1)) return false;
                        break;
                    case ContextActionSavingThrow save:
                        if (!AuraActionsRead(save.Actions, ref harm, depth + 1)) return false;
                        break;
                    case ContextActionConditionalSaved saved:
                        if (!AuraActionsRead(saved.Failed, ref harm, depth + 1) || !AuraActionsRead(saved.Succeed, ref harm, depth + 1)) return false;
                        break;
                    case ContextActionRandomize random:
                        var branches = AbilityProfile.RandomBranchesOf(random);
                        if (branches.Count == 0) return false;
                        foreach (var branch in branches)
                            if (!AuraActionsRead(branch.Key, ref harm, depth + 1)) return false;
                        break;
                    case ContextActionDealDamage deal:
                        if (deal.Value?.DiceCountValue?.ValueType != ContextValueType.Simple ||
                            deal.Value.BonusValue?.ValueType != ContextValueType.Simple) return false;
                        harm = true;
                        break;
                    case ContextActionApplyBuff apply:
                        if (apply.ToCaster || apply.Buff == null) return false;
                        if (IsMarkerBuff(apply.Buff)) break;
                        if (AbilityProfile.BuffControl(apply.Buff) == ControlStrength.None &&
                            apply.Buff.GetComponent<Kingmaker.Designers.Mechanics.Buffs.BuffPoisonStatDamage>() == null) return false;
                        harm = true;
                        break;
                    default:
                        return false;
                }
            }
            return true;
        }

        /// <summary>A buff that does nothing by itself (the day's immunity after a passed save), or only ends itself after the fight.</summary>
        internal static bool IsMarkerBuff(BlueprintBuff buff) =>
            (buff.ComponentsArray ?? Array.Empty<BlueprintComponent>()).All(c => c == null || c is Kingmaker.UnitLogic.Buffs.Components.IsPositiveEffect ||
                c is Kingmaker.Blueprints.Classes.Spells.SpellDescriptorComponent ||
                c is Kingmaker.Designers.Mechanics.Facts.CombatStateTrigger trigger && OnlyEndsItself(trigger.CombatStartActions) && OnlyEndsItself(trigger.CombatEndActions));

        private static bool OnlyEndsItself(ActionList list) => list?.Actions == null || list.Actions.All(a => a == null || a is ContextActionRemoveSelf);

        /// <summary>★ v1.0.7 review3: the ability's whole effect is marker buffs on its target: it does no harm.</summary>
        internal static bool CastOnlyMarks(BlueprintAbility ability, int depth)
        {
            if (ability?.ComponentsArray == null) return false;
            bool any = false;
            foreach (var component in ability.ComponentsArray)
            {
                if (component == null || component is Kingmaker.Blueprints.Classes.Spells.SpellDescriptorComponent) continue;
                if (component.GetType() != typeof(Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction)) return false;
                bool harm = false;
                if (!AuraActionsRead(((Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction)component).Actions, ref harm, depth + 1) || harm) return false;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// The danger level (AuraRules.DangerLevel) of one round of <paramref name="aura"/> for <paramref name="victim"/>: its
        /// round actions, and those of entering it when the victim is not inside, under the aura's own context and save DC; its
        /// conditions by the game's checks where they only read (a passed save's immunity, the creature types it spares).
        /// Null when something in it is not read. <paramref name="entryStop"/>: the chance that entering it takes the victim's
        /// actions at once (★ v1.0.7 review3: a Vrock sent at a Vescavor Royal Guard was confused on the first metre);
        /// <paramref name="entryTurn"/>: that it then attacks whoever stands nearest (the Vrock struck Camellia twice).
        /// </summary>
        internal static float? AuraDanger(UnitEntityData victim, AreaEffectEntityData aura, bool inside, out float entryStop, out float entryTurn)
        {
            entryStop = entryTurn = 0f;
            var blueprint = aura?.Blueprint;
            if (victim == null || !AuraIsRead(blueprint)) return null;
            var context = aura.Context;
            int dc = context?.Params?.DC ?? 0;
            var source = context?.MaybeCaster;
            Affliction round, entry;
            using (ContextData<AreaEffectContextData>.Request().Setup(aura))
            {
                ReadAuraActions(blueprint, victim, dc, source, context, inside, out round, out entry);
            }
            entryStop = Math.Max(0f, Math.Min(1f, entry.HardChance));
            entryTurn = Math.Max(0f, Math.Min(1f, entry.TurnChance));
            // Entering and the round after give the same control (a Vescavor's confusion, replaced, not added): one of them counts.
            entry.Control = Math.Max(0f, entry.Control - round.Control);
            round.Add(entry, 1f);
            return AuraRules.DangerLevel(AfflictionShare(round, victim), round.HitPoints / Math.Max(1f, victim.HPLeft));
        }

        /// <summary>
        /// What the area's round and its entry do. ★ v1.0.7 review3: a mod that replaces an area's actions may leave the old ones
        /// "disabled" beside them (Tabletop Tweaks' gibber). The game does not look at that mark on an area and runs both, but the
        /// second finds what the first left (the confusion, the immunity) and does nothing more: the larger of the two counts,
        /// not their sum.
        /// </summary>
        private static void ReadAuraActions(BlueprintAbilityAreaEffect blueprint, UnitEntityData victim, int dc, UnitEntityData source,
                                            MechanicsContext context, bool inside, out Affliction round, out Affliction entry)
        {
            round = new Affliction();
            entry = new Affliction();
            Affliction oldRound = null, oldEntry = null;
            foreach (var component in blueprint.ComponentsArray)
            {
                if (!(component is AbilityAreaEffectRunAction run)) continue;
                if (run.Disabled && oldRound == null) { oldRound = new Affliction(); oldEntry = new Affliction(); }
                WalkAffliction(run.Round, victim, dc, 1f, null, run.Disabled ? oldRound : round, 0, source, false, context);
                if (!inside) WalkAffliction(run.UnitEnter, victim, dc, 1f, null, run.Disabled ? oldEntry : entry, 0, source, false, context);
            }
            if (oldRound == null) return;
            if (oldRound.Size > round.Size) round = oldRound;
            if (oldEntry.Size > entry.Size) entry = oldEntry;
        }
    }
}
