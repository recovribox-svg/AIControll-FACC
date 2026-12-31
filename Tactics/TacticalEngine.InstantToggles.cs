using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Settings;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.Class.Kineticist;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.3 (user reports 5 and 6): toggles the game starts at once (ActivationType Immediately, no command). Every one of
    // them was "not activated by a command" and left alone, so a Bloodrager never raged: the game starts Bloodrage by itself
    // only while its toggle is on, and "Inspire Rage - Accept Effect" is on by default in the same group of one (Rage), which
    // switches it off as the character gets both (ActivatableAbility.OnDidTurnOn). Read here:
    //   - a self buff or aura that costs rounds or uses (Bloodrage, Rage, Demon Rage, Spirit of the Warrior), or nothing and
    //     is understood completely: valued by ToggleValue like any other toggle;
    //   - ★ v1.0.4: a choice of how a weapon attack is made (special arrows, critical feats, style strikes): chosen with each
    //     attack against its target (TacticalEngine.WeaponToggles.cs);
    //   - ★ v1.0.4: any other choice of a group whose effect is read (a wizard's physical enhancement, a hunter's animal focus):
    //     the best one, the one that is on priced as if it were not there;
    //   - ★ v1.0.4: the properties of a bonded weapon or armour, switched just before the ability that puts them on
    //     (TacticalEngine.WeaponBond.cs);
    //   - a free automatic metamagic (Isekai's Overpowered Abilities, Metakinesis without its burn);
    //   - Metakinesis with a burn cost: compared with the blast it changes, as a substance infusion is;
    //   - a rogue's debilitating injury: the one that is worth most against the enemy it attacks.
    // What stays the player's, and why: tools/ProfileAudit/UnreadReasons.cs.
    public static partial class TacticalEngine
    {
        internal enum InstantKind { None, Effect, Weapon, Choice, Standing, Property, Metamagic, Metakinesis, Injury, Element, Bombs, ShieldBash }

        /// <summary>Kinds of which a group holds one: the best is chosen, the one that is on weighed against it.</summary>
        private static bool WeighsSiblings(InstantKind kind) =>
            kind == InstantKind.Injury || kind == InstantKind.Choice || kind == InstantKind.Standing;

        private static readonly HashSet<Type> QuietAuraParts = new HashSet<Type>
        {
            typeof(AddAreaEffect), typeof(SpellDescriptorComponent), typeof(ContextRankConfig), typeof(ContextCalculateSharedValue),
            typeof(ContextSetAbilityParams), typeof(ContextCalculateAbilityParams), typeof(CombatStateTrigger)
        };

        /// <summary>What an instant toggle is to the AI, or None with the reason it is left to the player.</summary>
        private static InstantKind InstantKindOf(BlueprintActivatableAbility bp, out string excluded)
        {
            var kind = InstantCoreKindOf(bp, out excluded);
            if (kind != InstantKind.None) return kind;
            if (IsWeaponToggle(bp)) kind = InstantKind.Weapon;
            else if (bp.Buff?.GetComponent<AddBondProperty>() != null) kind = InstantKind.Property;
            else if (IsElementChange(bp.Buff)) kind = InstantKind.Element;
            else if (bp.Buff?.GetComponent<FastBombs>() != null) kind = InstantKind.Bombs;
            else if (IsShieldBash(bp.Buff)) kind = InstantKind.ShieldBash;
            else if (IsStanding(bp)) kind = InstantKind.Standing;
            else if (IsReadChoice(bp)) kind = InstantKind.Choice;
            if (kind != InstantKind.None) excluded = null;
            return kind;
        }

        private static InstantKind InstantCoreKindOf(BlueprintActivatableAbility bp, out string excluded)
        {
            excluded = null;
            if (!bp.ActivateImmediately) { excluded = "started by an attack, not by a command"; return InstantKind.None; }
            var buff = bp.Buff;
            if (buff == null) { excluded = "no buff"; return InstantKind.None; }
            if (bp.IsTargeted) { excluded = "needs a target"; return InstantKind.None; }
            if (bp.Group == ActivatableAbilityGroup.MagicArrows) { excluded = "its arrows were not read completely"; return InstantKind.None; }
            if (bp.Group == ActivatableAbilityGroup.DebilitatingStrike)
            {
                if (InjuryOf(buff) != null) return InstantKind.Injury;
                excluded = "its injury was not read";
                return InstantKind.None;
            }
            if (ModifierGroups.Contains(bp.Group)) { excluded = "a modifier of another action (AA-4)"; return InstantKind.None; }
            if (ModeOf(bp).Excluded == null) { excluded = "a combat mode, switched with the attack"; return InstantKind.None; }
            if (MagusMechanics.Kind(bp) != MagusMechanics.Mode.None) { excluded = "a Magus mode"; return InstantKind.None; }
            var spends = SpendsOf(bp);
            if (IsMetakinesis(bp, out int burn)) return burn > 0 ? InstantKind.Metakinesis : InstantKind.Metamagic;
            if (bp.Group == ActivatableAbilityGroup.None && spends.Length == 0 && IsFreeMetamagic(buff)) return InstantKind.Metamagic;
            if (bp.Group != ActivatableAbilityGroup.None && bp.Group != ActivatableAbilityGroup.Rage)
            { excluded = "a choice of its group, left to the player"; return InstantKind.None; }
            if (NotAChoice(buff, out excluded)) return InstantKind.None;
            if (spends.Length == 0)
            {
                // It costs nothing, so the player may have left it off for a reason: only when nothing about it is unknown.
                var read = BuffPartsReader.Read(buff);
                bool aura = buff.GetComponent<AddAreaEffect>() != null;
                bool known = aura
                    ? buff.ComponentsArray.All(c => c == null || QuietAuraParts.Contains(c.GetType()) || c is AddFactContextActions) &&
                      !AbilityProfile.HasHarmfulFactActions(buff)
                    : read.Parts.Count > 0 && !read.UnreadFor(null).Any() && !AbilityProfile.HasHarmfulFactActions(buff);
                if (!known) { excluded = "started without a command and not read completely"; return InstantKind.None; }
                return InstantKind.Effect;
            }
            if (spends.Length != 1 || !(spends[0] is ActivatableAbilityResourceLogic logic))
            { excluded = "its cost was not read"; return InstantKind.None; }
            switch (logic.SpendType)
            {
                case ActivatableAbilityResourceLogic.ResourceSpendType.NewRound:
                case ActivatableAbilityResourceLogic.ResourceSpendType.Start:
                case ActivatableAbilityResourceLogic.ResourceSpendType.TurnOn:
                case ActivatableAbilityResourceLogic.ResourceSpendType.OncePerMinute:
                    return InstantKind.Effect;
                default:
                    excluded = $"paid by {logic.SpendType}, left to the player";
                    return InstantKind.None;
            }
        }

        /// <summary>A buff whose worth is not in its numbers: it holds the unit, brings a familiar, changes its shape.</summary>
        private static bool NotAChoice(BlueprintBuff buff, out string why)
        {
            why = null;
            foreach (var c in buff.ComponentsArray)
                switch (Analysis.StockComponents.Of(c))
                {
                    case AddCondition held when held.Condition == UnitCondition.MovementBan || held.Condition == UnitCondition.CantMove:
                        why = "it holds the unit in place"; return true;
                    case AddFamiliar _: why = "a familiar"; return true;
                    case SuppressBuffs own when BuffPartsReader.SuppressesOnlyItsOwn(buff, own): break;
                    case SuppressBuffs _: why = "it suppresses other buffs"; return true;
                    case Kingmaker.UnitLogic.Buffs.Polymorph _: why = "a change of shape"; return true;
                    case ShareFeaturesWithPet _: why = "mounting"; return true;
                }
            return false;
        }

        /// <summary>
        /// ★ v1.0.4: one of a group of free choices whose whole effect is read: its own buff's numbers, or those it hands to its
        /// bearer or animal companion.
        /// </summary>
        internal static bool IsReadChoice(BlueprintActivatableAbility bp)
        {
            var buff = bp?.Buff;
            if (buff == null || !bp.ActivateImmediately || bp.IsTargeted || bp.Group == ActivatableAbilityGroup.None ||
                bp.Group == ActivatableAbilityGroup.MagicArrows || bp.Group == ActivatableAbilityGroup.DebilitatingStrike ||
                bp.Group == ActivatableAbilityGroup.MetamagicRod || ModifierGroups.Contains(bp.Group) || ModeOf(bp).Excluded == null ||
                MagusMechanics.Kind(bp) != MagusMechanics.Mode.None || NotAChoice(buff, out _) || AbilityProfile.HasHarmfulFactActions(buff) ||
                SpendsOf(bp).Any(s => !PaidByTime(s))) return false;
            var read = BuffPartsReader.Read(buff);
            if (read.UnreadFor(null).Any()) return false;
            if (read.Parts.Count > 0) return true;
            var given = new List<AreaGrant>();
            ReadHandedOn(buff, given);
            return given.Count > 0 && given.All(g =>
            {
                var parts = BuffPartsReader.Read(g.Buff);
                return parts.Parts.Count > 0 && !parts.UnreadFor(null).Any() && !AbilityProfile.IsHarmfulBuff(g.Buff);
            });
        }

        /// <summary>What a toggle really costs: a resource logic that never spends only shows a counter.</summary>
        private static IActivatableAbilitySpendResourceLogic[] SpendsOf(BlueprintActivatableAbility bp) =>
            bp.ComponentsArray.OfType<IActivatableAbilitySpendResourceLogic>()
              .Where(s => !(s is ActivatableAbilityResourceLogic r) || r.SpendType != ActivatableAbilityResourceLogic.ResourceSpendType.Never).ToArray();

        /// <summary>Paid by the round or as it starts: ToggleValue counts how long that lasts.</summary>
        private static bool PaidByTime(IActivatableAbilitySpendResourceLogic spend) =>
            spend is ActivatableAbilityResourceLogic logic &&
            (logic.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.NewRound ||
             logic.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.Start ||
             logic.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.TurnOn ||
             logic.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.OncePerMinute);

        /// <summary>Its buff gives only metamagic the AI values, to every suitable spell (no school, descriptor or book limit,
        /// not once).</summary>
        private static bool IsFreeMetamagic(BlueprintBuff buff)
        {
            var parts = buff.ComponentsArray;
            if (parts == null || parts.Length == 0) return false;
            foreach (var c in parts)
                if (!(c is AutoMetamagic auto) || auto.Once || InstantToggleRules.MetamagicGain((int)auto.Metamagic) <= 0f) return false;
            return true;
        }

        /// <summary>Metakinesis: automatic metamagic on kinetic blasts with its burn (0 once the kineticist's level makes it free).</summary>
        internal static bool IsMetakinesis(BlueprintActivatableAbility bp, out int burn)
        {
            burn = 0;
            var parts = bp?.Buff?.ComponentsArray;
            if (parts == null) return false;
            bool metamagic = false, cost = false;
            foreach (var c in parts)
                switch (c)
                {
                    case AutoMetamagic auto when InstantToggleRules.MetamagicGain((int)auto.Metamagic) > 0f: metamagic = true; break;
                    case AddKineticistBurnModifier m when m.BurnType == KineticistBurnType.Metakinesis && !m.UseContextValue && m.Value >= 0:
                        cost = true;
                        burn += m.Value;
                        break;
                    default: return false;
                }
            return metamagic && cost;
        }

        /// <summary>
        /// The group's other toggles that are on and give way without a loss: an acceptance switch (its buff only removes the
        /// accepted effect when it ends) while the unit has no such effect. The game switches the oldest one off by itself.
        /// </summary>
        private static bool GivesWay(UnitEntityData unit, ActivatableAbility other)
        {
            var parts = other?.Blueprint?.Buff?.ComponentsArray;
            if (parts == null || parts.Length == 0 || CombatMemory.PlayerOwnsToggle(unit, other)) return false;
            foreach (var c in parts)
            {
                if (!(c is AddFactContextActions actions) || (actions.Activated?.Actions?.Length ?? 0) > 0 ||
                    (actions.NewRound?.Actions?.Length ?? 0) > 0) return false;
                foreach (var action in actions.Deactivated?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>())
                {
                    if (!(action is ContextActionRemoveBuff remove)) return false;
                    if (remove.Buff != null && unit.Buffs.HasFact(remove.Buff)) return false;
                }
            }
            return true;
        }

        /// <summary>Automatic metamagic and injuries: valued here, not by the buff appraisal.</summary>
        private static float InstantValue(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, List<Candidate> others,
                                          List<ActivatableAbility> toggles, out string note, out ActivatableAbility replaces)
        {
            note = "";
            replaces = null;
            if (p.Instant == InstantKind.Metamagic) return AutoMetamagicValue(p.SelfBuff, others, out note);
            if (p.Instant == InstantKind.Element) return ElementValue(ctx, toggle, p.SelfBuff, others, true, out note, out replaces);
            if (!WeighsSiblings(p.Instant)) return 0f;
            float Worth(ActivatableAbility t, ToggleProfile of, bool on, out string what)
            {
                if (p.Instant == InstantKind.Injury) return InjuryValue(ctx, of.SelfBuff, out what);
                float read = on ? HeldToggleValue(ctx, t, of, out what) : ToggleValue(ctx, t, of, others, out what, out _);
                return of.Instant == InstantKind.Standing ? StandingValue(ctx, t, of, read, toggles, ref what) : read;
            }
            float value = Worth(toggle, p, false, out note);
            if (!(value > 0f)) return 0f;
            if (toggle.Blueprint.Group == ActivatableAbilityGroup.None) return value;
            // One at a time (two with Double Debilitation): the least useful one that is on is replaced for a clear gain.
            float worst = float.MaxValue;
            long weight = 0L;
            foreach (var t in toggles)
            {
                if (t == toggle || t.Blueprint.Group != toggle.Blueprint.Group || !(t.IsOn || t.IsStarted)) continue;
                if (CombatMemory.PlayerOwnsToggle(ctx.Unit, t) || CombatMemory.ToggleSwitchedThisRound(ctx.Unit, t)) return 0f;
                weight += t.Blueprint.WeightInGroup;
                var held = ProfileOf(t.Blueprint);
                // A choice that was not read stays: nobody knows what it would cost to lose it.
                float now = held.Instant != p.Instant ? float.MaxValue : Worth(t, held, true, out _);
                if (!(now < worst)) continue;
                worst = now;
                replaces = t;
            }
            int size = ctx.Unit.Descriptor.Get<Kingmaker.UnitLogic.Parts.UnitPartActivatableAbility>()?.GetGroupSize(toggle.Blueprint.Group) ?? 1;
            if (ToggleLockRules.FitsGroupWeight(weight, toggle.Blueprint.WeightInGroup, size)) { replaces = null; return value; }
            // The game drops the one switched on first, which need not be the worst: that one goes off by name.
            if (replaces == null || !ToggleLockRules.CanSwitchOff(replaces.Blueprint.WeightInGroup) ||
                !ToggleLockRules.FitsGroupWeight(weight - replaces.Blueprint.WeightInGroup, toggle.Blueprint.WeightInGroup, size)) return 0f;
            // ★ v1.0.6 (audit 9): a style that struck this round lasts until the next one, and the new one starts after it.
            return InstantToggleRules.WorthSwitching(value, worst)
                ? (value - worst) * StandingToggleRules.LateShare(StopsNow(ctx.Unit, replaces), ctx.ExpectedRounds) : 0f;
        }

        /// <summary>The game ends the toggle as it is switched off (ActivatableAbility.OnDidTurnOff); else its buff stays until its next round.</summary>
        internal static bool StopsNow(UnitEntityData unit, ActivatableAbility toggle)
        {
            if (toggle?.Blueprint == null || !toggle.IsStarted || toggle.Blueprint.DeactivateImmediately) return true;
            return TurnBased.Controllers.CombatController.IsInTurnBasedCombat() &&
                   (toggle.Blueprint.GetComponent<DeactivateImmediatelyIfNoAttacksThisRound>()?.WillDeactivate(unit) ?? false);
        }

        /// <summary>The toggle whose own effect the appraisal leaves out (<see cref="HeldToggleValue"/>).</summary>
        private static ActivatableAbility s_ToggleAsAbsent;

        /// <summary>What a choice that is on gives, priced as if it were not there.</summary>
        private static float HeldToggleValue(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, out string note)
        {
            s_ToggleAsAbsent = toggle;
            try { return ToggleValue(ctx, toggle, p, new List<Candidate>(), out note, out _); }
            finally { s_ToggleAsAbsent = null; }
        }

        private static float AutoMetamagicValue(BlueprintBuff buff, List<Candidate> others, out string note)
        {
            note = "";
            float best = 0f;
            string what = null;
            foreach (var auto in buff.ComponentsArray.OfType<AutoMetamagic>())
            {
                float share = InstantToggleRules.MetamagicGain((int)auto.Metamagic);
                foreach (var c in others)
                {
                    if (c.Kind != CandidateKind.Ability || c.Ability == null || !(c.Value > 0f)) continue;
                    if (auto.MaxSpellLevel > 0 && c.Ability.SpellLevel > auto.MaxSpellLevel) continue;
                    if ((c.Ability.Blueprint.AvailableMetamagic & auto.Metamagic) != auto.Metamagic || c.Ability.HasMetamagic(auto.Metamagic)) continue;
                    if (c.Value * share <= best || !AutoMetamagic.ShouldApplyTo(auto, c.Ability.Blueprint, c.Ability)) continue;
                    best = c.Value * share;
                    what = $"{auto.Metamagic} on {c.Ability.Name}";
                }
            }
            if (what == null) return 0f;
            note = what + ", costs nothing";
            return Math.Max(MinQuickValue + 0.5f, best);
        }

        /// <summary>The debuff a debilitating injury puts on an enemy a sneak attack hits.</summary>
        private static BlueprintBuff InjuryOf(BlueprintBuff active)
        {
            foreach (var trigger in active.ComponentsArray.OfType<AddInitiatorAttackRollTrigger>())
            {
                if (!trigger.OnlyHit || !trigger.SneakAttack) continue;
                foreach (var action in trigger.Action?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>())
                    if (action is ContextActionApplyBuff apply && apply.Buff != null) return apply.Buff;
            }
            return null;
        }

        /// <summary>
        /// An injury's worth a round against the enemy this unit attacks: its penalties for everybody as any debuff, and the
        /// extra ones against the rogue alone - armour (ACBonusAgainstCaster) as its own damage, attack rolls
        /// (AttackBonusAgainstCaster) while that enemy fights it.
        /// </summary>
        private static float InjuryValue(TacticalContext ctx, BlueprintBuff active, out string note)
        {
            note = "";
            var injury = active == null ? null : InjuryOf(active);
            var off = OffenceOf(ctx, ctx.Unit);
            var enemy = off.Enemy;
            if (injury == null || enemy == null || off.SneakDice <= 0 || CombatMath.ImmuneToPrecision(enemy)) return 0f;
            MechanicsContext source = null;
            try
            {
                source = new MechanicsContext(ctx.Unit, enemy.Descriptor, injury);
                source.Recalculate();
            }
            catch { return 0f; }
            float share = DebuffShareIn(ctx, source, enemy, new List<BlueprintBuff> { injury }, out _);
            float value = Math.Max(0f, share) * CombatMath.ControlWorth(enemy);
            foreach (var c in injury.ComponentsArray)
                switch (c)
                {
                    case ACBonusAgainstCaster armor:
                        value += InstantToggleRules.ArmorDropGain(-(armor.Value?.Calculate(source) ?? 0), off.DamagePerRound, off.HitChance);
                        break;
                    case AttackBonusAgainstCaster attack when enemy.CombatState != null && ctx.Unit.CombatState != null &&
                                                             ctx.Unit.CombatState.EngagedBy.Contains(enemy):
                        value += Math.Max(0, -(attack.Value?.Calculate(source) ?? 0)) * 0.05f * CombatMath.ControlWorth(enemy) *
                                 EnemyThreat.AttackThreatShare(enemy);
                        break;
                    // ★ v1.0.4 (author request): Hampered, by what the halved speed keeps this enemy from.
                    case AddCondition slowed when slowed.Condition == UnitCondition.Slowed:
                        value += SlowShare(ctx, enemy) * CombatMath.ControlWorth(enemy);
                        break;
                }
            value *= off.HitChance * RoleWeight(ctx, RoleCategory.Control);
            note = $"{injury.Name} on {enemy.CharacterName}";
            return value;
        }

        /// <summary>
        /// ★ v1.0.4 (author request): the share of <paramref name="enemy"/>'s next turn it loses at half speed
        /// (UnitCondition.Slowed): most when it must cross ground to its next victim, little while it has one in reach.
        /// </summary>
        internal static float SlowShare(TacticalContext ctx, UnitEntityData enemy)
        {
            var state = enemy?.Descriptor?.State;
            if (state == null || state.HasCondition(UnitCondition.Slowed) || state.HasConditionImmunity(UnitCondition.Slowed) ||
                state.HasCondition(UnitCondition.CantMove) || state.HasCondition(UnitCondition.MovementBan) || state.IsHelpless) return 0f;
            float speed = Math.Max(enemy.CurrentSpeedMps, enemy.CombatSpeedMps);
            var weapon = enemy.GetThreatHandMelee()?.MaybeWeapon;
            var hand = enemy.Body?.PrimaryHand?.MaybeWeapon;
            bool melee = weapon != null && !(hand?.Blueprint?.IsRanged ?? false) && EnemyThreat.AttackThreatShare(enemy) >= 0.5f;
            float reach = enemy.Corpulence + (weapon?.AttackRange.Meters ?? 1.8f), nearest = float.MaxValue, move = speed * 3f;
            bool softTarget = false;
            foreach (var ally in ctx.Allies)
            {
                if (ally?.Descriptor?.State == null || ally.Descriptor.State.IsDead || !ally.Descriptor.State.IsConscious) continue;
                float gap = HorizontalDistance(enemy.Position, ally.Position) - reach - ally.Corpulence;
                nearest = Math.Min(nearest, gap);
                // Somebody it could turn to at full speed but not at half: a caster, an archer, a badly hurt companion.
                if (gap > move * 0.5f && gap <= move &&
                    (CombatMath.HpPercent(ally) < 0.4f || (ally.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false) ||
                     (ally.Descriptor.Spellbooks?.Any(b => b.MaxSpellLevel >= 6) ?? false))) softTarget = true;
            }
            if (nearest == float.MaxValue) return 0f;
            return InstantToggleRules.SlowedTurnShare(melee, nearest <= 0f, nearest, move, softTarget, CombatMemory.IsRealTime);
        }

        /// <summary>
        /// Metakinesis with a burn cost, compared as a substance infusion is: the best blasts the unit can fire from here with
        /// the metamagic switched, against its best action now. On for one clearly better blast, off when the burn it adds is
        /// worth more than the damage. Quicken stays the player's: its worth is another action, not this blast.
        /// </summary>
        private static void AddMetakinesisChoice(TacticalContext ctx, List<Candidate> usable, bool preview)
        {
            if (preview || !(ctx.Global?.AiManagesToggles ?? true) || !ctx.Unit.IsInCombat || !ctx.HasStandard) return;
            var part = ctx.Unit.Get<UnitPartKineticist>();
            if (part == null || part.GatherPowerMode != KineticistGatherPowerMode.Off) return;
            var toggles = (ctx.Unit.ActivatableAbilities?.Enumerable ?? Enumerable.Empty<ActivatableAbility>())
                .Where(t => t?.Blueprint != null && !t.Blueprint.HiddenInUI && ProfileOf(t.Blueprint).Instant == InstantKind.Metakinesis &&
                            !CombatMemory.PlayerOwnsToggle(ctx.Unit, t) && !CombatMemory.ToggleSwitchedThisRound(ctx.Unit, t)).ToList();
            if (toggles.Count == 0) return;
            var aims = usable.Where(c => c.Kind == CandidateKind.Ability && c.Ability != null && c.InfusionAim?.Hits?.Count > 0 &&
                                         !c.NeedsMove && !c.MoveFirst && Affordable(ctx, c) && IsOwnBlast(part, c.Ability))
                             .GroupBy(c => c.Key).Select(g => g.First()).OrderByDescending(c => c.Value).Take(3).ToList();
            if (aims.Count == 0) return;
            float bestNow = Math.Max(0f, usable.FirstOrDefault(c => !QuickAction(c))?.Value ?? 0f);
            Candidate best = null;
            foreach (var aim in aims)
            {
                var native = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<AbilityKineticist>(aim.Ability.Blueprint);
                if (native == null || Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<AbilityAcceptBurnOnCast>(aim.Ability.Blueprint) != null) continue;
                var cost = native.CalculateBurnCost(aim.Ability);
                int quiver = KineticInfusionCost.QuiverAllowance(native, part);
                foreach (var toggle in toggles)
                {
                    var auto = toggle.Blueprint.Buff.ComponentsArray.OfType<AutoMetamagic>().FirstOrDefault();
                    if (auto == null || (auto.Metamagic & ~(Metamagic.Empower | Metamagic.Maximize)) != 0) continue;
                    bool switchOn = !toggle.IsOn && !toggle.IsStarted;
                    if (switchOn ? !toggle.IsAvailable || aim.Ability.HasMetamagic(auto.Metamagic) ||
                                   UserAbilityPolicy.SourceOf(ctx.Blocks, toggle) != BlockSource.None ||
                                   !AutoMetamagic.ShouldApplyTo(auto, aim.Ability.Blueprint, aim.Ability)
                                 : !toggle.Blueprint.DeactivateImmediately || !aim.Ability.HasMetamagic(auto.Metamagic)) continue;
                    int extra = toggle.Blueprint.Buff.ComponentsArray.OfType<AddKineticistBurnModifier>().Where(m => Applies(m, aim.Ability)).Sum(m => m.Value);
                    if (extra <= 0) continue;
                    int whole = KineticInfusionCost.WithMetakinesis(cost, switchOn ? extra : -extra, 0);
                    int burn = KineticInfusionCost.WithMetakinesis(cost, switchOn ? extra : -extra, quiver);
                    if (burn < 0 || whole < 0 || burn > part.LeftBurnThisRound) continue;
                    float factor = InstantToggleRules.MetakinesisFactor(switchOn), change = 0f;
                    var profile = AbilityProfile.Get(aim.Ability);
                    foreach (var hit in aim.InfusionAim.Hits)
                    {
                        if (hit.Target == null || !(hit.ImmediateDamage > 0f)) continue;
                        bool ends = CombatMath.AbilityEndsRegeneration(profile, hit.Target);
                        change += DamageValue(hit.Target, hit.ImmediateDamage * factor * hit.Chance, hit.Chance, ends) -
                                  DamageValue(hit.Target, hit.ImmediateDamage * hit.Chance, hit.Chance, ends);
                    }
                    change *= RoleWeight(ctx, RoleCategory.Damage);
                    int arrows = quiver > 0 ? Math.Max(0, Math.Min(quiver, whole - burn)) : 0;
                    float price = KineticPrice(ctx, ctx.KineticPrices, burn, arrows);
                    float gain = ValueModel.InfusionPlanGain(aim.Value, change, 0f, aim.InfusionAim.DeliveryFactor, aim.BurnPrice, price, bestNow);
                    if (!(gain > MinCostlessFreeValue) || best != null && gain <= best.Value) continue;
                    best = new Candidate
                    {
                        Kind = CandidateKind.Toggle, Slot = ActionSlot.Free, Toggle = toggle, ToggleOff = !switchOn, Value = gain,
                        Label = $"{(switchOn ? "Use" : "Stop")} {toggle.Name} ({aim.Ability.Name}: damage {change:+0.0;-0.0}, burn {burn} priced {price:F1} for {aim.BurnPrice:F1})",
                        Key = $"metakinesis:{toggle.Blueprint.AssetGuid}:{aim.Key}"
                    };
                }
            }
            if (best == null) return;
            usable.Add(best);
            usable.Sort((a, b) => b.Value.CompareTo(a.Value));
        }

        /// <summary>The settings let the AI use the item the toggle comes from (a quiver: "thrown items and others").</summary>
        private static bool ToggleItemAllowed(ActivatableAbility toggle) =>
            !(toggle.SourceItem is ItemEntityUsable item) || ConsumablePolicy.IsAllowed(item.Blueprint.Type);
    }
}
