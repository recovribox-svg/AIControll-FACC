using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums.Damage;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Components;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.4 (author request): switches that cost nothing and were left to the player, though leaving them alone only loses
    // something:
    //   - Standing: a demon's aspects, a fighting style, a skald's teamwork feat, a feral transformation, an angel's sword, a
    //     warpriest's sacred weapon. The part that can be read is priced; the rest counts just enough to fill an empty place.
    //   - Element: the one a caster gives all its spells, by what the enemies take of it.
    //   - Bombs: Fast Bombs, by how many bombs are left and how hard the fight is.
    //   - ShieldBash: the shield's extra attack against the two-weapon penalties, by the game's own attack routine.
    public static partial class TacticalEngine
    {
        /// <summary>What an effect the readers do not value is taken to be worth: enough to be switched on, never to replace a
        /// choice that was read.</summary>
        private const float StandingWorth = MinQuickValue + 0.5f;

        private static bool IsStanding(BlueprintActivatableAbility bp)
        {
            if (bp?.Buff == null || !bp.ActivateImmediately || bp.IsTargeted || SpendsOf(bp).Length > 0) return false;
            switch (bp.Group)
            {
                case ActivatableAbilityGroup.DemonMajorAspect:
                case ActivatableAbilityGroup.DemonMinorAspect:
                case ActivatableAbilityGroup.CombatStyle:
                case ActivatableAbilityGroup.RagingTactician:
                case ActivatableAbilityGroup.FeralTransformation:
                case ActivatableAbilityGroup.WitheringLife:
                    return true;
                case ActivatableAbilityGroup.None:
                    return bp.Buff.ComponentsArray.Any(c => c is AngelSwordAdditionalDamageAndHeal || c is AddSecondaryAttacks ||
                                                                c is SacredWeaponFavoriteDamageOverride);
                default:
                    return false;
            }
        }

        private static bool IsElementChange(BlueprintBuff buff) => CombatMath.ElementOf(buff).HasValue;

        private static bool IsShieldBash(BlueprintBuff buff) =>
            buff?.ComponentsArray != null && buff.ComponentsArray.Length == 1 &&
            buff.ComponentsArray[0] is AddMechanicsFeature f && f.Feature == AddMechanicsFeature.MechanicsFeatureType.ShieldBash;

        /// <summary>A standing choice: what was read of it (<paramref name="read"/>), at least <see cref="StandingWorth"/> where
        /// it can work at all.</summary>
        private static float StandingValue(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, float read,
                                           List<ActivatableAbility> toggles, ref string note)
        {
            var unit = ctx.Unit;
            // What it needs is not there yet (no rage so far): the part that was read counts half.
            if (p.While != null && !unit.Buffs.HasFact(p.While)) read *= 0.5f;
            float least = StandingWorth;
            var off = OffenceOf(ctx, unit);
            switch (toggle.Blueprint.Group)
            {
                case ActivatableAbilityGroup.CombatStyle:
                    // The game ends a style after a round without an attack; the styles are for unarmed fighters.
                    if (!(off.Weapon?.Blueprint.IsUnarmed ?? false) || !(unit.CombatState?.IsEngaged ?? false)) return 0f;
                    break;
                case ActivatableAbilityGroup.RagingTactician:
                    if (!ctx.Allies.Any(a => a != unit && a.Descriptor?.State != null && !a.Descriptor.State.IsDead &&
                                             HorizontalDistance(a.Position, unit.Position) <= Math.Max(9f, p.Radius))) return 0f;
                    break;
                case ActivatableAbilityGroup.FeralTransformation:
                    least += 0.01f * toggles.IndexOf(toggle);   // of a set gained one after the other, the latest is the strongest
                    break;
                case ActivatableAbilityGroup.None:
                    if (toggle.Blueprint.Buff.GetComponent<SacredWeaponFavoriteDamageOverride>() != null)
                    {
                        float gain = SacredWeaponGain(unit, toggle.Blueprint.Buff, off) * ValueModel.Horizon(ctx.ExpectedRounds, 3f);
                        note = "sacred weapon dice";
                        return gain > 0f ? Math.Max(StandingWorth, gain) : gain;
                    }
                    if (off.Ranged || !(off.HitChance > 0f)) return 0f;
                    break;
            }
            if (read > least) return read;
            if (string.IsNullOrEmpty(note)) note = "costs nothing";
            return least;
        }

        /// <summary>What a warpriest's sacred weapon dice add a round to the weapon in hand: less than nothing for a greatsword
        /// at low levels, since they replace its own.</summary>
        private static float SacredWeaponGain(UnitEntityData unit, BlueprintBuff buff, Offence off)
        {
            var weapon = off.Weapon?.Blueprint;
            if (weapon == null) return 0f;
            var rank = buff.GetComponent<ContextRankConfig>();
            var focus = SacredFocus(buff);
            bool favoured = buff.GetComponents<SacredWeaponFavoriteDamageOverride>().Any(f => f.DeaitySacredWeaponFeature != null &&
                f.Category == weapon.Category && unit.Descriptor.HasFact(f.DeaitySacredWeaponFeature));
            if (rank == null || !favoured && (focus == null || unit.Descriptor.GetFeature(focus, weapon.Category) == null)) return 0f;
            int level = 1;
            try { level = rank.GetValue(new Kingmaker.UnitLogic.Mechanics.MechanicsContext(unit, unit.Descriptor, buff)); }
            catch { return 0f; }
            var dice = weapon.BaseDamage;
            float own = dice.Rolls * (dice.Dice.Sides() + 1) / 2f;
            return CombatMath.PhysicalDamageGain(off.WeaponQuote, StandingToggleRules.SacredDice(level) - own, false);
        }

        private static Kingmaker.Blueprints.Classes.Selection.BlueprintParametrizedFeature SacredFocus(BlueprintBuff buff) =>
            buff.GetComponents<SacredWeaponFavoriteDamageOverride>().Select(f => f.Buff1d8?.GetComponent<SacredWeaponDamageOverride>()?.Feature)
                .FirstOrDefault(f => f != null);

        // ---- The element of a caster's spells -----------------------------------------------------------------------------

        /// <summary>
        /// The best a caster can do now with its spells turned to a toggle's element, against the best without it. Spells the
        /// enemies are immune to are no option now, so they are read again from the ones it knows.
        /// </summary>
        private static float ElementValue(TacticalContext ctx, ActivatableAbility toggle, BlueprintBuff buff, List<Candidate> others, bool switchOn,
                                          out string note)
        {
            note = "";
            var element = CombatMath.ElementOf(buff);
            if (!element.HasValue || !ctx.Unit.IsInCombat) return 0f;
            DamageEnergyType? now = CombatMath.SpellElementOf(ctx.Unit), then = switchOn ? element : null;
            if (now == then) return 0f;
            float before = 0f, after = 0f;
            string what = null;
            var read = new HashSet<AbilityData>();
            foreach (var c in others.Where(c => c.Kind == CandidateKind.Ability && c.Value > 0f).OrderByDescending(c => c.Value).Take(6))
            {
                before = Math.Max(before, c.Value);
                float value = c.Value;
                if (c.Target != null && TurnsWithElement(c.Ability))
                {
                    read.Add(c.Ability);
                    var profile = AbilityProfile.Get(c.Ability);
                    float dealt = CombatMath.EstimateAbilityDamage(c.Ability, profile, c.Target), changed;
                    using (CombatMath.AssumeSpellElement(ctx.Unit, then)) changed = CombatMath.EstimateAbilityDamage(c.Ability, profile, c.Target);
                    if (dealt > 0f) value *= Mathf.Clamp(changed / dealt, 0f, 4f);
                }
                if (value > after) { after = value; what = c.Ability?.Name; }
            }
            var enemy = OffenceOf(ctx, ctx.Unit).Enemy ?? ctx.Enemies.OrderBy(e => HorizontalDistance(e.Position, ctx.Unit.Position)).FirstOrDefault();
            if (enemy != null)
                foreach (var spell in (ctx.AllowedAbilities ?? new List<AbilityData>()).Where(a => !read.Contains(a) && TurnsWithElement(a) && a.IsAvailable)
                                          .OrderByDescending(a => a.SpellLevel).Take(4))
                {
                    var profile = AbilityProfile.Get(spell);
                    float dealt = CombatMath.EstimateAbilityDamage(spell, profile, enemy), changed;
                    using (CombatMath.AssumeSpellElement(ctx.Unit, then)) changed = CombatMath.EstimateAbilityDamage(spell, profile, enemy);
                    if (!(changed > dealt)) continue;
                    float chance = CombatMath.EffectChance(ctx.Unit, enemy, spell, profile, damage: true) * 0.5f + 0.5f;
                    float value = DamageValue(enemy, changed * chance, 0.8f, false) * RoleWeight(ctx, RoleCategory.Damage);
                    if (value > after) { after = value; what = spell.Name; }
                }
            if (what == null || !StandingToggleRules.WorthChanging(after, before)) return 0f;
            note = $"{what}: {(then.HasValue ? then.Value.ToString() : "its own element")} for {(now.HasValue ? now.Value.ToString() : "its own")}";
            return Math.Max(MinQuickValue + 0.5f, after - before);
        }

        private static bool TurnsWithElement(AbilityData ability)
        {
            if (ability?.Blueprint == null || !ability.Blueprint.IsSpell || ability.MagicHackData != null) return false;
            var damage = AbilityProfile.Get(ability)?.Damage;
            return damage != null && damage.OfType<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage>()
                .Any(d => d.DamageType?.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy);
        }

        /// <summary>The element toggle that is on, switched off when the spells do more with their own.</summary>
        private static void AddElementOff(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, List<Candidate> others, List<Candidate> list)
        {
            if (!toggle.IsOn || !toggle.Blueprint.DeactivateImmediately) return;
            float value = ElementValue(ctx, toggle, p.SelfBuff, others, false, out string note);
            if (value > 0f) list.Add(SwitchCandidate(toggle, false, value, note));
        }

        private static Candidate SwitchCandidate(ActivatableAbility toggle, bool on, float value, string note) => new Candidate
        {
            Kind = CandidateKind.Toggle, Slot = ActionSlot.Free, Toggle = toggle, ToggleOff = !on, Value = value,
            Label = $"{(on ? "Start" : "Stop")} {toggle.Name} ({note})", Key = $"tgl:{toggle.Blueprint.AssetGuid}"
        };

        // ---- Fast Bombs ----------------------------------------------------------------------------------------------------

        /// <summary>Each bomb thrown from here: with Fast Bombs on or off as the bombs left and the fight allow.</summary>
        private static void ChooseFastBombs(TacticalContext ctx, List<Candidate> candidates)
        {
            var toggle = OwnToggle(ctx, InstantKind.Bombs, out bool free);
            if (toggle == null) return;
            var fast = toggle.Blueprint.Buff.GetComponent<FastBombs>();
            bool on = toggle.IsOn || toggle.IsStarted;
            if (!on && (!free || !toggle.IsAvailable)) return;
            foreach (var c in candidates)
            {
                if (c.Kind != CandidateKind.Ability || c.Ability == null || c.Target == null || !(c.Value > 0f) ||
                    !(AbilityProfile.Get(c.Ability)?.ThrowsDailyBomb ?? false) || !fast.Abilities.Any(r => r?.Get() == c.Ability.Blueprint)) continue;
                int left = c.Ability.GetAvailableForCastCount();
                if (left < 0) continue;
                bool fits = ctx.CanFullAttack && !c.NeedsMove && !c.MoveFirst;
                int throws = fits ? StandingToggleRules.Throws(ctx.Unit.Stats.BaseAttackBonus.ModifiedValue,
                                                               CombatMath.HasteAttacks(ctx.Unit) > 0) : 1;
                int thrown = StandingToggleRules.BombsToThrow(throws, left, ctx.ExpectedRounds, ctx.Difficulty, BossFight(ctx));
                bool want = thrown > 1;
                if (want && (on || free)) c.Value += StandingToggleRules.FurtherThrows(c.Value, thrown);
                if (want == on || !free || !want && !fits) continue;
                var change = new KeyValuePair<ActivatableAbility, bool>(toggle, want);
                c.Modes = c.Modes == null ? new List<KeyValuePair<ActivatableAbility, bool>> { change } : c.Modes.Concat(new[] { change }).ToList();
                c.Label += want ? $" {{{toggle.Name} on: {thrown} bombs}}" : $" {{{toggle.Name} off: {left} bombs left}}";
            }
        }

        /// <summary>The unit's toggle of a kind, and whether the AI may switch it now.</summary>
        private static ActivatableAbility OwnToggle(TacticalContext ctx, InstantKind kind, out bool free)
        {
            free = false;
            if (!(ctx.Global?.AiManagesToggles ?? true) || ctx.Unit.ActivatableAbilities == null) return null;
            foreach (var t in ctx.Unit.ActivatableAbilities.Enumerable)
            {
                if (t?.Blueprint == null || t.Blueprint.HiddenInUI || ProfileOf(t.Blueprint).Instant != kind) continue;
                bool on = t.IsOn || t.IsStarted;
                free = !CombatMemory.PlayerOwnsToggle(ctx.Unit, t) && !CombatMemory.ToggleSwitchedThisRound(ctx.Unit, t) &&
                       (on ? t.Blueprint.DeactivateImmediately : UserAbilityPolicy.SourceOf(ctx.Blocks, t) == BlockSource.None);
                return t;
            }
            return null;
        }

        // ---- Shield bash -----------------------------------------------------------------------------------------------------

        /// <summary>The shield's attack in a full attack, read from the game's own routine with the feature on and off.</summary>
        private static void AddShieldBashChoice(TacticalContext ctx, List<Candidate> list)
        {
            if (!ctx.CanFullAttack) return;
            var toggle = OwnToggle(ctx, InstantKind.ShieldBash, out bool free);
            var feature = ctx.Unit.Descriptor.State?.Features?.ShieldBash;
            if (toggle == null || !free || feature == null || ctx.Unit.Body?.SecondaryHand?.MaybeShield?.WeaponComponent == null) return;
            var attack = list.Where(c => c.Kind == CandidateKind.WeaponAttack && c.FullAttack && c.Target != null).OrderByDescending(c => c.Value).FirstOrDefault();
            if (attack == null) return;
            bool on = toggle.IsOn || toggle.IsStarted;
            if (on != (bool)feature) return;   // something else gives or takes it
            float Read()
            {
                CombatMath.ClearAttackCache();
                var est = CombatMath.EstimateWeaponAttack(ctx.Unit, attack.Target, true, attack.ModeDelta);
                return est == null ? 0f : DamageValue(attack.Target, est);
            }
            float now = Read(), then = now;
            if (on) feature.Release(); else feature.Retain();
            try { if ((bool)feature != on) then = Read(); }
            finally
            {
                if (on) feature.Retain(); else feature.Release();
                CombatMath.ClearAttackCache();
            }
            if (!StandingToggleRules.WorthChanging(then, now)) return;
            list.Add(SwitchCandidate(toggle, !on, Math.Max(MinQuickValue + 0.5f, then - now), $"full attack on {attack.Target.CharacterName}: {then:0.#} for {now:0.#}"));
        }
    }
}
