// ★ v0.3.28 test 14 (author's request: Mandragora swarm poison and weapon poisons): what an enemy's weapon hits and a swarm's
// rounds do beyond their hit-point damage, read from the actions the game runs:
//   - a weapon hit: AddInitiatorAttackWithWeaponTrigger (on hit, actions on the target) on the attacker's facts - a giant
//     spider's bite: a Fortitude save (the fact's DC: ContextCalculateAbilityParams, Constitution), on a failure
//     GiantSpiderPoisonBuff (BuffPoisonStatDamage: 1d2 Strength, 4 ticks, cured by 1 save); a Shadow's 1d6 Strength;
//   - a swarm's round: AddFactContextActions.NewRound with ContextActionSwarmAttack on the swarm's own facts - the Mandragora
//     swarm's 5d6, a Fortitude save or Nauseated for a round, and a Fortitude save or MandragoraSwarmPoisonBuff, whose every
//     round is a save, then Constitution damage and Confusion.
// The walk follows the game's structure: a saving throw (ContextActionSavingThrow, its fact's DC or a custom one) splits
// ContextActionConditionalSaved into its failed and passed branches by the victim's chance to fail; a Conditional counts the
// larger branch (its condition is evaluated only under a given context); an applied buff counts its poison doses (ValueModel.PoisonDoses), the
// control of its conditions (AbilityProfile.BuffControl) and its own NewRound actions for the rounds left; immune victims get
// nothing of a buff (BuffDescriptorImmunity, SpecificBuffImmunity), of ability damage or of negative levels. Until test 13
// only a weapon trigger's direct ability damage was read (CombatMath.OnHit.cs), and a swarm's round not at all.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        /// <summary>The expected effects of one application of an action list on one victim.</summary>
        internal sealed class Affliction
        {
            public float HitPoints;
            public readonly Dictionary<StatType, float> Points = new Dictionary<StatType, float>();
            public float NegativeLevels;
            /// <summary>Rounds the victim is controlled, weighted by the control's strength (hard 1, soft 0.4).</summary>
            public float Control;
            /// <summary>★ v0.3.29 test 1: the chance one application controls the victim at all (<see cref="Control"/> over
            /// it is how long), so repeated hits count it once over (<see cref="Repeated"/>).</summary>
            public float ControlChance;
            /// <summary>★ v1.0.7 review3: the part of it that takes every action (confusion, stun, paralysis).</summary>
            public float HardChance;
            /// <summary>★ v1.0.7 review3: of it, the chance that the victim attacks whoever stands nearest.</summary>
            public float TurnChance;

            public bool IsEmpty => HitPoints <= 0f && NegativeLevels <= 0f && Control <= 0f && Points.Values.All(v => v <= 0f);

            /// <summary>Only to choose a Conditional's larger branch.</summary>
            public float Size => HitPoints + 3f * Points.Values.Sum() + 5f * NegativeLevels + 5f * Control;

            public void Add(Affliction other, float weight)
            {
                if (other == null || !(weight > 0f)) return;
                HitPoints += other.HitPoints * weight;
                NegativeLevels += other.NegativeLevels * weight;
                Control += other.Control * weight;
                ControlChance += other.ControlChance * weight;
                HardChance += other.HardChance * weight;
                TurnChance += other.TurnChance * weight;
                foreach (var entry in other.Points) AddPoints(entry.Key, entry.Value * weight);
            }

            /// <summary>
            /// ★ v0.3.29 test 1: <paramref name="applications"/> applications in one round (a full attack's expected hits):
            /// damage, ability damage and negative levels add up; control does not - a second paralysis in the same round
            /// costs no more turns (ValueModel.RepeatedControl). The Ghoul Creeper read 63.9 a round on Seelah, 2.4 hits
            /// each worth 1.2 rounds of paralysis, against 24-31 it dealt.
            /// </summary>
            public Affliction Repeated(float applications)
            {
                var many = new Affliction();
                if (!(applications > 0f)) return many;
                many.HitPoints = HitPoints * applications;
                many.NegativeLevels = NegativeLevels * applications;
                foreach (var entry in Points) many.AddPoints(entry.Key, entry.Value * applications);
                many.Control = ValueModel.RepeatedControl(Control, ControlChance, applications);
                many.ControlChance = Math.Min(1f, ControlChance) > 0f && applications > 1f
                    ? 1f - (float)Math.Pow(1f - Math.Min(1f, ControlChance), applications) : ControlChance * applications;
                many.HardChance = ControlChance > 0f ? many.ControlChance * Math.Min(1f, HardChance / ControlChance) : 0f;
                many.TurnChance = ControlChance > 0f ? many.ControlChance * Math.Min(1f, TurnChance / ControlChance) : 0f;
                return many;
            }

            public void AddPoints(StatType stat, float points)
            {
                if (points > 0f) Points[stat] = (Points.TryGetValue(stat, out float had) ? had : 0f) + points;
            }
        }

        /// <summary>Rounds an affliction's later effects are counted for (the threat model's horizon).</summary>
        internal const float AfflictionRounds = 3f;

        /// <summary>
        /// What one application of <paramref name="actions"/> (from a fact whose DC is <paramref name="dc"/>) is expected to do to
        /// <paramref name="victim"/>.
        /// </summary>
        internal static Affliction ReadAffliction(ActionList actions, UnitEntityData victim, int dc, UnitEntityData source = null)
        {
            var result = new Affliction();
            if (actions?.Actions == null) return result;
            // No victim (tools/ProfileAudit on blueprint dumps): every save is an even chance, nobody is immune.
            try { WalkAffliction(actions, victim, dc, 1f, null, result, 0, source); }
            catch (Exception ex) { Main.Verbose($"[Math] affliction on {victim?.CharacterName}: {ex.Message}"); }
            return result;
        }

        // Offensive benefit uses only proved branches; enemy harm retains the existing conservative upper forecast.
        private static void WalkAffliction(ActionList list, UnitEntityData victim, int dc, float weight, float? fail, Affliction into, int depth,
                                          UnitEntityData source, bool offensive = false, MechanicsContext context = null)
        {
            var actions = list?.Actions;
            if (actions == null || depth > 12 || !(weight > 0.001f)) return;   // a swarm round nests 7 deep before its poison ticks
            foreach (var action in actions)
            {
                switch (action)
                {
                    case ContextActionDealDamage deal:
                    {
                        if (offensive && (deal.Value?.DiceCountValue?.ValueType != ContextValueType.Simple ||
                                          deal.Value?.BonusValue?.ValueType != ContextValueType.Simple)) break;
                        float amount = DiceAverage(deal.Value) * weight;
                        var kind = KindOf(deal);
                        if (kind == DealKind.AbilityDamage) into.AddPoints(deal.AbilityType, amount);
                        else if (kind == DealKind.EnergyDrain) into.NegativeLevels += amount;
                        // ★ v1.0.7 review3: none of an energy the victim is immune to, unless the source's damage may change its type.
                        else if (context == null || !ImmuneToDamagePacket(victim, deal) ||
                                 Analysis.AoeDangerAnalyzer.DamageMayChange(context, source)) into.HitPoints += amount;
                        break;
                    }
                    case ContextActionSavingThrow save:
                    {
                        int saveDc = save.HasCustomDC && save.CustomDC != null && save.CustomDC.ValueType == ContextValueType.Simple &&
                                     save.CustomDC.Value > 0 ? save.CustomDC.Value : dc;
                        WalkAffliction(save.Actions, victim, dc, weight, SaveFail(victim, save.Type, saveDc), into, depth + 1, source, offensive, context);
                        break;
                    }
                    case ContextActionConditionalSaved saved:
                    {
                        float f = fail ?? 1f;
                        WalkAffliction(saved.Failed, victim, dc, weight * f, fail, into, depth + 1, source, offensive, context);
                        WalkAffliction(saved.Succeed, victim, dc, weight * (1f - f), fail, into, depth + 1, source, offensive, context);
                        break;
                    }
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional:
                    {
                        if (offensive)
                        {
                            // Reuse the native checker under the fact's existing context. Restrict the proof to target
                            // buff presence: rank/shared-value/attack-event predicates are not known in this quote.
                            var conditions = conditional.ConditionsChecker?.Conditions;
                            if (conditions != null && conditions.All(c => c != null && ReadOnlyTargetFactCondition(c)) &&
                                AbilityProfile.TryReadConditions(conditional.ConditionsChecker, context, victim, out bool yesBranch))
                                WalkAffliction(yesBranch ? conditional.IfTrue : conditional.IfFalse, victim, dc, weight,
                                               fail, into, depth + 1, source, true, context);
                            break; // Unknown positive effects earn no credit; do not pick whichever branch is larger.
                        }
                        // ★ v1.0.6: under a given context (an aura's) the conditions the game's check only reads are answered.
                        if (context != null && AbilityProfile.TryReadConditions(conditional.ConditionsChecker, context, victim, out bool holds))
                        {
                            WalkAffliction(holds ? conditional.IfTrue : conditional.IfFalse, victim, dc, weight, fail, into, depth + 1, source, false, context);
                            break;
                        }
                        var yes = new Affliction();
                        var no = new Affliction();
                        WalkAffliction(conditional.IfTrue, victim, dc, 1f, fail, yes, depth + 1, source, false, context);
                        WalkAffliction(conditional.IfFalse, victim, dc, 1f, fail, no, depth + 1, source, false, context);
                        into.Add(yes.Size >= no.Size ? yes : no, weight);
                        break;
                    }
                    case Kingmaker.Assets.UnitLogic.Mechanics.Actions.ContextActionSwarmAttack swarm:
                        WalkAffliction(swarm.AttackActions, victim, dc, weight, fail, into, depth + 1, source, offensive, context);
                        break;
                    case ContextActionOnSwarmTargets targets:
                        WalkAffliction(targets.Actions, victim, dc, weight, fail, into, depth + 1, source, offensive, context);
                        break;
                    // ★ v1.0.6: one of several outcomes (a Bodak's gaze: an even chance of nothing).
                    case ContextActionRandomize random:
                        foreach (var branch in AbilityProfile.RandomBranchesOf(random))
                            WalkAffliction(branch.Key, victim, dc, weight * branch.Value, fail, into, depth + 1, source, offensive, context);
                        break;
                    case ContextActionApplyBuff apply:
                        AddBuffAffliction(apply, victim, dc, weight, into, depth, source, offensive, context);
                        break;
                }
            }
        }

        /// <summary>A gate on what the target carries now: a buff (ContextConditionHasBuff) or, coverage7 follow-ups, any fact
        /// (ContextConditionHasFact, a Shadow's touch). Both read the target's facts through the game's own checker.</summary>
        private static bool ReadOnlyTargetFactCondition(Kingmaker.ElementsSystem.Condition c)
        {
            var type = c.GetType();
            return type == typeof(Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionHasBuff) ||
                   type == typeof(Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionHasFact);
        }

        private static void AddBuffAffliction(ContextActionApplyBuff apply, UnitEntityData victim, int dc, float weight, Affliction into, int depth,
                                              UnitEntityData source, bool offensive = false, MechanicsContext context = null)
        {
            var buff = apply.Buff;
            if (buff == null || apply.ToCaster) return;
            // ★ v1.0.7 review3: asked with the descriptor the buff inherits from what gives it, as the game does (RuleCanApplyBuff).
            var parent = context != null && !apply.IgnoreParentContext ? context.SpellDescriptor : Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
            if (BuffImmune(victim, buff, source, parent)) return;
            // ★ v0.3.30 C06R4: an Ignore-stacking attached effect already on this victim adds no fresh ticks. Its existing
            // instance is priced separately at every spot, including after the original attacker disappears.
            if (AttachedApplicationHeld(victim, buff)) return;
            float rounds = AfflictionRounds;
            if (!apply.Permanent && apply.DurationValue != null && apply.DurationValue.Rate == Kingmaker.UnitLogic.Mechanics.DurationRate.Rounds)
            {
                float lasting = DiceAverage(apply.DurationValue.DiceCountValue?.ValueType == ContextValueType.Simple
                                                ? new ContextDiceValue { DiceType = apply.DurationValue.DiceType, DiceCountValue = apply.DurationValue.DiceCountValue, BonusValue = apply.DurationValue.BonusValue }
                                                : null);
                if (lasting > 0f) rounds = Math.Min(rounds, lasting);
            }
            // Its poison doses: one when it lands, then a save each round (BuffPoisonStatDamage).
            foreach (var poison in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.Designers.Mechanics.Buffs.BuffPoisonStatDamage>(buff))
            {
                float each = Average(poison.Value) + poison.Bonus;
                if (each <= 0f) continue;
                float doseFail = poison.SaveType == Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown ? 1f : SaveFail(victim, poison.SaveType, dc);
                int later = offensive && buff.Frequency != DurationRate.Rounds ? 0
                    : Math.Min(poison.Ticks - 1, Mathf.FloorToInt(AfflictionRounds - 1f));
                into.AddPoints(poison.Stat, weight * each * ValueModel.PoisonDoses(doseFail, Math.Max(0, later), poison.SuccesfullSaves));
            }
            // Its control (its conditions), for the rounds it lasts. ★ v1.0.7 review3: none the victim is immune to.
            var control = AbilityProfile.BuffControlOver(buff, victim, out float turns);
            into.TurnChance += weight * turns;
            if (control == ControlStrength.Hard) { into.Control += weight * rounds; into.HardChance += weight; }
            else if (control == ControlStrength.Soft) into.Control += weight * 0.4f * rounds;
            if (control == ControlStrength.Hard || control == ControlStrength.Soft) into.ControlChance += weight;
            // Its own round actions (a custom poison: MandragoraSwarmPoisonBuff), from the next round on.
            foreach (var round in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions>(buff))
            {
                // Native buff mechanics tick at BlueprintBuff.Frequency, not necessarily every combat round.
                // A newly applied daily disease has no tick inside this three-round horizon.
                if (offensive && (buff.Frequency != DurationRate.Rounds || buff.TickEachSecond ||
                    Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Buffs.Components.SetBuffOnsetDelay>(buff) != null)) continue;
                if (round.NewRound?.Actions == null || round.NewRound.Actions.Length == 0) continue;
                var tick = new Affliction();
                WalkAffliction(round.NewRound, victim, dc, 1f, null, tick, depth + 1, source, offensive, context);
                into.Add(tick, weight * Math.Max(1f, rounds - 1f));
            }
        }

        /// <summary>The victim's chance to fail a save of <paramref name="type"/> against <paramref name="dc"/>.</summary>
        internal static float SaveFail(UnitEntityData victim, Kingmaker.EntitySystem.Stats.SavingThrowType type, int dc)
        {
            if (victim == null) return 0.5f;
            try
            {
                switch (type)
                {
                    case Kingmaker.EntitySystem.Stats.SavingThrowType.Fortitude: return ValueModel.SaveFailChance(dc, victim.Stats.SaveFortitude.ModifiedValue);
                    case Kingmaker.EntitySystem.Stats.SavingThrowType.Reflex: return ValueModel.SaveFailChance(dc, victim.Stats.SaveReflex.ModifiedValue);
                    case Kingmaker.EntitySystem.Stats.SavingThrowType.Will: return ValueModel.SaveFailChance(dc, victim.Stats.SaveWill.ModifiedValue);
                }
            }
            catch { }
            return 1f;
        }

        /// <summary>
        /// The game would refuse <paramref name="victim"/> this buff from <paramref name="source"/> (null: unknown). ★ v1.0.6: by the
        /// full rule (BuffImmune). The stock poison immunity names a feature of the attacker that gets past it, and such immunities
        /// (93 of 370) were not counted at all: a Derakni struck a poison-immune shadow demon for ten rounds for its poison.
        /// </summary>
        private static bool BuffBlockedFor(UnitEntityData victim, BlueprintBuff buff, UnitEntityData source) =>
            BuffImmune(victim, buff, source, Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None);

        /// <summary>
        /// <paramref name="affliction"/> in hit points on <paramref name="victim"/> (ValueModel.AfflictionWorth): its hit-point
        /// damage, ability damage and negative levels (by score, immunities read), and its control at the victim's worth a round.
        /// </summary>
        internal static float AfflictionHp(Affliction affliction, UnitEntityData victim)
        {
            if (affliction == null || affliction.IsEmpty || victim == null) return 0f;
            float hpLeft = Math.Max(0f, victim.HPLeft);
            int level = Math.Max(1, victim.Descriptor?.Progression?.CharacterLevel ?? 1);
            float drain = 0f;
            foreach (var entry in affliction.Points)
                if (!AbilityDamageImmune(victim, entry.Key, false))
                    drain += ValueModel.AbilityDamageEquivalent(entry.Value, AbilityScore(victim, entry.Key), hpLeft);
            if (affliction.NegativeLevels > 0f && !EnergyDrainImmune(victim))
                drain += ValueModel.EnergyDrainEquivalent(affliction.NegativeLevels, LevelsBeforeDrainDeath(victim), hpLeft);
            return ValueModel.AfflictionWorth(affliction.HitPoints, drain, affliction.Control, hpLeft, ValueModel.PerRound(level));
        }

        /// <summary><paramref name="affliction"/> as the share of <paramref name="victim"/> it takes (ValueModel.AfflictionShare);
        /// its hit-point damage is left out (callers price the hit's damage themselves).</summary>
        internal static float AfflictionShare(Affliction affliction, UnitEntityData victim)
        {
            if (affliction == null || affliction.IsEmpty || victim == null) return 0f;
            float share = 0f;
            foreach (var entry in affliction.Points)
                if (!AbilityDamageImmune(victim, entry.Key, false))
                    share += ValueModel.AbilityDamageShare(entry.Value, AbilityScore(victim, entry.Key));
            float levels = affliction.NegativeLevels > 0f && !EnergyDrainImmune(victim) ? affliction.NegativeLevels : 0f;
            return ValueModel.AfflictionShare(share, levels, levels > 0f ? LevelsBeforeDrainDeath(victim) : 1, affliction.Control);
        }

        private sealed class AfflictionSource
        {
            public ActionList Actions;
            public int Dc;
            public Kingmaker.EntitySystem.EntityFact Fact;
            public Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger Trigger;
        }

        private static readonly Dictionary<string, List<AfflictionSource>> s_HitSources = new Dictionary<string, List<AfflictionSource>>();

        /// <summary>The source list now retains its fact for native condition evaluation. Bound those references to
        /// this combat, including creatures that leave without changing their fact count.</summary>
        internal static void ResetAfflictionSources()
        {
            s_HitSources.Clear();
            s_HasHitSources.Clear();
            s_RiderReads.Clear();
        }

        /// <summary>
        /// The DC an attacker's fact gives its saves: the fact's own context (ContextCalculateAbilityParams), else the rule for
        /// a creature's special attacks, 10 + half its Hit Dice + its Constitution modifier.
        /// </summary>
        private static int FactDc(UnitEntityData owner, Kingmaker.EntitySystem.EntityFact fact)
        {
            try
            {
                int dc = fact?.MaybeContext?.Params?.DC ?? 0;
                if (dc > 0) return dc;
            }
            catch { }
            int hd = Math.Max(1, owner.Descriptor?.Progression?.CharacterLevel ?? 1);
            int con = 0;
            try { con = owner.Stats.Constitution.Bonus; } catch { }
            return 10 + hd / 2 + con;
        }

        private static List<AfflictionSource> SourcesOf(UnitEntityData unit, bool hits)
        {
            if (!hits) return SwarmSourcesOf(unit);
            var cache = s_HitSources;
            string key = unit.UniqueId + "|" + unit.Facts.List.Count + "|" + (unit.Body?.PrimaryHand?.MaybeWeapon?.UniqueId ?? "-");
            if (cache.TryGetValue(key, out var known)) return known;
            var list = new List<AfflictionSource>();
            var facts = new List<Kingmaker.EntitySystem.EntityFact>(unit.Facts.List);
            // A weapon's own enchantments carry hit triggers too (AnimatedWeaponPoisonEnchant: the same component).
            if (hits)
                foreach (var weapon in HandWeapons(unit))
                    foreach (var enchantment in weapon.Enchantments) facts.Add(enchantment);
            foreach (var fact in facts)
            {
                var components = fact?.Blueprint?.ComponentsArray;
                if (components == null || !fact.Active) continue;
                foreach (var component in components)
                {
                    if (hits && component is Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger trigger &&
                        trigger.OnlyHit && !trigger.OnMiss && !trigger.CriticalHit && !trigger.ActionsOnInitiator && trigger.Action?.Actions?.Length > 0)
                        list.Add(new AfflictionSource { Actions = trigger.Action, Dc = FactDc(unit, fact), Fact = fact, Trigger = trigger });
                    if (!hits && component is Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions round &&
                        HasSwarmAttack(round.NewRound, 0))
                        list.Add(new AfflictionSource { Actions = round.NewRound, Dc = FactDc(unit, fact) });
                }
            }
            if (cache.Count > 256) cache.Clear();
            cache[key] = list;
            return list;
        }

        private static readonly Dictionary<UnitEntityData, KeyValuePair<int, bool>> s_HasHitSources =
            new Dictionary<UnitEntityData, KeyValuePair<int, bool>>();

        /// <summary>The unit's hits carry anything (cheap, once a frame per unit: most attackers have nothing).</summary>
        private static bool HasHitAfflictions(UnitEntityData unit)
        {
            int frame = Time.frameCount;
            if (s_HasHitSources.TryGetValue(unit, out var known) && known.Key == frame) return known.Value;
            bool any = false;
            try { any = SourcesOf(unit, true).Count > 0; } catch { }
            if (s_HasHitSources.Count > 256) s_HasHitSources.Clear();
            s_HasHitSources[unit] = new KeyValuePair<int, bool>(frame, any);
            return any;
        }

        private static IEnumerable<Kingmaker.Items.ItemEntityWeapon> HandWeapons(UnitEntityData unit)
        {
            var body = unit.Body;
            if (body == null) yield break;
            if (body.PrimaryHand?.MaybeWeapon != null) yield return body.PrimaryHand.MaybeWeapon;
            if (body.SecondaryHand?.MaybeWeapon != null) yield return body.SecondaryHand.MaybeWeapon;
            foreach (var limb in body.AdditionalLimbs)
                if (limb?.MaybeWeapon != null) yield return limb.MaybeWeapon;
        }

        /// <summary>The round actions strike the swarm's targets: ContextActionSwarmAttack (the Mandragora swarm), or
        /// ★ v0.3.28 test 15: ContextActionOnSwarmTargets run directly (the Raven swarm, Creeping Doom: no attack animation
        /// first). Through Conditionals, 3 deep.</summary>
        private static bool HasSwarmAttack(ActionList list, int depth)
        {
            if (list?.Actions == null || depth > 3) return false;
            foreach (var action in list.Actions)
            {
                if (action is Kingmaker.Assets.UnitLogic.Mechanics.Actions.ContextActionSwarmAttack ||
                    action is ContextActionOnSwarmTargets) return true;
                if (action is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional c &&
                    (HasSwarmAttack(c.IfTrue, depth + 1) || HasSwarmAttack(c.IfFalse, depth + 1))) return true;
            }
            return false;
        }

        /// <summary>What one weapon hit of <paramref name="attacker"/> does to <paramref name="victim"/> beyond the hit itself.</summary>
        internal static Affliction OnHitAffliction(UnitEntityData attacker, UnitEntityData victim)
        {
            var result = new Affliction();
            if (attacker == null || victim == null) return result;
            try { foreach (var source in SourcesOf(attacker, true)) result.Add(ReadAffliction(source.Actions, victim, source.Dc, attacker), 1f); }
            catch (Exception ex) { Main.Verbose($"[Math] on-hit afflictions of {attacker.CharacterName}: {ex.Message}"); }
            return result;
        }

        /// <summary>coverage7 follow-ups: one on-hit rider of the attacker, read once a frame per attacker and victim. Which
        /// attacks fire it (its weapon and attack filters) is applied per attack line by <see cref="OnHitHp"/>.</summary>
        private sealed class OffensiveRider
        {
            public Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger Trigger;
            public Kingmaker.EntitySystem.EntityFact Fact;
            public Affliction Read;
        }

        private sealed class RiderReads
        {
            public int Frame;
            public List<OffensiveRider> Riders;
        }

        private sealed class PairComparer : IEqualityComparer<KeyValuePair<UnitEntityData, UnitEntityData>>
        {
            public static readonly PairComparer Instance = new PairComparer();
            public bool Equals(KeyValuePair<UnitEntityData, UnitEntityData> a, KeyValuePair<UnitEntityData, UnitEntityData> b) =>
                ReferenceEquals(a.Key, b.Key) && ReferenceEquals(a.Value, b.Value);
            public int GetHashCode(KeyValuePair<UnitEntityData, UnitEntityData> p) =>
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p.Key) * 397 ^
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p.Value);
        }

        private static readonly Dictionary<KeyValuePair<UnitEntityData, UnitEntityData>, RiderReads> s_RiderReads =
            new Dictionary<KeyValuePair<UnitEntityData, UnitEntityData>, RiderReads>(PairComparer.Instance);

        internal static void ClearOffensiveRiderReads() => s_RiderReads.Clear();

        /// <summary>Positive on-hit benefit, separate from the conservative threat reader: each supported rider of
        /// <paramref name="attacker"/>, read against <paramref name="victim"/> once a frame. No actor preview.</summary>
        private static List<OffensiveRider> OffensiveRiders(UnitEntityData attacker, UnitEntityData victim)
        {
            var key = new KeyValuePair<UnitEntityData, UnitEntityData>(attacker, victim);
            int frame = Time.frameCount;
            if (s_RiderReads.TryGetValue(key, out var known) && known.Frame == frame) return known.Riders;
            var riders = new List<OffensiveRider>();
            foreach (var source in SourcesOf(attacker, true))
            {
                try
                {
                    if (source.Fact == null || !source.Fact.Active || !SupportedOffensiveTrigger(source.Trigger)) continue;
                    var read = ReadOffensiveAffliction(source.Actions, victim, source.Dc, source.Fact?.MaybeContext, attacker);
                    if (!read.IsEmpty) riders.Add(new OffensiveRider { Trigger = source.Trigger, Fact = source.Fact, Read = read });
                }
                catch { } // An unavailable source earns no positive credit; conservative incoming harm is separate.
            }
            if (s_RiderReads.Count > 256) s_RiderReads.Clear();
            s_RiderReads[key] = new RiderReads { Frame = frame, Riders = riders };
            return riders;
        }

        /// <summary>
        /// coverage7 follow-ups: the trigger flags the per-attack reader can apply. Codex's review withheld every filtered
        /// rider, since the old aggregate hit count could not say which weapon hit (Schir's bardiche disease was credited to
        /// its gore). With each attack line's weapon and hit chance (WeaponAttackEstimate.LineHits) the native weapon filters
        /// (AbstractWeaponTrigger.IsSuitable: blueprint, type, category, range, fighter group, natural/unarmed, an item
        /// enchantment's own weapon) and the first attack are read. Unknown native HadHit state keeps a conservative
        /// opening-hit bound for first-hit triggers. Flags that depend on the roll or the
        /// moment (criticals, sneak attack, natural 20, distance, damage form, charge, extra or opportunity attacks, a full
        /// attack, dueling weapons, auto-hits) stay withheld.
        /// </summary>
        private static bool SupportedOffensiveTrigger(Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger t) =>
            t != null && t.GetType() == typeof(Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger) &&
            t.OnlyHit && !t.OnMiss && !t.CriticalHit && !t.ActionsOnInitiator && !t.TriggerBeforeAttack &&
            !t.OnlyOnFullAttack && !t.OnlyNatural20 && !t.OnAttackOfOpportunity && !t.NotCriticalHit &&
            !t.OnlySneakAttack && !t.NotSneakAttack && !t.CheckPhysicalDamageForm && !t.ReduceHPToZero &&
            !t.DamageMoreTargetMaxHP && !t.CheckDistance && !t.DuelistWeapon && !t.NotExtraAttack && !t.OnCharge && !t.IgnoreAutoHit;

        /// <summary>The native weapon part of AbstractWeaponTrigger.IsSuitable, for one attack line's weapon: an item
        /// enchantment fires only for its own weapon, then the blueprint filters (<see cref="RiderSuitsBlueprint"/>).</summary>
        internal static bool RiderSuitsWeapon(Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger t,
                                              Kingmaker.EntitySystem.EntityFact fact, Kingmaker.Items.ItemEntityWeapon weapon)
        {
            if (weapon == null) return false;
            var owner = (fact as Kingmaker.Blueprints.Items.Ecnchantments.ItemEnchantment)?.Owner;
            if (owner != null && !ReferenceEquals(owner, weapon)) return false;
            return RiderSuitsBlueprint(t, weapon.Blueprint);
        }

        /// <summary>AbstractWeaponTrigger.IsSuitable's weapon filters on a weapon blueprint: the blueprint itself, else its
        /// type, category, range type, fighter group and natural/unarmed type.</summary>
        internal static bool RiderSuitsBlueprint(Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger t,
                                                 Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon blueprint)
        {
            if (t == null || blueprint == null) return false;
            if (t.CheckWeaponBlueprint) return blueprint == t.WeaponBlueprint;
            var type = t.WeaponType;
            if (type != null && type != blueprint.Type) return false;
            if (t.CheckWeaponCategory && t.Category != blueprint.Category) return false;
            if (t.CheckWeaponRangeType && !t.RangeType.IsSuitableWeapon(blueprint)) return false;
            if (t.CheckWeaponGroup && !Kingmaker.Blueprints.Items.Weapons.WeaponFighterGroupHelper.Contains(blueprint.FighterGroup, t.Group))
                return false;
            if (t.AllNaturalAndUnarmed && blueprint.Type != null && !blueprint.Type.IsNatural && !blueprint.Type.IsUnarmed) return false;
            return true;
        }

        private static Affliction ReadOffensiveAffliction(ActionList actions, UnitEntityData victim, int dc, MechanicsContext context, UnitEntityData source = null)
        {
            var result = new Affliction();
            try { WalkAffliction(actions, victim, dc, 1f, null, result, 0, source, true, context); }
            catch (Exception ex) { Main.Verbose($"[Math] positive on-hit forecast unavailable: {ex.GetType().Name}"); }
            return result;
        }

        /// <summary>What one round of <paramref name="swarm"/>'s swarm attack does to <paramref name="victim"/> in its space;
        /// empty for a unit without one.</summary>
        internal static Affliction SwarmRoundAffliction(UnitEntityData swarm, UnitEntityData victim)
        {
            var result = new Affliction();
            if (swarm == null || victim == null) return result;
            try { foreach (var source in SourcesOf(swarm, false)) result.Add(ReadAffliction(source.Actions, victim, source.Dc, swarm), 1f); }
            catch (Exception ex) { Main.Verbose($"[Math] swarm round of {swarm.CharacterName}: {ex.Message}"); }
            return result;
        }

        /// <summary>
        /// What the weapon hits of <paramref name="est"/> are worth beyond their own damage on <paramref name="victim"/>, in hit
        /// points (AfflictionHp): each supported rider of the attacker repeated over the hits that fire it, attack line by
        /// attack line (OnHitRules.FiringHits). The party's own poisoned or draining weapons are valued with it.
        /// </summary>
        internal static float OnHitHp(WeaponAttackEstimate est, UnitEntityData victim)
        {
            var attacker = est?.Attacker;
            if (attacker == null || victim == null || !HasHitAfflictions(attacker)) return 0f;
            var routine = est.RoutineIdentity as AttackRoutine;
            var hits = est.LineHits;
            if (routine == null || hits == null || hits.Length == 0 || hits.Length != routine.Lines.Count) return 0f;
            var riders = OffensiveRiders(attacker, victim);
            if (riders.Count == 0) return 0f;
            // LineHits includes each line's own chance of being reached, before that line can start a grapple.
            var suits = s_LineSuits;
            var total = new Affliction();
            foreach (var rider in riders)
            {
                if (rider.Fact == null || !rider.Fact.Active) continue;
                if (est.WithoutSources != null && rider.Fact.Blueprint is Kingmaker.Blueprints.BlueprintScriptableObject own &&
                    est.WithoutSources.Contains(own)) continue;   // ★ v1.0.4: a weapon effect priced by the quote itself
                if ((rider.Trigger.OnlyOnFirstAttack || rider.Trigger.OnlyOnFirstHit) && routine.Lines[0].Index != 0) continue;
                suits.Clear();
                foreach (var line in routine.Lines) suits.Add(RiderSuitsWeapon(rider.Trigger, rider.Fact, line.Weapon));
                float fired = OnHitRules.FiringHits(suits, hits, rider.Trigger.OnlyOnFirstAttack, rider.Trigger.OnlyOnFirstHit, 1f);
                if (fired > 0f) total.Add(rider.Read.Repeated(fired), 1f);
            }
            suits.Clear();
            return total.IsEmpty ? 0f : AfflictionHp(total, victim);
        }

        private static readonly List<bool> s_LineSuits = new List<bool>(8);

        /// <summary>
        /// The share of <paramref name="victim"/> one weapon hit of <paramref name="attacker"/> takes through its on-hit
        /// afflictions (TacticalEngine.PriceAttacks), once a frame per pair.
        /// </summary>
        internal static float OnHitShare(UnitEntityData attacker, UnitEntityData victim)
        {
            if (attacker == null || victim == null || !HasHitAfflictions(attacker)) return 0f;
            return FrameCached($"onhit-share|{attacker.UniqueId}|{victim.UniqueId}",
                () => (int)Math.Round(AfflictionShare(OnHitAffliction(attacker, victim), victim) * 10000f)) / 10000f;
        }
    }
}
