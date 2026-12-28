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
        /// <summary>★ v1.0.3 review6: Piercing lowers the target's spell resistance by 5: the game's own flag, and the one Tabletop
        /// Tweaks gives its feat and the rods (the game's rods carry Intensified by mistake).</summary>
        public const int TweaksPiercing = 0x80000, AnyPiercing = 0x400 | TweaksPiercing, PiercingResistance = 5;

        /// <summary>What Piercing adds to a cast, as a share of its value: the chance to pass the resistance, over the chance now.</summary>
        public static float PiercingShare(float passNow, float passPierced) =>
            passNow > 0f && passPierced > passNow ? (passPierced - passNow) / passNow : 0f;

        /// <summary>A rod charge is spent only for at least this many points...</summary>
        public const float MinGain = 1f;
        /// <summary>...and at least this share of the cast's own value (a charge is one of three a day).</summary>
        public const float MinShare = 0.08f;
        /// <summary>The best spell candidates a decision tries rods on.</summary>
        public const int MaxSpells = 6;

        /// <summary>
        /// What spending a charge on the cast is worth: what the metamagic adds (<paramref name="gain"/>), the share of it a
        /// charge spent now keeps (<paramref name="keep"/>, <see cref="ChargeKeep"/>).
        /// </summary>
        public static float Worth(float gain, float keep)
        {
            if (float.IsNaN(gain) || gain <= 0f || float.IsNaN(keep) || keep <= 0f) return 0f;
            return gain * Math.Min(1f, keep);
        }

        /// <summary>★ v1.0.0: at full charges and on the highest spell level the rod can take, a charge is spent from this
        /// difficulty up (the enemies' threat against the party's power, 0.1 to 2).</summary>
        public const float ChargeFrom = 0.25f;
        /// <summary>★ v1.0.0: how much later a charge is spent as the rod's charges run out (the last of three adds two thirds).</summary>
        public const float SpentChargesShift = 0.3f;
        /// <summary>★ v1.0.0: how much later a charge is spent on a spell below the highest level the rod can take.</summary>
        public const float LowLevelShift = 0.3f;

        /// <summary>
        /// ★ v1.0.0 (author question: are rods used carefully?). A rod holds three charges a day, a caster dozens of spell
        /// slots, so the slots' easy-fight restraint (keeping 55 % or more of the value) let a charge go on any cast it improved:
        /// in the rc1 playtest a Maximize charge went on Cure Moderate Wounds (+8.9) against two enemies at difficulty 0.13, a
        /// Quicken charge on Magic Missile with three enemies left. What the charge adds now counts in full in a fight with a
        /// boss (<paramref name="boss"/>, the game's marker) or at least as dangerous as the party (difficulty 1). Below that it
        /// counts only from a difficulty that rises as the rod's charges run out (<paramref name="chargesLeft"/> of
        /// <paramref name="maxCharges"/>) and as the spell falls below the highest level the rod can take for this caster
        /// (<paramref name="spellLevel"/> against <paramref name="topLevel"/>): kept for hard fights and big spells. A rod
        /// whose charges are not limited (<paramref name="maxCharges"/> 0 or less) keeps everything; a charge that never comes
        /// back (<paramref name="restoresOnRest"/> false: Sithhud's rod, the Rod of Magical Affinity) is priced as the last one.
        /// </summary>
        /// <remarks>
        /// ★ v1.0.2 (author decision after the v1.0.1 playtest: in hard fights and against bosses, charges go to bigger
        /// spells first). <paramref name="topLevel"/> is the highest level of a spell the caster can still cast this fight that
        /// the rod takes, and <paramref name="biggerCasts"/> how many casts above <paramref name="spellLevel"/> it still has.
        /// A hard fight no longer counts every charge in full: see <see cref="HardFightKeep"/>.
        /// </remarks>
        public static float ChargeKeep(float difficulty, bool boss, int chargesLeft, int maxCharges, int spellLevel, int topLevel,
                                       bool restoresOnRest = true, int biggerCasts = 0, float roundsLeft = float.PositiveInfinity)
        {
            if (maxCharges <= 0) return 1f;
            float level = topLevel > 0 ? Clamp01((Math.Max(0, spellLevel) + 1f) / (topLevel + 1f)) : 1f;
            if (boss) return HardFightKeep(level, chargesLeft, biggerCasts, roundsLeft);
            if (float.IsNaN(difficulty)) return 0f;
            if (difficulty >= 1f) return HardFightKeep(level, chargesLeft, biggerCasts, roundsLeft);
            float full = restoresOnRest ? Clamp01(chargesLeft / (float)maxCharges) : 0f;
            float from = ChargeFrom + SpentChargesShift * (1f - full) + LowLevelShift * (1f - level);
            return Clamp01((difficulty - from) / (1f - from));
        }

        /// <summary>★ v1.0.2: in a hard fight, a spell below this share of the top level (spell level + 1 over top level + 1)
        /// gets no charge while bigger spells can still take them all.</summary>
        public const float BigSpellFloor = 0.3f;

        /// <summary>
        /// ★ v1.0.2: the share of a rod's gain a charge keeps in a fight with a boss or at least as dangerous as the party. Such
        /// a fight is worth the charges, so nothing is kept for later fights; within it, a charge goes to the caster's biggest
        /// spells first. A spell at the top level (<paramref name="level"/> 1) keeps everything; one below it keeps
        /// (level - <see cref="BigSpellFloor"/>) / (1 - floor), and nothing under the floor. That holds only while the charges
        /// are short: everything is kept when the bigger casts left (<paramref name="biggerCasts"/>) cannot take all the
        /// charges left (a charge to spare), or when the fight is not expected to last more rounds than there are charges
        /// (<paramref name="roundsLeft"/>, unknown included): then every turn left can have its charge, and holding one back
        /// would only waste it.
        /// </summary>
        public static float HardFightKeep(float level, int chargesLeft, int biggerCasts, float roundsLeft)
        {
            int charges = Math.Max(1, chargesLeft);
            if (float.IsNaN(level) || level >= 1f || biggerCasts < charges || !(roundsLeft > charges)) return 1f;
            return Clamp01((level - BigSpellFloor) / (1f - BigSpellFloor));
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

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
        /// (<see cref="Worth"/>, <paramref name="keep"/> from <see cref="ChargeKeep"/>) and must pay (<see cref="Pays"/>); -1
        /// when it does not.
        /// </summary>
        public static float WithRodValue(float plain, float withRod, float keep, out float worth)
        {
            worth = 0f;
            if (float.IsNaN(plain) || float.IsNaN(withRod)) return -1f;
            float basis = Math.Max(0f, plain);
            worth = Worth(withRod - basis, keep);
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
