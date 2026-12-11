// ★ v0.9.0 M4.1: pure rules for metamagic rods (linked into CompanionAI.Tests).
//
// A rod in a quick slot is an activatable ability (Group MetamagicRod, ActivationType Immediately, DeactivateImmediately)
// whose buff carries MetamagicRodMechanics: while it is on, every spell the rod suits (MetamagicRodMechanics.IsSuitableAbility:
// a spellbook spell up to the rod's level, the metamagic allowed, Quicken only while the swift action is free) gets the
// metamagic, and the cast spends one of the rod's daily charges (OnEventDidTrigger(RuleCastSpell) -> ManualSpendResource).
// It is switched on and off at once and for free. The game puts a rod on when it reaches the quick slot (IsOnByDefault),
// so a rod the player left on is the player's choice and is never touched; the AI only switches on a rod that is off, for
// the one cast that gains from it, and switches it off again before anything else is cast.
//
// ★ M4 follow-up: Selective, Reach and Bolstered change who the cast reaches, from where, and how much it deals - things the
// engine reads from the cast itself. A rod with one of them is priced by scoring a copy of the spell that carries its
// metamagic (TacticalEngine.RodProbes.cs) and comparing it with the plain cast at the same aim.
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

        /// <summary>★ M4 follow-up: the spells per decision scored again with a Selective, Reach or Bolstered rod.</summary>
        public const int MaxProbes = 4;

        /// <summary>
        /// ★ M4 follow-up: the value of a cast that goes with a rod scored on a copy carrying its metamagic
        /// (<paramref name="withRod"/>) against the plain cast at the same aim (<paramref name="plain"/>; 0 when the plain cast
        /// is not offered there - a Fireball refused for the allies it catches). The rod's gain takes the charge's restraint
        /// (<see cref="Worth"/>) and must pay (<see cref="Pays"/>); -1 when it does not.
        /// </summary>
        public static float WithRodValue(float plain, float withRod, float difficulty, out float worth)
        {
            worth = 0f;
            if (float.IsNaN(plain) || float.IsNaN(withRod)) return -1f;
            float basis = Math.Max(0f, plain);
            worth = Worth(withRod - basis, difficulty);
            if (!Pays(worth, Math.Max(basis, withRod))) { worth = 0f; return -1f; }
            return basis + worth;
        }

        /// <summary>★ M4 follow-up: Bolstered adds 2 points per damage die (MetamagicHelper.GetBolsteredDamageBonus).</summary>
        public static int BolsteredBonus(int diceCount) => diceCount > 0 ? 2 * diceCount : 0;

        /// <summary>★ M4 follow-up: the 5 feet around a creature the bolstered damage reaches (GetBolsteredAreaEffectUnits).</summary>
        public const float BolsteredSplashMeters = 1.524f;

        /// <summary>
        /// ★ M4 follow-up: another enemy within 5 feet of a damaged creature, measured to its body (the game's capsule overlap
        /// with the unit's bounds), takes the bolstered bonus too.
        /// </summary>
        public static bool WithinBolsteredSplash(float horizontalDistance, float corpulence) =>
            !float.IsNaN(horizontalDistance) && horizontalDistance <= BolsteredSplashMeters + Math.Max(0f, corpulence);

        /// <summary>
        /// ★ M4 follow-up: Reach moves a touch spell to close range, close to medium and medium to long
        /// (BlueprintAbility.GetRange: Touch, Close and Medium go one step up; nothing else changes).
        /// </summary>
        public static bool ReachExtends(int abilityRange) => abilityRange >= ReachTouch && abilityRange <= ReachMedium;

        /// <summary>
        /// ★ m4b review (limit): what a Bolstered cast's splash gives one neighbour. The game (UnitPartBolsteredAoE.AddDamage) keeps
        /// the first damage of each projectile key (the delivery target's Projectile, or none) that damages a creature beside the
        /// neighbour, and deals their sum when the cast ends: one entry for a burst, a cone, a line or a chain (AbilityDeliverChain
        /// yields its jumps without a projectile, so they share the "none" key), one per projectile for rays and missiles
        /// (AbilityDeliverProjectile's simple projectiles each carry their own). Add each damaged creature beside the neighbour;
        /// <see cref="Expected"/> is the sum per projectile or, for one shared key, the best bonus when any of them lands.
        /// </summary>
        public struct BolsteredSplash
        {
            public float PerProjectileSum, BestBonus, MissAll;
            public bool Any;

            /// <summary>A creature beside the neighbour, damaged by <paramref name="deliveries"/> projectiles of the cast with <paramref name="chance"/> each.</summary>
            public void Add(float bonus, float chance, int deliveries)
            {
                if (float.IsNaN(bonus) || bonus <= 0f || float.IsNaN(chance) || chance <= 0f) return;
                chance = Math.Min(1f, chance);
                int k = Math.Max(1, deliveries);
                if (!Any) { MissAll = 1f; Any = true; }
                PerProjectileSum += bonus * chance * k;
                BestBonus = Math.Max(BestBonus, bonus);
                for (int i = 0; i < k; i++) MissAll *= 1f - chance;
            }

            /// <summary>The chance some of the splash lands.</summary>
            public float Chance => Any ? 1f - MissAll : 0f;

            /// <summary>The splash's expected damage on the neighbour: per projectile, or once for a shared key.</summary>
            public float Expected(bool perProjectile) => !Any ? 0f : perProjectile ? PerProjectileSum : BestBonus * Chance;
        }

        /// <summary>
        /// ★ m4c playtest: a cast a Quicken rod is on for takes the swift action (the game reads the cast's action type with
        /// the rod on), so it and the turn's other swift action exclude each other. Its turn (<paramref name="quickenedTurn"/>:
        /// the quickened cast with the standard action it leaves) against the swift action's turn: that action and the
        /// best standard action without the quickened cast (<paramref name="bestStandardWithout"/>: another standard action,
        /// or the same spell cast plain). vlad cast Cold Ice Strike (236, swift) over a quickened Chain Lightning with
        /// Stormbolts after it (2,404), and the swift action spent took the Quicken with it.
        /// </summary>
        public static bool QuickenedTurnWins(float quickenedTurn, float swiftValue, float bestStandardWithout)
        {
            if (float.IsNaN(quickenedTurn) || quickenedTurn <= 0f) return false;
            float other = (float.IsNaN(swiftValue) ? 0f : Math.Max(0f, swiftValue)) +
                          (float.IsNaN(bestStandardWithout) ? 0f : Math.Max(0f, bestStandardWithout));
            return quickenedTurn > other;
        }

        /// <summary>AbilityRange.Touch, Close and Medium (0-2, consecutive in the game's enum).</summary>
        public const int ReachTouch = 0, ReachMedium = 2;
    }
}
