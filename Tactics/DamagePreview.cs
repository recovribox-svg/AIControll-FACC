// ★ v1.0.3 review6: a fake damage calculation that takes nothing from anybody.
//
// The estimates read a hit by the game's own RuleCalculateDamage on a fake RuleDealDamage. "Fake" only keeps the hit points: the
// rule still asks the target's damage reduction, and that spends the protections that hold a pool (UnitPartDamageReduction
// .ApplyChunkReduction: SpendPool) and ends the buff once the pool is empty (Cleanup). Every decision that read a hit on a creature
// with Stoneskin, Protection from Arrows or Protection from Energy used up part of its protection without one blow being struck.
// While a preview runs, the pools are not spent (GameInterface/DamagePreviewPatch).
using System;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules.Damage;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class DamagePreview
    {
        private static int s_Running;

        /// <summary>A preview is running: the damage being calculated is never dealt.</summary>
        internal static bool Running => s_Running > 0;

        /// <summary>What the game's damage rule makes of <paramref name="bundle"/> on <paramref name="target"/>: nothing is dealt, logged
        /// or spent.</summary>
        /// <param name="reason">★ v1.0.3: the cast the damage would come from; the caster's spell damage bonuses ask for it</param>
        internal static RuleCalculateDamage Calculate(UnitEntityData initiator, UnitEntityData target, DamageBundle bundle,
                                                      Kingmaker.UnitLogic.Mechanics.MechanicsContext reason = null)
        {
            var deal = new RuleDealDamage(initiator, target, bundle) { IsFake = true, DisableBattleLogSelf = true };
            var rule = new RuleCalculateDamage(deal);
            if (reason != null) deal.Reason = rule.Reason = new RuleReason(reason);
            using (Begin())
            using (ContextData<Kingmaker.UI.Models.Log.GameLogDisabled>.Request())
                return Rulebook.Trigger(rule);
        }

        /// <summary>The damage rules triggered until this is disposed are previews (for the game's own estimates).</summary>
        internal static Scope Begin()
        {
            GameInterface.DamagePreviewPatch.CoverReplacements();
            s_Running++;
            return default;
        }

        internal readonly struct Scope : IDisposable
        {
            public void Dispose() => s_Running--;
        }
    }
}
