// ★ v0.9.0 M4.1: Lingering Performance (rules in LingeringPerformanceRules).
//
// A bard with the feat keeps a stopped performance's buff - its aura, which gives the song to the allies around the
// performer - for two more rounds (ActivatableAbility.Stop: RemoveAfterDelay(2 rounds) for the BardicPerformance group),
// and a performance paid each round pays nothing while stopped. A performance switched off stops at its next new round
// (ActivatableAbilityController: OnNewRound stops a toggle that is no longer on, before any payment), so switched off
// right after it starts it is paid for one round and lingers two. The AI does that when starting the song again is cheap
// (LingeringPerformanceRules.PulseAllowed), and the song is offered again as its linger runs out: the allies holding the
// song only from this linger count as not having it once it has at most RestartWindowSeconds left.
using System;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private static bool HasLingeringPerformance(UnitEntityData unit)
        {
            try { return unit.Descriptor.State.Features.LingeringPerformance; }
            catch { return false; }
        }

        /// <summary>The performer's buff of a stopped song that still lingers (its aura), or null.</summary>
        private static Buff LingeringSongBuff(UnitEntityData unit, ActivatableAbility toggle)
        {
            if (toggle.IsStarted || toggle.Blueprint.Group != ActivatableAbilityGroup.BardicPerformance) return null;
            foreach (var buff in unit.Buffs.RawFacts)
                if (buff?.Context?.Root?.AssociatedBlueprint == toggle.Blueprint) return buff;
            return null;
        }

        /// <summary>The lingering song is due to be started again (it has at most a moment left); false without a linger.</summary>
        private static bool LingerRestartDue(UnitEntityData unit, ActivatableAbility toggle)
        {
            if (!HasLingeringPerformance(unit)) return false;
            var buff = LingeringSongBuff(unit, toggle);
            if (buff == null || buff.IsPermanent) return false;
            return LingeringPerformanceRules.RestartDue((float)buff.TimeLeft.TotalSeconds);
        }

        /// <summary>
        /// Every copy of <paramref name="grant"/> on <paramref name="holder"/> comes from <paramref name="performer"/>'s own
        /// song (its context's root is the performance), so it ends with that song's linger. A copy from anyone or anything
        /// else stays.
        /// </summary>
        private static bool GrantEndsWithLinger(UnitEntityData holder, BlueprintBuff grant, UnitEntityData performer, ActivatableAbility toggle)
        {
            bool any = false;
            foreach (var buff in holder.Buffs.RawFacts)
            {
                if (buff?.Blueprint != grant) continue;
                if (buff.Context?.MaybeCaster != performer || buff.Context?.Root?.AssociatedBlueprint != toggle.Blueprint) return false;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Switch a running, paid-each-round performance off to linger, when the unit has Lingering Performance and starting
        /// it again is cheap enough. Free: the toggle stops at its next new round instead of paying for it.
        /// </summary>
        private static bool LingerPulse(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p)
        {
            var unit = ctx.Unit;
            if (toggle.Blueprint.Group != ActivatableAbilityGroup.BardicPerformance || !toggle.IsOn || !toggle.IsStarted ||
                toggle.AppliedBuff == null || p.Area == null || ctx.Enemies.Count == 0 || !HasLingeringPerformance(unit))
                return false;
            if (CombatMemory.PlayerOwnsToggle(unit, toggle) || !ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup)) return false;
            if (!TryToggleSpendWindow(ctx, toggle, out _, out _, out var facts) ||
                facts.Cadence != ValueModel.ToggleSpendCadence.Round || facts.Cost <= 0) return false;
            var slot = ToggleSlot(toggle);
            float roundsLeft = LingeringPerformanceRules.RoundsCovered(facts.Quantity, facts.Cost, lingering: false);
            if (!LingeringPerformanceRules.PulseAllowed(slot == ActionSlot.Free || slot == ActionSlot.Swift, slot == ActionSlot.Move,
                                                        roundsLeft, ctx.ExpectedRounds))
                return false;
            try
            {
                bool wasOn = toggle.IsOn;
                toggle.IsOn = false;
                if (toggle.IsOn) return false;
                CombatMemory.RecordToggle(unit, toggle, false, wasOn);
                Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} off to linger - Lingering Performance keeps it 2 rounds " +
                         $"({facts.Quantity} units left: {roundsLeft:0} rounds played, " +
                         $"{LingeringPerformanceRules.RoundsCovered(facts.Quantity, facts.Cost, lingering: true):0} lingering; " +
                         $"started again by a {slot.ToString().ToLowerInvariant()} action)");
                return true;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Toggle] {unit.CharacterName}: {toggle.Name} linger off failed: {ex.Message}");
                return false;
            }
        }
    }
}
