// ★ v1.0.3 (player report 12: "Outflank and teamwork positioning ignored"): what a flank is worth to units with teamwork
// feats. The native effects read the target's flanked state as it is now (UnitCombatState.IsFlanked), so an attack that would
// make the flank was priced without them, and Precise Strike (RulePrepareDamage, a rule the damage read skips) never counted:
// - OutflankAttackBonus (Outflank, Freebooter's Bond): a melee bonus with another engager holding the feat, or Solo Tactics;
// - MadDogPackTactics: +2 when the unit's pet or master engages the target too;
// - OutflankDamageBonus (Song of the People, the comrades' chainmail): damage against a flanked target;
// - PreciseStrike: precision dice, under the same fortification roll as sneak dice (RuleAttackRoll).
// Read only; the facts are scanned once a frame per unit, and most units have none.
using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        /// <summary>What a flank adds to each melee attack: attack bonus, damage per hit, precision damage per hit.</summary>
        private struct TeamFlank
        {
            public int Attack;
            public float Damage, Precision;
            public bool Any => Attack != 0 || Damage != 0f || Precision != 0f;
        }

        private static readonly Dictionary<UnitEntityData, List<KeyValuePair<EntityFact, BlueprintComponent>>> TeamFacts =
            new Dictionary<UnitEntityData, List<KeyValuePair<EntityFact, BlueprintComponent>>>();
        private static int s_TeamFactsFrame = -1;

        /// <summary>The unit's active teamwork components that act on a flanked target; null when it has none.</summary>
        private static List<KeyValuePair<EntityFact, BlueprintComponent>> TeamFactsOf(UnitEntityData unit)
        {
            if (s_TeamFactsFrame != Time.frameCount) { TeamFacts.Clear(); s_TeamFactsFrame = Time.frameCount; }
            if (TeamFacts.TryGetValue(unit, out var known)) return known;
            List<KeyValuePair<EntityFact, BlueprintComponent>> found = null;
            foreach (var fact in unit.Facts.List)
            {
                var components = (fact?.Blueprint as BlueprintScriptableObject)?.ComponentsArray;
                if (components == null || !fact.Active) continue;
                foreach (var component in components)
                {
                    if (!(component is OutflankAttackBonus || component is MadDogPackTactics ||
                          component is OutflankDamageBonus || component is PreciseStrike) || component.Disabled) continue;
                    if (found == null) found = new List<KeyValuePair<EntityFact, BlueprintComponent>>();
                    found.Add(new KeyValuePair<EntityFact, BlueprintComponent>(fact, component));
                }
            }
            return TeamFacts[unit] = found;
        }

        /// <summary>
        /// What <paramref name="unit"/>'s teamwork facts add against a flanked <paramref name="target"/>. <paramref name="joining"/>:
        /// a unit that will engage the target with this attack, besides those engaging it now. <paramref name="native"/>: the
        /// target is flanked already, so the native attack and damage rules have the bonuses (all but Precise Strike's dice).
        /// </summary>
        private static TeamFlank TeamFlankOf(UnitEntityData unit, UnitEntityData target, UnitEntityData joining, bool native)
        {
            var team = new TeamFlank();
            try
            {
                var facts = TeamFactsOf(unit);
                if (facts == null) return team;
                bool solo = unit.State.Features.SoloTactics;
                bool Mate(Func<UnitEntityData, bool> is_)
                {
                    if (joining != null && joining != unit && is_(joining)) return true;
                    foreach (var engager in target.CombatState.EngagedBy)
                        if (engager != null && engager != unit && is_(engager)) return true;
                    return false;
                }
                foreach (var pair in facts)
                {
                    if (pair.Value is PreciseStrike precise)
                    {
                        if (solo || Mate(e => e.Descriptor.HasFact(precise.PreciseStrikeFact)))
                            team.Precision += Average(precise.Damage.Dice) + precise.Damage.Bonus;
                        continue;
                    }
                    if (native) continue;
                    if (pair.Value is OutflankAttackBonus outflank)
                    {
                        if (solo || Mate(e => e.Descriptor.HasFact(outflank.OutflankFact)))
                            team.Attack += outflank.AttackBonus * pair.Key.GetRank();
                    }
                    else if (pair.Value is MadDogPackTactics)
                    {
                        if (Mate(e => e.IsPet && e.Master == unit || unit.IsPet && e == unit.Master)) team.Attack += 2;
                    }
                    else if (pair.Value is OutflankDamageBonus comrades)
                    {
                        team.Damage += comrades.DamageBonus;
                        if (solo || comrades.OutflankFact != null && Mate(e => e.Descriptor.HasFact(comrades.OutflankFact)))
                            team.Damage += comrades.IncreasedDamageBonus;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] teamwork flank {unit?.CharacterName}->{target?.CharacterName}: {ex.Message}");
                return new TeamFlank();
            }
            return team;
        }
    }
}
