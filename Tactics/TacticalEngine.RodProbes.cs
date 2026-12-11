// ★ M4 follow-up (author request): Selective, Reach and Bolstered metamagic rods (rules in MetamagicRodRules).
//
// These three change no share of a value, so the M4.1 reading (CoupleMetamagicRods) left them alone:
// - Selective keeps the caster's allies out of the area where the game's rule allows it (AbilityTargetsAround, a projectile's
//   CanTargetUnit, a lasting area's CheckSelective: the area can target both sides and has no "is ally" condition);
// - Reach moves a touch spell to close range, close to medium and medium to long (BlueprintAbility.GetRange), and a touch
//   becomes a ray (AbilityData.IsRay; UnitUseAbility casts a held touch's delivery straight away);
// - Bolstered adds 2 points per damage die (MetamagicHelper.GetBolsteredDamageBonus) and deals the same to every other enemy
//   within 5 feet of a creature the spell damages (UnitPartBolsteredAoE), and drops precision damage on the spell's damage.
//
// The game reads all three from the cast: AbilityData.HasMetamagic (spellbook metamagic, or a rod that is on) and the cast's
// parameters (RuleCalculateAbilityParams adds the AbilityData's MetamagicData). A copy of the spell whose MetamagicData also
// carries the rod's metamagic - at no level cost, as a rod adds none - is the cast as the game makes it with the rod on: the
// friendly-fire rule, the native cone, line and area queries, the range and approach, and the damage estimate all read it,
// and the game's own equality keeps it apart in every cache. Such a copy is scored like any spell (EvaluateAbility); its
// options go back to the real spell with the rod attached, worth the plain cast's best plus what the rod adds after the
// charge's restraint (MetamagicRodRules.WithRodValue). The rod goes on just before the cast and must go on
// (Candidate.RodRequired). ★ m4b review (limit): options that walk first are kept - the walk to a spot is made without the
// rod and the next decision pairs it again; a Reach cast with a walk goes in one command with the rod on (the game's approach
// reads the rod), and a Reach touch is no longer walked into touch range first.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.Designers.Mechanics.Facts;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The metamagic a rod probe prices: the three the engine reads from the cast itself.</summary>
        public const Metamagic ProbeMetamagic = Metamagic.Selective | Metamagic.Reach | Metamagic.Bolstered;

        private static readonly MethodInfo s_MemberwiseClone =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// A copy of <paramref name="ability"/> that also carries <paramref name="flags"/> as spellbook-style metamagic with no
        /// level cost - the same spell, slot and level, as a rod casts it. Null when it cannot be made.
        /// </summary>
        internal static AbilityData MetamagicProbe(AbilityData ability, Metamagic flags)
        {
            if (ability == null || flags == 0 || s_MemberwiseClone == null) return null;
            try
            {
                var probe = (AbilityData)s_MemberwiseClone.Invoke(ability, null);
                var data = ability.MetamagicData?.Clone() ?? new MetamagicData();
                data.Add(flags);
                probe.MetamagicData = data;
                return probe;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Rod] {ability.Name}: no probe ({ex.Message})");
                return null;
            }
        }

        /// <summary>The rods that may go on now whose metamagic a probe prices (once per decision).</summary>
        private static List<KeyValuePair<ActivatableAbility, MetamagicRodMechanics>> ProbeRods(TacticalContext ctx)
        {
            if (ctx.ProbeRodsRead) return ctx.ProbeRods;
            ctx.ProbeRodsRead = true;
            var rods = SwitchableRods(ctx.Unit);
            if (rods == null) return null;
            foreach (var pair in rods)
                // Only rods whose metamagic is all of these three: a rod that also empowers or maximizes (the Rod of Magical
                // Affinity) is paired by CoupleMetamagicRods, which prices those.
                if ((pair.Value.Metamagic & ProbeMetamagic) != 0 && (pair.Value.Metamagic & ~ProbeMetamagic) == 0)
                    (ctx.ProbeRods ??= new List<KeyValuePair<ActivatableAbility, MetamagicRodMechanics>>()).Add(pair);
            return ctx.ProbeRods;
        }

        /// <summary>A spell scored this decision that a probe rod may go with: the plain cast's options in the list.</summary>
        internal readonly struct RodProbeEntry
        {
            internal readonly AbilityData Ability;
            internal readonly AbilityProfile Profile;
            internal readonly int First, End;
            internal RodProbeEntry(AbilityData ability, AbilityProfile profile, int first, int end)
            { Ability = ability; Profile = profile; First = first; End = end; }
        }

        /// <summary>A spellbook spell of the unit's own, cast as itself, that a probe rod could go with.</summary>
        private static bool RodProbeCarrier(TacticalContext ctx, AbilityData ability, AbilityProfile profile) =>
            ability != null && profile != null && ability.Spellbook != null && ability.SourceItem == null && ability.MagicHackData == null &&
            ability.StickyTouch == null && ability.Blueprint.Type == AbilityType.Spell && ProbeRods(ctx) != null;

        /// <summary>
        /// What the rod's metamagic could change for this spell now. Selective: an area that can catch allies, with an ally near
        /// an enemy. Reach: a touch, close or medium spell whose plain cast is not offered from where the caster stands.
        /// Bolstered: a damage spell whose plain cast is offered.
        /// </summary>
        private static bool ProbeCanMatter(TacticalContext ctx, AbilityData ability, AbilityProfile profile, Metamagic flags,
                                           float plainBest, bool plainCastsHere)
        {
            bool Adds(Metamagic m) => (flags & m) != 0 && !ability.HasMetamagic(m);
            if (Adds(Metamagic.Selective) && (profile.IsAoE || profile.IsProjectileArea) &&
                profile.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy &&
                (profile.DealsDamage || profile.HarmfulEffects || profile.ControlStrength != ControlStrength.None))
            {
                float near = profile.IsAoE ? 2f * profile.AoERadius + 2f : 12f;
                foreach (var ally in ctx.Allies)
                {
                    if (ally == null || ctx.TurnedAllies.Contains(ally)) continue;
                    foreach (var enemy in ctx.Enemies)
                        if (enemy != null && HorizontalDistance(ally.Position, enemy.Position) <= near) return true;
                }
            }
            if (Adds(Metamagic.Reach) && MetamagicRodRules.ReachExtends((int)ability.Range) && !plainCastsHere) return true;
            if (Adds(Metamagic.Bolstered) && profile.DealsDamage && plainBest > 0f) return true;
            return false;
        }

        /// <summary>
        /// The spells of this decision a Selective, Reach or Bolstered rod could go with, scored again as the game casts them with
        /// the rod on; what beats the plain cast by more than the charge's restraint joins the options with the rod attached.
        /// At most <see cref="MetamagicRodRules.MaxProbes"/> spells, the highest-level first.
        /// </summary>
        private static void AddRodProbes(TacticalContext ctx, List<Candidate> list, List<RodProbeEntry> entries)
        {
            var rods = ProbeRods(ctx);
            if (rods == null || entries == null || entries.Count == 0) return;
            float PlainBest(RodProbeEntry e)
            {
                float best = 0f;
                for (int i = e.First; i < e.End && i < list.Count; i++)
                    if (list[i].Kind == CandidateKind.Ability && list[i].Value > best) best = list[i].Value;
                return best;
            }
            bool PlainCastsHere(RodProbeEntry e)
            {
                for (int i = e.First; i < e.End && i < list.Count; i++)
                    if (list[i].Kind == CandidateKind.Ability && list[i].Value > 0f && !WalksBeforeActing(list[i])) return true;
                return false;
            }
            int probes = 0;
            bool boss = BossFight(ctx);
            foreach (var entry in entries.OrderByDescending(e => e.Ability.SpellLevel).ThenByDescending(PlainBest))
            {
                if (probes >= MetamagicRodRules.MaxProbes) break;
                float plain = PlainBest(entry);
                bool here = PlainCastsHere(entry);
                bool probed = false;
                foreach (var pair in rods)
                {
                    var flags = pair.Value.Metamagic;
                    if (!RodSuits(pair.Value, entry.Ability) || !ProbeCanMatter(ctx, entry.Ability, entry.Profile, flags, plain, here)) continue;
                    // ★ v1.0.0: a charge kept for a harder fight is not scored at all (MetamagicRodRules.ChargeKeep).
                    float keep = RodChargeKeep(ctx, boss, pair.Key, pair.Value, entry.Ability);
                    if (!(keep > 0f)) continue;
                    var probe = MetamagicProbe(entry.Ability, flags);
                    if (probe == null) continue;
                    probed = true;
                    List<Candidate> options;
                    try { options = EvaluateAbility(ctx, probe).ToList(); }
                    catch (Exception ex)
                    {
                        ReportOnce($"rod-probe|{entry.Ability.Blueprint.AssetGuid}|{ex.GetType().Name}",
                            () => $"[Rod] {entry.Ability.Name} with {pair.Key.Name}: not scored ({ex.GetType().Name}: {ex.Message})");
                        continue;
                    }
                    foreach (var option in options)
                    {
                        if (option.Kind != CandidateKind.Ability || option.InfusionSwitch != null) continue;
                        // ★ m4b review (limit): options that walk first are kept. A walk to a spot (MoveFirst) or a touch's
                        // walk into reach (TouchApproachFirst) is made with the rod off, to the spot or range the probe was
                        // priced for; the cast follows on the next decision, which pairs the rod again from there. A walk and
                        // cast in one command goes with the rod on: the game approaches to the reached range itself.
                        var withRod = option.CopyAs(entry.Ability);
                        float value = MetamagicRodRules.WithRodValue(plain, option.Value, keep, out float worth);
                        if (value < 0f) continue;
                        withRod.Value = value;
                        withRod.Rod = pair.Key;
                        withRod.RodGain = worth;
                        withRod.RodRequired = true;
                        withRod.RodMetamagic = flags;
                        withRod.RodProbe = probe;
                        withRod.Label += $" [{pair.Key.Name} +{worth:F1}]";
                        list.Add(withRod);
                        ReportOnce($"rod|{ctx.Unit.UniqueId}|{CombatMemory.Round}|{withRod.Key}|{pair.Key.Blueprint.AssetGuid}",
                            () => $"[Rod] {ctx.Unit.CharacterName}: {pair.Key.Name} with {entry.Ability.Name} = {worth:F1} " +
                                  $"({flags}: {option.Value:F1} against the plain cast's {plain:F1})");
                    }
                }
                if (probed) probes++;
            }
        }

        /// <summary>
        /// ★ M4 follow-up: what a Bolstered cast's 5-foot splash is worth: every other enemy within 5 feet of an enemy it damages
        /// (and outside the cast) takes the bonus when that damage lands. ★ m4b review (limit): by the game's key per projectile
        /// (MetamagicRodRules.BolsteredSplash) - each ray or missile adds up, a burst's, cone's, line's or chain's hits count once,
        /// when any of them lands. An ally
        /// under an enemy's control the splash reaches is a cost, as any friendly fire.
        /// </summary>
        private static float BolsteredSplashValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                  List<UnitEntityData> recipients, List<KeyValuePair<UnitEntityData, float>> hits,
                                                  ref float turnedCost, ref List<string> turnedHurt)
        {
            int deliveries = profile.SimpleProjectiles != null ? CombatMath.ProjectileDeliveriesOn(ability, profile, hits[0].Key) : 1;
            bool perProjectile = deliveries > 1;
            Dictionary<UnitEntityData, MetamagicRodRules.BolsteredSplash> splashed = null;
            foreach (var hit in hits)
            {
                var at = hit.Key.Position;
                foreach (var other in ctx.Enemies)
                {
                    if (other == null || other == hit.Key || recipients.Contains(other)) continue;
                    if (!MetamagicRodRules.WithinBolsteredSplash(HorizontalDistance(at, other.Position), other.Corpulence)) continue;
                    float bonus = CombatMath.BolsteredSplashDamage(ability, profile, hit.Key, other);
                    if (!(bonus > 0f)) continue;
                    splashed ??= new Dictionary<UnitEntityData, MetamagicRodRules.BolsteredSplash>();
                    splashed.TryGetValue(other, out var acc);
                    acc.Add(bonus, hit.Value, deliveries);
                    splashed[other] = acc;
                }
            }
            if (splashed == null) return 0f;
            float value = 0f;
            foreach (var pair in splashed)
            {
                var other = pair.Key;
                float expected = pair.Value.Expected(perProjectile), chance = pair.Value.Chance;
                if (!(expected > 0f)) continue;
                if (ctx.TurnedAllies.Contains(other))
                {
                    turnedCost += Math.Min(expected, Math.Max(0f, other.HPLeft)) * 2f;
                    (turnedHurt ??= new List<string>()).Add(other.CharacterName);
                    continue;
                }
                value += DamageValue(other, expected, chance);
            }
            return value;
        }
    }
}
