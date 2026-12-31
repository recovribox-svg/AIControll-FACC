// ★ v1.0.4 (author request): what a weapon property does to an attack - special arrows, the properties of a bonded weapon, critical
// feats, a perfect strike - read from the native components, then priced on the attack routine the decision already read. The
// game's own estimate holds only part of it: an energy die is in the weapon's damage while its property is on, a bane, alignment or
// burst die never is (RulePrepareDamage, RuleDealDamage), and only the weapon's first packet is multiplied by a critical.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.Designers.Mechanics.WeaponEnchants;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;
using Kingmaker.View.Equipment;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>What one weapon enchantment, or a buff that puts it on, does: blueprint data only, no actor.</summary>
    internal sealed class WeaponEffect
    {
        internal sealed class Packet
        {
            public DamageTypeDescription Type;
            public DiceFormula Dice;
            public int Bonus;
            public ContextDiceValue Value;
            public ConditionsChecker Check;
            public bool CheckWielder, IsBane;
            public AlignmentComponent? Alignment;
            /// <summary>In the weapon's own damage while it is on (RuleCalculateWeaponStats), so in the engine's estimate.</summary>
            public bool InStats;
            public BlueprintUnitFact MaximizedBy;
        }

        internal sealed class Trigger
        {
            public AddInitiatorAttackWithWeaponTrigger Weapon;
            public AddInitiatorAttackRollTrigger Roll;
            /// <summary>The blueprint whose context gives its saves their DC.</summary>
            public BlueprintScriptableObject Source;
            public ActionList Actions => Weapon != null ? Weapon.Action : Roll?.Action;
        }

        public BlueprintScriptableObject Source;
        /// <summary>The enchantments it puts on the weapon (or itself) and its buff: what is left out of a price without it.</summary>
        public readonly HashSet<BlueprintScriptableObject> Blueprints = new HashSet<BlueprintScriptableObject>();
        public readonly List<Packet> Packets = new List<Packet>();
        public readonly List<WeaponEnergyBurst> Bursts = new List<WeaponEnergyBurst>();
        public readonly List<Trigger> Triggers = new List<Trigger>();
        public readonly List<WeaponConditionalEnhancementBonus> Banes = new List<WeaponConditionalEnhancementBonus>();
        public readonly List<AddOutgoingPhysicalDamageProperty> Properties = new List<AddOutgoingPhysicalDamageProperty>();
        public readonly List<AttackBonusAgainstFactOwner> AttackAgainst = new List<AttackBonusAgainstFactOwner>();
        public readonly List<DamageBonusAgainstFactOwner> DamageAgainst = new List<DamageBonusAgainstFactOwner>();
        public readonly List<string> Unread = new List<string>();
        public int Enhancement;
        /// <summary>Sneak attack dice given up for the effect (a thug's brutal beating).</summary>
        public int SneakDice;
        public bool EnhancementStacks;
        public bool Keen, Brilliant, Haste, IgnoresConcealment, Maximizes, GhostTouch;
        public int CritMultiplier, ExtraAttacks, FullAttackPenalty;
        public WeaponRangeType? Range;
        public BlueprintUnitFact PenaltyFact;
        public int PenaltyFactor = 1;
        public DoubleDamageDiceOnAttack DoubleDice;
        public KensaiPerfectStrike PerfectStrike;
        /// <summary>Only with the weapon the swordsaint chose.</summary>
        public KensaiPowerfulCrit PowerfulCrit;
        public MissAgainstFactOwner Misses;
        /// <summary>Armour class against whoever carries its mark (a defensive spin).</summary>
        public int GuardedArmor;
        /// <summary>The share of attacks made unseen (the target is denied its Dexterity).</summary>
        public float Unseen;
        /// <summary>A story item: it is for the creatures that carry one of these facts, nobody else.</summary>
        public List<BlueprintUnitFact> OnlyFor;

        /// <summary>Everything about it was read, and it does something to an attack.</summary>
        public bool Read => Unread.Count == 0 && HasEffect;

        public bool HasEffect => Packets.Count > 0 || Bursts.Count > 0 || Triggers.Count > 0 || Banes.Count > 0 || Properties.Count > 0 ||
                                 AttackAgainst.Count > 0 || DamageAgainst.Count > 0 || Enhancement > 0 || Keen || Brilliant || IgnoresConcealment ||
                                 Maximizes || CritMultiplier > 0 || ExtraAttacks > 0 || DoubleDice != null || GhostTouch || Unseen > 0f;

        public override string ToString()
        {
            var parts = new List<string>();
            foreach (var p in Packets) parts.Add($"{(p.Value != null ? "ranked" : p.Dice.ToString())} {(p.Type?.Type == DamageType.Energy ? p.Type.Energy.ToString() : p.Type?.Type.ToString())}" +
                                                 (p.Check?.Conditions?.Length > 0 ? " on some enemies" : p.Alignment != null ? $" against {p.Alignment}" : ""));
            if (Enhancement > 0) parts.Add($"+{Enhancement}");
            if (SneakDice != 0) parts.Add($"{SneakDice:+0;-0} sneak dice");
            if (Bursts.Count > 0) parts.Add("critical burst");
            if (Triggers.Count > 0) parts.Add($"{Triggers.Count} on a hit or miss");
            if (Banes.Count > 0) parts.Add("bane");
            if (AttackAgainst.Count + DamageAgainst.Count > 0) parts.Add("against marked creatures");
            if (Properties.Count > 0) parts.Add("damage properties");
            if (Keen) parts.Add("keen");
            if (Brilliant) parts.Add("ignores armour");
            if (IgnoresConcealment) parts.Add("ignores concealment");
            if (GhostTouch) parts.Add("ghost touch");
            if (CritMultiplier > 0) parts.Add($"critical x+{CritMultiplier}");
            if (ExtraAttacks > 0) parts.Add($"+{ExtraAttacks} attack{(Haste ? " as haste" : "")}");
            if (Maximizes) parts.Add("maximum damage");
            if (DoubleDice != null) parts.Add("double dice");
            if (Unseen > 0f) parts.Add("unseen shots");
            return string.Join("; ", parts);
        }
    }

    public static partial class CombatMath
    {
        private static readonly Dictionary<BlueprintScriptableObject, WeaponEffect> WeaponEffects =
            new Dictionary<BlueprintScriptableObject, WeaponEffect>();

        /// <summary>The effect of a weapon enchantment or of a toggle's buff, read once.</summary>
        internal static WeaponEffect WeaponEffectOf(BlueprintScriptableObject source)
        {
            if (source == null) return null;
            if (WeaponEffects.TryGetValue(source, out var known)) return known;
            var effect = new WeaponEffect { Source = source };
            try { ReadWeaponEffect(source, effect, 0); }
            catch (Exception ex) { effect.Unread.Add(ex.GetType().Name); }
            WeaponEffects[source] = effect;
            return effect;
        }

        /// <summary>What was read of a weapon enchantment or of a toggle's buff, for the audit: null when it does nothing.</summary>
        public static string DescribeWeaponEffect(BlueprintScriptableObject source, out List<string> unread)
        {
            var effect = WeaponEffectOf(source);
            unread = effect?.Unread ?? new List<string>();
            return effect == null || !effect.HasEffect ? null : effect.ToString();
        }

        private static void ReadWeaponEffect(BlueprintScriptableObject source, WeaponEffect e, int depth)
        {
            if (source == null || depth > 3 || !e.Blueprints.Add(source)) return;
            foreach (var raw in source.ComponentsArray)
            {
                if (raw == null) continue;
                switch (Analysis.StockComponents.Of(raw))
                {
                    // --- what puts the enchantment on ---
                    case BuffEnchantWornItem worn: ReadWeaponEffect(worn.Enchantment, e, depth + 1); break;
                    case BuffEnchantAnyWeapon any: ReadWeaponEffect(any.Enchantment, e, depth + 1); break;
                    case AddFactContextActions actions: ReadEnchantingActions(actions, e, depth); break;

                    // --- damage ---
                    case WeaponEnergyDamageDice energy:
                        e.Packets.Add(new WeaponEffect.Packet { Type = EnergyType(energy.Element), Dice = energy.EnergyDamageDice, InStats = true });
                        break;
                    case WeaponAngelDamageDice angel:
                        e.Packets.Add(new WeaponEffect.Packet
                        {
                            Type = EnergyType(angel.Element), Dice = angel.EnergyDamageDice, InStats = true, MaximizedBy = angel.MaximizeFeature?.Get()
                        });
                        break;
                    case WeaponConditionalDamageDice dice when dice.Damage != null:
                        e.Packets.Add(new WeaponEffect.Packet
                        {
                            Type = dice.Damage.TypeDescription, Dice = dice.Damage.Dice, Bonus = dice.Damage.Bonus, Check = dice.Conditions,
                            CheckWielder = dice.CheckWielder, IsBane = dice.IsBane
                        });
                        break;
                    case WeaponDamageAgainstAlignment against:
                        e.Packets.Add(new WeaponEffect.Packet { Type = EnergyType(against.DamageType), Value = against.Value, Alignment = against.EnemyAlignment });
                        e.Properties.Add(new AddOutgoingPhysicalDamageProperty { AddAlignment = true, Alignment = against.WeaponAlignment });
                        break;
                    case AdditionalDiceOnAttack extra when PlainExtraDice(extra):
                        e.Packets.Add(new WeaponEffect.Packet { Type = extra.DamageType, Value = extra.Value });
                        break;
                    case WeaponEnergyBurst burst: e.Bursts.Add(burst); break;
                    case DoubleDamageDiceOnAttack twice: e.DoubleDice = twice; break;
                    case KensaiPerfectStrike perfect: e.Maximizes = true; e.PerfectStrike = perfect; break;
                    case DamageBonusAgainstFactOwner damage: e.DamageAgainst.Add(damage); break;

                    // --- the attack roll and the critical ---
                    case WeaponEnhancementBonus enhancement:
                        e.Enhancement += enhancement.EnhancementBonus;
                        e.EnhancementStacks |= enhancement.Stack;
                        break;
                    case WeaponConditionalEnhancementBonus bane: e.Banes.Add(bane); break;
                    case AttackBonusAgainstFactOwner attack: e.AttackAgainst.Add(attack); break;
                    case WeaponCriticalEdgeIncrease _: e.Keen = true; break;
                    case WeaponCriticalMultiplierIncrease multiplier: e.CritMultiplier += multiplier.AdditionalMultiplier; break;
                    case KensaiPowerfulCrit powerful: e.CritMultiplier += 1; e.PowerfulCrit = powerful; break;
                    case WeaponExtraAttack more: e.ExtraAttacks += more.Number; e.Haste |= more.Haste; break;
                    case BuffExtraAttackWeaponSpecific more: e.ExtraAttacks += 1; e.Range = more.RangeType; break;
                    case BuffExtraAttackForFastBombs _: break;   // the same extra attack, for thrown bombs (an ability, priced apart)
                    case WeaponParametersAttackBonus penalty when penalty.OnlyForFullAttack && !penalty.UseContextIstead && !penalty.ScaleByBasicAttackBonus:
                        e.FullAttackPenalty += penalty.AttackBonus;
                        e.PenaltyFact = penalty.MultiplierFact;
                        e.PenaltyFactor = penalty.Multiplier;
                        break;
                    case BrilliantEnergy _: e.Brilliant = true; break;
                    case MissAgainstFactOwner misses: e.Misses = misses; break;
                    case IgnoreConcealment _: e.IgnoresConcealment = true; break;

                    // --- what damage reduction asks for ---
                    case WeaponMaterial material:
                        e.Properties.Add(new AddOutgoingPhysicalDamageProperty { AddMaterial = true, Material = material.Material });
                        break;
                    case WeaponAlignment alignment:
                        e.Properties.Add(new AddOutgoingPhysicalDamageProperty { AddAlignment = true, Alignment = alignment.Alignment });
                        break;
                    case WeaponReality reality: e.GhostTouch |= (reality.Reality & DamageRealityType.Ghost) != 0; break;
                    case AddOutgoingPhysicalDamageProperty property: e.Properties.Add(property); break;

                    // --- what a hit carries ---
                    case AddInitiatorAttackWithWeaponTrigger trigger: ReadTrigger(trigger, null, source, e); break;
                    case AddInitiatorAttackRollTrigger trigger when !trigger.OnlySpells: ReadTrigger(null, trigger, source, e); break;
                    case ACBonusAgainstBuffOwner guard: e.GuardedArmor += guard.Bonus; break;
                    case AddStatBonus bonus when bonus.Stat == Kingmaker.EntitySystem.Stats.StatType.SneakAttack && !bonus.ScaleByBasicAttackBonus:
                        e.SneakDice += bonus.Value;
                        break;

                    // --- numbers for the above, and nothing to an attack ---
                    case ContextRankConfig _:
                    case ContextCalculateSharedValue _:
                    case ContextAbilityParamsCalculator _:
                    case SpellDescriptorComponent _:
                    case SuppressBuffs _:
                    case RecalculateOnFactsChange _:
                    case CombatStateTrigger _:
                    case SuppressBane _:
                    case RemoveWhenCombatEnded _:
                        break;
                    default:
                        if (!QuietWeaponParts.Contains(raw.GetType().Name)) e.Unread.Add(raw.GetType().Name);
                        break;
                }
            }
        }

        /// <summary>Components without a part in an attack, by name (visuals, equipment bookkeeping).</summary>
        private static readonly HashSet<string> QuietWeaponParts = new HashSet<string>(StringComparer.Ordinal)
        {
            "AddStatBonusEquipment", "AddSpellImmunity", "ReplaceAsksList", "EquipmentRestrictionStat", "WeaponCategorySizeChange", "UniqueBuff"
        };

        private static DamageTypeDescription EnergyType(DamageEnergyType element) =>
            new DamageTypeDescription { Type = DamageType.Energy, Energy = element };

        private static bool PlainExtraDice(AdditionalDiceOnAttack d) =>
            !d.CriticalHit && !d.OnlyOnFirstAttack && !d.OnlyOnFirstHit && !d.OnlyOnFullAttack && !d.OnAttackOfOpportunity && !d.OnlySneakAttack &&
            !d.NotSneakAttack && !d.ReduceHPToZero && !d.CheckDistance && !d.NotExtraAttack && !d.OnCharge && !d.MainDamageTypeUse && d.DamageType != null &&
            d.Value != null;

        /// <summary>A buff that enchants the wielder's weapon by actions (the quivers of the later chapters).</summary>
        private static void ReadEnchantingActions(AddFactContextActions actions, WeaponEffect e, int depth)
        {
            foreach (var action in actions.Activated?.Actions ?? Array.Empty<GameAction>())
            {
                if (action == null || action is ContextActionSpawnFx) continue;
                if (action is ContextActionEnchantWornItem enchant && enchant.ToCaster) ReadWeaponEffect(enchant.Enchantment, e, depth + 1);
                else if (action is ContextActionRemoveBuff || action is ContextActionApplyBuff) continue;   // its own bookkeeping
                else e.Unread.Add(action.GetType().Name);
            }
            // Putting the same enchantment on again each round adds nothing (the dwarven full helm).
            if ((actions.NewRound?.Actions ?? Array.Empty<GameAction>()).Any(a => !(a is ContextActionEnchantWornItem again && e.Blueprints.Contains(again.Enchantment))))
                e.Unread.Add("NewRound actions");
        }

        private static void ReadTrigger(AddInitiatorAttackWithWeaponTrigger weapon, AddInitiatorAttackRollTrigger roll,
                                        BlueprintScriptableObject source, WeaponEffect e)
        {
            if (weapon != null && (weapon.OnMiss || weapon.ActionsOnInitiator && !weapon.TriggerBeforeAttack || weapon.ReduceHPToZero ||
                                   weapon.DamageMoreTargetMaxHP || weapon.OnAttackOfOpportunity || weapon.OnCharge))
            {
                e.Unread.Add("trigger condition");
                return;
            }
            if (roll != null && (roll.OnOwner || roll.OnlyMiss)) { e.Unread.Add("trigger condition"); return; }
            var actions = weapon != null ? weapon.Action : roll.Action;
            float unseen = weapon != null && weapon.TriggerBeforeAttack ? UnseenShare(actions, 0) : 0f;
            if (unseen > 0f) { e.Unseen = Math.Max(e.Unseen, unseen); return; }
            if (IsStory(actions, out var facts)) { e.OnlyFor = facts; return; }
            e.Triggers.Add(new WeaponEffect.Trigger { Weapon = weapon, Roll = roll, Source = source });
        }

        /// <summary>The chance the actions make the shooter invisible for the shot (the Druchite quiver: one of two branches).</summary>
        private static float UnseenShare(ActionList list, int depth)
        {
            if (list?.Actions == null || depth > 5) return 0f;
            float share = 0f;
            foreach (var action in list.Actions)
                switch (action)
                {
                    case ContextActionApplyBuff apply when apply.Buff != null && apply.Buff.ComponentsArray.Any(c => c is BuffInvisibility):
                        return 1f;
                    // The branch for the owner of the matching armour is an extra; the common one counts.
                    case Conditional conditional:
                        share = Math.Max(share, Math.Min(Positive(UnseenShare(conditional.IfTrue, depth + 1)), Positive(UnseenShare(conditional.IfFalse, depth + 1))));
                        break;
                    case ContextActionRandomize _: share = Math.Max(share, 0.5f); break;
                }
            return share > 1f ? 0f : share;
        }

        private static float Positive(float share) => share > 0f ? share : 2f;

        /// <summary>The actions tell a story when they hit a creature that carries a certain fact (an etude, a flag): the item is
        /// for that creature.</summary>
        private static bool IsStory(ActionList list, out List<BlueprintUnitFact> facts)
        {
            facts = null;
            var found = new List<BlueprintUnitFact>();
            bool story = false;
            WalkStory(list, found, ref story, 0);
            if (!story || found.Count == 0) return false;
            facts = found;
            return true;
        }

        private static void WalkStory(ActionList list, List<BlueprintUnitFact> facts, ref bool story, int depth)
        {
            if (list?.Actions == null || depth > 8) return;
            foreach (var action in list.Actions)
            {
                if (action is Conditional c)
                {
                    foreach (var condition in c.ConditionsChecker?.Conditions ?? Array.Empty<Condition>())
                        if (condition is ContextConditionHasFact has && !has.Not && has.Fact != null) facts.Add(has.Fact);
                    WalkStory(c.IfTrue, facts, ref story, depth + 1);
                    WalkStory(c.IfFalse, facts, ref story, depth + 1);
                }
                else if (action != null && !(action is ContextAction)) story = true;
            }
        }

        // --- the price on a routine ---

        private static readonly Dictionary<string, WeaponChange> WeaponChanges = new Dictionary<string, WeaponChange>();
        private static int s_WeaponChangesFrame = -1;

        internal static void ClearWeaponEffectReads()
        {
            WeaponChanges.Clear();
            s_WeaponChangesFrame = -1;
            ClearEnhancedHits();
        }

        /// <summary>The effect is on <paramref name="weapon"/> (or on the wielder) now.</summary>
        internal static bool WeaponEffectActive(WeaponEffect e, UnitEntityData unit, ItemEntityWeapon weapon)
        {
            if (e == null || weapon == null) return false;
            if (e.Source is BlueprintItemEnchantment enchantment) return weapon.HasEnchantment(enchantment);
            return e.Source is BlueprintBuff buff && unit.Buffs.HasFact(buff);
        }

        /// <summary>
        /// What <paramref name="e"/> gives an attack of <paramref name="unit"/> with <paramref name="weapon"/> on
        /// <paramref name="target"/>: <paramref name="present"/> only the part the engine's estimate holds while it is on, else
        /// all of it. Read once a frame.
        /// </summary>
        private static WeaponChange WeaponChangeOf(WeaponEffect e, UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, bool present)
        {
            int frame = Time.frameCount;
            if (frame != s_WeaponChangesFrame) { WeaponChanges.Clear(); s_WeaponChangesFrame = frame; }
            string key = $"{e.Source.AssetGuid}|{unit.UniqueId}|{target.UniqueId}|{weapon.UniqueId}|{(present ? 1 : 0)}";
            if (WeaponChanges.TryGetValue(key, out var known)) return known;
            var change = new WeaponChange();
            try { change = ReadWeaponChange(e, unit, target, weapon, present); }
            catch (Exception ex)
            {
                AbilityDiscovery.ReportOnce($"weapon-effect|{e.Source.AssetGuid}|{ex.GetType().Name}|{CombatMemory.Fight}",
                    () => $"[Weapon] {e.Source.name}: not priced ({ex.GetType().Name} at {ThrownAt(ex)})");
            }
            if (WeaponChanges.Count > 1024) WeaponChanges.Clear();
            WeaponChanges[key] = change;
            return change;
        }

        private static WeaponChange ReadWeaponChange(WeaponEffect e, UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, bool present)
        {
            var change = new WeaponChange();
            var enchantment = e.Source as BlueprintItemEnchantment;
            bool active = WeaponEffectActive(e, unit, weapon);
            MechanicsContext context = null;
            MechanicsContext Context() => context ?? (context = EffectContext(e.Source, unit, target));
            bool banes = !weapon.Enchantments.Any(x => x?.Blueprint != null && x.Blueprint.ComponentsArray.Any(c => c is SuppressBane));

            int enhancement = 0;
            if (e.Enhancement > 0)
                enhancement += active ? e.EnhancementStacks ? e.Enhancement : 0   // one that does not stack hides behind the weapon's own
                    : WeaponEffectRules.Enhancement(e.Enhancement, e.EnhancementStacks, Kingmaker.Designers.GameHelper.GetItemEnhancementBonus(weapon));
            if (!present)
                foreach (var bane in e.Banes)
                    if ((!bane.IsBane || banes) && Holds(bane.Conditions, Context(), bane.CheckWielder ? unit : target)) enhancement += bane.EnhancementBonus;
            change.Attack += enhancement;
            change.Flat += enhancement;
            change.Enhancement = enhancement;
            // The game counts every enchantment's cost toward the weapon's magic (ItemEntity.EnchantmentValue): speed alone makes it magic.
            change.Magic = Math.Max(enhancement, e.Enhancement) + EnchantmentCostOf(e);

            foreach (var packet in e.Packets)
            {
                if (present && !packet.InStats || packet.IsBane && !banes) continue;
                if (packet.Alignment.HasValue && !target.Descriptor.Alignment.ValueRaw.HasComponent(packet.Alignment.Value)) continue;
                if (packet.Check != null && !Holds(packet.Check, Context(), packet.CheckWielder ? unit : target)) continue;
                var dice = packet.Dice;
                int bonus = packet.Bonus;
                if (packet.Value != null)
                {
                    dice = new DiceFormula(packet.Value.DiceCountValue.Calculate(Context()), packet.Value.DiceType);
                    bonus = packet.Value.BonusValue.Calculate(Context());
                }
                bool maximized = packet.MaximizedBy != null && unit.Descriptor.HasFact(packet.MaximizedBy);
                if (packet.Type != null && packet.Type.Type == DamageType.Physical)
                {
                    float average = maximized ? dice.MaxValue(bonus) : Average(dice) + bonus;
                    if (present) change.PerHit += average; else change.ExtraPhysical += average;
                    continue;
                }
                float dealt = PacketDamage(unit, target, weapon, packet.Type, dice, bonus, maximized);
                if (present) change.PerHit += dealt; else change.Extra += dealt;
            }
            if (!present)
                foreach (var burst in e.Bursts)
                    change.Burst += PacketDamage(unit, target, weapon, EnergyType(burst.Element), new DiceFormula(1, burst.Dice), 0, false);

            foreach (var against in e.DamageAgainst)
                if (!present && against.CheckedFact != null && target.Descriptor.HasFact(against.CheckedFact))
                    change.Flat += against.DamageBonus + (against.Bonus?.Calculate(Context()) ?? 0);
            foreach (var against in e.AttackAgainst)
                if (against.CheckedFact != null && target.Descriptor.HasFact(against.CheckedFact) != against.Not)
                    change.Attack += against.AttackBonus + (against.Bonus?.Calculate(Context()) ?? 0);

            if (e.Keen && !(present && OtherKeen(e, unit, weapon))) change.Keen = 1;
            change.CritMultiplier = e.PowerfulCrit == null || IsChosenWeapon(e.PowerfulCrit.ChosenWeaponBlueprint, unit, weapon) ? e.CritMultiplier : 0;
            if (e.ExtraAttacks > 0 && (e.Range == null || e.Range.Value.IsSuitableWeapon(weapon)))
                change.Attacks = e.ExtraAttacks;
            // ★ v1.0.6 (audit 4): never in the estimate, on or not: its armour class is asked without a weapon as the reason, and its
            // misses belong to the attack roll. Taking them out of an active one made it hit undead it always misses.
            if (e.Brilliant && !present)
            {
                change.ArmorDrop += ArmourAgainstBrilliant(target);
                if (e.Misses != null && e.Misses.Facts.Any(f => f != null && target.Descriptor.HasFact(f))) change.Misses = 1;
            }
            if (e.IgnoresConcealment && !present) change.IgnoresConcealment = 1;
            // A material, an alignment or ghost touch: what the estimate holds of it while it is on, and what it would still add
            // (an alignment property's own alignment is never in the estimate: the game adds it as the damage is prepared).
            if (active) change.Through += PropertyLoss(e, unit, target, weapon);
            if (!present) change.Through += PropertyGain(e, unit, target, weapon);

            if (!present && e.Unseen > 0f)
            {
                int flat = target.Stats.AC.FlatFooted, now = target.Stats.AC.ModifiedValue;
                change.Attack += e.Unseen * Math.Max(0, now - flat);
                int sneak = SafeStat(unit.Stats.SneakAttack);
                if (sneak > 0 && !ImmuneToPrecision(target, weapon)) change.Extra += e.Unseen * 3.5f * sneak;
            }
            return change;
        }

        private static int EnchantmentCostOf(WeaponEffect e)
        {
            int cost = 0;
            foreach (var blueprint in e.Blueprints)
                if (blueprint is BlueprintItemEnchantment enchantment) cost += enchantment.EnchantmentCost;
            return cost;
        }

        /// <summary>What a material, an alignment or ghost touch gives back of a hit: the game's damage rule with and without it.</summary>
        private static float PropertyGain(WeaponEffect e, UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon)
        {
            float best = 0f;
            foreach (var property in e.Properties)
                best = Math.Max(best, DamagePropertyGain(unit, target, weapon, property));
            if (e.GhostTouch && GhostHalves(target, weapon))
            {
                var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                var hit = ReadHitOnTarget(unit, target, weapon, stats);
                if (hit.Read) best = Math.Max(best, hit.Damage);   // halved now, whole with it
            }
            return best;
        }

        /// <summary>What a hit loses without a material, alignment or ghost touch that is on.</summary>
        private static float PropertyLoss(WeaponEffect e, UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon)
        {
            if (e.Properties.Count == 0 && !e.GhostTouch ||
                target.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>() == null && !ModdedDamageReduction.Has(target) &&
                !HasFactComponent<AddIncorporealDamageDivisor>(target)) return 0f;
            var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
            var now = ReadHitOnTarget(unit, target, weapon, stats);
            var kept = s_LeftOut;
            s_LeftOut = e.Blueprints;
            try
            {
                var then = ReadHitOnTarget(unit, target, weapon, stats, cache: false);
                return now.Read && then.Read ? Math.Max(0f, now.Damage - then.Damage) : 0f;
            }
            finally { s_LeftOut = kept; }
        }

        /// <summary>The mean of the least and the most the game's damage rule lets through of one packet of the weapon.</summary>
        private static float PacketDamage(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, DamageTypeDescription type,
                                          DiceFormula dice, int bonus, bool maximized)
        {
            if (type == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < 2; i++)
            {
                var damage = type.CreateDamage(dice, bonus);
                damage.CalculationType.Set(i == 0 && !maximized ? DamageCalculationType.Minimized : DamageCalculationType.Maximized, null);
                var rule = DamagePreview.Calculate(unit, target, new DamageBundle(weapon, damage));
                foreach (var part in rule.CalculatedDamage) sum += part.FinalValue;
            }
            return Math.Max(0f, sum / 2f);
        }

        /// <summary>The context the effect's own numbers are read in: its caster is the wielder, its saves use its blueprint's DC.</summary>
        internal static MechanicsContext EffectContext(BlueprintScriptableObject source, UnitEntityData unit, UnitEntityData target)
        {
            var context = new MechanicsContext(unit, unit.Descriptor, source, null, new Kingmaker.Utility.TargetWrapper(target ?? unit));
            context.Recalculate();
            context.RecalculateAbilityParams();   // ForcefulPush sets its DC from a shared value: once more, after it is known
            return context;
        }

        private static bool Holds(ConditionsChecker check, MechanicsContext context, UnitEntityData target)
        {
            if (check?.Conditions == null || check.Conditions.Length == 0) return true;
            return AbilityProfile.TryReadConditions(check, context, target, out bool yes) && yes;
        }

        /// <summary>The critical range is doubled by something besides <paramref name="e"/>.</summary>
        private static bool OtherKeen(WeaponEffect e, UnitEntityData unit, ItemEntityWeapon weapon)
        {
            foreach (var x in weapon.Enchantments)
                if (x?.Blueprint != null && !e.Blueprints.Contains(x.Blueprint) && x.Blueprint.ComponentsArray.Any(c => c is WeaponCriticalEdgeIncrease)) return true;
            foreach (var fact in unit.Facts.List)
            {
                var parts = fact?.Active == true && !e.Blueprints.Contains(fact.Blueprint as BlueprintScriptableObject) ? fact.Blueprint?.ComponentsArray : null;
                if (parts == null) continue;
                foreach (var c in parts)
                {
                    string name = c?.GetType().Name;
                    if (name != null && (name.Contains("CriticalEdge") || name.Contains("ImprovedCritical")) && name != nameof(WeaponCriticalEdgeIncrease)) return true;
                }
            }
            return false;
        }

        private static readonly Dictionary<UnitEntityData, KeyValuePair<int, int>> s_Hasted = new Dictionary<UnitEntityData, KeyValuePair<int, int>>();

        /// <summary>Haste attacks the routine has now (they never add up: the game takes the most).</summary>
        internal static int HasteAttacks(UnitEntityData unit)
        {
            if (s_Hasted.TryGetValue(unit, out var known) && known.Key == Time.frameCount) return known.Value;
            int attacks = 0;
            try { attacks = Rulebook.Trigger(new RuleCalculateAttacksCount(unit)).Result.PrimaryHand.HasteAttacks; } catch { }
            if (s_Hasted.Count > 64) s_Hasted.Clear();
            s_Hasted[unit] = new KeyValuePair<int, int>(Time.frameCount, attacks);
            return attacks;
        }

        /// <summary>
        /// The quote with <paramref name="on"/> the effects that would be on, of <paramref name="all"/> the ones being chosen
        /// between: those that are on now are taken out of the routine first. Null when the routine is no longer this frame's.
        /// </summary>
        internal static WeaponAttackEstimate RepriceWeaponEffects(WeaponAttackEstimate est, UnitEntityData target, bool full,
            IReadOnlyList<WeaponEffect> all, IReadOnlyList<WeaponEffect> on, Func<ItemEntityWeapon, int, KeyValuePair<int, float>> delta)
        {
            var routine = est?.RoutineIdentity as AttackRoutine;
            var unit = est?.Attacker;
            if (routine == null || unit == null || routine.Lines.Count == 0 || est.LineHits == null || est.LineHits.Length != routine.Lines.Count) return null;
            var result = est.Copy();
            int count = routine.Lines.Count;
            result.LineHits = new float[count];
            result.LineMisses = new float[count];
            result.LineCrits = new float[count];
            result.WithoutSources = new HashSet<BlueprintScriptableObject>(est.WithoutSources ?? Enumerable.Empty<BlueprintScriptableObject>());
            foreach (var e in all) result.WithoutSources.UnionWith(e.Blueprints);
            float unconcealed = -1f;
            float total = 0f, noHit = 1f;
            for (int i = 0; i < count; i++)
            {
                var line = routine.Lines[i];
                var change = new WeaponChange();
                foreach (var e in all)
                {
                    bool active = WeaponEffectActive(e, unit, line.Weapon), wanted = on.Contains(e);
                    // ★ v1.0.6 (audit 13): out of the attacks it is in: an off-hand's own flaming is not the choice's.
                    if (!WeaponEffectReaches(e, line.Weapon, routine.FirstWeapon)) continue;
                    if (active) change.Add(WeaponChangeOf(e, unit, target, line.Weapon, present: true), -1f);
                    if (!wanted) continue;
                    change.Add(WeaponChangeOf(e, unit, target, line.Weapon, present: false));
                    AddLineEffects(e, unit, line, i, full, ref change);
                }
                if (change.IgnoresConcealment > 0 && unconcealed < 0f)
                {
                    LandsPastDefences(unit, target, out float pass);
                    unconcealed = pass > 0f ? Math.Min(1f, est.RoutineLands / pass) : est.RoutineLands;
                }
                var mode = delta?.Invoke(line.Weapon, line.Index) ?? new KeyValuePair<int, float>(0, 0f);
                var known = new WeaponLine
                {
                    AttackBonus = line.AttackBonus, ArmorClass = line.ArmorClass, Raw = line.RawPerHit, GameHit = line.GameHit, Reduction = line.DamageReduction,
                    PhysicalFactor = line.PhysicalFactor, BladeBlast = line.BladeBlast, Sneak = line.Sneak, Threat = line.ThreatChance, Keep = line.Keep,
                    CritMultiplier = line.CritMultiplier, Doubled = line.DoubledRange
                };
                // ★ v1.0.6: +3 is cold iron to a demon's damage reduction, and losing it is as much a loss.
                if ((change.Enhancement != 0 || change.Magic != 0) &&
                    EnhancedHitChange(unit, target, line.Weapon, change.Enhancement, change.Magic) is float enhanced)
                    change.Through = WeaponEffectRules.Joined(change.Through, WeaponEffectRules.EnhancementThrough(known, change.Enhancement, enhanced));
                float damage = WeaponEffectRules.Line(known, change, mode.Key, mode.Value, est.RoutineLands, unconcealed, out float hit, out float perHit, out float crit);
                // The attack is reached as often as in the quote (a grapple can end the routine early).
                float before = HitProbability(line.AttackBonus + mode.Key, line.ArmorClass) * est.RoutineLands;
                float reached = before > 0f ? Math.Min(1f, est.LineHits[i] / before) : 1f;
                float times = 1f;
                if (full && i == 0 && change.Attacks != 0f) times += ExtraAttacksOf(change, all, on, unit, line.Weapon);
                times = Math.Max(0f, times);
                result.LineHits[i] = hit * reached * times;
                result.LineMisses[i] = (1f - hit) * reached * times;
                result.LineCrits[i] = crit * reached * times;
                total += damage * reached * times;
                noHit *= (float)Math.Pow(1f - hit, times);
                if (i == 0)
                {
                    result.FirstHitChance = hit;
                    result.FirstPerHit = perHit;
                    result.FirstCritChance = crit;
                }
                else if (i == 1) { result.SecondHitChance = hit; result.SecondPerHit = perHit; }
            }
            result.ExpectedDamage = total;
            result.AnyHitChance = 1f - noHit;
            return result;
        }

        /// <summary>
        /// How often <paramref name="trigger"/> fires in the routine of <paramref name="est"/> (a repriced quote): its hits, attacks
        /// or criticals with a weapon the trigger accepts (AbstractWeaponTrigger.IsSuitable).
        /// </summary>
        internal static float TriggerFires(WeaponAttackEstimate est, WeaponEffect effect, WeaponEffect.Trigger trigger, bool full)
        {
            var routine = est?.RoutineIdentity as AttackRoutine;
            if (routine == null || est.LineHits == null || est.LineCrits == null) return 0f;
            var weapon = trigger.Weapon;
            var roll = trigger.Roll;
            float fires = 0f, noneYet = 1f;
            for (int i = 0; i < routine.Lines.Count; i++)
            {
                var line = routine.Lines[i];
                if (line.Weapon == null || !WeaponEffectReaches(effect, line.Weapon, routine.FirstWeapon)) continue;
                float hits = est.LineHits[i], attacks = hits + (est.LineMisses?[i] ?? 0f), crits = est.LineCrits[i];
                float chance;
                bool firstHitOnly = false;
                if (weapon != null)
                {
                    if (weapon.OnlyOnFullAttack && !full || weapon.OnlyOnFirstAttack && i > 0 || !RiderSuitsBlueprint(weapon, line.Weapon.Blueprint) ||
                        weapon.DuelistWeapon && !IsDuelistWeapon(est.Attacker, line.Weapon) || weapon.OnlySneakAttack && !(line.Sneak > 0f) ||
                        weapon.NotSneakAttack && line.Sneak > 0f) continue;
                    chance = weapon.CriticalHit ? crits : weapon.OnlyNatural20 ? hits > 0f ? 0.05f * attacks : 0f :
                             weapon.NotCriticalHit ? hits - crits : weapon.OnlyHit ? hits : attacks;
                    firstHitOnly = weapon.OnlyOnFirstHit;
                }
                else
                {
                    if (roll.CheckWeapon && line.Weapon.Blueprint.Category != roll.WeaponCategory || roll.SneakAttack && !(line.Sneak > 0f)) continue;
                    chance = roll.CriticalHit ? crits : roll.OnlyNatural20 ? 0.05f * attacks : roll.OnlyHit ? hits : attacks;
                }
                if (firstHitOnly)
                {
                    float p = Math.Min(1f, chance);
                    fires += noneYet * p;
                    noneYet *= 1f - p;
                }
                else fires += chance;
            }
            return fires;
        }

        /// <summary>The hits of an attack that carry sneak attack dice.</summary>
        internal static float SneakHits(WeaponAttackEstimate est)
        {
            var routine = est?.RoutineIdentity as AttackRoutine;
            if (routine == null || est.LineHits == null) return 0f;
            float hits = 0f;
            for (int i = 0; i < routine.Lines.Count; i++)
                if (routine.Lines[i].Sneak > 0f) hits += est.LineHits[i];
            return hits;
        }

        /// <summary>The weapons a duelist's strikes work with (AbstractWeaponTrigger.DuelistWeapon).</summary>
        private static bool IsDuelistWeapon(UnitEntityData unit, ItemEntityWeapon weapon)
        {
            var category = weapon.Blueprint.Category;
            return category.HasSubCategory(WeaponSubCategory.Light) || category.HasSubCategory(WeaponSubCategory.OneHandedPiercing) ||
                   (bool)unit.State.Features.DuelingMastery && category == WeaponCategory.DuelingSword ||
                   unit.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageGrace>()?.HasEntry(category) == true;
        }

        /// <summary>The enchantment sits on the first weapon; a buff's own components work for the weapon they name.</summary>
        private static bool WeaponEffectReaches(WeaponEffect e, ItemEntityWeapon weapon, ItemEntityWeapon first) =>
            weapon != null && (ReferenceEquals(weapon, first) || e.Blueprints.Count == 1 && e.Source is BlueprintBuff);

        /// <summary>What depends on the place of the attack in the routine: a full-attack penalty, a first attack's doubled dice, a
        /// perfect strike.</summary>
        private static void AddLineEffects(WeaponEffect e, UnitEntityData unit, AttackLine line, int index, bool full, ref WeaponChange change)
        {
            if (full && e.FullAttackPenalty != 0 && (e.Range == null || e.Range.Value.IsSuitableWeapon(line.Weapon)))
                change.Attack += e.FullAttackPenalty * (e.PenaltyFact != null && unit.Descriptor.HasFact(e.PenaltyFact) ? e.PenaltyFactor : 1);
            var twice = e.DoubleDice;
            if (twice != null && (!twice.OnlyOnFullAttack || full) && (!twice.OnlyOnFirstAttack || index == 0) && !twice.CriticalHit &&
                (twice.WeaponType == null || line.Weapon.Blueprint.Type == twice.WeaponType))
                change.Flat += Average(line.Weapon.Blueprint.BaseDamage);
            if (e.PerfectStrike != null && IsChosenWeapon(e.PerfectStrike.ChosenWeaponBlueprint, unit, line.Weapon))
            {
                var dice = line.Weapon.Blueprint.BaseDamage;
                change.Flat += dice.MaxValue(0) - Average(dice);
            }
        }

        private static bool IsChosenWeapon(Kingmaker.Blueprints.Classes.Selection.BlueprintParametrizedFeature chosen, UnitEntityData unit, ItemEntityWeapon weapon)
        {
            try
            {
                return KensaiChosenWeapon.CheckWeaponEquipped(unit.Descriptor, chosen) &&
                       weapon.Blueprint.Category == KensaiChosenWeapon.GetChosenWeapon(unit.Descriptor, chosen);
            }
            catch { return false; }
        }

        /// <summary>★ v1.0.6 (audit 13): the unit is hasted by something else than <paramref name="e"/>: switching that off costs no attack.</summary>
        private static bool HastedBesides(UnitEntityData unit, WeaponEffect e)
        {
            foreach (var fact in unit.Facts.List)
                if (fact != null && fact.IsActive && fact.Blueprint?.ComponentsArray != null && !e.Blueprints.Contains(fact.Blueprint))
                    foreach (var c in fact.Blueprint.ComponentsArray)
                        if (c is Kingmaker.Designers.Mechanics.Buffs.BuffExtraAttack extra && extra.Haste) return true;
            var weapon = unit.Body?.PrimaryHand?.MaybeWeapon;
            if (weapon != null)
                foreach (var enchantment in weapon.Enchantments)
                    if (enchantment?.Blueprint?.ComponentsArray != null && !e.Blueprints.Contains(enchantment.Blueprint))
                        foreach (var c in enchantment.Blueprint.ComponentsArray)
                            if (c is WeaponExtraAttack more && more.Haste) return true;
            return false;
        }

        /// <summary>Attacks the options add to, or take from, the routine: haste never comes twice.</summary>
        private static float ExtraAttacksOf(in WeaponChange change, IReadOnlyList<WeaponEffect> all, IReadOnlyList<WeaponEffect> on,
                                            UnitEntityData unit, ItemEntityWeapon weapon)
        {
            float more = 0f;
            foreach (var e in all)
            {
                if (e.ExtraAttacks <= 0 || e.Range != null && !e.Range.Value.IsSuitableWeapon(weapon)) continue;
                bool active = WeaponEffectActive(e, unit, weapon), wanted = on.Contains(e);
                if (active == wanted) continue;
                if (e.Haste && (active ? HastedBesides(unit, e) : HasteAttacks(unit) > 0)) continue;
                more += (wanted ? 1f : -1f) * e.ExtraAttacks;
            }
            return more;
        }
    }
}
