using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class AbilityProfile
    {
        private static readonly IReadOnlyList<BlueprintBuff> NoChoices = Array.Empty<BlueprintBuff>();

        /// <summary>
        /// ★ Spell Dance (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md §2): the choice buffs this ability ends on its
        /// caster when it is used, when it is one of a set of choices (the Spell Dancer's Blur, Haste, Dimension Door and
        /// Freedom of Movement). A choice buff only grants abilities (AddFacts); each choice ability removes every choice
        /// buff (ContextActionRemoveBuff on the caster), so using one gives up the others. Read from the structure, never by
        /// name. Empty for any other ability.
        /// </summary>
        internal IReadOnlyList<BlueprintBuff> ConsumesChoices { get; private set; } = NoChoices;

        /// <summary>★ Spell Dance: ending its choice set is all the ability does besides its delivery (the dance's Door).</summary>
        internal bool OnlyEndsChoices { get; private set; }

        /// <summary>
        /// ★ Spell Dance: the choices the buff this ability applies hands out when it starts, each behind the talent that
        /// unlocks it (SpellDanceMainBuff: AddFactContextActions.Activated, Conditional on ContextConditionHasFact, applying a
        /// choice buff). Empty for any other ability.
        /// </summary>
        internal IReadOnlyList<KeyValuePair<BlueprintUnitFact, BlueprintBuff>> GrantsChoices { get; private set; } =
            Array.Empty<KeyValuePair<BlueprintUnitFact, BlueprintBuff>>();

        /// <summary>★ Spell Dance: the buff that carries the choices (the dance itself); null for any other ability.</summary>
        internal BlueprintBuff ChoiceCarrier { get; private set; }

        private void ReadChoiceSet()
        {
            var removed = new List<BlueprintBuff>(CasterRemovedBuffs);
            // A personal ability's target is its caster: its target removals are taken off the caster too.
            if (Blueprint.Range == AbilityRange.Personal)
                foreach (var buff in RemovedBuffs)
                    if (!removed.Contains(buff)) removed.Add(buff);
            var choices = removed.Where(IsChoiceBuff).Distinct().ToList();
            if (choices.Count >= 2 && choices.Any(b => ChoiceGrants(b, Blueprint)))
            {
                ConsumesChoices = choices;
                OnlyEndsChoices = RemovesBuffs && RemovedDescriptors == 0 && removed.All(choices.Contains) &&
                    m_ActionTypes.All(t => t == nameof(ContextActionRemoveBuff)) &&
                    Damage.Count == 0 && Heals.Count == 0 && CasterHeals.Count == 0 && TargetBuffs.Count == 0 &&
                    CasterBuffs.Count == 0 && !Summons && !Dispels && !Enchants && Maneuvers.Count == 0 && !IsWeaponAttack &&
                    Extensions.Count == 0 && !RestoresStatsOrLevels;
            }

            // The dance: a buff it applies hands out choice buffs when it starts.
            foreach (var carrier in TargetBuffs.Concat(CasterBuffs))
            {
                var granted = ChoicesHandedOut(carrier);
                if (granted.Count == 0) continue;
                GrantsChoices = granted;
                ChoiceCarrier = carrier;
                break;
            }
        }

        /// <summary>A buff whose every component is AddFacts of abilities: it does nothing but lend them.</summary>
        internal static bool IsChoiceBuff(BlueprintBuff buff)
        {
            if (buff == null || buff.ComponentsArray.Length == 0) return false;
            foreach (var component in buff.ComponentsArray)
            {
                if (component == null) continue;
                if (component.GetType() != typeof(AddFacts)) return false;
                var facts = ((AddFacts)component).Facts;
                if (facts.Length == 0) return false;
                foreach (var fact in facts)
                    if (!(fact is BlueprintAbility)) return false;
            }
            return true;
        }

        /// <summary>The abilities a choice buff lends.</summary>
        internal static IEnumerable<BlueprintAbility> ChoiceAbilities(BlueprintBuff buff)
        {
            if (buff == null) yield break;
            foreach (var component in buff.ComponentsArray)
                if (component is AddFacts add && add.GetType() == typeof(AddFacts))
                    foreach (var fact in add.Facts)
                        if (fact is BlueprintAbility ability) yield return ability;
        }

        private static bool ChoiceGrants(BlueprintBuff buff, BlueprintAbility ability) => ChoiceAbilities(buff).Contains(ability);

        /// <summary>
        /// The choice buffs <paramref name="carrier"/> applies when it starts: AddFactContextActions.Activated, each one a
        /// Conditional on one talent (ContextConditionHasFact, not negated) whose true branch applies the choice buff. A
        /// branch whose buff is missing from the game data applies nothing and is skipped.
        /// </summary>
        private static List<KeyValuePair<BlueprintUnitFact, BlueprintBuff>> ChoicesHandedOut(BlueprintBuff carrier)
        {
            var result = new List<KeyValuePair<BlueprintUnitFact, BlueprintBuff>>();
            if (carrier == null) return result;
            foreach (var component in carrier.ComponentsArray)
            {
                if (!(component is AddFactContextActions start) ||
                    start.GetType() != typeof(AddFactContextActions)) continue;
                foreach (var action in start.Activated?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>())
                {
                    if (!(action is Conditional branch) || branch.GetType() != typeof(Conditional) ||
                        branch.ConditionsChecker?.Conditions?.Length != 1 ||
                        !(branch.ConditionsChecker.Conditions[0] is ContextConditionHasFact talent) || talent.Not ||
                        talent.Fact == null || branch.IfFalse?.Actions?.Length > 0 || branch.IfTrue?.Actions?.Length != 1 ||
                        !(branch.IfTrue.Actions[0] is ContextActionApplyBuff apply) || apply.Buff == null ||
                        !IsChoiceBuff(apply.Buff)) continue;
                    result.Add(new KeyValuePair<BlueprintUnitFact, BlueprintBuff>(talent.Fact, apply.Buff));
                }
            }
            return result;
        }
    }
}
