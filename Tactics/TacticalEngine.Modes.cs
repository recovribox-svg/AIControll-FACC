// ★ v0.3.18 (docs/ACTIVE_ABILITY_PLAN.md AA-3, design E1 (b)/(c), E2, E3): attack modes decided with each attack, and
// Mobility decided with the move whose attacks of opportunity it changes. Setting: "AI may switch combat modes" (on).
//
//   Attack modes (Power Attack, Deadly Aim, Piranha Strike, Combat Expertise, Fighting Defensively): toggles whose buff
//   only changes attack, damage or AC, through the game's own components - WeaponParametersAttackBonus /
//   WeaponParametersDamageBonus (their weapon, two-handed, Greater / mythic Power Attack and base-attack scaling) and
//   stat bonuses to the attack bonus or AC (AddStatBonus, AddContextStatBonus, AddStatBonusAbilityValue). A stat
//   bonus's value comes from the game itself: a mechanics context for the unit and the buff works out its ranks
//   (ContextRankConfig, custom properties such as Fighting Defensively's +2/+3 AC and its attack penalty). A buff with
//   anything else, or a component setting the AI does not model, is "not modelled" and left as it is (coverage report).
//   Each weapon option is valued with every mode set (one mode per group, the game's group rule): the attack routine
//   with the modes' attack and damage changes, plus for AC the damage avoided until the unit's next turn (the
//   drop-chance model). The candidate keeps the best set when it beats the current one by 10 % of the option's value
//   (at least 0.5), and Execute switches the modes the way the action bar does just before the attack.
//
//   Mobility (Acrobatics): while on, an enemy's attack of opportunity on a unit leaving its reach is cancelled when the
//   unit passes a Mobility check against that enemy's CMD (UnitCombatState.AttackOfOpportunity), and speed is halved.
//   Moves are priced with that chance whenever the unit has it on (any source). The AI switches it on (a free action)
//   before a move that would provoke when the attacks avoided are worth more than the move it can no longer make at
//   half speed, and off again when no enemy threatens the unit.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Components;
using UnityEngine;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>★ G2: Grab - a Grabber toggle (CombatMath.IsGrabBuff), priced by the attack with the hold on and off.</summary>
        internal enum ModeKind { Attack, Mobility, Grab }

        private sealed class ModeProfile
        {
            public ModeKind Kind;
            public string Excluded;
            public readonly List<WeaponParametersAttackBonus> AttackParts = new List<WeaponParametersAttackBonus>();
            public readonly List<WeaponParametersDamageBonus> DamageParts = new List<WeaponParametersDamageBonus>();
            public readonly List<BlueprintComponent> StatParts = new List<BlueprintComponent>();
            /// <summary>★ v0.3.21: attack changes by weapon range type (Combat Expertise's melee penalty).</summary>
            public readonly List<AttackTypeAttackBonus> TypeParts = new List<AttackTypeAttackBonus>();
            /// <summary>★ v0.3.19: the buffs its buff removes when it ends (names, for the coverage report), or null.</summary>
            public string RemovesOnEnd;
            /// <summary>★ v0.3.21: its bonuses come from a buff applied just before each suitable attack (the game's own
            /// Power Attack, Deadly Aim, Piranha Strike: AddInitiatorAttackWithWeaponTrigger → ContextActionApplyBuff
            /// "...BuffEffect"), so they are never in the rules between attacks.</summary>
            public bool Triggered;
            /// <summary>★ v0.3.21: the trigger's weapon range condition (melee / ranged), or null for any weapon.</summary>
            public WeaponRangeType? Range;
            /// <summary>★ v0.3.21: the effect buff a triggered part comes from - its own ranks work its values out.</summary>
            public readonly Dictionary<BlueprintComponent, BlueprintBuff> PartOwner = new Dictionary<BlueprintComponent, BlueprintBuff>();
        }

        /// <summary>★ v0.3.19 (test2): action types, with the buffs they apply and those buffs' components (for the log).</summary>
        internal static string DescribeActions(Kingmaker.ElementsSystem.GameAction[] actions, int depth = 0)
        {
            if (actions == null || actions.Length == 0) return "nothing";
            if (depth > 2) return "...";
            var parts = new List<string>();
            foreach (var a in actions.Where(x => x != null))
            {
                string part = a.GetType().Name;
                try
                {
                    switch (a)
                    {
                        case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply when apply.Buff != null:
                            part += $" {apply.Buff.name} [{string.Join(",", apply.Buff.ComponentsArray?.Where(x => x != null).Select(x => x.GetType().Name) ?? Enumerable.Empty<string>())}]";
                            break;
                        case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff remove when remove.Buff != null:
                            part += $" {remove.Buff.name}";
                            break;
                        case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional:
                            part += $"(yes: {DescribeActions(conditional.IfTrue?.Actions, depth + 1)}; no: {DescribeActions(conditional.IfFalse?.Actions, depth + 1)})";
                            break;
                    }
                }
                catch { }
                parts.Add(part);
            }
            return string.Join(" + ", parts);
        }

        /// <summary>
        /// ★ v0.3.19: <paramref name="actions"/> runs nothing when the buff starts or each round, and only removes buffs when
        /// it ends (ContextActionRemoveBuff, with the names of those buffs).
        /// </summary>
        private static bool OnlyRemovesOnEnd(AddFactContextActions actions, out string removed)
        {
            removed = null;
            if (actions.Activated?.Actions?.Any(a => a != null) == true || actions.NewRound?.Actions?.Any(a => a != null) == true)
                return false;
            var ends = actions.Deactivated?.Actions?.Where(a => a != null).ToList();
            if (ends == null || ends.Count == 0 || !ends.All(a => a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff)) return false;
            removed = string.Join(", ", ends.Cast<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff>().Select(r =>
            {
                try { return r.Buff?.name ?? "?"; } catch { return "?"; }
            }));
            return true;
        }

        private static readonly Dictionary<BlueprintActivatableAbility, ModeProfile> ModeProfiles =
            new Dictionary<BlueprintActivatableAbility, ModeProfile>();

        private static readonly HashSet<Type> ModeHelperComponents = new HashSet<Type>
        {
            typeof(ContextRankConfig), typeof(RecalculateOnStatChange), typeof(RecalculateOnFactsChange)
        };

        private static bool PrivateFlag(object component, string field)
        {
            try { return HarmonyLib.Traverse.Create(component).Field(field).GetValue<bool>(); }
            catch { return true; }   // unreadable: treat as a setting the AI does not model
        }

        private static ModeProfile ModeOf(BlueprintActivatableAbility bp)
        {
            if (ModeProfiles.TryGetValue(bp, out var cached)) return cached;
            var p = new ModeProfile();
            try
            {
                var buff = bp.Buff;
                if (buff == null) p.Excluded = "no buff";
                // ★ G2: a Grabber (its buff only grabs): switched on and off at once for free (ActivationType Immediately,
                // DeactivateImmediately, no command or resource), so the chooser can switch it for each attack.
                else if (CombatMath.IsGrabBuff(buff))
                {
                    p.Kind = ModeKind.Grab;
                    if (!bp.ActivateImmediately || !bp.DeactivateImmediately) p.Excluded = "a grab that does not switch at once";
                    else if (bp.GetComponent<ActivatableAbilityUnitCommand>() != null) p.Excluded = "spends an action every round";
                    else if (bp.GetComponent<ActivatableAbilityResourceLogic>() != null) p.Excluded = "spends a resource";
                }
                else
                {
                    bool mobility = false;
                    foreach (var component in buff.ComponentsArray ?? new BlueprintComponent[0])
                    {
                        if (component == null || ModeHelperComponents.Contains(component.GetType())) continue;
                        var c = Analysis.StockComponents.Of(component);
                        switch (c)
                        {
                            case AcrobaticMovement _:
                                mobility = true;
                                break;
                            case WeaponParametersAttackBonus a:
                                if (a.SpecificWeaponBlueprint || a.MultiplierFact != null || PrivateFlag(a, "m_checkGripStyle"))
                                    p.Excluded = "an attack bonus the AI does not model";
                                p.AttackParts.Add(a);
                                break;
                            case WeaponParametersDamageBonus d:
                                if (d.OnlySpecificItemBlueprint || d.DualWielding || d.OnlyToOffHandBonus || PrivateFlag(d, "m_checkGripStyle"))
                                    p.Excluded = "a damage bonus the AI does not model";
                                p.DamageParts.Add(d);
                                break;
                            case AddStatBonus s when IsModeStat(s.Stat):
                            case AddContextStatBonus cs when IsModeStat(cs.Stat):
                            case AddStatBonusAbilityValue sv when IsModeStat(sv.Stat):
                            // ★ v1.0.3 review6: a bonus that asks for a fact (Tabletop Tweaks: Combat Expertise gives its dodge
                            // bonus unless Stalwart turns it into damage reduction).
                            case AddStatBonusIfHasFact sf when IsModeStat(sf.Stat) && sf.Value != null:
                                p.StatParts.Add(c);
                                break;
                            case AttackTypeAttackBonus tb:   // ★ v0.3.21
                                p.TypeParts.Add(tb);
                                break;
                            // ★ v0.3.18 (test10): name what such a component runs (Fighting Defensively has one): evidence for
                            // whether it can be modelled.
                            // ★ v0.3.19 (test1): one that only removes buffs when the mode ends changes nothing while it is on -
                            // what the mode is valued for. Fighting Defensively's buff has exactly that ("off
                            // ContextActionRemoveBuff" in every test10 coverage line) and was left alone for every companion.
                            // The buffs it removes are named in the coverage report.
                            case AddFactContextActions actions:
                                if (OnlyRemovesOnEnd(actions, out string removed))
                                {
                                    p.RemovesOnEnd = removed;
                                    break;
                                }
                                p.Excluded = p.Excluded ?? "its buff does more than the AI models (AddFactContextActions: " +
                                             string.Join(", ", new[] { ("on", actions.Activated), ("off", actions.Deactivated), ("round", actions.NewRound) }
                                                 .Where(l => l.Item2?.Actions?.Length > 0)
                                                 .Select(l => l.Item1 + " " + string.Join("+", l.Item2.Actions.Where(x => x != null).Select(x => x.GetType().Name)))) + ")";
                                break;
                            // ★ v0.3.19 (test2): what any other on-attack trigger runs (evidence for modelling it). Power Attack
                            // and Deadly Aim showed up here until 0.3.21: their trigger form is the base game's own, read above.
                            // ★ v0.3.21: the game's own Power Attack, Deadly Aim and Piranha Strike (PowerAttackBuffEffect,
                            // DeadlyAimBuffEffect, PiranhaStrikeBuffEffect are base-game blueprints, not another mod's): a
                            // before-attack trigger that applies the buff with the bonuses. Read through to that buff when the
                            // trigger asks nothing the AI does not model (at most melee / ranged) and only applies buffs.
                            case AddInitiatorAttackWithWeaponTrigger before when TriggeredParts(before, p, out string notRead):
                                if (notRead != null) p.Excluded = p.Excluded ?? notRead;
                                break;
                            case Kingmaker.UnitLogic.Mechanics.Components.AbstractWeaponTrigger trigger:
                                p.Excluded = p.Excluded ?? $"its buff does more than the AI models ({c.GetType().Name}: " +
                                             (trigger.TriggerBeforeAttack ? "before the attack" : "after the attack") +
                                             (trigger.OnlyHit ? ", on a hit" : "") + ", runs " + DescribeActions(trigger.Action?.Actions) + ")";
                                break;
                            default:
                                p.Excluded = p.Excluded ?? $"its buff does more than the AI models ({c.GetType().Name})";
                                break;
                        }
                    }
                    // ★ v0.3.18 (review): an action spent every round (ActivatableAbilityUnitCommand) or a resource per round is
                    // not part of the attack's value: such a mode is left as the player set it.
                    if (bp.GetComponent<ActivatableAbilityUnitCommand>() != null)
                        p.Excluded = p.Excluded ?? "spends an action every round";
                    else if (bp.GetComponent<ActivatableAbilityResourceLogic>() != null)
                        p.Excluded = p.Excluded ?? "spends a resource";
                    if (mobility)
                    {
                        p.Kind = ModeKind.Mobility;
                        if (!bp.ActivateWithUnitCommand) p.Excluded = p.Excluded ?? "not switched by a command";
                    }
                    else
                    {
                        p.Kind = ModeKind.Attack;
                        if (p.AttackParts.Count == 0 && p.DamageParts.Count == 0 && p.StatParts.Count == 0 && p.TypeParts.Count == 0)
                            p.Excluded = p.Excluded ?? "not an attack mode";
                        else if (bp.ActivateWithUnitCommand)
                            p.Excluded = p.Excluded ?? "switched by a command";
                    }
                }
            }
            catch (Exception ex)
            {
                p.Excluded = "unreadable: " + ex.Message;
            }
            ModeProfiles[bp] = p;
            return p;
        }

        private static bool IsModeStat(StatType stat) => stat == StatType.AC || stat == StatType.AdditionalAttackBonus;

        /// <summary>
        /// ★ v0.3.21: a before-attack trigger whose only condition is the weapon's range type and whose actions only apply
        /// buffs: true, with those buffs' attack, damage and stat parts added to <paramref name="p"/> (<paramref name="notRead"/>
        /// says why one of them is not modelled). False: not this kind of trigger, described as before.
        /// </summary>
        private static bool TriggeredParts(AddInitiatorAttackWithWeaponTrigger t, ModeProfile p, out string notRead)
        {
            notRead = null;
            if (!t.TriggerBeforeAttack || t.CheckWeaponBlueprint || t.WeaponType != null || t.CheckWeaponCategory || t.CheckWeaponGroup ||
                t.AllNaturalAndUnarmed || t.DuelistWeapon || t.OnlyOnFullAttack || t.OnlyOnFirstAttack || t.CheckDistance || t.OnCharge ||
                t.OnAttackOfOpportunity)
                return false;
            var actions = t.Action?.Actions;
            if (actions == null || actions.Length == 0) return false;
            var buffs = new List<BlueprintBuff>();
            foreach (var a in actions)
            {
                if (!(a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply) || apply.Buff == null) return false;
                buffs.Add(apply.Buff);
            }
            p.Triggered = true;
            if (t.CheckWeaponRangeType) p.Range = t.RangeType;
            foreach (var buff in buffs)
                foreach (var c in buff.ComponentsArray ?? new BlueprintComponent[0])
                {
                    if (c == null || ModeHelperComponents.Contains(c.GetType())) continue;
                    switch (c)
                    {
                        case WeaponParametersAttackBonus a:
                            if (a.SpecificWeaponBlueprint || a.MultiplierFact != null || PrivateFlag(a, "m_checkGripStyle"))
                                notRead = notRead ?? $"an attack bonus the AI does not model ({buff.name})";
                            p.AttackParts.Add(a);
                            p.PartOwner[a] = buff;
                            break;
                        case WeaponParametersDamageBonus d:
                            if (d.OnlySpecificItemBlueprint || d.DualWielding || d.OnlyToOffHandBonus || PrivateFlag(d, "m_checkGripStyle"))
                                notRead = notRead ?? $"a damage bonus the AI does not model ({buff.name})";
                            p.DamageParts.Add(d);
                            p.PartOwner[d] = buff;
                            break;
                        case AddStatBonus s when IsModeStat(s.Stat):
                        case AddContextStatBonus cs when IsModeStat(cs.Stat):
                        case AddStatBonusAbilityValue sv when IsModeStat(sv.Stat):
                            p.StatParts.Add(c);
                            p.PartOwner[c] = buff;
                            break;
                        case AttackTypeAttackBonus tb:
                            p.TypeParts.Add(tb);
                            p.PartOwner[tb] = buff;
                            break;
                        default:
                            notRead = notRead ?? $"its attack buff does more than the AI models ({buff.name}: {c.GetType().Name})";
                            break;
                    }
                }
            return true;
        }

        /// <summary>Why the AI does not switch this mode (null: it may). For the coverage report.</summary>
        internal static string ModeExclusion(ActivatableAbility toggle)
        {
            if (toggle?.Blueprint == null) return "no blueprint";
            if (!(ModSettings.Instance?.AiManagesToggles ?? true)) return "switched off in the settings";
            if (toggle.Blueprint.HiddenInUI) return "hidden";
            return ModeOf(toggle.Blueprint).Excluded;
        }

        /// <summary>
        /// ★ v0.3.19 (test2): for the coverage report (written every fight) - what an attack mode changes for this unit as
        /// the game computes it, e.g. "AC +2, attack -4"; null when it is not an attack mode the AI may switch. The
        /// once-per-session [Modes] line could fall outside a log that starts mid-session (0.3.19-test1 turn-based log).
        /// </summary>
        internal static string ModeValuesNote(UnitEntityData unit, ActivatableAbility toggle)
        {
            try
            {
                if (unit == null || toggle?.Blueprint == null || ModeExclusion(toggle) != null) return null;
                var p = ModeOf(toggle.Blueprint);
                if (p.Kind != ModeKind.Attack) return null;
                var mode = ReadMode(unit, toggle, p);
                return $"AC {mode.AC:+0;-0;0}, attack {mode.AttackStat:+0;-0;0}" +
                       (p.AttackParts.Count > 0 ? $", {p.AttackParts.Count} weapon attack part(s)" : "") +
                       (p.DamageParts.Count > 0 ? $", {p.DamageParts.Count} weapon damage part(s)" : "");
            }
            catch (Exception ex)
            {
                return "values unreadable: " + ex.Message;
            }
        }

        /// <summary>★ v0.3.19: for the coverage report - the buffs a mode's buff removes when it ends, or null.</summary>
        internal static string ModeRemovesOnEnd(ActivatableAbility toggle) =>
            toggle?.Blueprint == null ? null : ModeOf(toggle.Blueprint).RemovesOnEnd;

        /// <summary>A mode the unit has, with what switching it changes, read once per decision.</summary>
        internal sealed class UnitMode
        {
            public ActivatableAbility Toggle;
            /// <summary>Switched on (or its buff still running): what a switch changes.</summary>
            public bool On;
            /// <summary>★ v0.3.18 (review): its buff is in the game's rules now (started), so the attack routine read
            /// from the rules already has it. A Fighting Defensively that is on between attacks is not: it starts again
            /// on the next attack (ActivateOnUnitAction), its buff gone at the round's start.</summary>
            public bool Active;
            /// <summary>★ v0.3.21: its changes are in the game's rules between attacks (the attack estimate already has
            /// them): started and not a triggered mode, whose bonuses exist only during the attack.</summary>
            public bool InEstimate;
            /// <summary>★ v0.3.21: a triggered mode (ModeProfile.Triggered).</summary>
            public bool Triggered;
            /// <summary>★ v0.3.18 (review): it is started and the game keeps its buff until the round ends when it is
            /// switched off (TurnOffImmediatelyWithUnitCommand costs an action): an "off" would not change this attack.</summary>
            public bool StaysUntilRoundEnd;
            public int AC;
            public int AttackStat;
            /// <summary>Attack change the rules apply on any attack (the probe's routine has it once the buff runs).</summary>
            public Func<ItemEntityWeapon, bool, int> Attack;
            /// <summary>★ v0.3.18 (review): attack bonus only for a full attack (WeaponParametersAttackBonus
            /// OnlyForFullAttack): only a real full attack has it, never the probe's routine.</summary>
            public Func<ItemEntityWeapon, bool, int> FullAttackOnly;
            public Func<ItemEntityWeapon, float> Damage;
            /// <summary>★ v0.3.21: the range-typed attack part alone (in <see cref="Attack"/> too).</summary>
            public Func<ItemEntityWeapon, int> Typed;
            public string Name => Toggle.Name;
            public ActivatableAbilityGroup Group => Toggle.Blueprint.Group;
            /// <summary>★ user-ability-blacklist: on a list - the AI never switches it, its current state stays in the estimate.</summary>
            public bool Blocked;
            /// <summary>★ G2: a Grabber's grab (ModeKind.Grab): no attack, damage or AC part; each set is priced with this
            /// grab assumed on or off (CombatMath.AssumeGrab).</summary>
            public GrabTrigger Grab;
        }

        private static readonly Func<ItemEntityWeapon, bool, int> NoModeAttack = (weapon, full) => 0;
        private static readonly Func<ItemEntityWeapon, float> NoModeDamage = weapon => 0f;
        private static readonly Func<ItemEntityWeapon, int> NoModeTyped = weapon => 0;

        private static readonly List<UnitMode> NoModes = new List<UnitMode>();

        private static List<UnitMode> AttackModes(TacticalContext ctx)
        {
            if (ctx.AttackModes != null) return ctx.AttackModes;
            var modes = new List<UnitMode>();
            ctx.AttackModes = modes;
            if (!(ModSettings.Instance?.AiManagesToggles ?? true)) return modes;
            var unit = ctx.Unit;
            foreach (var toggle in unit.ActivatableAbilities?.Enumerable ?? Enumerable.Empty<ActivatableAbility>())
            {
                if (toggle?.Blueprint == null || ModeExclusion(toggle) != null) continue;
                // ★ v0.3.19: switched by the player during this fight - its state stays as part of the game's rules.
                if (CombatMemory.PlayerOwnsToggle(unit, toggle)) continue;
                var p = ModeOf(toggle.Blueprint);
                if (p.Kind != ModeKind.Attack && p.Kind != ModeKind.Grab) continue;
                if (!toggle.IsOn && !toggle.IsAvailable) continue;
                if (p.Kind == ModeKind.Grab)
                {
                    // ★ G2: what its buff would grab with now (its gate open): none, and switching changes nothing.
                    var grab = CombatMath.GrabOf(toggle.Blueprint.Buff, unit);
                    if (grab == null) continue;
                    modes.Add(new UnitMode
                    {
                        Toggle = toggle, On = toggle.IsOn || toggle.IsStarted, Active = toggle.IsStarted, InEstimate = toggle.IsStarted,
                        Attack = NoModeAttack, FullAttackOnly = NoModeAttack, Damage = NoModeDamage, Typed = NoModeTyped, Grab = grab,
                        Blocked = UserAbilityPolicy.SourceOf(ctx.Blocks, toggle) != BlockSource.None
                    });
                    ReportOnce($"modevalues|{unit.UniqueId}|{toggle.Blueprint.AssetGuid}", () =>
                               $"[Modes] {unit.CharacterName}: {toggle.Name} = a grapple on a suitable hit, switched for each attack by its " +
                               "hold (the routine it cuts short, the victim held and pinned, the holder's lost turns)");
                    continue;
                }
                try
                {
                    var mode = ReadMode(unit, toggle, p);
                    mode.Blocked = UserAbilityPolicy.SourceOf(ctx.Blocks, toggle) != BlockSource.None;
                    // ★ v0.3.19 (test1): what the game's own values came to, once per fight, and a sanity check. A mode
                    // that trades attack for AC (Fighting Defensively, Combat Expertise) whose attack part reads as no
                    // penalty would look like free AC and stay on all the time: such a reading is not trusted.
                    bool hasAttackStat = p.StatParts.Any(sp => (sp as AddStatBonus)?.Stat == StatType.AdditionalAttackBonus ||
                                                              (sp as AddContextStatBonus)?.Stat == StatType.AdditionalAttackBonus ||
                                                              (sp as AddStatBonusAbilityValue)?.Stat == StatType.AdditionalAttackBonus);
                    // ★ v0.3.21: a penalty by weapon range type (Combat Expertise) counts with the weapon in hand.
                    int typed = 0;
                    var inHand = unit.Body?.PrimaryHand?.MaybeWeapon;
                    if (p.TypeParts.Count > 0 && inHand != null) typed = mode.Typed(inHand);
                    bool suspect = mode.AC > 0 && (mode.AttackStat > 0 ||
                                                   ((hasAttackStat || p.TypeParts.Count > 0) && mode.AttackStat + typed >= 0));
                    ReportOnce($"modevalues|{unit.UniqueId}|{toggle.Blueprint.AssetGuid}", () =>
                               $"[Modes] {unit.CharacterName}: {toggle.Name} = AC {mode.AC:+0;-0;0}, attack {mode.AttackStat + typed:+0;-0;0}" +
                               (p.Triggered ? " (applied with each attack)" : "") +
                               (p.AttackParts.Count > 0 ? $" (+{p.AttackParts.Count} weapon attack part(s))" : "") +
                               (p.DamageParts.Count > 0 ? $" (+{p.DamageParts.Count} weapon damage part(s))" : "") +
                               (suspect ? " - not used: its attack penalty did not read as a penalty" : ""));
                    if (!suspect) modes.Add(mode);
                }
                catch (Exception ex) { Main.Verbose($"[Modes] {unit.CharacterName} {toggle.Name}: {ex.Message}"); }
            }
            return modes;
        }

        private static UnitMode ReadMode(UnitEntityData unit, ActivatableAbility toggle, ModeProfile p)
        {
            var buff = toggle.Blueprint.Buff;
            // The game works the buff's ranks out itself (ContextRankConfig, custom properties), for this unit.
            var mctx = new MechanicsContext(unit, unit.Descriptor, buff);
            try { mctx.Recalculate(); } catch { }
            var bp = toggle.Blueprint;
            var mode = new UnitMode
            {
                Toggle = toggle,
                On = toggle.IsOn || toggle.IsStarted,
                Active = toggle.IsStarted,
                InEstimate = toggle.IsStarted && !p.Triggered,
                Triggered = p.Triggered,
                StaysUntilRoundEnd = toggle.IsStarted && !bp.DeactivateImmediately &&
                                     bp.GetComponent<TurnOffImmediatelyWithUnitCommand>() != null
            };
            // ★ v0.3.21: a triggered part's values from its own effect buff's ranks.
            var contexts = new Dictionary<BlueprintBuff, MechanicsContext>();
            Func<BlueprintComponent, MechanicsContext> ctxOf = part =>
            {
                if (!p.PartOwner.TryGetValue(part, out var owner)) return mctx;
                if (contexts.TryGetValue(owner, out var oc)) return oc;
                oc = new MechanicsContext(unit, unit.Descriptor, owner);
                try { oc.Recalculate(); } catch { }
                contexts[owner] = oc;
                return oc;
            };
            var range = p.Range;
            Func<ItemEntityWeapon, bool> inRange = weapon => !range.HasValue || (weapon != null && range.Value.IsSuitableWeapon(weapon));
            foreach (var c in p.StatParts)
            {
                StatType stat;
                int value;
                switch (c)
                {
                    case AddStatBonus s:
                        stat = s.Stat;
                        value = s.Value * (s.ScaleByBasicAttackBonus ? 1 + unit.Stats.BaseAttackBonus.ModifiedValue / 4 : 1);
                        break;
                    case AddContextStatBonus cs:
                        stat = cs.Stat;
                        value = cs.Value.Calculate(ctxOf(c)) * cs.Multiplier;
                        break;
                    case AddStatBonusAbilityValue sv:
                        stat = sv.Stat;
                        value = sv.Value.Calculate(ctxOf(c));
                        break;
                    case AddStatBonusIfHasFact sf:
                        stat = sf.Stat;
                        value = Analysis.BuffPartsReader.GivesFactBonus(sf, unit) ? sf.Value.Calculate(ctxOf(c)) : 0;
                        break;
                    default:
                        continue;
                }
                if (stat == StatType.AC) mode.AC += value;
                else mode.AttackStat += value;
            }
            int bab = unit.Stats.BaseAttackBonus.ModifiedValue;
            var attackParts = p.AttackParts.ToList();
            var typeParts = p.TypeParts.ToList();
            var damageParts = p.DamageParts.ToList();
            int attackStat = mode.AttackStat;
            // ★ v0.3.21: AttackTypeAttackBonus - Value × AttackBonus for the matching (or every other) range type.
            Func<ItemEntityWeapon, int> typedOf = weapon =>
            {
                int total = 0;
                foreach (var tb in typeParts)
                {
                    if (tb.CheckFact && !unit.Descriptor.HasFact(tb.RequiredFact)) continue;
                    if (weapon?.Blueprint == null || tb.Type.IsSuitableWeapon(weapon.Blueprint) == tb.AllTypesExcept) continue;
                    total += tb.Value.Calculate(ctxOf(tb)) * tb.AttackBonus;
                }
                return total;
            };
            mode.Typed = typedOf;
            mode.Attack = (weapon, full) =>
            {
                int total = attackStat;
                if (!inRange(weapon)) return 0;   // ★ v0.3.21: the trigger does not fire for this weapon
                total += typedOf(weapon);
                foreach (var a in attackParts)
                {
                    if (a.OnlyForFullAttack || !WeaponFits(weapon, a.Ranged, a.OnlyTwoHanded, a.OnlyFinessable)) continue;
                    int n = a.UseContextIstead ? a.ContextAttackBonus.Calculate(ctxOf(a)) : a.AttackBonus;
                    if (a.ScaleByBasicAttackBonus) n *= 1 + bab / 4;
                    total += n;
                }
                return total;
            };
            mode.FullAttackOnly = (weapon, full) =>
            {
                int total = 0;
                if (!full || !inRange(weapon)) return 0;
                foreach (var a in attackParts)
                {
                    if (!a.OnlyForFullAttack || !WeaponFits(weapon, a.Ranged, a.OnlyTwoHanded, a.OnlyFinessable)) continue;
                    int n = a.UseContextIstead ? a.ContextAttackBonus.Calculate(ctxOf(a)) : a.AttackBonus;
                    if (a.ScaleByBasicAttackBonus) n *= 1 + bab / 4;
                    total += n;
                }
                return total;
            };
            mode.Damage = weapon =>
            {
                float total = 0f;
                if (!inRange(weapon)) return 0f;
                foreach (var d in damageParts)
                {
                    if (!WeaponFits(weapon, d.Ranged, d.OnlyTwoHanded, d.OnlyFinessable)) continue;
                    int n = d.UseContextIstead ? d.ContextDamageBonus.Calculate(ctxOf(d)) : d.DamageBonus;
                    if (d.MythicBlueprint != null && unit.Descriptor.HasFact(d.MythicBlueprint)) n += 1;
                    if (d.ScaleByBasicAttackBonus) n *= 1 + bab / 4;
                    // WeaponParametersDamageBonus.CalculatePowerAttackScaling (secondary natural attacks are not told apart)
                    if (d.PowerAttackScaling && weapon.HoldInTwoHands)
                    {
                        if (d.GreaterPowerAttackBlueprint != null && unit.Descriptor.HasFact(d.GreaterPowerAttackBlueprint)) n *= 2;
                        else if (d.MythicBlueprint != null && unit.Descriptor.HasFact(d.MythicBlueprint)) n = n * 5 / 3;
                        else n = n * 3 / 2;
                    }
                    total += n;
                }
                return total;
            };
            return mode;
        }

        private static bool WeaponFits(ItemEntityWeapon weapon, bool ranged, bool onlyTwoHanded, bool onlyFinessable)
        {
            if (weapon?.Blueprint == null) return false;
            if (ranged != weapon.Blueprint.IsRanged) return false;
            if (onlyTwoHanded && !weapon.Blueprint.IsTwoHanded) return false;
            if (onlyFinessable && !weapon.Blueprint.Type.Category.HasSubCategory(WeaponSubCategory.Finessable)) return false;
            return true;
        }

        /// <summary>
        /// Damage avoided (or taken, for a negative change) until the unit's next turn by <paramref name="acDelta"/> more AC
        /// at <paramref name="at"/>: the enemies' expected damage there falls by 5 % of a d20 per point, relative to their
        /// chance to hit, priced like a heal (the chance to drop, and the HP itself).
        /// </summary>
        private static float DefenseValue(TacticalContext ctx, Vector3 at, int acDelta)
        {
            if (acDelta == 0) return 0f;
            var unit = ctx.Unit;
            float danger = IncomingDamage(ctx, unit, at);
            if (danger <= 0f) return 0f;
            // ★ v0.3.18 (review): per enemy, by its own attack roll against the AC with and without the change (the d20's
            // limits included), weighted by its part of the danger; an enemy without a weapon attack (a caster) gains
            // nothing from AC. One average hit chance for all, from the enemies within 4 m only, credited AC against
            // spells, and +2 AC against an enemy that hits on a 20 only counted as 90 % of the damage avoided.
            var parts = IncomingParts(ctx, unit, at);
            float all = parts.Sum(p => p.Value), avoided = 0f;
            foreach (var part in parts)
            {
                // ★ v0.3.52: recognized swarm casts/round effects bypass attack rolls. As in buff appraisal,
                // retain their danger in the denominator/urgency, but give AC no protection against that share.
                // The shared source snapshot is already read by IncomingParts; skip even a nominal weapon quote.
                if (CombatMath.SwarmSpaceOf(part.Key) != null) continue;
                var est = CombatMath.EstimateWeaponAttack(part.Key, unit, full: false);
                if (est == null) continue;
                float before = CombatMath.HitProbability(est.FirstAttackBonus, est.FirstArmorClass);
                float after = CombatMath.HitProbability(est.FirstAttackBonus, est.FirstArmorClass + acDelta);
                avoided += part.Value * (before - after) / Math.Max(0.05f, before);
            }
            float share = all > 0f ? Mathf.Clamp(avoided / all, -1f, 0.95f) : 0f;
            if (Math.Abs(share) < 1e-4f) return 0f;
            float hp = Math.Max(1f, CombatMath.HpBeforeDown(unit));
            float dropBefore = RiskMath.RoundDropChance(hp, danger);
            float dangerAfter = ValueModel.AfterEnemyProtection(danger, CombatMath.AttachedDamageOf(ctx, unit).NextRisk, share);
            float dropAfter = RiskMath.RoundDropChance(hp, dangerAfter);
            return ((dropBefore - dropAfter) * AllyWorth(ctx, unit) + (danger - dangerAfter) * 0.3f) * RiskTolerance(ctx);
        }

        /// <summary>
        /// The best set of attack modes for a weapon option, by the value it adds to that option (attack and damage by the
        /// game's own routine, AC by the damage avoided). Sets the candidate's modes and raises its value when the best set
        /// beats the current state by the hysteresis margin.
        /// </summary>
        private static void ChooseAttackModes(TacticalContext ctx, Candidate c, WeaponAttackEstimate griffonQuote = null)
        {
            var modes = AttackModes(ctx);
            bool griffon = c.Kind == CandidateKind.Ability && c.Griffon != null && griffonQuote != null;
            if (modes.Count == 0 || c.Kind != CandidateKind.WeaponAttack && !griffon || c.Target == null || c.ModeFactor <= 0f) return;
            var unit = ctx.Unit;
            bool full = griffon ? c.Griffon.Full : c.FullAttack;
            Vector3 at = c.ModeAt ?? unit.Position;
            // ★ G2: at most one Grabber is on the bar at a time (one per form); its set is priced with its grab assumed.
            var grabMode = modes.FirstOrDefault(m => m.Grab != null);
            // ★ v0.3.52: the leap already pays its native charge AC penalty. Price mode changes from that same
            // landing/penalty baseline, rather than adding independent nonlinear defense gains. Reuse equal AC
            // totals across the existing <=32 mode sets; ordinary attack behavior is unchanged.
            var landingDefence = griffon ? new Dictionary<int, float>() : null;
            float Defence(int ac)
            {
                if (!griffon) return DefenseValue(ctx, at, ac);
                ac += c.Griffon.Charge.Armor;
                if (!landingDefence.TryGetValue(ac, out float value))
                    landingDefence[ac] = value = DefenseValue(ctx, at, ac);
                return value;
            }

            // ★ v0.3.18 (review): every set is valued against the game's rules as they stand (the attack routine, the AC
            // the enemies roll against) - a mode's changes count by whether it will apply at this attack and whether it
            // applies now. "Keep everything as it is" is valued the same way: a Fighting Defensively that is on but not
            // started (it restarts on the attack) was missing its -4 there.
            Func<HashSet<UnitMode>, Func<ItemEntityWeapon, int, KeyValuePair<int, float>>> deltaOf = set =>
            {
                KeyValuePair<int, float> Delta(ItemEntityWeapon weapon, int index)
                {
                    int ab = 0;
                    float dmg = 0f;
                    foreach (var m in modes)
                    {
                        int sign = (set.Contains(m) ? 1 : 0) - (m.InEstimate ? 1 : 0);
                        if (set.Contains(m)) ab += m.FullAttackOnly(weapon, full);
                        if (sign == 0) continue;
                        ab += sign * m.Attack(weapon, full);
                        dmg += sign * m.Damage(weapon);
                    }
                    if (c.MagusFollowCombat && MagusMechanics.CombatPenalty(unit,
                        Kingmaker.Blueprints.Root.BlueprintRoot.Instance.SystemMechanics.MagusSpellCombatBuff, weapon, out int penalty)) ab += penalty;
                    return new KeyValuePair<int, float>(ab, dmg);
                }
                return Delta;
            };
            Func<HashSet<UnitMode>, KeyValuePair<float, float>> valueOf = set =>
            {
                var delta = deltaOf(set);
                // ★ G2: a Grabber changes the routine itself (the grapple cuts it short) and adds the hold: the set is priced
                // with its grab on or off. Leap alternatives reuse the cached native routine through the same kernel.
                var assumed = grabMode != null
                    ? CombatMath.AssumeGrab(unit, set.Contains(grabMode) ? grabMode.Grab : null) : (CombatMath.GrabAssumption?)null;
                try
                {
                    var estimate = griffon ? CombatMath.RepriceGriffonModes(unit, c.Target, full, griffonQuote, delta)
                                           : CombatMath.EstimateWeaponAttack(unit, c.Target, full, delta);
                    int ac = modes.Sum(m => ((set.Contains(m) ? 1 : 0) - (m.InEstimate ? 1 : 0)) * m.AC);
                    // Disruption depends on this set's hit chances, damage and (Grabber) routine length. It has its own
                    // survival/walk weight: ModeFactor also includes damage-role and wake weights that do not apply here.
                    float disrupt = !griffon && c.DisruptFactor > 0f
                        ? WeaponDisruptValue(ctx, c.Target, estimate, full, c.DisruptWalkSeconds, out _) * c.DisruptFactor : 0f;
                    return new KeyValuePair<float, float>(estimate == null ? -1f : DamageValue(c.Target, estimate) +
                        (griffon ? 0f : MagusChargeValue(c, estimate)), Defence(ac) + disrupt);
                }
                finally { assumed?.Dispose(); }
            };
            var current = new HashSet<UnitMode>(modes.Where(m => m.On));
            var baseline = valueOf(current);
            if (baseline.Key < 0f) return;
            c.ModeDelta = deltaOf(current);
            // ★ v0.3.19 (test2): the option's own value comes from the rules as they stand, which lack a mode that is on but
            // not started (Fighting Defensively between attacks: its -4 and its AC come back with the attack). Brought to
            // the state the attack will really be made in, before any switch is weighed: kept on, the attack was valued
            // without the -4; switched off, the -4 was counted as a gain on top of a value that never had it (Seelah's
            // "[Fighting Defensively off +0.8]" in the 0.3.19-test1 real-time log).
            // ★ v0.3.19 (review): only a mode that really starts with the attack (ActivateOnUnitAction, available); one that
            // is on but cannot start adds nothing.
            // ★ v0.3.21: and a triggered mode that is on (its effect buff comes with each attack).
            Func<UnitMode, bool> startsWithAttack = m => m.On && !m.InEstimate &&
                                                         (m.Triggered ? m.Active : m.Toggle.Blueprint.ActivateOnUnitAction && m.Toggle.IsAvailable);
            if (modes.Any(startsWithAttack))
            {
                // The current set without those modes: every other difference to the baseline cancels out.
                var asTheyStand = valueOf(new HashSet<UnitMode>(modes.Where(m => m.On && !startsWithAttack(m))));
                if (asTheyStand.Key >= 0f)
                    c.Value += (baseline.Key - asTheyStand.Key) * c.ModeFactor + (baseline.Value - asTheyStand.Value);
            }

            // One option per group (none on, or one of its modes), each ungrouped mode on or off. ★ v0.3.18 (review): past
            // 32 sets, the groups left out keep their current state (they were left out as "off").
            // ★ user-ability-blacklist: a mode on a list is left as it is, and so is its group while it is on (switching another
            // of the group on would switch it off). It still counts as it stands in every set valued below.
            Func<UnitMode, bool> kept0 = m => m.Blocked;
            var fixedModes = !modes.Any(kept0) ? NoModes
                : modes.Where(m => kept0(m) || m.Group != ActivatableAbilityGroup.None &&
                                   modes.Any(b => b.Blocked && b.On && b.Group == m.Group)).ToList();
            foreach (var m in fixedModes)
                if (m.Blocked && !m.On) UserAbilityPolicy.NoteSkipped(unit, m.Toggle.Blueprint.AssetGuid, m.Name, UserAbilityPolicy.SourceOf(ctx.Blocks, m.Toggle));
            var groups = modes.Where(m => !fixedModes.Contains(m))
                              .GroupBy(m => m.Group == ActivatableAbilityGroup.None ? (object)m : m.Group).ToList();
            var combos = new List<List<UnitMode>> { new List<UnitMode>() };   // each combo: the modes on
            int used = 0;
            foreach (var group in groups)
            {
                if (combos.Count * (group.Count() + 1) > 32) break;
                var options = new List<UnitMode> { null };
                options.AddRange(group);
                combos = combos.SelectMany(combo => options.Select(o => o == null ? combo : combo.Concat(new[] { o }).ToList())).ToList();
                used++;
            }
            var kept = groups.Skip(used).SelectMany(g => g).Where(m => m.On).Concat(fixedModes.Where(m => m.On)).ToList();

            float bestGain = 0f;
            HashSet<UnitMode> best = null;
            foreach (var combo in combos)
            {
                var set = new HashSet<UnitMode>(combo.Concat(kept));
                var changes = modes.Where(m => set.Contains(m) != m.On).ToList();
                if (changes.Count == 0) continue;
                // A mode that cannot start now cannot be chosen on; one whose buff stays until the round ends cannot be
                // taken off this attack.
                if (changes.Any(m => !m.On && (!m.Toggle.IsAvailable || !ToggleLockRules.CanSwitchOn(m.Toggle.Blueprint.WeightInGroup)))) continue;
                if (changes.Any(m => m.On && (m.StaysUntilRoundEnd || !ToggleLockRules.CanSwitchOff(m.Toggle.Blueprint.WeightInGroup)))) continue;
                if (changes.Any(m => CombatMemory.ToggleSwitchedThisRound(unit, m.Toggle))) continue;
                var v = valueOf(set);
                if (v.Key < 0f) continue;
                float gain = (v.Key - baseline.Key) * c.ModeFactor + (v.Value - baseline.Value);
                if (gain > bestGain)
                {
                    bestGain = gain;
                    best = set;
                }
            }
            if (best == null) return;
            // E3 hysteresis: a change must clearly pay.
            if (bestGain < Math.Max(0.5f, 0.1f * Math.Abs(c.Value))) return;
            c.Modes = modes.Where(m => best.Contains(m) != m.On).Select(m => new KeyValuePair<ActivatableAbility, bool>(m.Toggle, !m.On)).ToList();
            c.Value += bestGain;
            c.ModeDelta = deltaOf(best);
            c.Label += " [" + string.Join(", ", c.Modes.Select(m => $"{m.Key.Name} {(m.Value ? "on" : "off")}")) + $" +{bestGain:F1}]";
        }

        /// <summary>Kinetic archer blasts given attack modes, at most, per decision (each set is one damage estimate).</summary>
        private const int BlastModeBudget = 4;

        /// <summary>
        /// ★ v0.3.28 test 6: attack modes for a kinetic archer's blasts. The blast is one attack with the bow
        /// (AbilityDeliverProjectile: RuleAttackWithWeapon, IsFirstAttack), so the modes applied with each weapon attack
        /// (triggered: Deadly Aim) take part in it - their attack change in the roll, their damage in the blast's damage
        /// (ContextActionDealDamage adds the bow's damage modifiers to every damage action of an archer blast). They were
        /// never weighed for a blast, and its estimate never had one that is on (a triggered mode exists only during the
        /// attack). For the best few archer blasts: their value with the modes as they stand, then the best set of the
        /// triggered modes that fit the bow, switched with the blast when it clearly pays (the weapon options' margin).
        /// Defensive modes (AC) are left as they are: they do not take part in a cast.
        /// </summary>
        private static void ChooseBlastAttackModes(TacticalContext ctx, List<Candidate> candidates)
        {
            var unit = ctx.Unit;
            var bow = unit.Body?.PrimaryHand?.MaybeWeapon;
            if (bow?.Blueprint == null || !bow.Blueprint.IsRanged) return;
            var part = unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            if (part == null) return;
            var modes = AttackModes(ctx).Where(m => m.Triggered && m.AC == 0 && (m.Damage(bow) != 0f || m.Attack(bow, false) != 0)).ToList();
            if (modes.Count == 0) return;
            var blasts = candidates.Where(c => c.Kind == CandidateKind.Ability && c.Ability != null && c.Target != null && c.Value > 0f &&
                                               c.Modes == null && IsArcherBlastSafe(c.Ability))
                                   .OrderByDescending(c => c.Value).Take(BlastModeBudget).ToList();
            foreach (var c in blasts)
            {
                try { ChooseBlastModes(ctx, c, modes, bow); }
                catch (Exception ex) { Main.Verbose($"[Modes] {unit.CharacterName} {c.Label}: {ex.Message}"); }
            }
        }

        private static bool IsArcherBlastSafe(Kingmaker.UnitLogic.Abilities.AbilityData ability)
        {
            try { return Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist.IsArcherBlast(ability); }
            catch { return false; }
        }

        private static void ChooseBlastModes(TacticalContext ctx, Candidate c, List<UnitMode> modes, ItemEntityWeapon bow)
        {
            var unit = ctx.Unit;
            var target = c.Target;
            var profile = AbilityProfile.Get(c.Ability);
            if (profile == null || !profile.NeedsAttackRoll || !profile.DealsDamage) return;
            if (!CombatMath.SpellAttackRoll(unit, target, c.Ability, out int ab, out int ac, out float lands)) return;
            float pNow = CombatMath.SpellAttackHitChance(unit, target, c.Ability);
            if (!(pNow > 0f)) return;
            // Spell resistance, a shadow's share, the save: the rest of the blast's chance, which no mode changes.
            float rest = CombatMath.EffectChance(unit, target, c.Ability, profile, damage: true) / pNow;
            bool crits = CombatMath.CritParts(unit, c.Ability, target, out float threat, out int multiplier);
            // ★ sneak attack (slice D1): a confirmed critical passes the target's fortification roll first (read once).
            float critKeep = crits ? SneakRules.FortificationKeep(CombatMath.FortificationChance(target)) : 1f;
            float scale = DamageObserver.BlastFactor(unit, c.Ability.Blueprint);
            bool endsRegeneration = CombatMath.AbilityEndsRegeneration(profile, target);
            float weight = RoleWeight(ctx, RoleCategory.Damage);
            Func<HashSet<UnitMode>, float> valueOf = set =>
            {
                int dab = 0;
                float ddmg = 0f;
                foreach (var m in set) { dab += m.Attack(bow, false); ddmg += m.Damage(bow); }
                float p = Mathf.Clamp(CombatMath.HitProbability(ab + dab, ac), 0.05f, 0.95f) * lands;
                float raw = CombatMath.EstimateAbilityDamageRaw(c.Ability, profile, target, null, extraWeaponDamage: ddmg);
                float perHit = raw * scale * (crits ? 1f + (ValueModel.CritFactor(threat, p, multiplier) - 1f) * critKeep : 1f);
                float land = p * rest;
                float expected = perHit * land;
                return DamageValue(target, expected, land, endsRegeneration) * WakeFactor(target, expected) * weight;
            };
            var none = valueOf(new HashSet<UnitMode>());
            var current = new HashSet<UnitMode>(modes.Where(m => m.On));
            float asTheyStand = current.Count == 0 ? none : valueOf(current);
            // The blast is made with the modes that are on: its value brought to that state first.
            if (current.Count > 0) c.Value += asTheyStand - none;

            // One mode per group, each ungrouped one on or off; a blocked mode (and its group, while it is on) as it is.
            var free = modes.Where(m => !m.Blocked && !(m.Group != ActivatableAbilityGroup.None &&
                                                       modes.Any(b => b.Blocked && b.On && b.Group == m.Group))).ToList();
            var kept = modes.Except(free).Where(m => m.On).ToList();
            var combos = new List<List<UnitMode>> { new List<UnitMode>() };
            foreach (var group in free.GroupBy(m => m.Group == ActivatableAbilityGroup.None ? (object)m : m.Group))
            {
                if (combos.Count * (group.Count() + 1) > 16) break;
                var options = new List<UnitMode> { null };
                options.AddRange(group);
                combos = combos.SelectMany(combo => options.Select(o => o == null ? combo : combo.Concat(new[] { o }).ToList())).ToList();
            }
            float bestGain = 0f;
            HashSet<UnitMode> best = null;
            foreach (var combo in combos)
            {
                var set = new HashSet<UnitMode>(combo.Concat(kept));
                var changes = modes.Where(m => set.Contains(m) != m.On).ToList();
                if (changes.Count == 0) continue;
                // ★ v1.0.7: a switch another mod locks is not assumed changed, as for weapon attacks (ApplyModes would leave it).
                if (changes.Any(m => !m.On && (!m.Toggle.IsAvailable || !ToggleLockRules.CanSwitchOn(m.Toggle.Blueprint.WeightInGroup)))) continue;
                if (changes.Any(m => m.On && (m.StaysUntilRoundEnd || !ToggleLockRules.CanSwitchOff(m.Toggle.Blueprint.WeightInGroup)))) continue;
                if (changes.Any(m => CombatMemory.ToggleSwitchedThisRound(unit, m.Toggle))) continue;
                float gain = valueOf(set) - asTheyStand;
                if (gain > bestGain) { bestGain = gain; best = set; }
            }
            if (best == null || bestGain < Math.Max(0.5f, 0.1f * Math.Abs(c.Value))) return;
            c.Modes = modes.Where(m => best.Contains(m) != m.On).Select(m => new KeyValuePair<ActivatableAbility, bool>(m.Toggle, !m.On)).ToList();
            c.Value += bestGain;
            c.Label += " [" + string.Join(", ", c.Modes.Select(m => $"{m.Key.Name} {(m.Value ? "on" : "off")}")) + $" +{bestGain:F1}]";
        }

        /// <summary>Switch the candidate's attack modes the way the action bar does, just before its attack.</summary>
        /// <remarks>★ v0.3.18 (review): off with the game's TurnOffImmediately (its buff removed now, as the value assumed):
        /// switching IsOn off alone leaves a started mode's buff until the round ends, unless the blueprint deactivates
        /// immediately. Modes whose immediate turn-off costs an action are never chosen off (ChooseAttackModes).</remarks>
        private static void ApplyModes(UnitEntityData unit, Candidate c)
        {
            if (c.Modes == null) return;
            foreach (var change in c.Modes)
            {
                try
                {
                    var toggle = change.Key;
                    if (toggle?.Blueprint == null || !ToggleLockRules.CanSwitch(toggle.Blueprint.WeightInGroup, change.Value)) continue;
                    bool wasOn = toggle.IsOn;
                    if (change.Value)
                    {
                        if (toggle.IsOn) continue;
                        // ★ user-ability-blacklist: the switch itself is checked too (Execute already refused such an attack).
                        if (UserAbilityPolicy.Blocks(unit, toggle))
                        {
                            Main.Log($"[Blocklist] {unit.CharacterName}: {toggle.Name} not switched on for '{c.Label}' (on a list)");
                            continue;
                        }
                        toggle.IsOn = true;
                    }
                    else
                    {
                        if (!toggle.IsOn && !toggle.IsStarted) continue;
                        if (toggle.Blueprint.GetComponent<TurnOffImmediatelyWithUnitCommand>() == null) toggle.TurnOffImmediately();
                        else toggle.IsOn = false;
                    }
                    CombatMemory.RecordToggle(unit, toggle, change.Value, wasOn);
                    // ★ v0.3.19 (release): verbose - the decision's label already says "[Fighting Defensively on ...]".
                    Main.Verbose($"[Toggle] {unit.CharacterName}: {toggle.Name} {(change.Value ? "on" : "off")} for '{c.Label}'");
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Toggle] {unit.CharacterName}: {change.Key.Name}: {ex.Message}");
                }
            }
        }

        // --- Mobility ---

        private static ActivatableAbility MobilityToggle(UnitEntityData unit) =>
            unit.ActivatableAbilities?.Enumerable?.FirstOrDefault(t => t?.Blueprint != null && ModeExclusion(t) == null &&
                                                                       ModeOf(t.Blueprint).Kind == ModeKind.Mobility);

        /// <summary>Movement speed with Mobility on (UnitEntityData: x0.5, x1.5 with Trickster's fast movement).</summary>
        private static float MobilitySpeedFactor(UnitEntityData unit)
        {
            try { return unit.Descriptor.State.Features.TricksterMobilityFastMovement ? 1.5f : 0.5f; }
            catch { return 0.5f; }
        }

        // ★ v0.5.80 review: scale MoveRange when Mobility is toggled IsOn yet !IsStarted (pending WithUnitCommand switch)
        // so movement budget checks match the halved speed applied as soon as Mobility starts.
        internal static float ApplyPendingMobilityMoveRange(UnitEntityData unit, float rawMoveRange)
        {
            try
            {
                var toggle = unit == null ? null : MobilityToggle(unit);
                bool armed = toggle != null && toggle.IsOn && !toggle.IsStarted;
                return ToggleLockRules.EffectiveMoveRange(rawMoveRange, armed, armed ? MobilitySpeedFactor(unit) : 1f);
            }
            catch { return rawMoveRange; }
        }

        /// <summary>The unit leaves reach with Mobility on (any source): its check can cancel each attack of opportunity.</summary>
        private static bool UsesMobility(UnitEntityData unit)
        {
            try { return unit.Descriptor.State.HasCondition(UnitCondition.UseMobilityToNegateAttackOfOpportunity); }
            catch { return false; }
        }

        /// <summary>
        /// Chance a Mobility check (d20 + Mobility) beats <paramref name="enemy"/>'s CMD against <paramref name="unit"/>
        /// (UnitCombatState.AttackOfOpportunity: RuleCalculateCMD, then a skill check against it).
        /// </summary>
        private static float MobilityAvoids(UnitEntityData unit, UnitEntityData enemy)
        {
            try
            {
                int cmd = Rulebook.Trigger(new RuleCalculateCMD(unit, enemy, CombatManeuver.None)).Result;
                // ★ v0.3.18 (review): a skill check's DC is adjusted by difficulty (RuleSkillCheck.UpdateValues).
                cmd = RuleSkillCheck.AdjustDCByDifficulty(cmd, out _);
                int bonus = unit.Stats.GetStat(StatType.SkillMobility).ModifiedValue;
                return Mathf.Clamp01((21f + bonus - cmd) / 20f);
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>
        /// ★ v0.5.80 review2: the walk of <paramref name="c"/> still fits at Mobility's speed, by the native path the dispatcher
        /// would prepare for it (CommandDispatcher.CanPrepareMeasured, its throwaway approach command) and ToggleLockRules.MobilityWalkFits.
        /// A walk the dispatcher refuses already, or that cannot be read, gets no Mobility either.
        /// </summary>
        private static bool MobilityWalkFits(TacticalContext ctx, Candidate c, float speed, out string why)
        {
            why = null;
            try
            {
                var command = ApproachCommand(ctx, c, out bool avoidAreas);
                if (!CommandDispatcher.CanPrepareMeasured(ctx.Unit, command, out float length, out string failure, avoidAreas: avoidAreas,
                                                          pathConstraint: c.PathConstraint, oneMoveWalk: OneMoveWalk(c)))
                {
                    why = $"its walk would be refused ({failure ?? "approach unavailable"})";
                    return false;
                }
                if (ToggleLockRules.MobilityWalkFits(length, ctx.MoveRange, speed)) return true;
                why = $"its real path ({length:F1}m) would not fit at {Math.Min(1f, speed):P0} speed " +
                      $"({ToggleLockRules.EffectiveMoveRange(ctx.MoveRange, true, speed):F1}m)";
                return false;
            }
            catch (Exception ex)
            {
                why = $"its walk could not be checked ({ex.GetType().Name})";
                return false;
            }
        }

        /// <summary>Switched off once no enemy threatens the unit: then speed matters more. Only when the AI switched it on.</summary>
        private static void MobilityHousekeeping(UnitEntityData unit)
        {
            var toggle = MobilityToggle(unit);
            // ★ v0.3.19: also when the player had it on before the fight (it goes back on when the fight ends), but not
            // when the player switched it during this fight.
            if (toggle == null || !(toggle.IsOn || toggle.IsStarted) || CombatMemory.PlayerOwnsToggle(unit, toggle)) return;
            if (!ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup)) return;
            if (CombatMemory.ToggleSwitchedThisRound(unit, toggle)) return;
            bool threatened;
            try { threatened = unit.CombatState.EngagedBy.Any(e => e != null && e.Descriptor.State.IsConscious); }
            catch { threatened = true; }
            if (threatened) return;
            bool wasOn = toggle.IsOn;
            toggle.IsOn = false;
            CombatMemory.RecordToggle(unit, toggle, false, wasOn);
            Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} off - no enemy threatens it (full speed again)");
        }

        /// <summary>
        /// Mobility on (a free action) before the best move-and-act option that provokes, when the attacks of opportunity it
        /// would cancel are worth more than nothing and the move still fits at half speed.
        /// </summary>
        private static void AddMobilityCandidate(TacticalContext ctx, List<Candidate> list, TurnMemory memory, bool preview = false)
        {
            if (!(ModSettings.Instance?.AiManagesToggles ?? true) || ctx.NoMovementLeft || ctx.StepTaken) return;
            var unit = ctx.Unit;
            var toggle = MobilityToggle(unit);
            if (toggle == null || toggle.IsOn || toggle.IsStarted || !toggle.IsAvailable ||
                !ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup)) return;
            if (CombatMemory.ToggleSwitchedThisRound(unit, toggle) || CombatMemory.PlayerOwnsToggle(unit, toggle)) return;
            // ★ user-ability-blacklist: not switched on by the AI (MobilityHousekeeping still switches it off).
            var blockedBy = UserAbilityPolicy.SourceOf(ctx.Blocks, toggle);
            if (blockedBy != BlockSource.None)
            {
                UserAbilityPolicy.NoteSkipped(unit, toggle.Blueprint.AssetGuid, toggle.Name, blockedBy);
                return;
            }
            // Priced as a free (or swift) action next to the move; one that costs the move itself is not modelled.
            var slot = ToggleSlot(toggle);
            if (slot != ActionSlot.Free && slot != ActionSlot.Swift) return;
            if (slot == ActionSlot.Swift && !ctx.HasSwift) return;
            // ★ v0.3.18 (review): only options this turn can still take (the same filter as Decide's usable list): an
            // option refused earlier this turn was "protected" with Mobility, then dropped - half speed for nothing.
            // ★ v0.5.0 audit (LOGIC-02): also mirror Decide's PolicyBlocks / PointlessAgainstHelpless / SparesTurnedAlly
            // filters so Mobility is never switched on (halving speed) for a candidate Decide will discard.
            // ★ v0.5.80 review: never switch on Mobility (halving speed) just to walk into danger for a healing potion handoff.
            // ★ v0.5.80 review2: nor for a healing scroll or wand used on an ally (IsGuardedHealItemUse).
            Func<Candidate, bool> takeable = c => c.Value > 0f && c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift &&
                                                  !(c.Kind == CandidateKind.Ability &&
                                                    IsGuardedHealItemUse(ctx, c.Ability, c.Ability != null ? AbilityProfile.Get(c.Ability) : null, c.Target)) &&
                                                  Affordable(ctx, c) && !memory.Failed.Contains(c.Key) && !SilentlyFailing(ctx, c) &&
                                                  !(c.Target != null && ctx.Unreachable.Contains(c.Target.UniqueId)) &&
                                                  !PolicyBlocks(ctx, c) && !PointlessAgainstHelpless(ctx, c, false) &&
                                                  !SparesTurnedAlly(ctx, c);
            float speed = MobilitySpeedFactor(unit);
            var risky = list.Where(c => takeable(c) && c.Risk != null && c.Risk.Attacks > 0 && c.RiskAt.HasValue)
                            .OrderByDescending(c => c.Value).Take(3).ToList();
            Candidate best = null;
            Disengage without = null;
            float gain = 0f;
            // ★ v0.3.19 (test1): why Mobility was not offered, once per round, when a move would provoke (not one switch in
            // the test10 logs, and nothing said why).
            Action<string> skipped = why => ReportOnce($"mobility|{unit.UniqueId}|{CombatMemory.Round}",
                $"[Modes] {unit.CharacterName}: {toggle.Name} not switched on for '{risky.FirstOrDefault()?.Label}': {why}");
            int tooFar = 0;
            foreach (var c in risky)
            {
                // Speed halves (x1.5 for a Trickster with fast movement): the move must still fit.
                if (Vector3.Distance(unit.Position, c.RiskAt.Value) > ctx.MoveRange * Math.Min(1f, speed) * 0.95f) { tooFar++; continue; }
                // ★ v0.3.20 (test8): the attacks of the real walk when the option was priced again with them.
                var off = DisengageRisk(ctx, c.RiskAt.Value, mobility: false, attackers: c.PathAttackers);
                if (off == null) continue;
                var on = DisengageRisk(ctx, c.RiskAt.Value, mobility: true, attackers: c.PathAttackers);
                float g = c.PreRiskValue * off.StopChance + off.Cost - (on == null ? 0f : c.PreRiskValue * on.StopChance + on.Cost);
                if (best == null || c.Value + g > best.Value + gain)
                {
                    best = c;
                    without = off;
                    gain = g;
                }
            }
            if (risky.Count == 0) return;
            if (best == null)
            {
                skipped(tooFar > 0 ? $"the move would not fit at {Math.Min(1f, speed):P0} speed" : "nothing to gain");
                return;
            }
            if (gain < MinQuickValue)
            {
                skipped($"it would save only {gain:F1} (the attacks rarely hit, or its check rarely beats their CMD)");
                return;
            }
            // Only worth it when the move it protects then is the best thing to do.
            float other = list.Where(c => c != best && takeable(c))
                              .Select(c => c.Value).DefaultIfEmpty(0f).Max();
            if (best.Value + gain <= other)
            {
                skipped($"even with it, '{best.Label}' ({best.Value + gain:F1}) is not better than staying ({other:F1})");
                return;
            }
            // ★ v0.5.80 review2: the straight line above can be far shorter than the walk the game takes. Its real path must
            // fit at Mobility's speed too, or Mobility only slows a walk that ends short (one native path, only now).
            if (!preview && !MobilityWalkFits(ctx, best, speed, out string walkWhy))
            {
                skipped(walkWhy);
                return;
            }
            list.Add(new Candidate
            {
                Kind = CandidateKind.Toggle,
                Slot = slot,
                Toggle = toggle,
                Value = gain,
                Label = $"Start {toggle.Name} before '{best.Label}' (avoids {without.Attacks} attack(s) of opportunity)",
                Key = $"tgl:{toggle.Blueprint.AssetGuid}"
            });
        }
    }
}
