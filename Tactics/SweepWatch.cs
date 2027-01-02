// ★ v1.0.8 release (review3 playtest): a cone or line an AI unit is casting in real time, read again until the cast goes off.
// The game aims it only then, from where the caster stands at where the target has got to (AbilityDeliverProjectile.Deliver), and
// takes whoever is on its way; the decision read both about 2 s earlier. arcan's Lightning Bolt was chosen with Wenduag and Tripper
// on its line and killed the Riding Dog, which the decision had not counted (44 damage). Ground-aimed bursts have this re-check
// since November (BurstWatch); cones and lines had none. Nothing is spent before the cast goes off, so the cancel is free.
// The verdict is the bursts' own (BurstRules.Judge): with Avoid Friendly Fire on, a new ally in the way cancels it; with it off,
// only when the new allies cost more than the cast was worth, or when no enemy is left in it.
using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    internal static class SweepWatch
    {
        private sealed class Entry
        {
            public UnitEntityData Unit;
            public UnitUseAbility Command;
            public AbilityProfile Profile;
            public float Value, Rounds;
            public bool AvoidFriendlyFire;
            /// <summary>The allies the decision counted: inside where they stood, or walking in.</summary>
            public readonly HashSet<UnitEntityData> Allies = new HashSet<UnitEntityData>();
            public readonly Dictionary<UnitEntityData, float> Costs = new Dictionary<UnitEntityData, float>();
            public double NextCheck;
        }

        /// <summary>Casting units at most; each has one cast at a time. Past it a cast keeps the checks of its decision.</summary>
        private const int MaxEntries = 32;
        /// <summary>The projectile sweeps on for a moment after the cast goes off: an ally is read at both ends of it.</summary>
        private const float SweepSeconds = 0.4f;

        private static readonly List<Entry> Entries = new List<Entry>();
        private static readonly List<(UnitEntityData unit, AbilityProfile profile, double at)> Cancels =
            new List<(UnitEntityData, AbilityProfile, double)>();
        private static readonly WalkRoute Route = new WalkRoute();   // the main thread only

        private static double Now => Kingmaker.Game.Instance?.TimeController?.GameTime.TotalSeconds ?? 0d;

        public static void Clear()
        {
            Entries.Clear();
            Cancels.Clear();
        }

        /// <summary>A cone or line was issued (real time); <paramref name="shape"/> is its area as the decision read it.</summary>
        internal static void Track(UnitEntityData unit, UnitUseAbility command, AbilityProfile profile, IProjectileArea shape,
                                   float value, float rounds, bool avoidFriendlyFire)
        {
            if (unit == null || command?.Ability == null || profile == null || shape == null || !shape.IsValid) return;
            Entries.RemoveAll(e => e.Unit == unit || Over(e));
            if (Entries.Count >= MaxEntries) return;
            var entry = new Entry
            {
                Unit = unit, Command = command, Profile = profile, Value = value, Rounds = rounds,
                AvoidFriendlyFire = avoidFriendlyFire, NextCheck = Now
            };
            float seconds = TacticalEngine.CastSecondsOf(command.Ability, true);
            foreach (var u in BurstWatch.RosterNow())
                if (IsAlly(unit, u) && Inside(shape, u, seconds, fromNow: true)) entry.Allies.Add(u);
            Entries.Add(entry);
        }

        private static bool Over(Entry e) => e.Command == null || e.Command.IsFinished || e.Command.IsActed;

        /// <summary>A party member, a summon of the party or an ally an enemy controls; never the caster (the game leaves it out).</summary>
        private static bool IsAlly(UnitEntityData caster, UnitEntityData u) =>
            u != null && u != caster && u.IsInGame && u.Descriptor?.State != null && !u.Descriptor.State.IsDead &&
            (TacticalEngine.IsTurnedAlly(u) || !caster.IsEnemy(u) && (u.IsPlayerFaction || u.CombatState?.IsInCombat == true));

        /// <summary>Inside as the cast goes off in <paramref name="seconds"/> or while it sweeps on; or anywhere until then.</summary>
        private static bool Inside(IProjectileArea shape, UnitEntityData u, float seconds, bool fromNow)
        {
            var route = u.Descriptor.State.IsConscious ? TacticalEngine.ReadRoute(u, Route) : null;
            if (route == null) return shape.ReachesAt(u, u.Position);
            float end = seconds + SweepSeconds, step = fromNow ? SpotRules.WalkInStep : SweepSeconds;
            for (float t = fromNow ? 0f : seconds; t <= end + 0.01f; t += step)
            {
                route.At(t, out float x, out float y, out float z);
                if (shape.ReachesAt(u, new Vector3(x, y, z))) return true;
            }
            return false;
        }

        /// <summary>
        /// <paramref name="unit"/>'s cone or line should not go off: the caller interrupts <paramref name="command"/> and decides
        /// again. Read while it casts only - a cast still walking to its spot has no origin yet.
        /// </summary>
        internal static bool ShouldCancel(UnitEntityData unit, out UnitUseAbility command, out string why)
        {
            command = null;
            why = null;
            if (Entries.Count == 0 || unit == null || !CombatMemory.IsRealTime) return false;
            Entry e = null;
            foreach (var entry in Entries) if (entry.Unit == unit) { e = entry; break; }
            if (e == null) return false;
            if (Over(e)) { Entries.Remove(e); return false; }
            double now = Now;
            if (!e.Command.IsStarted || now < e.NextCheck) return false;
            e.NextCheck = now + BurstRules.RecheckSeconds;
            try
            {
                var verdict = Evaluate(e, out string names);
                if (verdict == BurstRules.Verdict.Keep) return false;
                Cancels.RemoveAll(c => now - c.at > BurstRules.CancelWindowSeconds);
                int recent = 0;
                foreach (var c in Cancels) if (c.unit == unit && c.profile == e.Profile) recent++;
                if (verdict != BurstRules.Verdict.AllyPermanentDeath && !BurstRules.MayCancel(recent)) return false;
                Cancels.Add((unit, e.Profile, now));
                Entries.Remove(e);
                command = e.Command;
                why = $"{command.Ability.Name} cancelled before it goes off (" +
                      (verdict == BurstRules.Verdict.NothingInside ? "no enemy left in its way"
                       : verdict == BurstRules.Verdict.AllyPermanentDeath ? $"it could kill {names} for good"
                       : verdict == BurstRules.Verdict.AllyCostsMore ? $"{names} in its way now would cost more than it is worth"
                       : $"{names} in its way now") + ")";
                return true;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Burst] cone re-check {unit.CharacterName}: {ex.Message}");
                return false;
            }
        }

        private static BurstRules.Verdict Evaluate(Entry e, out string names)
        {
            names = null;
            var ability = e.Command.Ability;
            float left = Math.Max(0f, BurstWatch.CastTimeOf(e.Command, BurstRules.StandardCastSeconds) - e.Command.TimeSinceStart);
            // Aimed as the game will aim it: from the caster at where the target has got to by then.
            var aim = e.Command.Target;
            if (aim?.Unit != null)
            {
                var route = TacticalEngine.ReadRoute(aim.Unit, Route);
                if (route != null)
                {
                    route.At(left, out float x, out float y, out float z);
                    aim = new TargetWrapper(new Vector3(x, y, z));
                }
            }
            if (aim == null || !ProjectileArea.TryCreate(e.Profile, ability, aim, e.Unit.Position, out var shape)) return BurstRules.Verdict.Keep;
            int enemies = 0, added = 0;
            float cost = 0f;
            foreach (var u in BurstWatch.RosterNow())
            {
                if (u == null || u == e.Unit || !u.IsInGame || u.Descriptor?.State == null || u.Descriptor.State.IsDead) continue;
                if (!IsAlly(e.Unit, u))
                {
                    if (enemies == 0 && e.Unit.IsEnemy(u) && u.Descriptor.State.IsConscious && Inside(shape, u, left, fromNow: false)) enemies++;
                    continue;
                }
                if (e.Allies.Contains(u) || !Inside(shape, u, left, fromNow: false)) continue;
                if (!e.Costs.TryGetValue(u, out float price))
                {
                    if (TacticalEngine.MayEndForGood(ability, e.Profile, u))
                    {
                        names = u.CharacterName;
                        return BurstRules.Verdict.AllyPermanentDeath;
                    }
                    e.Costs[u] = price = TacticalEngine.SweepCost(e.Unit, ability, e.Profile, u, e.Rounds);
                }
                if (!(price > 0f)) continue;
                added++;
                cost += price;
                names = names == null ? u.CharacterName : names + ", " + u.CharacterName;
            }
            return BurstRules.Judge(e.AvoidFriendlyFire, added, cost, e.Value, enemies);
        }
    }

    public static partial class TacticalEngine
    {
        /// <summary>A cast that may kill <paramref name="ally"/> for good or leave it a lasting affliction (a summon excepted).</summary>
        internal static bool MayEndForGood(Kingmaker.UnitLogic.Abilities.AbilityData ability, AbilityProfile profile, UnitEntityData ally)
        {
            if (IsSummonUnit(ally)) return false;
            return CombatMath.CanKillPermanently(ability) && PermanentDeathRules.Vetoed(CombatMath.PermanentDeathRisk(ability, profile, ally)) ||
                   profile.HasPermanentAfflictions && profile.AppliesPermanentAffliction(ability, ally);
        }

        /// <summary>What a cone or line costs an ally it takes in: its damage, and its control by the share it would take of it.</summary>
        internal static float SweepCost(UnitEntityData caster, Kingmaker.UnitLogic.Abilities.AbilityData ability, AbilityProfile profile,
                                        UnitEntityData ally, float rounds)
        {
            float cost = 0f;
            if (profile.DealsDamage)
            {
                float damage = CombatMath.EstimateAbilityDamage(ability, profile, ally);
                if (damage > 0f) cost += AllyFireCost(ally, damage, rounds);
            }
            if (profile.ControlStrength != ControlStrength.None && ally.Descriptor.State.IsConscious)
            {
                bool takes = profile.TargetBuffs.Count == 0;
                foreach (var b in profile.TargetBuffs)
                    if (profile.BuffAppliesTo(b, ability, ally) != EffectApplies.No && !CombatMath.BuffImmune(ally, b, ability)) { takes = true; break; }
                if (takes)
                    cost += ValueModel.PerRound(Level(ally)) * ControlShare(profile.ControlStrength, false, false) *
                            CombatMath.EffectChance(caster, ally, ability, profile, damage: false) * (profile.IsOneShot ? 1f : Math.Min(rounds, 3f));
            }
            return cost;
        }
    }
}
