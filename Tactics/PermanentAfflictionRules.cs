// ★ v0.6.70 (Claude, author question on PR #137): which debilitating buffs count as "permanent" for the companion veto.
// PR #137 refuses a cast that could put a permanent debilitating buff (Petrified, Baleful Polymorph, Insanity, Blindness) on a
// non-summon companion. It read any Permanent application without a round save as permanent. Several of those buffs end with
// the fight, or on any heal, and are ordinary control (priced by the friendly-fire rules); only a buff that outlasts the fight
// and needs a cure is held to the veto.
// Native contracts (supplied assembly):
//  - CombatStateTrigger.HandleUnitLeaveCombat runs CombatEndActions when its owner leaves combat (a top-level
//    ContextActionRemoveSelf there ends the buff with the fight: Aslynn's Restless Slumber, Mantis Zealot's Deadly Fascination).
//  - A NewRound Conditional(ContextConditionIsInCombat) whose out-of-combat branch removes the buff ends it a round after the
//    fight (Sithhud's FrozenPetrifyBuff).
//  - RemovedByHeal removes the buff on any RuleHealDamage on its owner (the Gallu's Rain of Blood).
//  - RemoveWhenCombatEnded only shortens the buff in UnitEntityData.LeaveCombat when the difficulty option
//    SettingsRoot.Difficulty.RemoveAnnoyingBuffsAfterCombat is on (Paralyzed from Vinetrap and Zacharius's touch).
// Pure rules, linked into CompanionAI.Tests.
namespace CompanionAI_Pathfinder.Tactics
{
    public enum AfflictionLasting
    {
        /// <summary>No debilitating condition, or it ends on its own: a round save, the end of the fight, any heal.</summary>
        NotPermanent,
        /// <summary>Outlasts the fight and needs a cure.</summary>
        Permanent,
        /// <summary>Removed after the fight only when the difficulty option "remove negative effects after combat" is on.</summary>
        PermanentUnlessRemovedAfterCombat,
    }

    public static class PermanentAfflictionRules
    {
        /// <summary>What the blueprint says about how long a debilitating buff lasts once applied permanently.</summary>
        public static AfflictionLasting Classify(bool debilitating, bool endsOnRoundSave, bool endsWithFightOrHeal,
                                                 bool removedAfterCombatBySetting)
        {
            if (!debilitating || endsOnRoundSave || endsWithFightOrHeal) return AfflictionLasting.NotPermanent;
            return removedAfterCombatBySetting ? AfflictionLasting.PermanentUnlessRemovedAfterCombat : AfflictionLasting.Permanent;
        }

        /// <summary>Whether the buff is permanent in this game, given the difficulty option.</summary>
        public static bool IsPermanentNow(AfflictionLasting lasting, bool removeAnnoyingBuffsAfterCombat) =>
            lasting == AfflictionLasting.Permanent ||
            lasting == AfflictionLasting.PermanentUnlessRemovedAfterCombat && !removeAnnoyingBuffsAfterCombat;

        /// <summary>The profile records an application while it may be permanent under some setting.</summary>
        public static bool MayBePermanent(AfflictionLasting lasting) => lasting != AfflictionLasting.NotPermanent;
    }
}
