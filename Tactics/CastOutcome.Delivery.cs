// ★ m4b playtest review (docs/TACTICAL_AI.md §274): a cast whose delivery is still under way.
//
// UnitUseAbility ends once the spell is cast; its delivery runs on in an AbilityExecutionProcess (AbilityExecutionController).
// A Chain Lightning's later jumps are launched from each creature it struck (AbilityDeliverChain: the next launcher is the
// last target), a projectile flies, a delayed burst waits (AbilityDeliverDelay). In the m4b playtest vlad's quickened Chain
// Lightning was still jumping when his next decision picked targets by their hit points as they stood: three empowered
// Chain Lightnings in a row went to enemies the jumps were about to kill, and the game interrupted each one when its target
// died (UnitUseAbility.ShouldBeInterrupted: a dead target before the cast). Turn-based, the next decision now waits for the
// unit's own delivery to end (TurnBasedController), for at most DeliveryWaitSeconds of game time.
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class CastOutcome
    {
        private struct Delivery
        {
            public UnitEntityData Caster;
            public AbilityExecutionContext Context;
            public double StartedAt;
        }

        /// <summary>The longest a decision waits for its own unit's delivery (game seconds): a delivery that never ends
        /// (its end event is lost when the process throws) cannot hold the turn.</summary>
        public const double DeliveryWaitSeconds = 3d;
        private const int MaxDeliveries = 64;
        private static readonly List<Delivery> s_Deliveries = new List<Delivery>();

        /// <summary>Deliveries that change units after the cast: projectiles, chains and delayed bursts.</summary>
        private static bool InFlight(AbilityExecutionContext context)
        {
            var deliver = context?.Ability?.GetDeliverBlueprint();
            if (deliver == null) return false;
            if ((ForgedEffects.SpecOf(deliver)?.LastImpact ?? 0f) > 0f) return true;   // ★ mod compatibility
            return deliver.GetComponent<AbilityDeliverProjectile>() != null || deliver.GetComponent<AbilityDeliverChain>() != null ||
                   deliver.GetComponent<AbilityDeliverDelay>() != null;
        }

        private static void NoteDeliveryStart(AbilityExecutionContext context)
        {
            var caster = context?.MaybeCaster;
            if (caster == null || !caster.IsPlayerFaction || !InFlight(context)) return;
            double now = Now;
            s_Deliveries.RemoveAll(d => now - d.StartedAt > DeliveryWaitSeconds);
            if (s_Deliveries.Count >= MaxDeliveries) s_Deliveries.RemoveAt(0);
            s_Deliveries.Add(new Delivery { Caster = caster, Context = context, StartedAt = now });
        }

        private static void NoteDeliveryEnd(AbilityExecutionContext context)
        {
            if (context == null || s_Deliveries.Count == 0) return;
            // ★ mod compatibility: a forged spell's execution ends at once and its blow falls later, by the mod's own timer.
            float late = ForgedEffects.SpecOf(context.Ability?.Blueprint)?.LastImpact ?? 0f;
            for (int i = s_Deliveries.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(s_Deliveries[i].Context, context)) continue;
                if (late > 0f)
                {
                    var waiting = s_Deliveries[i];
                    waiting.StartedAt = Now - DeliveryWaitSeconds + System.Math.Min(late + 0.3d, DeliveryWaitSeconds);
                    s_Deliveries[i] = waiting;
                }
                else s_Deliveries.RemoveAt(i);
            }
        }

        /// <summary>
        /// <paramref name="unit"/>'s own projectile, chain or delayed burst is still being delivered (started at most
        /// <see cref="DeliveryWaitSeconds"/> ago); <paramref name="name"/> is its ability.
        /// </summary>
        public static bool DeliveryRunning(UnitEntityData unit, out string name)
        {
            name = null;
            if (unit == null || s_Deliveries.Count == 0) return false;
            double now = Now;
            foreach (var d in s_Deliveries)
            {
                if (d.Caster != unit || now - d.StartedAt > DeliveryWaitSeconds) continue;
                name = d.Context?.Ability?.Name ?? "a cast";
                return true;
            }
            return false;
        }
    }
}
