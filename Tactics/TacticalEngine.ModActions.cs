// ★ v1.0.6 review3: what the abilities of AbilityProfile.ModActions.cs are worth - Kitchen Sink's Whirlwind, Blitz, gunslinger
// deeds and Channel Smite, Microscopic Content Expansion's leaps, teleport attacks and Startoss Comet. Every number is the game's
// own estimate of the attack that lands (CombatMath), with the prices every other option pays (landing, allies, saves).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.Utility;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Commands;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private const string FrightenedBuff = "f08a7239aa961f34c8301518e71d4cdf";
        private const string ShakenBuff = "25ec6cb6ab1845c48a95f9c20b034220";
        private const string GunslingerClass = "75d6cb49e4824f56a812be2c5fd0252a";
        private const string AirborneFact = "70cffb448c132fa409e49156d013b175";

        #region Weapon attacks

        /// <summary>The value of a mod's weapon attack (AbilityProfile.IsModAttack).</summary>
        private static float ModAttackValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile, UnitEntityData target, out string why)
        {
            why = "dmg";
            var unit = ctx.Unit;
            if (profile.ModUse == ModUse.Whirlwind) return WhirlwindValue(ctx, out why);
            if (target == null || !unit.IsEnemy(target)) { why = "not an enemy"; return 0f; }
            if (ctx.TurnedAllies.Contains(target)) { why = "an ally under an enemy's control"; return 0f; }
            if (profile.ModUse == ModUse.StartossComet) return StartossCometValue(ctx, profile, target, out why);
            if (profile.ModUse == ModUse.BladedDash) return BladedDashValue(ctx, profile, target, out why);

            // ★ the Flying Kick's single attack takes the place of one attack of the flurry that follows: together the full attack.
            bool charge = profile.ModUse == ModUse.DimensionalAssault;
            bool full = !charge || (unit.Descriptor.State.Features.Pounce && !unit.Descriptor.State.HasCondition(UnitCondition.Staggered));
            var est = CombatMath.EstimateWeaponAttack(unit, target, full);
            if (est == null || est.IsRanged) { why = "no melee attack"; return 0f; }
            float credit = charge ? ChargeCredit : 1f;
            float value = DamageValue(target, est, credit) * WakeFactor(target, est.ExpectedDamage * credit) * AttackWeight(ctx, target, false);
            if (value <= 0f) { why = "nothing to gain"; return 0f; }
            why = $"dmg:{est.Attacks} attack{(est.Attacks == 1 ? "" : "s")}";
            if (profile.ModUse == ModUse.FullAttack || InRangeNow(unit, target.Position, est.Reach, true)) return value;
            // The mods put the unit beside the target without attacks of opportunity; it then stands there.
            float cost = LandingCost(ctx, ModLanding(unit, target, profile.ModUse), charge ? -2 : 0);
            if (cost > 0.5f) why += $" (landing -{cost:0.#})";
            return value - cost;
        }

        /// <summary>
        /// ★ v1.0.8 review2: Dark Codex's Bladed Dash. One attack at the full bonus on the target, or (Greater) on every enemy the
        /// dash passes; the unit ends in front of the target, where the target is looking, and the way provokes nothing.
        /// </summary>
        private static float BladedDashValue(TacticalContext ctx, AbilityProfile profile, UnitEntityData target, out string why)
        {
            var unit = ctx.Unit;
            why = "no melee weapon";
            if (unit.GetThreatHandMelee()?.Weapon == null) return 0f;
            Vector3 landing = target.Position + Quaternion.Euler(0f, target.Orientation, 0f) * Vector3.forward *
                              (unit.Corpulence + target.Corpulence + GameConsts.MinWeaponRange.Meters);
            int limit = AbilityProfile.ModField(profile.ModSource, "TargetLimit") is int count ? count : 1;
            float width = ((profile.ModSource as AbilityDeliverProjectile)?.LineWidth ?? 1.Feet()).Meters / 2f;
            float value = 0f;
            int reached = 0;
            // The dash gives its one attack to the first enemy on the way.
            foreach (var enemy in ctx.Enemies.OrderBy(e => (e.Position - unit.Position).sqrMagnitude))
            {
                if (reached >= limit) break;
                if (enemy != target && DistanceToSegment(enemy.Position, unit.Position, landing) > width + enemy.Corpulence) continue;
                if (ctx.TurnedAllies.Contains(enemy)) { why = "an ally under an enemy's control on the way"; return 0f; }
                var est = CombatMath.EstimateWeaponAttack(unit, enemy, full: false);
                if (est == null || est.IsRanged) continue;
                value += DamageValue(enemy, est) * WakeFactor(enemy, est.ExpectedDamage) * AttackWeight(ctx, enemy, false);
                reached++;
            }
            if (value <= 0f) { why = "nothing to gain"; return 0f; }
            why = $"dmg:{reached} on the way";
            float cost = LandingCost(ctx, landing, 0);
            if (cost > 0.5f) why += $" (landing -{cost:0.#})";
            return value - cost;
        }

        /// <summary>Where the mods put the unit: on the line to the target, its weapon's reach away for the kick, half of it for a teleport.</summary>
        private static Vector3 ModLanding(UnitEntityData unit, UnitEntityData target, ModUse use)
        {
            float range = unit.GetThreatHandMelee()?.Weapon?.AttackRange.Meters ?? 1.5f;
            float stay = use == ModUse.FlyingKick ? unit.Corpulence + target.Corpulence + range : range / 2f;
            return Vector3.MoveTowards(target.Position, unit.Position, stay);
        }

        /// <summary>What standing at <paramref name="at"/> costs after a leap or a teleport attack: the danger there, the allies left and the
        /// armour class the attack gives up (the rule of every walk into melee), and the harmful area it lands in.</summary>
        private static float LandingCost(TacticalContext ctx, Vector3 at, int armor)
        {
            float leaves, exposure;
            if (BadlyHurt(ctx))
            {
                exposure = ExposureCost(ctx, at);
                leaves = ValueModel.LeavesAlliesCost(PartyShift(ctx, at), OwnFall(ctx, at));
            }
            else exposure = HealthyExposure(ctx, at, false, out _, out leaves);
            float cost = exposure + leaves - Math.Min(0f, DefenseValue(ctx, at, armor));
            var area = new LandingArea();
            area.Danger = Analysis.AoeDangerAnalyzer.EnteringDanger(ctx.Unit, at, at, out area.Name, out area.RoundsLeft, out area.EndsInside, out area.Stop,
                out area.MovementOnly, out area.Affect, out area.Linger, out _);
            if (area.Danger > 0f)
                cost += AreaStayCost(ctx, ctx.Unit, area.Danger, area.RoundsLeft, area.EndsInside, area.MovementOnly, area.Affect, area.Linger,
                    () => ProvokeRisk(ctx, at, 1f, spoiledByHit: 0f)?.Cost ?? 0f);
            return Math.Max(0f, cost);
        }

        /// <summary>Whirlwind Attack: one attack with the melee hand at the full bonus on every enemy in its reach.</summary>
        private static float WhirlwindValue(TacticalContext ctx, out string why)
        {
            var unit = ctx.Unit;
            var hand = unit.GetThreatHandMelee();
            why = "no melee weapon";
            if (hand?.Weapon == null) return 0f;
            float sum = 0f;
            int reached = 0;
            foreach (var enemy in ctx.Enemies.Concat(ctx.TurnedAllies).Distinct())
            {
                float reach = unit.Corpulence + enemy.Corpulence + hand.Weapon.AttackRange.Meters;
                if ((enemy.Position - unit.Position).sqrMagnitude >= reach * reach || !unit.HasLOS(enemy)) continue;
                var est = CombatMath.EstimateWeaponAttack(unit, enemy, full: false);
                if (est == null || est.IsRanged) continue;
                if (ctx.TurnedAllies.Contains(enemy))
                {
                    sum -= TurnedAllyRules.TurnedAllyDamageCost(est.ExpectedDamage, enemy.HPLeft, AllyWorth(ctx, enemy));
                    continue;
                }
                sum += DamageValue(enemy, est) * WakeFactor(enemy, est.ExpectedDamage) * AttackWeight(ctx, enemy, false);
                reached++;
            }
            why = reached == 0 ? "no enemy in reach" : $"dmg:{reached} in reach";
            return sum;
        }

        /// <summary>Startoss Comet: one thrown attack with the Vital Strike dice the feats give, then - while each one hits - attacks on
        /// the nearest enemy within the weapon's range of the one before.</summary>
        private static float StartossCometValue(TacticalContext ctx, AbilityProfile profile, UnitEntityData target, out string why)
        {
            var unit = ctx.Unit;
            var source = profile.ModSource;
            bool Has(string field) => AbilityProfile.ModField(source, field) is BlueprintReferenceBase r && r.GetBlueprint() is BlueprintFeature f && unit.Descriptor.HasFact(f);
            BlueprintFeature Feature(string field) => (AbilityProfile.ModField(source, field) as BlueprintReferenceBase)?.GetBlueprint() as BlueprintFeature;
            why = "no thrown weapon";
            var est = CombatMath.EstimateWeaponAttack(unit, target, full: false);
            if (est == null || !est.IsRanged) return 0f;
            int vital = Has("m_VitalStrikeGreater") ? 4 : Has("m_VitalStrikeImproved") ? 3 : Has("m_VitalStrike") ? 2 : 1;
            float expected = est.ExpectedDamage;
            if (vital > 1) expected += CombatMath.VitalStrikeExtra(unit, target, est, vital, Feature("m_MythicBlueprint"), Feature("m_RowdyFeature"));
            float value = DamageValue(target, expected, est.AnyHitChance) * AttackWeight(ctx, target, true) * WakeFactor(target, expected);

            int more = Has("m_StartossShower") ? 1 + (int)unit.Stats.BaseAttackBonus / 5 : 1;
            bool again = Has("m_StarossCometMythic");
            if (again) more *= 2;
            float range = est.Weapon?.AttackRange.Meters ?? 0f;
            var left = ctx.Enemies.Where(e => e != target && e.State.IsConscious).ToList();
            var from = target;
            float reached = est.FirstHitChance;
            int chained = 0;
            for (; more > 0 && reached > 0.02f; more--)
            {
                var next = left.Where(e => HorizontalDistance(e.Position, from.Position) <= e.Corpulence + from.Corpulence + range)
                               .OrderBy(e => (e.Position - from.Position).sqrMagnitude).FirstOrDefault();
                var hit = next == null ? null : CombatMath.EstimateWeaponAttack(unit, next, full: false);
                if (hit == null) break;
                value += ctx.TurnedAllies.Contains(next)
                    ? -TurnedAllyRules.TurnedAllyDamageCost(hit.ExpectedDamage * reached, next.HPLeft, AllyWorth(ctx, next))
                    : DamageValue(next, hit.ExpectedDamage * reached, hit.AnyHitChance * reached) * AttackWeight(ctx, next, true) * WakeFactor(next, hit.ExpectedDamage);
                reached *= hit.FirstHitChance;
                chained++;
                if (!again) left.Remove(next);
                from = next;
            }
            if (ProvokeObserver.WeaponProvokes(unit, est.Weapon))
            {
                var provoke = AttackRollProvokeRisk(ctx, unit.Position, 1);
                if (provoke != null) value = value * (1f - provoke.StopChance) - provoke.Cost;
            }
            why = chained > 0 ? $"dmg:1+{chained}" : "dmg";
            return value;
        }

        #endregion

        #region Firearms

        /// <summary>
        /// What a routine with a gun changes on top of its hits: the other enemies a scatter weapon's cone takes in, less the risk
        /// of shooting a broken gun (it explodes on its user and everyone beside it, and is gone when it is not magical).
        /// </summary>
        private static float GunExtras(UnitEntityData enemy, WeaponAttackEstimate est, float factor)
        {
            if (est?.Attacker == null || est.Weapon == null || !ModdedFirearms.Installed) return 0f;
            var gun = ModdedFirearms.GunOf(est.Attacker, est.Weapon);
            if (gun == null) return 0f;
            var unit = est.Attacker;
            float extra = 0f;
            if (gun.Scatter && est.IsRanged && ModdedFirearms.DistanceFeet(unit, enemy) <= 15f)
                foreach (var other in ModdedFirearms.Cone(unit, enemy.Position) ?? new List<UnitEntityData>())
                {
                    if (other == null || other == enemy || !unit.IsEnemy(other) || !other.State.IsConscious) continue;
                    if (IsTurnedAlly(other)) continue;
                    var hit = CombatMath.EstimateWeaponAttack(unit, other, full: false);
                    if (hit != null) extra += DamageValue(other, hit.ExpectedDamage * est.Attacks * factor, hit.AnyHitChance);
                }
            if (!gun.Broken) return extra;
            float harm = 0f;
            foreach (var near in (unit.Group?.Select(u => u) ?? new[] { unit }).Where(u => u != null && u.State.IsConscious))
                if (near == unit || ModdedFirearms.DistanceFeet(unit, near) <= gun.BurstFeet)
                {
                    float blast = CombatMath.WeaponDiceDamage(unit, near, est.Weapon) * (gun.Scatter ? 3f : 1f) *
                                  (1f + ValueModel.SpellSaveFailChance(FirearmRules.ExplosionDC, near.Stats.SaveReflex.ModifiedValue, false)) / 2f;
                    harm += TurnedAllyRules.TurnedAllyDamageCost(blast, near.HPLeft, ValueModel.AllyWorth(Level(near), s_GrappleHorizon, IsSummon(near)));
                }
            float risk = FirearmRules.ShotRisk(gun.Misfire, true, est.Attacks, harm, !est.Weapon.Blueprint.IsMagic, est.ExpectedDamage, s_GrappleHorizon);
            ReportOnce($"broken-gun|{CombatMemory.Fight}|{unit.UniqueId}",
                () => $"[Gun] {unit.CharacterName}: {est.Weapon.Name} is broken - a roll of {gun.Misfire} or less on any of {est.Attacks} shot(s) blows it up: -{risk:0.#} on shooting it");
            return extra - risk;
        }

        /// <summary>
        /// A gunslinger deed: its effects on a hit are scored as the ability's own (EffectChance knows the gun's roll), and the shot
        /// it makes is a weapon attack on top.
        /// </summary>
        private static float GunShotValue(TacticalContext ctx, AbilityProfile profile, UnitEntityData target, out string why)
        {
            why = null;
            var unit = ctx.Unit;
            if (target == null || !unit.IsEnemy(target)) return 0f;
            bool anyWeapon = profile.GunShot == GunShotKind.Weapon;
            var gun = anyWeapon ? null : ModdedFirearms.HeldGun(unit);
            if (gun == null && !anyWeapon) return 0f;
            float value = 0f, hit;
            var est = CombatMath.EstimateWeaponAttack(unit, target, full: false);
            if (est == null || (anyWeapon ? est.IsRanged && !(AbilityProfile.ModField(profile.ModSource, "CanBeRanged") is true) : !est.IsRanged)) return 0f;
            hit = est.FirstHitChance;
            switch (profile.GunShot)
            {
                case GunShotKind.Shot:
                case GunShotKind.Weapon:
                    value = DamageValue(target, est) * WakeFactor(target, est.ExpectedDamage);
                    break;
                case GunShotKind.DeadShot:
                {
                    var routine = CombatMath.EstimateWeaponAttack(unit, target, full: true) ?? est;
                    float dice = CombatMath.WeaponDiceDamage(unit, target, est.Weapon, diceOnly: true);
                    float hits = routine.LineHits?.Sum() ?? hit;
                    float expected = FirearmRules.DeadShotDamage(routine.AnyHitChance, hits, est.FirstPerHit, dice);
                    value = DamageValue(target, expected, routine.AnyHitChance) * WakeFactor(target, expected) + GunExtras(target, est, 1f);
                    break;
                }
                case GunShotKind.Whip:
                    // The butt of the gun: 1d6, or 1d10 for a two-handed one, with the gun's enhancement; the trip is scored with the effects.
                    hit = CombatMath.GunButtHitChance(unit, target, gun);
                    float butt = hit * ((gun.Blueprint.Type.IsTwoHanded ? 5.5f : 3.5f) + gun.EnchantmentValue + Math.Max(0, unit.Stats.Strength.Bonus)) * est.FirstPhysicalFactor;
                    value = DamageValue(target, butt, hit) * WakeFactor(target, butt);
                    break;
            }
            float worth = CombatMath.ControlWorth(target) * (CombatMath.IsDisabled(target) ? 0.4f : 1f) * RoleWeight(ctx, RoleCategory.Control);
            if (profile.GunShotDisarms && HoldsManufacturedWeapon(target) && !(profile.GunShotNeedsSneak && CombatMath.ImmuneToPrecision(target)))
                value += hit * 0.6f * worth;
            if (profile.GunShotGrounds && !(profile.GunShotNeedsSneak && CombatMath.ImmuneToPrecision(target)) && FliesNow(target))
            {
                float falls = hit * (1f - ValueModel.SkillCheckChance(target.Stats.SkillMobility.ModifiedValue, 20));
                value += DamageValue(target, 7f * falls, falls) + (target.CanBeKnockedOff() ? falls * ControlShare(ControlStrength.Soft, false, false) * worth : 0f);
            }
            if (profile.GunShot != GunShotKind.Whip && est.IsRanged && ProvokeObserver.WeaponProvokes(unit, est.Weapon))
            {
                var provoke = AttackRollProvokeRisk(ctx, unit.Position, 1);
                if (provoke != null) value = value * (1f - provoke.StopChance) - provoke.Cost;
            }
            if (value > 0f) { value *= AttackWeight(ctx, target, profile.GunShot != GunShotKind.Whip && est.IsRanged); why = anyWeapon ? "dmg:attack" : "dmg:shot"; }
            return value;
        }

        private static bool FliesNow(UnitEntityData unit)
        {
            if (unit.Descriptor.State.Features.Flying) return true;
            return Kingmaker.Blueprints.ResourcesLibrary.TryGetBlueprint<Kingmaker.Blueprints.Facts.BlueprintUnitFact>(AirborneFact) is Kingmaker.Blueprints.Facts.BlueprintUnitFact fact &&
                   unit.Descriptor.HasFact(fact);
        }

        /// <summary>Menacing Shot: every enemy near enough is frightened, or shaken for a round when it saves.</summary>
        private static float MenacingShotValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile, out string why)
        {
            why = "nobody to frighten";
            var unit = ctx.Unit;
            var frightened = ResourcesLibrary.TryGetBlueprint<BlueprintBuff>(FrightenedBuff);
            var shaken = ResourcesLibrary.TryGetBlueprint<BlueprintBuff>(ShakenBuff);
            var gunslinger = ResourcesLibrary.TryGetBlueprint<BlueprintCharacterClass>(GunslingerClass);
            if (frightened == null || shaken == null || gunslinger == null) return 0f;
            int feet = AbilityProfile.ModField(profile.ModSource, "Feet") is int f ? f : 30;
            int level = unit.Descriptor.Progression.GetClassLevel(gunslinger);
            int dc = ModdedFirearms.DeedDc(unit, StatType.Wisdom);
            if (dc <= 0) return 0f;
            float rounds = Math.Min(3f, Math.Min(Math.Max(1, level), ctx.ExpectedRounds));
            float sum = 0f;
            int reached = 0;
            foreach (var enemy in ctx.Enemies)
            {
                if (ctx.TurnedAllies.Contains(enemy) || ModdedFirearms.DistanceFeet(unit, enemy) > feet) continue;
                if (CombatMath.BuffImmune(enemy, shaken, ability) || CombatMath.BuffImmune(enemy, frightened, ability)) continue;
                float fail = ValueModel.SpellSaveFailChance(dc, enemy.Stats.SaveWill.ModifiedValue, false);
                float worth = CombatMath.ControlWorth(enemy) * (CombatMath.IsDisabled(enemy) ? 0.4f : 1f);
                sum += worth * (fail * ControlShare(ControlStrength.Hard, false, false) * rounds + (1f - fail) * ControlShare(ControlStrength.Minor, false, false));
                reached++;
            }
            if (reached == 0) return 0f;
            why = $"cc:{reached}";
            float value = sum * RoleWeight(ctx, RoleCategory.Control);
            return ResourcesEndWithUnit(unit) ? value : value * (1f - RestDiscount(ctx, ability));
        }

        /// <summary>Quick Clear: the broken gun's attacks as they are against what they would be, for the rounds after this one.</summary>
        private static float QuickClearValue(TacticalContext ctx, out string why)
        {
            why = "no broken gun";
            var unit = ctx.Unit;
            var weapon = ModdedFirearms.BrokenGun(unit);
            if (weapon == null) return 0f;
            float best = 0f;
            foreach (var enemy in ctx.Enemies.OrderBy(ctx.Distance).Take(3))
            {
                if (ctx.TurnedAllies.Contains(enemy)) continue;
                var broken = CombatMath.EstimateWeaponAttack(unit, enemy, full: true);
                if (broken == null || broken.Weapon != weapon) continue;
                var repaired = CombatMath.EstimateWeaponAttack(unit, enemy, true, (w, i) =>
                    w == weapon ? new KeyValuePair<int, float>(FirearmRules.BrokenPenalty, FirearmRules.BrokenPenalty) : new KeyValuePair<int, float>(0, 0f));
                float now = DamageValue(enemy, broken);
                float then = DamageValue(enemy, repaired) + Math.Max(0f, -GunExtras(enemy, repaired, 1f));   // a working gun does not explode
                best = Math.Max(best, FirearmRules.RepairWorth(then, now, ctx.ExpectedRounds) * AttackWeight(ctx, enemy, true));
            }
            why = best > 0f ? "buff" : "nothing to shoot";
            return best;
        }

        #endregion

        #region Channel Smite

        private sealed class SmiteApi
        {
            internal MethodInfo Channel, HasUses, Dice, Harms;
        }

        private static readonly Lazy<SmiteApi> Smite = new Lazy<SmiteApi>(() =>
        {
            var source = AccessTools.TypeByName("KitchenSink.ChannelSmiteSource");
            var smite = AccessTools.TypeByName("KitchenSink.ChannelSmite");
            if (source == null || smite == null) return null;
            var api = new SmiteApi
            {
                Channel = AccessTools.Method(source, "Channel", new[] { typeof(UnitEntityData) }),
                HasUses = AccessTools.Method(source, "HasUses", new[] { typeof(UnitEntityData) }),
                Dice = AccessTools.Method(smite, "Dice", new[] { typeof(UnitEntityData), typeof(BlueprintAbility) }),
                Harms = AccessTools.Method(smite, "Harms", new[] { source, typeof(UnitEntityData) })
            };
            return api.Channel != null && api.HasUses != null && api.Dice != null && api.Harms != null ? api : null;
        });

        /// <summary>Channel Smite: the unit's next melee attack also deals its channel's dice (Will for half) when it hits a creature that energy harms.</summary>
        private static float ChannelSmiteValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile, out string why)
        {
            why = "no channel to use";
            var unit = ctx.Unit;
            var api = Smite.Value;
            var source = profile.ModSource;
            if (api == null || !(api.HasUses.Invoke(source, new object[] { unit }) is bool uses && uses)) return 0f;
            if (!(api.Channel.Invoke(source, new object[] { unit }) is BlueprintAbility channel)) return 0f;
            var data = unit.Abilities.GetFact(channel)?.Data;
            int dice = (int)api.Dice.Invoke(null, new object[] { unit, channel });
            if (data == null || dice <= 0) return 0f;
            // A charge of either kind is still waiting for its hit.
            if (unit.Buffs.Enumerable.Any(b => b.Blueprint == profile.SmiteBuff)) { why = "already charged"; return 0f; }
            why = "no melee attack it adds to";
            var offence = OffenceOf(ctx, unit);
            var target = offence?.WeaponTarget;
            var est = offence?.WeaponQuote;
            if (target == null || est == null || est.IsRanged || ctx.TurnedAllies.Contains(target)) return 0f;
            if (!(api.Harms.Invoke(null, new object[] { source, target }) is bool harms && harms)) { why = $"{target.CharacterName} is not harmed by it"; return 0f; }
            bool positive = AbilityProfile.ModField(source, "Positive") is bool p && p;
            float damage = CombatMath.EnergyDiceDamage(unit, target, positive ? DamageEnergyType.PositiveEnergy : DamageEnergyType.NegativeEnergy, new DiceFormula(dice, DiceType.D6));
            float fail = ValueModel.SpellSaveFailChance(CombatMath.ParamsOf(data)?.DC ?? 10, target.Stats.SaveWill.ModifiedValue, false);
            // The charge is spent by the very next melee attack, hit or miss; the pool is shared out over the hits of this round.
            float share = est.FirstHitChance;
            if (profile.ModUse == ModUse.ChannelSmitePool)
            {
                object pool = profile.SmiteBuff.ComponentsArray.FirstOrDefault(c => c?.GetType().FullName == "KitchenSink.GreaterChannelSmitePool");
                bool focus = (AbilityProfile.ModField(pool, "m_Focus") as BlueprintBuffReference)?.Get() is BlueprintBuff all && unit.Buffs.HasFact(all);
                share = ChannelSmiteRules.PoolShare(est.LineHits, focus);
            }
            float expected = share * damage * (1f + fail) / 2f;
            float value = DamageValue(target, expected, share) * AttackWeight(ctx, target, false);
            if (value <= 0f) return 0f;
            why = $"dmg:smite {target.CharacterName}";
            return ResourcesEndWithUnit(unit) ? value : value * (1f - RestDiscount(ctx, ability));
        }

        #endregion
    }
}
