using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Enums.Damage;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.6 review2 (foundational valuation): effects that take something for what they give. The parts are read in
    // Analysis/BuffParts.TradeOffs.cs; here they are priced from the fight as it stands - who hits the bearer and how hard, which
    // energies come at it, how often its own attacks land - and a free toggle whose price has become the larger half goes off.
    public static partial class TacticalEngine
    {
        /// <summary>The threat range taken for an attacker whose own is not known.</summary>
        private const float UsualThreat = 0.08f;

        /// <summary>A part of Analysis/BuffParts.TradeOffs.cs, priced for its bearer; false for any other.</summary>
        private static bool ReadTradeOff(TacticalContext ctx, UnitEntityData caster, MechanicsContext abilityCtx, int casterLevel, UnitEntityData ally,
                                         float rounds, Offence off, Defence def, BuffPart p, float amount, float own, ref BuffExtras sum)
        {
            switch (p.Kind)
            {
                case BuffPartKind.CritConfirm:
                {
                    if (!off.CanCrit || p.RangedOnly && !off.Ranged || p.MeleeOnly && off.Ranged) return true;
                    float share = TradeOffRules.ConfirmShare(off.HitChance, off.BaseThreat * (off.DoubleEdge ? 2f : 1f), off.CritMultiplier, amount);
                    if (share == 0f) return true;
                    sum.DamageShare += share;
                    sum.Note(amount >= TradeOffRules.Certain ? "its threats are criticals" : $"confirms {amount:+0;-0}");
                    return true;
                }
                case BuffPartKind.CritConfirmArmor:
                {
                    float kept = -def.AttackIncoming * IncomingConfirmShare(def, -amount);
                    if (kept == 0f || CombatMath.HasFactComponent<Kingmaker.UnitLogic.FactLogic.AddImmunityToCriticalHits>(ally)) return true;
                    sum.Kept += kept;
                    sum.Note(amount <= -TradeOffRules.Certain ? $"threats on it are criticals ({kept:0.#}/rd)" : $"confirmations against it {kept:+0.#;-0.#}/rd");
                    return true;
                }
                case BuffPartKind.EnergyVulnerability:
                {
                    float share = 0f;
                    if (p.EnergyType.HasValue) def.EnergyShares.TryGetValue(p.EnergyType.Value, out share);
                    float more = TradeOffRules.VulnerabilityPerRound(def.Incoming, share);
                    if (more > 0f) { sum.Kept -= more; sum.Note($"{p.EnergyType.Value} hurts it more (-{more:0.#}/rd)"); }
                    return true;
                }
                case BuffPartKind.EnergyOpened:
                    return true;   // only ever put on an enemy
                case BuffPartKind.SelfDamage:
                    if (amount > 0f) { sum.Suffered += amount; sum.Note($"hurts itself {amount:0.#}/rd"); }
                    return true;
                case BuffPartKind.DamageTaken:
                {
                    float more = TradeOffRules.MoreTakenPerRound(def.AttackIncoming, def.AttackPerHit, amount);
                    if (more != 0f) { sum.Kept -= more; sum.Note($"takes {amount:0.#} more a hit"); }
                    return true;
                }
                case BuffPartKind.Incorporeal:
                {
                    float kept = TradeOffRules.IncorporealPerRound(def.Incoming,
                        s_AppraiseWithout == null && CombatMath.HasFactComponent<Kingmaker.UnitLogic.FactLogic.AddIncorporealDamageDivisor>(ally));
                    if (kept > 0f) { sum.Kept += kept; sum.Note("incorporeal"); }
                    return true;
                }
                case BuffPartKind.Dares:
                {
                    if (off.Ranged || !(off.FirstAttack > 0f)) return true;
                    float attacks = TradeOffRules.DaredAttacks(def.MeleeAttackIncoming, def.MeleeAttackPerHit, def.AttackHitChance,
                                                               ally.Stats?.AttackOfOpportunityCount?.ModifiedValue ?? 1);
                    if (attacks > 0f) { sum.Once += attacks * off.FirstAttack * rounds * own; sum.Note($"dares {attacks:0.#} attacks/rd"); }
                    return true;
                }
                case BuffPartKind.SpellEnergyDamage:
                {
                    if (ally != ctx.Unit || !(amount > 0f) || !p.EnergyType.HasValue || ctx.AllowedAbilities == null) return true;
                    if (!ctx.AllowedAbilities.Any(a => a?.Blueprint != null && a.Blueprint.IsSpell && DealsEnergy(a, p.EnergyType.Value))) return true;
                    sum.Once += amount * 0.5f * rounds;
                    sum.Note($"{p.EnergyType.Value} spells +{amount:0.#}");
                    return true;
                }
                case BuffPartKind.SharedParts:
                    sum.Once += SharedWorth(ctx, caster, abilityCtx, casterLevel, ally, rounds, p, ref sum);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>ConfirmShare for the attacks on a bearer: the numbers of the ordinary attacker already read, else usual ones.</summary>
        private static float IncomingConfirmShare(Defence def, float bonus)
        {
            var quote = def.AttackQuote;
            float threat = quote != null && quote.FirstThreatChance > 0f ? quote.FirstThreatChance : UsualThreat;
            return TradeOffRules.ConfirmShare(def.AttackHitChance, threat, quote != null ? Math.Max(2f, quote.CritMultiplier) : 2f, bonus);
        }

        /// <summary>What it gives the bearer's companion, or the rest of the party, each by its own numbers.</summary>
        private static float SharedWorth(TacticalContext ctx, UnitEntityData caster, MechanicsContext source, int casterLevel, UnitEntityData bearer,
                                         float rounds, BuffPart p, ref BuffExtras sum)
        {
            var none = new List<BlueprintBuff>();
            var unread = new HashSet<string>();
            float Worth(UnitEntityData unit)
            {
                var without = s_AppraiseWithout;   // the bearer's own fact, not theirs
                s_AppraiseWithout = null;
                try
                {
                    return AppraiseParts(ctx, caster, source, casterLevel, none, p.Shared, unread, unit, rounds, false, -1f,
                                         $"shared|{p.Owner?.AssetGuid}|{unit.UniqueId}", true, new BuffAppraisal()).Value;
                }
                finally { s_AppraiseWithout = without; }
            }
            float total = 0f;
            if (p.SharedWithPet)
            {
                var pet = bearer.GetPet(PetType.AnimalCompanion);
                if (pet?.Descriptor?.State == null || pet.Descriptor.State.IsDead || !pet.Descriptor.State.IsConscious) { sum.Note("no companion to help"); return 0f; }
                total = Worth(pet);
                sum.Note($"{pet.CharacterName} {total:+0.#;-0.#}");
                return total;
            }
            foreach (var other in ctx.Allies)
            {
                if (other == null || other == bearer || IsSummon(other) || other.Descriptor?.State == null || !other.Descriptor.State.IsConscious ||
                    !MayBuff(ctx.Settings, ctx.Unit, other)) continue;
                total += Worth(other);
            }
            sum.Note($"the party {total:+0.#;-0.#}");
            return total;
        }

        // ---- on an enemy ---------------------------------------------------------------------------------------------------

        /// <summary>A part of a debuff that makes its bearer take more: from criticals, from weapons, from one energy.</summary>
        private static bool TakesMore(BuffPart p) =>
            p.Kind == BuffPartKind.EnergyVulnerability || p.Kind == BuffPartKind.EnergyOpened || p.Kind == BuffPartKind.DamageTaken ||
            p.Kind == BuffPartKind.CritConfirmArmor;

        /// <summary>The share by which the party then hurts <paramref name="enemy"/> more.</summary>
        private static float MoreTakenShare(TacticalContext ctx, UnitEntityData enemy, BuffPart p, float amount)
        {
            if (p.Kind == BuffPartKind.EnergyVulnerability) return p.EnergyType.HasValue ? 0.5f * PartyEnergyShare(ctx, p.EnergyType.Value) : 0f;
            if (p.Kind == BuffPartKind.EnergyOpened) return OpenedShare(ctx, enemy, p.Fixed == 2);
            float now = 0f, more = 0f;
            foreach (var hit in PartyHitsOn(ctx, enemy))
            {
                float land = CombatMath.HitProbability(hit.Attack, hit.Armor);
                if (!(land > 0f)) continue;
                now += hit.Damage;
                more += p.Kind == BuffPartKind.DamageTaken ? land * Math.Max(0f, amount)
                    : hit.Damage * Math.Max(0f, TradeOffRules.ConfirmShare(land, UsualThreat, 2f, -amount));
            }
            return now > 0f ? more / now : 0f;
        }

        private static readonly DamageEnergyType[] Energies = (DamageEnergyType[])Enum.GetValues(typeof(DamageEnergyType));

        /// <summary>What an enemy's energy resistances, or its immunities, keep from the party's own energy damage: gained when they
        /// stop working. Nothing against an enemy that has none, or whose are already open.</summary>
        private static float OpenedShare(TacticalContext ctx, UnitEntityData enemy, bool immunities)
        {
            var part = enemy?.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>();
            if (part == null) return 0f;
            float hit = 3.5f * Mathf.Clamp(ctx.Unit.Descriptor?.Progression?.CharacterLevel ?? 1, 1, 15);
            float share = 0f;
            foreach (var energy in Energies)
            {
                bool immune = part.IsImmune(energy);
                if (immune != immunities) continue;
                float kept = 1f;
                if (!immune)
                {
                    var type = new DamageTypeDescription { Type = DamageType.Energy, Energy = energy };
                    kept = 1f - part.EstimateDamage(hit, type.CreateDamage(new Kingmaker.RuleSystem.DiceFormula(0, Kingmaker.RuleSystem.DiceType.Zero), 0), null) / hit;
                }
                if (kept > 0f) share += Mathf.Clamp01(kept) * PartyEnergyShare(ctx, energy);
            }
            return Math.Min(1f, share);
        }

        private static readonly Dictionary<DamageEnergyType, float> s_PartyEnergy = new Dictionary<DamageEnergyType, float>();

        /// <summary>The share of the party's damage taken to be of one energy: half of what everybody with such a spell or blast does.
        /// Read once a fight.</summary>
        private static float PartyEnergyShare(TacticalContext ctx, DamageEnergyType energy)
        {
            if (s_PartyEnergy.TryGetValue(energy, out float share)) return share;
            int members = 0, able = 0;
            foreach (var ally in ctx.Allies)
            {
                if (ally?.Descriptor?.State == null || ally.Descriptor.State.IsDead || IsSummon(ally)) continue;
                members++;
                try
                {
                    if (ally.Abilities.Enumerable.Any(a => a?.Data != null && DealsEnergy(a.Data, energy)) ||
                        ally.Descriptor.Spellbooks.Any(b => b.GetAllKnownSpells().Any(s => DealsEnergy(s, energy)))) able++;
                }
                catch { }
            }
            share = members > 0 ? 0.5f * able / members : 0f;
            s_PartyEnergy[energy] = share;
            return share;
        }

        private static bool DealsEnergy(AbilityData ability, DamageEnergyType energy)
        {
            var damage = ability?.Blueprint == null ? null : AbilityProfile.Get(ability)?.Damage;
            if (damage == null) return false;
            foreach (var action in damage)
                if (action is ContextActionDealDamage deal && deal.DamageType?.Type == DamageType.Energy && deal.DamageType.Energy == energy) return true;
            return false;
        }

        // ---- switching off -------------------------------------------------------------------------------------------------

        private static readonly Dictionary<BlueprintActivatableAbility, bool> TradeOffToggles = new Dictionary<BlueprintActivatableAbility, bool>();

        /// <summary>A free switch whose own effects, all of them read, include something it takes from its bearer.</summary>
        internal static bool IsTradeOff(BlueprintActivatableAbility bp)
        {
            if (bp?.Buff == null) return false;
            if (TradeOffToggles.TryGetValue(bp, out bool known)) return known;
            bool result = false;
            try
            {
                var kind = ProfileOf(bp).Instant;
                if ((kind == InstantKind.Effect || kind == InstantKind.Choice) && SpendsOf(bp).Length == 0)
                {
                    var read = BuffPartsReader.Read(bp.Buff);
                    result = !read.UnreadFor(null).Any() && read.Parts.Any(IsPrice);
                }
            }
            catch (Exception ex) { Main.Verbose($"[Toggle] {bp.name}: {ex.Message}"); }
            TradeOffToggles[bp] = result;
            return result;
        }

        /// <summary>The part takes something from its bearer.</summary>
        internal static bool IsPrice(BuffPart p)
        {
            switch (p.Kind)
            {
                case BuffPartKind.SelfDamage:
                case BuffPartKind.EnergyVulnerability:
                case BuffPartKind.DamageTaken:
                case BuffPartKind.OwnMissChance:
                case BuffPartKind.WorseAttacks:
                    return true;
                case BuffPartKind.CritConfirmArmor:
                case BuffPartKind.Attack:
                case BuffPartKind.Damage:
                case BuffPartKind.ArmorClass:
                case BuffPartKind.Saves:
                    return p.Fixed < 0 || p.Multiplier < 0f && p.Value != null;
                default:
                    return false;
            }
        }

        /// <summary>
        /// A free toggle that is on - many are from the moment they are won - goes off when it now costs more than it gives: the
        /// Crimson Banner's criticals on a wizard two ogres have reached. The player's own choice in this fight stands.
        /// </summary>
        private static void AddTradeOffOff(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, List<Candidate> others, List<Candidate> list)
        {
            if (!toggle.IsOn || !ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup)) return;
            float net = NetToggleValue(ctx, toggle, p, others, out string note);
            float worth = TradeOffRules.SwitchOffWorth(net, StandingToggleRules.LateShare(StopsNow(ctx.Unit, toggle), ctx.ExpectedRounds));
            if (worth > 0f) list.Add(SwitchCandidate(toggle, false, Math.Max(MinQuickValue + 0.5f, worth), $"it costs more than it gives now, {net:0.#}{note}"));
        }

        /// <summary><see cref="ToggleValue"/> of a toggle that is on, below nothing too.</summary>
        private static bool s_ToggleNet;

        private static float NetToggleValue(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, List<Candidate> others, out string note)
        {
            s_ToggleAsAbsent = toggle;
            s_ToggleNet = true;
            try { return ToggleValue(ctx, toggle, p, others, out note, out _); }
            finally { s_ToggleAsAbsent = null; s_ToggleNet = false; }
        }
    }
}
