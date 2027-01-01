// ★ v1.0.3 mod compatibility: what the effects of Analysis/BuffParts.Extras.cs are worth to the recipient. Those that change
// its attacks or armour join the shared numbers of AppraiseParts; the rest are worth something once or each round.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Mechanics;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private struct BuffExtras
        {
            /// <summary>Added to the recipient's attack roll, damage a hit, damage past reduction a hit, armour class, attacks a
            /// round and share of its damage.</summary>
            public float Attack, Damage, PureDamage, Armor, Attacks, DamageShare;
            /// <summary>Worth once, and kept from it each round.</summary>
            public float Once, Kept;
            /// <summary>★ v1.0.6 review2: what it does to itself each round, whether anybody attacks it or not.</summary>
            public float Suffered;
            /// <summary>The share of criticals fortification newly negates.</summary>
            public float Fortified;
            public List<string> Notes;

            public void Note(string text) => (Notes ?? (Notes = new List<string>())).Add(text);
        }

        /// <summary>Kinds AppraiseParts hands over (and weapon enchantments on another hand than the main one).</summary>
        private static bool IsBuffExtra(BuffPart p)
        {
            if (p.Hand != EnchantedHand.Main) return true;
            switch (p.Kind)
            {
                case BuffPartKind.Evasion:
                case BuffPartKind.Fortification:
                case BuffPartKind.Reach:
                case BuffPartKind.Pounce:
                case BuffPartKind.IgnoreConcealment:
                case BuffPartKind.IgnoreReduction:
                case BuffPartKind.GhostTouch:
                case BuffPartKind.BrilliantEnergy:
                case BuffPartKind.DamageStatSwap:
                case BuffPartKind.OnHitWound:
                case BuffPartKind.DerivativeOffence:
                case BuffPartKind.PsychicStrike:
                case BuffPartKind.TimeOut:
                case BuffPartKind.NoCombatValue:
                case BuffPartKind.Maneuvers:
                case BuffPartKind.FlatFootsTargets:
                case BuffPartKind.ReflectsDamage:
                case BuffPartKind.SpellDice:
                case BuffPartKind.MoreSummons:
                case BuffPartKind.OwnMissChance:
                case BuffPartKind.WorseAttacks:
                case BuffPartKind.DamageProperty:
                case BuffPartKind.ExtraLimb:
                case BuffPartKind.SharedFavoredEnemy:
                case BuffPartKind.TouchAttacks:
                case BuffPartKind.CritConfirm:
                case BuffPartKind.CritConfirmArmor:
                case BuffPartKind.EnergyVulnerability:
                case BuffPartKind.EnergyOpened:
                case BuffPartKind.SelfDamage:
                case BuffPartKind.DamageTaken:
                case BuffPartKind.Incorporeal:
                case BuffPartKind.Dares:
                case BuffPartKind.SpellEnergyDamage:
                case BuffPartKind.SharedParts:
                    return true;
                default:
                    return false;
            }
        }

        private static BuffExtras ReadBuffExtras(TacticalContext ctx, UnitEntityData caster, MechanicsContext abilityCtx, int casterLevel,
            UnitEntityData ally, float rounds, Offence off, Defence def, List<BuffPart> parts)
        {
            var sum = new BuffExtras();
            float own = off.Caster ? 0.5f : 1f;
            foreach (var p in parts)
            {
                float amount = PartAmount(p, caster, abilityCtx, ally, casterLevel, out _);
                if (ReadTradeOff(ctx, caster, abilityCtx, casterLevel, ally, rounds, off, def, p, amount, own, ref sum)) continue;
                if (p.Hand != EnchantedHand.Main)
                {
                    ReadOtherHand(ctx, ally, off, p, amount, ref sum);
                    continue;
                }
                switch (p.Kind)
                {
                    case BuffPartKind.Evasion:
                    {
                        CombatMath.EvasionOf(ally, p.HitSave, out bool has, out bool improved);
                        float kept = BuffExtraRules.EvasionPerRound(Math.Max(0f, def.Incoming - def.AttackIncoming), has, improved, p.Improved);
                        if (kept > 0f) { sum.Kept += kept; sum.Note(p.Improved ? "improved evasion" : "evasion"); }
                        break;
                    }
                    case BuffPartKind.Fortification:
                    {
                        float gain = BuffExtraRules.FortificationGain(amount, FortificationNow(ally));
                        if (gain > sum.Fortified) { sum.Fortified = gain; sum.Note($"fortification +{gain:P0}"); }
                        break;
                    }
                    case BuffPartKind.Reach:
                    {
                        // Attacks from further away: like the last metres of the walk to an enemy still out of reach.
                        float feet = Increment(ally, StatType.Reach, p, amount);
                        if (!(feet > 0f) || off.Ranged || off.Enemy == null) break;
                        float gain = ItemReadingRules.ReachValue(feet, CanAttackWith(ally), CanWalkOn(ally), Vector3.Distance(ally.Position, off.Enemy.Position),
                            MeleeReachOf(off), MoveMetersOf(ctx, ally), off.DamagePerRound * own, rounds);
                        if (gain > 0f) { sum.Once += gain; sum.Note($"reach +{feet:0} ft"); }
                        break;
                    }
                    case BuffPartKind.Pounce:
                    {
                        if (off.Enemy == null || !CanAttackWith(ally)) break;
                        float gain = own * BuffExtraRules.PounceOnce(off.DamagePerRound, off.FirstAttack,
                            Vector3.Distance(ally.Position, off.Enemy.Position) - MeleeReachOf(off), MoveMetersOf(ctx, ally), off.Ranged,
                            ally.Descriptor?.State?.Features?.Pounce ?? false);
                        if (gain > 0f) { sum.Once += gain; sum.Note($"pounce {gain:+0.#}"); }
                        break;
                    }
                    case BuffPartKind.IgnoreConcealment:
                    {
                        float miss = off.Enemy != null ? CombatMath.ConcealmentMiss(ally, off.Enemy) : 0f;
                        if (miss > 0f && off.DamagePerRound > 0f)
                        {
                            sum.DamageShare += BuffExtraRules.WithoutConcealment(1f, miss);
                            sum.Note($"ignores {miss:P0} concealment");
                        }
                        break;
                    }
                    case BuffPartKind.IgnoreReduction:
                    {
                        if (p.FactConditions != null && (off.Enemy == null || !EnemyMatchesFact(off.Enemy, p))) break;
                        float through = CombatMath.ReductionLost(off.WeaponQuote);
                        if (amount > 0f) through = Math.Min(through, amount);   // ★ review5: only this much of it (PartialDRIgnore)
                        if (p.CritOnly) through *= Mathf.Clamp01(off.BaseThreat) * off.HitChance;
                        if (p.FirstOnly) through /= Math.Max(1f, off.HitsPerRound);
                        if (through > 0f) { sum.PureDamage += through; sum.Note($"gets through DR {through:0.#}"); }
                        break;
                    }
                    case BuffPartKind.GhostTouch:
                        if (off.Enemy != null && CombatMath.GhostHalves(off.Enemy, off.Weapon)) { sum.DamageShare += 1f; sum.Note("ghost touch"); }
                        break;
                    case BuffPartKind.BrilliantEnergy:
                        if (off.Enemy == null) break;
                        if (p.FactConditions != null && EnemyMatchesFact(off.Enemy, p)) { sum.Attack -= 20f; sum.Note($"always misses {off.Enemy.CharacterName}"); }
                        else
                        {
                            int armour = CombatMath.ArmourAgainstBrilliant(off.Enemy);
                            if (armour > 0) { sum.Attack += armour; sum.Note("ignores armour"); }
                        }
                        break;
                    case BuffPartKind.DamageStatSwap:
                    {
                        if (off.Weapon == null) break;
                        float gain = (AbilityBonus(ally, p.Stat) - (off.DamageStat.HasValue ? AbilityBonus(ally, off.DamageStat.Value) : 0)) * off.DamageStatMultiplier;
                        if (gain > 0f) { sum.Damage += gain; sum.Note($"{p.Stat} to damage"); }
                        break;
                    }
                    case BuffPartKind.OnHitWound:
                    {
                        if (off.Enemy == null || !(off.HitsPerRound > 0f)) break;
                        float tick = CombatMath.WoundPerRound(p.HitBuff, off.Enemy, casterLevel, ally);
                        if (!(tick > 0f) || off.Enemy.Buffs.HasFact(p.HitBuff)) break;
                        float lands = 1f - Mathf.Pow(1f - Mathf.Clamp01(off.HitChance), Math.Max(1f, off.HitsPerRound / Math.Max(0.05f, off.HitChance)));
                        float gain = own * BuffExtraRules.WoundOverRounds(tick, lands, rounds) * (p.Conditional ? 0.5f : 1f);
                        if (gain > 0f) { sum.Once += gain; sum.Note($"wounds for {tick:0.#}/rd"); }
                        break;
                    }
                    case BuffPartKind.DerivativeOffence:
                    {
                        float bonus = Increment(ally, p.Stat, p, Math.Max(0, AbilityBonus(ally, p.DerivativeBaseStat)));
                        if (p.Stat == StatType.AC) sum.Armor += bonus;
                        else if (p.Stat == StatType.AdditionalDamage) sum.Damage += bonus;
                        else sum.Attack += bonus;
                        break;
                    }
                    case BuffPartKind.PsychicStrike:
                    {
                        // The next weapon hit, once: the charge waits for a hit, so a miss only delays it.
                        if (!(amount > 0f) || !(off.HitsPerRound > 0f)) break;
                        float lands = 1f - Mathf.Pow(1f - Mathf.Clamp01(off.HitChance), Math.Max(1f, 2f * off.HitsPerRound / Math.Max(0.05f, off.HitChance)));
                        float gain = own * amount * 4.5f * lands;
                        sum.Once += gain;
                        sum.Note($"psychic strike {amount:0}d8 on the next hit");
                        break;
                    }
                    case BuffPartKind.TimeOut:
                    {
                        // What it is spared is priced with the damage immunity; the turns it stands out are the price.
                        float lost = AllyPerRound(ally) * rounds;
                        sum.Once = BuffExtraRules.TimeOutWorth(sum.Once, lost);
                        sum.Note($"cannot act (-{lost:0.#})");
                        break;
                    }
                    case BuffPartKind.FlatFootsTargets:
                    {
                        var armour = off.Enemy?.Stats?.AC;
                        float gain = armour != null ? Math.Max(0, armour.ModifiedValue - armour.FlatFooted) : 0f;
                        // ★ v1.0.6 review2: a flat-footed target takes sneak attacks as well (ImpromptuSneakAttack).
                        float sneak = off.SneakDice > 0 && off.Enemy != null && !(off.Enemy.CombatState?.IsFlanked ?? false) &&
                                      !CombatMath.ImmuneToPrecision(off.Enemy) ? 3.5f * off.SneakDice : 0f;
                        if (sneak > 0f) { sum.PureDamage += sneak; sum.Note($"sneak attacks +{sneak:0.#}"); }
                        if (gain > 0f) { sum.Attack += gain; sum.Note($"targets flat-footed (+{gain:0})"); }
                        break;
                    }
                    case BuffPartKind.TouchAttacks:
                    {
                        var armour = off.Ranged ? null : off.Enemy?.Stats?.AC;
                        float gain = armour != null ? Math.Max(0, armour.ModifiedValue - armour.Touch) : 0f;
                        if (gain > 0f) { sum.Attack += gain; sum.Note($"attacks touch armour (+{gain:0})"); }
                        break;
                    }
                    case BuffPartKind.ReflectsDamage:
                    {
                        float back = BuffExtraRules.Reflected(def.Incoming, ally.Progression?.CharacterLevel ?? 1, p.Improved) * rounds;
                        if (back > 0f) { sum.Once += back; sum.Note($"reflects {back:0.#}"); }
                        break;
                    }
                    case BuffPartKind.SpellDice:
                    {
                        if (!off.Caster) break;
                        float gain = AllyPerRound(ally) * 0.5f * BuffExtraRules.SpellDiceGain((int)p.Fixed, p.Multiplier) * rounds;
                        if (gain > 0f) { sum.Once += gain; sum.Note("bigger spell dice"); }
                        break;
                    }
                    // ★ v1.0.3 review5 (mod audit).
                    case BuffPartKind.OwnMissChance:
                        if (!(amount > 0f)) break;
                        sum.DamageShare -= Mathf.Clamp01(amount / 100f) * own * (p.Conditional ? 0.5f : 1f);
                        sum.Note($"own attacks miss {amount:0}%");
                        break;
                    case BuffPartKind.WorseAttacks:
                        sum.DamageShare -= ValueModel.WorstOfTwoLostShare(off.HitChance) * own * (p.Conditional ? 0.5f : 1f);
                        sum.Note("worse of two attack rolls");
                        break;
                    case BuffPartKind.DamageProperty:
                    {
                        if (off.Enemy == null || !(p.Component is Kingmaker.UnitLogic.FactLogic.AddOutgoingPhysicalDamageProperty property)) break;
                        float through = CombatMath.DamagePropertyGain(ally, off.Enemy, off.Weapon ?? ally.GetFirstWeapon(), property);
                        if (through > 0f) { sum.PureDamage += through; sum.Note($"gets through DR {through:0.#}"); }
                        break;
                    }
                    case BuffPartKind.ExtraLimb:
                    {
                        // One natural attack more in a full attack in melee.
                        if (off.WeaponTarget == null || !off.WeaponFull || off.Ranged) break;
                        float gain = own * (CombatMath.ExtraLimbGain(ally, off.WeaponTarget, p.Natural, off.Weapon) ?? 0f);
                        if (gain > 0f) { sum.Once += gain * rounds; sum.Note($"{p.Natural.name}: {gain:+0.#} a round"); }
                        break;
                    }
                    case BuffPartKind.SharedFavoredEnemy:
                    {
                        // Attack and damage against the caster's favored enemies, over what the recipient has against them itself.
                        if (off.Enemy == null) break;
                        float bonus = FavoredEnemyBonus(caster, off.Enemy) / Math.Max(1, p.Multiplier) - FavoredEnemyBonus(ally, off.Enemy);
                        if (bonus > 0f) { sum.Attack += bonus; sum.Damage += bonus; sum.Note($"favored enemy +{bonus:0}"); }
                        break;
                    }
                    case BuffPartKind.MoreSummons:
                        // Free while it is on; worth something once the unit summons.
                        if (off.Caster) { sum.Once += AllyPerRound(ally) * 0.1f * rounds; sum.Note("more summons"); }
                        break;
                    case BuffPartKind.Maneuvers:
                    {
                        // ★ v1.0.6 (audit 17): 5 % a point on a trip or a bull rush, for a unit that has one to use.
                        if (off.Enemy == null || ally != ctx.Unit || ctx.AllowedAbilities == null ||
                            !ctx.AllowedAbilities.Any(a => (AbilityProfile.Get(a)?.Maneuvers.Count ?? 0) > 0)) break;
                        sum.Once += Mathf.Clamp(amount * 0.05f, -0.5f, 0.5f) * CombatMath.ControlWorth(off.Enemy) * 0.4f * Math.Min(rounds, 3f);
                        sum.Note($"maneuvers {amount:+0;-0}");
                        break;
                    }
                    case BuffPartKind.NoCombatValue:
                        sum.Note("nothing for the fight");
                        break;
                }
            }
            return sum;
        }

        private static int FavoredEnemyBonus(UnitEntityData unit, UnitEntityData enemy)
        {
            var entries = unit?.Get<Kingmaker.UnitLogic.Parts.UnitPartFavoredEnemy>()?.Entries;
            int best = 0;
            if (entries == null) return best;
            foreach (var entry in entries)
            {
                if (entry?.CheckedFeatures == null || entry.Bonus <= best) continue;
                foreach (var fact in entry.CheckedFeatures)
                    if (fact != null && enemy.Descriptor.HasFact(fact)) { best = entry.Bonus; break; }
            }
            return best;
        }

        /// <summary>A weapon enchantment on the off hand's weapon or a creature's other limbs, by their share of the attacks.</summary>
        private static void ReadOtherHand(TacticalContext ctx, UnitEntityData ally, Offence off, BuffPart p, float amount, ref BuffExtras sum)
        {
            float share = CombatMath.HandShareOf(off.WeaponQuote, ally, p.Hand);
            if (!(share > 0f)) return;
            if (p.Conditional) share *= 0.5f;
            if (p.EnemyCheck != null) share *= EnemyCheckShare(ctx, p.EnemyCheck);
            if (p.AgainstAlignment.HasValue) share *= EnemyAlignmentShare(ctx, p.AgainstAlignment.Value);
            if (p.CritOnly) share *= Mathf.Clamp01(off.BaseThreat) * off.HitChance;
            if (!(share > 0f)) return;
            string hand = p.Hand == EnchantedHand.Off ? "off hand" : "limbs";
            switch (p.Kind)
            {
                case BuffPartKind.WeaponEnhancement:
                {
                    // The off hand's own enhancement; a creature's limbs have none unless something gives it.
                    int has = p.Hand == EnchantedHand.Off ? Kingmaker.Designers.GameHelper.GetItemEnhancementBonus(ally.Body?.SecondaryHand?.MaybeWeapon) : 0;
                    float gain = p.AddsToWeapon ? amount : Math.Max(0f, amount - has);
                    sum.Attack += gain * share;
                    sum.Damage += gain * share;
                    if (gain > 0f) sum.Note($"{hand} +{gain:0}");
                    break;
                }
                case BuffPartKind.Damage:
                    if (p.Energy) sum.PureDamage += amount * share; else sum.Damage += amount * share;
                    if (amount > 0f) sum.Note($"{hand} damage +{amount:0.#}");
                    break;
                case BuffPartKind.ExtraAttack:
                    // One attack more at the full bonus, whichever of its weapons makes it.
                    sum.Attacks = Math.Max(sum.Attacks, amount);
                    break;
                case BuffPartKind.GhostTouch:
                    if (off.Enemy != null && CombatMath.GhostHalves(off.Enemy, off.Weapon)) sum.DamageShare += share;
                    break;
            }
        }

        private static int AbilityBonus(UnitEntityData unit, StatType stat)
        {
            try { return (unit.Stats.GetStat(stat) as ModifiableValueAttributeStat)?.Bonus ?? 0; }
            catch { return 0; }
        }

        private static float MeleeReachOf(Offence off) => Math.Max(1.8f, off.Weapon?.AttackRange.Meters ?? 1.8f);

        /// <summary>
        /// One move's metres for a buff that lasts. ★ v1.0.7 review2: also for the unit deciding once its move is spent (MoveRange is 0
        /// then, and every enemy counted as a long walk away: speed and reach were worth more after walking than before).
        /// </summary>
        private static float MoveMetersOf(TacticalContext ctx, UnitEntityData ally) =>
            ally == ctx.Unit && ctx.MoveRange > 0f ? ctx.MoveRange : (ally.Stats?.Speed?.ModifiedValue ?? 30) * 0.3048f;

        private static bool CanWalkOn(UnitEntityData ally)
        {
            try { return ally.Descriptor.State.CanMove; } catch { return true; }
        }

        /// <summary>Not held from attacking: a unit that holds a grapple or is pinned has no standard action.</summary>
        private static bool CanAttackWith(UnitEntityData ally)
        {
            try { return ally.Descriptor.State.CanAct && !ally.Descriptor.State.HasCondition(UnitCondition.CantUseStandardActions); }
            catch { return true; }
        }
    }
}
