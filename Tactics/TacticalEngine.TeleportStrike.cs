using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.Utility;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>
        /// ★ v0.5.50 review (author question): the damage a teleport strike does on its way (AbilityProfile.TeleportStrike).
        /// Demonic Charge, a move action at will on the Demon path, runs its strike on cast (AbilityExecuteActionOnCast.OnCast,
        /// before the teleport): its self buff casts DemonChargeAoEAbility around the caster's start, its relay casts it around
        /// the enemy it is aimed at, and the buff's area takes the enemies the caster lands among. The strike's marker
        /// (DemonChargeAoEImmunity) lets each enemy be hit once. So: the enemies within the strike's radius of the start or of
        /// the target, each once, by the strike's native damage (no save, no attack roll; its rank from the caster's mythic
        /// rank). Only enemies are hit; a dominated ally (an enemy to the game) in reach refuses the aim.
        /// </summary>
        private static float TeleportStrikeValue(TacticalContext ctx, AbilityData teleport, UnitEntityData target, out int hits)
        {
            hits = 0;
            var values = StrikeValuesOf(ctx, teleport, out float radius);
            if (values == null || target == null) return 0f;
            var start = ctx.Unit.Position;
            var at = target.Position;
            float value = 0f;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy == null || enemy.Descriptor.State.IsDead) continue;
                float reach = radius + enemy.Corpulence;
                if (HorizontalDistance(enemy.Position, start) > reach && HorizontalDistance(enemy.Position, at) > reach) continue;
                if (ctx.TurnedAllies.Contains(enemy)) { hits = 0; return 0f; }
                if (values.TryGetValue(enemy, out float worth) && worth > 0f) { value += worth; hits++; }
            }
            return value;
        }

        /// <summary>The strike's damage value on each enemy, once per ability and decision (estimates memoised per frame).</summary>
        private static Dictionary<UnitEntityData, float> StrikeValuesOf(TacticalContext ctx, AbilityData teleport, out float radius)
        {
            radius = 0f;
            var strike = AbilityProfile.Get(teleport)?.TeleportStrike;
            if (strike == null) return null;
            var profile = AbilityProfile.Get(strike);
            radius = profile?.AoERadius ?? 0f;
            if (!(radius > 0f)) return null;
            var cache = ctx.StrikeValues ?? (ctx.StrikeValues = new Dictionary<AbilityData, Dictionary<UnitEntityData, float>>(2));
            if (cache.TryGetValue(teleport, out var known)) return known;
            var data = new AbilityData(strike, ctx.Unit.Descriptor);   // as ContextActionCastSpell builds it
            var values = new Dictionary<UnitEntityData, float>(ctx.Enemies.Count);
            try
            {
                foreach (var enemy in ctx.Enemies)
                {
                    if (enemy == null || enemy.Descriptor.State.IsDead || ctx.TurnedAllies.Contains(enemy)) continue;
                    float damage = CombatMath.EstimateAbilityDamage(data, profile, enemy);
                    if (damage > 0f) values[enemy] = DamageValue(enemy, damage, 1f);
                }
            }
            catch (Exception ex) { Main.Verbose($"[Teleport] {teleport.Name}: strike damage unread: {ex.Message}"); }
            cache[teleport] = values;
            return values;
        }

        /// <summary>
        /// ★ v0.5.50 review: a teleport strike for its own damage, as a move action with no attack to follow (a caster on the
        /// Demon path, or a unit whose standard action is spent). The enemies worth most to strike, at most the shared spot
        /// budget, each through the same native landing and safety quote as a teleport approach: the landing beside the
        /// target, its exposure and the travellers' (none), the cast's provoke. The approach version
        /// (<see cref="AddTeleportApproach"/>) adds the strike to the attack it leads to.
        /// </summary>
        private static void AddTeleportStrike(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            if (ctx.TeleportAbilities == null) return;
            var unit = ctx.Unit;
            foreach (var ability in ctx.TeleportAbilities)
            {
                var profile = AbilityProfile.Get(ability);
                if (profile?.TeleportStrike == null) continue;
                int witness = ctx.Unused?.Observe(ability) ?? -1;
                var slot = SlotOf(ability);
                float reserve = TeleportReserve(ctx, ability);
                float bar = slot == ActionSlot.Standard || slot == ActionSlot.FullRound ? MinMainValue : QuickBar(slot, ability);
                var ranked = new List<KeyValuePair<UnitEntityData, float>>();
                foreach (var enemy in ctx.Enemies)
                {
                    if (enemy == null || ctx.TurnedAllies.Contains(enemy) || CombatMath.IsDisabled(enemy) || MovingForTeleport(enemy)) continue;
                    float worth = TeleportStrikeValue(ctx, ability, enemy, out _) * reserve;
                    if (worth >= bar) ranked.Add(new KeyValuePair<UnitEntityData, float>(enemy, worth));
                }
                if (ranked.Count == 0) { ctx.Unused?.Record(witness, UnusedReason.NoGain); continue; }

                Candidate best = null;
                int bestHits = 0;
                float bestExposure = 0f;
                bool? needLos = null;
                foreach (var entry in ranked.OrderByDescending(e => e.Value).Take(SpotRules.PricedSpots))
                {
                    var enemy = entry.Key;
                    if (best != null && entry.Value <= best.Value) break;
                    var aim = new TargetWrapper(enemy);
                    if (!TryTeleportAnchor(unit, aim, out var anchorAt) || HorizontalDistance(unit.Position, anchorAt) < 0.5f) continue;
                    if (!needLos.HasValue) needLos = new UnitUseAbility(ability, aim).NeedLoS;
                    if (!InRangeNow(unit, aim.Point, ability.GetApproachDistance(aim.Unit), needLos.Value) || !ability.CanTarget(aim)) continue;
                    var option = new Candidate
                    {
                        Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Target = enemy, NeedLoS = needLos.Value,
                        Offensive = true, Key = $"strike:{CombatMemory.AbilityKey(ability)}:{enemy.UniqueId}"
                    };
                    if (!Affordable(ctx, option) || memory.Failed.Contains(option.Key) || SilentlyFailing(ctx, option) || PolicyBlocks(ctx, option))
                        continue;
                    // The landing is beside the target (AbilityCustomTeleportation.Deliver); no reach beyond sight is asked.
                    var plan = QuoteTeleportLanding(ctx, aim, profile.TeleportDelivery, enemy, StrikeLandingReach, null);
                    if (plan == null) { ctx.Unused?.Record(witness, UnusedReason.TeleportLanding); continue; }
                    var landing = plan.Landings[0];
                    float payoff = entry.Value * ArcaneDeliveryChance(ctx, ability, false) *
                                   CombatMath.CastingConcentrationChance(unit, ability) * ConsumableDeliveryChance(ctx, ability);
                    float provoke = ProvokeLoss(ctx, ability, profile, slot, enemy, unit.Position, payoff, out _, out _);
                    float exposure = ExposureCost(ctx, landing) + ValueModel.LeavesAlliesCost(PartyShift(ctx, landing), OwnFall(ctx, landing));
                    option.Value = payoff - provoke - exposure;
                    option.CastRiskCost = provoke;
                    if (!(option.Value >= bar) || best != null && option.Value <= best.Value) continue;
                    option.Teleport = plan;
                    TeleportStrikeValue(ctx, ability, enemy, out bestHits);
                    bestExposure = exposure;
                    best = option;
                }
                if (best == null) { ctx.Unused?.Record(witness, UnusedReason.NoGain); continue; }
                best.Label = $"{best.Ability.Name}->{best.Target.CharacterName} (teleport strike: {bestHits} enemies, " +
                             $"landing risk {bestExposure:F1}{(best.CastRiskCost > 0f ? $", casting provokes -{best.CastRiskCost:F1}" : "")})";
                candidates.Add(best);
                ctx.Unused?.Score(witness, best.Value);
            }
        }

        /// <summary>A strike's landing must keep its target in sight; it lands beside it, so any reach in the fight will do.</summary>
        private const float StrikeLandingReach = 30f;
    }
}
