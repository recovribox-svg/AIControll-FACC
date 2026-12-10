// ★ v0.9.0 M4.3 (author request): delayed self-centred bursts that reach allies - Unholy Nimbus.
//
// The Nalfeshnee's Unholy Nimbus (Nalfeshnee_Ability_UnholyNimbusCast, a free action) puts a one-round glow on the caster
// (Nalfeshnee_Buff_UnholyNimbusDelay). When the glow ends its Deactivated action casts Nalfeshnee_Ability_UnholyNimbusBlast
// from the caster: every creature within 60 ft that is not a demon (AbilityTargetsAround, targets Any, condition not
// SubtypeDemon) makes a Will save or is dazed for 1d10 rounds. Friends and foes alike: party companions are mostly not
// demons, so one careless cast can daze the whole party.
//
// The rules (the author asked for strict ones):
// 1. The blast is never cast on its own. The creature holds it as a fact, but the native AI only casts the glow; casting
//    the blast directly would skip the delay and could be repeated every free action.
// 2. The glow is cast only when every unit the blast could affect on the caster's side (allies, the party's summons, a
//    companion an enemy has turned, neutral units) is certainly out of reach when it goes off: farther than the blast's
//    radius plus a full round of walking for the caster and for that unit, plus both bodies and a margin
//    (DelayedBurstRules.ClearDistance). Nothing is assumed about allies walking away: the player, a hold, a grapple or
//    another order can keep them in place, and the caster may walk too. In practice the creature fights far from the party.
// 3. Not again while the glow lasts (its stacking is Ignore: a second cast does nothing).
// 4. Worth the blast's value now (the ordinary scoring of the blast from the caster) times the share of the enemies inside
//    that will still be there: those that cannot walk or are in melee with the caster stay, the others may leave.
// Both combat modes.

