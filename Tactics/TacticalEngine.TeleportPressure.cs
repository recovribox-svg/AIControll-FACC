using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ v1.0.4 choices2: whether the game wants this teleport's caster able to walk. Dimension Door and its kind do not
        /// (AbilityCustomDimensionDoor.Deliver moves the units itself; only AbilityRequirementCanMove refuses), so a caster held
        /// in place - the one who needs it most - may cast it. Demonic Charge and Flash Step end at once for one that cannot move.
        /// </summary>
        internal static bool TeleportNeedsWalking(AbilityData ability)
        {
            if (!(AbilityProfile.Get(ability)?.TeleportDelivery is AbilityCustomDimensionDoor)) return true;
            var components = ability.Blueprint.ComponentsArray;
            for (int i = 0; i < components.Length; i++)
                if (components[i] is AbilityRequirementCanMove) return true;
            return false;
        }

        /// <summary>
        /// ★ v1.0.4 choices2 (author report: teleports never used to escape pressure): spots out of the reach of the enemies on a
        /// back-line, badly hurt or held unit, for a teleport aimed at a point. The escape quotes came only from walks, and no
        /// walk is offered to a caster under attack until it is badly hurt (the back-off before a cast has the cast's risk for a
        /// price, not the unit's). Each spot is worth the danger it takes off over the fight's next rounds
        /// (ValueModel.PressureRelief), at least its drop chance this round as a withdrawal's, and the attacks of opportunity
        /// the unit's best cast then stops provoking. A healthy front-liner holds its enemies: nothing is offered.
        /// </summary>
        private static bool AddPressureEscapes(TacticalContext ctx, List<Candidate> candidates)
        {
            var unit = ctx.Unit;
            if (!PrefersBackline(ctx) && !BadlyHurt(ctx) && ctx.Permissions.CanWalk) return false;
            float range = 0f;
            foreach (var teleport in ctx.TeleportAbilities)
                if (teleport.CanTargetPoint) range = Math.Max(range, teleport.GetApproachDistance(null));
            if (!(range > 0f)) return false;
            List<UnitEntityData> on = null;
            float farthest = 0f;
            foreach (var enemy in ctx.Enemies)
            {
                if (CombatMath.IsDisabled(enemy)) continue;
                farthest = Math.Max(farthest, HorizontalDistance(unit.Position, enemy.Position));
                if (enemy.GetThreatHandMelee() != null && Threatens(enemy, unit, unit.Position)) (on ?? (on = new List<UnitEntityData>(4))).Add(enemy);
            }
            if (on == null) return false;
            float here = IncomingDamage(ctx, unit, unit.Position);
            if (!(here > 0f)) return false;

            float rejoin = FightReach(ctx);
            range = Math.Min(range, farthest + rejoin);
            float rounds = RoundsInFight(ctx, unit);
            float worth = AllyWorth(ctx, unit);
            float perRound = worth / ValueModel.Horizon(rounds, 3f);
            float hp = Math.Max(1f, CombatMath.HpBeforeDown(unit));
            float dropHere = SpotDrop(ctx, unit, unit.Position);
            float provoked = 0f, bestCast = 0f;
            foreach (var c in candidates)
                if (c.Kind == CandidateKind.Ability && c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && c.Value > bestCast)
                {
                    bestCast = c.Value;
                    provoked = c.CastRiskCost;
                }
            float casts = Math.Max(0f, provoked) * Math.Min(2f, Math.Max(0f, rounds - 1f)) * ValueModel.TeleportNextShare;
            Func<Vector3, bool> outOfReach = p =>
            {
                for (int i = 0; i < on.Count; i++) if (Threatens(on[i], unit, p)) return false;
                return true;
            };
            Func<Vector3, bool> accept = p => outOfReach(p) && !AoeDangerAnalyzer.IsPositionDangerous(unit, p) &&
                ctx.Enemies.Any(e => !CombatMath.IsDisabled(e) && HorizontalDistance(p, e.Position) <= rejoin);
            string names = string.Join(", ", on.Select(e => e.CharacterName).Distinct().Take(2));
            bool any = false;
            float oneMove = Math.Max(6f, unit.CurrentSpeedMps * 3f);
            foreach (float distance in new[] { Math.Min(range, oneMove), range * 0.6f, range * 0.9f })
            {
                if (distance < 3f || (ctx.EscapeQuotes?.Count ?? 0) >= MaxEscapeQuotes) continue;
                var point = FindRetreatPoint(ctx, distance, accept, teleports: true);
                if (!point.HasValue) continue;
                float there = IncomingDamage(ctx, unit, point.Value);
                float gross = Math.Max((dropHere - SpotDrop(ctx, unit, point.Value)) * worth,
                                       ValueModel.PressureRelief(hp, here, there, perRound, rounds)) + casts;
                if (!(gross > 0f)) continue;
                any = true;
                NoteEscape(ctx, PressureKey, $"away from {names}, danger {here:0.#}->{there:0.#}", point.Value, gross, 0f, outOfReach);
            }
            return any;
        }

        private const string PressureKey = "teleport:pressure";

        /// <summary>
        /// ★ v1.0.4 choices2 (author report: teleports never used to close the distance): enemies a melee unit's own options leave
        /// out, for a teleport to land beside - too far for this turn's walk, out of walking reach, or passed over because the
        /// unit can already hit something where it stands (a Vrock clawing at an armoured Kalavakus for 1.6 while its casters
        /// stood behind). The best four by one attack, then priced by the full attack that follows the landing.
        /// </summary>
        private static List<Candidate> TeleportTargets(TacticalContext ctx, Candidate[] known)
        {
            var found = new List<Candidate>();
            var unit = ctx.Unit;
            if (!ctx.PureMageWeapon || PureMagePolicy.IsActive(ctx.Settings) || PrefersBackline(ctx) || BadlyHurt(ctx) ||
                ctx.Permissions.MovementOnly) return found;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy?.View == null || CombatMath.IsDisabled(enemy) || ctx.TurnedAllies.Contains(enemy) ||
                    known.Any(c => c.Target == enemy && c.Kind != CandidateKind.Ability)) continue;
                var est = CombatMath.EstimateWeaponAttack(unit, enemy, false);
                if (est == null || est.IsRanged || HorizontalDistance(unit.Position, enemy.Position) <= est.Reach) continue;
                float worth = DamageValue(enemy, est);
                if (!(worth > 0f)) continue;
                var side = unit.Position - enemy.Position;
                side.y = 0f;
                found.Add(new Candidate
                {
                    Kind = CandidateKind.Move, Target = enemy, Offensive = true, Value = 0f, TeleportReach = est.Reach, TeleportPayoff = worth,
                    RiskAt = enemy.Position + side.normalized * Math.Min(est.Reach * 0.9f, unit.Corpulence + enemy.Corpulence + 0.5f)
                });
            }
            return found.OrderByDescending(c => c.TeleportPayoff).Take(SpotRules.PricedSpots).ToList();
        }

        /// <summary>
        /// ★ v1.0.4 choices2: a main-action teleport beside an approach's enemy, by the attacks it saves (ValueModel.TeleportArrivalWorth).
        /// The full routine there is read once per enemy and decision; the walk's risk is the approach's own.
        /// </summary>
        private static float TeleportArrival(TacticalContext ctx, Candidate approach, float bestHere)
        {
            var unit = ctx.Unit;
            var enemy = approach.Target;
            if (approach.Kind == CandidateKind.Ability || !unit.IsEnemy(enemy)) return 0f;
            float full = approach.TeleportFullPayoff;
            if (!(full > 0f))
            {
                full = approach.TeleportPayoff;
                var est = PureMagePolicy.IsActive(ctx.Settings) ? null : CombatMath.EstimateWeaponAttack(unit, enemy, true);
                if (est != null && !est.IsRanged && est.Attacks > 1) full = Math.Max(full, DamageValue(enemy, est));
                approach.TeleportFullPayoff = full;
            }
            if (!(full > 0f)) return 0f;
            bool walks = ctx.Permissions.CanWalk && !ctx.Unreachable.Contains(enemy.UniqueId);
            float loss = !walks ? float.PositiveInfinity
                : ValueModel.WalkAttackLoss(HorizontalDistance(unit.Position, enemy.Position) - approach.TeleportReach,
                                            unit.CurrentSpeedMps * 3f, approach.TeleportPayoff / full, CombatMemory.IsRealTime);
            return ValueModel.TeleportArrivalWorth(full, bestHere, loss, approach.Risk?.Cost ?? 0f, RoundsInFight(ctx, unit));
        }
    }
}
