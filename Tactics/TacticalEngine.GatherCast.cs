using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.3 (user report 11, movement): a party area centred on its caster (Resist Energy, Communal, 25 feet; Prayer,
    // Bless, channels: 30 feet) was cast wherever the caster stood: mounted Seelah, ahead of the party, protected herself
    // and one ally. A caster that leaves allies out may now walk first to a spot within this move from which more of them are
    // reached. The spot is checked as a lined-up cast's is (TacticalEngine.LineAim.cs) and the cast is scored again as if it
    // stood there, so allies that gain nothing (already protected, not threatened) draw nobody. One such walk a round.
    public static partial class TacticalEngine
    {
        private const int GatherSpotsScored = 2, GatherSpotsChecked = 5;

        internal sealed class GatherSpot
        {
            public Vector3 Spot;
            public int Allies, AlliesHere;
            public Disengage Risk;
        }

        /// <summary>The areas this rule is for: self-aimed, allies only, nothing harmful to them.</summary>
        private static bool GathersParty(TacticalContext ctx, AbilityProfile profile, ActionSlot slot, UnitEntityData target) =>
            target == ctx.Unit && profile.IsAoE && profile.AoETargets == TargetType.Ally && !profile.IsProjectileArea &&
            profile.AoERadius > 1f && profile.AoERadius < 60f && !profile.HarmfulEffects &&
            (slot == ActionSlot.Standard || CombatMemory.IsRealTime && slot == ActionSlot.FullRound) &&
            ctx.HasMove && !ctx.NoMovementLeft && !ctx.StepTaken && !ctx.SurpriseRound && ctx.Allies.Count > 2 &&
            !LineUpWalkedThisRound(ctx.Unit) &&
            // ★ v1.0.6 review2: nobody is gathered for a buff that counts for the caster alone ("Do not buff allies").
            (ctx.Settings?.NoAllyBuffing != true || profile.Heals.Count > 0 || profile.RemovesAnything || profile.RestoresStatsOrLevels);

        /// <summary>Spots reached this move that cover more allies than standing here, best first; kept per radius for the decision.</summary>
        private static List<GatherSpot> GatherSpots(TacticalContext ctx, float radius)
        {
            int key = Mathf.RoundToInt(radius * 10f);
            if (ctx.GatherSpots.TryGetValue(key, out var kept)) return kept;
            var plans = new List<GatherSpot>();
            ctx.GatherSpots[key] = plans;
            var unit = ctx.Unit;
            int Covered(Vector3 at) => ctx.Allies.Count(a => a != unit && Vector3.Distance(a.Position, at) <= radius + a.Corpulence && BurstSight.Reaches(at, a));
            int here = Covered(unit.Position);
            var left = ctx.Allies.Where(a => a != unit && (Vector3.Distance(a.Position, unit.Position) > radius + a.Corpulence || !BurstSight.Reaches(unit.Position, a)))
                          .OrderBy(a => HorizontalDistance(a.Position, unit.Position)).Take(6).ToList();
            if (left.Count == 0) return plans;
            float maxWalk = ctx.MoveRange * 0.95f;
            var options = new List<GatherSpot>();
            void Offer(Vector3 at)
            {
                float walk = HorizontalDistance(unit.Position, at);
                if (walk < 1f || walk > maxWalk || options.Any(o => HorizontalDistance(o.Spot, at) < 1f)) return;
                int there = Covered(at);
                if (there > here) options.Add(new GatherSpot { Spot = at, Allies = there, AlliesHere = here });
            }
            // Just far enough to take in each ally left out, nearest first, and the middle of the party.
            foreach (var ally in left)
            {
                float gap = HorizontalDistance(ally.Position, unit.Position);
                if (gap > 0.1f) Offer(Vector3.Lerp(unit.Position, ally.Position, Mathf.Clamp01((gap - radius * 0.9f) / gap)));
            }
            Vector3 middle = Vector3.zero;
            foreach (var a in ctx.Allies) middle += a.Position;
            middle /= ctx.Allies.Count;
            Offer(middle);
            float toMiddle = HorizontalDistance(unit.Position, middle);
            if (toMiddle > maxWalk) Offer(Vector3.Lerp(unit.Position, middle, maxWalk * 0.98f / toMiddle));
            if (options.Count == 0) return plans;
            // ★ v1.0.6 (audit 16): a rider goes where its mount fits, and the mount is no body in its own way.
            var mover = ctx.Mount ?? unit;
            var others = ctx.Allies.Concat(ctx.Enemies).Where(u => u != unit && u != ctx.Mount).ToList();
            foreach (var plan in options.OrderByDescending(o => o.Allies).ThenBy(o => HorizontalDistance(unit.Position, o.Spot)).Take(GatherSpotsChecked))
            {
                if (plans.Count >= GatherSpotsScored) break;
                var spot = plan.Spot;
                if (others.Any(u => Vector3.Distance(u.Position, spot) < (u.Corpulence + mover.Corpulence) * 0.9f) ||
                    ctx.Enemies.Any(e => !ctx.Engagers.Contains(e) && Threatens(e, unit, spot)) ||
                    AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, spot, out _) > 0f ||
                    mover != unit && AoeDangerAnalyzer.EnteringDanger(mover, unit.Position, spot, out _) > 0f ||
                    !AoeDangerAnalyzer.IsPositionValid(unit.Position, spot) || StruckBySwarm(ctx, spot) != null) continue;
                plan.Risk = MoveRisk(ctx, spot, alwaysExposure: true);
                if (plan.Risk?.Area == null) plans.Add(plan);
            }
            return plans;
        }

        /// <summary>The best spot to cast a party area from, when walking there first beats casting it here; else null.</summary>
        private static GatherSpot GatherFor(TacticalContext ctx, AbilityData ability, AbilityProfile profile, ActionSlot slot,
                                            float hereValue, bool valueInfusions, bool consumable,
                                            out float value, out float walkFactor, out Disengage risk, out string why)
        {
            value = 0f; walkFactor = 1f; risk = null; why = null;
            GatherSpot best = null;
            float bestNet = 0f;
            var hits = ctx.ScoredInfusionHits;
            bool counted = ctx.AimCounted;
            string friendly = ctx.FriendlyFireNote;
            float harm = ctx.DeathTriggerHarm;
            bool veto = ctx.FriendlyFireVeto;   // ★ v1.0.7: the last spot tried had left its own here
            foreach (var plan in GatherSpots(ctx, profile.AoERadius))
            {
                float scored;
                string note;
                IProjectileArea none = null;
                ctx.CastCentre = plan.Spot;
                try
                {
                    scored = ScoreAbility(ctx, ability, profile, slot, ctx.Unit, new Kingmaker.Utility.TargetWrapper(ctx.Unit), plan.Spot,
                        out note, out _, out _, out _, valueInfusions, consumable, ref none);
                }
                finally
                {
                    ctx.CastCentre = null;
                    ctx.ScoredInfusionHits = hits;
                    ctx.AimCounted = counted;
                    ctx.FriendlyFireNote = friendly;
                    ctx.DeathTriggerHarm = harm;
                    ctx.FriendlyFireVeto = veto;
                }
                float walk = RealTimeWalk(ctx, ctx.Unit, plan.Spot, out var intercept);
                var walkRisk = MergeRisk(plan.Risk?.Copy(), intercept);
                float net = ValueModel.WalkedNet(scored, true, walk, walkRisk?.StopChance ?? 0f, walkRisk?.Cost ?? 0f);
                if (!ValueModel.LineUpWorthIt(hereValue, net) || net <= bestNet) continue;
                best = plan; bestNet = net; value = scored; walkFactor = walk; risk = walkRisk; why = note;
            }
            return best;
        }
    }
}