using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The glow lasts one round (AbilityProfile.ReadDelayedBurst reads only one-round glows).</summary>
        private const float DelayedBurstRounds = 1f;

        /// <summary>
        /// <paramref name="ability"/> is the blast another ability of this unit casts when its glow ends: not an action of
        /// its own.
        /// </summary>
        private static bool IsExpiryPayload(TacticalContext ctx, AbilityData ability, AbilityProfile profile)
        {
            var bp = ability?.Blueprint;
            if (bp == null || profile == null || !profile.SelectsAround || bp.Range != AbilityRange.Personal) return false;
            var list = ctx.DiscoveredAbilities;
            if (list != null)
            {
                foreach (var other in list)
                    if (IsPayloadOf(other, bp)) return true;
                return false;
            }
            var facts = ctx.Unit?.Abilities?.Enumerable;
            if (facts == null) return false;
            foreach (var fact in facts)
                if (IsPayloadOf(fact?.Data, bp)) return true;
            return false;
        }

        private static bool IsPayloadOf(AbilityData other, BlueprintAbility payload)
        {
            var bp = other?.Blueprint;
            if (bp == null || bp == payload || bp.Range != AbilityRange.Personal) return false;
            return AbilityProfile.Get(other)?.DelayedControlBurst == payload;
        }

        private static IEnumerable<Candidate> EvaluateDelayedBurst(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                                   UnitEntityData onlyTarget, UnusedWitness.Group unused, int witness)
        {
            var none = Enumerable.Empty<Candidate>();
            var caster = ctx.Unit;
            if (onlyTarget != null && onlyTarget != caster) return none;
            if (profile.DelayedBurstCarrier != null && caster.Buffs.GetBuff(profile.DelayedBurstCarrier) != null)
            {
                unused?.Record(witness, UnusedReason.DelayedBurstPending);
                return none;
            }
            var blast = PayloadData(ctx, profile.DelayedControlBurst);
            var blastProfile = blast != null ? AbilityProfile.Get(blast) : null;
            if (blastProfile == null || !(blastProfile.AoERadius > 0f))
            {
                unused?.Record(witness, UnusedReason.DelayedDelivery);
                return none;
            }
            if (!DelayedBurstClear(ctx, blast, blastProfile, out string note))
            {
                if (CombatMemory.FirstThisFight($"delayed-burst-unsafe|{caster.UniqueId}|{ability.Blueprint.AssetGuid}"))
                    Main.Log($"[DelayedBurst] {caster.CharacterName}: {ability.Name} withheld - {note}");
                unused?.Record(witness, UnusedReason.DelayedBurstUnsafe);
                return none;
            }

            Candidate best = null;
            bool previous = ctx.ScoringExpiryPayload;
            ctx.ScoringExpiryPayload = true;
            try
            {
                foreach (var c in EvaluateAbility(ctx, blast, caster))
                    if (c != null && (best == null || c.Value > best.Value)) best = c;
            }
            finally { ctx.ScoringExpiryPayload = previous; }
            if (best == null || !(best.Value > 0f))
            {
                unused?.Record(witness, UnusedReason.DelayedDelivery);
                return none;
            }

            CountBlastEnemies(ctx, blast, blastProfile, out int held, out int mobile);
            float retention = DelayedBurstRules.Retention(held, mobile);
            if (!(retention > 0f))
            {
                unused?.Record(witness, UnusedReason.DelayedDelivery);
                return none;
            }
            var cast = best.CopyAs(ability);
            cast.Slot = SlotOf(ability);
            cast.Target = caster;
            cast.Point = null;
            cast.NeedsMove = false;
            cast.MoveFirst = false;
            cast.MovePoint = null;
            cast.Burst = null;
            cast.TeleportKeeps = null;
            cast.TeleportReach = 0f;
            cast.Value = best.Value * retention;
            cast.PreRiskValue = cast.Value;
            cast.Witness = witness;
            cast.Offensive = true;
            cast.Key = $"abl:{CombatMemory.AbilityKey(ability)}:{caster.UniqueId}";
            cast.Label = $"{ability.Name}->{caster.CharacterName}(delayed blast {blastProfile.AoERadius:F1} m in a round: " +
                         $"{held} held + {mobile} mobile enemies inside, {retention:P0} kept of {best.Value:F1}; {note})";
            unused?.Score(witness, cast.Value);
            return new[] { cast };
        }

        /// <summary>The blast as the caster's own ability: the fact it holds, else one made for it (as the glow's end does).</summary>
        private static AbilityData PayloadData(TacticalContext ctx, BlueprintAbility payload)
        {
            if (payload == null) return null;
            var list = ctx.DiscoveredAbilities;
            if (list != null)
                foreach (var a in list)
                    if (a?.Blueprint == payload && a.MagicHackData == null) return a;
            try { return new AbilityData(payload, ctx.Unit.Descriptor); }
            catch (Exception ex)
            {
                Main.Verbose($"[DelayedBurst] {payload.name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Every unit on the caster's side the blast could affect is certainly beyond it when it goes off. The note names the
        /// closest one when not, or the margin kept when so.
        /// </summary>
        private static bool DelayedBurstClear(TacticalContext ctx, AbilityData blast, AbilityProfile blastProfile, out string note)
        {
            var caster = ctx.Unit;
            note = null;
            float radius = blastProfile.AoERadius;
            if (blastProfile.AoETargets == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy)
            {
                note = "it reaches enemies only";
                return true;
            }
            float casterTravel = DelayedBurstRules.Travel(Math.Max(caster.CurrentSpeedMps, caster.CombatSpeedMps), DelayedBurstRounds);
            Vector3 at = caster.Position;
            UnitEntityData closest = null;
            float closestGap = float.MaxValue, closestDistance = 0f, closestNeed = 0f;
            UnitEntityData nearest = null;
            float nearestGap = float.MaxValue;
            var units = Game.Instance?.State?.Units;
            if (units == null)
            {
                note = "the units around could not be read";
                return false;
            }
            foreach (var u in units)
            {
                if (u == null || u == caster) continue;
                bool dead;
                try { dead = !u.IsInGame || u.Descriptor.State.IsDead; } catch { continue; }
                if (dead) continue;
                if (caster.IsEnemy(u) && !ctx.TurnedAllies.Contains(u)) continue;
                Vector3 d = u.Position - at;
                d.y = 0f;
                float distance = d.magnitude;
                float allyTravel = DelayedBurstRules.Travel(Math.Max(u.CurrentSpeedMps, u.CombatSpeedMps), DelayedBurstRounds);
                float need = DelayedBurstRules.ClearDistance(radius, casterTravel, allyTravel, caster.Corpulence + u.Corpulence);
                float gap = distance - need;
                // Certainly beyond it, whatever it is: the blast's own condition is read only for units that are not.
                if (DelayedBurstRules.IsClear(distance, need))
                {
                    if (gap < nearestGap) { nearestGap = gap; nearest = u; }
                    continue;
                }
                if (!blastProfile.AreaReaches(blast, u)) continue;
                if (gap < closestGap)
                {
                    closestGap = gap;
                    closest = u;
                    closestDistance = distance;
                    closestNeed = need;
                }
            }
            if (closest != null)
            {
                note = $"{closest.CharacterName} could be inside its {radius:F1} m blast when it goes off " +
                       $"({closestDistance:F1} m away, {closestNeed:F1} m needed: the blast, a round of walking for both, bodies and margin)";
                return false;
            }
            note = nearest == null ? "no ally nearby" : $"nearest ally {nearest.CharacterName} {nearestGap:F1} m beyond the safe distance";
            return true;
        }

        /// <summary>Enemies inside the blast now: those that cannot walk or fight the caster in melee stay, the others may leave.</summary>
        private static void CountBlastEnemies(TacticalContext ctx, AbilityData blast, AbilityProfile blastProfile, out int held, out int mobile)
        {
            held = 0;
            mobile = 0;
            var caster = ctx.Unit;
            Vector3 at = caster.Position;
            float radius = blastProfile.AoERadius;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy == null || ctx.TurnedAllies.Contains(enemy)) continue;
                try
                {
                    if (!enemy.Descriptor.State.IsConscious) continue;
                    Vector3 d = enemy.Position - at;
                    d.y = 0f;
                    if (d.magnitude > radius + enemy.Corpulence) continue;
                    if (!blastProfile.AreaReaches(blast, enemy)) continue;
                    bool stays = HasMovementHold(enemy) || enemy.CombatState?.IsEngage(caster) == true;
                    if (stays) held++;
                    else mobile++;
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[DelayedBurst] {enemy.CharacterName}: {ex.Message}");
                }
            }
        }
    }
}
