// ★ v0.3.0: What an ability actually does, read from its blueprint (cached per blueprint).
//
// The previous classifier walked only a hard-coded set of action containers and returned "no buff" for anything it
// did not recognise, which made unrecognised buffs look "never applied" (=> re-cast every turn) and let utility
// abilities such as Appraise Foe score as attacks. This walker recurses through ANY field of type ActionList /
// GameAction[] / GameAction and into referenced abilities (sticky-touch deliveries, ContextActionCastSpell, ...), and
// keeps "no detectable effect" as an explicit result instead of a silent default.
//
// ★ v0.3.1: effects behind a Conditional (Cure/Inflict Wounds: "undead → heal / else damage", Lay On Hands) carry the
// branch they sit in, and AppliesTo() evaluates that branch against a concrete target. v0.3.0 counted both branches
// for everyone, so Inflict Light Wounds was valued as a heal on living Camellia and as damage on an undead Skeletal
// Champion (where it heals). Also records what an ability removes (cleanses) and buffs that only last for the next
// attack (RemoveBuffOnAttack / ≤ 1 round, e.g. Perfect Strike).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Conditions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <remarks>★ v0.3.18 (test10): Minor - a small penalty, not control (Shaken, Sickened, Dazzled, Fatigued: -1 / -2 to
    /// attacks, saves or stats).</remarks>
    public enum ControlStrength { None = 0, Minor = 1, Soft = 2, Hard = 3 }

    /// <summary>Result of evaluating an effect's Conditional branch for one target.</summary>
    public enum EffectApplies { Unconditional, Yes, No, Unknown }

    /// <summary>Whom a nested action runs on: the ability's target, its caster, or someone else (party, pet, random units).</summary>
    public enum EffectSubject { Target, Caster, Other, Summoned }

    /// <summary>One enclosing Conditional: the effect runs when the checker evaluates to <see cref="Branch"/>.</summary>
    public sealed class EffectGuard
    {
        public ConditionsChecker Checker;
        public bool Branch;
        /// <summary>The game evaluates this checker against the caster (Conditional inside ContextActionOnContextCaster).</summary>
        public bool OnCaster;
        internal int ReadOrdinal; // Fusion metadata only: where the native checker is reached in the ordered payload
        internal int SourceOrdinal; // Fusion metadata only: which source spell's payload reads it (1 or 2)
    }

    public sealed partial class AbilityProfile
    {
        public BlueprintAbility Blueprint { get; }

        /// <remarks>★ v0.3.18 (AA-1): besides ContextActionDealDamage, a kill (ContextActionKill: the target's HP) and any
        /// other action the game can preview (IDealDamageProvider: ContextActionDealWeaponDamage, Tabletop Tweaks'
        /// ContextActionDealDamageTTT, Mystical Mayhem's corrupting ray) - the same preview as the game's attack tooltip.</remarks>
        public readonly List<GameAction> Damage = new List<GameAction>();
        /// <summary>Heals of the ability's target(s). ★ v0.3.18: also actions the game previews (IHealDamageProvider).</summary>
        public readonly List<GameAction> Heals = new List<GameAction>();
        /// <summary>★ v0.3.1: heals run on the caster (ContextActionOnContextCaster, life drain) or on other units
        /// (party members, pet, random units around) - not on the ability's target.</summary>
        public readonly List<ContextActionHealTarget> CasterHeals = new List<ContextActionHealTarget>();
        /// <summary>Buffs applied to the ability's target(s).</summary>
        public readonly List<BlueprintBuff> TargetBuffs = new List<BlueprintBuff>();
        /// <summary>Buffs applied to the caster (ToCaster / ContextActionOnContextCaster).</summary>
        public readonly List<BlueprintBuff> CasterBuffs = new List<BlueprintBuff>();

        public bool Summons { get; private set; }
        /// <summary>★ v0.3.18 (test11): the creatures it summons (ContextActionSpawnMonster.Blueprint).</summary>
        public readonly List<Kingmaker.Blueprints.BlueprintUnit> SummonedUnits = new List<Kingmaker.Blueprints.BlueprintUnit>();
        /// <summary>★ v0.3.70 F3: the spawn actions themselves (each creature's count and duration).</summary>
        internal readonly List<ContextActionSpawnMonster> SpawnActions = new List<ContextActionSpawnMonster>();
        /// <summary>★ v0.5.50 review: summon-cap actions of a known shape (TacticalEngine.SummonCapLoss), blueprint data.</summary>
        internal readonly List<GameAction> SummonCaps = new List<GameAction>(0);
        public bool Dispels { get; private set; }
        /// <summary>★ v0.8.0: ends the caster's own area effect at the aimed point (ContextActionDismissAreaEffect, e.g. DismissAreaEffect / DismissInfusionAbility).</summary>
        public bool IsAreaDismiss { get; private set; }
        /// <summary>★ v0.8.0 Slice 3.2: root blueprint carries custom TargetRestrictions that evaluate per ability.</summary>
        public bool HasTargetRestrictions { get; private set; }
        /// <summary>★ v0.3.24: the dispel actions themselves, for the game's own eligibility rule (TacticalEngine.DispelCanTake).</summary>
        public readonly List<ContextActionDispelMagic> DispelActions = new List<ContextActionDispelMagic>();
        /// <summary>★ v0.5.0 roadmap (Batch 7D): native stat-damage and negative-level restoration actions (Restoration, Lesser/Greater Restoration).</summary>
        public readonly List<ContextActionHealStatDamage> StatDamageHeals = new List<ContextActionHealStatDamage>();
        public readonly List<ContextActionHealEnergyDrain> EnergyDrainHeals = new List<ContextActionHealEnergyDrain>();
        /// <summary>★ Fusion coverage C7: each dispel's place in a fused cast's native action order (Spell 1, then Spell 2).</summary>
        internal readonly Dictionary<ContextActionDispelMagic, int> FusionDispelOrdinals = new Dictionary<ContextActionDispelMagic, int>();
        public bool RemovesBuffs { get; private set; }
        public bool Enchants { get; private set; }

        /// <summary>
        /// ★ v0.3.21: a weapon enchantment it puts on the target's (or caster's) weapon in hand - EnhanceWeapon (Magic
        /// Weapon, Greater Magic Weapon, Keen Edge, Magic Fang's action form) or ContextActionEnchantWornItem on a hand slot
        /// (oils, Holy Sword, domain powers, Black Blade) - valued by its enchantment's components (BuffPartsReader.ReadEnchantment).
        /// </summary>
        public sealed class WeaponEnchantEffect
        {
            public Kingmaker.Blueprints.Items.Ecnchantments.BlueprintItemEnchantment[] Enchantments;
            /// <summary>Greater: the enchantment at EnchantLevel (1-based, capped at the list) - EnhanceWeapon.RunAction.</summary>
            public bool Greater;
            public ContextValue EnchantLevel;
            /// <summary>Which of the recipient's weapons: natural and unarmed (Magic Fang), or the one in its main hand.</summary>
            public bool Natural;
            /// <summary>The off-hand version: the main hand's weapon only when it is two-handed (the off hand's attacks are
            /// not valued on their own).</summary>
            public bool OffHand;
            public bool OnCaster;
            public ContextDurationValue Duration;
            public bool Permanent;
        }

        public readonly List<WeaponEnchantEffect> WeaponEnchants = new List<WeaponEnchantEffect>();
        /// <summary>★ v1.0.4: the pools of chosen properties it puts on a weapon or armour (TacticalEngine.WeaponBond.cs).</summary>
        internal readonly List<BondPool> BondPools = new List<BondPool>();

        /// <summary>★ v0.3.8: the item enchantments it applies (ContextActionEnchantWornItem) and on whom.</summary>
        private readonly List<KeyValuePair<ContextActionEnchantWornItem, bool>> m_Enchantments =
            new List<KeyValuePair<ContextActionEnchantWornItem, bool>>();

        /// <summary>
        /// ★ v0.3.8: every item enchantment this ability applies is already on the item (the game's own action skips or
        /// merely refreshes it), or there is no item to enchant (ContextActionEnchantWornItem does nothing then). Null when the enchantments are unknown (another mod's action, a buff component).
        /// Camellia recast Spirit Weapon Enchantment at the start of every fight while it was still active.
        /// </summary>
        public bool? EnchantmentsPresent(UnitEntityData caster, UnitEntityData target)
        {
            if (m_Enchantments.Count == 0) return null;
            try
            {
                foreach (var entry in m_Enchantments)
                {
                    var owner = entry.Value ? caster : target;
                    var bp = entry.Key.Enchantment;
                    if (owner?.Body == null || bp == null) return null;
                    var slot = Kingmaker.UI.GenericSlot.EquipSlotBase.ExtractSlot(entry.Key.Slot, owner.Body);
                    if (slot == null || !slot.HasItem) continue;          // nothing to enchant: the cast would do nothing
                    if (!slot.Item.HasEnchantment(bp)) return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] {Blueprint.name} enchantment check: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// ★ v0.3.8: the enchantment is already in place: its item enchantments are on the item, or (unknown
        /// enchantments) every buff that carries it is already on its recipient.
        /// </summary>
        public bool EnchantmentActive(UnitEntityData caster, UnitEntityData target)
        {
            var present = EnchantmentsPresent(caster, target);
            if (present.HasValue) return present.Value;
            if (TargetBuffs.Count == 0 && CasterBuffs.Count == 0) return false;
            return TargetBuffs.All(b => target != null && target.Buffs.HasFact(b)) &&
                   CasterBuffs.All(b => caster != null && caster.Buffs.HasFact(b));
        }

        /// <summary>★ v0.3.3: lowers the caster's kineticist burn (ContextActionHealBurn, e.g. Dark Elementalist Soul Power).</summary>
        public bool HealsBurn { get; private set; }

        /// <summary>
        /// ★ v0.3.3: applies and removes the same buff depending on whether it is already there - an on/off switch
        /// (Isekai's "Shift Form: Overlord / Mortal Guise"). Never cast outside combat by the permanent-buff routine.
        /// </summary>
        public bool IsToggle => RemovedBuffs.Any(b => TargetBuffs.Contains(b) || CasterBuffs.Contains(b));

        /// <summary>★ v0.3.5: buffs applied permanently or for hours/days (worth keeping up outside combat).</summary>
        private readonly HashSet<BlueprintBuff> m_PersistentBuffs = new HashSet<BlueprintBuff>();
        public bool IsPersistent(BlueprintBuff buff) => buff != null && m_PersistentBuffs.Contains(buff);

        /// <summary>Buffs applied for a day or more ("treated today" markers such as Treat Affliction's).</summary>
        private readonly HashSet<BlueprintBuff> m_DayLongBuffs = new HashSet<BlueprintBuff>();
        public bool IsDayLong(BlueprintBuff buff) => buff != null && m_DayLongBuffs.Contains(buff);

        /// <summary>Descriptors of buffs the ability removes from its target (ContextActionRemoveBuffsByDescriptor).</summary>
        public SpellDescriptor RemovedDescriptors { get; private set; }
        /// <summary>Specific buffs the ability removes from its target (ContextActionRemoveBuff without ToCaster).</summary>
        public readonly List<BlueprintBuff> RemovedBuffs = new List<BlueprintBuff>();
        /// <summary>★ v0.3.24: buffs the ability removes from its caster (ContextActionRemoveBuff with ToCaster, or under
        /// ContextActionOnContextCaster); a self-targeted ability's removals are in <see cref="RemovedBuffs"/>.</summary>
        public readonly List<BlueprintBuff> CasterRemovedBuffs = new List<BlueprintBuff>();

        /// <summary>Removes buffs/conditions from its target and neither damages nor heals: its worth is what it removes.</summary>
        public bool RemovesFromTarget => RemovesAnything && Damage.Count == 0 && Heals.Count == 0;

        /// <summary>Removes buffs/conditions from its target (possibly alongside a heal, e.g. Lay On Hands mercies).</summary>
        public bool RemovesAnything => RemovedDescriptors != SpellDescriptor.None || RemovedBuffs.Count > 0;

        /// <summary>
        /// Removes whole classes of conditions by descriptor (fear, poison, disease...). The buffs such an ability applies
        /// (protection, cooldown markers) only matter together with the cleanse. Removing one specific buff, by contrast,
        /// is often a side effect of a real buff (e.g. a haste effect removing slow) and does not make it a cleanse.
        /// </summary>
        public bool IsCleanse => RemovedDescriptors != SpellDescriptor.None && Damage.Count == 0 && Heals.Count == 0;

        /// <summary>Every buff it applies lasts at most one round: it only helps what happens this turn (and this round).</summary>
        public bool BuffsLastOneRound { get; private set; }
        /// <summary>Every buff it applies is spent by its owner's next attack roll (RemoveBuffOnAttack, e.g. Perfect Strike).</summary>
        public bool BuffsSpentByAttack { get; private set; }
        /// <summary>
        /// ★ v0.3.19 (test9): every buff it applies removes itself on its owner's next d20 roll of any kind - an attack
        /// roll, save or skill check (AddInitiator...RollTrigger / SavingThrowTrigger running ContextActionRemoveSelf):
        /// Guidance. One roll's worth; valued as a one-minute buff, Camellia recast it on Orvath in rounds 2, 3 and 4.
        /// </summary>
        public bool BuffsSpentByRoll { get; private set; }
        /// <summary>
        /// ★ v0.3.19 (test9): every buff it applies removes itself when its owner next casts (AddAbilityUseTrigger running
        /// ContextActionRemoveSelf): Arcane Reservoir's +1 caster level or DC for the next spell.
        /// </summary>
        public bool BuffsSpentByCast { get; private set; }
        /// <summary>
        /// ★ v0.3.23 (bombs task): every buff it applies removes itself on its owner's next weapon attack
        /// (<see cref="IsSpentByWeaponHit"/>): Grenadier Alchemical Weapon's flask buffs, Stunning Fist's and Elemental
        /// Fist's owner buffs. Such a rider does something only for a weapon attack (TacticalEngine.CoupleWeaponRiders).
        /// </summary>
        public bool BuffsSpentByWeaponHit { get; private set; }
        /// <summary>★ v0.3.23 (bombs task): a bomb thrown from a daily resource (AbilityIsBomb + a spending
        /// AbilityResourceLogic): its damage and control share the spells' easy-fight restraint (ValueModel.LimitedUseDiscount).</summary>
        public bool ThrowsDailyBomb { get; private set; }
        /// <summary>★ v0.5.50 review: the ability spends a daily ability resource (AbilityResourceLogic that spends, with a
        /// resource; the game restores them on rest) - a spell-like ability with uses per day such as Grasp Heart, a domain
        /// power, Smite, mythic power. Burn is the kineticist's own price (TacticalEngine.BurnCost).</summary>
        public bool SpendsDailyResource { get; private set; }
        /// <summary>One round or one attack's (or roll's) worth of effect.</summary>
        public bool IsOneShot => BuffsLastOneRound || BuffsSpentByAttack || BuffsSpentByRoll;

        public SavingThrowType Save { get; private set; } = SavingThrowType.Unknown;
        /// <summary>★ v0.3.18 (AA-4): Demoralize / Dazzling Display - an Intimidate check, not a save, puts its buff on the
        /// target (CombatMath.IntimidateOdds); the buff's duration comes from the check's result.</summary>
        public Demoralize Intimidation { get; private set; }

        /// <summary>★ v0.3.18 (AA-4): the chain delivery: after its first target, the units nearest that target within its
        /// radius, up to its target count (AbilityDeliverChain.SelectNextTargetByMinDistance), of <see cref="ChainTargets"/>.</summary>
        public AbilityDeliverChain Chain { get; private set; }
        public Kingmaker.UnitLogic.Abilities.Components.TargetType ChainTargets { get; private set; }

        /// <summary>★ v0.3.18 (AA-4): a combat maneuver the ability makes against its target.</summary>
        public sealed class ManeuverEffect
        {
            public Kingmaker.RuleSystem.Rules.CombatManeuver Type;
            /// <summary>The action (its branch conditions); ContextActionCombatManeuver also carries the stat replacement.</summary>
            public GameAction Action;
            /// <summary>★ v0.3.23 (bombs task): ContextActionKnockdownTarget - prone without a maneuver roll (Force Bomb on
            /// a failed Reflex save, Battering Blast, Clashing Rocks): its chance is the effect's own, not CMB against CMD.</summary>
            public bool Knockdown;
        }

        /// <summary>★ v0.3.18 (AA-4): the combat maneuvers it makes (ContextActionCombatManeuver, its custom version,
        /// ContextActionDisarm): trip, disarm, sunder, dirty tricks, bull rush (Hydraulic Push)...</summary>
        public readonly List<ManeuverEffect> Maneuvers = new List<ManeuverEffect>();
        public bool HalfOnSave { get; private set; }
        public bool NeedsAttackRoll { get; private set; }
        /// <summary>
        /// ★ v0.3.18: delivered by a projectile with an attack roll (rays, kinetic blasts): a ranged touch attack roll, which
        /// provokes attacks of opportunity from enemies engaging the caster even when the spell was cast defensively.
        /// </summary>
        public bool RangedAttackRoll { get; private set; }
        public bool IsCharge { get; private set; }
        /// <summary>★ v0.3.18 (AA-4): the game's custom weapon attacks - Vital Strike (one attack with extra weapon dice)
        /// and Cleave (attacks along the enemies in reach until one misses).</summary>
        public AbilityCustomVitalStrike VitalStrike { get; private set; }
        public AbilityCustomCleave Cleave { get; private set; }
        /// <summary>★ v1.0.3 review6: Tabletop Tweaks' Cleave goes on only to an enemy within this many metres of the last one
        /// (their bodies on top), unless the wielder has the mythic feat; 0: the game's own rule, any enemy in reach.</summary>
        internal float CleaveStep { get; private set; }
        internal Kingmaker.Blueprints.Facts.BlueprintUnitFact CleaveAnywhere { get; private set; }

        private void ReadCleaveChain()
        {
            foreach (var c in Blueprint.ComponentsArray)
                if (c != null && StockComponents.Of(c) == Cleave && c != Cleave)
                {
                    CleaveStep = StockComponents.Field<Kingmaker.Utility.Feet>(c, "CleaveRadius").Meters;
                    CleaveAnywhere = StockComponents.Field<BlueprintFeatureReference>(c, "m_MythicFeature")?.Get();
                }
        }
        /// <summary>★ v0.3.21: Devastating Blow (AbilityCustomMeleeAttack, its only type): one attack with the melee hand at
        /// -5 that always threatens a critical hit.</summary>
        public bool DevastatingBlow { get; private set; }
        /// <summary>★ v0.3.21: a melee attack the ability makes on its target (ContextActionMeleeAttack: Piledriver, Death
        /// Attack, Blade from Shadows, Disarming Strike), with its branch conditions.</summary>
        public ContextActionMeleeAttack MeleeAttack { get; private set; }
        /// <summary>★ v0.3.21: the melee attack is all it does (valued as the weapon attack it is); with other effects it is
        /// one more part of the ability's value.</summary>
        public bool OnlyMeleeAttack => MeleeAttack != null && Damage.Count == 0 && Heals.Count == 0 && TargetBuffs.Count == 0 &&
                                       Maneuvers.Count == 0 && !Summons && !Dispels && !RemovesBuffs;
        public bool IsWeaponAttack => VitalStrike != null || Cleave != null || DevastatingBlow || OnlyMeleeAttack || RangedShot != null || RangedVolley || TouchShot ||
                                      GriffonAttack != null || IsModAttack;

        public float AoERadius { get; private set; }

        /// <summary>★ v0.6.0 review6 (items2 playtest): metres a round one of its spawned areas drifts (AbilityAreaEffectMovement:
        /// Cloudkill), 0 when none moves. The game moves it along its main target's orientation, in real time only.</summary>
        public float AreaMetersPerRound { get; private set; }
        public Kingmaker.UnitLogic.Abilities.Components.TargetType AoETargets { get; private set; } =
            Kingmaker.UnitLogic.Abilities.Components.TargetType.Any;
        /// <summary>Native cone delivery; its recipients are queried from the game rather than a circle.</summary>
        public AbilityDeliverProjectile Cone { get; private set; }
        /// <summary>Actual root's simple projectile delivery; child effect abilities do not repeat their parent.</summary>
        public AbilityDeliverProjectile SimpleProjectiles { get; private set; }
        public bool IsProjectileCone => Cone != null;
        /// <summary>★ Fusion coverage C4: native line delivery this reader takes (ProjectileLine.Supported); its recipients are
        /// queried from the game along the line. A line it does not take stays a single-target cast, as before.</summary>
        public AbilityDeliverProjectile Line { get; private set; }
        /// <summary>★ C4: why the actual cast's line delivery is not read (null when it is, or when it is no line).</summary>
        public string UnreadLine { get; private set; }
        public bool IsProjectileLine => Line != null;
        /// <summary>★ C4: recipients come from a native projectile query (cone or line), not from a circle.</summary>
        public bool IsProjectileArea => IsProjectileCone || IsProjectileLine;
        public bool IsAoE => AoERadius > 0.01f || IsProjectileArea;
        /// <summary>
        /// ★ v0.3.18: the game picks the units in the area one by one (around-selector or cone), each with its own spell
        /// resistance check. Without it (spawned areas: Grease, Entangle, Web) the effect is applied once, to the aimed
        /// target: a creature aimed at that resists or is immune stops the whole area.
        /// </summary>
        public bool SelectsTargets { get; private set; }

        /// <summary>
        /// ★ burst aim: the selector is an around-selector (AbilityTargetsAround) on the cast's own delivery blueprint (the
        /// deliver spell for a fusion), which picks its victims when the burst lands, around its anchor at that moment.
        /// </summary>
        public bool SelectsAround { get; private set; }

        /// <summary>★ Item reading S1c: the ability carries an AbilityEffectMiss component run when its attack roll misses.</summary>
        public bool HasMissEffect { get; private set; }

        /// <summary>★ burst aim: the native AbilityDeliverDelay of that blueprint, in seconds (Explosive Runes: 2.0); 0 if none.</summary>
        public float DeliverDelaySeconds { get; private set; }

        /// <summary>★ burst aim: the first projectile of a simple projectile delivery (speed in m/s; 0 if none) and its minimum flight.</summary>
        public float ProjectileSpeed { get; private set; }
        public float ProjectileMinTime { get; private set; }

        /// <summary>★ burst aim: the burst lands later than the cast goes off (a delay or a projectile's flight).</summary>
        public bool HasDeliveryLag => DeliverDelaySeconds > 0f || ProjectileSpeed > 0f;

        public CCType Control { get; private set; }

        /// <summary>★ v0.3.21 (gaps): a buff the ability applies that carries an aura (AddAreaEffect) around its bearer.</summary>
        public sealed class AuraEffect
        {
            public BlueprintBuff Carrier;
            public BlueprintAbilityAreaEffect Area;
            /// <summary>The bearer is the caster (a personal ability, or applied to the caster); otherwise the target.</summary>
            public bool OnCaster;
        }

        /// <summary>★ v0.3.21 (gaps): the auras its buffs carry.</summary>
        public readonly List<AuraEffect> Auras = new List<AuraEffect>();

        /// <summary>★ v0.3.21: the pit its area digs (AreaEffectPit), if any.</summary>
        public Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AreaEffectPit Pit { get; private set; }

        /// <summary>★ v0.3.21: <paramref name="unit"/> can fall into this ability's pit (not already in one, not larger than
        /// the pit takes, not immune by the pit's own lists - UnitInPitController.HandleEvade).
        /// ★ v1.0.3 review5: nor standing at another pit already (AreaEntry.AtLivePit).</summary>
        public bool PitHolds(UnitEntityData unit)
        {
            if (Pit == null || unit == null) return false;
            try
            {
                return !AreaEntry.AtLivePit(unit) && AreaEntry.PitTakes(Pit, unit);
            }
            catch
            {
                return false;
            }
        }
        public ControlStrength ControlStrength { get; private set; }

        /// <summary>
        /// ★ v0.3.21: flagged harmful to enemies and able to reach one. The witch and shaman hexes aimed at allies (Ward,
        /// Fortune, Protective Luck, Fury, Battle Ward, Draconic Resilience) carry EffectOnEnemy and EffectOnAlly "Harmful"
        /// in the game's blueprints: read as harmful, they were only offered against enemies, which they cannot target,
        /// and were never cast.
        /// </summary>
        internal bool FriendlyTouchDelivery { get; private set; }

        /// <summary>★ Item reading S1a: all recipients come from an AbilityTargetsAround with Targets == Enemy (no chain, no spawned area).</summary>
        internal bool OnlyAroundEnemies => SelectsAround && Chain == null && m_VisitedAreas.Count == 0 &&
            AoETargets == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy;

        /// <summary>★ Item reading S1a: all recipients come from an AbilityTargetsAround with Targets == Ally (no chain, no spawned area).</summary>
        internal bool OnlyAroundAllies => SelectsAround && Chain == null && m_VisitedAreas.Count == 0 &&
            AoETargets == Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally;

        public bool HarmfulToEnemies => !FriendlyTouchDelivery && Blueprint.EffectOnEnemy == AbilityEffectOnUnit.Harmful && !AimsAtFriendsOnly(Blueprint) && !OnlyOnCaster &&
                                        !OnlyAroundAllies &&
                                        !(IsAoE && AoETargets == Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally && !DealsDamage);
        // ★ v0.3.21 (verification audit): ...nor an area that reaches only allies (Holy Aura, Unholy Aura, Shield of Law,
        // Cloak of Chaos are flagged harmful to enemies: their buffs were never valued, only the caster's own).

        /// <summary>
        /// ★ v0.3.21 (verification audit): a personal ability that reaches nobody but its caster - no area, no damage, no
        /// maneuver or weapon attack, no spawned area. The same mislabel as the ally hexes: Wizard Abjuration's Energy
        /// Resistance, Transmutation's Physical Enhancement, Protective Ward, the Arcanist's Energy Shield, Frightful Aspect,
        /// Firebelly, the Battle Spirit are flagged harmful to enemies; read as attacks on a personal ability, they were never
        /// offered (TacticalEngine.EvaluateAbility puts a harmful personal ability only on the caster when it is an area).
        /// </summary>
        public bool OnlyOnCaster => Blueprint.Range == AbilityRange.Personal && !IsAoE && !DealsDamage && Maneuvers.Count == 0 &&
                                    !IsWeaponAttack && !m_VisitedAreas.Any();

        /// <summary>★ v0.3.21: the ability can only be aimed at a friend or the caster and reaches nobody else (no point, no
        /// area around the target, not personal): its intent flags say nothing about enemies.</summary>
        public static bool AimsAtFriendsOnly(BlueprintAbility bp)
        {
            if (bp == null || bp.CanTargetEnemies || bp.CanTargetPoint || bp.Range == AbilityRange.Personal) return false;
            if (!bp.CanTargetFriends && !bp.CanTargetSelf) return false;
            bp = ForgedEffects.EffectOf(bp);
            return bp.GetComponent<AbilityTargetsAround>() == null && bp.GetComponent<AbilityDeliverChain>() == null;
        }
        /// <summary>★ v0.3.21 (verification audit): flagged helpful to allies and able to reach one. The Assassin's Death Attack
        /// is flagged helpful to allies and can only target an enemy: read as helpful only, it was never offered.</summary>
        public bool HelpfulToAllies => FriendlyTouchDelivery ||
            (IsResurrection && !ResurrectionKillsAfter) ||
            !OnlyAroundEnemies && Blueprint.EffectOnAlly == AbilityEffectOnUnit.Helpful && !AimsAtEnemiesOnly(Blueprint) && !m_OnlyControls;

        /// <summary>★ v1.0.3 review5 (audit): flagged helpful to allies although it takes no ally and all it gives is a control
        /// (the Enchantment school's dazing touch: aimed at an enemy, or at its caster while the charge is held).</summary>
        private bool m_OnlyControls;

        /// <summary>★ v0.3.21: the ability can only be aimed at an enemy and reaches nobody else.</summary>
        public static bool AimsAtEnemiesOnly(BlueprintAbility bp)
        {
            if (bp == null || !bp.CanTargetEnemies || bp.CanTargetFriends || bp.CanTargetSelf || bp.CanTargetPoint ||
                bp.Range == AbilityRange.Personal) return false;
            bp = ForgedEffects.EffectOf(bp);
            return bp.GetComponent<AbilityTargetsAround>() == null && bp.GetComponent<AbilityDeliverChain>() == null;
        }

        /// <summary>★ v0.3.12: a buff it applies to its target is a debuff or a controlling condition.</summary>
        public bool AppliesHarmfulBuffs { get; private set; }

        /// <summary>★ v0.3.12: harmful by intent flag or by what it applies (damage is checked separately).</summary>
        public bool HarmfulEffects => HarmfulToEnemies || AppliesHarmfulBuffs;

        /// <summary>Longest buff duration category we saw (rounds = short, minutes or longer = long).</summary>
        public bool HasLongBuff { get; private set; }

        /// <summary>★ v0.6.0 review5: applies at least one permanent debilitating affliction buff (non-self-removing).</summary>
        public bool HasPermanentAfflictions { get; private set; }

        /// <summary>★ v0.6.0 review5: whether any damage action guard reads ContextConditionIsMainTarget.</summary>
        internal bool DamageReadsMainTarget { get; private set; }

        /// <summary>★ v0.5.0 roadmap (Batch 7D): heals ability damage/drain or negative levels on its target.</summary>
        public bool RestoresStatsOrLevels => StatDamageHeals.Count > 0 || EnergyDrainHeals.Count > 0;

        public ContextActionResurrect ResurrectAction { get; private set; }
        /// <summary>★ v1.0.3: Breath of Life's own action on a companion that has just died (TacticalEngine.LastBreath.cs).</summary>
        public ContextActionBreathOfLife LastBreath { get; private set; }
        /// <summary>True for pure resurrection abilities targeting dead companions (never BreakEnchantment/StoneToFlesh/TrueForm).</summary>
        public bool IsResurrection { get; private set; }
        public bool ResurrectionFullRestore => ResurrectAction?.FullRestore == true;
        public float ResurrectionResultHealth => ResurrectAction?.ResultHealth ?? 0f;
        public bool ResurrectionKillsAfter { get; private set; }
        public bool ResurrectionPetOnly { get; private set; }

        public bool HasDetectableEffect =>
            Damage.Count > 0 || Heals.Count > 0 || CasterHeals.Count > 0 || TargetBuffs.Count > 0 || CasterBuffs.Count > 0 ||
            Summons || Dispels || IsAreaDismiss || RemovesBuffs || Enchants || Maneuvers.Count > 0 || IsWeaponAttack || Extensions.Count > 0 ||
            ReleasesGrapple || RestoresStatsOrLevels || RandomizedOutcomes.Count > 0 || IsResurrection || PlainBurnHeal > 0 || RefundsActions ||
            ModUse != ModUse.None || GunShot != GunShotKind.None;

        /// <summary>★ G2: the caster lets go of the grapple it holds, and nothing else (each grab form's Release Grapple: a free
        /// action whose only action is ContextActionReleaseGrapple, UnitHelper.ReleaseGrapple on the caster). Valued by the
        /// hold it ends (TacticalEngine.GrappleReleaseValue), never by a fallback.</summary>
        public bool ReleasesGrapple => m_ActionTypes.Count == 1 && m_ActionTypes.Contains(nameof(ContextActionReleaseGrapple));

        /// <summary>★ v0.3.19 (class audit B2): buffs it lengthens on its targets, and by how much (Cackle, Chant).</summary>
        public readonly List<KeyValuePair<BlueprintBuff, ContextDurationValue>> Extensions = new List<KeyValuePair<BlueprintBuff, ContextDurationValue>>();

        public bool DealsDamage => Damage.Count > 0;

        private readonly Dictionary<object, EffectGuard[]> m_Guards = new Dictionary<object, EffectGuard[]>();
        /// <summary>
        /// The branches each target buff is applied in. ★ v0.3.17 (test6): every branch is kept - the buff applies when
        /// any of them does. A buff found in two branches used to lose all its conditions ("unconditional"): Sleep's buff
        /// is applied in more than one branch, so its Hit Dice limit was never checked and Orvath kept casting it at a
        /// Cultist Champion (level 5) over the limit.
        /// </summary>
        private readonly Dictionary<BlueprintBuff, List<EffectGuard[]>> m_BuffGuards = new Dictionary<BlueprintBuff, List<EffectGuard[]>>();

        private void AddBuffGuards(BlueprintBuff buff, EffectGuard[] guards)
        {
            if (!m_BuffGuards.TryGetValue(buff, out var branches)) m_BuffGuards[buff] = branches = new List<EffectGuard[]>();
            branches.Add(guards ?? NoGuards);
        }
        private static readonly EffectGuard[] NoGuards = new EffectGuard[0];
        private int m_ShortBuffs, m_SpentByAttackBuffs, m_SpentByRollBuffs, m_SpentByCastBuffs, m_SpentByWeaponHitBuffs, m_AllBuffs;
        private float m_AreaRadius;
        private bool m_AreaHitsAllies, m_AreaHitsEnemies;
        /// <summary>★ v0.3.7: walking a spawned area's actions (its buffs last while the area does, not for minutes).</summary>
        private bool m_InArea;
        private readonly HashSet<BlueprintAbilityAreaEffect> m_VisitedAreas = new HashSet<BlueprintAbilityAreaEffect>();

        /// <summary>★ v0.3.13: the areas this ability spawns (Entangle, Grease, Web...).</summary>
        public IEnumerable<BlueprintAbilityAreaEffect> SpawnedAreas => m_VisitedAreas;

        /// <summary>
        /// ★ v0.3.13: <paramref name="unit"/> stands in a still-active area of this ability that one of
        /// <paramref name="caster"/>'s side put down. Orvath cast Entangle twice in one turn on the same enemy (quickened,
        /// then again with his standard action): a second copy of the same area adds nothing the first does not do.
        /// </summary>
        public bool InOwnSideArea(UnitEntityData caster, UnitEntityData unit)
        {
            if (m_VisitedAreas.Count == 0 || caster == null || unit == null) return false;
            try
            {
                var areas = Kingmaker.Game.Instance?.State?.AreaEffects;
                if (areas == null) return false;
                foreach (var area in areas)
                {
                    if (area == null || area.IsEnded || !m_VisitedAreas.Contains(area.Blueprint)) continue;
                    var owner = area.Context?.MaybeCaster;
                    if (owner == null || owner.IsEnemy(caster)) continue;
                    if (area.InGameUnitsInside.Contains(unit)) return true;
                    // A fresh area may not have registered the units inside it yet: also by distance.
                    if (AoERadius > 0f && Vector3.Distance(area.Position, unit.Position) <= AoERadius + unit.Corpulence) return true;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] {Blueprint.name} area check: {ex.Message}");
            }
            return false;
        }

        /// <summary>Removal actions (ContextActionRemoveBuff / ...ByDescriptor) on the target, with their branch.</summary>
        private readonly List<GameAction> m_Removals = new List<GameAction>();
        private readonly List<KeyValuePair<BlueprintBuff, EffectGuard[]>> m_CasterRemovals =
            new List<KeyValuePair<BlueprintBuff, EffectGuard[]>>();

        private AbilityProfile(BlueprintAbility blueprint)
        {
            Blueprint = blueprint;
        }

        #region Cache

        private static readonly Dictionary<BlueprintAbility, AbilityProfile> Cache = new Dictionary<BlueprintAbility, AbilityProfile>();

        public static AbilityProfile Get(AbilityData ability)
        {
            return ability?.Blueprint == null ? null : ability.MagicHackData != null ? GetFusion(ability) : Get(ability.Blueprint);
        }

        public static AbilityProfile Get(BlueprintAbility blueprint)
        {
            if (blueprint == null) return null;
            if (Cache.TryGetValue(blueprint, out var cached)) return cached;

            var profile = new AbilityProfile(blueprint);
            try
            {
                profile.Analyze();
            }
            catch (Exception ex)
            {
                // ★ v0.3.12: logged without debug mode (once: the profile is cached). A profile that failed half-way is
                // still used, so this line is the only evidence that its valuation may be incomplete.
                Main.Log($"[Profile] {blueprint.name} ({blueprint.AssetGuid}): analysis error {ex.GetType().Name}: {ex.Message} - effects may be incomplete");
            }
            Cache[blueprint] = profile;
            _built++;
            return profile;
        }

        private static int _built;

        /// <summary>★ v0.3.17: profiles built since the last call (the slow-decision log names the cause).</summary>
        public static int TakeBuiltCount()
        {
            int n = _built;
            _built = 0;
            return n;
        }

        /// <summary>★ mod compatibility: one ability's profile is out of date (its mod lets the player edit it).</summary>
        internal static void Forget(BlueprintAbility blueprint) => Cache.Remove(blueprint);

        public static void ClearCache()
        {
            Cache.Clear();
            ForgedEffects.Clear();
            PureMagePolicy.ClearCache();
            TacticalEngine.ClearDrawbackCache();
            FusionCache = new System.Runtime.CompilerServices.ConditionalWeakTable<MagicHackData, FusionEntry>();
            ClearConditionCache();
        }

        /// <summary>Per-target condition results are keyed by unit id; drop them when a combat ends.</summary>
        public static void ClearConditionCache()
        {
            CheckerCache.Clear();
            ConditionContexts.Clear();
            s_ConditionContextFrame = -1;
        }

        #endregion

        #region Analysis

        private void Analyze()
        {
            var visited = new HashSet<BlueprintAbility>();
            AnalyzeAbility(Blueprint, visited, 0, EffectSubject.Target);
            OnlyThroughArea = m_VisitedAreas.Count > 0 && Fusion == null && MeleeAttack == null && !NeedsAttackRoll &&
                              EffectParts <= m_AreaParts;
            // Certain friendly touch protections use a permissive hostile-labelled casting wrapper.
            // The delivery's target restrictions and recognized payload establish its actual intent.
            FriendlyTouchDelivery = AimsAtFriendsOnly(Blueprint.StickyTouch?.TouchDeliveryAbility) &&
                !DealsDamage && TargetBuffs.Any(buff => BuffPartsReader.Read(buff).Parts.Any(p =>
                    p.Kind == BuffPartKind.Sight || p.Kind == BuffPartKind.ConditionImmunity));
            BuffsLastOneRound = m_AllBuffs > 0 && m_ShortBuffs == m_AllBuffs;
            BuffsSpentByAttack = m_AllBuffs > 0 && m_SpentByAttackBuffs == m_AllBuffs;
            BuffsSpentByRoll = m_AllBuffs > 0 && !BuffsSpentByAttack && m_SpentByRollBuffs == m_AllBuffs;
            BuffsSpentByCast = m_AllBuffs > 0 && m_SpentByCastBuffs == m_AllBuffs;
            BuffsSpentByWeaponHit = m_AllBuffs > 0 && m_SpentByWeaponHitBuffs == m_AllBuffs;
            MarksForOwnAttacks = TargetBuffs.Any(IsCasterOnlyAttackMark);

            // A personal ability's caster IS its target: its caster heals are heals of the target.
            if (Blueprint.Range == AbilityRange.Personal && CasterHeals.Count > 0)
            {
                Heals.AddRange(CasterHeals);
                CasterHeals.Clear();
            }

            var targetsDead = Blueprint.GetComponent<Kingmaker.UnitLogic.Abilities.Components.TargetCheckers.AbilityTargetIsDeadCompanion>() != null ||
                              Blueprint.GetComponent<Kingmaker.UnitLogic.Abilities.Components.TargetCheckers.AbilityCanTargetDead>() != null;
            if (ResurrectAction != null && targetsDead && !Dispels && !RemovesAnything && Heals.Count == 0)
            {
                // RaiseDead inflicts 2 permanent negative levels on Core+ via ContextActionDealDamage(EnergyDrain).
                // Strip non-HP EnergyDrain so RaiseDead is not misclassified as an offensive damage spell.
                Damage.RemoveAll(d => d is ContextActionDealDamage dd && !CombatMath.IsHitPointDamage(dd));
                if (Damage.Count == 0)
                {
                    IsResurrection = true;
                    ResurrectionKillsAfter = TargetBuffs.Any(BuffKillsOnDeactivate);
                    if (m_Guards.TryGetValue(ResurrectAction, out var resGuards))
                    {
                        foreach (var g in resGuards)
                        {
                            var conds = g.Checker?.Conditions;
                            if (conds != null && conds.Any(c => c is ContextConditionHasFact hf && !hf.Not && g.Branch))
                            {
                                ResurrectionPetOnly = true;
                                break;
                            }
                        }
                    }
                }
            }

            IsCharge = Blueprint.GetComponent<AbilityCustomCharge>() != null;
            // ★ v0.3.23 (bombs task): the game's own bomb marker (AbilityIsBomb: AbilityDeliverProjectile reads it) on an
            // ability that spends an ability resource - an Alchemist's daily bombs, not other class resources.
            SpendsDailyResource = Blueprint.GetComponents<AbilityResourceLogic>().Any(l => l.IsSpendResource && l.RequiredResource != null);
            ThrowsDailyBomb = Blueprint.GetComponent<AbilityIsBomb>() != null && SpendsDailyResource;
            VitalStrike = Blueprint.GetComponent<AbilityCustomVitalStrike>();
            Cleave = StockComponents.Get<AbilityCustomCleave>(Blueprint);
            if (Cleave != null) ReadCleaveChain();
            DevastatingBlow = IsDevastatingBlow(Blueprint.GetComponent<AbilityCustomMeleeAttack>());
            RangedShot = ReadRangedShot(Blueprint);
            RangedVolley = ReadRangedVolley(Blueprint);
            TouchShot = ReadTouchShot(Blueprint);
            PlainBurnHeal = ReadPlainBurnHeal(Blueprint);
            RefundsActions = ReadActionRefund(Blueprint);
            ReadModActions(Blueprint);
            GriffonAttack = ReadGriffonAttack(Blueprint);
            CasterProvokes = FindCasterProvoke(Blueprint);
            try { HasTargetRestrictions = Blueprint.TargetRestrictions != null && Blueprint.TargetRestrictions.Length > 0; }
            catch { HasTargetRestrictions = true; }

            var effect = ForgedEffects.EffectOf(Blueprint);   // ★ mod compatibility: Maiar's forged spells
            var around = effect.GetComponent<AbilityTargetsAround>();
            SelectsTargets = around != null || IsProjectileArea;
            SelectsAround = around != null && !IsProjectileArea;
            // ★ burst aim: when the burst lands after the cast goes off (TacticalEngine.Burst.cs, BurstRules). Read from the
            // blueprint whose delivery the game runs: the cast's own, or the deliver spell of a fusion (GetDeliverBlueprint).
            try
            {
                var delay = effect.GetComponent<AbilityDeliverDelay>();
                if (delay != null && delay.DelaySeconds > 0f) DeliverDelaySeconds = delay.DelaySeconds;
                var flight = effect.GetComponent<AbilityDeliverProjectile>();
                if (flight != null && flight.Type == AbilityProjectileType.Simple && flight.Projectiles.Length > 0)
                {
                    var first = flight.Projectiles[0];
                    if (first != null && first.Speed > 0f)
                    {
                        ProjectileSpeed = first.Speed;
                        ProjectileMinTime = Math.Max(0f, first.MinTime);
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] {Blueprint.name} delivery lag: {ex.Message}");
            }
            if (around != null)
            {
                AoERadius = around.AoERadius.Meters;
                AoETargets = around.Targets;
                // ★ v0.3.8: the area's own filter on who is affected (AbilityTargetsAround.Select checks it per unit).
                try
                {
                    var condition = HarmonyLib.AccessTools.Field(typeof(AbilityTargetsAround), "m_Condition")?.GetValue(around) as ConditionsChecker;
                    if (condition?.Conditions != null && condition.Conditions.Length > 0)
                        m_AreaCondition = condition;
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Profile] {Blueprint.name} area condition: {ex.Message}");
                }
            }
            else if (m_AreaHitsAllies || m_AreaHitsEnemies)
            {
                // ★ v0.3.7: a spawned area (Grease, Web, Stinking Cloud) is the spell's area of effect. The blueprint's
                // own AoERadius (what the targeting circle shows) is preferred over the area's size.
                float shown = 0f;
                try { shown = Blueprint.AoERadius.Meters; } catch { }
                AoERadius = shown > 0f ? shown : m_AreaRadius;
                AoETargets = !m_AreaHitsAllies ? Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy
                           : !m_AreaHitsEnemies ? Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally
                           : Kingmaker.UnitLogic.Abilities.Components.TargetType.Any;
            }

            // Control: the spell's own descriptor plus the descriptors / conditions of what it applies.
            SpellDescriptor descriptor = Blueprint.SpellDescriptor;
            if (Fusion != null) descriptor = Fusion.Spell1.SpellDescriptor | Fusion.Spell2.SpellDescriptor;
            foreach (var buff in TargetBuffs)
            {
                var comp = buff.GetComponent<SpellDescriptorComponent>();
                if (comp != null) descriptor |= comp.Descriptor.Value;
            }
            Control = AbilityClassifier.AnalyzeCCTypeFromDescriptor(descriptor);
            ControlStrength = DescriptorControl(descriptor);
            foreach (var buff in TargetBuffs)
            {
                var s = BuffControl(buff);
                if (s > ControlStrength) ControlStrength = s;
            }
            // ★ v0.3.21 (verification audit): a pit holds who falls in - prone at its bottom until it climbs out (DC 25,
            // UnitInPitController) - soft control, as Entangle is.
            if (Pit != null && ControlStrength < ControlStrength.Soft) ControlStrength = ControlStrength.Soft;

            // ★ v0.3.12: what it puts on its target is harmful, whatever the blueprint's intent flags say. Orvath's
            // Entangle (not flagged Harmful) was cast on himself as a "buff" of 9.4: its Entangled buff counted as an
            // unrecognised beneficial buff. A personal cast without outward delivery keeps its own drawbacks out of
            // this. AbilityTargetsAround can deliver a condition from a personal cast to other creatures.
            // ★ v0.3.21 (verification audit): nor abilities that can only be aimed at allies - their harmful buff is the
            // price of the effect, not an attack: Lesser Restoration turns Exhausted into Fatigued, the Devil's Hell's Decree
            // dazzles the ally it empowers. Read as attacks, they were never offered.
            ReadSummonDebuffs();
            // The unlabelled demon bursts select creatures with a native exclusion before applying hard control.
            // Leave other personal effects, including self-costs with a target selector, on their ordinary route.
            bool outwardControl = around != null && Blueprint.Type == AbilityType.Supernatural &&
                AoETargets == TargetType.Any && ControlStrength == ControlStrength.Hard &&
                m_AreaCondition?.Conditions.Any(c => c is ContextConditionHasFact excluded && excluded.Not) == true;
            bool outwardRandomHarm = around != null && RandomizedOutcomes.Count > 0 &&
                RandomizedOutcomes.Any(g => g.Branches.Any(br => br.Buffs.Any(b => IsHarmfulBuff(b) || BuffHasAttackNearestOnly(b))));
            m_OnlyControls = Blueprint.CanTargetEnemies && !Blueprint.CanTargetFriends && TargetBuffs.Count > 0 &&
                             TargetBuffs.All(b => BuffControl(b) != ControlStrength.None);
            AppliesHarmfulBuffs = !HelpfulToAllies && !OnlyAroundAllies &&
                (Blueprint.Range == AbilityRange.Personal ? (outwardControl || OnlyAroundEnemies || outwardRandomHarm) : !AimsAtFriendsOnly(Blueprint)) &&
                (WorstOfTwoAttacks != null || RedirectCarrier != null || TargetBuffs.Any(IsHarmfulBuff) || RandomizedOutcomes.Count > 0 ||
                 OnlyAroundEnemies && AttackMark != null);   // ★ v1.0.3 review5: Dragon Smite marks every enemy around
            SuspendsForGood = AppliesHarmfulBuffs && TargetBuffs.Any(b => Analysis.TimeSpells.Suspends(b) && IsPersistent(b));
            ReadChoiceSet();
            ReadTeleportDelivery();
            if (Fusion != null)
            {
                Save = Fusion.SavingThrowType;
                // ★ Fusion F7 (docs/FUSION_SLEEP_POOL.md): recorded, no longer a refusal by itself. The fused cast's
                // pool is the holder ability's own shared value, read by SharedHdControl; TacticalEngine.FusionWithheld
                // offers the spell only when that forecast and the joint outcome value both qualify.
                if (UsesSharedHdBudget) FusionSharedHd = true;
            }
            DamageReadsMainTarget = Damage.Any(d => m_Guards.TryGetValue(d, out var guards) &&
                Array.Exists(guards, x => CheckerReadsMainTarget(x.Checker)));
        }

        /// <summary>
        /// ★ v0.3.18 (AA-1): using the ability makes the caster provoke attacks of opportunity: the game's own
        /// ContextActionProvokeAttackOfOpportunity on the caster, in any action list of the blueprint's components -
        /// Tabletop Tweaks' Coup de Grace (its CoupDeGraceTTT component) provokes this way; the vanilla one does not.
        /// </summary>
        public bool CasterProvokes { get; private set; }

        /// <summary>★ v1.0.6 review2: takes an enemy out of everybody's reach for good (Temporal Stasis): the player's to cast.</summary>
        public bool SuspendsForGood { get; private set; }

        /// <summary>★ v1.0.6 review2: gives back all spell slots or daily uses (the Magic Deceiver's Chronomancy): never a buff to keep up.</summary>
        public bool RestoresDailyUses { get; private set; }

        private static bool FindCasterProvoke(BlueprintAbility bp)
        {
            try
            {
                foreach (var component in bp.ComponentsArray ?? new BlueprintComponent[0])
                {
                    if (component == null) continue;
                    foreach (var field in component.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    {
                        if (field.FieldType != typeof(ActionList)) continue;
                        if (ContainsCasterProvoke((field.GetValue(component) as ActionList)?.Actions, 0)) return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] {bp?.name} provoke check: {ex.Message}");
            }
            return false;
        }

        private static bool ContainsCasterProvoke(GameAction[] actions, int depth) =>
            ContainsAction(actions, a => a is ContextActionProvokeAttackOfOpportunity provoke && provoke.ApplyToCaster, depth);

        /// <summary>★ v0.3.20 (test5): whether an action matching <paramref name="match"/> is in <paramref name="actions"/>
        /// or any action list nested inside them (conditionals, saves, random picks).</summary>
        internal static bool ContainsAction(GameAction[] actions, Func<GameAction, bool> match, int depth = 0)
        {
            if (actions == null || depth > 6) return false;
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (match(action)) return true;
                foreach (var child in ChildActionLists(action))
                    if (ContainsAction(child, match, depth + 1)) return true;
            }
            return false;
        }

        /// <summary>★ v0.3.18: the buff a toggle-buff effect component switches (a "Buff" property or "m_Buff" field).</summary>
        private static BlueprintBuff ToggledBuff(BlueprintComponent component)
        {
            try
            {
                var type = component.GetType();
                object value = type.GetProperty("Buff", BindingFlags.Public | BindingFlags.Instance)?.GetValue(component)
                               ?? type.GetField("m_Buff", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(component);
                if (value is BlueprintBuff buff) return buff;
                if (value is BlueprintBuffReference reference) return reference.Get();
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] toggle buff of {component?.GetType().Name}: {ex.Message}");
            }
            return null;
        }

        /// <summary>★ v0.3.12: conditions a buff puts on its owner (AddCondition, BuffStatusCondition).</summary>
        internal static IEnumerable<UnitCondition> ConditionsOf(BlueprintBuff buff)
        {
            foreach (var c in buff.GetComponents<AddCondition>()) yield return c.Condition;
            foreach (var c in buff.GetComponents<Kingmaker.Designers.Mechanics.Buffs.BuffStatusCondition>()) yield return c.Condition;
            // ★ v1.0.3 (mods): the game's general Sleeping buff switches both conditions on itself (BuffSleeping.OnTurnOn).
            if (buff.GetComponent<Kingmaker.Designers.Mechanics.Buffs.BuffSleeping>() != null)
            {
                yield return UnitCondition.Prone;
                yield return UnitCondition.Sleeping;
            }
        }

        /// <summary>True when a buff imposes only UnitCondition.AttackNearest (e.g. SongOfDiscordEnragedBuff).</summary>
        internal static bool BuffHasAttackNearestOnly(BlueprintBuff buff)
        {
            if (buff?.ComponentsArray == null) return false;
            bool hasAttackNearest = false;
            foreach (var c in buff.ComponentsArray)
            {
                if (c == null || c is SpellDescriptorComponent || c is Kingmaker.UnitLogic.Buffs.Components.RemoveWhenCombatEnded) continue;
                if (c is AddCondition add && add.Condition == UnitCondition.AttackNearest) { hasAttackNearest = true; continue; }
                if (c is Kingmaker.Designers.Mechanics.Buffs.BuffStatusCondition status && status.Condition == UnitCondition.AttackNearest) { hasAttackNearest = true; continue; }
                return false;
            }
            return hasAttackNearest;
        }

        /// <summary>★ v0.3.12: flagged harmful by its blueprint, or it imposes a controlling condition.</summary>
        internal static bool IsHarmfulBuff(BlueprintBuff buff) => IsHarmfulBuff(buff, carriers: true);

        /// <param name="carriers">★ Fusion coverage C6: also a buff that only damages its bearer or controls it round by round
        /// (CombatMath.Carriers.cs). The on-hit reader keeps the older rule: its debuff share would only guess at such damage.</param>
        internal static bool IsHarmfulBuff(BlueprintBuff buff, bool carriers)
        {
            try
            {
                return buff.Harmful || BuffControl(buff) != ControlStrength.None ||   // ★ v0.3.21: faction change, Command too
                       TakesAwayOnly(buff) || KillsOnStart(buff) || carriers &&
                       // ★ Fusion coverage C6: it only damages its bearer, or puts a control on it round by round (CombatMath.Carriers.cs).
                       CombatMath.CarrierPlanOf(buff).Kind is CombatMath.CarrierKind kind &&
                       (kind == CombatMath.CarrierKind.Damage || kind == CombatMath.CarrierKind.PeriodicControl ||
                        kind == CombatMath.CarrierKind.ActivatedControl || kind == CombatMath.CarrierKind.ScheduledRound);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ★ v0.3.21 (audit review): a buff not flagged harmful whose effect on its bearer only takes away - every part the
        /// reader values is a penalty (Symbol of Vulnerability: -4 saves), or it strips concealment (Faerie Fire, Symbol of
        /// Revelation: DoNotBenefitFromConcealment). Read as helpful, the symbols were aimed at the party.
        /// </summary>
        private static bool TakesAwayOnly(BlueprintBuff buff)
        {
            if (buff.GetComponent<DoNotBenefitFromConcealment>() != null) return true;
            var parts = BuffPartsReader.Read(buff).Parts;
            return parts.Count > 0 && parts.All(IsPenalty);
        }

        /// <summary>
        /// ★ v0.3.21 (review): the buff kills its bearer when it starts (AddFactContextActions → ContextActionKill: True
        /// Judgment's damage buff, put on the target on a failed save).
        /// </summary>
        internal static bool KillsOnStart(BlueprintBuff buff)
        {
            try
            {
                return buff?.ComponentsArray != null &&
                       buff.ComponentsArray.OfType<AddFactContextActions>().Any(a => HasKill(a.Activated?.Actions, 0));
            }
            catch
            {
                return false;
            }
        }

        private static bool HasKill(GameAction[] actions, int depth)
        {
            if (actions == null || depth > 4) return false;
            foreach (var action in actions)
            {
                switch (action)
                {
                    case ContextActionKill _:
                        return true;
                    case Conditional c when HasKill(c.IfTrue?.Actions, depth + 1) || HasKill(c.IfFalse?.Actions, depth + 1):
                        return true;
                    case ContextActionSavingThrow t when HasKill(t.Actions?.Actions, depth + 1):
                        return true;
                    case ContextActionConditionalSaved cs when HasKill(cs.Failed?.Actions, depth + 1):
                        return true;
                }
            }
            return false;
        }

        private static readonly Dictionary<BlueprintBuff, AfflictionLasting> s_PermanentAfflictionBuffs =
            new Dictionary<BlueprintBuff, AfflictionLasting>();

        /// <summary>
        /// ★ v0.6.70: how long a permanently applied debilitating buff lasts (PermanentAfflictionRules). One that ends on a
        /// round save, with the fight or on any heal is ordinary control; one the game removes after combat only under the
        /// difficulty option is permanent while that option is off.
        /// </summary>
        internal static AfflictionLasting PermanentAfflictionLasting(BlueprintBuff buff)
        {
            if (buff == null) return AfflictionLasting.NotPermanent;
            if (s_PermanentAfflictionBuffs.TryGetValue(buff, out var cached)) return cached;

            bool debilitating = false;
            foreach (var cond in ConditionsOf(buff))
            {
                if (IsPermanentDebilitatingCondition(cond))
                {
                    debilitating = true;
                    break;
                }
            }
            var result = PermanentAfflictionRules.Classify(debilitating,
                debilitating && BuffEndsOnRoundSave(buff),
                debilitating && BuffEndsWithFightOrHeal(buff),
                buff.GetComponent<Kingmaker.UnitLogic.Buffs.Components.RemoveWhenCombatEnded>() != null);
            s_PermanentAfflictionBuffs[buff] = result;
            return result;
        }

        /// <summary>May be permanent under some setting: the profile keeps the application (HasPermanentAfflictions).</summary>
        private static bool IsPermanentAfflictionBuff(BlueprintBuff buff) =>
            PermanentAfflictionRules.MayBePermanent(PermanentAfflictionLasting(buff));

        /// <summary>Permanent in this game now: the difficulty option is read live (it can change between fights).</summary>
        internal static bool IsPermanentAfflictionNow(BlueprintBuff buff) =>
            PermanentAfflictionRules.IsPermanentNow(PermanentAfflictionLasting(buff), RemovesAnnoyingBuffsAfterCombat());

        /// <summary>The game's difficulty option behind RemoveWhenCombatEnded (UnitEntityData.LeaveCombat). Unread: off.</summary>
        internal static bool RemovesAnnoyingBuffsAfterCombat()
        {
            try { return (bool)Kingmaker.Settings.SettingsRoot.Difficulty.RemoveAnnoyingBuffsAfterCombat; }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.6.70: the buff ends by itself once the fight is over or on any heal: a top-level self-removal in
        /// CombatStateTrigger.CombatEndActions, an out-of-combat self-removal on NewRound, or RemovedByHeal. A removal behind
        /// any other condition (Sithhud's Blind, by difficulty) is not trusted.
        /// </summary>
        private static bool BuffEndsWithFightOrHeal(BlueprintBuff buff)
        {
            if (buff?.ComponentsArray == null) return false;
            for (int i = 0; i < buff.ComponentsArray.Length; i++)
            {
                var comp = buff.ComponentsArray[i];
                if (comp is Kingmaker.Designers.Mechanics.Buffs.RemovedByHeal) return true;
                if (comp is Kingmaker.Designers.Mechanics.Facts.CombatStateTrigger trigger && RemovesItself(trigger.CombatEndActions, buff))
                    return true;
                if (comp is AddFactContextActions factActions && RemovedOutOfCombat(factActions.NewRound, buff)) return true;
            }
            return false;
        }

        private static bool RemovesItself(ActionList list, BlueprintBuff buff)
        {
            if (list?.Actions == null) return false;
            for (int i = 0; i < list.Actions.Length; i++)
            {
                var action = list.Actions[i];
                if (action is ContextActionRemoveSelf) return true;
                if (action is ContextActionRemoveBuff remove && !remove.ToCaster && !remove.RemoveRank &&
                    ReferenceEquals(remove.Buff, buff))
                    return true;
            }
            return false;
        }

        private static bool RemovedOutOfCombat(ActionList list, BlueprintBuff buff)
        {
            if (list?.Actions == null) return false;
            for (int i = 0; i < list.Actions.Length; i++)
            {
                if (!(list.Actions[i] is Conditional conditional)) continue;
                var conditions = conditional.ConditionsChecker?.Conditions;
                if (conditions == null || conditions.Length != 1 ||
                    !(conditions[0] is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionIsInCombat inCombat))
                    continue;
                if (RemovesItself(inCombat.Not ? conditional.IfTrue : conditional.IfFalse, buff)) return true;
            }
            return false;
        }

        private static bool BuffEndsOnRoundSave(BlueprintBuff buff)
        {
            if (buff?.ComponentsArray == null) return false;
            for (int i = 0; i < buff.ComponentsArray.Length; i++)
            {
                var comp = buff.ComponentsArray[i];
                if (comp is Kingmaker.Designers.Mechanics.Buffs.BuffStatusCondition bsc && bsc.SaveEachRound)
                    return true;
                if (comp is AddFactContextActions factActions && HasRoundSaveRemoval(factActions.NewRound))
                    return true;
            }
            return false;
        }

        private static bool HasRoundSaveRemoval(ActionList list)
        {
            if (list?.Actions == null) return false;
            for (int i = 0; i < list.Actions.Length; i++)
            {
                var action = list.Actions[i];
                if (action is ContextActionSavingThrow save)
                {
                    if (HasSavedRemoveSelf(save.Actions)) return true;
                }
                else if (action is ContextActionBreakFree bf)
                {
                    if (ContainsRemoveSelf(bf.Success)) return true;
                }
                else if (action is ContextActionConditionalSaved saved)
                {
                    if (ContainsRemoveSelf(saved.Succeed)) return true;
                }
                else if (action is Conditional cond)
                {
                    if (HasRoundSaveRemoval(cond.IfTrue) || HasRoundSaveRemoval(cond.IfFalse)) return true;
                }
            }
            return false;
        }

        private static bool HasSavedRemoveSelf(ActionList list)
        {
            if (list?.Actions == null) return false;
            for (int i = 0; i < list.Actions.Length; i++)
            {
                var action = list.Actions[i];
                if (action is ContextActionConditionalSaved saved)
                {
                    if (ContainsRemoveSelf(saved.Succeed)) return true;
                }
                else if (action is ContextActionSavingThrow nested)
                {
                    if (HasSavedRemoveSelf(nested.Actions)) return true;
                }
                else if (action is Conditional cond)
                {
                    if (HasSavedRemoveSelf(cond.IfTrue) || HasSavedRemoveSelf(cond.IfFalse)) return true;
                }
            }
            return false;
        }

        private static bool ContainsRemoveSelf(ActionList list)
        {
            if (list?.Actions == null) return false;
            for (int i = 0; i < list.Actions.Length; i++)
            {
                var action = list.Actions[i];
                if (action is ContextActionRemoveSelf) return true;
                if (action is Conditional cond &&
                    (ContainsRemoveSelf(cond.IfTrue) || ContainsRemoveSelf(cond.IfFalse)))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsPermanentDebilitatingCondition(UnitCondition c)
        {
            switch (c)
            {
                case UnitCondition.Petrified:
                case UnitCondition.Paralyzed:
                case UnitCondition.Stunned:
                case UnitCondition.Unconscious:
                case UnitCondition.Sleeping:
                case UnitCondition.Helpless:
                case UnitCondition.Blindness:
                case UnitCondition.Confusion:
                case UnitCondition.Dazed:
                case UnitCondition.Staggered:
                case UnitCondition.Frightened:
                case UnitCondition.Cowering:
                case UnitCondition.CantAct:
                case UnitCondition.CantMove:
                case UnitCondition.CanNotAttack:
                    return true;
                default:
                    return false;
            }
        }

        private List<BuffApplication> m_PermanentAfflictionApps;

        private void RecordPermanentAffliction(ContextActionApplyBuff apply, EffectGuard[] guards)
        {
            HasPermanentAfflictions = true;
            if (m_PermanentAfflictionApps == null) m_PermanentAfflictionApps = new List<BuffApplication>(2);
            for (int i = 0; i < m_PermanentAfflictionApps.Count; i++)
                if (ReferenceEquals(m_PermanentAfflictionApps[i].Action, apply)) return;
            m_PermanentAfflictionApps.Add(new BuffApplication
            {
                Action = apply,
                Buff = apply.Buff,
                Guards = guards ?? NoGuards
            });
        }

        private void ScanRandomPermanentAfflictions(ContextActionRandomize random, bool toCaster, int depth, EffectGuard[] guards)
        {
            if (random == null || depth > 12 || RandomBranches == null || BranchAction == null) return;
            if (!(RandomBranches.GetValue(random) is Array branches)) return;
            for (int i = 0; i < branches.Length; i++)
            {
                var branch = branches.GetValue(i);
                if (branch == null) continue;
                var list = BranchAction.GetValue(branch) as ActionList;
                if (list?.Actions != null)
                    ScanPermanentAfflictionActions(list.Actions, toCaster, depth + 1, guards);
            }
        }

        private void ScanPermanentAfflictionActions(GameAction[] actions, bool toCaster, int depth, EffectGuard[] guards)
        {
            if (actions == null || depth > 12) return;
            for (int i = 0; i < actions.Length; i++)
            {
                var action = actions[i];
                if (action == null) continue;
                if (action is ContextActionSpawnAreaEffect || action is ContextActionSpawnMonster) continue;
                if (action is Conditional conditional)
                {
                    ScanPermanentAfflictionActions(conditional.IfTrue?.Actions, toCaster, depth + 1,
                        With(guards, conditional.ConditionsChecker, true, toCaster));
                    ScanPermanentAfflictionActions(conditional.IfFalse?.Actions, toCaster, depth + 1,
                        With(guards, conditional.ConditionsChecker, false, toCaster));
                    continue;
                }
                if (action is ContextActionRandomize nestedRandom)
                {
                    ScanRandomPermanentAfflictions(nestedRandom, toCaster, depth + 1, guards);
                    continue;
                }
                if (action is ContextActionApplyBuff apply && apply.Buff != null)
                {
                    if (!(toCaster || apply.ToCaster) && apply.Permanent && !apply.SameDuration &&
                        IsPermanentAfflictionBuff(apply.Buff))
                    {
                        RecordPermanentAffliction(apply, guards);
                    }
                    continue;
                }
                var childSubject = ChildSubject(toCaster ? EffectSubject.Caster : EffectSubject.Target, action);
                if (childSubject == EffectSubject.Summoned || childSubject == EffectSubject.Other) continue;
                bool childToCaster = childSubject == EffectSubject.Caster;
                foreach (var child in ChildActionLists(action))
                    ScanPermanentAfflictionActions(child, childToCaster, depth + 1, guards);
            }
        }

        internal bool AppliesPermanentAffliction(AbilityData ability, UnitEntityData target)
        {
            if (!HasPermanentAfflictions || m_PermanentAfflictionApps == null || target == null) return false;
            if (ability != null)
            {
                var caster = ability.Caster?.Unit;
                if (caster != null && CombatMath.SpellResistancePass(caster, target, ability) <= 0f)
                    return false;
            }

            var state = target.Descriptor?.State;
            for (int i = 0; i < m_PermanentAfflictionApps.Count; i++)
            {
                var ba = m_PermanentAfflictionApps[i];
                var apply = ba.Action;
                var buff = ba.Buff;
                if (apply == null || buff == null || apply.ToCaster || !apply.Permanent || apply.SameDuration)
                    continue;
                if (!IsPermanentAfflictionNow(buff))
                    continue;
                if (ba.Applies(ability, target) == EffectApplies.No)
                    continue;
                if (CombatMath.BuffImmune(target, buff, ability))
                    continue;

                bool allConditionsImmune = true;
                bool hadDebilitating = false;
                foreach (var cond in ConditionsOf(buff))
                {
                    if (!IsPermanentDebilitatingCondition(cond)) continue;
                    hadDebilitating = true;
                    if (state == null || !state.HasConditionImmunity(cond))
                    {
                        allConditionsImmune = false;
                        break;
                    }
                }
                if (hadDebilitating && allConditionsImmune)
                    continue;

                return true;
            }
            return false;
        }

        private static readonly Dictionary<BlueprintBuff, bool> s_HarmfulFactActions = new Dictionary<BlueprintBuff, bool>();

        /// <summary>
        /// ★ v0.6.0 review2 (Playtest v0.6.0: Detonate - Acid/Cold): a buff carrying AddFactContextActions (or
        /// AddBuffActions) whose Activated/NewRound/Deactivated/Dispose actions deal damage, kill, force a saving throw,
        /// spawn a harmful area, or cast a harmful/damaging/AoE spell must never receive the unread helpful-buff
        /// fallback score (which had Shadow Demon repeatedly buffing itself with Detonate and hitting the party).
        /// </summary>
        internal static bool HasHarmfulFactActions(BlueprintBuff buff)
        {
            if (buff?.ComponentsArray == null) return false;
            if (s_HarmfulFactActions.TryGetValue(buff, out bool cached)) return cached;
            bool harmful;
            try
            {
                harmful = HasHarmfulFactActionsCore(buff, new HashSet<BlueprintBuff>(), new HashSet<BlueprintAbility>());
            }
            catch
            {
                harmful = false;
            }
            if (s_HarmfulFactActions.Count > 4096) s_HarmfulFactActions.Clear();
            s_HarmfulFactActions[buff] = harmful;
            return harmful;
        }

        private static bool HasHarmfulFactActionsCore(BlueprintBuff buff, HashSet<BlueprintBuff> visitingBuffs,
                                                      HashSet<BlueprintAbility> visitingAbilities)
        {
            if (buff?.ComponentsArray == null || !visitingBuffs.Add(buff)) return false;
            foreach (var component in buff.ComponentsArray)
            {
                if (!(component is AddFactContextActions facts)) continue;
                if (BuffPartsReader.OnlyHurtsItself(facts)) continue;   // ★ v1.0.6 review2: a price that is read, not a danger to others
                if (FactActionsAreHarmful(facts.Activated?.Actions, 0, visitingBuffs, visitingAbilities) ||
                    FactActionsAreHarmful(facts.NewRound?.Actions, 0, visitingBuffs, visitingAbilities) ||
                    FactActionsAreHarmful(facts.Deactivated?.Actions, 0, visitingBuffs, visitingAbilities) ||
                    FactActionsAreHarmful(facts.Dispose?.Actions, 0, visitingBuffs, visitingAbilities))
                    return true;
            }
            return false;
        }

        private static bool FactActionsAreHarmful(GameAction[] actions, int depth, HashSet<BlueprintBuff> visitingBuffs,
                                                  HashSet<BlueprintAbility> visitingAbilities)
        {
            if (actions == null || depth > 6) return false;
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (action is ContextActionDealDamage || action is IDealDamageProvider ||
                    action is ContextActionKill || action is ContextActionSavingThrow)
                    return true;
                if (action is ContextActionSpawnAreaEffect spawn &&
                    FactAreaIsHarmful(spawn.AreaEffect, depth + 1, visitingBuffs, visitingAbilities))
                    return true;
                if (action is ContextActionCastSpell cast && cast.Spell != null && visitingAbilities.Add(cast.Spell))
                {
                    var p = Get(cast.Spell);
                    if (p != null && (p.DealsDamage || p.HarmfulEffects || p.Dispels ||
                                      (p.IsAoE && p.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally)))
                        return true;
                }
                foreach (var referenced in ReferencedAbilities(action))
                {
                    if (referenced == null || !visitingAbilities.Add(referenced)) continue;
                    var p = Get(referenced);
                    if (p != null && (p.DealsDamage || p.HarmfulEffects || p.Dispels ||
                                      (p.IsAoE && p.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally)))
                        return true;
                }
                foreach (var child in ChildActionLists(action))
                {
                    if (FactActionsAreHarmful(child, depth + 1, visitingBuffs, visitingAbilities))
                        return true;
                }
            }
            return false;
        }

        private static bool FactAreaIsHarmful(BlueprintAbilityAreaEffect area, int depth, HashSet<BlueprintBuff> visitingBuffs,
                                                HashSet<BlueprintAbility> visitingAbilities)
        {
            if (area == null || depth > 6) return false;
            if (area.CanTargetEnemies ||
                area.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AreaEffectPit>() != null)
                return true;
            foreach (var run in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction>())
            {
                if (FactActionsAreHarmful(run.UnitEnter?.Actions, depth + 1, visitingBuffs, visitingAbilities) ||
                    FactActionsAreHarmful(run.Round?.Actions, depth + 1, visitingBuffs, visitingAbilities) ||
                    FactActionsAreHarmful(run.UnitMove?.Actions, depth + 1, visitingBuffs, visitingAbilities))
                    return true;
            }
            foreach (var areaBuff in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff>())
            {
                if (areaBuff.Buff != null && IsHarmfulBuff(areaBuff.Buff))
                    return true;
            }
            return false;
        }

        private static bool IsPenalty(BuffPart part)
        {
            if (part.Descriptor == Kingmaker.Enums.ModifierDescriptor.Penalty || part.Kind == BuffPartKind.OwnMissChance ||
                part.Kind == BuffPartKind.WorseAttacks || part.Kind == BuffPartKind.ForbidsSpells ||
                part.Kind == BuffPartKind.EnergyVulnerability || part.Kind == BuffPartKind.EnergyOpened) return true;
            // ★ v1.0.6 review2: damage more on each hit taken: the bearer's loss when it is above nothing.
            if (part.Kind == BuffPartKind.DamageTaken)
                return part.Value == null ? part.Fixed > 0 : part.Value.ValueType != ContextValueType.Simple || part.Value.Value > 0;
            // ★ v0.5.80 review: non-Simple ContextValues (Shared, Rank, Property...) multiplied by a negative
            // Multiplier (e.g. CorruptMagicBuff's -1 per dispelled effect) are penalties even though static Value is 0.
            if (part.Value != null)
                return part.Value.ValueType == ContextValueType.Simple
                    ? part.Value.Value * part.Multiplier < 0
                    : part.Multiplier < 0;
            return part.Fixed * part.Multiplier < 0;
        }

        private void AnalyzeAbility(BlueprintAbility bp, HashSet<BlueprintAbility> visited, int depth, EffectSubject subject)
        {
            if (bp == null || depth > 4 || !visited.Add(bp)) return;

            var effect = ForgedEffects.EffectOf(bp);   // ★ mod compatibility: Maiar's forged spells
            var run = effect.GetComponent<AbilityEffectRunAction>();
            bool fusionRoot = Fusion != null && ReferenceEquals(bp, Blueprint);
            if (fusionRoot)
                ReadFusionActions(visited, depth, subject);
            else if (run != null)
            {
                if (run.SavingThrowType != SavingThrowType.Unknown && Save == SavingThrowType.Unknown)
                    Save = run.SavingThrowType;
                // ★ Fusion coverage C9: an ordinary spell's nested save under its declared root save (Phantasmal Killer's
                // Fortitude save after its Will save, Banshee Blast's Will save) is read for its own fail chance.
                // ★ Item reading S1b: also read the StickyTouch delivery ability's root save (TouchOfSlimeCast), and when the
                // primary run has no declared root save, read action-level ContextActionSavingThrow branches separately.
                bool primaryRun = ReferenceEquals(bp, Blueprint) ||
                    (depth == 1 && Blueprint.StickyTouch != null && ReferenceEquals(Blueprint.StickyTouch.TouchDeliveryAbility, bp));
                if (primaryRun)
                {
                    if (run.SavingThrowType != SavingThrowType.Unknown)
                    {
                        HasRootSave = true;
                        ReadNestedSaves(run.Actions?.Actions, null, 0, fusion: false);
                        // ★ Fusion coverage C6: and which branch of the root save each application runs on.
                        ReadRootSavePaths(run.Actions?.Actions, FusionSavePath.Both, false, 0);
                    }
                    else
                    {
                        ReadActionSaves(run.Actions?.Actions, null, 0);
                    }
                }
                Walk(run.Actions?.Actions, visited, depth, subject, 0, NoGuards);
            }
            // ★ v0.3.21 (gaps): actions run on the clicked unit or point besides the main effect
            // (AdditionalAbilityEffectRunActionOnClickedTarget.Apply): Haunting Mists' whole effect, the lingering areas of
            // Ice Storm, Obsidian Flow, Tar Pool, Volcanic Storm.
            foreach (var extra in fusionRoot ? Enumerable.Empty<AdditionalAbilityEffectRunActionOnClickedTarget>() : bp.GetComponents<AdditionalAbilityEffectRunActionOnClickedTarget>())
                Walk(extra.Action?.Actions, visited, depth, subject, 0, NoGuards);

            // ★ v0.3.18 (AA-1): an ability whose effect switches a buff on the caster on or off (Tabletop Tweaks'
            // AbilityEffectToggleBuff: Warrior Spirit, Black Blade attunements). Read without naming the mod: an effect
            // component whose type ends in "ToggleBuff" and that exposes its buff. The buff counts as applied and removed,
            // so the profile is a toggle (IsToggle) and the engine only casts it while the buff is off and worth having -
            // a cast while it is on would switch it off.
            foreach (var component in bp.ComponentsArray ?? new BlueprintComponent[0])
            {
                if (!(component is Kingmaker.UnitLogic.Abilities.Components.Base.AbilityApplyEffect) || !component.GetType().Name.EndsWith("ToggleBuff")) continue;
                var toggled = ToggledBuff(component);
                if (toggled == null) continue;
                CasterBuffs.Add(toggled);
                RemovedBuffs.Add(toggled);
                m_AllBuffs++;
                HasLongBuff = true;
            }

            if (ReferenceEquals(bp, Blueprint) && bp.GetComponent<AbilityEffectMiss>() != null)
                HasMissEffect = true;

            var projectile = effect.GetComponent<AbilityDeliverProjectile>();
            if (ReferenceEquals(bp, Blueprint) && projectile?.Type == AbilityProjectileType.Simple)
                SimpleProjectiles = projectile;
            // Only the actual cast blueprint can provide this aim's cone. Referenced secondary abilities may have
            // different origins/delivery and must not turn their parent into a fabricated cone.
            if (ReferenceEquals(bp, Blueprint) && projectile?.Type == AbilityProjectileType.Cone)
            {
                Cone = projectile;
            }
            // ★ Fusion coverage C4: the same for a line, when its delivery is the ordinary native one (ProjectileLine.Supported).
            if (ReferenceEquals(bp, Blueprint) && projectile?.Type == AbilityProjectileType.Line)
            {
                if (ProjectileLine.Supported(projectile, out string unreadLine)) Line = projectile;
                else UnreadLine = unreadLine;
            }
            // ★ v0.3.18 (C2): a line or cone projectile makes no attack roll, whatever its flag says (the game's
            // AbilityDeliverProjectile only rolls for other shapes).
            if (projectile != null && projectile.NeedAttackRoll &&
                projectile.Type != Kingmaker.UnitLogic.Abilities.Components.AbilityProjectileType.Line &&
                projectile.Type != Kingmaker.UnitLogic.Abilities.Components.AbilityProjectileType.Cone)
                NeedsAttackRoll = RangedAttackRoll = true;
            if (bp.GetComponent<AbilityDeliverTouch>() != null) NeedsAttackRoll = true;
            // ★ v0.3.18 (AA-4): a chain (Chain Lightning, Firebird's Chains of Fire, Mystical Mayhem's Eldritch Chain).
            var chain = effect.GetComponent<AbilityDeliverChain>();
            if (chain != null && Chain == null)
            {
                Chain = chain;
                try { ChainTargets = HarmonyLib.Traverse.Create(chain).Field("m_TargetType").GetValue<Kingmaker.UnitLogic.Abilities.Components.TargetType>(); }
                catch { ChainTargets = Kingmaker.UnitLogic.Abilities.Components.TargetType.Any; }
            }

            var sticky = bp.StickyTouch;
            if (!fusionRoot && sticky?.TouchDeliveryAbility != null)
            {
                NeedsAttackRoll = true;
                AnalyzeAbility(sticky.TouchDeliveryAbility, visited, depth + 1, subject);
            }
        }

        private void Walk(GameAction[] actions, HashSet<BlueprintAbility> visited, int abilityDepth, EffectSubject subject, int depth,
                          EffectGuard[] guards)
        {
            if (actions == null || depth > 12) return;
            bool toCaster = subject == EffectSubject.Caster;

            foreach (var written in actions)
            {
                if (written == null) continue;
                var action = StockComponents.ActionOf(ForgedEffects.ActionOf(written));   // ★ mod compatibility: Maiar's form strikes
                if (Fusion != null) fusionActionOrdinal++;
                m_ActionTypes.Add(action.GetType().Name);
                if (SummonCaps.Count < 4 && action.GetType().FullName == TacticalEngine.IsekaiSummonCapType && !SummonCaps.Contains(action))
                    SummonCaps.Add(action);

                if (action is ContextActionSelectByValue selection)
                {
                    var floor = ReadValueSelection(selection);
                    if (floor.Application != null)
                    {
                        if (selectedBuffFloors == null) selectedBuffFloors = new List<SelectedBuffFloor>(1);
                        if (!selectedBuffFloors.Contains(floor)) selectedBuffFloors.Add(floor);
                        Walk(floor.Actions, visited, abilityDepth, subject, depth + 1, guards);
                    }
                    continue;
                }

                // ★ v1.0.3 (mods): one of several creatures (WorldCrawl's Gates).
                if (!m_InArea && Fusion == null && (subject == EffectSubject.Target || subject == EffectSubject.Caster) &&
                    TryReadRandomSummon(action, guards)) continue;

                // Conditional: each branch's effects only happen when the condition has that outcome for the target.
                if (action is Conditional conditional)
                {
                    int readOrdinal = Fusion != null ? fusionActionOrdinal : 0;
                    int readSource = Fusion != null ? fusionSourceOrdinal : 0;
                    Walk(conditional.IfTrue?.Actions, visited, abilityDepth, subject, depth + 1, With(guards, conditional.ConditionsChecker, true, toCaster, readOrdinal, readSource));
                    Walk(conditional.IfFalse?.Actions, visited, abilityDepth, subject, depth + 1, With(guards, conditional.ConditionsChecker, false, toCaster, readOrdinal, readSource));
                    continue;
                }

                // ★ Item reading S2b: randomized buff control/outcomes (Briar, Rovagug Spawn Cloak); never on self-only items.
                if (!m_InArea && Fusion == null && subject == EffectSubject.Target && action is ContextActionRandomize randomPick &&
                    CanReachOtherTargets && TryReadRandomizedGroup(randomPick, guards, m_SaveDepth > 0, out var randomGroup))
                {
                    RandomizedOutcomes.Add(randomGroup);
                    m_Guards[randomPick] = guards;
                    continue;
                }

                // ★ v1.0.3 review5 (audit): one of several damage types at random (Rainbow Arrows): every type with its chance.
                if (!m_InArea && Fusion == null && subject == EffectSubject.Target && action is ContextActionRandomize randomHit &&
                    RandomDamage(randomHit) is List<KeyValuePair<ContextActionDealDamage, float>> hits)
                {
                    if (m_RandomShares == null) m_RandomShares = new Dictionary<GameAction, float>();
                    foreach (var hit in hits)
                    {
                        Walk(new GameAction[] { hit.Key }, visited, abilityDepth, subject, depth + 1, guards);
                        m_RandomShares[hit.Key] = hit.Value;
                    }
                    continue;
                }

                if (action is Kingmaker.UnitLogic.Class.Kineticist.Actions.ContextActionHealBurn)
                    HealsBurn = true;

                // ★ v0.3.3: what runs on a freshly summoned creature (ContextActionSpawnMonster.AfterSpawn: summon
                // markers, Demonology's ritual buff) is not an effect on the caster or the target.
                if (subject == EffectSubject.Summoned)
                {
                    if (action is ContextActionSpawnMonster spawned)
                    {
                        Summons = true;
                        if (spawned.Blueprint != null && !SummonedUnits.Contains(spawned.Blueprint)) SummonedUnits.Add(spawned.Blueprint);
                    }
                    foreach (var child in ChildActionLists(action))
                        Walk(child, visited, abilityDepth, subject, depth + 1, guards);
                    continue;
                }

                switch (action)
                {
                    case ContextActionRestoreAllSpellSlots _:
                        RestoresDailyUses = true;
                        break;
                    case ContextActionChangeSharedValue change when change.Type == SharedValueChangeType.SubHD:
                        m_SharedHdDebits.Add(change.SharedValue);
                        break;
                    // ★ v0.3.18 (review): damage run on the caster (a self-cost) is not damage to the target.
                    case ContextActionDealDamage dmg when subject != EffectSubject.Caster:
                        Damage.Add(dmg);
                        m_Guards[dmg] = guards;
                        if (dmg.HalfIfSaved) HalfOnSave = true;
                        break;
                    // ★ v0.3.18 (AA-1): a kill counts as damage equal to the target's HP, through the branch it sits in
                    // (a failed save, an HP limit). Isekai's Instakill, Devour Prey, Power Word Kill.
                    case ContextActionKill kill when subject == EffectSubject.Target:
                        Damage.Add(kill);
                        m_Guards[kill] = guards;
                        break;
                    // ★ v0.3.18 (AA-1): damage and heals the profile cannot read but the game can preview.
                    case GameAction provided when provided is IDealDamageProvider && subject == EffectSubject.Target:
                        Damage.Add(provided);
                        m_Guards[provided] = guards;
                        break;
                    case GameAction providedHeal when providedHeal is IHealDamageProvider && !(providedHeal is ContextActionHealTarget) &&
                                                     subject == EffectSubject.Target:
                        Heals.Add(providedHeal);
                        m_Guards[providedHeal] = guards;
                        break;
                    case ContextActionHealTarget heal:
                        // A heal run on the caster (life drain) or on other units is not a heal of the target.
                        if (subject != EffectSubject.Target) CasterHeals.Add(heal);
                        else Heals.Add(heal);
                        m_Guards[heal] = guards;
                        break;
                    case HealUnit healUnit
                        when subject == EffectSubject.Target && healUnit.ToFullHP &&
                             healUnit.Target is Kingmaker.Designers.EventConditionActionSystem.Evaluators.AbilityTargetUnit:
                        Heals.Add(healUnit);
                        m_Guards[healUnit] = guards;
                        break;
                    case ContextActionApplyBuff apply when apply.Buff != null:
                        if (toCaster || apply.ToCaster) CasterBuffs.Add(apply.Buff);
                        else TargetBuffs.Add(apply.Buff);
                        AddBuffGuards(apply.Buff, guards);
                        // ★ v0.3.19 (test11): the action itself, caster buffs too, for the buff's real duration
                        // (EffectiveRounds). Area buffs last while the area does.
                        if (!m_InArea && !m_Applications.ContainsKey(apply.Buff)) m_Applications[apply.Buff] = apply;
                        // ★ v0.3.21 (gaps): a buff that carries an aura around its bearer (AddAreaEffect: Archon's Aura, the
                        // domain and blessing greater powers) - valued by what the aura gives (TacticalEngine.Auras.cs).
                        if (!m_InArea && (subject == EffectSubject.Target || toCaster || apply.ToCaster) &&
                            apply.Buff.GetComponent<Kingmaker.UnitLogic.Buffs.Components.AddAreaEffect>()?.AreaEffect is BlueprintAbilityAreaEffect aura &&
                            !Auras.Any(a => a.Carrier == apply.Buff))
                            Auras.Add(new AuraEffect
                            {
                                Carrier = apply.Buff, Area = aura,
                                OnCaster = toCaster || apply.ToCaster || Blueprint.Range == AbilityRange.Personal
                            });
                        // ★ v0.3.15: each application with its own branch and duration (Color Spray: 2d4 rounds on 2 HD
                        // or less, 1d4 on 3-4 HD, 1 round on 5 HD or more).
                        if (!(toCaster || apply.ToCaster) && !m_InArea)
                            m_BuffApplications.Add(new BuffApplication
                            {
                                Action = apply, Buff = apply.Buff, Guards = guards, Rounds = ExpectedRounds(apply),
                                SourceOrdinal = Fusion != null ? fusionSourceOrdinal : 0,
                                ActionOrdinal = Fusion != null ? fusionActionOrdinal : 0,
                                Conditions = Fusion != null ? ConditionsOf(apply.Buff).ToArray() : null,
                                DescriptorStrength = Fusion != null ? DescriptorControl(apply.Buff.GetComponent<SpellDescriptorComponent>()?.Descriptor.Value ?? SpellDescriptor.None) : ControlStrength.None,
                                DescriptorControl = Fusion != null ? AbilityClassifier.AnalyzeCCTypeFromDescriptor(
                                    (apply.Buff.GetComponent<SpellDescriptorComponent>()?.Descriptor.Value ?? SpellDescriptor.None) & ~SpellDescriptor.Compulsion) : CCType.None,
                                FixedControl = Fusion != null && (apply.Buff.GetComponent<ChangeFaction>() != null ||
                                    apply.Buff.GetComponent<SetFleeOrApproachLogic>() != null) ? ControlStrength.Hard : ControlStrength.None,
                                // ★ Fusion coverage C1; ordinary spells too (damage over time on ordinary spells).
                                PeriodicDamageOnly = CombatMath.IsPeriodicDamageCarrier(apply.Buff),
                                UnderSave = m_SaveDepth > 0,
                                Extendable = !apply.Permanent && !apply.SameDuration && !apply.UseDurationSeconds &&
                                             apply.DurationValue != null && apply.DurationValue.IsExtendable
                            });
                        if (!(toCaster || apply.ToCaster) && !m_InArea && apply.Permanent && !apply.SameDuration &&
                            IsPermanentAfflictionBuff(apply.Buff))
                        {
                            RecordPermanentAffliction(apply, guards);
                        }
                        m_AllBuffs++;
                        if (LastsOneRound(apply)) m_ShortBuffs++;
                        // ★ v0.3.7: a buff applied by a spawned area is tied to the area, whatever its own duration.
                        if (m_InArea) { CountSpent(apply.Buff); break; }
                        if (apply.Permanent || (apply.DurationValue != null && (int)apply.DurationValue.Rate > 0))
                            HasLongBuff = true;
                        if (LastsADay(apply)) m_DayLongBuffs.Add(apply.Buff);
                        if (apply.Permanent || (apply.DurationValue != null && apply.DurationValue.Rate >= DurationRate.Hours))
                            m_PersistentBuffs.Add(apply.Buff);
                        CountSpent(apply.Buff);
                        break;
                    case ContextActionCombatManeuver maneuver when subject == EffectSubject.Target:
                        Maneuvers.Add(new ManeuverEffect { Type = maneuver.Type, Action = maneuver });
                        m_Guards[maneuver] = guards;
                        break;
                    case ContextActionCombatManeuverCustom custom when subject == EffectSubject.Target:
                        Maneuvers.Add(new ManeuverEffect { Type = custom.Type, Action = custom });
                        m_Guards[custom] = guards;
                        break;
                    // ★ v0.3.23 (bombs task): knocks the target prone when it can be (ContextActionKnockdownTarget.RunAction:
                    // CanBeKnockedOff, then State.Prone) - Force Bomb's main-target branch was read as its d4 force damage
                    // only, so it looked strictly worse than the d6 fire bomb.
                    case ContextActionKnockdownTarget knockdown when subject == EffectSubject.Target:
                        Maneuvers.Add(new ManeuverEffect { Type = Kingmaker.RuleSystem.Rules.CombatManeuver.Trip, Action = knockdown, Knockdown = true });
                        m_Guards[knockdown] = guards;
                        break;
                    // ★ v0.3.21: a weapon attack made by the ability (ContextActionMeleeAttack.RunAction).
                    case ContextActionMeleeAttack melee when subject == EffectSubject.Target && MeleeAttack == null:
                        MeleeAttack = melee;
                        m_Guards[melee] = guards;
                        break;
                    case ContextActionDisarm disarm when subject == EffectSubject.Target:
                        Maneuvers.Add(new ManeuverEffect { Type = Kingmaker.RuleSystem.Rules.CombatManeuver.Disarm, Action = disarm });
                        m_Guards[disarm] = guards;
                        break;
                    case Demoralize demoralize when subject == EffectSubject.Target && demoralize.Buff != null:
                        Intimidation = demoralize;
                        TargetBuffs.Add(demoralize.Buff);
                        AddBuffGuards(demoralize.Buff, guards);
                        m_AllBuffs++;
                        break;
                    case ContextActionSpawnMonster spawn:
                        Summons = true;
                        if (spawn.Blueprint != null && !SummonedUnits.Contains(spawn.Blueprint)) SummonedUnits.Add(spawn.Blueprint);
                        if (spawn.Blueprint != null && !SpawnActions.Contains(spawn) && SpawnActions.Count < 8) SpawnActions.Add(spawn);
                        break;
                    case ContextActionSpawnAreaEffect spawnArea:
                        WalkAreaEffect(spawnArea.AreaEffect, visited, abilityDepth, subject, depth, guards, ExpectedRounds(spawnArea.DurationValue));
                        break;
                    case ContextActionDismissAreaEffect _:
                        if (Blueprint.CanTargetPoint) IsAreaDismiss = true;
                        break;
                    case ContextActionDispelMagic dispel:
                        Dispels = true;
                        m_Guards[dispel] = guards;
                        if (!DispelActions.Contains(dispel)) DispelActions.Add(dispel);
                        if (Fusion != null && !FusionDispelOrdinals.ContainsKey(dispel)) FusionDispelOrdinals[dispel] = fusionActionOrdinal;
                        // ★ v0.3.25 (potions): a dispel with no check removes what its filters take, always (RuleDispelMagic,
                        // CheckType.None): Lesser Restoration's fatigue, exhaustion and stat-penalty removals. A removal like
                        // any other: valued as a cleanse when the target has something it takes.
                        if (subject == EffectSubject.Target && TacticalEngine.IsAutomaticDispel(dispel))
                        {
                            RemovesBuffs = true;
                            RemovedDescriptors |= dispel.Descriptor.Value;
                            m_Removals.Add(dispel);
                        }
                        break;
                    case ContextActionHealStatDamage statHeal when subject == EffectSubject.Target:
                        m_Guards[statHeal] = guards;
                        if (!StatDamageHeals.Contains(statHeal)) StatDamageHeals.Add(statHeal);
                        break;
                    case ContextActionHealEnergyDrain drainHeal when subject == EffectSubject.Target:
                        m_Guards[drainHeal] = guards;
                        if (!EnergyDrainHeals.Contains(drainHeal)) EnergyDrainHeals.Add(drainHeal);
                        break;
                    case ContextActionBreathOfLife breath when subject == EffectSubject.Target && Blueprint.GetComponent<
                        Kingmaker.UnitLogic.Abilities.Components.TargetCheckers.AbilityTargetBreathOfLife>() != null:
                        if (LastBreath == null) LastBreath = breath;
                        m_Guards[breath] = guards;
                        break;
                    case ContextActionResurrect resurrect when subject == EffectSubject.Target:
                        if (ResurrectAction == null) ResurrectAction = resurrect;
                        m_Guards[resurrect] = guards;
                        break;
                    // ★ v0.3.19 (class audit B2): lengthens a buff the target already has (Witch Cackle and Chant: one
                    // more round of each of the witch's active hexes). Read as nothing before: never cast.
                    case ContextActionReduceBuffDuration extend when extend.Increase && extend.TargetBuff != null && subject == EffectSubject.Target:
                        if (!Extensions.Any(e => e.Key == extend.TargetBuff))
                            Extensions.Add(new KeyValuePair<BlueprintBuff, ContextDurationValue>(extend.TargetBuff, extend.DurationValue));
                        break;
                    case ContextActionEnchantWornItem enchant when subject != EffectSubject.Other:
                        m_Enchantments.Add(new KeyValuePair<ContextActionEnchantWornItem, bool>(
                            enchant, toCaster || enchant.ToCaster || subject == EffectSubject.Caster));
                        // ★ v0.3.21: the main hand's weapon (the off hand's is not what the AI attacks with first).
                        if (enchant.Slot == Kingmaker.UI.GenericSlot.EquipSlotBase.SlotType.PrimaryHand && enchant.Enchantment != null)
                            WeaponEnchants.Add(new WeaponEnchantEffect
                            {
                                Enchantments = new[] { enchant.Enchantment }, OnCaster = toCaster || enchant.ToCaster || subject == EffectSubject.Caster,
                                Duration = enchant.DurationValue, Permanent = enchant.Permanent
                            });
                        break;
                    // ★ v0.3.21: EnhanceWeapon.RunAction - Magic Fang enchants natural weapons and the empty hand, Magic
                    // Weapon the weapon in the main hand (or, for the off-hand version, a two-handed one there).
                    case EnhanceWeapon enhance when subject != EffectSubject.Other && enhance.Enchantment.Length > 0 && enhance.Enchantment.All(e => e != null):
                        WeaponEnchants.Add(new WeaponEnchantEffect
                        {
                            Enchantments = enhance.Enchantment.ToArray(), Greater = enhance.Greater, EnchantLevel = enhance.EnchantLevel,
                            Natural = enhance.EnchantmentType == EnhanceWeapon.EnchantmentApplyType.MagicFang,
                            OffHand = enhance.EnchantmentType == EnhanceWeapon.EnchantmentApplyType.MagicWeapon && enhance.UseSecondaryHand,
                            OnCaster = toCaster || subject == EffectSubject.Caster, Duration = enhance.DurationValue
                        });
                        break;
                    // ★ v1.0.4 (author request): Divine Weapon Bond, Arcane Pool, Spirit Weapon, Sacred Weapon and Armor.
                    case ContextActionWeaponEnchantPool _:
                    case ContextActionShieldWeaponEnchantPool _:
                    case ContextActionArmorEnchantPool _:
                    case ContextActionShieldArmorEnchantPool _:
                        BondPool.Add(BondPools, action);
                        break;
                    case ContextActionRemoveBuff remove:
                        RemovesBuffs = true;
                        // ★ v0.3.24 (Psionics): a buff taken off the caster itself, whatever the ability is aimed at
                        // (TacticalEngine.HeldStates: spending a state such as psionic focus).
                        if (remove.Buff != null && (remove.ToCaster || toCaster))
                        {
                            if (!CasterRemovedBuffs.Contains(remove.Buff)) CasterRemovedBuffs.Add(remove.Buff);
                            m_CasterRemovals.Add(new KeyValuePair<BlueprintBuff, EffectGuard[]>(remove.Buff, guards));
                        }
                        if (!remove.ToCaster && subject == EffectSubject.Target && remove.Buff != null)
                        {
                            RemovedBuffs.Add(remove.Buff);
                            m_Removals.Add(remove);
                            m_Guards[remove] = guards;
                        }
                        break;
                    case ContextActionRemoveBuffsByDescriptor removeByDescriptor:
                        RemovesBuffs = true;
                        if (subject == EffectSubject.Target)
                        {
                            RemovedDescriptors |= removeByDescriptor.SpellDescriptor.Value;
                            m_Removals.Add(removeByDescriptor);
                            m_Guards[removeByDescriptor] = guards;
                        }
                        break;
                    case ContextActionSavingThrow save:
                        if (save.Type != SavingThrowType.Unknown && Save == SavingThrowType.Unknown) Save = save.Type;
                        break;
                    case ContextActionConditionalSaved _:
                        HalfOnSave = HalfOnSave || DealsDamage;
                        break;
                    case ContextActionRandomize random when !m_InArea && subject == EffectSubject.Target:
                        ScanRandomPermanentAfflictions(random, toCaster, depth, guards);
                        break;
                }

                // ★ v0.3.18 (AA-1): the game's own enchant actions only (ContextActionEnchantWornItem, the weapon / armour /
                // shield enchant pools). Any type name with "Enchant" matched Mystical Mayhem's Enchant Item and counted
                // Tabletop Tweaks' Mage's Disjunction as an enchantment before its dispel.
                var actionType = action.GetType();
                string typeName = actionType.Name;
                if ((typeName.Contains("Enchant") || typeName.Contains("EnhanceWeapon")) &&
                    (actionType.Namespace ?? "").StartsWith("Kingmaker"))
                    Enchants = true;

                // ★ v0.3.18 (review): what a maneuver or a Demoralize does on success happens only then, and its failure
                // list only on a failure: counted as an unknown outcome, the failure list not at all. They were walked
                // as unconditional children - both lists for everyone - and Demoralize's Trickster list (run only for a
                // caster with that feature) for every caster.
                switch (action)
                {
                    case ContextActionCombatManeuver m:
                        Walk(m.OnSuccess?.Actions, visited, abilityDepth, subject, depth + 1, WithRoll(guards));
                        continue;
                    case ContextActionCombatManeuverCustom mc:
                        Walk(mc.Success?.Actions, visited, abilityDepth, subject, depth + 1, WithRoll(guards));
                        continue;
                    case Demoralize _:
                        continue;
                    // ★ v0.3.18 (review): full damage on a failed save and less on a passed one are one damage, not two
                    // added together: the failed branch is walked, and the passed one only stands for "half on a save".
                    case ContextActionConditionalSaved saved when HasDirectDamage(saved.Failed) && HasDirectDamage(saved.Succeed):
                        m_SaveDepth++;   // ★ periodic damage on ordinary spells: an application here depends on the save
                        try
                        {
                            if (Fusion != null)
                            {
                                Walk(saved.Failed?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                                Walk(saved.Succeed?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                                continue;
                            }
                            Walk(saved.Failed?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                        }
                        finally { m_SaveDepth--; }
                        HalfOnSave = true;
                        continue;
                }

                // ★ Fusion coverage C2: a fused cast's recast on random enemies (InspectFusionPaths) is neither credited nor
                // read as the target's: the fused profile skips it whole.
                if (Fusion != null && action is ContextActionOnRandomTargetsAround recast && IsEnemyOnlyRecast(recast)) continue;

                var childSubject = ChildSubject(subject, action);
                bool savedBranches = action is ContextActionConditionalSaved;
                if (savedBranches) m_SaveDepth++;   // ★ periodic damage on ordinary spells: its branches depend on the save
                try
                {
                    foreach (var child in ChildActionLists(action))
                        Walk(child, visited, abilityDepth, childSubject, depth + 1, guards);
                }
                finally { if (savedBranches) m_SaveDepth--; }

                foreach (var referenced in ReferencedAbilities(action))
                    AnalyzeAbility(referenced, visited, abilityDepth + 1, childSubject);
            }
        }

        /// <summary>
        /// ★ v0.3.7: the effects of a spawned area live in its components, not in action fields: AbilityAreaEffectRunAction
        /// (UnitEnter / Round / UnitMove action lists) and AbilityAreaEffectBuff (a buff while inside). Without this, Grease,
        /// Web, Stinking Cloud and the like were "unverifiable" and never counted as control.
        /// </summary>
        private void WalkAreaEffect(BlueprintAbilityAreaEffect area, HashSet<BlueprintAbility> visited, int abilityDepth,
                                    EffectSubject subject, int depth, EffectGuard[] guards, float areaRounds = -1f)
        {
            // ★ v1.0.4 choices2: an area the game cannot build a shape for holds nobody (Corrosive Bomb): the spell does nothing by it.
            if (area == null || subject != EffectSubject.Target || !AreaEntry.CanHoldUnits(area) || !m_VisitedAreas.Add(area)) return;
            bool wasInArea = m_InArea;
            m_InArea = true;
            int partsBefore = EffectParts;
            try
            {
                // Size is a radius only for a cylinder; a wall's Size is its length (about half of it reaches either
                // way from the aim point); "all area" has no usable size. The ability's own AoERadius wins (Analyze).
                float radius = area.Shape == AreaEffectShape.Cylinder ? area.Size.Meters
                             : area.Shape == AreaEffectShape.Wall ? area.Size.Meters / 2f : 0f;
                m_AreaRadius = Math.Max(m_AreaRadius, radius);
                // ★ v0.6.0 review6 (items2 playtest): a drifting area (Cloudkill) - MovingAreaRules.
                float moves = 0f;
                var movement = area.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectMovement>();
                if (movement != null && movement.DistancePerRound.Meters > 0f)
                {
                    moves = movement.DistancePerRound.Meters;
                    AreaMetersPerRound = Math.Max(AreaMetersPerRound, moves);
                }
                m_AreaHitsAllies |= area.CanTargetAllies;
                m_AreaHitsEnemies |= area.CanTargetEnemies;

                foreach (var run in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction>())
                {
                    // A unit standing in the area takes the per-round effect; the on-enter effect is usually the same
                    // damage for whoever walks in, so it is not counted on top of it. Damage on moving inside (Spike
                    // Growth) depends on the target choosing to move: not counted.
                    // ★ v0.3.12: UnitExit is deliberately not walked. Exit lists usually undo the enter effect (remove
                    // the area's buff); walked like the others, those removals would make the spell look like a cleanse
                    // or a toggle (RemovesAnything / IsToggle).
                    int before = Damage.Count;
                    Walk(run.UnitEnter?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                    int afterEnter = Damage.Count;
                    Walk(run.Round?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                    if (Damage.Count > afterEnter && afterEnter > before)
                        Damage.RemoveRange(before, afterEnter - before);
                    int beforeMove = Damage.Count;
                    Walk(run.UnitMove?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                    if (Damage.Count > beforeMove)
                        Damage.RemoveRange(beforeMove, Damage.Count - beforeMove);
                }
                // ★ v0.3.21 (verification audit): Create Pit, Acid Pit, Hungry Pit, Spiked Pit (AreaEffectPit): a Reflex save
                // avoids the fall (UnitInPitController.ReflexCheck); the fall's damage and, for some, damage each round.
                var pit = area.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AreaEffectPit>();
                if (pit != null)
                {
                    Pit = pit;
                    if (Save == SavingThrowType.Unknown) Save = SavingThrowType.Reflex;
                    Walk(pit.OnFallAction?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                    Walk(pit.EveryRoundAction?.Actions, visited, abilityDepth, subject, depth + 1, guards);
                }
                foreach (var areaBuff in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff>())
                {
                    var buff = areaBuff.Buff;
                    if (buff == null) continue;
                    TargetBuffs.Add(buff);
                    var buffGuards = With(guards, areaBuff.Condition, true, false);
                    AddBuffGuards(buff, buffGuards);
                    AreaBuffs.Add(new AreaBuffApplication
                    {
                        Buff = buff,
                        Guards = buffGuards,
                        DurationRounds = areaRounds,
                        PeriodicDamageOnly = CombatMath.IsPeriodicDamageCarrier(buff),
                        Radius = radius,
                        MetersPerRound = moves
                    });
                    m_AllBuffs++;
                }
            }
            catch (Exception ex)
            {
                Main.Log($"[Profile] {Blueprint.name} ({Blueprint.AssetGuid}): area effect {area.name} error {ex.GetType().Name}: {ex.Message}");   // ★ v0.3.12
            }
            finally
            {
                m_InArea = wasInArea;
                if (!wasInArea) m_AreaParts += Math.Max(0, EffectParts - partsBefore);
            }
        }

        /// <summary>★ v1.0.3 review5: the parts read so far of what the ability does to its targets.</summary>
        private int EffectParts => Damage.Count + TargetBuffs.Count + Heals.Count + Maneuvers.Count + RandomizedOutcomes.Count +
                                   m_Removals.Count;
        private int m_AreaParts;

        /// <summary>★ v1.0.3 review5: everything it does to its targets is done by the area it leaves (Create Pit, Grease, Web,
        /// Cloudkill; not Ice Storm, which strikes first): a creature the area does not take in is not affected at all.</summary>
        public bool OnlyThroughArea { get; private set; }

        /// <summary>Actions that run their children on someone other than the current subject.</summary>
        private static EffectSubject ChildSubject(EffectSubject subject, GameAction action)
        {
            switch (action)
            {
                case ContextActionOnContextCaster _:
                    return EffectSubject.Caster;
                case ContextActionSpawnMonster _:
                    return EffectSubject.Summoned;
                case ContextActionOnOwner _:
                case ContextActionPartyMembers _:
                case ContextActionsOnPet _:
                case ContextActionOnRandomTargetsAround _:
                case ContextActionOnSwarmTargets _:
                case ContextActionOnRandomAreaTarget _:
                    return EffectSubject.Other;
                default:
                    return subject;
            }
        }

        /// <summary>★ v0.3.18 (review): the effect runs only when a roll the cast makes succeeds (a combat maneuver, an
        /// Intimidate check): not known before the cast (Unknown), never unconditional.</summary>
        private static bool HasDirectDamage(ActionList list) =>
            list?.Actions != null && list.Actions.Any(a => a is ContextActionDealDamage);

        private static EffectGuard[] WithRoll(EffectGuard[] guards)
        {
            var result = new EffectGuard[guards.Length + 1];
            guards.CopyTo(result, 0);
            result[guards.Length] = new EffectGuard { Checker = null, Branch = true };
            return result;
        }

        private static EffectGuard[] With(EffectGuard[] guards, ConditionsChecker checker, bool branch, bool onCaster, int readOrdinal = 0,
                                          int sourceOrdinal = 0)
        {
            if (checker == null) return guards;
            var result = new EffectGuard[guards.Length + 1];
            guards.CopyTo(result, 0);
            result[guards.Length] = new EffectGuard { Checker = checker, Branch = branch, OnCaster = onCaster, ReadOrdinal = readOrdinal,
                                                      SourceOrdinal = sourceOrdinal };
            return result;
        }

        /// <summary>
        /// ★ v0.3.6: the buff removes itself after one use: RemoveBuffOnAttack, or ModifyD20 with DispellOnRerollFinished
        /// (Perfect Strike: "roll twice" once, then gone). v0.3.5 missed the latter and kept Perfect Strike up after fights.
        /// </summary>
        private void CountSpent(BlueprintBuff buff)
        {
            if (IsSpentByUse(buff)) m_SpentByAttackBuffs++;
            if (IsSpentByUse(buff) || IsSpentByRoll(buff)) m_SpentByRollBuffs++;
            if (IsSpentByCast(buff)) m_SpentByCastBuffs++;
            if (IsSpentByWeaponHit(buff)) m_SpentByWeaponHitBuffs++;
        }

        /// <summary>
        /// ★ v0.3.23 (bombs task): removed by its owner's next weapon attack (AddInitiatorAttackWithWeaponTrigger running
        /// ContextActionRemoveSelf: the game fires it on RuleAttackWithWeapon only - a weapon attack, a kinetic archer blast;
        /// never a bomb or a spell's own attack roll).
        /// </summary>
        private static bool IsSpentByWeaponHit(BlueprintBuff buff)
        {
            try { return buff.GetComponents<AddInitiatorAttackWithWeaponTrigger>().Any(t => RemovesSelf(t.Action, buff)); }
            catch { return false; }
        }

        /// <summary>★ v0.3.19 (test9): the list removes the buff that runs it (directly or in a branch).</summary>
        /// <remarks>★ v0.3.19 (test11): by ContextActionRemoveSelf or by naming it (ContextActionRemoveBuff of
        /// <paramref name="owner"/>): Guidance's triggers remove GuidanceBuff by name (Spells/Level0/GuidanceBuff), so the
        /// test9 rule never saw it.</remarks>
        private static bool RemovesSelf(ActionList list, BlueprintBuff owner, int depth = 0)
        {
            if (list?.Actions == null || depth > 3) return false;
            foreach (var action in list.Actions)
            {
                if (action is ContextActionRemoveSelf) return true;
                if (owner != null && action is ContextActionRemoveBuff rb && rb.Buff == owner) return true;
                if (action is Conditional c && (RemovesSelf(c.IfTrue, owner, depth + 1) || RemovesSelf(c.IfFalse, owner, depth + 1))) return true;
            }
            return false;
        }

        /// <summary>★ v0.3.19 (test9): gone after its owner's next d20 roll of some kind (see <see cref="BuffsSpentByRoll"/>).</summary>
        internal static bool IsSpentByRoll(BlueprintBuff buff)
        {
            try
            {
                if (buff?.ComponentsArray == null) return false;
                foreach (var c in buff.ComponentsArray)
                {
                    switch (c)
                    {
                        case AddInitiatorAttackRollTrigger t when RemovesSelf(t.Action, buff): return true;
                        case AddInitiatorSavingThrowTrigger t when RemovesSelf(t.Action, buff): return true;
                        case AddInitiatorSkillRollTrigger t when RemovesSelf(t.Action, buff): return true;
                        case AddInitiatorPartySkillRollTrigger t when RemovesSelf(t.Action, buff): return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>★ v0.3.19 (test9): gone when its owner next casts (see <see cref="BuffsSpentByCast"/>).</summary>
        internal static bool IsSpentByCast(BlueprintBuff buff)
        {
            try
            {
                return buff?.ComponentsArray != null &&
                       (buff.ComponentsArray.OfType<AddAbilityUseTrigger>().Any(t => RemovesSelf(t.Action, buff)) ||
                        // ★ v0.3.21 (gaps): metamagic for the next spell, removed when that spell is cast (Magus arcana,
                        // Universalist school powers: MetamagicOnNextSpell.OnEventAboutToTrigger(RuleCastSpell)).
                        buff.ComponentsArray.OfType<MetamagicOnNextSpell>().Any(m => !m.DoNotRemove));
            }
            catch
            {
                return false;
            }
        }

        private static bool IsSpentByUse(BlueprintBuff buff)
        {
            try
            {
                if (buff.GetComponent<RemoveBuffOnAttack>() != null) return true;
                // ★ v0.3.19 (test9): the same, by a weapon-attack trigger that removes the buff.
                if (buff.GetComponents<AddInitiatorAttackWithWeaponTrigger>().Any(t => RemovesSelf(t.Action, buff))) return true;
                return buff.GetComponents<ModifyD20>().Any(c => c.DispellOnRerollFinished);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>A day or longer (or about a day in hours): a "used today" marker rather than a combat buff.</summary>
        private static bool LastsADay(ContextActionApplyBuff apply)
        {
            try
            {
                if (apply.Permanent || apply.SameDuration || apply.DurationValue == null) return false;
                var d = apply.DurationValue;
                if (d.Rate == DurationRate.Days) return true;
                return d.Rate == DurationRate.Hours && d.BonusValue != null && d.BonusValue.IsValueSimple && d.BonusValue.Value >= 20;
            }
            catch
            {
                return false;
            }
        }

        internal sealed class BuffApplication
        {
            internal ContextActionApplyBuff Action;
            internal int SourceOrdinal;
            internal int ActionOrdinal;
            internal UnitCondition[] Conditions;
            internal ControlStrength DescriptorStrength;
            internal CCType DescriptorControl;
            internal ControlStrength FixedControl;
            internal bool PeriodicDamageOnly;
            /// <summary>★ Applied in a branch of a saving throw (ContextActionConditionalSaved): an ordinary spell's damage over
            /// time is priced only when it does not depend on the save; a fused cast reads its save path instead.</summary>
            internal bool UnderSave;
            public BlueprintBuff Buff;
            public EffectGuard[] Guards;
            /// <summary>Expected rounds, or a negative value when the duration depends on values only the cast knows.</summary>
            public float Rounds;
            /// <summary>★ v0.3.18 (AA-4): Extend doubles it (ContextDurationValue.IsExtendable).</summary>
            public bool Extendable;
            internal EffectApplies Applies(AbilityData ability, UnitEntityData target) => Evaluate(Guards, ability, target);
        }

        internal sealed class AreaBuffApplication
        {
            internal BlueprintBuff Buff;
            internal EffectGuard[] Guards;
            internal float DurationRounds;
            internal bool PeriodicDamageOnly;
            /// <summary>★ v0.6.0 review6: the spawning area's radius and, when it drifts (AbilityAreaEffectMovement), its speed.</summary>
            internal float Radius;
            internal float MetersPerRound;
            internal EffectApplies Applies(AbilityData ability, UnitEntityData target) => Evaluate(Guards, ability, target);
        }

        internal sealed class RandomizedBranch
        {
            internal int Weight;
            internal List<BlueprintBuff> Buffs;
            internal float Rounds;
        }

        internal sealed class RandomizedOutcomeGroup
        {
            internal ContextActionRandomize Action;
            internal EffectGuard[] Guards;
            internal bool UnderSave;
            internal List<RandomizedBranch> Branches;
        }

        private bool CanReachOtherTargets =>
            Blueprint.CanTargetEnemies || Blueprint.CanTargetPoint || ForgedEffects.EffectOf(Blueprint).GetComponent<AbilityTargetsAround>() != null;

        internal readonly List<AreaBuffApplication> AreaBuffs = new List<AreaBuffApplication>();
        internal readonly List<RandomizedOutcomeGroup> RandomizedOutcomes = new List<RandomizedOutcomeGroup>();

        private Dictionary<GameAction, float> m_RandomShares;

        /// <summary>The chance that <paramref name="action"/> is the one a random pick runs (1 for everything else).</summary>
        internal float RandomShare(GameAction action) => m_RandomShares != null && m_RandomShares.TryGetValue(action, out float share) ? share : 1f;

        /// <summary>The damage of a random pick whose every branch is one damage action, with its chance; null for any other.</summary>
        private static List<KeyValuePair<ContextActionDealDamage, float>> RandomDamage(ContextActionRandomize random)
        {
            if (!(RandomBranches?.GetValue(random) is Array branches) || branches.Length < 2 || BranchAction == null || BranchWeight == null) return null;
            var hits = new List<KeyValuePair<ContextActionDealDamage, float>>(branches.Length);
            float total = 0f;
            foreach (var branch in branches)
            {
                if (branch == null || !(BranchWeight.GetValue(branch) is int weight) || weight < 0 ||
                    !(BranchAction.GetValue(branch) is ActionList list) || list.Actions?.Length != 1 ||
                    !(list.Actions[0] is ContextActionDealDamage deal)) return null;
                hits.Add(new KeyValuePair<ContextActionDealDamage, float>(deal, weight));
                total += weight;
            }
            for (int i = 0; i < hits.Count; i++)
                hits[i] = new KeyValuePair<ContextActionDealDamage, float>(hits[i].Key, total > 0f ? hits[i].Value / total : 1f / hits.Count);
            return hits;
        }

        private static bool TryReadRandomizedGroup(ContextActionRandomize rand, EffectGuard[] guards, bool underSave,
                                                   out RandomizedOutcomeGroup group)
        {
            group = null;
            if (rand == null || rand.CalculateSeed ||
                !(RandomBranches?.GetValue(rand) is Array rawBranches) || rawBranches.Length < 2 ||
                BranchAction == null || BranchWeight == null)
                return false;

            var branches = new List<RandomizedBranch>(rawBranches.Length);
            bool anyHarmful = false;
            foreach (var raw in rawBranches)
            {
                if (raw == null || !(BranchWeight.GetValue(raw) is int weight) || weight < 0) return false;
                var list = BranchAction.GetValue(raw) as ActionList;
                var buffs = new List<BlueprintBuff>();
                float rounds = -1f;
                foreach (var a in list?.Actions ?? Array.Empty<GameAction>())
                {
                    if (a == null || a is ContextActionSpawnFx) continue;
                    if (a is ContextActionApplyBuff apply && !apply.ToCaster && apply.Buff != null)
                    {
                        buffs.Add(apply.Buff);
                        float r = ExpectedRounds(apply);
                        if (r > rounds) rounds = r;
                        if (IsHarmfulBuff(apply.Buff) || BuffHasAttackNearestOnly(apply.Buff)) anyHarmful = true;
                        continue;
                    }
                    return false;
                }
                branches.Add(new RandomizedBranch { Weight = weight, Buffs = buffs, Rounds = rounds });
            }
            if (!anyHarmful) return false;
            group = new RandomizedOutcomeGroup
            {
                Action = rand,
                Guards = guards,
                UnderSave = underSave,
                Branches = branches
            };
            return true;
        }

        private readonly List<BuffApplication> m_BuffApplications = new List<BuffApplication>();
        /// <summary>The profile walk's depth inside saving-throw branches (BuffApplication.UnderSave).</summary>
        private int m_SaveDepth;
        internal IReadOnlyList<BuffApplication> BuffApplications => m_BuffApplications;
        private readonly Dictionary<BlueprintBuff, ContextActionApplyBuff> m_Applications = new Dictionary<BlueprintBuff, ContextActionApplyBuff>();

        /// <summary>★ v0.3.19 (test11): the action that applies <paramref name="buff"/> (the first one), or null.</summary>
        public ContextActionApplyBuff ApplicationOf(BlueprintBuff buff) =>
            buff != null && m_Applications.TryGetValue(buff, out var a) ? a : null;

        /// <summary>
        /// ★ v0.3.15: expected duration of a buff application in rounds: fixed dice and bonus, any rate. A duration by
        /// caster level or another computed value is unknown (negative), except minutes or longer, which outlast a fight.
        /// </summary>
        internal static float ExpectedRounds(ContextActionApplyBuff apply)
        {
            try
            {
                if (apply.Permanent) return 100f;
                if (apply.SameDuration) return -1f;
                if (apply.UseDurationSeconds) return Math.Max(1f, apply.DurationSeconds / 6f);
                return ExpectedRounds(apply.DurationValue);
            }
            catch
            {
                return -1f;
            }
        }

        internal static float ExpectedRounds(ContextDurationValue d)
        {
            try
            {
                if (d == null) return -1f;
                float perRate = d.Rate == DurationRate.Rounds ? 1f : d.Rate == DurationRate.Minutes ? 10f :
                                d.Rate == DurationRate.TenMinutes ? 100f : 600f;
                bool simple = (d.BonusValue == null || d.BonusValue.IsValueSimple) &&
                              (d.DiceType <= DiceType.One || d.DiceCountValue == null || d.DiceCountValue.IsValueSimple);
                if (!simple) return d.Rate == DurationRate.Rounds ? -1f : 10f;
                float dice = d.DiceType <= DiceType.Zero ? 0f
                           : (d.DiceCountValue?.Value ?? 0) * ((int)d.DiceType + 1) / 2f;
                float rounds = (dice + (d.BonusValue?.Value ?? 0)) * perRate;
                return rounds > 0f ? rounds : -1f;
            }
            catch
            {
                return -1f;
            }
        }

        /// <summary>
        /// ★ v0.3.15: how many rounds this ability's effects on <paramref name="target"/> are expected to last, from the
        /// branch that applies to that target; negative when unknown. Color Spray on a 5 HD Cultist Champion stuns for one
        /// round, not the three the control value assumed (Orvath cast it there five times).
        /// </summary>
        public float EffectRoundsOn(AbilityData ability, UnitEntityData target) => EffectRoundsOn(ability, target, null);

        // A shared-budget forecast has already read the native guards under this aim's remaining budget.
        // Reuse that result for the dependent application instead of reconstructing a full-pool target context.
        internal float EffectRoundsOn(AbilityData ability, UnitEntityData target,
            Func<BlueprintBuff, EffectApplies?> forecastApplicability)
        {
            // ★ v0.3.18 (AA-4): Demoralize lasts by the check's result.
            if (Intimidation != null && target != null && ability?.Caster?.Unit != null)
            {
                CombatMath.IntimidateOdds(ability.Caster.Unit, target, Intimidation, out _, out float rounds);
                return rounds;
            }
            if (m_BuffApplications.Count == 0 || target == null) return -1f;
            // ★ v0.3.18 (AA-4): Extend metamagic doubles an extendable duration (ContextDurationValue.Calculate).
            bool extended = false;
            try { extended = ability != null && ability.HasMetamagic(Metamagic.Extend); } catch { }
            float sure = -1f, maybe = float.MaxValue;
            foreach (var a in m_BuffApplications)
            {
                if (a.Rounds <= 0f) continue;
                var applies = forecastApplicability?.Invoke(a.Buff) ?? Evaluate(a.Guards, ability, target);
                if (applies == EffectApplies.No) continue;
                float rounds = extended && a.Extendable ? a.Rounds * 2f : a.Rounds;
                if (applies == EffectApplies.Unknown) maybe = Math.Min(maybe, rounds);
                else sure = Math.Max(sure, rounds);
            }
            if (sure > 0f) return sure;
            return maybe < float.MaxValue ? maybe : -1f;
        }

        /// <summary>Lasts at most one round (SameDuration copies a parent duration we cannot see: not short).</summary>
        private static bool LastsOneRound(ContextActionApplyBuff apply)
        {
            try
            {
                if (apply.Permanent || apply.SameDuration) return false;
                if (apply.UseDurationSeconds) return apply.DurationSeconds <= 6.01f;
                var d = apply.DurationValue;
                if (d == null || (int)d.Rate > 0) return false;
                bool noDice = d.DiceType == Kingmaker.RuleSystem.DiceType.Zero || (d.DiceCountValue?.IsValueSimple == true && d.DiceCountValue.Value == 0);
                return noDice && d.BonusValue != null && d.BonusValue.IsValueSimple && d.BonusValue.Value <= 1;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region Per-target evaluation

        /// <summary>
        /// Conditions that only read facts of the target/caster (no dice, no area or encounter state), so evaluating
        /// them outside the real cast is safe. Anything else makes the branch "Unknown" (counted, as in v0.3.0).
        /// </summary>
        private static readonly HashSet<Type> SafeConditions = new HashSet<Type>
        {
            typeof(ContextConditionHasFact), typeof(ContextConditionHasBuff), typeof(ContextConditionHasBuffFromCaster),
            typeof(ContextConditionHasBuffWithDescriptor), typeof(ContextConditionAlignment), typeof(ContextConditionCasterHasFact),
            typeof(ContextConditionIsAlly), typeof(ContextConditionIsEnemy), typeof(ContextConditionIsCaster),
            typeof(ContextConditionTargetIsYourself), typeof(ContextConditionAlive), typeof(ContextConditionIsUnconscious),
            typeof(ContextConditionIsHelpless), typeof(ContextConditionIsPartyMember), typeof(ContextConditionCharacterClass),
            typeof(ContextConditionSize), typeof(ContextConditionIsAnimalCompanion), typeof(ContextConditionIsPetDead),
            // ★ v0.3.18 (AA-1): more of the game's conditions whose check only reads the target or caster (each checked
            // in the decompiled game for side effects): HP share, flanked / flat-footed / engaged, equipment, buffs by
            // school, rank or uniqueness, stats, caster kind, blueprint, sight, main target, distance, combat state.
            // Spirit Weapon Enchantment's weapon check was "not evaluated - both branches counted" in every log.
            // Favored Enemy is left out: its check creates a part on the caster.
            typeof(ContextConditionCompareTargetHP), typeof(ContextConditionCompareCasterHP), typeof(ContextConditionIsFlanked),
            typeof(ContextConditionIsFlatFooted), typeof(ContextConditionTargetIsEngaged), typeof(ContextConditionIsWeaponEquipped),
            typeof(ContextConditionIsShieldEquipped), typeof(ContextConditionIsTwoHandedEquipped),
            typeof(ContextConditionCasterHasTwoWeapons), typeof(ContextConditionCasterWeaponInTwoHands),
            typeof(ContextConditionCasterHasBuffWithDescriptor), typeof(ContextConditionHasBuffWithSpellSchool),
            typeof(ContextConditionHasUniqueBuff), typeof(ContextConditionStatValue), typeof(ContextConditionTargetIsArcaneCaster),
            typeof(ContextConditionTargetIsDivineCaster), typeof(ContextConditionTargetIsBlueprint),
            typeof(ContextConditionTargetCanSeeInvisible), typeof(ContextConditionIsMainTarget),
            typeof(ContextConditionDistanceToTarget), typeof(ContextConditionIsInCombat), typeof(ContextConditionBuffRank),
            typeof(ContextConditionHasBuffImmunityWithDescriptor), typeof(ContextConditionHasTouchSpellCharge),
            typeof(ContextConditionGender), typeof(ContextConditionIsMainCharacter),
            // ★ v0.3.30 shifter1 playtest: Griffon Shape chooses its real form with a campaign flag. Native
            // FlagUnlocked.CheckCondition only reads IsUnlocked/Value (ContainsKey/TryGetValue); it does not
            // unlock flags or run actions. Retain the native specified-value/blacklist/Not semantics and live
            // per-frame condition cache. Exact type only: mod subclasses are not implicitly safe.
            typeof(Kingmaker.Designers.EventConditionActionSystem.Conditions.FlagUnlocked),
            // ★ v1.0.3 review5: the game's difficulty setting (Vrock spores, Raise Dead), read only.
            typeof(ContextConditionDifficultyHigherThan),
            typeof(ForgedDominates)   // ★ mod compatibility: reads faction, combat state and levels only
        };

        /// <summary>★ v1.0.3 (mods): other mods' conditions whose check only reads the target or the caster, by full name.</summary>
        private static readonly HashSet<string> SafeModConditions = new HashSet<string>(StringComparer.Ordinal)
        {
            "IsekaiMod.Components.ContextConditionCasterLevel", "IsekaiMod.Components.ContextConditionImmuneToDeathEffect",
            "IsekaiMod.Components.ContextConditionImmuneToPoison", "IsekaiMod.Components.ContextConditionIsPartyAuraTarget",
            "ExpandedContent.Tweaks.Components.ContextConditionIsPetOwner"
        };

        /// <summary>
        /// ★ v0.3.8: also "hit dice at most N" (Sleep, Daze, Color Spray). ★ v0.3.17: also with AddSharedValue (the limit
        /// plus a value the ability computes, e.g. Sleep): evaluated with that value's range (<see cref="WithSharedValues"/>).
        /// Counted for every target before, Sleep was cast on enemies over its limit again and again (log 06aebf2d).
        /// </summary>
        private static bool IsSafe(Condition c) =>
            c == null || SafeConditions.Contains(c.GetType()) || SafeModConditions.Contains(c.GetType().FullName) || c is ContextConditionHitDice ||
            c is Kingmaker.Designers.EventConditionActionSystem.Conditions.OrAndLogic group && IsSafeGroup(group);

        /// <summary>
        /// ★ v1.0.3 review5: also "the ability's own shared value is at least N" (Lay On Hands, the healing hexes, Magic Fang,
        /// Greater) at the top level, when the ability works that value out itself (ContextCalculateSharedValue): evaluated with
        /// the value's range, as the Hit Dice limits are. A value only the running cast would write stays unread.
        /// </summary>
        private static bool IsReadableFor(Condition c, AbilityData ability) =>
            IsSafe(c) || c is ContextConditionSharedValueHigher shared && ability?.Blueprint?.GetComponents<ContextCalculateSharedValue>()
                                                                                ?.Any(v => v.ValueType == shared.SharedValue) == true;

        /// <summary>
        /// ★ v0.3.22 (fixes2 logs): a nested group (OrAndLogic) only checks its own conditions (the decompiled game:
        /// CheckCondition is ConditionsChecker.Check()), so it is safe when everything inside is. Holy Water's "undead or
        /// evil outsider" is one: unread, both branches were counted, and Lann threw it at a Medium Earth Elemental for
        /// nothing (5.9). Hit Dice limits stay top-level only: their shared values are set there (WithSharedValues).
        /// </summary>
        private static bool IsSafeGroup(Kingmaker.Designers.EventConditionActionSystem.Conditions.OrAndLogic group)
        {
            var inner = group.ConditionsChecker?.Conditions;
            return inner != null && inner.All(c => !(c is ContextConditionHitDice) && IsSafe(c));
        }

        /// <summary>★ v1.0.6: "has a buff this area gave" reads the area the caller set up (CombatMath.AuraDanger); without one
        /// the game's check reports an error.</summary>
        private static bool IsSafeInArea(Condition c) =>
            c is ContextConditionHasBuffFromThisAreaEffect &&
            ContextData<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AreaEffectContextData>.Current?.Entity != null;

        /// <summary>Read the same allowlisted native conditions under an existing effect context; never execute actions.</summary>
        internal static bool TryReadConditions(ConditionsChecker checker, MechanicsContext context,
                                               UnitEntityData target, out bool result)
        {
            result = false;
            if (checker == null || context == null || target == null ||
                !(checker.Conditions ?? Array.Empty<Condition>()).All(c => IsSafe(c) || IsSafeInArea(c))) return false;
            try
            {
                using (context.GetDataScope(new TargetWrapper(target))) result = checker.Check();
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.3.17: the range of a shared value as the ability's own ContextCalculateSharedValue defines it (dice count
        /// and bonus from the context, without rolling): lowest, average and highest. No component: 0, as in the game.
        /// </summary>
        internal static void SharedValueRange(AbilityData ability, MechanicsContext context, AbilitySharedValue type,
                                             out int min, out int avg, out int max)
        {
            min = avg = max = 0;
            var source = ability?.Blueprint?.GetComponents<ContextCalculateSharedValue>()?.LastOrDefault(c => c.ValueType == type);
            if (source?.Value == null) return;
            int count = source.Value.DiceCountValue?.Calculate(context) ?? 0;
            int bonus = source.Value.BonusValue?.Calculate(context) ?? 0;
            int sides = source.Value.DiceType.Sides();
            min = (int)((count * Math.Min(1, sides) + bonus) * source.Modifier);
            max = (int)((count * sides + bonus) * source.Modifier);
            avg = (int)Math.Round((count * (sides + 1) / 2.0 * (sides > 0 ? 1 : 0) + bonus) * source.Modifier);
        }

        /// <summary>
        /// ★ v0.3.17: evaluates the checker; shared values its Hit Dice conditions add are set in this throwaway context to
        /// their lowest and highest: the same answer both ways is the answer, otherwise the answer at the average.
        /// </summary>
        private static bool WithSharedValues(ConditionsChecker checker, AbilityData ability, MechanicsContext context)
        {
            var types = checker.Conditions.OfType<ContextConditionHitDice>().Where(h => h.AddSharedValue)
                               .Select(h => h.SharedValue)
                               .Concat(checker.Conditions.OfType<ContextConditionSharedValueHigher>().Select(h => h.SharedValue))
                               .Distinct().ToList();
            if (types.Count == 0) return Run(checker);
            // ★ Fusion coverage C8: one outcome of the pool's forecast for this recipient (PoolOutcome): its Hit Dice limits
            // hold, or none does. The forecast's chance weighs the outcomes (SharedHdControl).
            if (s_PoolAbility != null && ReferenceEquals(s_PoolAbility, ability))
            {
                foreach (var t in types) context[t] = s_PoolReached ? PoolCovers : -PoolCovers;
                return Run(checker);
            }
            var ranges = types.Select(t =>
            {
                SharedValueRange(ability, context, t, out int lo, out int mid, out int hi);
                return new { Type = t, Lo = lo, Mid = mid, Hi = hi };
            }).ToList();
            foreach (var r in ranges) context[r.Type] = r.Lo;
            bool low = Run(checker);
            foreach (var r in ranges) context[r.Type] = r.Hi;
            bool high = Run(checker);
            if (low == high) return low;
            foreach (var r in ranges) context[r.Type] = r.Mid;
            return Run(checker);
        }

        // ★ Fusion coverage C8: the pool outcome scope. Larger than any level a limit is compared with; small enough for the sum.
        private const int PoolCovers = 1 << 24;
        [ThreadStatic] private static AbilityData s_PoolAbility;
        /// <summary>★ v0.3.70 features review: a pool outcome is in force (CombatMath's per-frame memo stands aside).</summary>
        internal static bool PoolOutcomeActive => s_PoolAbility != null;
        [ThreadStatic] private static bool s_PoolReached;

        internal readonly struct PoolOutcomeScope : IDisposable
        {
            private readonly bool m_Active;
            private readonly AbilityData m_PreviousAbility;
            private readonly bool m_PreviousReached;
            internal PoolOutcomeScope(AbilityData ability, bool reached)
            {
                m_Active = true;
                m_PreviousAbility = s_PoolAbility;
                m_PreviousReached = s_PoolReached;
                s_PoolAbility = ability;
                s_PoolReached = reached;
            }
            public void Dispose()
            {
                if (!m_Active) return;
                s_PoolAbility = m_PreviousAbility;
                s_PoolReached = m_PreviousReached;
            }
        }

        /// <summary>
        /// ★ Fusion coverage C8: one of <paramref name="action"/>'s own guards is a Hit Dice test alone (character level, fixed for
        /// the whole cast) and rules it out for <paramref name="target"/>. A pool's shared value reads as covered unless a pool
        /// outcome is already in force, so an unknown pool can only keep the action possible.
        /// </summary>
        internal bool RuledOutByHitDice(GameAction action, AbilityData ability, UnitEntityData target)
        {
            if (action == null || ability == null || target == null || !m_Guards.TryGetValue(action, out var guards)) return false;
            bool scoped = s_PoolAbility != null && ReferenceEquals(s_PoolAbility, ability);
            using (scoped ? default : PoolOutcome(ability, true))
            {
                foreach (var guard in guards)
                {
                    var conditions = guard.Checker?.Conditions;
                    if (conditions == null || conditions.Length == 0) continue;
                    var subject = guard.OnCaster ? ability.Caster?.Unit : target;
                    if (subject == null) continue;
                    bool hitDiceOnly = true;
                    foreach (var c in conditions)
                        if (c == null || c.GetType() != typeof(ContextConditionHitDice)) { hitDiceOnly = false; break; }
                    if (hitDiceOnly)
                    {
                        bool? result = CheckFor(guard.Checker, ability, subject, ability.Caster?.Unit);
                        if (result.HasValue && result.Value != guard.Branch) return true;
                        continue;
                    }
                    // Mixed with other conditions: one Hit Dice test alone can still settle the checker - a false one in an
                    // AND (the branch needs it true), a true one in an OR (the branch needs it false). Circle of Death's pool
                    // test sits beside "not undead" this way.
                    bool and = guard.Checker.Operation == Operation.And;
                    if (and != guard.Branch) continue;
                    foreach (var c in conditions)
                    {
                        if (c == null || c.GetType() != typeof(ContextConditionHitDice)) continue;
                        bool? one = CheckFor(SingleChecker(c), ability, subject, ability.Caster?.Unit);
                        if (one.HasValue && one.Value != and) return true;
                    }
                }
            }
            return false;
        }

        // One cached checker per condition, so the per-checker answer cache keeps working for it.
        private static readonly Dictionary<Condition, ConditionsChecker> SingleCheckers = new Dictionary<Condition, ConditionsChecker>();

        private static ConditionsChecker SingleChecker(Condition condition)
        {
            if (!SingleCheckers.TryGetValue(condition, out var checker))
            {
                if (SingleCheckers.Count > 1024) SingleCheckers.Clear();
                SingleCheckers[condition] = checker = new ConditionsChecker { Operation = Operation.And, Conditions = new[] { condition } };
            }
            return checker;
        }

        /// <summary>
        /// ★ Fusion coverage C8: while open, <paramref name="ability"/>'s shared Hit Dice conditions read as covered
        /// (<paramref name="reached"/>) or not, for one recipient's appraisal; the condition cache is not used for them.
        /// </summary>
        internal static PoolOutcomeScope PoolOutcome(AbilityData ability, bool reached) => new PoolOutcomeScope(ability, reached);

        /// <summary>
        /// ★ v0.3.17 (test5): the Hit Dice limits in this ability's branch conditions as the profile evaluates them, and
        /// the target's level - for the log when the ability did nothing to its target.
        /// </summary>
        public string HitDiceNote(AbilityData ability, UnitEntityData target)
        {
            try
            {
                var conditions = m_Guards.Values.Concat(m_BuffGuards.Values.SelectMany(b => b)).SelectMany(g => g)
                    .SelectMany(g => g.Checker?.Conditions ?? new Condition[0]).OfType<ContextConditionHitDice>().Distinct().ToList();
                if (conditions.Count == 0) return null;
                var context = CombatMath.CreateContext(ability, new TargetWrapper(target));
                var parts = conditions.Select(hd =>
                {
                    if (!hd.AddSharedValue) return $"level <= {hd.HitDice}";
                    SharedValueRange(ability, context, hd.SharedValue, out int lo, out int mid, out int hi);
                    return $"level <= {hd.HitDice} + {hd.SharedValue} ({lo}..{hi}, average {mid})";
                });
                return $"target level {target.Descriptor?.Progression?.CharacterLevel ?? 0}; Hit Dice conditions: {string.Join(", ", parts)}";
            }
            catch (Exception ex)
            {
                return "Hit Dice conditions unreadable: " + ex.Message;
            }
        }

        private static bool Run(ConditionsChecker checker)
        {
            bool and = checker.Operation == Operation.And;
            bool acc = and;
            foreach (var condition in checker.Conditions)
            {
                if (condition == null) continue;
                bool r = condition.Check();
                if (and && !r) return false;
                if (!and && r) return true;
            }
            return acc;
        }

        /// <summary>One checker's outcomes in one frame (★ v0.3.18 review: dropped when the frame changes, so the
        /// per-aim keys do not pile up over a fight).</summary>
        private readonly struct CheckerKey : IEquatable<CheckerKey>
        {
            private readonly UnitEntityData caster, target, aimUnit;
            private readonly BlueprintAbility blueprint;
            private readonly object item, book;
            private readonly AbilityProfile fusionProfile;
            private readonly int metamagic, heighten, x, z;

            internal CheckerKey(UnitEntityData caster, UnitEntityData target, AbilityData ability, TargetWrapper aim)
            {
                this.caster = caster;
                this.target = target;
                blueprint = ability.Blueprint;
                item = ability.SourceItem;
                book = ability.Spellbook?.Blueprint;
                fusionProfile = ability.MagicHackData != null ? Get(ability) : null;
                var data = ability.MetamagicData;
                metamagic = data != null && (data.NotEmpty || data.HeightenLevel != 0) ? (int)data.MetamagicMask : 0;
                heighten = data?.HeightenLevel ?? 0;
                aimUnit = aim?.Unit;
                x = aim == null || aimUnit != null ? 0 : (int)Math.Round(aim.Point.x * 10f);
                z = aim == null || aimUnit != null ? 0 : (int)Math.Round(aim.Point.z * 10f);
            }

            public bool Equals(CheckerKey o) => caster == o.caster && target == o.target && blueprint == o.blueprint &&
                item == o.item && book == o.book && fusionProfile == o.fusionProfile && metamagic == o.metamagic && heighten == o.heighten &&
                aimUnit == o.aimUnit && x == o.x && z == o.z;
            public override bool Equals(object obj) => obj is CheckerKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = caster?.GetHashCode() ?? 0;
                    h = h * 397 ^ (target?.GetHashCode() ?? 0);
                    h = h * 397 ^ (blueprint?.GetHashCode() ?? 0);
                    h = h * 397 ^ (item?.GetHashCode() ?? 0);
                    h = h * 397 ^ (book?.GetHashCode() ?? 0);
                    h = h * 397 ^ (fusionProfile?.GetHashCode() ?? 0);
                    h = h * 397 ^ metamagic ^ heighten << 16;
                    h = h * 397 ^ (aimUnit?.GetHashCode() ?? 0);
                    return h * 397 ^ x ^ z << 12;
                }
            }
        }

        private sealed class CheckerResults
        {
            public int Frame;
            public readonly Dictionary<CheckerKey, bool?> Results = new Dictionary<CheckerKey, bool?>();
        }

        /// <summary>Checker outcome per (checker, target) within one frame; a decision evaluates many candidates.</summary>
        private static readonly Dictionary<ConditionsChecker, CheckerResults> CheckerCache =
            new Dictionary<ConditionsChecker, CheckerResults>();

        private static readonly Dictionary<ConditionsChecker, bool> s_CheckerReadsMainTarget =
            new Dictionary<ConditionsChecker, bool>();

        // ★ v0.6.0 review4: keyed by SameCast - same-level fusions share the game's AbilityData equality.
        private static readonly Dictionary<AbilityData, AbilityExecutionContext> ConditionContexts =
            new Dictionary<AbilityData, AbilityExecutionContext>(SameCast.Instance);
        private static int s_ConditionContextFrame = -1;

        internal static bool CheckerReadsMainTarget(ConditionsChecker checker)
        {
            if (checker == null) return false;
            if (s_CheckerReadsMainTarget.TryGetValue(checker, out bool reads)) return reads;
            reads = CheckerReadsMainTargetCore(checker, 0);
            if (s_CheckerReadsMainTarget.Count > 4096) s_CheckerReadsMainTarget.Clear();
            s_CheckerReadsMainTarget[checker] = reads;
            return reads;
        }

        private static bool CheckerReadsMainTargetCore(ConditionsChecker checker, int depth)
        {
            var conditions = checker?.Conditions;
            if (conditions == null || depth > 8) return false;
            for (int i = 0; i < conditions.Length; i++)
            {
                var c = conditions[i];
                if (c is ContextConditionIsMainTarget) return true;
                if (c is Kingmaker.Designers.EventConditionActionSystem.Conditions.OrAndLogic group &&
                    CheckerReadsMainTargetCore(group.ConditionsChecker, depth + 1))
                    return true;
            }
            return false;
        }

        private static bool CheckerHasSharedHitDice(ConditionsChecker checker)
        {
            var conditions = checker?.Conditions;
            if (conditions == null) return false;
            for (int i = 0; i < conditions.Length; i++)
                if (conditions[i] is ContextConditionHitDice h && h.AddSharedValue)
                    return true;
            return false;
        }

        private static AbilityExecutionContext ConditionContext(AbilityData ability)
        {
            if (ability == null) return null;
            int frame = Time.frameCount;
            if (frame != s_ConditionContextFrame) { ConditionContexts.Clear(); s_ConditionContextFrame = frame; }
            if (!ConditionContexts.TryGetValue(ability, out var ctx))
            {
                ctx = CombatMath.CreateContext(ability, new TargetWrapper(UnityEngine.Vector3.zero));
                if (ConditionContexts.Count > 256) ConditionContexts.Clear();
                ConditionContexts[ability] = ctx;
            }
            return ctx;
        }

        private static readonly HashSet<string> ReportedUnknown = new HashSet<string>();

        /// <summary>
        /// ★ v0.3.18 (test10): what the cast being scored is aimed at (a creature or the ground). Branch conditions are
        /// evaluated in a cast context with that as its main target, as the game's own cast has it: "is the main target"
        /// (ContextConditionIsMainTarget: a bomb's direct hit against its splash) was true for every unit of an area,
        /// because each was evaluated as the main target of its own throwaway cast. Outside a scored aim (single-target
        /// questions), each unit is its own main target, as before.
        /// </summary>
        [ThreadStatic] private static TargetWrapper s_Aim;

        internal static IDisposable AimedAt(TargetWrapper aim)
        {
            var previous = s_Aim;
            s_Aim = aim;
            return new AimScope(previous);
        }

        private sealed class AimScope : IDisposable
        {
            private readonly TargetWrapper m_Previous;
            public AimScope(TargetWrapper previous) { m_Previous = previous; }
            public void Dispose() => s_Aim = m_Previous;
        }

        internal static int DamageAimFlag(AbilityProfile profile, UnitEntityData target)
        {
            if (profile == null || !profile.DamageReadsMainTarget) return 0;
            // Outside AimedAt (s_Aim == null), CheckFor uses new TargetWrapper(target) so target IS the main target (2).
            // Inside AimedAt: s_Aim.Unit == target (non-null) -> main target (2); another unit or ground aim (Unit == null) -> splash (1).
            return s_Aim == null || (target != null && ReferenceEquals(s_Aim.Unit, target)) ? 2 : 1;
        }

        /// <summary>★ v0.6.0 review6: the point of the aim being scored (AimedAt), or null outside one.</summary>
        internal static UnityEngine.Vector3? CurrentAimPoint
        {
            get
            {
                try { return s_Aim?.Point; }
                catch { return null; }
            }
        }

        public EffectApplies AppliesTo(GameAction effect, AbilityData ability, UnitEntityData target)
        {
            return Evaluate(effect != null && m_Guards.TryGetValue(effect, out var g) ? g : NoGuards, ability, target);
        }

        /// <summary>★ v0.3.28 (codex review): a ricochet executes this graph at its own native delivery layer.
        /// Override only an exact layer comparison; every other guard keeps the ordinary target/state reader.</summary>
        internal EffectApplies AppliesAtDeliveryLayer(GameAction effect, AbilityData ability, UnitEntityData target, int layer)
        {
            if (effect == null || !m_Guards.TryGetValue(effect, out var guards)) return EffectApplies.Unconditional;
            bool unknown = false;
            foreach (var guard in guards)
            {
                if (TryReadDeliveryLayer(guard.Checker, layer, out bool passes))
                {
                    if (passes != guard.Branch) return EffectApplies.No;
                }
                else
                {
                    var applies = Evaluate(new[] { guard }, ability, target);
                    if (applies == EffectApplies.No) return applies;
                    if (applies == EffectApplies.Unknown) unknown = true;
                }
            }
            return unknown ? EffectApplies.Unknown : EffectApplies.Yes;
        }

        // Native IsEqual compares its two IntEvaluators, and Condition.Check applies Not. Never execute an evaluator
        // or alter ContextAttackData to preview a jump; compounds and modded subclasses remain unread here.
        internal static bool TryReadDeliveryLayer(ConditionsChecker checker, int layer, out bool passes)
        {
            passes = false;
            if (checker?.Conditions?.Length != 1 || checker.Operation != Operation.And && checker.Operation != Operation.Or ||
                !(checker.Conditions[0] is Kingmaker.Designers.EventConditionActionSystem.Conditions.IsEqual equal) ||
                equal.GetType() != typeof(Kingmaker.Designers.EventConditionActionSystem.Conditions.IsEqual)) return false;
            int expected;
            if (equal.FirstValue?.GetType() == typeof(Kingmaker.Designers.EventConditionActionSystem.Evaluators.DeliverEffectLayer) &&
                equal.SecondValue?.GetType() == typeof(Kingmaker.Designers.EventConditionActionSystem.Evaluators.IntConstant))
                expected = ((Kingmaker.Designers.EventConditionActionSystem.Evaluators.IntConstant)equal.SecondValue).Value;
            else if (equal.SecondValue?.GetType() == typeof(Kingmaker.Designers.EventConditionActionSystem.Evaluators.DeliverEffectLayer) &&
                     equal.FirstValue?.GetType() == typeof(Kingmaker.Designers.EventConditionActionSystem.Evaluators.IntConstant))
                expected = ((Kingmaker.Designers.EventConditionActionSystem.Evaluators.IntConstant)equal.FirstValue).Value;
            else return false;
            passes = (layer == expected) != equal.Not;
            return true;
        }

        // A material-changing infusion exposes a literal branch in the real blast graph. Read that one branch
        // choice directly; all other guards still use actual native state. No condition/fact is changed or patched.
        internal bool HasInfusionDamageBranch(BlueprintBuff buff) => Damage.Any(a =>
            m_Guards.TryGetValue(a, out var guards) && guards.Any(g =>
                g.Checker?.Conditions?.Length == 1 && g.Checker.Conditions[0] is ContextConditionCasterHasFact fact && fact.Fact == buff));

        internal EffectApplies AppliesWithInfusion(GameAction effect, AbilityData ability, UnitEntityData target,
            BlueprintBuff buff, bool on)
        {
            if (!m_Guards.TryGetValue(effect, out var guards)) return EffectApplies.Unconditional;
            bool unknown = false;
            foreach (var guard in guards)
            {
                if (guard.Checker?.Conditions?.Length == 1 &&
                    guard.Checker.Conditions[0] is ContextConditionCasterHasFact fact && fact.Fact == buff)
                {
                    if ((fact.Not ? !on : on) != guard.Branch) return EffectApplies.No;
                }
                else
                {
                    var applies = Evaluate(new[] { guard }, ability, target);
                    if (applies == EffectApplies.No) return applies;
                    if (applies == EffectApplies.Unknown) unknown = true;
                }
            }
            return unknown ? EffectApplies.Unknown : EffectApplies.Yes;
        }

        public EffectApplies BuffAppliesTo(BlueprintBuff buff, AbilityData ability, UnitEntityData target)
        {
            if (buff == null || !m_BuffGuards.TryGetValue(buff, out var branches) || branches.Count == 0)
                return EffectApplies.Unconditional;
            // Applies when any branch it is applied in does.
            bool unknown = false;
            foreach (var guards in branches)
            {
                var result = Evaluate(guards, ability, target);
                if (result == EffectApplies.Unconditional) return EffectApplies.Unconditional;
                if (result == EffectApplies.Yes) return EffectApplies.Yes;
                if (result == EffectApplies.Unknown) unknown = true;
            }
            return unknown ? EffectApplies.Unknown : EffectApplies.No;
        }

        /// <summary>
        /// ★ v0.3.14 (test5): two effects sit in opposite branches of the same condition, so at most one of them runs.
        /// Fire Blast's damage is in both branches of an "IsEqual" condition the profile cannot evaluate; both were added
        /// up, about twice its real damage against every target.
        /// </summary>
        public bool Exclusive(GameAction a, GameAction b)
        {
            if (a == null || b == null || ReferenceEquals(a, b)) return false;
            if (!m_Guards.TryGetValue(a, out var ga) || !m_Guards.TryGetValue(b, out var gb)) return false;
            return ga.Any(x => gb.Any(y => ReferenceEquals(x.Checker, y.Checker) && x.OnCaster == y.OnCaster && x.Branch != y.Branch));
        }

        private bool? m_UsesSharedHdBudget;
        private IReadOnlyCollection<BlueprintBuff> m_SharedHdBuffs;
        private readonly HashSet<AbilitySharedValue> m_SharedHdDebits = new HashSet<AbilitySharedValue>();
        private bool SharedHdGuard(EffectGuard guard) =>
            (guard.Checker?.Conditions ?? Array.Empty<Condition>()).OfType<ContextConditionHitDice>()
                .Any(h => h.AddSharedValue && m_SharedHdDebits.Contains(h.SharedValue));

        // Immutable blueprint metadata only. Native contexts/recipient state never enter this cache.
        internal bool UsesSharedHdBudget => (m_UsesSharedHdBudget ??
            (m_UsesSharedHdBudget = m_Guards.Values.Any(g => g.Any(SharedHdGuard)) || SharedHdBuffs.Count > 0)).Value;

        internal IReadOnlyCollection<BlueprintBuff> SharedHdBuffs => m_SharedHdBuffs ??
            (m_SharedHdBuffs = m_BuffGuards.Where(p => p.Value.Any(g => g.Any(SharedHdGuard))).Select(p => p.Key).ToArray());

        private static EffectApplies Evaluate(EffectGuard[] guards, AbilityData ability, UnitEntityData target)
        {
            if (guards.Length == 0) return EffectApplies.Unconditional;
            if (ability == null || target == null) return EffectApplies.Unknown;
            var caster = ability.Caster?.Unit;

            bool unknown = false;
            foreach (var guard in guards)
            {
                if (guard.Checker == null) { unknown = true; continue; }   // a roll's outcome (WithRoll)
                var subject = guard.OnCaster ? caster : target;
                if (subject == null) { unknown = true; continue; }
                bool? result = CheckFor(guard.Checker, ability, subject, caster);
                if (!result.HasValue) { unknown = true; continue; }
                if (result.Value != guard.Branch) return EffectApplies.No;
            }
            return unknown ? EffectApplies.Unknown : EffectApplies.Yes;
        }

        /// <summary>
        /// ★ v0.3.19 (class audit B1): <paramref name="checker"/> for <paramref name="target"/> under a context that is not an
        /// ability's (a toggle's area): the game's own check, only when every condition is one of the safe ones; null when
        /// it cannot be evaluated here.
        /// </summary>
        internal static bool? CheckSafe(ConditionsChecker checker, MechanicsContext context, UnitEntityData target)
        {
            if (checker?.Conditions == null || checker.Conditions.Length == 0) return true;
            if (context == null || target == null || !checker.Conditions.All(IsSafe)) return null;
            // Hit Dice limits with shared values need the ability's own value: not here.
            if (checker.Conditions.Any(c => c is ContextConditionHitDice)) return null;
            try
            {
                using (context.GetDataScope(new TargetWrapper(target)))
                    return checker.Check();
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] condition check on {target.CharacterName}: {ex.Message}");
                return null;
            }
        }

        private static bool? CheckFor(ConditionsChecker checker, AbilityData ability, UnitEntityData target, UnitEntityData caster)
        {
            int frame = Time.frameCount;
            // Caster-dependent conditions (IsAlly, CasterHasFact, HasBuffFromCaster...): key by caster and target.
            // ★ v0.3.18 (review): and by the ability itself (a scroll and the spell, metamagic copies: caster level and
            // shared values differ) - one checker is shared by every copy of the blueprint.
            // ★ Fusion coverage C8: a pool outcome in force for this ability is not a cached answer.
            if (s_PoolAbility != null && ReferenceEquals(s_PoolAbility, ability) && CheckerHasSharedHitDice(checker))
                return CheckUncached(checker, ability, target, s_Aim ?? new TargetWrapper(target));
            // ★ v0.6.0 review3: ContextConditionIsMainTarget is the only SafeCondition reading ClickedTarget/MainTarget.
            // Aim-independent checkers omit aim from CheckerKey and reuse one per-(ability, frame) ConditionContext.
            bool readsAim = CheckerReadsMainTarget(checker);
            var aim = readsAim ? (s_Aim ?? new TargetWrapper(target)) : null;
            var key = new CheckerKey(caster, target, ability, aim);
            if (!CheckerCache.TryGetValue(checker, out var perUnit))
                CheckerCache[checker] = perUnit = new CheckerResults { Frame = frame };
            if (perUnit.Frame != frame)
            {
                perUnit.Results.Clear();
                perUnit.Frame = frame;
            }
            if (perUnit.Results.TryGetValue(key, out var cached)) return cached;

            bool? result = null;
            try
            {
                if (checker.Conditions == null || checker.Conditions.Length == 0)
                {
                    result = true;
                }
                // ★ v1.0.8 review2: other mods' conditions whose answer is known (AbilityProfile.AssumedConditions.cs).
                else if (TryAssume(checker, ability, out var assumed, out var rest))
                {
                    result = rest == null ? assumed : CheckFor(rest, ability, target, caster);
                }
                // ★ v1.0.3 review5: a kinetic blast's first target is delivery layer 0 (the full damage); the jumps have their own
                // reader (AppliesAtDeliveryLayer).
                else if (TryReadDeliveryLayer(checker, 0, out bool firstLayer))
                {
                    result = firstLayer;
                }
                else if (!checker.Conditions.All(c => IsReadableFor(c, ability)))
                {
                    string types = string.Join(",", checker.Conditions.Where(c => !IsReadableFor(c, ability))
                                                                     .Select(c => c.GetType().Name).Distinct());
                    if (ReportedUnknown.Add($"{ability.Blueprint?.AssetGuid}|{types}"))
                        Main.Log($"[Profile] {ability.Name}: branch condition {types} not evaluated - both branches counted");
                }
                else
                {
                    var context = !readsAim && !CheckerHasSharedHitDice(checker) &&
                                  !checker.Conditions.Any(c => c is ContextConditionSharedValueHigher)   // it sets the context's shared value
                        ? ConditionContext(ability)
                        : CombatMath.CreateContext(ability, aim ?? new TargetWrapper(target));
                    if (context != null)
                    {
                        using (context.GetDataScope(new TargetWrapper(target)))
                        {
                            result = WithSharedValues(checker, ability, context);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] condition check for {ability.Name} on {target.CharacterName}: {ex.Message}");
                result = null;
            }

            perUnit.Results[key] = result;
            return result;
        }

        private static bool? CheckUncached(ConditionsChecker checker, AbilityData ability, UnitEntityData target, TargetWrapper aim)
        {
            if (!checker.Conditions.All(IsSafe)) return null;
            try
            {
                var context = CombatMath.CreateContext(ability, aim);
                if (context == null) return null;
                using (context.GetDataScope(new TargetWrapper(target))) return WithSharedValues(checker, ability, context);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] pooled condition check for {ability.Name} on {target.CharacterName}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// ★ v0.3.2: the target currently has a HARMFUL buff (debuff, poison, fear...) this ability would remove. Removing a
        /// good buff is not a cleanse: Orvath's "Shift Form: Mortal Guise" removes the Overlord form and was valued as a
        /// cleanse, so he switched forms back and forth every turn.
        /// </summary>
        /// <remarks>
        /// ★ review follow-up F3 (C-R1): the share of the cleanse's worth the removal earns within <paramref name="horizon"/>
        /// rounds - 1 when a harmful buff it removes acts now, else the best share of a suppressed one after its suppressor
        /// ends (BuffSuppression.ActiveShare); 0 when it removes nothing harmful that acts within the horizon. A buff
        /// suppressed until after it ends (an Ameliorating hex, a form) does nothing; removing it gains nothing.
        /// </remarks>
        public float RemovedActiveShare(AbilityData ability, UnitEntityData target, float horizon)
        {
            float share = 0f;
            foreach (var buff in BuffsRemovedFrom(ability, target))
            {
                if (!IsHarmfulFor(buff, target) || ActsOnlyBetweenFights(buff.Blueprint)) continue;
                share = Math.Max(share, BuffSuppression.ActiveShare(buff, horizon));
                if (share >= 1f) return 1f;
            }
            return share;
        }

        private static readonly Dictionary<BlueprintBuff, bool> s_BetweenFights = new Dictionary<BlueprintBuff, bool>();

        /// <summary>
        /// ★ v1.0.3 (user report 14): an affliction whose only effect is a tick every ten minutes, hour or day (Demon Plague,
        /// Filth Fever: a save each day or lose Constitution). It does nothing before the fight is over, so curing it is for
        /// after it: Seelah spent her turns trying to dispel Demon Plague off Bismuth beside her enemies. One that carries
        /// anything else (a penalty, a condition) still counts.
        /// </summary>
        internal static bool ActsOnlyBetweenFights(BlueprintBuff buff)
        {
            if (buff == null) return false;
            if (s_BetweenFights.TryGetValue(buff, out bool slow)) return slow;
            slow = false;
            try
            {
                if (buff.TickTime.TotalMinutes >= 10d && buff.TickTime < TimeSpan.MaxValue)
                {
                    bool ticks = false, other = false;
                    foreach (var component in buff.ComponentsArray)
                    {
                        if (component is Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions actions)
                            ticks |= actions.NewRound?.Actions?.Length > 0;
                        else if (!(component is SpellDescriptorComponent) &&
                                 !(component is Kingmaker.UnitLogic.Mechanics.Components.ContextCalculateSharedValue) &&
                                 !(component is Kingmaker.UnitLogic.Mechanics.Components.ContextRankConfig) &&
                                 !(component is Kingmaker.UnitLogic.Mechanics.Components.ContextCalculateAbilityParams) &&
                                 !(component is Kingmaker.UnitLogic.Mechanics.Components.ContextSetAbilityParams)) other = true;
                    }
                    slow = ticks && !other;
                }
            }
            catch { slow = false; }
            if (s_BetweenFights.Count > 4096) s_BetweenFights.Clear();
            s_BetweenFights[buff] = slow;
            return slow;
        }

        /// <summary>Good buffs on the target this ability would remove (a mode switch such as Overlord ↔ Mortal Guise).</summary>
        public List<Kingmaker.UnitLogic.Buffs.Buff> BeneficialBuffsRemoved(AbilityData ability, UnitEntityData target)
        {
            return BuffsRemovedFrom(ability, target).Where(b => !IsHarmfulFor(b, target)).ToList();
        }

        /// <summary>Positive removal callbacks require a proved occurrence, not the flat caster-removal inventory.
        /// Evaluate the original scoring target: the guard may be on it even when the removal itself is ToCaster.</summary>
        internal bool CertainlyRemovesCasterBuff(BlueprintBuff buff, AbilityData ability, UnitEntityData target)
        {
            foreach (var removal in m_CasterRemovals)
            {
                if (removal.Key != buff) continue;
                var applies = Evaluate(removal.Value, ability, target);
                if (applies == EffectApplies.Yes || applies == EffectApplies.Unconditional) return true;
            }
            return false;
        }

        internal IEnumerable<Kingmaker.UnitLogic.Buffs.Buff> BuffsRemovedFrom(AbilityData ability, UnitEntityData target, bool certainOnly = false)
        {
            var result = new List<Kingmaker.UnitLogic.Buffs.Buff>();
            if (target?.Buffs == null || m_Removals.Count == 0) return result;
            try
            {
                var buffs = target.Buffs.Enumerable.ToList();
                foreach (var removal in m_Removals)
                {
                    var applies = AppliesTo(removal, ability, target);
                    if (applies == EffectApplies.No || certainOnly && applies != EffectApplies.Yes && applies != EffectApplies.Unconditional) continue;
                    foreach (var buff in buffs)
                    {
                        bool removed = removal is ContextActionRemoveBuff rb && rb.Buff == buff.Blueprint ||
                                       removal is ContextActionRemoveBuffsByDescriptor rd && buff.MaybeContext != null &&
                                       (buff.MaybeContext.SpellDescriptor & rd.SpellDescriptor.Value) != SpellDescriptor.None ||
                                       removal is ContextActionDispelMagic dm && TacticalEngine.DispelTakes(dm, buff);   // ★ v0.3.25
                        if (removed && !result.Contains(buff)) result.Add(buff);
                    }
                }
            }
            catch { }
            return result;
        }

        /// <summary>Flagged harmful by its blueprint, or put on the unit by one of its enemies.</summary>
        private static bool IsHarmfulFor(Kingmaker.UnitLogic.Buffs.Buff buff, UnitEntityData unit)
        {
            try
            {
                if (buff.Blueprint != null && buff.Blueprint.Harmful) return true;
                var caster = buff.MaybeContext?.MaybeCaster;
                return caster != null && caster.IsEnemy(unit);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ★ v0.3.2: single-target effects (damage, heal, target buffs, removals), as opposed to caster-only side effects.
        /// When none of them applies to a target, aiming the ability at it does nothing useful there (e.g. Lay On Hands -
        /// Others on a living enemy, whose only remaining effect is a buff on the paladin).
        /// </summary>
        /// <summary>
        /// ★ v0.3.8: puts a mark on the target that only helps the caster's own attacks against it (Smite Evil, Studied
        /// Target: AttackBonusAgainstTarget / DamageBonusAgainstTarget with CheckCaster only). Worth casting only on the
        /// enemy the caster is about to attack.
        /// </summary>
        public bool MarksForOwnAttacks { get; private set; }

        private ConditionsChecker m_AreaCondition;

        /// <summary>
        /// ★ v0.3.8: the area spell can affect this unit at all: its AbilityTargetsAround filter (Sleep: few hit dice) is
        /// evaluated like the game does, per unit. Unknown conditions count as "reaches". Orvath cast Sleep twice in one
        /// turn on the Cultist Champion; the filter was never read.
        /// </summary>
        public bool AreaReaches(AbilityData ability, UnitEntityData unit)
        {
            if (unit == null) return true;
            // ★ v1.0.3 review5: an effect that is all in a lasting area reaches only whom the area takes in (AreaEntry.cs).
            if (OnlyThroughArea && !AreaTakesIn(ability, unit)) return false;
            if (m_AreaCondition == null) return true;
            var guard = new[] { new EffectGuard { Checker = m_AreaCondition, Branch = true } };
            if (Evaluate(guard, ability, unit) != EffectApplies.No) return true;
            // ★ v0.3.9: once per ability (v0.3.8 logged every unit: ~20 lines for Soul Power, whose filter wants corpses).
            if (ReportedUnknown.Add($"area|{Blueprint.AssetGuid}"))
            {
                string types = string.Join(",", m_AreaCondition.Conditions.Where(c => c != null).Select(c => c.GetType().Name).Distinct());
                Main.Log($"[Profile] {ability.Name}: its target filter ({types}) excludes some units, e.g. {unit.CharacterName} " +
                         $"(level {unit.Descriptor?.Progression?.CharacterLevel}); those are not counted");
            }
            return false;
        }

        private bool AreaTakesIn(AbilityData ability, UnitEntityData unit)
        {
            if (Pit != null && !PitHolds(unit)) return false;
            foreach (var area in m_VisitedAreas) if (AreaEntry.Admits(unit, ability, area)) return true;
            if (Main.VerboseOn && ReportedUnknown.Add($"entry|{Blueprint.AssetGuid}"))
                Main.Verbose($"[Area] {ability.Name}: {unit.CharacterName} never enters it (flying, or immune to its descriptor)");
            return false;
        }

        /// <summary>
        /// ★ v0.3.14: how <paramref name="ability"/> is aimed at <paramref name="unit"/>: the unit itself, or its spot for a
        /// spell cast at a point (Entangle, Grease, Web). Null when neither is allowed. Shared by both engines: real time
        /// only tried the unit, so point-cast area spells were never aimed at enemies.
        /// </summary>
        public static TargetWrapper TargetOn(AbilityData ability, UnitEntityData unit)
        {
            if (ability == null || unit == null) return null;
            // ★ v0.3.18: an area ability aimed at a creature is applied to that creature first: the game checks its spell
            // resistance and immunities there (AbilityExecutionProcess.DoApplyEffect, RuleSpellResistanceCheck), and when
            // it is immune the whole effect is lost - the area is never created. Orvath's Grease aimed at an airborne
            // Quasit (immune to ground effects) did nothing, though the area would have caught the enemies around it.
            // Aimed at the ground where the creature stands, there is no such check: same area, same place.
            // ★ v0.3.18 (review): only where that check would stop the area - not for an ability that picks its targets
            // (AbilityTargetsAround: each one gets its own check) or one with an attack roll (a bomb's direct hit needs
            // the creature as its target, AbilityDeliverProjectile).
            var profile = Get(ability);
            if (ability.CanTargetPoint && unit != ability.Caster?.Unit && profile != null && profile.IsAoE &&
                !profile.SelectsTargets && !profile.NeedsAttackRoll)
            {
                var ground = new TargetWrapper(unit.Position);
                if (ability.CanTarget(ground)) return ground;
            }
            var onUnit = new TargetWrapper(unit);
            if (ability.CanTarget(onUnit)) return onUnit;
            if (ability.CanTargetPoint)
            {
                var onPoint = new TargetWrapper(unit.Position);
                if (ability.CanTarget(onPoint)) return onPoint;
            }
            return null;
        }

        /// <summary>
        /// ★ v0.3.14: Selective metamagic keeps allies out of every part of this ability, by the game's rules: a burst
        /// only when its target filter has no "is ally" condition, a lasting area only when the game's (possibly
        /// mod-patched) spawn check says so (<see cref="SelectiveRule"/>). Tabletop Tweaks makes lasting areas such as
        /// Entangle affect allies even with Selective; v0.3.13 counted every ally as spared.
        /// </summary>
        public bool SelectiveSparesAllies(AbilityData ability)
        {
            if (ability == null || !ability.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Selective)) return false;
            if (m_AreaCondition != null && m_AreaCondition.HasIsAllyCondition()) return false;
            foreach (var area in m_VisitedAreas)
                if (!SelectiveRule.AreaSparesAllies(ability, area)) return false;
            return true;
        }

        /// <summary>
        /// ★ v0.3.12: the first ally this area would harm when centred on <paramref name="center"/>, or null. The same
        /// rule as the turn-based friendly-fire check: enemy-only areas and Selective metamagic spare allies; the area's
        /// own target filter applies; control without damage only counts for allies it would actually affect (not
        /// already under it, not immune). Used by the real-time engine, whose own area penalty never reached its score.
        /// </summary>
        public UnitEntityData AllyCaught(AbilityData ability, Vector3 center, IEnumerable<UnitEntityData> allies)
        {
            if (!IsAoE || AoETargets == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy) return null;
            if (!DealsDamage && !HarmfulEffects && ControlStrength == ControlStrength.None) return null;
            if (SelectiveSparesAllies(ability)) return null;
            foreach (var ally in allies)
            {
                if (ally == null || Vector3.Distance(ally.Position, center) > AoERadius + ally.Corpulence) continue;
                if (!AreaReaches(ability, ally)) continue;
                if (!DealsDamage)
                {
                    bool affected = TargetBuffs.Any(b => BuffAppliesTo(b, ability, ally) != EffectApplies.No && !ally.Buffs.HasFact(b));
                    if (!affected || (Control != CCType.None && AbilityClassifier.HasCCImmunity(ally, Control))) continue;
                }
                return ally;
            }
            return null;
        }

        private static bool IsCasterOnlyAttackMark(BlueprintBuff buff)
        {
            try
            {
                // true = helps only the caster, false = helps the caster's friends too
                var casterOnly = StockComponents.All<Kingmaker.Designers.Mechanics.Buffs.AttackBonusAgainstTarget>(buff)
                                     .Select(c => c.CheckCaster && !c.CheckCasterFriend)
                                     .Concat(buff.GetComponents<Kingmaker.Designers.Mechanics.Buffs.DamageBonusAgainstTarget>()
                                                 .Select(c => c.CheckCaster && !c.CheckCasterFriend))
                                     .ToList();
                // ★ v1.0.3 (issue 2): Quarry - the caster's critical threats on it confirm by themselves, and the caster's own
                // feature adds an attack bonus against it (CasterAttackBonusAgainst).
                if (casterOnly.Count == 0) return buff.GetComponent<TargetCritAutoconfirmFromCaster>() != null || CasterHalfOf(buff) != null;
                return casterOnly.All(x => x);
            }
            catch
            {
                return false;
            }
        }

        public bool HasTargetEffects => Damage.Count > 0 || Heals.Count > 0 || TargetBuffs.Count > 0 || m_Removals.Count > 0 ||
                                        Maneuvers.Count > 0 || RestoresStatsOrLevels;

        public bool AnyTargetEffectApplies(AbilityData ability, UnitEntityData target)
        {
            return Damage.Any(d => AppliesTo(d, ability, target) != EffectApplies.No) ||
                   Heals.Any(h => AppliesTo(h, ability, target) != EffectApplies.No) ||
                   TargetBuffs.Any(b => BuffAppliesTo(b, ability, target) != EffectApplies.No) ||
                   m_Removals.Any(r => AppliesTo(r, ability, target) != EffectApplies.No) ||
                   Maneuvers.Any(m => AppliesTo(m.Action, ability, target) != EffectApplies.No) ||
                   StatDamageHeals.Any(s => AppliesTo(s, ability, target) != EffectApplies.No) ||
                   EnergyDrainHeals.Any(e => AppliesTo(e, ability, target) != EffectApplies.No);
        }

        private static readonly HashSet<BlueprintAbility> Described = new HashSet<BlueprintAbility>();

        /// <summary>★ v0.3.2: once per ability, what its buffs are made of (evidence for tuning from play logs).</summary>
        private readonly HashSet<string> m_ActionTypes = new HashSet<string>();
        private static readonly HashSet<BlueprintAbility> StructureDescribed = new HashSet<BlueprintAbility>();

        /// <summary>
        /// ★ v0.3.8: for abilities with no recognised effect (Coup de Grace was scored as "utility 1.0"): log once what the
        /// blueprint is made of, so a later version can value it from evidence instead of guesses.
        /// </summary>
        public void DescribeStructureOnce()
        {
            if (!StructureDescribed.Add(Blueprint)) return;
            try
            {
                var components = (Blueprint.ComponentsArray ?? new BlueprintComponent[0])
                    .Where(c => c != null).Select(c => c.GetType().Name).Distinct();
                Main.Log($"[Profile] {Blueprint.Name} ({Blueprint.AssetGuid}): no recognised effect - components=[{string.Join(",", components)}] " +
                         $"actions=[{string.Join(",", m_ActionTypes.OrderBy(t => t))}] range={Blueprint.Range} " +
                         $"fullRound={Blueprint.IsFullRoundAction} type={Blueprint.ActionType}");
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Profile] structure of {Blueprint.name}: {ex.Message}");
            }
        }

        public void DescribeOnce()
        {
            if (!Described.Add(Blueprint)) return;
            try
            {
                var parts = TargetBuffs.Concat(CasterBuffs).Distinct()
                    .Select(b => BuffEffectAnalyzer.Analyze(b).ToString()).ToList();
                if (RemovesAnything)
                    parts.Add($"removes {RemovedDescriptors}{(RemovedBuffs.Count > 0 ? " + " + string.Join(",", RemovedBuffs.Select(b => b.name)) : "")}");
                if (IsOneShot) parts.Add(BuffsLastOneRound ? "lasts 1 round" : "spent by next attack");
                // ★ v0.3.14: which conditions decide whether a target gets the buff (Seelah smote a Rat Swarm: either it is
                // evil in the game's data or Smite's evil check is not where the profile looks).
                foreach (var buff in TargetBuffs.Distinct())
                {
                    if (!m_BuffGuards.TryGetValue(buff, out var branches) || branches.Any(g => g.Length == 0)) continue;
                    parts.Add($"{buff.name} only if " + string.Join(" or ", branches.Select(guards => string.Join(" & ", guards.Select(g =>
                        (g.Branch ? "" : "not ") + (g.OnCaster ? "caster " : "") +
                        string.Join("+", (g.Checker?.Conditions ?? new Condition[0]).Where(c => c != null)
                                                                                  .Select(c => (c.Not ? "!" : "") + c.GetType().Name.Replace("ContextCondition", "")))))).Distinct()));
                }
                if (parts.Count > 0)
                    Main.Log($"[Profile] {Blueprint.Name}: {string.Join(" ; ", parts)}");
            }
            catch { }
        }

        #endregion

        #region Reflection helpers

        private static readonly Dictionary<Type, FieldInfo[]> ActionFields = new Dictionary<Type, FieldInfo[]>();
        private static readonly Dictionary<Type, FieldInfo[]> AbilityRefFields = new Dictionary<Type, FieldInfo[]>();
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private bool? m_SummonCatchesAllies;

        /// <summary>
        /// ★ v0.3.18 (test11): a creature it summons has an ability of its own that spawns an area able to affect its side
        /// (a Dretch's Stinking Cloud). The game's AI runs summons and casts such an area where the fight is, on the
        /// party's melee fighters too: Camellia was nauseated for five rounds and Seelah for six by the Dretch Orvath
        /// summoned to open every fight (0.3.18-test10 real-time log), and Orvath walked into its cloud in turn-based.
        /// Read from the creature's own facts (and the facts those add), one level deep.
        /// </summary>
        public bool SummonCatchesAllies
        {
            get
            {
                if (m_SummonCatchesAllies.HasValue) return m_SummonCatchesAllies.Value;
                bool found = false;
                try
                {
                    foreach (var creature in SummonedUnits)
                    {
                        var facts = new List<Kingmaker.Blueprints.Facts.BlueprintUnitFact>();
                        foreach (var fact in creature.AddFacts) if (fact != null) facts.Add(fact);
                        foreach (var fact in facts.ToList())
                            foreach (var add in fact.GetComponents<AddFacts>())
                                foreach (var more in add.Facts) if (more != null) facts.Add(more);
                        foreach (var ability in facts.OfType<BlueprintAbility>())
                        {
                            var run = ability.GetComponent<AbilityEffectRunAction>();
                            if (run?.Actions?.Actions != null && SpawnsAllyArea(run.Actions.Actions, 0)) { found = true; break; }
                        }
                        if (found) break;
                    }
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Profile] summoned creature abilities: {ex.Message}");
                }
                m_SummonCatchesAllies = found;
                return found;
            }
        }

        private static bool SpawnsAllyArea(GameAction[] actions, int depth)
        {
            if (actions == null || depth > 4) return false;
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (action is ContextActionSpawnAreaEffect spawn && spawn.AreaEffect != null && spawn.AreaEffect.CanTargetAllies)
                    return true;
                foreach (var child in ChildActionLists(action))
                    if (SpawnsAllyArea(child, depth + 1)) return true;
            }
            return false;
        }

        /// <summary>
        /// ★ Fusion coverage C9: an action inside an independent nested save (a ContextActionSavingThrow the cast rolls on top
        /// of its root save), and the branch of that save it runs on. Native: ContextActionSavingThrow rolls its own save - in
        /// a fused cast only with MakeSaveAlsoForMagicHack - at the cast's DC, and a ContextActionConditionalSaved inside it
        /// reads that save (MechanicsContext.SavingThrow is ContextData&lt;SavingThrowData&gt;.Current).
        /// </summary>
        internal sealed class NestedSave
        {
            internal ContextActionSavingThrow Save;
            internal FusionSavePath Path;
        }

        /// <summary>★ C9: the actions inside a nested save (null when there is none).</summary>
        internal Dictionary<GameAction, NestedSave> NestedSaves { get; private set; }
        /// <summary>★ C9: why a nested save is not read (its own DC, one inside another, a result read twice, half damage on it).</summary>
        internal string NestedSaveRefusal { get; private set; }
        /// <summary>★ Item reading S1b: whether the primary run action declared a root SavingThrowType.</summary>
        internal bool HasRootSave { get; private set; }
        /// <summary>★ Item reading S1b: actions inside a ContextActionSavingThrow when no root save was declared (kept separate from NestedSaves so control/kill scoring never double-multiplies).</summary>
        internal Dictionary<GameAction, NestedSave> ActionSaves { get; private set; }
        /// <summary>★ Item reading S1b: why an action-level save is not read.</summary>
        internal string ActionSaveRefusal { get; private set; }
        private static readonly System.Reflection.FieldInfo NestedSaveIncreases =
            HarmonyLib.AccessTools.Field(typeof(ContextActionSavingThrow), "m_ConditionalDCIncrease");

        private static bool HasReadableSaveDC(ContextActionSavingThrow save, bool allowSimpleCustom)
        {
            if (save.Type == SavingThrowType.Unknown || save.UseDCFromContextSavingThrow) return false;
            if (NestedSaveIncreases == null || NestedSaveIncreases.GetValue(save) is Array increases && increases.Length > 0) return false;
            if (!save.HasCustomDC) return true;
            return allowSimpleCustom && save.CustomDC != null &&
                   save.CustomDC.ValueType == ContextValueType.Simple && save.CustomDC.Value > 0;
        }

        private void ReadNestedSaves(GameAction[] actions, NestedSave nested, int depth, bool fusion)
        {
            if (actions == null || depth > 12) return;
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (nested != null)
                {
                    if (NestedSaves == null) NestedSaves = new Dictionary<GameAction, NestedSave>();
                    if (!NestedSaves.ContainsKey(action)) NestedSaves[action] = nested;
                    // Half damage on a save inside the scope halves on the nested save, which the root factor cannot say.
                    if (action is ContextActionDealDamage half && half.HalfIfSaved) NestedSaveRefusal = NestedSaveRefusal ?? "half damage on the nested save";
                }
                if (action is ContextActionSavingThrow save && (!fusion || save.MakeSaveAlsoForMagicHack))
                {
                    if (nested != null) { NestedSaveRefusal = NestedSaveRefusal ?? "a saving throw inside another"; continue; }
                    if (!HasReadableSaveDC(save, allowSimpleCustom: !fusion))
                    {
                        NestedSaveRefusal = NestedSaveRefusal ?? "nested save with a DC of its own";
                        continue;
                    }
                    ReadNestedSaves(save.Actions?.Actions, new NestedSave { Save = save, Path = FusionSavePath.Both }, depth + 1, fusion);
                    continue;
                }
                if (action is ContextActionConditionalSaved saved && nested != null)
                {
                    if (nested.Path != FusionSavePath.Both) { NestedSaveRefusal = NestedSaveRefusal ?? "a nested save's result read twice"; continue; }
                    ReadNestedSaves(saved.Failed?.Actions, new NestedSave { Save = nested.Save, Path = FusionSavePath.Failed }, depth + 1, fusion);
                    ReadNestedSaves(saved.Succeed?.Actions, new NestedSave { Save = nested.Save, Path = FusionSavePath.Passed }, depth + 1, fusion);
                    continue;
                }
                foreach (var child in ChildActionLists(action))
                    ReadNestedSaves(child, nested, depth + 1, fusion);
            }
        }

        private void ReadActionSaves(GameAction[] actions, NestedSave current, int depth)
        {
            if (actions == null || depth > 12) return;
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (current != null)
                {
                    if (ActionSaves == null) ActionSaves = new Dictionary<GameAction, NestedSave>();
                    if (!ActionSaves.ContainsKey(action)) ActionSaves[action] = current;
                }
                if (action is ContextActionSavingThrow save)
                {
                    if (current != null) { ActionSaveRefusal = ActionSaveRefusal ?? "a saving throw inside another"; continue; }
                    if (!HasReadableSaveDC(save, allowSimpleCustom: true))
                    {
                        ActionSaveRefusal = ActionSaveRefusal ?? "action save with an unreadable DC";
                        continue;
                    }
                    ReadActionSaves(save.Actions?.Actions, new NestedSave { Save = save, Path = FusionSavePath.Both }, depth + 1);
                    continue;
                }
                if (action is ContextActionConditionalSaved saved && current != null)
                {
                    if (current.Path != FusionSavePath.Both) { ActionSaveRefusal = ActionSaveRefusal ?? "an action save's result read twice"; continue; }
                    ReadActionSaves(saved.Failed?.Actions, new NestedSave { Save = current.Save, Path = FusionSavePath.Failed }, depth + 1);
                    ReadActionSaves(saved.Succeed?.Actions, new NestedSave { Save = current.Save, Path = FusionSavePath.Passed }, depth + 1);
                    continue;
                }
                foreach (var child in ChildActionLists(action))
                    ReadActionSaves(child, current, depth + 1);
            }
        }

        /// <summary>★ Fusion coverage C6: an ordinary spell's applications by the branch of its root save they run on.</summary>
        private Dictionary<GameAction, FusionSavePath> ordinaryRootPaths;

        private void ReadRootSavePaths(GameAction[] actions, FusionSavePath path, bool nested, int depth)
        {
            if (actions == null || depth > 12) return;
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (action is ContextActionApplyBuff)
                {
                    if (ordinaryRootPaths == null) ordinaryRootPaths = new Dictionary<GameAction, FusionSavePath>();
                    ordinaryRootPaths[action] = ordinaryRootPaths.TryGetValue(action, out var seen) && seen != path ? FusionSavePath.Both : path;
                }
                // Inside an independent nested save a ConditionalSaved reads that save, not the root (AbilityProfile.NestedSaves).
                if (action is ContextActionSavingThrow) { foreach (var child in ChildActionLists(action)) ReadRootSavePaths(child, path, true, depth + 1); continue; }
                if (action is ContextActionConditionalSaved saved && !nested && path == FusionSavePath.Both)
                {
                    ReadRootSavePaths(saved.Failed?.Actions, FusionSavePath.Failed, false, depth + 1);
                    ReadRootSavePaths(saved.Succeed?.Actions, FusionSavePath.Passed, false, depth + 1);
                    continue;
                }
                foreach (var child in ChildActionLists(action)) ReadRootSavePaths(child, path, nested, depth + 1);
            }
        }

        /// <summary>★ C6: the root-save branch an ordinary spell's application runs on (Both when on either, or unread).</summary>
        internal FusionSavePath OrdinaryRootPath(GameAction action) =>
            ordinaryRootPaths != null && action != null && ordinaryRootPaths.TryGetValue(action, out var path) ? path : FusionSavePath.Both;

        /// <summary>★ C9: the nested save <paramref name="action"/> runs under, and its branch; false outside one (or unread).</summary>
        internal bool TryNestedSave(GameAction action, out ContextActionSavingThrow save, out FusionSavePath path)
        {
            save = null;
            path = FusionSavePath.Both;
            if (NestedSaves == null || NestedSaveRefusal != null || action == null || !NestedSaves.TryGetValue(action, out var link)) return false;
            save = link.Save;
            path = link.Path;
            return true;
        }

        /// <summary>★ Item reading S1b: the action-level save <paramref name="action"/> runs under when no root save was declared, and its branch.</summary>
        internal bool TryActionSave(GameAction action, out ContextActionSavingThrow save, out FusionSavePath path)
        {
            save = null;
            path = FusionSavePath.Both;
            if (ActionSaves == null || ActionSaveRefusal != null || action == null || !ActionSaves.TryGetValue(action, out var link)) return false;
            save = link.Save;
            path = link.Path;
            return true;
        }

        internal static IEnumerable<GameAction[]> ChildActionLists(GameAction action)
        {
            var type = action.GetType();
            if (!ActionFields.TryGetValue(type, out var fields))
            {
                fields = AllFields(type).Where(f =>
                    f.FieldType == typeof(ActionList) ||
                    f.FieldType == typeof(GameAction[]) ||
                    typeof(GameAction).IsAssignableFrom(f.FieldType)).ToArray();
                ActionFields[type] = fields;
            }

            foreach (var f in fields)
            {
                object value;
                try { value = f.GetValue(action); } catch { continue; }
                switch (value)
                {
                    case ActionList list when list.Actions != null:
                        yield return list.Actions;
                        break;
                    case GameAction[] array:
                        yield return array;
                        break;
                    case GameAction single:
                        yield return new[] { single };
                        break;
                }
            }
        }

        private static IEnumerable<BlueprintAbility> ReferencedAbilities(GameAction action)
        {
            var type = action.GetType();
            if (!AbilityRefFields.TryGetValue(type, out var fields))
            {
                fields = AllFields(type).Where(f => f.FieldType == typeof(BlueprintAbilityReference)).ToArray();
                AbilityRefFields[type] = fields;
            }

            foreach (var f in fields)
            {
                BlueprintAbility bp = null;
                try { bp = (f.GetValue(action) as BlueprintAbilityReference)?.Get(); } catch { }
                if (bp != null) yield return bp;
            }
        }

        private static IEnumerable<FieldInfo> AllFields(Type type)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(Fields | BindingFlags.DeclaredOnly))
                    yield return f;
        }

        #endregion

        #region Control classification

        /// <summary>
        /// ★ v0.3.18 (test10): the buffs it puts on its targets impose no condition but a fall (Prone) - or none, the effect
        /// living in a component the AI does not read (Grease's buff knocks down from its own actions). An area of such an
        /// ability only hinders movement; one that holds (Entangled, CantMove), blinds or sickens does more.
        /// </summary>
        public bool OnlyKnocksDown => TargetBuffs.All(b => ConditionsOf(b).All(c => c == UnitCondition.Prone));

        /// <summary>
        /// ★ v0.3.18 (test10): the share of an enemy's worth per round that this buff takes while it lasts, on the
        /// engine's control scale (hard control 1, soft 0.4, a plain debuff 0.25): from its descriptor and conditions, as
        /// a profile classifies the buffs it applies.
        /// </summary>
        internal static float ControlShareOf(BlueprintBuff buff)
        {
            if (buff == null) return 0f;
            try
            {
                var strength = DescriptorControl(buff.GetComponent<SpellDescriptorComponent>()?.Descriptor.Value ?? SpellDescriptor.None);
                var s = BuffControl(buff);
                if (s > strength) strength = s;
                return strength == ControlStrength.Hard ? 1f : strength == ControlStrength.Soft ? 0.4f :
                       strength == ControlStrength.Minor ? 0.15f : 0.25f;
            }
            catch
            {
                return 0.25f;
            }
        }

        /// <summary>
        /// ★ v0.3.20 (test5): the control a descriptor alone says. Compulsion is how a spell works (it compels), not what
        /// it does: Bane and Bless carry it with Fear and Emotion, Hold Person with Paralysis, Daze with Daze. It counted
        /// as Charm (hard control), so the Neophyte Cleric's Bane (-1 to attacks and against fear) was valued as taking an
        /// enemy out of the fight - "Bane 24 on Seelah" made him twice as dangerous as his fellows (0.3.20-test4 log), and
        /// the party's own Bane counted the same. A compulsion's real effect is named by its other descriptors, its
        /// conditions or a faction change (<see cref="BuffControl"/>).
        /// </summary>
        private static ControlStrength DescriptorControl(SpellDescriptor descriptor) =>
            ClassifyControl(AbilityClassifier.AnalyzeCCTypeFromDescriptor(descriptor & ~SpellDescriptor.Compulsion));

        /// <summary>★ v0.3.20 (test5): the control a buff imposes by its conditions, or by turning its bearer to the
        /// caster's side (ChangeFaction: Dominate Person, whose descriptor is only Compulsion and Mind-Affecting).</summary>
        internal static ControlStrength BuffControl(BlueprintBuff buff)
        {
            var strength = ControlStrength.None;
            if (buff == null) return strength;
            if (buff.GetComponent<Kingmaker.UnitLogic.FactLogic.ChangeFaction>() != null) return ControlStrength.Hard;
            // ★ v0.3.21: Command (Flee, Approach): the game walks its bearer away from or up to the caster and takes it out
            // of its own control (SetFleeOrApproachLogic: UnitPartFleeOrApproach, PreventDirectControl) - its turn is lost.
            if (buff.GetComponent<SetFleeOrApproachLogic>() != null) return ControlStrength.Hard;
            foreach (var condition in ConditionsOf(buff))
            {
                var s = ClassifyCondition(condition);
                if (s > strength) strength = s;
            }
            return strength;
        }

        /// <summary>
        /// ★ v1.0.7 review3: the control <paramref name="buff"/> has over <paramref name="victim"/>: the conditions the victim is
        /// immune to take nothing from it (the game keeps the buff and ignores them). Without a victim, <see cref="BuffControl"/>.
        /// <paramref name="turns"/>: the share of its rounds it spends attacking whoever stands nearest (the game's confusion roll:
        /// one in four; AttackNearest: each).
        /// </summary>
        internal static ControlStrength BuffControlOver(BlueprintBuff buff, UnitEntityData victim, out float turns)
        {
            turns = 0f;
            var strength = ControlStrength.None;
            if (buff == null) return strength;
            if (buff.GetComponent<Kingmaker.UnitLogic.FactLogic.ChangeFaction>() != null || buff.GetComponent<SetFleeOrApproachLogic>() != null)
                return ControlStrength.Hard;
            foreach (var condition in ConditionsOf(buff))
            {
                if (victim?.Descriptor?.State?.HasConditionImmunity(condition) == true) continue;
                var s = ClassifyCondition(condition);
                if (s > strength) strength = s;
                if (condition == UnitCondition.AttackNearest) turns = 1f;
                else if (condition == UnitCondition.Confusion) turns = Math.Max(turns, 0.25f);
            }
            return strength;
        }

        /// <summary>★ v1.0.7 review3: the whole buff is conditions <paramref name="victim"/> is immune to.</summary>
        internal static bool OnlyImmuneConditions(BlueprintBuff buff, UnitEntityData victim)
        {
            var state = victim?.Descriptor?.State;
            if (buff?.ComponentsArray == null || state == null) return false;
            bool any = false;
            foreach (var component in buff.ComponentsArray)
            {
                UnitCondition condition;
                if (component == null || component is SpellDescriptorComponent) continue;
                if (component is AddCondition add) condition = add.Condition;
                else if (component is Kingmaker.Designers.Mechanics.Buffs.BuffStatusCondition status) condition = status.Condition;
                else return false;
                if (!state.HasConditionImmunity(condition)) return false;
                any = true;
            }
            return any;
        }

        // F2: a surviving application keeps its own conditions; immunity to one component cannot erase another buff.
        internal static ControlStrength BuffControlOn(BuffApplication occurrence, UnitEntityData target, out bool immuneConditions)
        {
            immuneConditions = false;
            if (occurrence.FixedControl != ControlStrength.None) return occurrence.FixedControl;
            bool any = false;
            var strength = ControlStrength.None;
            foreach (var condition in occurrence.Conditions ?? Array.Empty<UnitCondition>())
            {
                var part = ClassifyCondition(condition);
                if (part == ControlStrength.None) continue;
                any = true;
                if (!target.Descriptor.State.HasConditionImmunity(condition) && part > strength) strength = part;
            }
            immuneConditions = any && strength == ControlStrength.None;
            if (!any && occurrence.DescriptorStrength != ControlStrength.None)
            {
                immuneConditions = AbilityClassifier.HasCCImmunity(target, occurrence.DescriptorControl);
                if (!immuneConditions) return occurrence.DescriptorStrength;
            }
            return strength;
        }

        private static readonly FieldInfo CustomMeleeType = HarmonyLib.AccessTools.Field(typeof(AbilityCustomMeleeAttack), "m_Type");

        /// <summary>★ v0.3.21: the custom melee attack is the game's Devastating Blow (its type 1; the only one in 1.4).</summary>
        private static bool IsDevastatingBlow(AbilityCustomMeleeAttack melee)
        {
            if (melee == null || CustomMeleeType == null) return false;
            try { return Convert.ToInt32(CustomMeleeType.GetValue(melee)) == 1; }
            catch { return false; }
        }

        private static ControlStrength ClassifyControl(CCType cc)
        {
            if ((cc & CCType.HardCC) != 0) return ControlStrength.Hard;
            if ((cc & (CCType.Confusion | CCType.Daze | CCType.Charm | CCType.Nauseate)) != 0) return ControlStrength.Hard;
            if ((cc & (CCType.Blind | CCType.Slow | CCType.Entangle | CCType.MovementImpair)) != 0) return ControlStrength.Soft;
            // ★ v0.3.18 (test10): a fear descriptor alone is Shaken's (-2 to attacks and saves); real fear raises it by its
            // condition (Frightened, Cowering: hard control).
            if ((cc & CCType.Fear) != 0) return ControlStrength.Minor;
            return ControlStrength.None;
        }

        private static ControlStrength ClassifyCondition(UnitCondition condition)
        {
            switch (condition)
            {
                case UnitCondition.Sleeping:
                case UnitCondition.Paralyzed:
                case UnitCondition.Unconscious:
                case UnitCondition.Stunned:
                case UnitCondition.Helpless:
                case UnitCondition.CantAct:
                case UnitCondition.Confusion:
                case UnitCondition.Dazed:
                case UnitCondition.Petrified:
                case UnitCondition.Nauseated:
                case UnitCondition.Cowering:
                case UnitCondition.Frightened:
                    return ControlStrength.Hard;
                // ★ v0.3.18 (test10): -2 to attacks, saves and checks (Shaken, Sickened), -1 to attacks (Dazzled), -2 Str /
                // Dex (Fatigued): a penalty, not control. As soft control (0.4 x the enemy's worth a round, like Entangle or
                // Blindness) Demoralize beat attacks on adjacent enemies and was cast 52 times in one turn-based log, 62 in a
                // real-time one; Flare beat attacks too.
                case UnitCondition.Shaken:
                case UnitCondition.Sickened:
                case UnitCondition.Dazzled:
                case UnitCondition.Fatigued:
                // ★ v0.3.21 (gaps): half speed in a lingering area (Ice Storm, Stone Call, Tar Pool): it slows an approach,
                // nothing more - not the flat 0.25 of an unread debuff.
                case UnitCondition.DifficultTerrain:
                    return ControlStrength.Minor;
                case UnitCondition.Entangled:
                case UnitCondition.Slowed:
                case UnitCondition.Staggered:
                case UnitCondition.Blindness:
                case UnitCondition.Exhausted:
                case UnitCondition.Prone:
                case UnitCondition.CantMove:
                    return ControlStrength.Soft;
                default:
                    return ControlStrength.None;
            }
        }

        private static bool BuffKillsOnDeactivate(BlueprintBuff buff)
        {
            if (buff?.ComponentsArray == null) return false;
            try
            {
                foreach (var c in buff.ComponentsArray)
                {
                    if (c is AddFactContextActions act && ContainsKillAction(act.Deactivated?.Actions, 0))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static bool ContainsKillAction(GameAction[] actions, int depth)
        {
            if (actions == null || depth > 3) return false;
            foreach (var action in actions)
            {
                if (action is ContextActionKill) return true;
                if (action is Conditional cond &&
                    (ContainsKillAction(cond.IfTrue?.Actions, depth + 1) ||
                     ContainsKillAction(cond.IfFalse?.Actions, depth + 1)))
                    return true;
            }
            return false;
        }

        #endregion
    }
}
