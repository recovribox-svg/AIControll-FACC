// ★ v1.0.3 review4 (feature brief, batch B): buffs priced against what the enemies in the fight can do.
//
// 1. Save bonuses. A point was worth 2.5 % of everything that comes at the ally, sword blows included, and a bonus against one kind
//    of effect its share of the enemies. Now the enemies' own spells with a use left, as the round's threat assessment reads them
//    (EnemyThreat.CastsOf), are priced one by one: how much less often this ally fails that save, times the spell's harm.
// 2. Losing the ally. Protection from an alignment blocks Dominate Person and its kind from casters of that alignment
//    (AddSpellImmunity's list, SpecificBuffImmunity); nothing read it. A hold or a take-over is not damage: it is priced by the
//    ally's output for the rounds it is lost, twice that when it fights for the enemy, times the fall in the chance it happens.
// 3. An enemy's armour class. A point was a flat 4 % of its worth whatever the party's hit chance; now by how much more often the
//    party's weapon users hit it, by the d20: nothing where only a natural 20 hits even after the penalty.
//
// No scan of its own: the casts come from the once-a-round assessment, the rolls from the frame's cached weapon estimates.
using System;
using System.Collections.Generic;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.FactLogic;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>One read save bonus of a buff: by save, and what it works against.</summary>
        private struct SaveGain
        {
            public float Fortitude, Reflex, Will;
            public SpellDescriptor Against;
            public AlignmentComponent? Alignment;
            /// <summary>An immunity to what <see cref="Against"/> names.</summary>
            public bool Immunity;

            public float Of(SavingThrowType save) =>
                save == SavingThrowType.Fortitude ? Fortitude : save == SavingThrowType.Reflex ? Reflex : save == SavingThrowType.Will ? Will : 0f;
        }

        /// <summary>One of the enemies' casts as it threatens one ally.</summary>
        private sealed class CastExposure
        {
            public UnitEntityData Enemy;
            public EnemyThreat.CastRead Cast;
            /// <summary>The chance per round that it is cast at this ally.</summary>
            public float Aimed;
            /// <summary>The chance it then works on it now; its save's part of that.</summary>
            public float Lands, Fails;
            /// <summary>The share of its damage that gets through now.</summary>
            public float Through;
            /// <summary>The ally is immune to its control already.</summary>
            public bool HoldImmune;
        }

        /// <summary>A bonus on every save, or on the one <paramref name="share"/> of 1/3 names.</summary>
        private static SaveGain SaveGainOf(StatType stat, float share, float amount)
        {
            var gain = new SaveGain();
            if (share > 0.3f && share < 0.4f && (stat == StatType.SaveFortitude || stat == StatType.SaveReflex || stat == StatType.SaveWill))
            {
                if (stat == StatType.SaveFortitude) gain.Fortitude = amount;
                else if (stat == StatType.SaveReflex) gain.Reflex = amount;
                else gain.Will = amount;
            }
            else gain.Fortitude = gain.Reflex = gain.Will = amount * share;
            return gain;
        }

        /// <summary>The save an ability score feeds by itself; every save for a link to all three (Divine Grace).</summary>
        private static StatType SaveOfStat(StatType stat) =>
            stat == StatType.Constitution ? StatType.SaveFortitude : stat == StatType.Dexterity ? StatType.SaveReflex :
            stat == StatType.Wisdom ? StatType.SaveWill : StatType.Unknown;

        /// <summary>What the enemies can cast at <paramref name="ally"/> (read once per appraisal frame), or null before any was
        /// assessed.</summary>
        private static List<CastExposure> CastsAgainst(TacticalContext ctx, UnitEntityData ally, Defence def)
        {
            if (def.CastsRead) return def.Casts;
            def.CastsRead = true;
            int party = Math.Max(1, ctx.Allies.Count), sampled = 0;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy == null || CombatMath.IsDisabled(enemy) || !EnemyThreat.CastsOf(enemy, out var casts, out var victim, out float casting)) continue;
                if (def.Casts == null) def.Casts = new List<CastExposure>();
                if (casts.Count == 0) continue;
                if (sampled++ >= CounterBuffRules.Enemies) break;
                float total = 0f;
                foreach (var cast in casts) total += cast.Value;
                if (!(total > 0f)) continue;
                foreach (var cast in casts)
                {
                    try
                    {
                        bool inArea = cast.Profile.IsAoE && victim != null && victim != ally &&
                                      Vector3.Distance(victim.Position, ally.Position) <= cast.Profile.AoERadius + ally.Corpulence;
                        float aimed = casting * cast.Value / total * CounterBuffRules.AimShare(victim == ally, inArea, party);
                        if (!(aimed > 0.03f)) continue;   // hardly ever at this ally: not worth its rolls
                        float lands = CombatMath.EffectChance(enemy, ally, cast.Ability, cast.Profile, damage: false);
                        if (!(lands > 0f)) continue;
                        bool immune = cast.HeldRounds > 0f && AbilityClassifier.HasCCImmunity(ally, cast.Profile.Control);
                        if (!immune && cast.HeldRounds > 0f)
                            foreach (var buff in cast.Profile.TargetBuffs)
                                if (CombatMath.BuffImmune(ally, buff, cast.Ability)) { immune = true; break; }
                        if (immune && !(cast.Damage > 0f)) continue;
                        def.Casts.Add(new CastExposure
                        {
                            Enemy = enemy, Cast = cast, Aimed = aimed, Lands = lands, HoldImmune = immune,
                            Through = cast.Damage > 0f ? CombatMath.EffectChance(enemy, ally, cast.Ability, cast.Profile, damage: true) : 0f,
                            Fails = cast.Profile.Save == SavingThrowType.Unknown ? 1f : CombatMath.SaveFailChance(cast.Ability, cast.Profile.Save, ally)
                        });
                    }
                    catch
                    {
                        // An unread cast gives no protection a price.
                    }
                }
            }
            return def.Casts;
        }

        /// <summary>
        /// What the buff's save bonuses, immunities and spell blocks keep off <paramref name="ally"/>: hit points a round (the
        /// return value), and what a smaller chance of losing it is worth over <paramref name="rounds"/>
        /// (<paramref name="heldWorth"/>). Null when no enemy was assessed: the flat price applies.
        /// </summary>
        private static float? CastProtection(TacticalContext ctx, UnitEntityData ally, Defence def, List<SaveGain> gains, List<BuffPart> blocks,
                                              float rounds, out float heldWorth, out string against)
        {
            heldWorth = 0f;
            against = null;
            var casts = CastsAgainst(ctx, ally, def);
            if (casts == null) return null;
            // The holder's current saves have the appraised buff's bonus already (AppraiseHeldBuff).
            int sign = s_AppraiseWithout == null ? 1 : -1;
            float kept = 0f, most = 0f;
            foreach (var c in casts)
            {
                var profile = c.Cast.Profile;
                float before = c.Lands, after = c.Lands;
                bool immune = Blocked(blocks, c, out bool holdOnly);
                float bonus = 0f;
                if (!immune && gains != null)
                    foreach (var g in gains)
                    {
                        if (g.Alignment.HasValue && !c.Enemy.Descriptor.Alignment.ValueRaw.HasComponent(g.Alignment.Value)) continue;
                        if (g.Against != SpellDescriptor.None && (g.Against & c.Cast.Descriptor) == 0) continue;
                        if (g.Immunity)
                        {
                            if ((bool)c.Enemy.State.Features.MythicReduceResistances) continue;
                            immune = holdOnly = true;
                            break;
                        }
                        bonus += g.Of(profile.Save);
                    }
                float damagePart = 0f;
                if (immune)
                {
                    if (sign < 0) continue;   // its present immunity hides what it would lose
                    after = 0f;
                    damagePart = holdOnly ? 0f : 1f;
                }
                else
                {
                    int points = Mathf.RoundToInt(bonus);
                    if (points == 0 || profile.Save == SavingThrowType.Unknown || profile.NestedSaves?.Count > 0 || !(c.Fails > 0f)) continue;
                    float other = CombatMath.SaveFailChance(c.Cast.Ability, profile.Save, ally, -points * sign);
                    float with = sign > 0 ? other : c.Fails, without = sign > 0 ? c.Fails : other;
                    before = c.Lands * without / c.Fails;
                    after = c.Lands * with / c.Fails;
                    damagePart = CounterBuffRules.Prevented(ValueModel.SaveEffectFactor(without, profile.HalfOnSave),
                                                            ValueModel.SaveEffectFactor(with, profile.HalfOnSave));
                }
                float hp = c.Cast.Damage * c.Through * c.Aimed * damagePart;
                float held = c.HoldImmune ? 0f : CounterBuffRules.LossPrevented(c.Cast.HeldRounds * AllyPerRound(ally), c.Aimed * before, c.Aimed * after, rounds);
                kept += hp;
                heldWorth += held;
                float weight = Math.Abs(hp) * rounds + Math.Abs(held);
                if (weight > most) { most = weight; against = $"{c.Enemy.CharacterName}'s {c.Cast.Ability.Name}"; }
            }
            return kept;
        }

        /// <summary>
        /// A part that refuses the cast by name: AddSpellImmunity of the "specific" kind (the whole spell) or SpecificBuffImmunity
        /// (<paramref name="holdOnly"/>: only the buff it puts on), against casters of its alignment.
        /// </summary>
        private static bool Blocked(List<BuffPart> blocks, CastExposure c, out bool holdOnly)
        {
            holdOnly = false;
            if (blocks == null) return false;
            foreach (var part in blocks)
            {
                if (part.BlocksFrom != AlignmentComponent.None && !c.Enemy.Descriptor.Alignment.ValueRaw.HasComponent(part.BlocksFrom)) continue;
                if (part.BlockedSpells != null)
                    foreach (var spell in part.BlockedSpells)
                        if (spell != null && spell == c.Cast.Ability.Blueprint) return true;
                if (part.BlockedBuff != null)
                    foreach (var buff in c.Cast.Profile.TargetBuffs)
                        if (buff == part.BlockedBuff) { holdOnly = true; return true; }
            }
            return false;
        }

        private struct PartyHit { public int Attack, Armor; public float Damage; }

        /// <summary>The party's weapon attacks on an enemy, for one frame (cleared with the other appraisal reads).</summary>
        private static readonly Dictionary<string, PartyHits> s_PartyHits = new Dictionary<string, PartyHits>();

        /// <summary>★ v1.0.7: kept for the round while the enemy's armour class and the party's size stay the same. It was read again
        /// by every decision with an armour penalty to price: eight allies' attacks on every enemy, 20 to 60 ms (Appraise Foe, Aid
        /// Another). Only numbers are kept, no units.</summary>
        private sealed class PartyHits
        {
            public int Fight, Round, Armor, Allies;
            public List<PartyHit> Hits;
        }

        /// <summary>A new fight starts without the last one's reads.</summary>
        internal static void ForgetPartyHits() => s_PartyHits.Clear();

        /// <summary>The share of <paramref name="enemy"/>'s worth a penalty of <paramref name="points"/> to its armour class takes.</summary>
        private static float ArmorPenaltyShare(TacticalContext ctx, UnitEntityData enemy, float points)
        {
            int whole = Mathf.RoundToInt(points);
            if (whole <= 0) return 0f;
            float now = 0f, more = 0f;
            foreach (var hit in PartyHitsOn(ctx, enemy))
            {
                float before = CombatMath.HitProbability(hit.Attack, hit.Armor);
                if (!(before > 0f)) continue;
                now += hit.Damage;
                more += hit.Damage * (CombatMath.HitProbability(hit.Attack, hit.Armor - whole) / before - 1f);
            }
            return now > 0f ? CounterBuffRules.ArmorPenaltyShare(more / now) : 0f;
        }

        private static List<PartyHit> PartyHitsOn(TacticalContext ctx, UnitEntityData enemy)
        {
            int armor = enemy.Stats?.AC?.ModifiedValue ?? 0;
            if (s_PartyHits.TryGetValue(enemy.UniqueId, out var kept) && kept.Fight == CombatMemory.Fight && kept.Round == CombatMemory.Round &&
                kept.Armor == armor && kept.Allies == ctx.Allies.Count) return kept.Hits;
            var hits = new List<PartyHit>();
            foreach (var ally in ctx.Allies)
            {
                if (hits.Count >= CounterBuffRules.Enemies) break;
                if (ally == null || CombatMath.IsDisabled(ally) || PureMagePolicy.IsActive(ally)) continue;
                var est = CombatMath.EstimateWeaponAttack(ally, enemy, full: false);
                if (est == null || !(est.ExpectedDamage > 0f)) continue;
                hits.Add(new PartyHit { Attack = est.FirstAttackBonus, Armor = est.FirstArmorClass, Damage = est.ExpectedDamage });
            }
            if (enemy.View != null)   // not in the scene yet: nobody can be priced against it, so nothing is kept
                s_PartyHits[enemy.UniqueId] = new PartyHits
                    { Fight = CombatMemory.Fight, Round = CombatMemory.Round, Armor = armor, Allies = ctx.Allies.Count, Hits = hits };
            return hits;
        }
    }
}
