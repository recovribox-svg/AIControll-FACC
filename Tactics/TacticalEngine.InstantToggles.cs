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
    //   - special arrows (group MagicArrows, charges that come back on rest): the same, one quiver at a time;
    //   - a free automatic metamagic (Isekai's Overpowered Abilities, Metakinesis without its burn);
    //   - Metakinesis with a burn cost: compared with the blast it changes, as a substance infusion is;
    //   - a rogue's debilitating injury: the one that is worth most against the enemy it attacks.
    // Choices that only matter when another ability is used (Divine Weapon Bond, Arcane Pool properties, animal focus) stay
    // the player's.
    public static partial class TacticalEngine
    {
        internal enum InstantKind { None, Effect, Arrows, Metamagic, Metakinesis, Injury }

        private static readonly HashSet<Type> QuietAuraParts = new HashSet<Type>
        {
            typeof(AddAreaEffect), typeof(SpellDescriptorComponent), typeof(ContextRankConfig), typeof(ContextCalculateSharedValue),
            typeof(ContextSetAbilityParams), typeof(ContextCalculateAbilityParams), typeof(CombatStateTrigger)
        };

        /// <summary>What an instant toggle is to the AI, or None with the reason it is left to the player.</summary>
        private static InstantKind InstantKindOf(BlueprintActivatableAbility bp, out string excluded)
        {
            excluded = null;
            if (!bp.ActivateImmediately) { excluded = "started by an attack, not by a command"; return InstantKind.None; }
            var buff = bp.Buff;
            if (buff == null) { excluded = "no buff"; return InstantKind.None; }
            if (bp.IsTargeted) { excluded = "needs a target"; return InstantKind.None; }
            if (bp.Group == ActivatableAbilityGroup.MagicArrows) return InstantKind.Arrows;
            if (bp.Group == ActivatableAbilityGroup.DebilitatingStrike)
            {
                if (InjuryOf(buff) != null) return InstantKind.Injury;
                excluded = "its injury was not read";
                return InstantKind.None;
            }
            if (ModifierGroups.Contains(bp.Group)) { excluded = "a modifier of another action (AA-4)"; return InstantKind.None; }
            if (ModeOf(bp).Excluded == null) { excluded = "a combat mode, switched with the attack"; return InstantKind.None; }
            if (MagusMechanics.Kind(bp) != MagusMechanics.Mode.None) { excluded = "a Magus mode"; return InstantKind.None; }
            var spends = bp.ComponentsArray.OfType<IActivatableAbilitySpendResourceLogic>().ToArray();
            if (IsMetakinesis(bp, out int burn)) return burn > 0 ? InstantKind.Metakinesis : InstantKind.Metamagic;
            if (bp.Group == ActivatableAbilityGroup.None && spends.Length == 0 && IsFreeMetamagic(buff)) return InstantKind.Metamagic;
            if (bp.Group != ActivatableAbilityGroup.None && bp.Group != ActivatableAbilityGroup.Rage)
            { excluded = "a choice of its group, left to the player"; return InstantKind.None; }
            foreach (var c in buff.ComponentsArray)
                switch (Analysis.StockComponents.Of(c))
                {
                    case AddCondition held when held.Condition == UnitCondition.MovementBan || held.Condition == UnitCondition.CantMove:
                        excluded = "it holds the unit in place"; return InstantKind.None;
                    case AddFamiliar _: excluded = "a familiar"; return InstantKind.None;
                    case SuppressBuffs _: excluded = "it suppresses other buffs"; return InstantKind.None;
                    case Kingmaker.UnitLogic.Buffs.Polymorph _: excluded = "a change of shape"; return InstantKind.None;
                    case ShareFeaturesWithPet _: excluded = "mounting"; return InstantKind.None;
                }
            if (spends.Length == 0)
            {
                // It costs nothing, so the player may have left it off for a reason: only when nothing about it is unknown.
                var read = BuffPartsReader.Read(buff);
                bool aura = buff.GetComponent<AddAreaEffect>() != null;
                bool known = aura
                    ? buff.ComponentsArray.All(c => c == null || QuietAuraParts.Contains(c.GetType()))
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
                                          List<ActivatableAbility> toggles, out string note)
        {
            note = "";
            if (p.Instant == InstantKind.Metamagic) return AutoMetamagicValue(p.SelfBuff, others, out note);
            if (p.Instant != InstantKind.Injury) return 0f;
            float value = InjuryValue(ctx, p.SelfBuff, out note);
            if (!(value > 0f)) return 0f;
            // One at a time (two with Double Debilitation): the least useful one that is on is replaced for a clear gain.
            float worst = float.MaxValue;
            long weight = 0L;
            foreach (var t in toggles)
            {
                if (t == toggle || t.Blueprint.Group != toggle.Blueprint.Group || !(t.IsOn || t.IsStarted)) continue;
                if (CombatMemory.PlayerOwnsToggle(ctx.Unit, t) || CombatMemory.ToggleSwitchedThisRound(ctx.Unit, t)) return 0f;
                weight += t.Blueprint.WeightInGroup;
                worst = Math.Min(worst, InjuryValue(ctx, t.Blueprint.Buff, out _));
            }
            int size = ctx.Unit.Descriptor.Get<Kingmaker.UnitLogic.Parts.UnitPartActivatableAbility>()?.GetGroupSize(toggle.Blueprint.Group) ?? 1;
            if (ToggleLockRules.FitsGroupWeight(weight, toggle.Blueprint.WeightInGroup, size)) return value;
            // The game drops the one switched on first; with two on that need not be the worst, so only a single choice moves.
            return size == 1 && InstantToggleRules.WorthSwitching(value, worst) ? value - worst : 0f;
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
                }
            value *= off.HitChance * RoleWeight(ctx, RoleCategory.Control);
            note = $"{injury.Name} on {enemy.CharacterName}";
            return value;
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
