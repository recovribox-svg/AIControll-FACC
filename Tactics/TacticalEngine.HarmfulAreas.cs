// ★ v1.0.3 review5 (audit): the harm a toggle's area does to those in it - its buffs, by the failed save where it gives one
// (Frightening Tune, Fascinate, a dragon's frightful presence), and the damage it deals each round (Nimbus of Light on undead,
// Heart of Ira). Before, only a buff given without a save counted, at a flat quarter of each enemy's worth, and an area that
// works by saves or damage was never switched on.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>Damage an area deals each round, with the conditions on the way to it.</summary>
        private sealed class AreaHit
        {
            public ContextActionDealDamage Deal;
            public (ConditionsChecker Checker, bool Branch)[] Guards;
            public SavingThrowType Save = SavingThrowType.Unknown;
            public ContextActionSavingThrow SaveAction;
            /// <summary>Dealt only when the save fails.</summary>
            public bool OnFailedSave;
        }

        /// <summary>The share of a round's control left when any damage ends it: the party keeps attacking.</summary>
        private const float EndsOnDamageShare = 0.25f;

        /// <summary>A buff that only gives another, harmful one while it lasts (Frightening Tune's: Frightened) counts as that one.</summary>
        private static BlueprintBuff CarriedHarm(BlueprintBuff buff)
        {
            var components = buff?.ComponentsArray;
            if (components == null || components.Length != 1 || !(components[0] is AddFactContextActions facts) ||
                facts.NewRound?.HasActions == true || facts.Deactivated?.HasActions == true) return buff;
            BlueprintBuff carried = null;
            foreach (var action in facts.Activated?.Actions ?? Array.Empty<GameAction>())
            {
                if (action == null || action is ContextActionSpawnFx) continue;
                if (carried != null || !(action is ContextActionApplyBuff apply) || apply.ToCaster || !apply.AsChild) return buff;
                carried = apply.Buff;
            }
            return carried != null && AbilityProfile.IsHarmfulBuff(carried) ? carried : buff;
        }

        private static void ReadAreaHits(BlueprintAbilityAreaEffect area, List<AreaHit> hits)
        {
            foreach (var run in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction>())
                CollectHits(run.Round?.Actions, new List<(ConditionsChecker, bool)>(), hits, 0, null, false);
        }

        private static void CollectHits(GameAction[] actions, List<(ConditionsChecker, bool)> guards, List<AreaHit> hits, int depth,
                                        ContextActionSavingThrow save, bool failed)
        {
            if (actions == null || depth > 5) return;
            foreach (var action in actions)
                switch (action)
                {
                    case ContextActionDealDamage deal when CombatMath.IsHitPointDamage(deal):
                        hits.Add(new AreaHit { Deal = deal, Guards = guards.ToArray(), Save = save?.Type ?? SavingThrowType.Unknown, SaveAction = save, OnFailedSave = failed });
                        break;
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional:
                        CollectHits(conditional.IfTrue?.Actions, new List<(ConditionsChecker, bool)>(guards) { (conditional.ConditionsChecker, true) }, hits, depth + 1, save, failed);
                        CollectHits(conditional.IfFalse?.Actions, new List<(ConditionsChecker, bool)>(guards) { (conditional.ConditionsChecker, false) }, hits, depth + 1, save, failed);
                        break;
                    case ContextActionSavingThrow saving:
                        CollectHits(saving.Actions?.Actions, guards, hits, depth + 1, saving, failed);
                        break;
                    case ContextActionConditionalSaved saved:
                        CollectHits(saved.Failed?.Actions, guards, hits, depth + 1, save, true);
                        break;
                }
        }

        /// <summary>The context the game gives the area (AreaEffectsController.Spawn: a child of the toggle's buff), with its own DC and ranks.</summary>
        private static MechanicsContext AreaContext(UnitEntityData unit, BlueprintAbilityAreaEffect area, MechanicsContext parent)
        {
            try
            {
                var ctx = new MechanicsContext(unit, unit.Descriptor, area, parent);
                ctx.RecalculateAbilityParams();
                ctx.RecalculateRanks();
                return ctx;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Aura] {area.name}: {ex.Message}");
                return parent;
            }
        }

        private static float AreaSaveFails(BlueprintAbilityAreaEffect area, MechanicsContext ctx, SavingThrowType save, ContextActionSavingThrow action, UnitEntityData unit)
        {
            if (save == SavingThrowType.Unknown) return 1f;
            int? dc = null;
            if (action != null && action.HasCustomDC)
            {
                var custom = action.CustomDC;
                int read = custom?.ValueType == ContextValueType.Shared
                    ? (int)area.GetComponents<ContextCalculateSharedValue>().Where(s => s.ValueType == custom.ValueShared)
                               .Select(s => CombatMath.EvaluateDice(s.Value, ctx, 1) * (float)s.Modifier).DefaultIfEmpty(0f).First()
                    : CombatMath.EvaluateValue(custom, ctx, 0);
                if (read > 0) dc = read;
            }
            return CombatMath.SaveFailChance(ctx, save, unit, dc);
        }

        /// <summary>What the area takes from <paramref name="unit"/> over <paramref name="rounds"/> (damage-equivalent points).</summary>
        private static float AreaHarm(TacticalContext ctx, ToggleProfile p, MechanicsContext areaCtx, MechanicsContext toggleCtx,
                                      UnitEntityData unit, float rounds, Func<BlueprintBuff, bool> holds)
        {
            var buffs = new List<BlueprintBuff>();
            float chance = 0f;
            foreach (var grant in p.Grants)
            {
                if (!HarmfulGrant(grant) || holds(grant.Buff) || CombatMath.BuffImmune(unit, grant.Buff, null)) continue;
                float lands = GrantReaches(grant, toggleCtx, unit);
                if (lands > 0f) lands *= AreaSaveFails(p.Area, areaCtx, grant.Save, grant.SaveAction, unit);
                if (lands <= 0f) continue;
                chance = Math.Max(chance, lands * (EndsOnDamage(grant.Buff) ? EndsOnDamageShare : 1f));
                if (!buffs.Contains(grant.Buff)) buffs.Add(grant.Buff);
            }
            float harm = chance > 0f
                ? chance * HarmShareIn(ctx, areaCtx, unit, buffs) * CombatMath.ControlWorth(unit) * rounds * RoleWeight(ctx, RoleCategory.Control) : 0f;
            if (harm > 0f && CombatMath.IsDisabled(unit)) harm *= 0.4f;
            float dealt = 0f;
            foreach (var hit in p.Hits)
            {
                float lands = Reaches(hit.Guards, toggleCtx, unit);
                if (lands <= 0f) continue;
                float raw = CombatMath.EvaluateDice(hit.Deal.Value, areaCtx, Math.Max(1, areaCtx?.Params?.CasterLevel ?? 1)) * (hit.Deal.Half ? 0.5f : 1f);
                float fails = AreaSaveFails(p.Area, areaCtx, hit.Save, hit.SaveAction, unit);
                if (hit.OnFailedSave) lands *= fails;
                else if (hit.Deal.HalfIfSaved && hit.Save != SavingThrowType.Unknown) lands *= 0.5f + 0.5f * fails;
                dealt += CombatMath.AfterTargetReduction(unit, hit.Deal, raw) * lands;
            }
            return harm + dealt * rounds * RoleWeight(ctx, RoleCategory.Damage);
        }

        /// <summary>Any damage ends the buff (Fascinate): AddIncomingDamageTrigger removing it.</summary>
        private static bool EndsOnDamage(BlueprintBuff buff) =>
            buff.ComponentsArray?.OfType<AddIncomingDamageTrigger>().Any(t => t.Actions?.Actions?.Any(a =>
                a is ContextActionRemoveSelf || a is ContextActionRemoveBuff remove && remove.Buff == buff) ?? false) ?? false;
    }
}
