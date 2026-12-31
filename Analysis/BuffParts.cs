// ★ v0.3.19 (test11): what a buff does, part by part, with the size of each part - read from its components the way the
// game applies them, so base-game and mod buffs built from the same components are read alike.
//
// BuffEffectAnalyzer gives one 0..1 "quality" per buff (the best component's class, size ignored): Guidance's +1 attack was
// worth what a +4 is, Light of the Angels' 1 temporary hit point (Mythic/Angel/AngelMinorAbilityEffectBuff) what fifty are.
// The parts here keep the bonus type (stacking) and the value as the game stores it (a number, a rank-based ContextValue,
// dice): the tactical engine evaluates them with the caster's real context (TacticalEngine.Buffs) and values each part
// for the recipient. Static per buff (cached); nothing here depends on a unit.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace CompanionAI_Pathfinder.Analysis
{
    public enum BuffPartKind
    {
        /// <summary>★ v1.0.3 review4: refuses spells or a buff by name from casters of an alignment (Protection from Evil against
        /// Dominate Person) - <see cref="BuffPart.BlockedSpells"/>, <see cref="BuffPart.BlockedBuff"/>.</summary>
        SpellBlock = -1,
        /// <summary>Attack rolls (AdditionalAttackBonus, weapon attack bonuses).</summary>
        Attack,
        /// <summary>Weapon damage per hit (AdditionalDamage, weapon damage bonuses).</summary>
        Damage,
        ArmorClass,
        /// <summary>All three saves; <see cref="BuffPart.SaveShare"/> is 1/3 for one save.</summary>
        Saves,
        Strength,
        Dexterity,
        Constitution,
        /// <summary>Intelligence, Wisdom or Charisma (spell DCs and casting).</summary>
        MentalStat,
        TempHp,
        /// <summary>Concealment, miss chance in percent (Blur 20, Displacement 50).</summary>
        Concealment,
        /// <summary>A miss chance attackers roll (SetAttackerMissChance), percent.</summary>
        MissChance,
        MirrorImages,
        /// <summary>Damage reduction against physical damage, per hit (with a pool when it has one).</summary>
        PhysicalDR,
        /// <summary>Resistance to one energy type, per hit.</summary>
        EnergyResist,
        /// <summary>Extra attacks in a full attack (Haste, Divine Power).</summary>
        ExtraAttack,
        /// <summary>The body grows (ChangeUnitSize): -1 attack and AC from size, bigger weapon dice.</summary>
        SizeUp,
        /// <summary>No spells while it lasts (Rage).</summary>
        ForbidsSpells,
        /// <summary>AC or saves against one alignment only (Protection from Evil).</summary>
        ConditionalAC,
        ConditionalSaves,
        /// <summary>★ v0.3.21: invisible (BuffInvisibility): total concealment and +2 attack against enemies that cannot see
        /// it, who also lose their Dexterity to AC against it; <see cref="BuffPart.EndsOnAttack"/> for the kind an attack ends.</summary>
        Invisibility,
        /// <summary>★ v0.3.21: the weapon's damage dice grow this many size steps (IncreaseDiceSizeOnAttack: Lead Blades).</summary>
        WeaponDiceUp,
        /// <summary>★ v0.3.21: an enhancement bonus on the weapon itself (WeaponEnhancementBonus): attack and damage, above
        /// what the weapon already has unless it stacks.</summary>
        WeaponEnhancement,
        /// <summary>★ v0.3.21: all damage the bearer deals is raised by this many percent (OutcomingDamageAndHealingModifier:
        /// Golden Dragon Might).</summary>
        DamagePercent,
        /// <summary>★ v0.3.21: hit points healed each round while hurt (AddEffectFastHealing).</summary>
        FastHealing,
        /// <summary>★ v0.3.21 (gaps): a hit of the bearer's puts <see cref="BuffPart.HitBuff"/> on its target
        /// (AddInitiatorAttackWithWeaponTrigger → ContextActionApplyBuff: Rune blessing, Angel sword, judgments).</summary>
        OnHitBuff,
        /// <summary>★ v0.3.21 (gaps): a hit of the bearer's kills its target (ContextActionKill, usually on a failed save:
        /// Master Slayer, True Judgment) - once.</summary>
        OnHitKill,
        /// <summary>★ v0.3.21 (gaps): the save DCs of the bearer's spells (IncreaseAllSpellsDC; one school or kind of spell:
        /// conditional - IncreaseSpellSchoolDC, IncreaseSpellDescriptorDC).</summary>
        SpellDC,
        /// <summary>★ v0.3.21 (gaps): the bearer's caster level (IncreaseCasterLevel; one school: IncreaseSpellSchoolCasterLevel).</summary>
        CasterLevel,
        /// <summary>★ v0.3.21 (gaps): its checks against spell resistance (SpellPenetrationBonus).</summary>
        SpellPenetration,
        /// <summary>★ v0.3.21: natural weapons for empty hands (EmptyHandWeaponOverride: claws, Feral Mutagen, bloodline
        /// claws): <see cref="BuffPart.Natural"/>; they take effect only with nothing in the hands (UnitBody.SetEmptyHandWeapon).</summary>
        NaturalWeapon,
        /// <summary>★ v0.3.21: sees what hides (AddCondition SeeInvisibility: Fixed 1; TrueSeeing, which also sees through
        /// Blur and Displacement: Fixed 2 - UnitPartConcealment.Calculate).</summary>
        Sight,
        /// <summary>★ v0.3.25 (potions): the weapon's damage gets an alignment (Align Weapon, Bless Weapon:
        /// WeaponAlignment) - worth the damage reduction it then gets through (TacticalEngine.AlignmentBypass).</summary>
        WeaponAlignment,
        /// <summary>★ v0.3.25 (potions): critical threats against one alignment confirm by themselves (Bless Weapon:
        /// WeaponCritAutoconfirmAgainstAlignment) - <see cref="BuffPart.CritAgainst"/>.</summary>
        CritAutoconfirm,
        /// <summary>★ v0.3.21: the weapon's critical threat range doubles (WeaponCriticalEdgeIncrease: keen) - not with
        /// Improved Critical, which sets the same flag (RuleCalculateWeaponStats.DoubleCriticalEdge).</summary>
        CritRangeDouble,
        SpellResistance,
        SavesAgainstAbility,
        ConditionImmunity,
        GrappleImmunity,
        MovementDescriptorImmunity,
        EnergyDrainImmunity,
        CompleteDamageImmunity,
        MovementSpeed,
        DerivativeSaves,
        CritEdgeFlat,
        CritMultiplier,
        Retaliation,
        NimbusDivisor,
        NextAttackPenalty,
        CritImmunity,
        CumulativeHitDamage,
        GuaranteedDispel,
        BombIntDamage,
        GrantedTrapAbility,
        SneakAttack,
        ArmorSpeedImmunity,
        AoOImmunity,
        DeathSaveNet,
        MissStackAttack,
        SummonInfusion,
        ConsumableMetamagic,
        // ★ v1.0.3 mod compatibility (TacticalEngine.BuffExtras.cs values these).
        /// <summary>Evasion / Improved Evasion (<see cref="BuffPart.Improved"/>) for the save in <see cref="BuffPart.HitSave"/>.</summary>
        Evasion,
        /// <summary>A percent chance to negate criticals and sneak attacks (AddFortification).</summary>
        Fortification,
        /// <summary>Longer melee reach, in feet (a bonus to Reach), or a multiple of it (ReachMultiplicator: <see cref="BuffPart.Multiplier"/>).</summary>
        Reach,
        Pounce,
        /// <summary>Attacks ignore every kind of concealment (IgnoreConcealment).</summary>
        IgnoreConcealment,
        /// <summary>Weapon hits ignore the target's damage reduction.</summary>
        IgnoreReduction,
        GhostTouch,
        /// <summary>Attacks ignore armour and shield, and always miss some creatures (<see cref="BuffPart.FactConditions"/>).</summary>
        BrilliantEnergy,
        /// <summary>Another ability score for weapon damage (Agile: Dexterity).</summary>
        DamageStatSwap,
        /// <summary>A wound a hit leaves that deals damage each round (<see cref="BuffPart.HitBuff"/>).</summary>
        OnHitWound,
        /// <summary>An ability modifier added to attack, damage or armour class (DerivativeStatBonus).</summary>
        DerivativeOffence,
        /// <summary>Psionics' psychic strike: dice of the bearer's own class level on its next weapon hit.</summary>
        PsychicStrike,
        /// <summary>The bearer cannot act while it lasts (Chronomancy's Elude Time): its own turns are the price.</summary>
        TimeOut,
        /// <summary>Read, and nothing of it matters in a fight (a skill bonus): worth 0, not a guess.</summary>
        NoCombatValue,
        /// <summary>★ v1.0.6 (audit 17): a bonus on combat maneuvers.</summary>
        Maneuvers,
        /// <summary>★ v1.0.3 review5: the caster's favored enemy bonus shared (ShareFavoredEnemies: Hunter's Bond, half of it).</summary>
        SharedFavoredEnemy,
        /// <summary>Its bearer's attacks catch their targets flat-footed (Isekai's Unreactable).</summary>
        FlatFootsTargets,
        /// <summary>★ v1.0.3 review5: melee attacks are resolved as touch attacks (AttackTypeChange: the Magus' Dimension Strike).</summary>
        TouchAttacks,
        /// <summary>A share of the damage an enemy deals to its bearer goes back (Isekai's Reflect).</summary>
        ReflectsDamage,
        /// <summary>Fixed: the smallest die of its bearer's spells; those already that big gain a point a die.</summary>
        SpellDice,
        /// <summary>Its bearer's summoning spells bring more creatures.</summary>
        MoreSummons,
        // ★ v1.0.3 review5 (mod audit).
        /// <summary>The bearer's own attacks miss this often, in percent (SetFactOwnerMissChance, PartialConcealmentOnAttacks:
        /// the Darkness domain's touch, Storm Burst).</summary>
        OwnMissChance,
        /// <summary>The bearer rolls its attacks twice and keeps the worse (Misfortune).</summary>
        WorseAttacks,
        /// <summary>The bearer's weapon damage counts as magic, a material, an alignment or ghost touch (Smiting Judgment,
        /// Serpent's Fang): <see cref="BuffPart.Component"/>.</summary>
        DamageProperty,
        /// <summary>Another natural weapon beside those it has (AddAdditionalLimb: a bite): <see cref="BuffPart.Natural"/>.</summary>
        ExtraLimb,
        // ★ v1.0.6 review2 (foundational valuation): what an effect takes from its bearer, and other plain numbers left unread.
        /// <summary>On its bearer's critical confirmation rolls (TradeOffRules.Certain: every threat is a critical).</summary>
        CritConfirm,
        /// <summary>The bearer's armour class against confirmation rolls (minus TradeOffRules.Certain: every threat on it is one).</summary>
        CritConfirmArmor,
        /// <summary>Half as much again from one energy (AddEnergyVulnerability).</summary>
        EnergyVulnerability,
        /// <summary>Its energy resistances (Fixed 1) or immunities (Fixed 2) do not work (the Vulnerability Curse).</summary>
        EnergyOpened,
        /// <summary>It hurts its bearer each round.</summary>
        SelfDamage,
        /// <summary>Damage more on each weapon hit the bearer takes.</summary>
        DamageTaken,
        /// <summary>Incorporeal: half of what weapons and energy deal.</summary>
        Incorporeal,
        /// <summary>Whoever attacks the bearer in melee provokes an attack of opportunity from it (Come and Get Me).</summary>
        Dares,
        /// <summary>More damage from spells of one energy (AddOutgoingDamageTrigger): <see cref="BuffPart.EnergyType"/>.</summary>
        SpellEnergyDamage,
        /// <summary>The parts it gives the bearer's animal companion or the party: <see cref="BuffPart.Shared"/>.</summary>
        SharedParts
    }

    /// <summary>★ v1.0.3: which of the wielder's weapons a weapon-enchantment part is on.</summary>
    public enum EnchantedHand { Main, Off, Limbs }

    public sealed class BuffPart
    {
        public BuffPartKind Kind;
        /// <summary>The buff whose context evaluates the values (a child buff's own ranks).</summary>
        public BlueprintBuff Owner;
        public StatType Stat;
        public Kingmaker.UnitLogic.Abilities.Blueprints.AbilityType AgainstAbilityType;
        public Kingmaker.UnitLogic.UnitCondition ImmuneCondition;
        public ModifierDescriptor Descriptor = ModifierDescriptor.UntypedStackable;
        public int Fixed;
        public ContextValue Value;
        public int Multiplier = 1;
        public ContextDiceValue Dice;
        public DiceFormula Formula;
        public bool FormulaBonusByCasterLevel;
        public ContextValue Pool;
        public int Cap;
        /// <summary>Only for ranged / only for melee attacks; neither when both flags are false.</summary>
        public bool RangedOnly, MeleeOnly;
        /// <summary>Applies only sometimes (a weapon kind, an alignment): counted at half.</summary>
        public bool Conditional;
        /// <summary>★ v0.3.20 (test5): a save bonus only against effects of these descriptors (Remove Fear: +4 against fear):
        /// counted for the share of enemies that can use one (EnemyThreat.ShareUsing), not at half.</summary>
        public Kingmaker.Blueprints.Classes.Spells.SpellDescriptor Against;
        /// <summary>★ v0.3.20 (test5): a bonus only against creatures of this alignment (Protection from Evil): counted for
        /// the share of enemies of it, not at half.</summary>
        public AlignmentComponent? AgainstAlignment;
        /// <summary>★ v0.3.25: the alignment a <see cref="BuffPartKind.WeaponAlignment"/> part gives the weapon's damage.</summary>
        public Kingmaker.Enums.Damage.DamageAlignment DamageAlignment;
        /// <summary>★ v0.3.25: the enemy alignment a <see cref="BuffPartKind.CritAutoconfirm"/> part works against.</summary>
        public AlignmentComponent CritAgainst;
        /// <summary>★ v1.0.3: the enemies the part works against, as the game tests them (a bane's creature type): counted for
        /// their share where the recipient's own attacks are valued (TacticalEngine.EnemyChecks.cs), at half elsewhere.</summary>
        public Kingmaker.ElementsSystem.ConditionsChecker EnemyCheck;
        /// <summary>★ v1.0.3: an enhancement added on top of the weapon's own (WeaponConditionalEnhancementBonus).</summary>
        public bool AddsToWeapon;
        /// <summary>★ v1.0.6: the damage comes from an enhancement of the weapon, which also gets past damage reduction.</summary>
        public bool Enhances;
        public bool ScaleByBaseAttack;
        /// <summary>★ v0.3.19 (class audit B2): the amount is per character level of the recipient (TemporaryHitPointsPerLevel).</summary>
        public bool PerRecipientLevel;
        public float SaveShare = 1f;
        /// <summary>★ v1.0.3 review4: an immunity to what <see cref="Against"/> names, counted as a large save bonus where no cast is read.</summary>
        public bool Immunity;
        public Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility[] BlockedSpells;
        public BlueprintBuff BlockedBuff;
        public AlignmentComponent BlocksFrom;
        /// <summary>★ v0.3.21: only with weapons this accepts (natural, a category); judged on the recipient's weapon in hand
        /// instead of counted at half. Null: any weapon.</summary>
        public Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool> Weapon;
        /// <summary>★ v0.3.21: energy damage (not reduced like weapon damage against swarms).</summary>
        public bool Energy;
        /// <summary>★ test1 fixes: the native energy resisted; null is unknown, never generic energy protection.</summary>
        public Kingmaker.Enums.Damage.DamageEnergyType? EnergyType;
        public bool EnergyImmunity, EnergyImmunityRespectsSuppression;
        /// <summary>★ v0.3.21: invisibility that ends with the bearer's first offensive action (Invisibility, Vanish).</summary>
        public bool EndsOnAttack;
        /// <summary>★ v0.3.21: the feature this part comes with (a Tactician's teamwork feat): nothing for a recipient that
        /// has it already.</summary>
        public Kingmaker.Blueprints.Facts.BlueprintUnitFact Granted;
        /// <summary>★ v0.3.21 (log review): the caster's own fact this part comes with (AddFactsFromCaster: the game adds
        /// only the facts the caster has - a Skald's rage powers through Inspired Rage, a Judge's judgements): nothing when
        /// the caster lacks it.</summary>
        public Kingmaker.Blueprints.Facts.BlueprintUnitFact CasterFact;
        /// <summary>★ v0.3.21 (gaps): on-hit parts - the buff put on the target, the save against it, the share of the
        /// bearer's hits it takes effect on (a natural 20: 0.05), on a critical hit only, on its first attack or hit only.</summary>
        public BlueprintBuff HitBuff;
        public SavingThrowType HitSave = SavingThrowType.Unknown;
        public int HitDC;
        /// <summary>★ v1.0.3 review4: rounds <see cref="HitBuff"/> lasts on the target (negative: not known), and the kind of effect a
        /// target immune to it is spared (Isekai's Drow Poison asks for poison immunity itself).</summary>
        public float HitRounds = -1f;
        public Kingmaker.Blueprints.Classes.Spells.SpellDescriptor HitGuard;
        public float Chance = 1f;
        public bool CritOnly, FirstOnly;
        /// <summary>★ v0.3.21: the empty-hand weapon a <see cref="BuffPartKind.NaturalWeapon"/> part gives.</summary>
        public Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon Natural;
        /// <summary>
        /// ★ v0.3.70 rage review: a <see cref="BuffPartKind.ForbidsSpells"/> part given by a child buff behind these
        /// Conditionals (checker, branch taken). Inspired Rage's effect gives InspiredRageEffectBuffBeforeMasterSkald unless
        /// the skald has Master Skald or Purt the Living. Checked under the giver's context; null when unconditional.
        /// </summary>
        public (Kingmaker.ElementsSystem.ConditionsChecker Checker, bool Branch)[] Guards;
        /// <summary>★ v0.3.70 rage review: the recipient's fact that lifts the prohibition (ForbidSpellCasting.IgnoreFeature,
        /// checked by the game in OnTurnOn).</summary>
        public Kingmaker.Blueprints.Facts.BlueprintUnitFact ForbidIgnore;
        /// <summary>True when the part comes from PolymorphBonuses and only applies if the recipient has MasterShapeshifter.</summary>
        public bool RequiresMasterShapeshifter;
        public Kingmaker.Blueprints.Facts.BlueprintUnitFact[] FactConditions;
        public AlignmentComponent FactAlignment;
        public bool FactInverted;
        /// <summary>★ v0.7.0 review: the attacker or caster needs every fact in <see cref="FactConditions"/> (the game's
        /// ACBonusAgainstFactOwnerMultiple / SavingThrowBonusAgainstFactMultiple: Veil of Heaven's outsider and evil subtype),
        /// not any one of them.</summary>
        public bool FactsAll;
        public StatType DerivativeBaseStat;
        public bool NimbusEvil;
        public Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility RetaliationSpell;
        public Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage RetaliationDamage;
        public bool RetaliationOnlyMelee;
        public bool OneAttack;
        public bool MetamagicEmpower, MetamagicMaximize;
        public BlueprintBuff InfusedBuff;
        /// <summary>★ v1.0.3 review5: the component itself, where its own fields say when it works.</summary>
        public Kingmaker.Blueprints.BlueprintComponent Component;
        /// <summary>★ v1.0.6 review2: what <see cref="BuffPartKind.SharedParts"/> gives, and to whom: the companion (true) or the party.</summary>
        public List<BuffPart> Shared;
        public bool SharedWithPet;
        /// <summary>★ v1.0.3: Improved Evasion.</summary>
        public bool Improved;
        /// <summary>★ v1.0.3: the hand whose weapon a weapon-enchantment part is on; its value is that hand's share of the attacks.</summary>
        public EnchantedHand Hand;
        /// <summary>★ v1.0.3: a test of the recipient the component makes itself (a trance that needs two weapons).</summary>
        public Func<Kingmaker.EntitySystem.Entities.UnitEntityData, bool> Bearer;
        /// <summary>★ v1.0.3: the amount, read from the recipient by the component itself (a trance's class level).</summary>
        public Func<Kingmaker.EntitySystem.Entities.UnitEntityData, int> BearerAmount;

        /// <summary>★ v0.3.21: a copy for some weapons only.</summary>
        public BuffPart ForWeapons(Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool> weapon, BlueprintBuff owner)
        {
            var copy = (BuffPart)MemberwiseClone();
            var own = Weapon;
            copy.Weapon = own == null ? weapon : w => own(w) && weapon(w);
            copy.Owner = Owner ?? owner;
            return copy;
        }

        /// <summary>★ v1.0.3: a copy for the weapon in <paramref name="hand"/>.</summary>
        public BuffPart OnHand(EnchantedHand hand, BlueprintBuff owner)
        {
            var copy = (BuffPart)MemberwiseClone();
            copy.Hand = hand;
            copy.Owner = Owner ?? owner;
            return copy;
        }

        public override string ToString() =>
            Shared != null ? $"{Kind}({(SharedWithPet ? "companion" : "party")}: {string.Join(", ", Shared)})" :
            $"{Kind}{(Kind == BuffPartKind.Saves && SaveShare < 1f ? $"({Stat})" : "")}{(EnergyType.HasValue ? $"({EnergyType.Value})" : "")} " +
            // ★ v1.0.3 review4: an on-hit effect has no amount; "OnHitBuff 0" read as worth nothing.
            (HitBuff != null ? HitBuff.name + (HitSave != SavingThrowType.Unknown ? $" ({HitSave})" : "") + (HitRounds > 0f ? $" {HitRounds:0.#}rd" : "") + (HitGuard != 0 ? $" not {HitGuard}-immune" : "") :
             EnergyImmunity ? "immune" : Value != null && Value.ValueType != ContextValueType.Simple ? $"{Value.ValueType}" : $"{Fixed + (Value?.Value ?? 0) * Multiplier}") +
            (Descriptor != ModifierDescriptor.UntypedStackable ? $" {Descriptor}" : "") + (Conditional ? " (conditional)" : "") +
            (CasterFact != null ? " (caster's)" : "") + (Guards != null ? " (guarded)" : "");
    }

    public sealed class BuffPartList
    {
        public readonly List<BuffPart> Parts = new List<BuffPart>();
        /// <summary>Component type names that carry an effect this reader does not value.</summary>
        public readonly List<string> Unread = new List<string>();
        /// <summary>★ v0.3.21 (log review): unread components of a caster's fact (see <see cref="BuffPart.CasterFact"/>).</summary>
        public readonly List<KeyValuePair<Kingmaker.Blueprints.Facts.BlueprintUnitFact, string>> CasterUnread =
            new List<KeyValuePair<Kingmaker.Blueprints.Facts.BlueprintUnitFact, string>>();
        public bool Any => Parts.Count > 0;
        /// <summary>★ v1.0.3: something was read that has no value in a fight (skills, initiative).</summary>
        internal bool NonCombat;

        /// <summary>★ v0.3.21 (log review): what is not read of this buff as <paramref name="caster"/> gives it.</summary>
        public IEnumerable<string> UnreadFor(Kingmaker.EntitySystem.Entities.UnitEntityData caster) =>
            Unread.Concat(CasterUnread.Where(u => caster?.Descriptor != null && Kingmaker.UnitLogic.UnitHelper.HasFact(caster.Descriptor, u.Key)).Select(u => u.Value));
        /// <summary>★ v0.3.21: the kinds of effect an immunity part already covers (each counted once).</summary>
        public Kingmaker.Blueprints.Classes.Spells.SpellDescriptor ImmuneTo;

        /// <summary>★ v0.3.21: an immunity to what <paramref name="against"/> names that is not counted yet.</summary>
        public void AddImmunity(BlueprintBuff owner, Kingmaker.Blueprints.Classes.Spells.SpellDescriptor against, int saves, bool conditional)
        {
            var fresh = against & ~ImmuneTo;
            if (fresh == Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None) return;
            ImmuneTo |= fresh;
            Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionalSaves, Owner = owner, Fixed = saves, Against = fresh, Conditional = conditional, Immunity = !conditional });
        }
    }

    public static partial class BuffPartsReader
    {
        private static readonly Dictionary<string, BuffPartList> Cache = new Dictionary<string, BuffPartList>();

        private static readonly Dictionary<string, BuffPartList> EnchantmentCache = new Dictionary<string, BuffPartList>();

        private static readonly System.Reflection.FieldInfo OnSpawnBuffField =
            HarmonyLib.AccessTools.Field(typeof(OnSpawnBuff), "m_buff");
        private static readonly System.Reflection.FieldInfo AutoMetamagicAllowedField =
            HarmonyLib.AccessTools.Field(typeof(AutoMetamagic), "m_AllowedAbilities");

        public static void ClearCache()
        {
            Cache.Clear();
            EnchantmentCache.Clear();
        }

        /// <summary>★ v1.0.3: the weapon effect has a condition at all (the Inquisitor's Bane, BaneEverything, has none: the
        /// game applies it to every target).</summary>
        internal static bool HasLimit(Kingmaker.ElementsSystem.ConditionsChecker check)
        {
            var conditions = check?.Conditions;
            if (conditions != null)
                foreach (var c in conditions) if (c != null) return true;
            return false;
        }

        /// <summary>★ v1.0.3: every condition reads the creature hit and nothing else: its facts (type, subtype) or its alignment.</summary>
        internal static bool ReadsEnemy(Kingmaker.ElementsSystem.ConditionsChecker check, bool onWielder)
        {
            if (onWielder || !HasLimit(check)) return false;
            foreach (var c in check.Conditions)
            {
                if (c == null || c is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionHasFact) continue;
                if (c is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionAlignment a && !a.CheckCaster) continue;
                return false;
            }
            return true;
        }

        /// <summary>
        /// ★ v0.3.21: what a weapon enchantment does to the weapon it is on, as buff parts for its wielder: enhancement
        /// (WeaponEnhancementBonus), keen (WeaponCriticalEdgeIncrease), energy dice on each hit (WeaponEnergyDamageDice),
        /// dice against an alignment (WeaponDamageAgainstAlignment: Holy, Unholy, Axiomatic, Anarchic), bane
        /// (WeaponConditionalDamageDice / WeaponConditionalEnhancementBonus: ★ v1.0.3 for the enemies its condition holds for).
        /// </summary>
        public static BuffPartList ReadEnchantment(Kingmaker.Blueprints.Items.Ecnchantments.BlueprintItemEnchantment enchantment)
        {
            if (enchantment == null) return new BuffPartList();
            string key = enchantment.AssetGuid.ToString();
            if (EnchantmentCache.TryGetValue(key, out var cached)) return cached;
            var list = new BuffPartList();
            try
            {
                foreach (var component in enchantment.ComponentsArray ?? new BlueprintComponent[0])
                {
                    var c = StockComponents.Of(component);
                    switch (c)
                    {
                        case null:
                            break;
                        case WeaponEnhancementBonus e when e.EnhancementBonus > 0:
                            list.Parts.Add(new BuffPart
                            {
                                Kind = BuffPartKind.WeaponEnhancement, Fixed = e.EnhancementBonus,
                                Descriptor = e.Stack ? ModifierDescriptor.UntypedStackable : ModifierDescriptor.Enhancement
                            });
                            break;
                        case Kingmaker.Designers.Mechanics.WeaponEnchants.WeaponCriticalEdgeIncrease _:
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.CritRangeDouble });
                            break;
                        // ★ v0.3.25 (potions): Align Weapon, Bless Weapon - the damage counts as that alignment.
                        case WeaponAlignment aligned:
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.WeaponAlignment, DamageAlignment = aligned.Alignment });
                            break;
                        case WeaponCritAutoconfirmAgainstAlignment autoconfirm:
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.CritAutoconfirm, CritAgainst = autoconfirm.EnemyAlignment });
                            break;
                        case WeaponEnergyDamageDice energy when energy.EnergyDamageDice.Rolls > 0:
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Damage, Formula = energy.EnergyDamageDice, Energy = true });
                            break;
                        case WeaponDamageAgainstAlignment aligned when aligned.Value != null:
                            list.Parts.Add(new BuffPart
                            {
                                Kind = BuffPartKind.Damage, Dice = aligned.Value, Energy = true, AgainstAlignment = aligned.EnemyAlignment
                            });
                            break;
                        case WeaponConditionalDamageDice bane when bane.Damage?.Dice.Rolls > 0 || bane.Damage?.Bonus > 0:
                            list.Parts.Add(new BuffPart
                            {
                                Kind = BuffPartKind.Damage, Formula = bane.Damage.Dice, Fixed = bane.Damage.Bonus,
                                Conditional = HasLimit(bane.Conditions), EnemyCheck = ReadsEnemy(bane.Conditions, bane.CheckWielder) ? bane.Conditions : null,
                                Energy = bane.Damage.TypeDescription?.Type != Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical
                            });
                            break;
                        case WeaponConditionalEnhancementBonus baneEnhancement when baneEnhancement.EnhancementBonus > 0:
                            list.Parts.Add(new BuffPart
                            {
                                Kind = BuffPartKind.WeaponEnhancement, Fixed = baneEnhancement.EnhancementBonus, AddsToWeapon = true,
                                Conditional = HasLimit(baneEnhancement.Conditions),
                                EnemyCheck = ReadsEnemy(baneEnhancement.Conditions, baneEnhancement.CheckWielder) ? baneEnhancement.Conditions : null,
                                Descriptor = ModifierDescriptor.Enhancement
                            });
                            break;
                        case AdditionalDiceOnAttack dice:
                            ReadAdditionalDice(null, dice, list);
                            break;
                        case AddInitiatorAttackWithWeaponTrigger hit when ReadOnHit(null, hit, list):
                            break;
                        default:
                            if (!TryReadWeaponExtra(enchantment, c, list) && !IsBookkeeping(c)) list.Unread.Add(c.GetType().Name);
                            break;
                    }
                }
            }
            catch (Exception ex) { Main.Verbose($"[BuffParts] enchantment {enchantment.name}: {ex.Message}"); }
            EnchantmentCache[key] = list;
            return list;
        }

        /// <summary>★ v1.0.4: what an armour enchantment gives its wearer: the feature it grants, its own stat bonuses.</summary>
        public static BuffPartList ReadArmorEnchantment(Kingmaker.Blueprints.Items.Ecnchantments.BlueprintItemEnchantment enchantment)
        {
            if (enchantment == null) return new BuffPartList();
            string key = "worn:" + enchantment.AssetGuid;
            if (EnchantmentCache.TryGetValue(key, out var cached)) return cached;
            var list = new BuffPartList();
            try
            {
                foreach (var component in enchantment.ComponentsArray ?? new BlueprintComponent[0])
                    switch (StockComponents.Of(component))
                    {
                        case null: break;
                        case Kingmaker.Designers.Mechanics.EquipmentEnchants.AddUnitFeatureEquipment granted:
                            ReadInto(null, granted.Feature?.ComponentsArray, list, 1);
                            break;
                        case Kingmaker.Designers.Mechanics.EquipmentEnchants.AddStatBonusEquipment stat:
                            AddStat(list, null, stat.Stat, stat.Descriptor, stat.Value, null, 1, false);
                            break;
                        case Kingmaker.Designers.Mechanics.Facts.AdvanceArmorStats _: break;   // check penalty only
                        case var other:
                            if (!IsBookkeeping(other)) list.Unread.Add(other.GetType().Name);
                            break;
                    }
            }
            catch (Exception ex) { list.Unread.Add(ex.GetType().Name); }
            EnchantmentCache[key] = list;
            return list;
        }

        public static BuffPartList Read(BlueprintBuff buff)
        {
            if (buff == null) return new BuffPartList();
            string key = buff.AssetGuid.ToString();
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var list = new BuffPartList();
            try { ReadInto(buff, buff.ComponentsArray, list, 0); }
            catch (Exception ex) { Main.Verbose($"[BuffParts] {buff.name}: {ex.Message}"); }
            ReadMarkerBuff(buff, list);
            // ★ v1.0.3: only a skill or initiative bonus: known to be worth nothing in a fight, where a flat guess stood.
            if (list.NonCombat && list.Parts.Count == 0 && list.Unread.Count == 0 && list.CasterUnread.Count == 0)
                list.Parts.Add(new BuffPart { Kind = BuffPartKind.NoCombatValue, Owner = buff });
            Cache[key] = list;
            return list;
        }

        private static void ReadInto(BlueprintBuff owner, BlueprintComponent[] components, BuffPartList list, int depth)
        {
            if (components == null || depth > 2) return;
            foreach (var component in components)
            {
                if (component == null) continue;
                var c = StockComponents.Of(component);   // ★ v1.0.3 review6: Tabletop Tweaks' replacements as the game's own
                switch (c)
                {
                    case AddStatBonus s:
                        AddStat(list, owner, s.Stat, s.Descriptor, fixedValue: s.Value, value: null, multiplier: 1, byBab: s.ScaleByBasicAttackBonus);
                        break;
                    // ★ v1.0.4: a bonus that grows with the bearer's level (a transmuter's physical enhancement, BuffScaling.ScaleBuff).
                    case Kingmaker.Designers.Mechanics.Buffs.AddStatBonusScaled scaled when scaled.Scaling != null && scaled.Scaling.Modifier != 0:
                    {
                        int first = list.Parts.Count;
                        AddStat(list, owner, scaled.Stat, scaled.Descriptor, scaled.Value, null, 1, false);
                        for (int i = first; i < list.Parts.Count; i++)
                        {
                            var part = list.Parts[i];
                            float share = scaled.Value == 0 ? 0f : part.Fixed / (float)scaled.Value;
                            part.Fixed = 0;
                            part.BearerAmount = u => (int)Math.Round(ScaledBonus(scaled, u) * share);
                        }
                        break;
                    }
                    case AddContextStatBonus cs:
                        AddStat(list, owner, cs.Stat, cs.Descriptor, 0, cs.Value, cs.Multiplier, false);
                        break;
                    case AddGenericStatBonus g:
                        AddStat(list, owner, g.Stat, g.Descriptor, g.Value, null, 1, false);
                        break;
                    case AddStatBonusAbilityValue a:
                        AddStat(list, owner, a.Stat, a.Descriptor, 0, a.Value, 1, false);
                        break;
                    // ★ v1.0.3 review6: a bonus that asks whether the bearer has some facts.
                    case AddStatBonusIfHasFact asks when asks.Value != null:
                    {
                        int before = list.Parts.Count;
                        AddStat(list, owner, asks.Stat, asks.Descriptor, 0, asks.Value, 1, false);
                        for (int i = before; i < list.Parts.Count; i++) list.Parts[i].Bearer = u => GivesFactBonus(asks, u);
                        break;
                    }
                    case BuffAllSavesBonus saves:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Saves, Owner = owner, Descriptor = saves.Descriptor, Fixed = saves.Value });
                        break;
                    case TemporaryHitPointsFromAbilityValue thp:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.TempHp, Owner = owner, Descriptor = thp.Descriptor, Value = thp.Value });
                        break;
                    case TemporaryHitPointsRandom rnd:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.TempHp, Owner = owner, Descriptor = rnd.Descriptor, Formula = rnd.Dice, Value = rnd.Bonus,
                            FormulaBonusByCasterLevel = rnd.ScaleBonusByCasterLevel
                        });
                        break;
                    case AddConcealment con:
                        if (con.Concealment == Concealment.None) break;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Concealment, Owner = owner, Fixed = con.Concealment == Concealment.Total ? 50 : 20,
                            Conditional = con.CheckWeaponRangeType || con.CheckDistance
                        });
                        break;
                    case SetAttackerMissChance miss:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.MissChance, Owner = owner, Value = miss.Value, Conditional = true });
                        break;
                    case AddMirrorImage images:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.MirrorImages, Owner = owner, Dice = images.Count, Cap = images.MaxCount });
                        break;
                    case BuffExtraAttack extra:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ExtraAttack, Owner = owner, Fixed = Math.Max(1, extra.Number) });
                        break;
                    case WeaponParametersAttackBonus wa:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Attack, Owner = owner, Descriptor = wa.Descriptor,
                            Fixed = wa.UseContextIstead ? 0 : wa.AttackBonus, Value = wa.UseContextIstead ? wa.ContextAttackBonus : null,
                            RangedOnly = wa.Ranged, MeleeOnly = !wa.Ranged,
                            Conditional = wa.OnlyFinessable || wa.OnlyTwoHanded || wa.SpecificWeaponBlueprint,
                            ScaleByBaseAttack = wa.ScaleByBasicAttackBonus
                        });
                        break;
                    case WeaponParametersDamageBonus wd:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner,
                            Fixed = wd.UseContextIstead ? 0 : wd.DamageBonus, Value = wd.UseContextIstead ? wd.ContextDamageBonus : null,
                            RangedOnly = wd.Ranged, MeleeOnly = !wd.Ranged,
                            Conditional = wd.OnlyFinessable || wd.OnlyTwoHanded || wd.DualWielding || wd.OnlyToOffHandBonus,
                            ScaleByBaseAttack = wd.ScaleByBasicAttackBonus
                        });
                        break;
                    case AdditionalDiceOnAttack dice:
                        ReadAdditionalDice(owner, dice, list);
                        break;
                    case AddDamageResistancePhysical dr:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.PhysicalDR, Owner = owner, Value = dr.Value, Pool = dr.UsePool ? dr.Pool : null });
                        break;
                    // ★ v0.3.21: Protection from Energy absorbs every point of its energy type until its pool is spent
                    // (ProtectionFromEnergy.CalculateValue returns the pool left): the pool is both the amount and the cap.
                    case ProtectionFromEnergy pe:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.EnergyResist, Owner = owner, EnergyType = pe.Type, Value = pe.UsePool ? pe.Pool : pe.Value, Pool = pe.UsePool ? pe.Pool : null });
                        break;
                    case AddDamageResistanceEnergy er:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.EnergyResist, Owner = owner, EnergyType = er.Type, Value = er.Value, Pool = er.UsePool ? er.Pool : null });
                        break;
                    case Kingmaker.Designers.Mechanics.Buffs.ChangeUnitSize size:
                        if (size.SizeDelta > 0 || size.Size > Size.Medium)
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.SizeUp, Owner = owner });
                        break;
                    case ForbidSpellCasting forbid:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ForbidsSpells, Owner = owner, ForbidIgnore = IgnoreOf(forbid) });
                        break;
                    case ArmorClassBonusAgainstAlignment aca:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionalAC, Owner = owner, Descriptor = aca.Descriptor, Fixed = aca.Value, Value = aca.Bonus, Conditional = true, AgainstAlignment = aca.alignment });
                        break;
                    case SavingThrowBonusAgainstAlignment sva:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionalSaves, Owner = owner, Descriptor = sva.Descriptor, Fixed = sva.Value, Value = sva.Bonus, Conditional = true, AgainstAlignment = sva.Alignment });
                        break;
                    // ★ v0.3.19 (class audit B2): components the class blueprints use for their main bonuses - Rage,
                    // Bloodrage and Inspired Rage give their attack and damage this way (melee only), stances and
                    // judgments too; Bit of Luck, Fortune, Lion's Call reroll the d20.
                    case AttackTypeAttackBonus ata:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Attack, Owner = owner, Descriptor = ata.Descriptor, Value = ata.Value, Multiplier = ata.AttackBonus,
                            MeleeOnly = !ata.AllTypesExcept && IsMeleeType(ata.Type) || ata.AllTypesExcept && IsRangedType(ata.Type),
                            RangedOnly = !ata.AllTypesExcept && IsRangedType(ata.Type) || ata.AllTypesExcept && IsMeleeType(ata.Type),
                            Conditional = ata.CheckFact
                        });
                        break;
                    case WeaponAttackTypeDamageBonus wtd:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner, Descriptor = wtd.Descriptor, Value = wtd.Value, Multiplier = wtd.AttackBonus,
                            MeleeOnly = IsMeleeType(wtd.Type), RangedOnly = IsRangedType(wtd.Type)
                        });
                        break;
                    case ACBonusAgainstAttacks acb:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.ArmorClass, Owner = owner, Descriptor = acb.Descriptor, Fixed = acb.ArmorClassBonus, Value = acb.Value,
                            Conditional = acb.AgainstMeleeOnly || acb.AgainstRangedOnly || acb.OnlySneakAttack || acb.OnlyAttacksOfOpportunity ||
                                          acb.IsTouch || acb.CheckArmorCategory || acb.NoShield || acb.OneHanded
                        });
                        break;
                    case TemporaryHitPointsPerLevel tpl:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.TempHp, Owner = owner, Descriptor = tpl.Descriptor, Value = tpl.Value,
                            Multiplier = tpl.HitPointsPerLevel, PerRecipientLevel = true
                        });
                        break;
                    case ModifyD20 d20 when d20.TakeBest && d20.RollsAmount >= 1 && !d20.Replace:
                    {
                        if (d20.Rule == RuleType.SkillCheck) { list.NonCombat = true; break; }   // ★ v1.0.3 (mods)
                        // Two d20s, the better kept: about +3 on a roll that needs 6-15 (ValueModel works in 5 % steps).
                        bool partial = d20.RerollOnlyIfFailed || d20.RerollOnlyIfSuccess || d20.WithChance || d20.AgainstAlignment ||
                                       d20.SpecificDescriptor || d20.DispellOnRerollFinished || d20.DispellOn20;
                        if ((d20.Rule & RuleType.AttackRoll) != 0)
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Fixed = 3, Conditional = partial, Descriptor = ModifierDescriptor.UntypedStackable });
                        if ((d20.Rule & RuleType.SavingThrow) != 0)
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Saves, Owner = owner, Fixed = 3, Conditional = partial, Descriptor = ModifierDescriptor.UntypedStackable });
                        break;
                    }
                    // ★ v1.0.3 (mods): two d20s, the worse kept, on saves (Isekai's Zugzwang): the same three points against its bearer.
                    // ★ v1.0.3 review5: and on attack rolls beside other rolls (the Misfortune hexes). A buff that is nothing else
                    // keeps its own reading (AbilityProfile.WorstOfTwoAttacks).
                    case ModifyD20 worse when !worse.TakeBest && worse.RollsAmount >= 1 && !worse.Replace &&
                                              (worse.Rule & (RuleType.SavingThrow | RuleType.AttackRoll)) != 0 &&
                                              !worse.AddBonus && !worse.AddSavingThrowBonus && !worse.RerollOnlyIfFailed && !worse.RerollOnlyIfSuccess && !worse.WithChance:
                    {
                        bool some = worse.SpecificDescriptor || worse.AgainstAlignment;
                        if ((worse.Rule & RuleType.SavingThrow) != 0)
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Saves, Owner = owner, Fixed = -3, Conditional = some, Descriptor = ModifierDescriptor.Penalty });
                        if ((worse.Rule & RuleType.AttackRoll) != 0)
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.WorseAttacks, Owner = owner, Fixed = 1, Conditional = some, Descriptor = ModifierDescriptor.Penalty });
                        break;
                    }
                    case ModifyD20 d20 when (d20.Rule & RuleType.DispelMagic) != 0 && d20.Replace:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.GuaranteedDispel, Owner = owner, Value = d20.RollResult, Fixed = 0 });
                        // ★ v1.0.6 (audit 17): and every other roll it fixes: a 20 is ten points over the average.
                        if (d20.RollResult is ContextValue fixedRoll && fixedRoll.ValueType == ContextValueType.Simple && fixedRoll.Value > 11)
                        {
                            bool once = d20.DispellOnRerollFinished || d20.DispellOn20 || d20.WithChance || d20.AgainstAlignment || d20.SpecificDescriptor;
                            if ((d20.Rule & RuleType.AttackRoll) != 0)
                                list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Fixed = fixedRoll.Value - 10, Conditional = once, Descriptor = ModifierDescriptor.UntypedStackable });
                            if ((d20.Rule & RuleType.SavingThrow) != 0)
                                list.Parts.Add(new BuffPart { Kind = BuffPartKind.Saves, Owner = owner, Fixed = fixedRoll.Value - 10, Conditional = once, Descriptor = ModifierDescriptor.UntypedStackable });
                        }
                        break;
                    case RangedWeaponSizeChange bow when bow.SizeCategoryChange > 0:
                    {
                        var types = bow.WeaponTypes;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.WeaponDiceUp, Owner = owner, Fixed = bow.SizeCategoryChange, RangedOnly = true,
                            Weapon = types != null && types.Count > 0
                                ? (Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool>)(w =>
                                    w != null && types.Any(r => r?.Get() == w.Type))
                                : (w => w != null && w.IsRanged)
                        });
                        break;
                    }
                    // ★ v1.0.3 review5 (audit): saves against one school (Circle of Clarity: illusions).
                    case SavingThrowBonusAgainstSchool school when school.Value > 0:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionalSaves, Owner = owner, Descriptor = school.ModifierDescriptor, Fixed = school.Value, Conditional = true });
                        break;
                    case SavingThrowBonusAgainstDescriptor svd:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionalSaves, Owner = owner, Descriptor = svd.ModifierDescriptor, Fixed = svd.Value, Value = svd.Bonus, Conditional = true, Against = svd.SpellDescriptor.Value });
                        break;
                    case SavingThrowContextBonusAgainstDescriptor svc:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionalSaves, Owner = owner, Descriptor = svc.ModifierDescriptor, Value = svc.Value, Conditional = true, Against = svc.SpellDescriptor.Value });
                        break;
                    // ★ v0.3.21: Greater Invisibility (stays after attacks), Invisibility and Vanish (end at the first
                    // offensive action against an enemy: BuffInvisibility.HandleUnitMakeOffensiveAction).
                    case BuffInvisibility invisible:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Invisibility, Owner = owner, Fixed = 50,
                            EndsOnAttack = !invisible.NotDispellAfterOffensiveAction && !invisible.DispelWithAChance,
                            Conditional = !invisible.NotDispellAfterOffensiveAction && invisible.DispelWithAChance
                        });
                        break;
                    // ★ v0.3.21: energy dice on each weapon hit (AdditionalDamageOnHit.OnEventAboutToTrigger: Scaled Fist
                    // Draconic Fury), with the weapons it accepts.
                    case AdditionalDamageOnHit onHit when onHit.EnergyDamageDice.Rolls > 0:
                    {
                        var specific = onHit.SpecificWeapon ? onHit.Weapon : null;
                        bool natural = onHit.OnlyNaturalAndUnarmed, melee = onHit.OnlyMelee, isSpecific = onHit.SpecificWeapon;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner, Formula = onHit.EnergyDamageDice, Energy = true, MeleeOnly = melee,
                            Weapon = w => (!natural || w.Type.IsNatural || w.Type.IsUnarmed) && (!melee || w.IsMelee) && (!isSpecific || w == specific)
                        });
                        break;
                    }
                    // ★ v0.3.21: Magic Fang and Greater Magic Fang (EquipmentWeaponTypeEnhancement.CheckWeapon): an
                    // enhancement bonus to attack and damage with natural and unarmed attacks, or one weapon category.
                    case Kingmaker.Designers.Mechanics.EquipmentEnchants.EquipmentWeaponTypeEnhancement fang when fang.Enhancement > 0:
                    {
                        bool all = fang.AllNaturalAndUnarmed;
                        var category = fang.Category;
                        Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool> accepts = w => all && (w.IsNatural || w.IsUnarmed) || w.Category == category;
                        var descriptor = fang.IsStackable ? ModifierDescriptor.UntypedStackable : ModifierDescriptor.Enhancement;
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Descriptor = descriptor, Fixed = fang.Enhancement, Weapon = accepts });
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Damage, Owner = owner, Descriptor = descriptor, Fixed = fang.Enhancement, Weapon = accepts, Enhances = true });
                        break;
                    }
                    // ★ v0.3.21: Lead Blades (IncreaseDiceSizeOnAttack.CheckCondition): the dice of weapons of these
                    // categories as if the weapon were bigger.
                    case IncreaseDiceSizeOnAttack dice:
                    {
                        var categories = dice.CheckWeaponCategories ? dice.Categories : null;
                        var subCategories = dice.CheckWeaponSubCategories ? dice.SubCategories : null;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.WeaponDiceUp, Owner = owner, Fixed = dice.UseContextBonus ? 0 : dice.AdditionalSize,
                            Value = dice.UseContextBonus ? dice.Value : null,
                            Weapon = w => (categories == null || categories.Contains(w.Category)) &&
                                          (subCategories == null || subCategories.Any(sc => w.Category.HasSubCategory(sc)))
                        });
                        break;
                    }
                    case AddFacts facts:
                        foreach (var fact in facts.Facts)
                        {
                            if (fact == null) continue;
                            if (fact is Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility grantedAb &&
                                TryReadGrantedTrapAbility(owner, grantedAb, out var trapPart))
                                list.Parts.Add(trapPart);
                            // ★ v1.0.6 review2: Borrowed Time gives an ability that costs Constitution each use and ends in rounds of
                            // stagger: whether to start it is the player's; once it runs, Borrow Swift is used by its worth.
                            else if (fact is Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility timed &&
                                     TimeSpells.KindOf(timed) == TimeSpells.Kind.BorrowSwift)
                                list.Parts.Add(new BuffPart { Kind = BuffPartKind.NoCombatValue, Owner = owner });
                            else if (!IsAbility(fact))
                                // A buff among them has its own ranks and shared values.
                                ReadInto(fact as BlueprintBuff ?? owner, fact.ComponentsArray, list, depth + 1);
                        }
                        break;
                    // ★ v0.3.21: a Tactician shares a teamwork feat for a few rounds (Vanguard / Forester: AddFactsFromCaster;
                    // Cavalier: AddFeatureIfHasFact, "if it does not have it yet") - read as the feat's own parts.
                    // ★ v0.3.21 (log review): the game adds only the facts the caster has (AddFactsFromCaster.OnActivate);
                    // each part keeps its fact and counts for a caster that has it. Camellia's Inspired Rage carried "hits
                    // hinder" and three unread components from rage powers she does not have (0.3.21 logs). The facts of a
                    // selection too (a Bladebound's black blade feats).
                    case Kingmaker.UnitLogic.FactLogic.AddFactsFromCaster fromCaster:
                    {
                        IEnumerable<Kingmaker.Blueprints.Facts.BlueprintUnitFact> granted = !fromCaster.FeatureFromSelection
                            ? (IEnumerable<Kingmaker.Blueprints.Facts.BlueprintUnitFact>)fromCaster.Facts
                            : fromCaster.Selection != null
                                ? fromCaster.Selection.AllFeatures.Cast<Kingmaker.Blueprints.Facts.BlueprintUnitFact>()
                                : Enumerable.Empty<Kingmaker.Blueprints.Facts.BlueprintUnitFact>();
                        foreach (var fact in granted)
                            if (fact != null) ReadGranted(owner, fact, list, depth, fromCaster: true);
                        break;
                    }
                    case AddFeatureIfHasFact ifHas when ifHas.Feature != null:
                        // Not: added when the bearer lacks the checked fact (the feat itself, for the Cavalier's buffs);
                        // otherwise only for bearers that have it (the feat's own follow-ups): at half.
                        ReadGranted(owner, ifHas.Feature, list, depth, conditional: !ifHas.Not);
                        break;
                    // ★ v0.3.21: teamwork feats (the game's components). Each needs a partner with the same feat next to the
                    // enemy or the bearer - counted at half.
                    case PreciseStrike precise when precise.Damage != null:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner, Formula = precise.Damage.Dice, Fixed = precise.Damage.Bonus,
                            MeleeOnly = true, Conditional = true
                        });
                        break;
                    case OutflankAttackBonus outflank when outflank.AttackBonus > 0:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Attack, Owner = owner, Fixed = outflank.AttackBonus, Descriptor = outflank.Descriptor,
                            MeleeOnly = true, Conditional = true
                        });
                        break;
                    // ★ v0.3.21: Edict of Impenetrable Fortress / Invulnerability (Aeon): immune to physical damage
                    // (AddPhysicalImmunity: every physical form, RuleCalculateDamage) - read as damage reduction no weapon
                    // passes.
                    case Kingmaker.UnitLogic.FactLogic.AddPhysicalImmunity _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.PhysicalDR, Owner = owner, Fixed = 999 });
                        break;
                    case Kingmaker.UnitLogic.FactLogic.CompleteDamageImmunity _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.CompleteDamageImmunity, Owner = owner, Fixed = 1 });
                        break;
                    // ★ v0.3.21: Golden Dragon Might: +N % to the damage the bearer deals (ModifierBonus of RuleDealDamage).
                    case OutcomingDamageAndHealingModifier more when more.Type != OutcomingDamageAndHealingModifier.ModifyingType.OnlyHeal && more.ModifierPercents != null:
                    {
                        int weapon = OutgoingWeaponType(more);
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.DamagePercent, Owner = owner, Value = more.ModifierPercents,
                            MeleeOnly = weapon == 1, RangedOnly = weapon == 2, Conditional = OutgoingLimited(more)
                        });
                        break;
                    }
                    // ★ v0.3.21: a second buff added while a first one is on the bearer (Thousand Bites, Dragon Pride:
                    // BuffExtraEffects.CheckAndReapply): its parts at half.
                    case BuffExtraEffects extra when extra.ExtraEffectBuff != null:
                    {
                        int before = list.Parts.Count;
                        ReadInto(extra.ExtraEffectBuff, extra.ExtraEffectBuff.ComponentsArray, list, depth + 1);
                        for (int i = before; i < list.Parts.Count; i++) list.Parts[i].Conditional = true;
                        break;
                    }
                    // ★ v0.3.21 (verification audit): immunities - counted like a large save bonus against effects of that
                    // kind, for the share of the enemies that can use one (EnemyThreat.ShareUsing).
                    case BuffDescriptorImmunity movementLayer when IsMovementProtection(owner) &&
                         !movementLayer.CheckFact && movementLayer.IgnoreFeature == null:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.MovementDescriptorImmunity, Owner = owner,
                            Fixed = 1, Against = movementLayer.Descriptor.Value });
                        break;
                    case BuffDescriptorImmunity immune when immune.Descriptor.Value != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None:
                        list.AddImmunity(owner, immune.Descriptor.Value, ImmunitySaves, immune.CheckFact);
                        break;
                    // ★ v1.0.3 review4: immunity to spells or a buff by name, as Protection from an alignment has to domination.
                    case AddSpellImmunity named when named.Type == Kingmaker.UnitLogic.Parts.SpellImmunityType.Specific:
                    {
                        var spells = named.Exceptions.Where(s => s != null).ToArray();
                        if (spells.Length > 0)
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellBlock, Owner = owner, Fixed = 1, BlockedSpells = spells, BlocksFrom = named.Alignment });
                        break;
                    }
                    case SpecificBuffImmunity refused when refused.Buff != null && !ChecksCasterFact(refused):
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellBlock, Owner = owner, Fixed = 1, BlockedBuff = refused.Buff, BlocksFrom = refused.Alignment });
                        break;
                    case SpellImmunityToSpellDescriptor spellImmune when spellImmune.Descriptor.Value != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None:
                        list.AddImmunity(owner, spellImmune.Descriptor.Value, ImmunitySaves, false);
                        break;
                    // ★ v0.3.21 (gaps): teamwork feats with numbers - Allied Spellcaster (+2 against spell resistance with an
                    // ally who has it nearby), Shield Wall (+1 shield AC beside one), an attack bonus against some targets
                    // (AttackBonusAgainstFactOwner: Volley Fire): conditional.
                    case AlliedSpellcaster _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellPenetration, Owner = owner, Fixed = 2, Conditional = true });
                        break;
                    case ShieldWall _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ArmorClass, Owner = owner, Fixed = 1, Descriptor = ModifierDescriptor.UntypedStackable, Conditional = true });
                        break;
                    case AttackBonusAgainstFactOwner against:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Attack, Owner = owner, Fixed = against.AttackBonus, Value = against.Bonus,
                                                      Descriptor = against.Descriptor, Conditional = true });
                        break;
                    // ★ v0.3.21 (gaps): what the bearer's hits do (a debuff, extra damage, a kill on a failed save).
                    case AddInitiatorAttackWithWeaponTrigger miss when miss.OnMiss && !miss.OnlyHit && TryReadMissStackAttack(owner, miss, list):
                        break;
                    case AddInitiatorAttackWithWeaponTrigger hit when ReadOnHit(owner, hit, list):
                        break;
                    // ★ v0.3.21 (gaps): spellcasting boosts - valued for a recipient that casts (TacticalEngine.Buffs).
                    case Kingmaker.Designers.Mechanics.Facts.IncreaseAllSpellsDC dc when dc.Value != null:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellDC, Owner = owner, Value = dc.Value, Descriptor = dc.Descriptor });
                        break;
                    case Kingmaker.Designers.Mechanics.Facts.IncreaseSpellSchoolDC schoolDc:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellDC, Owner = owner, Fixed = schoolDc.BonusDC, Descriptor = schoolDc.Descriptor, Conditional = true });
                        break;
                    case Kingmaker.Designers.Mechanics.Facts.IncreaseSpellDescriptorDC descriptorDc:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellDC, Owner = owner, Fixed = descriptorDc.BonusDC, Descriptor = descriptorDc.ModifierDescriptor, Conditional = true });
                        break;
                    case Kingmaker.Designers.Mechanics.Facts.IncreaseCasterLevel cl when cl.Value != null:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.CasterLevel, Owner = owner, Value = cl.Value, Descriptor = cl.Descriptor });
                        break;
                    case Kingmaker.Designers.Mechanics.Facts.IncreaseSpellSchoolCasterLevel schoolCl:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.CasterLevel, Owner = owner, Fixed = schoolCl.BonusLevel, Descriptor = schoolCl.Descriptor, Conditional = true });
                        break;
                    case Kingmaker.Designers.Mechanics.Facts.SpellPenetrationBonus pen when pen.Value != null:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellPenetration, Owner = owner, Value = pen.Value, Descriptor = pen.Descriptor, Conditional = pen.CheckFact });
                        break;
                    case Kingmaker.Designers.Mechanics.Buffs.EmptyHandWeaponOverride claws when claws.Weapon != null && !claws.IsMonkUnarmedStrike:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.NaturalWeapon, Owner = owner, Natural = claws.Weapon });
                        break;
                    case Kingmaker.UnitLogic.FactLogic.AddCondition sees when sees.Condition == Kingmaker.UnitLogic.UnitCondition.SeeInvisibility ||
                                                                              sees.Condition == Kingmaker.UnitLogic.UnitCondition.TrueSeeing:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Sight, Owner = owner,
                            Fixed = sees.Condition == Kingmaker.UnitLogic.UnitCondition.TrueSeeing ? 2 : 1
                        });
                        break;
                    case Kingmaker.UnitLogic.FactLogic.AddCondition aoo when aoo.Condition == Kingmaker.UnitLogic.UnitCondition.ImmuneToAttackOfOpportunity:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.AoOImmunity, Owner = owner, Fixed = 1 });
                        break;
                    case AddSpellResistance sr when sr.Value != null && !sr.AddBonusToResistance &&
                         !sr.AddCR && !sr.AllSpellResistancePenaltyDoNotUse:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SpellResistance, Owner = owner, Value = sr.Value });
                        break;
                    case SavingThrowBonusAgainstAbilityType save when save.Bonus != null &&
                         save.Bonus.ValueType == ContextValueType.Simple && save.Bonus.Value == 0 &&
                         save.Value > 0 && !save.OnlyPositiveValue:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.SavesAgainstAbility, Owner = owner,
                            Fixed = save.Value, Descriptor = save.ModifierDescriptor, AgainstAbilityType = save.AbilityType });
                        break;
                    case ManeuverImmunity maneuver when maneuver.Type == Kingmaker.RuleSystem.Rules.CombatManeuver.Grapple && IsMovementProtection(owner):
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.GrappleImmunity, Owner = owner, Fixed = 1 });
                        break;
                    case AddConditionImmunity movement when RelevantMovementImmunity(movement.Condition) &&
                         IsMovementProtection(owner):
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ConditionImmunity, Owner = owner,
                            Fixed = 1, ImmuneCondition = movement.Condition });
                        break;
                    case AddConditionImmunity conditionImmune when ConditionDescriptor(conditionImmune.Condition) != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None:
                        list.AddImmunity(owner, ConditionDescriptor(conditionImmune.Condition), ImmunitySaves, false);
                        break;
                    case AddEnergyDamageImmunity energyImmune:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.EnergyResist, Owner = owner, EnergyType = energyImmune.EnergyType, EnergyImmunity = true });
                        break;
                    case AddEnergyImmunity energyImmune2:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.EnergyResist, Owner = owner, EnergyType = energyImmune2.Type, EnergyImmunity = true, EnergyImmunityRespectsSuppression = true });
                        break;
                    case AddImmunityToEnergyDrain _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.EnergyDrainImmunity, Owner = owner, Fixed = 1 });
                        break;
                    // ★ v0.3.21 (verification audit): a weapon enchantment the buff keeps on the weapon in hand (Divine Weapon
                    // Bond, Arcane Pool, Sacred Weapon: BuffEnchantWornItem / BuffEnchantAnyWeapon) - the enchantment's parts.
                    case BuffEnchantWornItem worn when worn.Enchantment != null && (worn.AllWeapons || worn.Slot == Kingmaker.UI.GenericSlot.EquipSlotBase.SlotType.PrimaryHand):
                        foreach (var part in ReadEnchantment(worn.Enchantment).Parts) list.Parts.Add(part.ForWeapons(w => true, owner));
                        break;
                    // ★ v0.3.25 (potions): Magical Vestment - an armor or shield enhancement, valued by what it adds to the
                    // recipient's own armor or shield (TacticalEngine.ArmorEnchantParts); nothing to read here.
                    case BuffEnchantArmor _:
                        break;
                    case BuffEnchantAnyWeapon any when any.Enchantment != null && any.Slot == Kingmaker.UI.GenericSlot.EquipSlotBase.SlotType.PrimaryHand:
                        foreach (var part in ReadEnchantment(any.Enchantment).Parts) list.Parts.Add(part.ForWeapons(w => true, owner));
                        break;
                    // ★ v1.0.3: the same for the off hand's weapon or a creature's other limbs (Expanded Content's Artifice
                    // blessing, a Shifter's claws).
                    case BuffEnchantWornItem worn when worn.Enchantment != null && TryHand(worn.Slot, out var wornHand):
                        ReadOtherHand(worn.Enchantment, wornHand, owner, list);
                        break;
                    case BuffEnchantAnyWeapon any when any.Enchantment != null && TryHand(any.Slot, out var anyHand):
                        ReadOtherHand(any.Enchantment, anyHand, owner, list);
                        break;
                    case Kingmaker.UnitLogic.Buffs.Components.AddEffectFastHealing fast:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.FastHealing, Owner = owner, Fixed = fast.Heal, Value = fast.Bonus });
                        break;
                    case BackToBack _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ArmorClass, Owner = owner, Fixed = 2, Conditional = true });
                        break;
                    case ShakeItOff _:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.Saves, Owner = owner, Fixed = 1, Conditional = true });
                        break;
                    case AddFactContextActions actions:
                        // Haste: HasteBuff only switches on HasteBuffEffect (Spells/Level3/HasteBuff).
                        foreach (var child in BuffEffectAnalyzer.ChildBuffs(actions))
                            ReadInto(child, child.ComponentsArray, list, depth + 1);
                        // ★ v0.3.21 (gaps): a stat change made when the buff starts (BuffActionAddStatBonus: Ray of
                        // Enfeeblement's Strength penalty, a shared value of 1d6 + 1 per 2 levels, x-1).
                        ReadActivatedStats(owner, actions.Activated?.Actions, list, false, 0);
                        // ★ v0.3.70 rage review: a spell prohibition a child buff gives behind conditions (Inspired Rage).
                        ReadGuardedBans(actions.Activated?.Actions, list, null, 0);
                        ReadRoundHeal(owner, actions, list);
                        ReadTradeOffActions(owner, actions, list, depth);
                        break;
                    // ★ v0.3.21: Protective Luck (witch / shaman hex): whoever attacks the bearer gets misfortune before the
                    // roll (AddTargetBeforeAttackRollTrigger.ActionsOnAttacker -> a buff whose ModifyD20 rolls the attack
                    // twice and keeps the worse): about +3 AC against every attacker (ValueModel works in 5 % steps).
                    case AddTargetBeforeAttackRollTrigger before when MisfortuneOnAttacker(before):
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.ArmorClass, Owner = owner, Fixed = 3, Descriptor = ModifierDescriptor.UntypedStackable,
                            Conditional = before.OnlyMelee || before.NotReach || before.CheckDescriptor
                        });
                        break;
                    case AddTargetBeforeAttackRollTrigger before when NextAttackPenaltyOnAttacker(before, owner, out var nextPen):
                        list.Parts.Add(nextPen);
                        break;
                    case ACBonusAgainstFactOwner ac when ac.Bonus > 0:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.ArmorClass, Owner = owner, Fixed = ac.Bonus, Descriptor = ac.Descriptor,
                            FactConditions = ac.CheckedFact != null ? new[] { ac.CheckedFact } : null,
                            Conditional = ac.CheckedFact == null && ac.Alignment == AlignmentComponent.None,
                            FactAlignment = ac.Alignment, FactInverted = ac.NoFact
                        });
                        break;
                    case ACBonusAgainstFactOwnerMultiple acm when acm.Bonus > 0:
                    {
                        var facts = acm.Facts.Where(f => f != null).ToArray();
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.ArmorClass, Owner = owner, Fixed = acm.Bonus, Descriptor = acm.Descriptor,
                            FactConditions = facts.Length > 0 ? facts : null, FactsAll = true,
                            Conditional = facts.Length == 0 && acm.Alignment == AlignmentComponent.None,
                            FactAlignment = acm.Alignment
                        });
                        break;
                    }
                    case SavingThrowBonusAgainstFact sv when sv.Value > 0:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Saves, Owner = owner, Fixed = sv.Value, Descriptor = sv.Descriptor,
                            FactConditions = sv.CheckedFact != null ? new Kingmaker.Blueprints.Facts.BlueprintUnitFact[] { sv.CheckedFact } : null,
                            Conditional = sv.CheckedFact == null && sv.Alignment == AlignmentComponent.None,
                            FactAlignment = sv.Alignment
                        });
                        break;
                    case SavingThrowBonusAgainstFactMultiple svm when svm.Value > 0:
                    {
                        var facts = svm.Facts.Where(f => f != null).ToArray();
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Saves, Owner = owner, Fixed = svm.Value, Descriptor = svm.Descriptor,
                            FactConditions = facts.Length > 0 ? facts : null, FactsAll = true,
                            Conditional = facts.Length == 0 && svm.Alignment == AlignmentComponent.None,
                            FactAlignment = svm.Alignment
                        });
                        break;
                    }
                    case DerivativeStatBonus deriv when deriv.DerivativeStat == StatType.SaveFortitude ||
                                                       deriv.DerivativeStat == StatType.SaveReflex ||
                                                       deriv.DerivativeStat == StatType.SaveWill:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.DerivativeSaves, Owner = owner,
                            DerivativeBaseStat = deriv.BaseStat, Stat = deriv.DerivativeStat,
                            SaveShare = 1f / 3f, Descriptor = deriv.Descriptor
                        });
                        break;
                    case WeaponCriticalEdgeIncreaseStackable flatCrit when flatCrit.Value > 0:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.CritEdgeFlat, Owner = owner, Fixed = flatCrit.Value,
                            Weapon = WeaponCategoryPredicate(flatCrit.IncludeCategories, flatCrit.ExcludeCategories),
                            Conditional = (flatCrit.IncludeAttackTypes?.Length ?? 0) > 0 || (flatCrit.ExcludeAttackTypes?.Length ?? 0) > 0
                        });
                        break;
                    case AttackTypeCriticalMultiplierIncrease mult when mult.AdditionalMultiplier > 0 &&
                                                                       (mult.Type == WeaponRangeType.Melee || mult.Type == WeaponRangeType.Ranged):
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.CritMultiplier, Owner = owner, Fixed = mult.AdditionalMultiplier,
                            MeleeOnly = mult.Type == WeaponRangeType.Melee,
                            RangedOnly = mult.Type == WeaponRangeType.Ranged
                        });
                        break;
                    case AddNimbusDamageDivisor nimbus:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.NimbusDivisor, Owner = owner, Fixed = 1,
                            NimbusEvil = ReadNimbusIsSacred(nimbus)
                        });
                        break;
                    case AddTargetAttackRollTrigger hitBack:
                        if (TryReadRetaliation(hitBack.OnlyHit, hitBack.CriticalHit, hitBack.OnlyMelee, hitBack.ActionsOnAttacker, owner, out var retPart))
                            list.Parts.Add(retPart);
                        else if (hitBack.OnlyHit || (hitBack.ActionsOnAttacker?.Actions?.Length ?? 0) > 0 || !RemovesSelf(hitBack.ActionOnSelf, owner))
                            list.Unread.Add(c.GetType().Name);
                        break;
                    case AddTargetAttackWithWeaponTrigger hitWpn:
                        if (TryReadRetaliation(hitWpn.OnlyHit, hitWpn.CriticalHit, hitWpn.OnlyMelee, hitWpn.ActionsOnAttacker, owner, out var retWpnPart))
                            list.Parts.Add(retWpnPart);
                        else if (hitWpn.OnlyHit || (hitWpn.ActionsOnAttacker?.Actions?.Length ?? 0) > 0 || !RemovesSelf(hitWpn.ActionOnSelf, owner))
                            list.Unread.Add(c.GetType().Name);
                        break;
                    case AddImmunityToCriticalHits _:
                    {
                        bool oneAttack = false;
                        foreach (var comp in components)
                            if (comp is AddTargetAttackRollTrigger r && !r.OnlyHit &&
                                (r.ActionsOnAttacker?.Actions?.Length ?? 0) == 0 && RemovesSelf(r.ActionOnSelf, owner))
                            { oneAttack = true; break; }
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.CritImmunity, Owner = owner, Fixed = 1, OneAttack = oneAttack
                        });
                        break;
                    }
                    case AddInitiatorAttackRollTrigger _:
                    case AddInitiatorSkillRollTrigger _:
                    case AddInitiatorSavingThrowTrigger _:
                    case AddInitiatorPartySkillRollTrigger _:
                        // Guidance's triggers only remove the buff; others do something on the roll.
                        if (!CompanionAI_Pathfinder.Tactics.AbilityProfile.IsSpentByRoll(owner)) list.Unread.Add(c.GetType().Name);
                        break;
                    case Kingmaker.UnitLogic.Buffs.PolymorphBonuses polyBonus:
                    {
                        int master = ReadMasterShapeshifterBonus(polyBonus);
                        if (master > 0)
                        {
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Strength, Owner = owner, Stat = StatType.Strength, Descriptor = ModifierDescriptor.MasterShapeshifter, Fixed = master, RequiresMasterShapeshifter = true });
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Dexterity, Owner = owner, Stat = StatType.Dexterity, Descriptor = ModifierDescriptor.MasterShapeshifter, Fixed = master, RequiresMasterShapeshifter = true });
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.Constitution, Owner = owner, Stat = StatType.Constitution, Descriptor = ModifierDescriptor.MasterShapeshifter, Fixed = master, RequiresMasterShapeshifter = true });
                        }
                        break;
                    }
                    case WeaponCategoryAttackBonus wcat when wcat.AttackBonus != 0:
                    {
                        var category = wcat.Category;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Attack, Owner = owner, Descriptor = wcat.Descriptor,
                            Fixed = wcat.AttackBonus, Weapon = w => w.Category == category
                        });
                        break;
                    }
                    case BuffMovementSpeed speed:
                        if (speed.Value > 0 || (speed.ContextBonus != null &&
                            (speed.ContextBonus.ValueType != ContextValueType.Simple || speed.ContextBonus.Value > 0)))
                            list.Parts.Add(new BuffPart
                            {
                                Kind = BuffPartKind.MovementSpeed, Owner = owner, Descriptor = speed.Descriptor,
                                Fixed = speed.Value, Value = speed.ContextBonus
                            });
                        break;
                    case AddCumulativeDamageBonus cum:
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.CumulativeHitDamage, Owner = owner, Fixed = 1,
                            Weapon = cum.OnlyNaturalAttacks
                                ? (Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool>)(w => w != null && w.IsNatural)
                                : null
                        });
                        break;
                    case WeaponGroupAttackBonus wgrp when wgrp.AttackBonus != 0:
                    {
                        var grp = wgrp.WeaponGroup;
                        list.Parts.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Attack, Owner = owner, Descriptor = wgrp.Descriptor, Fixed = wgrp.AttackBonus,
                            Weapon = w => w != null && Kingmaker.Blueprints.Items.Weapons.WeaponFighterGroupHelper.Contains(w.FighterGroup, grp)
                        });
                        break;
                    }
                    case AddMechanicsFeature feat when feat.Feature == AddMechanicsFeature.MechanicsFeatureType.ImmunityToArmorSpeedPenalty:
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ArmorSpeedImmunity, Owner = owner, Fixed = 10 });
                        break;
                    case DeathActions death when TryReadBreathOfLife(death, owner, out var lifePart):
                        list.Parts.Add(lifePart);
                        break;
                    case OnSpawnBuff spawn when TryReadOnSpawnBuff(owner, spawn, out var spawnPart):
                        list.Parts.Add(spawnPart);
                        break;
                    case AutoMetamagic auto when TryReadConsumableMetamagic(owner, auto, out var metaPart):
                        list.Parts.Add(metaPart);
                        break;
                    case AddAbilityUseTrigger use:
                        if (!use.AfterCast && TryReadBombIntDamage(owner, use, out var bombPart))
                            list.Parts.Add(bombPart);
                        else if (!CompanionAI_Pathfinder.Tactics.AbilityProfile.IsSpentByCast(owner))
                            list.Unread.Add(c.GetType().Name);
                        break;
                    default:
                        if (!TryReadExtra(owner, c, list) && !IsBookkeeping(c)) list.Unread.Add(c.GetType().Name);
                        break;
                }
            }
        }

        /// <summary>
        /// ★ v0.3.21 (gaps): an on-hit trigger's effects as parts; true when it was read (or only spends the buff: its
        /// removal). Triggers on a miss, before the attack, on the attacker, on attacks of opportunity or on a kill are not
        /// read; an action other than a buff, damage, a kill, a save or a removal marks the trigger as partly unread.
        /// </summary>
        private static bool ReadOnHit(BlueprintBuff owner, AddInitiatorAttackWithWeaponTrigger t, BuffPartList list)
        {
            try
            {
                var found = new List<BuffPart>();
                bool unknown = false;
                WalkOnHit(owner, t.Action?.Actions, found, false, SavingThrowType.Unknown, 0, null, false, 0, ref unknown);
                if (found.Count == 0) return !unknown;   // only removals (a buff spent by the attack): nothing to value
                if (t.OnMiss || t.TriggerBeforeAttack || t.ActionsOnInitiator || t.OnAttackOfOpportunity || t.ReduceHPToZero ||
                    t.DamageMoreTargetMaxHP || !t.OnlyHit)
                    return false;
                bool conditional = t.OnlySneakAttack || t.CheckWeaponGroup || t.CheckPhysicalDamageForm || t.CheckDistance ||
                                   t.OnCharge || t.DuelistWeapon || t.AllNaturalAndUnarmed || t.OnlyOnFullAttack;
                foreach (var part in found)
                {
                    var p = part;
                    p.Chance = t.OnlyNatural20 ? 0.05f : 1f;
                    p.CritOnly = t.CriticalHit;
                    p.FirstOnly = t.OnlyOnFirstAttack || t.OnlyOnFirstHit;
                    p.Conditional |= conditional;
                    if (t.CheckWeaponBlueprint && t.WeaponBlueprint != null)
                    {
                        var only = t.WeaponBlueprint;
                        p = p.ForWeapons(w => w == only, owner);
                    }
                    else if (t.CheckWeaponCategory)
                    {
                        var category = t.Category;
                        p = p.ForWeapons(w => w.Category == category, owner);
                    }
                    if (t.CheckWeaponRangeType)
                    {
                        if (t.RangeType == Kingmaker.Enums.WeaponRangeType.Ranged) p.RangedOnly = true;
                        else if (t.RangeType == Kingmaker.Enums.WeaponRangeType.Melee) p.MeleeOnly = true;
                        else p.Conditional = true;
                    }
                    list.Parts.Add(p);
                }
                if (unknown) list.Unread.Add(nameof(AddInitiatorAttackWithWeaponTrigger));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void WalkOnHit(BlueprintBuff owner, Kingmaker.ElementsSystem.GameAction[] actions, List<BuffPart> found, bool conditional,
                                      SavingThrowType save, int customDc, Kingmaker.Blueprints.Facts.BlueprintUnitFact[] factConds,
                                      bool factInverted, int depth, ref bool unknown)
        {
            if (actions == null || depth > 5) return;
            foreach (var action in actions)
            {
                switch (action)
                {
                    // ★ v0.3.21 (review): a buff that kills its bearer as it starts is a kill (True Judgment).
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff killing when killing.Buff != null && !killing.ToCaster &&
                                                                                            CompanionAI_Pathfinder.Tactics.AbilityProfile.KillsOnStart(killing.Buff):
                        found.Add(new BuffPart
                        {
                            Kind = BuffPartKind.OnHitKill, Owner = owner, HitSave = save, HitDC = customDc,
                            Conditional = conditional, FactConditions = factConds, FactInverted = factInverted
                        });
                        break;
                    // A debuff on the target; anything else it puts there (a mark of the bearer's) stays unread.
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply when apply.Buff != null && !apply.ToCaster &&
                                                                                          CompanionAI_Pathfinder.Tactics.AbilityProfile.IsHarmfulBuff(apply.Buff, carriers: false):
                        found.Add(new BuffPart
                        {
                            Kind = BuffPartKind.OnHitBuff, Owner = owner, HitBuff = apply.Buff, HitSave = save, HitDC = customDc,
                            HitRounds = CompanionAI_Pathfinder.Tactics.AbilityProfile.ExpectedRounds(apply),
                            Conditional = conditional, FactConditions = factConds, FactInverted = factInverted
                        });
                        break;
                    // ★ v1.0.3: a wound that deals damage each round (a bleeding weapon).
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff wound when wound.Buff != null && !wound.ToCaster &&
                                                                                          CompanionAI_Pathfinder.Tactics.CombatMath.IsPeriodicDamageCarrier(wound.Buff):
                        found.Add(new BuffPart
                        {
                            Kind = BuffPartKind.OnHitWound, Owner = owner, HitBuff = wound.Buff, HitSave = save, HitDC = customDc,
                            Conditional = conditional, FactConditions = factConds, FactInverted = factInverted
                        });
                        break;
                    // ★ v0.3.21 (review): an empty buff on the target is a cooldown marker (True Judgment's), no effect.
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff marker when marker.Buff != null &&
                                                                                           (marker.Buff.ComponentsArray?.All(x => x == null) ?? true):
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage deal when deal.Value != null && !deal.IsAoE:
                        found.Add(new BuffPart
                        {
                            Kind = BuffPartKind.Damage, Owner = owner, Dice = deal.Value, Energy = true,
                            Conditional = conditional || save != SavingThrowType.Unknown,
                            FactConditions = factConds, FactInverted = factInverted
                        });
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionKill _:
                        found.Add(new BuffPart
                        {
                            Kind = BuffPartKind.OnHitKill, Owner = owner, HitSave = save, HitDC = customDc,
                            Conditional = conditional, FactConditions = factConds, FactInverted = factInverted
                        });
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow saving:
                    {
                        int nextDc = saving.HasCustomDC && saving.CustomDC != null &&
                                     saving.CustomDC.ValueType == ContextValueType.Simple && saving.CustomDC.Value > 0
                            ? saving.CustomDC.Value : customDc;
                        WalkOnHit(owner, saving.Actions?.Actions, found, conditional, saving.Type, nextDc, factConds, factInverted, depth + 1, ref unknown);
                        break;
                    }
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved saved:
                        WalkOnHit(owner, saved.Failed?.Actions, found, conditional, save, customDc, factConds, factInverted, depth + 1, ref unknown);
                        break;
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional branch:
                    {
                        var conds = branch.ConditionsChecker?.Conditions;
                        if (factConds == null && conds != null && conds.Length == 1 &&
                            conds[0] is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionHasFact hasFact &&
                            hasFact.Fact != null)
                        {
                            var arr = new[] { hasFact.Fact };
                            WalkOnHit(owner, branch.IfTrue?.Actions, found, conditional, save, customDc, arr, hasFact.Not, depth + 1, ref unknown);
                            WalkOnHit(owner, branch.IfFalse?.Actions, found, conditional, save, customDc, arr, !hasFact.Not, depth + 1, ref unknown);
                        }
                        else if (conds != null && conds.Length == 1 && ImmunityGuard(conds[0]) is var guard &&
                                 guard != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None)
                        {
                            // ★ v1.0.3 review4: "is the target immune to poison?" is asked of the target itself, not halved for all.
                            int before = found.Count;
                            WalkOnHit(owner, (conds[0].Not ? branch.IfTrue : branch.IfFalse)?.Actions, found, conditional, save, customDc, factConds, factInverted, depth + 1, ref unknown);
                            for (int i = before; i < found.Count; i++) found[i].HitGuard |= guard;
                        }
                        else if (conds != null && conds.Length == 1 &&
                                 conds[0] is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionCasterHasFact &&
                                 (branch.IfTrue?.Actions?.Length ?? 0) > 0 && (branch.IfFalse?.Actions?.Length ?? 0) > 0)
                        {
                            // E.g. DisruptingWeapon: spell-DC branch when Buff is present, fallback CustomDC=14 otherwise (do not duplicate/halve).
                            WalkOnHit(owner, branch.IfTrue?.Actions, found, conditional, save, customDc, factConds, factInverted, depth + 1, ref unknown);
                        }
                        else
                        {
                            WalkOnHit(owner, branch.IfTrue?.Actions, found, true, save, customDc, factConds, factInverted, depth + 1, ref unknown);
                            WalkOnHit(owner, branch.IfFalse?.Actions, found, true, save, customDc, factConds, factInverted, depth + 1, ref unknown);
                        }
                        break;
                    }
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveSelf _:
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff _:
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionChangeSharedValue _:
                        break;
                    default:
                        unknown = true;
                        break;
                }
            }
        }

        /// <summary>
        /// ★ v0.3.21 (gaps): stat changes among a buff's start actions - directly, behind a save (the failed branch: the full
        /// change; a passed save halves it for Ray of Enfeeblement, so this is its upper end) or a Conditional (marked
        /// conditional).
        /// </summary>
        private static void ReadActivatedStats(BlueprintBuff owner, Kingmaker.ElementsSystem.GameAction[] actions, BuffPartList list,
                                               bool conditional, int depth)
        {
            if (actions == null || depth > 4) return;
            foreach (var action in actions)
            {
                switch (action)
                {
                    case Kingmaker.UnitLogic.Buffs.Actions.BuffActionAddStatBonus stat when stat.Value != null:
                    {
                        int before = list.Parts.Count;
                        AddStat(list, owner, stat.Stat, stat.Descriptor, 0, stat.Value, 1, false);
                        for (int i = before; i < list.Parts.Count; i++) list.Parts[i].Conditional |= conditional;
                        break;
                    }
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow saving:
                        ReadActivatedStats(owner, saving.Actions?.Actions, list, conditional, depth + 1);
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved saved:
                        ReadActivatedStats(owner, saved.Failed?.Actions, list, conditional, depth + 1);
                        break;
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional branch:
                        ReadActivatedStats(owner, branch.IfTrue?.Actions, list, true, depth + 1);
                        ReadActivatedStats(owner, branch.IfFalse?.Actions, list, true, depth + 1);
                        break;
                }
            }
        }

        /// <summary>
        /// ★ v0.3.70 rage review: child buffs that forbid spellcasting, applied by a buff's start actions behind Conditionals
        /// (an unconditional child is read with the buff itself, BuffEffectAnalyzer.ChildBuffs). InspiredRageEffectBuff applies
        /// InspiredRageEffectBuffBeforeMasterSkald (AsChild, ForbidSpellCasting) unless the skald has Master Skald or Purt the
        /// Living: in the v0.3.70 playtest the reader followed no such branch, so the rage counted as a pure gain for every
        /// summon whose attacks are spell-like. Only the prohibition is read here; the branch's other buffs stay as before.
        /// </summary>
        private static void ReadGuardedBans(Kingmaker.ElementsSystem.GameAction[] actions, BuffPartList list,
                                            List<(Kingmaker.ElementsSystem.ConditionsChecker, bool)> guards, int depth)
        {
            if (actions == null || depth > 4) return;
            foreach (var action in actions)
            {
                switch (action)
                {
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply
                        when guards != null && apply.Buff != null && !apply.ToCaster:
                    {
                        var forbid = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<ForbidSpellCasting>(apply.Buff);
                        if (forbid == null) break;
                        var path = guards.ToArray();
                        if (list.Parts.Any(x => x.Kind == BuffPartKind.ForbidsSpells && x.Owner == apply.Buff && SamePath(x.Guards, path))) break;
                        list.Parts.Add(new BuffPart { Kind = BuffPartKind.ForbidsSpells, Owner = apply.Buff, Guards = path, ForbidIgnore = IgnoreOf(forbid) });
                        break;
                    }
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional branch:
                    {
                        var onTrue = guards == null ? new List<(Kingmaker.ElementsSystem.ConditionsChecker, bool)>() : new List<(Kingmaker.ElementsSystem.ConditionsChecker, bool)>(guards);
                        onTrue.Add((branch.ConditionsChecker, true));
                        ReadGuardedBans(branch.IfTrue?.Actions, list, onTrue, depth + 1);
                        var onFalse = guards == null ? new List<(Kingmaker.ElementsSystem.ConditionsChecker, bool)>() : new List<(Kingmaker.ElementsSystem.ConditionsChecker, bool)>(guards);
                        onFalse.Add((branch.ConditionsChecker, false));
                        ReadGuardedBans(branch.IfFalse?.Actions, list, onFalse, depth + 1);
                        break;
                    }
                }
            }
        }

        private static bool SamePath((Kingmaker.ElementsSystem.ConditionsChecker Checker, bool Branch)[] a,
                                     (Kingmaker.ElementsSystem.ConditionsChecker Checker, bool Branch)[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!ReferenceEquals(a[i].Checker, b[i].Checker) || a[i].Branch != b[i].Branch) return false;
            return true;
        }

        private static Kingmaker.Blueprints.Facts.BlueprintUnitFact IgnoreOf(ForbidSpellCasting forbid)
        {
            try { return forbid.IgnoreFeature; }
            catch { return null; }
        }

        /// <summary>★ v0.3.21: the parts of a feature a buff grants, marked with it (see <see cref="BuffPart.Granted"/>).</summary>
        /// <param name="fromCaster">★ log review: a fact of the caster's (see <see cref="BuffPart.CasterFact"/>).</param>
        private static void ReadGranted(BlueprintBuff owner, Kingmaker.Blueprints.Facts.BlueprintUnitFact fact, BuffPartList list, int depth,
                                        bool conditional = false, bool fromCaster = false)
        {
            // ★ v0.3.21 (log review): a granted ability or toggle is something to use, not an effect on the bearer.
            if (IsAbility(fact)) return;
            int before = list.Parts.Count, unreadBefore = list.Unread.Count;
            ReadInto(owner, fact.ComponentsArray, list, depth + 1);
            for (int i = before; i < list.Parts.Count; i++)
            {
                list.Parts[i].Granted = list.Parts[i].Granted ?? fact;
                if (conditional) list.Parts[i].Conditional = true;
                if (fromCaster) list.Parts[i].CasterFact = fact;
            }
            if (!fromCaster || list.Unread.Count == unreadBefore) return;
            for (int i = unreadBefore; i < list.Unread.Count; i++)
                list.CasterUnread.Add(new KeyValuePair<Kingmaker.Blueprints.Facts.BlueprintUnitFact, string>(fact, list.Unread[i]));
            list.Unread.RemoveRange(unreadBefore, list.Unread.Count - unreadBefore);
        }

        /// <summary>★ v0.3.21 (log review): an ability or a toggle (its components run when used, not on the bearer).</summary>
        private static bool IsAbility(Kingmaker.Blueprints.Facts.BlueprintUnitFact fact) =>
            fact is Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility ||
            fact is Kingmaker.UnitLogic.ActivatableAbilities.BlueprintActivatableAbility;

        private static void AddStat(BuffPartList list, BlueprintBuff owner, StatType stat, ModifierDescriptor descriptor, int fixedValue,
                                    ContextValue value, int multiplier, bool byBab)
        {
            BuffPartKind kind;
            float share = 1f;
            switch (stat)
            {
                case StatType.AdditionalAttackBonus: kind = BuffPartKind.Attack; break;
                case StatType.AdditionalDamage: kind = BuffPartKind.Damage; break;
                case StatType.AC: kind = BuffPartKind.ArmorClass; break;
                case StatType.SaveFortitude:
                case StatType.SaveReflex:
                case StatType.SaveWill: kind = BuffPartKind.Saves; share = 1f / 3f; break;
                case StatType.Strength: kind = BuffPartKind.Strength; break;
                case StatType.Dexterity: kind = BuffPartKind.Dexterity; break;
                case StatType.Constitution: kind = BuffPartKind.Constitution; break;
                case StatType.Intelligence:
                case StatType.Wisdom:
                case StatType.Charisma: kind = BuffPartKind.MentalStat; break;
                case StatType.TemporaryHitPoints: kind = BuffPartKind.TempHp; break;
                case StatType.SneakAttack: kind = BuffPartKind.SneakAttack; break;
                case StatType.AdditionalCMB: kind = BuffPartKind.Maneuvers; break;   // ★ v1.0.6 (audit 17)
                case StatType.BonusCasterLevel: kind = BuffPartKind.CasterLevel; break;   // ★ v1.0.6 review2 (Dark Rites)
                // ★ v1.0.3: speed and reach, as from the components made for them (Expeditious Retreat's BuffMovementSpeed).
                case StatType.Speed:
                case StatType.Reach:
                    if ((value == null ? fixedValue : fixedValue + (value.ValueType == ContextValueType.Simple ? value.Value * multiplier : multiplier)) <= 0) return;
                    kind = stat == StatType.Speed ? BuffPartKind.MovementSpeed : BuffPartKind.Reach;
                    break;
                default:
                    // Skills, initiative, CMD: no combat value here (known, not unread).
                    if (stat == StatType.Initiative || StatTypeHelper.IsSkill(stat)) list.NonCombat = true;
                    return;
            }
            list.Parts.Add(new BuffPart
            {
                Kind = kind, Owner = owner, Stat = stat, Descriptor = descriptor, Fixed = fixedValue, Value = value,
                Multiplier = multiplier, ScaleByBaseAttack = byBab, SaveShare = share
            });
        }

        /// <summary>★ v0.3.21: an immunity reads as this many points of save bonus against its kind of effect.</summary>
        private const int ImmunitySaves = 10;

        /// <summary>★ v1.0.3 review4: the immunity a mod's own condition asks its target for (Isekai's ContextConditionImmuneToPoison),
        /// by name: the game has no such condition. None for any other.</summary>
        private static Kingmaker.Blueprints.Classes.Spells.SpellDescriptor ImmunityGuard(Kingmaker.ElementsSystem.Condition condition) =>
            condition?.GetType().Name == "ContextConditionImmuneToPoison"
                ? Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Poison : Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;

        private static readonly System.Reflection.FieldInfo CheckCasterFactField = HarmonyLib.AccessTools.Field(typeof(SpecificBuffImmunity), "m_CheckCasterFact");

        private static bool ChecksCasterFact(SpecificBuffImmunity immunity) =>
            CheckCasterFactField == null || (bool)CheckCasterFactField.GetValue(immunity);
        /// <summary>★ v0.3.21: the kind of effect that imposes a condition (for immunity to it).</summary>
        private static bool IsMovementProtection(BlueprintBuff owner) =>
            owner?.GetComponent<ManeuverImmunity>()?.Type == Kingmaker.RuleSystem.Rules.CombatManeuver.Grapple &&
            owner.ComponentsArray.OfType<AddConditionImmunity>().Any(c => RelevantMovementImmunity(c.Condition));

        private static bool RelevantMovementImmunity(Kingmaker.UnitLogic.UnitCondition condition) =>
            condition == Kingmaker.UnitLogic.UnitCondition.Paralyzed ||
            condition == Kingmaker.UnitLogic.UnitCondition.Entangled ||
            condition == Kingmaker.UnitLogic.UnitCondition.Slowed ||
            condition == Kingmaker.UnitLogic.UnitCondition.CantMove;

        private static Kingmaker.Blueprints.Classes.Spells.SpellDescriptor ConditionDescriptor(Kingmaker.UnitLogic.UnitCondition condition)
        {
            switch (condition)
            {
                case Kingmaker.UnitLogic.UnitCondition.Paralyzed: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Paralysis;
                case Kingmaker.UnitLogic.UnitCondition.Stunned: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Stun;
                case Kingmaker.UnitLogic.UnitCondition.Confusion: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Confusion;
                case Kingmaker.UnitLogic.UnitCondition.Frightened:
                case Kingmaker.UnitLogic.UnitCondition.Cowering: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Fear | Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Frightened;
                case Kingmaker.UnitLogic.UnitCondition.Shaken: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Shaken;
                case Kingmaker.UnitLogic.UnitCondition.Nauseated: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Nauseated;
                case Kingmaker.UnitLogic.UnitCondition.Sickened: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Sickened;
                case Kingmaker.UnitLogic.UnitCondition.Blindness: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Blindness;
                case Kingmaker.UnitLogic.UnitCondition.Dazed: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Daze;
                case Kingmaker.UnitLogic.UnitCondition.Sleeping: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Sleep;
                case Kingmaker.UnitLogic.UnitCondition.Entangled:
                case Kingmaker.UnitLogic.UnitCondition.CantMove:
                case Kingmaker.UnitLogic.UnitCondition.Slowed: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.MovementImpairing;
                case Kingmaker.UnitLogic.UnitCondition.Petrified: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Petrified;
                case Kingmaker.UnitLogic.UnitCondition.Fatigued: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Fatigue;
                case Kingmaker.UnitLogic.UnitCondition.Exhausted: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Exhausted;
                case Kingmaker.UnitLogic.UnitCondition.Staggered: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Staggered;
                default: return Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
            }
        }

        private static readonly System.Reflection.FieldInfo OutgoingWeapon =
            HarmonyLib.AccessTools.Field(typeof(OutcomingDamageAndHealingModifier), "m_DamageWeaponType");
        private static readonly System.Reflection.FieldInfo OutgoingFaction =
            HarmonyLib.AccessTools.Field(typeof(OutcomingDamageAndHealingModifier), "m_SourceToTargetFactionType");
        private static readonly System.Reflection.FieldInfo OutgoingAoe =
            HarmonyLib.AccessTools.Field(typeof(OutcomingDamageAndHealingModifier), "m_AoeEntry");

        /// <summary>★ v0.3.21: 0 any weapon, 1 melee, 2 ranged (its private WeaponType).</summary>
        private static int OutgoingWeaponType(OutcomingDamageAndHealingModifier c)
        {
            try { return OutgoingWeapon == null ? 0 : Convert.ToInt32(OutgoingWeapon.GetValue(c)); }
            catch { return 0; }
        }

        /// <summary>★ v0.3.21: only against allies, or only for (or never for) area damage: counted at half.</summary>
        private static bool OutgoingLimited(OutcomingDamageAndHealingModifier c)
        {
            try
            {
                int faction = OutgoingFaction == null ? 0 : Convert.ToInt32(OutgoingFaction.GetValue(c));
                int aoe = OutgoingAoe == null ? 0 : Convert.ToInt32(OutgoingAoe.GetValue(c));
                return faction == 2 || aoe != 0;
            }
            catch { return true; }
        }

        /// <summary>★ v0.3.21: the trigger gives the attacker a buff that makes it roll its attack twice and keep the worse.</summary>
        private static bool MisfortuneOnAttacker(AddTargetBeforeAttackRollTrigger trigger)
        {
            var actions = trigger.ActionsOnAttacker?.Actions;
            if (actions == null) return false;
            foreach (var apply in actions.OfType<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff>())
            {
                if (apply.Buff == null) continue;
                foreach (var d20 in apply.Buff.GetComponents<ModifyD20>())
                    if ((d20.Rule & RuleType.AttackRoll) != 0 && !d20.TakeBest && !d20.Replace && d20.RollsAmount >= 1 &&
                        !d20.WithChance && !d20.RerollOnlyIfFailed && !d20.RerollOnlyIfSuccess)
                        return true;
            }
            return false;
        }

        private static void ReadAdditionalDice(BlueprintBuff owner, AdditionalDiceOnAttack dice, BuffPartList list)
        {
            // Extra damage dice on weapon hits (Geniekind forms, elemental weapon buffs, KnightsEmblem). Only some attacks
            // (the first, a charge, sneak attacks, one weapon kind, an extra condition): half.
            if (dice.AttackType == AdditionalDiceOnAttack.WeaponOptions.OnlyNonWeaponAttacks || dice.Value == null) return;
            list.Parts.Add(new BuffPart
            {
                Kind = BuffPartKind.Damage, Owner = owner, Dice = dice.Value,
                MeleeOnly = dice.CheckWeaponRangeType && dice.RangeType == WeaponRangeType.Melee,
                RangedOnly = dice.CheckWeaponRangeType && dice.RangeType == WeaponRangeType.Ranged,
                Conditional = dice.OnlyOnFirstAttack || dice.OnlyOnFirstHit || dice.OnlyOnFullAttack || dice.OnlySneakAttack ||
                              dice.OnCharge || dice.OnAttackOfOpportunity || dice.CriticalHit || dice.CheckWeaponCategory ||
                              dice.CheckWeaponGroup || (dice.InitiatorConditions?.Conditions?.Length ?? 0) > 0 ||
                              (dice.TargetConditions?.Conditions?.Length ?? 0) > 0
            });
        }

        private static bool NextAttackPenaltyOnAttacker(AddTargetBeforeAttackRollTrigger trigger, BlueprintBuff owner, out BuffPart part)
        {
            part = null;
            var actions = trigger.ActionsOnAttacker?.Actions;
            if (actions == null) return false;
            int penalty = 0;
            foreach (var apply in actions.OfType<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff>())
            {
                if (apply.Buff == null) continue;
                foreach (var comp in apply.Buff.ComponentsArray ?? new BlueprintComponent[0])
                {
                    if (comp is AddStatBonus s && s.Stat == StatType.AdditionalAttackBonus && s.Value < 0)
                        penalty += -s.Value;
                    else if (comp is AddContextStatBonus cs && cs.Stat == StatType.AdditionalAttackBonus &&
                             cs.Value != null && cs.Value.ValueType == ContextValueType.Simple && cs.Value.Value * cs.Multiplier < 0)
                        penalty += -(cs.Value.Value * cs.Multiplier);
                    else if (comp is AddGenericStatBonus g && g.Stat == StatType.AdditionalAttackBonus && g.Value < 0)
                        penalty += -g.Value;
                }
            }
            if (penalty <= 0) return false;
            part = new BuffPart
            {
                Kind = BuffPartKind.NextAttackPenalty, Owner = owner, Fixed = penalty,
                OneAttack = RemovesSelf(trigger.ActionOnSelf, owner),
                Conditional = trigger.OnlyMelee || trigger.NotReach || trigger.CheckDescriptor
            };
            return true;
        }

        private static bool RemovesSelf(Kingmaker.ElementsSystem.ActionList list, BlueprintBuff owner)
        {
            var actions = list?.Actions;
            if (actions == null) return false;
            for (int i = 0; i < actions.Length; i++)
            {
                if (actions[i] is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveSelf)
                    return true;
                if (actions[i] is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff rm &&
                    (owner == null || rm.Buff == owner))
                    return true;
            }
            return false;
        }

        private static Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool> WeaponCategoryPredicate(
            WeaponCategory[] include, WeaponCategory[] exclude)
        {
            bool hasInc = include != null && include.Length > 0;
            bool hasExc = exclude != null && exclude.Length > 0;
            if (!hasInc && !hasExc) return null;
            return w =>
            {
                if (w == null) return false;
                if (hasInc)
                {
                    bool matched = false;
                    for (int i = 0; i < include.Length; i++) if (w.Category == include[i]) { matched = true; break; }
                    if (!matched) return false;
                }
                if (hasExc)
                {
                    for (int i = 0; i < exclude.Length; i++) if (w.Category == exclude[i]) return false;
                }
                return true;
            };
        }

        private static readonly System.Reflection.FieldInfo NimbusTypeField =
            HarmonyLib.AccessTools.Field(typeof(AddNimbusDamageDivisor), "m_Type");

        private static bool ReadNimbusIsSacred(AddNimbusDamageDivisor nimbus)
        {
            try
            {
                if (nimbus == null || NimbusTypeField == null) return true;
                return string.Equals(NimbusTypeField.GetValue(nimbus)?.ToString(), "Sacred", StringComparison.Ordinal);
            }
            catch { return true; }
        }

        private static bool TryReadRetaliation(bool onlyHit, bool criticalHit, bool onlyMelee,
            Kingmaker.ElementsSystem.ActionList actionsOnAttacker, BlueprintBuff owner, out BuffPart part)
        {
            part = null;
            if (!onlyHit || criticalHit || actionsOnAttacker?.Actions == null) return false;
            Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility spell = null;
            Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage deal = null;
            AlignmentComponent align = AlignmentComponent.None;
            bool cond = false;
            WalkRetaliation(actionsOnAttacker.Actions, ref spell, ref deal, ref align, ref cond, 0);
            if (spell == null && deal == null) return false;
            part = new BuffPart
            {
                Kind = BuffPartKind.Retaliation, Owner = owner, Fixed = 1,
                RetaliationSpell = spell, RetaliationDamage = deal,
                RetaliationOnlyMelee = onlyMelee, FactAlignment = align, Conditional = cond
            };
            return true;
        }

        private static void WalkRetaliation(Kingmaker.ElementsSystem.GameAction[] actions,
            ref Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility spell,
            ref Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage deal,
            ref AlignmentComponent align, ref bool cond, int depth)
        {
            if (actions == null || depth > 2) return;
            foreach (var action in actions)
            {
                if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage d && d.Value != null && !d.IsAoE)
                {
                    deal = d;
                    return;
                }
                if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionCastSpell cast && cast.Spell != null)
                {
                    var run = cast.Spell.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction>();
                    var runActions = run?.Actions?.Actions;
                    if (runActions != null && runActions.Any(a => a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage rd && rd.Value != null))
                    {
                        spell = cast.Spell;
                        return;
                    }
                }
                // ★ v1.0.3 (mods): behind a save, half as good as without one (Eruptive Pustules).
                if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow save)
                {
                    WalkRetaliation(save.Actions?.Actions, ref spell, ref deal, ref align, ref cond, depth + 1);
                    if (spell != null || deal != null) { cond = true; return; }
                }
                if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved saved)
                {
                    WalkRetaliation(saved.Failed?.Actions, ref spell, ref deal, ref align, ref cond, depth + 1);
                    if (spell != null || deal != null) return;
                }
                if (action is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional branch)
                {
                    var conds = branch.ConditionsChecker?.Conditions;
                    if (conds != null && conds.Length == 1 &&
                        conds[0] is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionAlignment al &&
                        !al.CheckCaster && !al.Not && al.Alignment != AlignmentComponent.None)
                    {
                        align = al.Alignment;
                        WalkRetaliation(branch.IfTrue?.Actions, ref spell, ref deal, ref align, ref cond, depth + 1);
                    }
                    else
                    {
                        cond = true;
                        WalkRetaliation(branch.IfTrue?.Actions, ref spell, ref deal, ref align, ref cond, depth + 1);
                        if (spell == null && deal == null)
                            WalkRetaliation(branch.IfFalse?.Actions, ref spell, ref deal, ref align, ref cond, depth + 1);
                    }
                    if (spell != null || deal != null) return;
                }
            }
        }

        private static readonly System.Reflection.FieldInfo PolymorphBonusesField =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.Buffs.PolymorphBonuses), "masterShifterBonus");

        private static int ReadMasterShapeshifterBonus(Kingmaker.UnitLogic.Buffs.PolymorphBonuses comp)
        {
            try
            {
                if (comp == null) return 0;
                return PolymorphBonusesField != null ? Convert.ToInt32(PolymorphBonusesField.GetValue(comp)) : 4;
            }
            catch { return 4; }
        }

        private static bool TryReadMissStackAttack(BlueprintBuff owner, AddInitiatorAttackWithWeaponTrigger miss, BuffPartList list)
        {
            try
            {
                var actions = miss.Action?.Actions;
                if (actions == null) return false;
                bool added = false;
                foreach (var action in actions)
                {
                    if (!(action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply) || apply.Buff?.ComponentsArray == null)
                        continue;
                    foreach (var comp in apply.Buff.ComponentsArray)
                    {
                        if (comp is AddContextStatBonus cs && cs.Stat == StatType.AdditionalAttackBonus)
                        {
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.MissStackAttack, Owner = owner, Fixed = 1 });
                            added = true;
                            break;
                        }
                        if (comp is AddStatBonus sb && sb.Stat == StatType.AdditionalAttackBonus && sb.Value > 0)
                        {
                            list.Parts.Add(new BuffPart { Kind = BuffPartKind.MissStackAttack, Owner = owner, Fixed = sb.Value });
                            added = true;
                            break;
                        }
                    }
                }
                return added;
            }
            catch { return false; }
        }

        private static bool TryReadBreathOfLife(DeathActions death, BlueprintBuff owner, out BuffPart part)
        {
            part = null;
            try
            {
                var actions = death?.Actions?.Actions;
                if (actions == null) return false;
                foreach (var action in actions)
                {
                    if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionBreathOfLife bol)
                    {
                        part = new BuffPart { Kind = BuffPartKind.DeathSaveNet, Owner = owner, Dice = bol.Value, Fixed = 50 };
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryReadOnSpawnBuff(BlueprintBuff owner, OnSpawnBuff spawn, out BuffPart part)
        {
            part = null;
            try
            {
                if (spawn == null || OnSpawnBuffField == null) return false;
                var infused = (OnSpawnBuffField.GetValue(spawn) as BlueprintBuffReference)?.Get();
                if (infused == null) return false;
                part = new BuffPart { Kind = BuffPartKind.SummonInfusion, Owner = owner, Fixed = 1, InfusedBuff = infused };
                return true;
            }
            catch { return false; }
        }

        private static bool TryReadConsumableMetamagic(BlueprintBuff owner, AutoMetamagic auto, out BuffPart part)
        {
            part = null;
            try
            {
                if (auto == null || AutoMetamagicAllowedField == null) return false;
                string allowed = AutoMetamagicAllowedField.GetValue(auto)?.ToString();
                if (allowed != "FromPotion" && allowed != "FromScroll") return false;
                bool empower = (auto.Metamagic & Kingmaker.UnitLogic.Abilities.Metamagic.Empower) != 0;
                bool maximize = (auto.Metamagic & Kingmaker.UnitLogic.Abilities.Metamagic.Maximize) != 0;
                if (!empower && !maximize) return false;
                part = new BuffPart
                {
                    Kind = BuffPartKind.ConsumableMetamagic, Owner = owner, Fixed = 1,
                    MetamagicEmpower = empower, MetamagicMaximize = maximize
                };
                return true;
            }
            catch { return false; }
        }

        private static bool TryReadBombIntDamage(BlueprintBuff owner, AddAbilityUseTrigger use, out BuffPart part)
        {
            part = null;
            try
            {
                var actions = use?.Action?.Actions;
                if (actions == null) return false;
                foreach (var action in actions)
                {
                    if (!(action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply) || apply.Buff?.ComponentsArray == null)
                        continue;
                    foreach (var comp in apply.Buff.ComponentsArray)
                    {
                        if (comp is Kingmaker.Designers.Mechanics.Buffs.DamageBonusConditional dmg &&
                            dmg.Bonus != null && !dmg.OnlyWeaponDamage)
                        {
                            part = new BuffPart { Kind = BuffPartKind.BombIntDamage, Owner = owner, Value = dmg.Bonus, Fixed = 1 };
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryReadGrantedTrapAbility(BlueprintBuff owner, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility grantedAb, out BuffPart part)
        {
            part = null;
            try
            {
                if (grantedAb == null) return false;
                var aoe = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityAoERadius>(grantedAb);
                if (aoe == null || aoe.Targets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy) return false;
                var run = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction>(grantedAb);
                var actions = run?.Actions?.Actions;
                if (actions == null) return false;
                foreach (var action in actions)
                {
                    if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSpawnAreaEffect spawn && spawn.AreaEffect != null)
                    {
                        foreach (var areaRun in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction>(spawn.AreaEffect))
                        {
                            if (ActionsContainDamage(areaRun.UnitEnter?.Actions, 0) || ActionsContainDamage(areaRun.Round?.Actions, 0))
                            {
                                part = new BuffPart { Kind = BuffPartKind.GrantedTrapAbility, Owner = owner, Fixed = 1, RetaliationSpell = grantedAb };
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool ActionsContainDamage(Kingmaker.ElementsSystem.GameAction[] actions, int depth)
        {
            if (actions == null || depth > 4) return false;
            foreach (var a in actions)
            {
                if (a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage d && d.Value != null) return true;
                if (a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow st && ActionsContainDamage(st.Actions?.Actions, depth + 1)) return true;
                if (a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved sv &&
                    (ActionsContainDamage(sv.Failed?.Actions, depth + 1) || ActionsContainDamage(sv.Succeed?.Actions, depth + 1))) return true;
                if (a is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional c &&
                    (ActionsContainDamage(c.IfTrue?.Actions, depth + 1) || ActionsContainDamage(c.IfFalse?.Actions, depth + 1))) return true;
            }
            return false;
        }

        private static bool IsRangedType(WeaponRangeType type) => type == WeaponRangeType.Ranged || type == WeaponRangeType.RangedNormal;

        private static bool IsMeleeType(WeaponRangeType type) => type == WeaponRangeType.Melee || type == WeaponRangeType.MeleeNormal;

        /// <summary>Components with no combat effect of their own (descriptors, ranks, bookkeeping, self-removal, visuals).</summary>
        private static int ScaledBonus(Kingmaker.Designers.Mechanics.Buffs.AddStatBonusScaled bonus, Kingmaker.EntitySystem.Entities.UnitEntityData unit)
        {
            var how = bonus.Scaling;
            int level = unit?.Descriptor?.Progression == null ? 1
                : how.TypeOfScaling == BuffScaling.ScalingType.ByClassLevel ? unit.Descriptor.Progression.GetClassLevel(how.ChosenClass)
                : how.TypeOfScaling == BuffScaling.ScalingType.ByBasicAttackBonus ? unit.Stats.BaseAttackBonus.ModifiedValue
                : unit.Descriptor.Progression.CharacterLevel;
            return Math.Max(bonus.Value * (how.StartingMod + level / how.Modifier), how.Minimum);
        }

        private static bool IsBookkeeping(BlueprintComponent c)
        {
            string name = c.GetType().Name;
            // ★ v0.3.21 (gaps): a granted feat's prerequisites, tags and recommendations (teamwork feats a Tactician shares)
            // are metadata, not effects.
            if (name.StartsWith("Prerequisite") || name.StartsWith("Recommendation")) return true;
            switch (name)
            {
                case "FeatureTagsComponent":
                // ★ v0.3.21 (review): the DC of the buff's own effects by class level (Master Slayer) - read through the
                // save, not an effect of its own.
                case "ContextCalculateAbilityParamsBasedOnClass":
                // ★ v0.3.21 (gaps): known teamwork effects with nothing the appraisal models - CMD and CMB (Coordinated
                // Defense / Maneuvers), concentration (Shielded Caster), an extra attack of opportunity (Seize the Moment).
                case "CoordinatedDefense":
                case "CoordinatedManeuvers":
                case "ShieldedCaster":
                case "SiezeTheMoment":
                case "SpellDescriptorComponent":
                case "ContextRankConfig":
                case "ContextCalculateSharedValue":
                case "RemoveBuffOnAttack":
                case "RemoveWhenCombatEnded":
                case "NotDispelable":
                case "SetBuffOnsetDelay":
                case "SummonedUnitBuff":
                case "RemoveBuffIfCasterIsMissing":
                case "UniqueBuff":
                case "SpellComponent":
                case "AddSpellSchool":
                case "FormationACBonus":
                case "BuffAllSkillsBonus":
                case "ChangeImpatience":
                case "ReplaceAsksList":
                case "RecalculateOnStatChange":
                case "IsPositiveEffect":
                case "ReplaceAbilityParamsWithContext":
                case "ContextSetAbilityParams":
                case "AbilityScoreCheckBonus":
                case "SavesFixerRecalculate":
                // ★ v0.3.21: visual only (the model's bones, where a spell visibly leaves from)
                case "ReplaceSourceBone":
                case "ReplaceCastSource":
                // ★ v1.0.4: and what the bearer looks like (wings, a half-dragon's scales)
                case "AddEquipmentEntity":
                // ★ v0.3.21 (gaps): the aura a buff carries is read by its area (AbilityProfile.Auras, toggles' grants)
                case "AddAreaEffect":
                    return true;
                default:
                    return false;
            }
        }
    }
}
