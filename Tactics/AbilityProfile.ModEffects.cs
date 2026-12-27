// ★ v1.0.3 (mod compatibility): effects the readers met first in other mods' content, read by their structure.
//  - A summon that brings one of several creatures (ContextActionRandomize over ContextActionSpawnMonster, possibly behind the
//    caster's skill check: WorldCrawl's Gates and Celestial Plea). Each creature counts with its chance.
//  - A volley: one ranged attack on every enemy of an area (ContextActionRangedAttack under AbilityTargetsAround).
//  - A single shot resolved against touch armour class (Pinpoint Targeting: the shooter gets AttackTypeChange Ranged -> Touch,
//    then a hidden ability delivers one weapon attack).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.ElementsSystem;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class AbilityProfile
    {
        private const int MaxSpawnBranches = 64;

        /// <summary>The chance of each randomly chosen spawn action; an action not listed always runs.</summary>
        internal readonly Dictionary<ContextActionSpawnMonster, float> SpawnChances = new Dictionary<ContextActionSpawnMonster, float>(0);

        internal float SpawnChance(ContextActionSpawnMonster spawn) => SpawnChances.TryGetValue(spawn, out float chance) ? chance : 1f;

        /// <summary>One ranged weapon attack on each enemy of its area.</summary>
        internal bool RangedVolley { get; private set; }

        /// <summary>Burn it heals without a condition (Water Dancer's Ki Cooling); 0 for Soul Power, which needs its corpses.</summary>
        internal int PlainBurnHeal { get; private set; }

        private static int ReadPlainBurnHeal(BlueprintAbility blueprint)
        {
            if (blueprint == null || blueprint.GetComponent<AbilityTargetsAround>() != null) return 0;
            var actions = blueprint.GetComponent<AbilityEffectRunAction>()?.Actions?.Actions;
            if (actions == null) return 0;
            int sum = 0;
            foreach (var action in actions)
                if (action is Kingmaker.UnitLogic.Class.Kineticist.Actions.ContextActionHealBurn heal && heal.Value != null &&
                    heal.Value.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Simple)
                    sum += Math.Max(0, heal.Value.Value);
            return sum;
        }

        /// <summary>It gives its user a whole new turn's actions (Isekai's Chrono Surge), read by name.</summary>
        internal bool RefundsActions { get; private set; }

        private static bool ReadActionRefund(BlueprintAbility blueprint) =>
            blueprint?.Range == AbilityRange.Personal &&
            blueprint.GetComponent<AbilityEffectRunAction>()?.Actions?.Actions is GameAction[] actions && actions.Length == 1 &&
            actions[0]?.GetType().FullName == "IsekaiMod.Content.Constellations.ContextActionChronoSurge";

        /// <summary>One ranged weapon attack against touch armour class.</summary>
        internal bool TouchShot { get; private set; }

        private static bool IsAlternative(GameAction action) =>
            action is ContextActionRandomize || action is ContextActionSkillCheck || action.GetType().Name == "ContextActionSkillCheckCaster";

        /// <summary>
        /// Reads <paramref name="action"/> as a choice between summons: true when any of its outcomes spawns a creature. The
        /// skill check's result is not known here, so its different outcomes count alike.
        /// </summary>
        private bool TryReadRandomSummon(GameAction action, EffectGuard[] guards)
        {
            if (!IsAlternative(action)) return false;
            var found = new List<KeyValuePair<ContextActionSpawnMonster, float>>();
            CollectSpawns(action, 1f, found, 0);
            if (found.Count == 0) return false;
            Summons = true;
            foreach (var pair in found)
            {
                var spawn = pair.Key;
                if (!SummonedUnits.Contains(spawn.Blueprint)) SummonedUnits.Add(spawn.Blueprint);
                if (!SpawnChances.ContainsKey(spawn))
                {
                    if (SpawnActions.Count >= MaxSpawnBranches) continue;
                    SpawnActions.Add(spawn);
                    SpawnChances[spawn] = 0f;
                    m_Guards[spawn] = guards;
                }
                SpawnChances[spawn] = Math.Min(1f, SpawnChances[spawn] + pair.Value);
            }
            return true;
        }

        private static void CollectSpawns(GameAction action, float chance, List<KeyValuePair<ContextActionSpawnMonster, float>> found, int depth)
        {
            if (action == null || depth > 6 || !(chance > 0f)) return;
            if (action is ContextActionSpawnMonster spawn)
            {
                if (spawn.Blueprint != null) found.Add(new KeyValuePair<ContextActionSpawnMonster, float>(spawn, chance));
                return;
            }
            if (action is ContextActionRandomize random)
            {
                if (!(RandomBranches?.GetValue(random) is Array branches) || BranchAction == null || BranchWeight == null) return;
                float total = 0f;
                foreach (var branch in branches)
                    if (branch != null) total += Math.Max(0, (int)BranchWeight.GetValue(branch));
                foreach (var branch in branches)
                {
                    if (branch == null) continue;
                    float share = total >= 1f ? Math.Max(0, (int)BranchWeight.GetValue(branch)) / total : 1f / branches.Length;
                    CollectSpawns((BranchAction.GetValue(branch) as ActionList)?.Actions, chance * share, found, depth + 1);
                }
                return;
            }
            var lists = ChildActionLists(action).Where(l => l != null && l.Length > 0).ToList();
            float each = IsAlternative(action) && lists.Count > 0 ? chance / lists.Count : chance;
            foreach (var list in lists) CollectSpawns(list, each, found, depth + 1);
        }

        private static void CollectSpawns(GameAction[] actions, float chance, List<KeyValuePair<ContextActionSpawnMonster, float>> found, int depth)
        {
            if (actions == null) return;
            foreach (var action in actions) CollectSpawns(action, chance, found, depth);
        }

        private static bool ReadRangedVolley(BlueprintAbility blueprint)
        {
            var around = blueprint?.GetComponent<AbilityTargetsAround>();
            var run = blueprint?.GetComponent<AbilityEffectRunAction>()?.Actions?.Actions;
            return around != null && around.Targets == TargetType.Enemy && run != null && run.Length == 1 &&
                   run[0]?.GetType() == typeof(ContextActionRangedAttack) && run[0] is ContextActionRangedAttack shot &&
                   !shot.SelectNewTarget && !shot.AutoHit && !shot.FullAttack && !shot.AutoCritThreat && !shot.AutoCritConfirmation;
        }

        private static bool ReadTouchShot(BlueprintAbility blueprint)
        {
            var actions = blueprint?.GetComponent<AbilityEffectRunAction>()?.Actions?.Actions;
            if (actions == null || actions.Length < 2 || !blueprint.CanTargetEnemies || blueprint.CanTargetFriends) return false;
            bool touch = false, shot = false;
            foreach (var action in actions)
                switch (action)
                {
                    case ContextActionApplyBuff apply when apply.ToCaster && apply.Buff != null:
                        touch |= apply.Buff.GetComponents<AttackTypeChange>().Any(c => c.NewType == AttackType.Touch || c.NewType == AttackType.RangedTouch);
                        break;
                    case ContextActionCastSpell cast when !cast.CastByTarget && cast.Spell != null &&
                                                          cast.Spell.GetComponent<AbilityDeliverAttackWithWeapon>() != null:
                        var effect = cast.Spell.GetComponent<AbilityEffectRunAction>()?.Actions?.Actions;
                        if (effect != null && effect.Length > 0) return false;
                        shot = true;
                        break;
                    default:
                        return false;
                }
            return touch && shot;
        }
    }
}
