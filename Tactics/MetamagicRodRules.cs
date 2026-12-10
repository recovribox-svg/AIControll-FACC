// ★ v0.9.0 M4.1: pure rules for metamagic rods (linked into CompanionAI.Tests).
//
// A rod in a quick slot is an activatable ability (Group MetamagicRod, ActivationType Immediately, DeactivateImmediately)
// whose buff carries MetamagicRodMechanics: while it is on, every spell the rod suits (MetamagicRodMechanics.IsSuitableAbility:
// a spellbook spell up to the rod's level, the metamagic allowed, Quicken only while the swift action is free) gets the
// metamagic, and the cast spends one of the rod's daily charges (OnEventDidTrigger(RuleCastSpell) -> ManualSpendResource).
// It is switched on and off at once and for free. The game puts a rod on when it reaches the quick slot (IsOnByDefault),
// so a rod the player left on is the player's choice and is never touched; the AI only switches on a rod that is off, for
// the one cast that gains from it, and switches it off again before anything else is cast.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class MetamagicRodRules
    {
        /// <summary>A rod charge is spent only for at least this many points...</summary>
        public const float MinGain = 1f;
        /// <summary>...and at least this share of the cast's own value (a charge is one of three a day).</summary>
        public const float MinShare = 0.08f;
        /// <summary>The best spell candidates a decision tries rods on.</summary>
        public const int MaxSpells = 6;

        /// <summary>
        /// What spending a charge on the cast is worth: what the metamagic adds (<paramref name="gain"/>), with the easy-fight
        /// restraint every daily resource takes (<see cref="ValueModel.LimitedUseDiscount"/>).
        /// </summary>
        public static float Worth(float gain, float difficulty)
        {
            if (float.IsNaN(gain) || gain <= 0f) return 0f;
            return gain * (1f - ValueModel.LimitedUseDiscount(difficulty));
        }

        /// <summary>A charge is spent only when what it adds is worth it next to the cast it goes with.</summary>
        public static bool Pays(float worth, float castValue) =>
            !float.IsNaN(worth) && worth >= Math.Max(MinGain, MinShare * Math.Max(0f, castValue));

        /// <summary>
        /// The rod fits its group as it stands (UnitPartActivatableAbility.GetGroupSize; rods share a group of one): the AI never
        /// switches a rod on where the game would switch another, the player's, off to make room.
        /// </summary>
        public static bool FitsGroup(long weightOnInGroup, int rodWeight, int groupSize) =>
            ToggleLockRules.FitsGroupWeight(weightOnInGroup, rodWeight, groupSize);

        /// <summary>
        /// A rod is switched off before anything is cast when the AI switched it on (<paramref name="aiSwitchedOn"/>), it is
        /// still on, and the action about to be issued does not go with it - so no charge is ever spent on a cast that was
        /// not priced with the rod.
        /// </summary>
        public static bool SwitchOff(bool aiSwitchedOn, bool isOn, bool pairedWithNextAction) =>
            aiSwitchedOn && isOn && !pairedWithNextAction;
    }
}
