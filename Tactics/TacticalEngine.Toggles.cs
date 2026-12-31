// ★ v0.3.18 (docs/ACTIVE_ABILITY_PLAN.md AA-2, design E1 (a), E3): activatable abilities whose activation is a game
// command - bardic and Azata performances, the Rage family, shaman spirits (Battle Spirit), judgments - as candidates
// that compete with attacks and spells for the action they cost.
//
//   - Which: ActivateWithUnitCommand, on the action bar, off, available (the game's resource and restriction checks).
//     Not: attack modes and movement modifiers (AA-3: Mobility's AcrobaticMovement), mounting (ShareFeaturesWithPet),
//     kineticist infusions and Gather Power (modifiers of a blast), toggles that need a target, preferences (they are
//     not command-activated), and a toggle whose group already has one on (switching would replace it).
//   - Slot: UnitActivateAbility.GetCommandType, the game's own rule (Quicken Performance included).
//   - Value: the buff it puts on its recipients, valued like any buff (BuffEffectAnalyzer, stacking): the caster for a
//     self buff (Rage), the allies in its area for a performance (the area's AbilityAreaEffectBuff), enemies in it for
//     a harmful one; over the rounds the resource lasts, discounted in easy fights like spell slots; minus what it
//     forbids (ForbidSpellCasting: the best spell the caster could cast instead, for the rounds it lasts).
//   - Issued as the player's action bar does it: IsOn = true, and the game queues its UnitActivateAbility (or starts
//     it at once). Not through the dispatcher: there is no path to give it.
//   - Stopped by the AI only when it started it and nobody is left in its area (a performance with every ally out of
//     range spends a round of its resource for nothing). Rage and the rest end by the game's own rules.
//   - At most one switch per toggle and round (CombatMemory), no thrashing.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Settings;
using Kingmaker.Blueprints.Facts;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Conditions;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.Designers.Mechanics.Facts;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>What a toggle's buff does, read once per blueprint.</summary>
        private sealed class ToggleProfile
        {
            public BlueprintBuff SelfBuff;
            public BlueprintAbilityAreaEffect Area;
            public float Radius;
            public readonly List<BlueprintBuff> AreaBuffs = new List<BlueprintBuff>();
            /// <summary>★ v1.0.3 review5: the damage the area deals each round (TacticalEngine.HarmfulAreas.cs).</summary>
            public readonly List<AreaHit> Hits = new List<AreaHit>();
            /// <summary>★ v0.3.19 (class audit B1): each buff the area gives, with the conditions it is given under.</summary>
            public readonly List<AreaGrant> Grants = new List<AreaGrant>();
            public bool AreaAllies, AreaEnemies;
            public bool ForbidsSpells, ForbidsItems;
            public BlueprintUnitFactRefs ForbidIgnore;
            public string Excluded;
            /// <summary>★ v1.0.4: with its bearer's animal companion alive it helps that one instead (a hunter's animal focus).</summary>
            public bool OnPet;
            /// <summary>★ v1.0.4: it works only while its bearer has this buff (BuffExtraEffects).</summary>
            public BlueprintBuff While;
            /// <summary>★ v1.0.3: started at once, without a command (TacticalEngine.InstantToggles.cs).</summary>
            public InstantKind Instant;
        }

        /// <summary>A buff an area gives and the conditions (checker, required result) on the way to it.</summary>
        private sealed class AreaGrant
        {
            public BlueprintBuff Buff;
            public (ConditionsChecker Checker, bool Branch)[] Guards;
            /// <summary>★ v0.3.21: given only when this save fails (Unknown: no save).</summary>
            public Kingmaker.EntitySystem.Stats.SavingThrowType Save = Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown;
            /// <summary>Identity of the nearest save wrapper; different wrappers can carry different DC rules.</summary>
            public Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow SaveAction;
        }

        private sealed class BlueprintUnitFactRefs
        {
            public Kingmaker.Blueprints.Classes.BlueprintFeature Feature;
        }

        private static readonly Dictionary<BlueprintActivatableAbility, ToggleProfile> ToggleProfiles =
            new Dictionary<BlueprintActivatableAbility, ToggleProfile>();

        private static readonly ActivatableAbilityGroup[] ModifierGroups =
        {
            ActivatableAbilityGroup.FormInfusion, ActivatableAbilityGroup.SubstanceInfusion, ActivatableAbilityGroup.GatherPower
        };

        private static ToggleProfile ProfileOf(BlueprintActivatableAbility bp)
        {
            if (ToggleProfiles.TryGetValue(bp, out var cached)) return cached;
            var p = new ToggleProfile();
            try
            {
                var buff = bp.Buff;
                // ★ v0.3.19 (class audit): Rage and Bloodrage are such toggles (Immediately, DeactivateIfCombatEnded): while
                // on - the default, or the player's choice - the game itself starts them when a fight begins.
                // ★ v1.0.3 (user reports 5 and 6): one that is off never starts; the AI may switch it on (InstantToggles.cs).
                if (!bp.ActivateWithUnitCommand)
                    p.Instant = InstantKindOf(bp, out p.Excluded);
                else if (!bp.IsTargeted && IsElementChange(buff) && SpendsOf(bp).Length == 0) p.Instant = InstantKind.Element;   // ★ v1.0.4
                // ★ v0.3.18 (review): ActivatableAbilityUnitCommand spends that action every round, and the game switches
                // the toggle off when the unit runs another command of that type: the AI's next attack or swift ability
                // would end it, and it would start it again next round.
                else if (bp.GetComponent<ActivatableAbilityUnitCommand>() is ActivatableAbilityUnitCommand perRound)
                    p.Excluded = $"spends a {perRound.Type} action every round";
                else if (bp.IsTargeted) p.Excluded = "needs a target";
                else if (ModifierGroups.Contains(bp.Group)) p.Excluded = "a modifier of another action (AA-4)";
                else if (buff == null) p.Excluded = "no buff";
                else if (buff.GetComponent<Kingmaker.UnitLogic.FactLogic.AcrobaticMovement>() != null) p.Excluded = "movement modifier (AA-3)";
                else if (buff.GetComponent<Kingmaker.Designers.Mechanics.Facts.ShareFeaturesWithPet>() != null) p.Excluded = "mounting";
                // ★ v1.0.4: a switch for what another effect brings (a demon's aspects and a skald's teamwork feats while raging).
                if (buff?.GetComponent<BuffExtraEffects>() is BuffExtraEffects extra && extra.ExtraEffectBuff != null &&
                    BuffPartsReader.Read(buff).Parts.Count == 0)
                {
                    p.While = extra.CheckedBuff;
                    buff = extra.ExtraEffectBuff;
                }
                if (buff != null)
                {
                    var forbid = buff.GetComponent<Kingmaker.UnitLogic.FactLogic.ForbidSpellCasting>();
                    if (forbid != null)
                    {
                        p.ForbidsSpells = true;
                        p.ForbidsItems = forbid.ForbidMagicItems;
                        try { p.ForbidIgnore = new BlueprintUnitFactRefs { Feature = forbid.IgnoreFeature }; } catch { }
                    }
                    var areaComponent = buff.GetComponent<Kingmaker.UnitLogic.Buffs.Components.AddAreaEffect>();
                    // ★ v1.0.3 review5 (audit): a buff that only hands others on (the Martyr's songs, Archaeologist's Luck, Aeon's
                    // Bane) counts as those: their area is the toggle's area, the rest help the character itself.
                    var handedOn = new List<AreaGrant>();
                    if (areaComponent == null) ReadHandedOn(buff, handedOn);
                    var area = areaComponent?.AreaEffect ??
                               handedOn.Where(g => g.Guards.Length == 0)
                                       .Select(g => g.Buff.GetComponent<Kingmaker.UnitLogic.Buffs.Components.AddAreaEffect>()?.AreaEffect)
                                       .FirstOrDefault(a => a != null);
                    if (area != null)
                    {
                        p.Area = area;
                        p.Radius = area.Size.Meters;
                        p.AreaAllies = area.CanTargetAllies;
                        p.AreaEnemies = area.CanTargetEnemies;
                        // ★ v1.0.3 review5 (audit): what an enemy suffers on a failed save, and the damage each round, too
                        // (Frightening Tune, Nimbus of Light, a dragon's frightful presence: TacticalEngine.HarmfulAreas.cs).
                        ReadAreaGrants(area, p.Grants, followSaves: true);
                        foreach (var g in p.Grants) g.Buff = CarriedHarm(g.Buff);
                        p.Grants.RemoveAll(g => g.Save != Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown && !HarmfulGrant(g));
                        ReadAreaHits(area, p.Hits);
                        foreach (var g in p.Grants)
                            if (!p.AreaBuffs.Contains(g.Buff)) p.AreaBuffs.Add(g.Buff);
                        if (p.AreaBuffs.Count == 0 && p.Hits.Count == 0 && p.Excluded == null) p.Excluded = "its area applies nothing the AI can read";
                    }
                    else
                    {
                        p.SelfBuff = buff;
                        p.Grants.AddRange(handedOn);
                        p.OnPet = handedOn.Count > 0 && buff.GetComponents<AddFactContextActions>().Any(a =>
                            (a.Activated?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>()).OfType<Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional>()
                                .Any(c => (c.IfFalse?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>()).Any(HelpsPet)));
                        foreach (var g in handedOn)
                            if (!p.AreaBuffs.Contains(g.Buff)) p.AreaBuffs.Add(g.Buff);
                    }
                }
            }
            catch (Exception ex)
            {
                p.Excluded = "unreadable: " + ex.Message;
            }
            ToggleProfiles[bp] = p;
            return p;
        }

        private static bool HelpsPet(Kingmaker.ElementsSystem.GameAction action) =>
            action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionsOnPet ||
            action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRepeatedActions repeat &&
            (repeat.Actions?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>()).Any(HelpsPet);

        /// <summary>The buffs a toggle's own buff gives its bearer: buffs among its facts, and those applied when it starts.</summary>
        private static void ReadHandedOn(BlueprintBuff buff, List<AreaGrant> grants)
        {
            foreach (var facts in buff.GetComponents<Kingmaker.UnitLogic.FactLogic.AddFacts>())
                foreach (var fact in facts.Facts)
                    if (fact is BlueprintBuff given && !grants.Any(g => g.Buff == given))
                        grants.Add(new AreaGrant { Buff = given, Guards = new (ConditionsChecker, bool)[0] });
            foreach (var actions in buff.GetComponents<AddFactContextActions>())
                CollectGrants(actions.Activated?.Actions, new List<(ConditionsChecker, bool)>(), grants, 0, false, Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown);
        }

        /// <summary>
        /// The buffs an area gives (AbilityAreaEffectBuff, or its enter and every-round actions through Conditionals), each
        /// with the conditions it is given under. ★ v0.3.21: shared by toggles and auras on buffs (TacticalEngine.Auras.cs);
        /// <paramref name="followSaves"/>: also the buffs given on a failed save (ContextActionSavingThrow →
        /// ContextActionConditionalSaved.Failed: Archon's Aura), with that save.
        /// </summary>
        private static void ReadAreaGrants(BlueprintAbilityAreaEffect area, List<AreaGrant> grants, bool followSaves)
        {
            foreach (var areaBuff in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff>())
                if (areaBuff.Buff != null)
                    grants.Add(new AreaGrant
                    {
                        Buff = areaBuff.Buff,
                        Guards = areaBuff.Condition?.Conditions?.Length > 0
                            ? new[] { (areaBuff.Condition, true) } : new (ConditionsChecker, bool)[0]
                    });
            // ★ v0.3.19 (class audit B1, F1): an area may give its buff by actions - on entering and every round, behind
            // Conditionals (Inspired Rage: only to allies who accept it; Battle Spirit; the Aeon gazes). Before, those areas
            // were "applies nothing the AI can read" and never offered. UnitExit is not read: it undoes the enter actions.
            foreach (var run in area.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction>())
            {
                CollectGrants(run.UnitEnter?.Actions, new List<(ConditionsChecker, bool)>(), grants, 0, followSaves, Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown);
                CollectGrants(run.Round?.Actions, new List<(ConditionsChecker, bool)>(), grants, 0, followSaves, Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown);
            }
        }

        /// <summary>Buffs applied by an area's actions, through Conditionals; the same buff once per branch path.</summary>
        private static void CollectGrants(Kingmaker.ElementsSystem.GameAction[] actions, List<(ConditionsChecker, bool)> guards,
                                          List<AreaGrant> grants, int depth, bool followSaves,
                                          Kingmaker.EntitySystem.Stats.SavingThrowType save,
                                          Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow saveAction = null)
        {
            if (actions == null || depth > 4) return;
            foreach (var action in actions)
            {
                switch (action)
                {
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply when apply.Buff != null && !apply.ToCaster:
                        // ★ v0.3.30 (competence): equal depth does not mean the same path. Keep opposite branches,
                        // distinct checkers and save wrappers; only repeated identical enter/round paths collapse.
                        // ★ v0.3.30 competence2 (PR #20 review): "identical" is the same checker object, so only unguarded
                        // copies collapse - loaded UnitEnter and Round lists never share one (Inspired Rage, Judgement
                        // aura: two paths). Consumers take distinct buffs and the largest weight, so nothing counts twice;
                        // the cost is one more condition check per recipient for such areas.
                        if (!grants.Any(g => SameGrantPath(g, apply.Buff, guards, save, saveAction)))
                            grants.Add(new AreaGrant { Buff = apply.Buff, Guards = guards.ToArray(), Save = save, SaveAction = saveAction });
                        break;
                    case Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional:
                        CollectGrants(conditional.IfTrue?.Actions, new List<(ConditionsChecker, bool)>(guards) { (conditional.ConditionsChecker, true) }, grants, depth + 1, followSaves, save, saveAction);
                        CollectGrants(conditional.IfFalse?.Actions, new List<(ConditionsChecker, bool)>(guards) { (conditional.ConditionsChecker, false) }, grants, depth + 1, followSaves, save, saveAction);
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow saving when followSaves:
                        CollectGrants(saving.Actions?.Actions, guards, grants, depth + 1, followSaves, saving.Type, saving);
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved saved when followSaves:
                        CollectGrants(saved.Failed?.Actions, guards, grants, depth + 1, followSaves, save, saveAction);
                        break;
                }
            }
        }

        private static bool SameGrantPath(AreaGrant grant, BlueprintBuff buff, List<(ConditionsChecker Checker, bool Branch)> guards,
                                          Kingmaker.EntitySystem.Stats.SavingThrowType save,
                                          Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow saveAction)
        {
            if (grant.Buff != buff || grant.Save != save || !ReferenceEquals(grant.SaveAction, saveAction) ||
                grant.Guards.Length != guards.Count) return false;
            for (int i = 0; i < guards.Count; i++)
                if (!ReferenceEquals(grant.Guards[i].Checker, guards[i].Checker) || grant.Guards[i].Branch != guards[i].Branch)
                    return false;
            return true;
        }

        /// <summary>
        /// ★ v0.3.19 (class audit B1, F3): does <paramref name="grant"/> reach <paramref name="unit"/>? 1 yes, 0 no, 0.5 when a
        /// condition cannot be evaluated here. The game's own condition check under the performer's context: an ally who
        /// declined Inspired Rage (its acceptance toggle off) does not count - the AI reasons from that choice, never
        /// switches it.
        /// </summary>
        private static float GrantReaches(AreaGrant grant, Kingmaker.UnitLogic.Mechanics.MechanicsContext context, UnitEntityData unit) =>
            Reaches(grant.Guards, context, unit);

        private static float Reaches((ConditionsChecker Checker, bool Branch)[] guards, Kingmaker.UnitLogic.Mechanics.MechanicsContext context, UnitEntityData unit)
        {
            bool unknown = false;
            foreach (var (checker, branch) in guards)
            {
                bool? result = AbilityProfile.CheckSafe(checker, context, unit);
                if (!result.HasValue) { unknown = true; continue; }
                if (result.Value != branch) return 0f;
            }
            return unknown ? 0.5f : 1f;
        }

        /// <summary>What a toggle's area gives, for the coverage report ("" when it is not an area).</summary>
        internal static string ToggleReading(ActivatableAbility toggle)
        {
            if (toggle?.Blueprint == null) return "";
            var p = ProfileOf(toggle.Blueprint);
            if (p.Area == null || p.Grants.Count == 0) return "";
            return $" (area {p.Radius:0.#} m gives " +
                   string.Join(", ", p.Grants.Select(g => g.Buff.name + (g.Guards.Length > 0
                       ? " if " + string.Join("+", g.Guards.SelectMany(x => (x.Checker?.Conditions ?? new Condition[0]).Select(c => (x.Branch ? "" : "not ") + c.GetType().Name.Replace("ContextCondition", ""))))
                       : "")).Distinct()) + ")";   // ★ v0.3.30 competence2: enter and round paths read alike once
        }

        /// <summary>
        /// Why the AI does not start this toggle by itself (null: it may). For the coverage report and the candidates.
        /// </summary>
        internal static string ToggleExclusion(UnitEntityData unit, ActivatableAbility toggle)
        {
            if (toggle?.Blueprint == null) return "no blueprint";
            if (!(ModSettings.Instance?.AiManagesToggles ?? true)) return "switched off in the settings";
            if (toggle.Blueprint.HiddenInUI && !(toggle.Blueprint.ActivateImmediately && IsShownChoice(unit, toggle))) return "hidden";
            return ProfileOf(toggle.Blueprint).Excluded;
        }

        private static ActionSlot ToggleSlot(ActivatableAbility toggle)
        {
            if (!toggle.Blueprint.ActivateWithUnitCommand) return ActionSlot.Free;   // ★ v1.0.3: started at once
            switch (UnitActivateAbility.GetCommandType(toggle))
            {
                case UnitCommand.CommandType.Free: return ActionSlot.Free;
                case UnitCommand.CommandType.Swift: return ActionSlot.Swift;
                case UnitCommand.CommandType.Move: return ActionSlot.Move;
                default: return ActionSlot.Standard;
            }
        }

        /// <summary>Allies (or enemies) the toggle's area covers around the unit now.</summary>
        private static List<UnitEntityData> ToggleRecipients(TacticalContext ctx, ToggleProfile p, bool enemies)
        {
            var units = enemies ? ctx.Enemies : ctx.Allies;
            if (p.Area == null)
            {
                if (enemies) return new List<UnitEntityData>();
                var pet = p.OnPet ? ctx.Unit.GetPet(Kingmaker.Enums.PetType.AnimalCompanion) : null;
                return pet?.Descriptor?.State != null && !pet.Descriptor.State.IsDead
                    ? new List<UnitEntityData> { ctx.Unit, pet } : new List<UnitEntityData> { ctx.Unit };
            }
            if (enemies ? !p.AreaEnemies : !p.AreaAllies) return new List<UnitEntityData>();
            return UnitsAround(units, ctx.Unit.Position, p.Radius);
        }

        private static readonly FieldInfo ToggleCostIncreases = HarmonyLib.AccessTools.Field(typeof(ActivatableAbilityResourceLogic), "m_ResourceCostIncreasingFacts");
        private static readonly FieldInfo ToggleCostDecreases = HarmonyLib.AccessTools.Field(typeof(ActivatableAbilityResourceLogic), "m_ResourceCostDecreasingFacts");
        private static readonly FieldInfo ToggleUsesFreeList = HarmonyLib.AccessTools.Field(typeof(ActivatableAbilityResourceLogic), "m_UseListForFreeBlueprints");
        private static readonly FieldInfo ToggleFreeList = HarmonyLib.AccessTools.Field(typeof(ActivatableAbilityResourceLogic), "m_FreeBlueprints");

        // Read native fields and current owned facts, never call SpendResource/CalcResourceCost or initialize runtime data.
        private static bool TryToggleUnitCost(ActivatableAbilityResourceLogic logic, Func<BlueprintUnitFact, bool> owns,
                                             bool tttCustom, out int cost)
        {
            cost = 0;
            if (logic?.GetType() != typeof(ActivatableAbilityResourceLogic) || ToggleUsesFreeList == null || ToggleFreeList == null ||
                ToggleCostIncreases == null || ToggleCostDecreases == null) return false;
            if (tttCustom)
            {
                // The installed TTT prefix uses only FreeBlueprint and the packed low byte, ignoring native modifiers/list.
                cost = logic.FreeBlueprint != null && owns(logic.FreeBlueprint) ? 0 : (int)logic.SpendType & 255;
                return true;
            }
            bool free = (bool)ToggleUsesFreeList.GetValue(logic)
                ? ((BlueprintUnitFactReference[])ToggleFreeList.GetValue(logic) ?? Array.Empty<BlueprintUnitFactReference>()).Any(f => f?.Get() != null && owns(f.Get()))
                : logic.FreeBlueprint != null && owns(logic.FreeBlueprint);
            if (free) return true;
            var up = ToggleCostIncreases.GetValue(logic) as IEnumerable<BlueprintUnitFactReference>;
            var down = ToggleCostDecreases.GetValue(logic) as IEnumerable<BlueprintUnitFactReference>;
            if (up == null || down == null) return false;
            cost = Math.Max(0, 1 + up.Count(f => f?.Get() != null && owns(f.Get())) - down.Count(f => f?.Get() != null && owns(f.Get())));
            return true;
        }

        // Exact installed Core contract. Unknown patches keep the existing fallback instead of guessing their prices.
        private const string ToggleSpendCallback = "Kingmaker.UnitLogic.ActivatableAbilities.IActivatableAbilitySpendResourceLogic.";
        private static readonly MethodInfo[] ToggleSpendMethods = new[]
        {
            "SpendResource", "CalcResourceCost", ToggleSpendCallback + "OnAbilityTurnOn", ToggleSpendCallback + "OnStart", ToggleSpendCallback + "OnNewRound"
        }.Select(name => HarmonyLib.AccessTools.Method(typeof(ActivatableAbilityResourceLogic), name)).ToArray();
        private static readonly Guid InspectedTttSpendModule = new Guid("d9431269-f4c0-4ac3-8774-fe50b9c36ad9");   // 0.7.17; the earlier one too (IsInspectedCore)
        private static readonly Guid InspectedPsionicsSpendModule = new Guid("0501ad1b-c557-4744-a473-b00b015a2fde");
        private sealed class ToggleSpendPatchContract
        {
            public readonly bool Known, Ttt;
            public readonly FieldInfo PsionicCosts;
            public readonly ToggleSpendOverride SpendOverride;
            public readonly string Unknown;
            public ToggleSpendPatchContract()
            {
                Known = ReadToggleSpendPatches(out bool ttt, out var costs, out var spendOverride, out string unknown);
                Ttt = ttt; PsionicCosts = costs; SpendOverride = spendOverride; Unknown = unknown;
            }
        }
        private static readonly ConditionalWeakTable<TacticalContext, ToggleSpendPatchContract> ToggleSpendContracts =
            new ConditionalWeakTable<TacticalContext, ToggleSpendPatchContract>();
        // Harmony 2.2.2 deserializes patch metadata on GetPatchInfo. Share one inspection within this decision,
        // but read it again for a new context. Facts, pool amounts and renewal data are never retained here.
        private static ToggleSpendPatchContract ToggleSpendContractFor(TacticalContext ctx) =>
            ToggleSpendContracts.GetValue(ctx, _ => new ToggleSpendPatchContract());

        private static bool KnownToggleSpendPatches(out bool ttt)
            => ReadToggleSpendPatches(out ttt, out _, out _, out _);

        private static bool ReadToggleSpendPatches(out bool ttt, out FieldInfo psionicCosts, out ToggleSpendOverride spendOverride, out string unknown)
        {
            ttt = false;
            psionicCosts = null;
            spendOverride = null;
            unknown = null;
            bool prefix = false, postfix = false;
            foreach (var method in ToggleSpendMethods)
            {
                if (method == null) { unknown = "native spend binding unavailable"; return false; }
                var patches = HarmonyLib.Harmony.GetPatchInfo(method);
                if (patches == null) continue;
                if (patches.Transpilers.Count > 0 || patches.Finalizers.Count > 0)
                { unknown = method.Name + " transpiler/finalizer"; return false; }
                foreach (var patch in patches.Prefixes.Concat(patches.Postfixes))
                {
                    var m = patch.PatchMethod;
                    bool isPrefix = patches.Prefixes.Contains(patch);
                    if (method.Name == "SpendResource" && isPrefix && m?.DeclaringType?.FullName ==
                        "ToyBox.BagOfPatches.Infinites+ActivatableAbilityResourceLogic_SpendResource_Patch")
                    {
                        var inspected = ToggleSpendOverride.Read(m);
                        if (inspected == null) { unknown = "ToyBox spend predicate differs from inspected contract"; return false; }
                        spendOverride = inspected;
                        continue;
                    }
                    // Psionics 0.2.3 overrides cost only for GUIDs in this live map. Its static constructor makes
                    // empty BCL collections only; no blueprint initializer or patch method is called by this reader.
                    if (method.Name == "CalcResourceCost" && !isPrefix && m?.Name == "CalcResourceCost_Postfix" &&
                        m.DeclaringType?.FullName == "Psionics.HarmonyPatches.MindBladeEnchantPoolPatch")
                    {
                        if (m.Module.ModuleVersionId != InspectedPsionicsSpendModule)
                        {
                            NoteToggleMvidMismatch("Psionics", m, InspectedPsionicsSpendModule);
                            unknown = $"Psionics spend patch module {m.Module.ModuleVersionId}";
                            return false;
                        }
                        psionicCosts = HarmonyLib.AccessTools.Field(m.DeclaringType.Assembly.GetType("Psionics.Shared.Mechanics.MindBladeEnchantments"), "AbilityToggleCosts");
                        if (psionicCosts?.IsStatic != true || !psionicCosts.IsInitOnly || psionicCosts.FieldType != typeof(Dictionary<string, int>))
                        { unknown = "Psionics cost-map binding unavailable"; return false; }
                        continue;
                    }
                    if (method.Name != "SpendResource" || m?.DeclaringType?.FullName !=
                        "TabletopTweaks.Core.MechanicsChanges.ActivatableAbilitySpendLogic+ActivatableAbilityResourceLogic_SpendResource_PerfectCritical_Patch" ||
                        !ModdedBurnProperties.IsInspectedCore(m.Module.ModuleVersionId))
                    {
                        if (method.Name == "SpendResource" && m?.DeclaringType?.FullName ==
                            "TabletopTweaks.Core.MechanicsChanges.ActivatableAbilitySpendLogic+ActivatableAbilityResourceLogic_SpendResource_PerfectCritical_Patch")
                            NoteToggleMvidMismatch("TabletopTweaks-Core", m, InspectedTttSpendModule);
                        unknown = $"{method.Name}: {m?.DeclaringType?.FullName}.{m?.Name} module {m?.Module.ModuleVersionId}";
                        return false;
                    }
                    if (isPrefix && m.Name == "Prefix") prefix = true;
                    else if (!isPrefix && m.Name == "Postfix") postfix = true;
                    else { unknown = "TTT spend patch kind mismatch"; return false; }
                }
            }
            if (prefix != postfix) { unknown = "incomplete TTT spend patch pair"; return false; }
            ttt = prefix && postfix;
            return true;
        }

        private static readonly HashSet<string> s_ToggleMvidNotices = new HashSet<string>(StringComparer.Ordinal);

        // ★ v0.5.0 audit (MOD-02): keep fail-closed single-version MVID pins intact while reporting updated mod DLLs once per session.
        private static void NoteToggleMvidMismatch(string modLabel, System.Reflection.MethodBase method, Guid expected)
        {
            if (method == null) return;
            string key = $"{modLabel}|{method.DeclaringType?.FullName}.{method.Name}|{method.Module.ModuleVersionId}";
            if (s_ToggleMvidNotices.Count < 32 && s_ToggleMvidNotices.Add(key))
                Main.Log($"[Interop] {modLabel} spend patch '{method.DeclaringType?.FullName}.{method.Name}' has module MVID " +
                         $"{method.Module.ModuleVersionId} (expected {expected}); staying fail-closed on toggle spend pricing until that version is verified");
        }

        private static bool NativeToggleCostUnchanged(ToggleSpendPatchContract contract, BlueprintActivatableAbility blueprint, out string note)
        {
            note = null;
            if (contract.PsionicCosts == null) return true;
            // Contents can change independently of Harmony metadata. Read the map for this quote, not into the
            // decision snapshot. Mapped Mind Blade enchantments keep their existing event/pool fallback.
            var costs = contract.PsionicCosts.GetValue(null) as Dictionary<string, int>;
            if (costs == null) { note = "Psionics cost-map unavailable"; return false; }
            if (!costs.ContainsKey(blueprint.AssetGuid.ToString())) return true;
            note = "Psionics Mind Blade enchantment cost";
            return false;
        }

        private static readonly HashSet<string> ToggleActivationPassives = new HashSet<string>
        {
            "AddContextStatBonus", "AddDamageResistancePhysical", "AddMechanicsFeature", "AddOutgoingPhysicalDamageProperty",
            "ConcentrationBonus", "ContextRankConfig", "CriticalConfirmationACBonus", "CriticalConfirmationBonus",
            "ResistEnergyContext", "SavingThrowBonusAgainstDescriptor", "SpellDescriptorComponent", "SpellPenetrationBonus"
        };

        /// <summary>Bounded activation-only resource actions, including the shared once-per-fight Judgment watcher.</summary>
        private static bool TryToggleActivationCost(BlueprintBuff buff, BlueprintAbilityResource resource,
            Func<BlueprintUnitFact, bool> owns, out int cost, out bool grantsJudgmentSwitch)
        {
            cost = 0;
            grantsJudgmentSwitch = false;
            var path = new HashSet<BlueprintBuff>();
            var added = new HashSet<BlueprintUnitFact>();
            var possible = new HashSet<BlueprintUnitFact>();
            bool Has(BlueprintUnitFact fact) => fact != null && (added.Contains(fact) || owns(fact));
            int total = 0;
            bool judgmentSwitch = false;
            bool InertBuff(BlueprintBuff current, int depth)
            {
                if (current == null || depth > 4) return false;
                possible.Add(current);
                foreach (var own in current.ComponentsArray)
                {
                    var component = Analysis.StockComponents.Of(own);
                    if (component == null || component.GetType().Assembly != typeof(BlueprintBuff).Assembly) return false;
                    if (component is AddFactContextActions actions)
                    {
                        if (!Inert(actions.Activated?.Actions, depth + 1) || !Inert(actions.NewRound?.Actions, depth + 1) ||
                            !Inert(actions.Deactivated?.Actions, depth + 1)) return false;
                    }
                    else if (!ToggleActivationPassives.Contains(component.GetType().Name)) return false;
                }
                return true;
            }
            bool Inert(GameAction[] actions, int depth)
            {
                if (depth > 4) return false;
                foreach (var action in actions ?? Array.Empty<GameAction>())
                {
                    if (action == null || action.GetType().Assembly != typeof(BlueprintBuff).Assembly) return false;
                    if (action is ContextActionSpawnFx || action is ContextActionHealTarget || action is ContextActionChangeSharedValue) continue;
                    if (action is ContextActionApplyBuff apply) { if (!InertBuff(apply.Buff, depth + 1)) return false; }
                    else if (action is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional c)
                    { if (!Inert(c.IfTrue?.Actions, depth + 1) || !Inert(c.IfFalse?.Actions, depth + 1)) return false; }
                    else return false;
                }
                return true;
            }
            bool Visit(BlueprintBuff current, int depth, bool stable)
            {
                if (current == null || depth > 4 || !path.Add(current)) return false;
                if (current.Stacking == StackingType.Ignore && Has(current)) { path.Remove(current); return true; }
                added.Add(current); // Native Activated actions run after the buff has joined the owner's facts.
                foreach (var own in current.ComponentsArray)
                {
                    var component = Analysis.StockComponents.Of(own);
                    if (component == null || component.GetType().Assembly != typeof(BlueprintBuff).Assembly) return false;
                    if (component is AddFactContextActions actions)
                    {
                        if (!Inert(actions.NewRound?.Actions, depth) || !Inert(actions.Deactivated?.Actions, depth) ||
                            !Actions(actions.Activated?.Actions, depth, stable)) return false;
                    }
                    else if (component is Kingmaker.Designers.Mechanics.Facts.CombatStateTrigger combat)
                    {
                        if (combat.CombatStartActions?.Actions?.Length > 0) return false;
                    }
                    else if (component is AddMechanicsFeature mechanics && stable &&
                             mechanics.Feature == AddMechanicsFeature.MechanicsFeatureType.JudgmentSwitch)
                        judgmentSwitch = true;
                    else if (!ToggleActivationPassives.Contains(component.GetType().Name)) return false;
                }
                path.Remove(current);
                return true;
            }
            bool Actions(GameAction[] actions, int depth, bool stable)
            {
                if (depth > 4) return false;
                foreach (var action in actions ?? Array.Empty<GameAction>())
                {
                    if (action == null || action.GetType().Assembly != typeof(BlueprintBuff).Assembly) return false;
                    if (action is ContextSpendResource spend)
                    {
                        if (spend.Resource != resource || spend.ContextValueSpendure) return false;
                        total++; // ContextValueSpendure=false spends exactly one, not Value.Value (often zero).
                    }
                    else if (action is ContextActionApplyBuff apply)
                    {
                        if (!Visit(apply.Buff, depth + 1, stable && (apply.Permanent || apply.SameDuration))) return false;
                    }
                    else if (action is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional)
                    {
                        var checker = conditional.ConditionsChecker;
                        if (checker == null || checker.Operation != Operation.And && checker.Operation != Operation.Or) return false;
                        bool result = checker.Operation == Operation.And;
                        bool known = true;
                        foreach (var condition in checker.Conditions ?? Array.Empty<Condition>())
                        {
                            if (!(condition is ContextConditionCasterHasFact fact) || condition.GetType() != typeof(ContextConditionCasterHasFact) || fact.Fact == null) { known = false; break; }
                            if (possible.Contains(fact.Fact) && !Has(fact.Fact)) return false;
                            bool matches = Has(fact.Fact) != fact.Not;
                            result = checker.Operation == Operation.And ? result && matches : result || matches;
                        }
                        // Smiting Judgment's rank guards add cost-neutral child buffs after its watcher. An unknown
                        // guard is harmless only when both full branches are resource-inert. Possible added facts stay
                        // uncertain if a later cost guard inspects them; never merge unequal resource branches.
                        if (!known)
                        {
                            if (!Inert(conditional.IfTrue?.Actions, depth) || !Inert(conditional.IfFalse?.Actions, depth)) return false;
                            continue;
                        }
                        if (!Actions(result ? conditional.IfTrue?.Actions : conditional.IfFalse?.Actions, depth + 1, stable)) return false;
                    }
                    else if (!(action is ContextActionSpawnFx) && !(action is ContextActionChangeSharedValue) && !(action is ContextActionHealTarget)) return false;
                }
                return true;
            }
            bool ok = Visit(buff, 0, true);
            cost = total;
            grantsJudgmentSwitch = ok && judgmentSwitch;
            return ok;
        }

        private static bool TryToggleSpendWindow(TacticalContext ctx, ActivatableAbility toggle,
            out ValueModel.ToggleSpendWindow window, out string note) =>
            TryToggleSpendWindow(ctx, toggle, out window, out note, out _);

        /// <summary>★ v0.9.0 M4.1: what a priced toggle pays: its cadence, the resource left and the cost of one payment.</summary>
        private readonly struct ToggleSpendFacts
        {
            internal readonly ValueModel.ToggleSpendCadence Cadence;
            internal readonly int Quantity, Cost;
            internal ToggleSpendFacts(ValueModel.ToggleSpendCadence cadence, int quantity, int cost)
            { Cadence = cadence; Quantity = quantity; Cost = cost; }
        }

        private static bool TryToggleSpendWindow(TacticalContext ctx, ActivatableAbility toggle,
            out ValueModel.ToggleSpendWindow window, out string note, out ToggleSpendFacts facts)
        {
            window = default;
            note = "";
            facts = default;
            try
            {
                if (toggle.SourceItem != null) { note = "item-charge fallback"; return false; }
                if (toggle.Blueprint.DeactivateAfterFirstRound) { note = "first-round expiry fallback"; return false; }
                var all = toggle.Blueprint.ComponentsArray.OfType<IActivatableAbilitySpendResourceLogic>().ToArray();
                if (all.Length == 0)
                {
                    window = ValueModel.ToggleResourceWindow(ValueModel.ToggleSpendCadence.Free, 0, 0, toggle.IsStarted, ctx.ExpectedRounds);
                    return true;
                }
                if (all.Length != 1 || !(all[0] is ActivatableAbilityResourceLogic logic))
                { note = $"multiple/custom spend fallback ({all.Length} components)"; return false; }
                var contract = ToggleSpendContractFor(ctx);
                if (!contract.Known) { note = "unrecognized spend patch fallback (" + contract.Unknown + ")"; return false; }
                if (!NativeToggleCostUnchanged(contract, toggle.Blueprint, out string scopeNote))
                { note = scopeNote + " fallback"; return false; }
                bool ttt = contract.Ttt;
                var resource = logic.RequiredResource;
                if (resource == null) { note = "missing resource fallback"; return false; }
                int raw = (int)logic.SpendType;
                bool packedCrit = ttt && (raw & ~255) == 65536 && (raw & 255) > 0;
                if (!TryToggleUnitCost(logic, f => toggle.Owner.HasFact(f), packedCrit, out int cost))
                { note = "unread cost fallback"; return false; }
                ValueModel.ToggleSpendCadence cadence;
                bool judgmentSwitch = toggle.Owner.State.Features.JudgmentSwitch;
                switch (logic.SpendType)
                {
                    case ActivatableAbilityResourceLogic.ResourceSpendType.Start:
                    case ActivatableAbilityResourceLogic.ResourceSpendType.TurnOn: cadence = ValueModel.ToggleSpendCadence.Activation; break;
                    case ActivatableAbilityResourceLogic.ResourceSpendType.NewRound: cadence = ValueModel.ToggleSpendCadence.Round; break;
                    case ActivatableAbilityResourceLogic.ResourceSpendType.OncePerMinute: cadence = ValueModel.ToggleSpendCadence.Minute; break;
                    case ActivatableAbilityResourceLogic.ResourceSpendType.OncePerTenMinutes: cadence = ValueModel.ToggleSpendCadence.TenMinutes; break;
                    case ActivatableAbilityResourceLogic.ResourceSpendType.OncePerHour: cadence = ValueModel.ToggleSpendCadence.Hour; break;
                    case ActivatableAbilityResourceLogic.ResourceSpendType.Judgment:
                        cadence = ValueModel.ToggleSpendCadence.ExternalActivation;
                        if (!toggle.IsStarted)
                        {
                            if (!TryToggleActivationCost(toggle.Blueprint.Buff, resource, f => toggle.Owner.HasFact(f), out cost, out bool addsSwitch))
                            { note = "external activation cost fallback"; return false; }
                            judgmentSwitch |= addsSwitch;
                        }
                        break;
                    default:
                        // Attack/Hit/Crit modes in the supplied class/mythic corpus are not command-activated; keep that
                        // admission boundary. Their event rate (and other manual spend logic) is not a round drain.
                        note = packedCrit ? $"TTT {cost}/crit; event fallback" : "event/manual spend fallback";
                        return false;
                }
                // This hook cancels ActivatableAbilityResourceLogic.SpendResource only. Judgment's independently read
                // activation actions spend through another native API and retain their own price.
                if (cost > 0 && cadence != ValueModel.ToggleSpendCadence.ExternalActivation && contract.SpendOverride != null)
                {
                    if (!contract.SpendOverride.TryRead(out bool skipsSpend))
                    { note = "unread ToyBox spend switch fallback"; return false; }
                    if (skipsSpend) cost = 0;
                }
                int counter = 0;
                bool timed = cadence == ValueModel.ToggleSpendCadence.Minute || cadence == ValueModel.ToggleSpendCadence.TenMinutes || cadence == ValueModel.ToggleSpendCadence.Hour;
                if (toggle.IsStarted && timed && cost > 0)
                {
                    var pairs = toggle.SelectComponentsWithRuntime<ActivatableAbilityResourceLogic>().Where(p => p.Component == logic).ToArray();
                    if (pairs.Length != 1 || pairs[0].Runtime == null ||
                        !pairs[0].Runtime.TryGetData<ActivatableAbilityResourceLogic.ComponentData>(out var data) || data.RoundsToSpendingCounter <= 0)
                    { note = "unread renewal timer fallback"; return false; }
                    counter = data.RoundsToSpendingCounter;
                }
                int quantity = toggle.Owner.Resources.GetResourceAmount(resource);
                window = ValueModel.ToggleResourceWindow(cadence, quantity, cost, toggle.IsStarted, ctx.ExpectedRounds,
                    toggle.TimeToNextRound, counter, ttt && cadence == ValueModel.ToggleSpendCadence.Activation);
                // Native OnAttack/OnHit/OnCrit can stop any DeactivateImmediately toggle once IsAvailable fails,
                // even a paid timed mode. Its last paid block then depends on future actions, not just its timer.
                // Keep the old fallback at that boundary; do not advertise a whole minute with an empty pool.
                bool needsPositivePool = logic.SpendType != ActivatableAbilityResourceLogic.ResourceSpendType.Judgment || !judgmentSwitch;
                if (ValueModel.ToggleEventLifetimeUnknown(toggle.Blueprint.DeactivateImmediately, quantity, cost, window, needsPositivePool))
                { note = "depleted-pool event lifetime fallback"; return false; }
                note = $"{quantity} units left, {cost}/{cadence}, start {window.StartCost}, upcoming {window.ContinueCost}";
                facts = new ToggleSpendFacts(cadence, quantity, cost);
                return true;
            }
            catch { note = "unread spend fallback"; return false; }
        }

        /// <summary>
        /// The toggle's worth if switched on now (damage-equivalent points), and a short note for the label. 0 when it
        /// gives nothing (every recipient already has its buff, nobody in range, or what it forbids is worth more).
        /// ★ v0.3.19 (class audit B1, F2): each recipient's share is the test11 appraisal (AppraiseToggleBuffs: its own
        /// attacks, what comes at it, the stacking increment, ranks with the performer's numbers) over the rounds the
        /// resource and the fight last - the same scale as a spell buff. Effects with no readable part keep the old
        /// formula, at 60 % when the toggle takes a main action (as unread spell buffs). <paramref name="helpfulOnly"/>:
        /// it only helps allies (a buff for the restraint rule).
        /// </summary>
        private static float ToggleValue(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p, List<Candidate> others,
                                         out string note, out bool helpfulOnly)
        {
            note = "";
            helpfulOnly = false;
            var unit = ctx.Unit;
            int level = Math.Max(1, unit.Descriptor?.Progression?.CharacterLevel ?? 1);
            // A toggle has no spell level: worth per round like a spell of half the character's level (unread effects).
            float perRound = ValueModel.BuffPerRound(Math.Max(1, level / 2));
            bool priced = TryToggleSpendWindow(ctx, toggle, out var spending, out string spendNote);
            if (priced && spending.Rounds <= 0f) { note = spendNote; return 0f; }
            int? resource = null;
            if (!priced) { try { resource = toggle.ResourceCount; } catch { } }
            float rounds = priced ? Math.Min(spending.Rounds, ValueModel.Horizon(ctx.ExpectedRounds, 3f))
                : ValueModel.Horizon(resource.HasValue ? Math.Min(ctx.ExpectedRounds, resource.Value) : ctx.ExpectedRounds, 3f);
            // The appraisal's window: the rounds the resource lasts, at most the rest of the fight (ValueModel.UsefulRounds).
            float usefulRounds = priced ? spending.Rounds
                : ValueModel.UsefulRounds(resource.HasValue ? resource.Value : -1f, ctx.ExpectedRounds, ctx.ExpectedRounds);
            bool mainSlot = ToggleSlot(toggle) != ActionSlot.Free && ToggleSlot(toggle) != ActionSlot.Swift;
            string key = $"tgl:{toggle.Blueprint.AssetGuid}";

            Kingmaker.UnitLogic.Mechanics.MechanicsContext toggleCtx = null;
            try
            {
                toggleCtx = new Kingmaker.UnitLogic.Mechanics.MechanicsContext(unit, unit.Descriptor, (BlueprintScriptableObject)p.SelfBuff ?? toggle.Blueprint.Buff);
                toggleCtx.RecalculateRanks();
            }
            catch { }

            // AddAreaEffect -> AreaEffectsController.Spawn clones the self-buff context for the area. Its grants then
            // inherit that area's descriptor and school. A toggle's own buff has no parent; do not add its metadata twice.
            var grantDescriptor = p.Area != null ? BuffSuppression.ContextDescriptor(p.Area,
                toggleCtx?.SpellDescriptor ?? Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None)
                : Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
            var grantSchool = p.Area != null ? BuffSuppression.ContextSchool(p.Area,
                toggleCtx?.SpellSchool ?? Kingmaker.Blueprints.Classes.Spells.SpellSchool.None)
                : Kingmaker.Blueprints.Classes.Spells.SpellSchool.None;

            float modelled = 0f, legacy = 0f;
            int helped = 0;
            var details = new List<string>();
            // ★ v0.9.0 M4.1: a lingering song about to run out: what it still gives counts as gone (started again now).
            bool lingerDue = !toggle.IsStarted && LingerRestartDue(unit, toggle);
            bool asAbsent = s_ToggleAsAbsent == toggle;   // ★ v1.0.4: a choice that is on, weighed against another
            bool Holds(UnitEntityData holder, BlueprintBuff buff) =>
                !asAbsent && holder.Buffs.HasFact(buff) && !(lingerDue && GrantEndsWithLinger(holder, buff, unit, toggle));
            foreach (var ally in ToggleRecipients(ctx, p, enemies: false))
            {
                // What reaches this ally: a self buff, or the area's grants whose conditions hold for it.
                var reaching = new List<(BlueprintBuff Buff, float Weight, AreaGrant Grant)>();
                if (p.Area == null)
                {
                    if (ally == unit) reaching.Add((p.SelfBuff, 1f, null));
                    // What it hands on behind conditions, only when they surely hold (a rage stance while raging); what it
                    // hands on without any is read as part of the buff itself (BuffPartsReader).
                    foreach (var grant in p.Grants)
                        // ★ v1.0.4: what the bearer does not get goes to its animal companion (HelpsPet).
                        if (grant.Guards.Length > 0 && (ally == unit ? GrantReaches(grant, toggleCtx, unit) >= 1f
                                                                     : GrantReaches(grant, toggleCtx, unit) <= 0f)) reaching.Add((grant.Buff, 1f, null));
                }
                else
                    foreach (var grant in p.Grants)
                    {
                        float w = GrantReaches(grant, toggleCtx, ally);
                        if (w > 0f) reaching.Add((grant.Buff, w, grant));
                    }
                // ★ v0.3.21 (audit review): harmful by what it does too (AbilityProfile.IsHarmfulBuff), not only the flag.
                var useful = reaching.Where(r => r.Buff != null && (s_ToggleNet || !AbilityProfile.IsHarmfulBuff(r.Buff)) && !Holds(ally, r.Buff) &&
                                                 (asAbsent || BuffStackingAnalyzer.Analyze(r.Buff, ally).IsEffective) &&
                                                 // ★ suppressed buffs (slice C1): a grant the bearer's form suppresses does nothing.
                                                 !BuffSuppression.OnArrival(r.Buff, ally, grantDescriptor, grantSchool)).ToList();
                if (useful.Count == 0) continue;
                float weight = useful.Max(r => r.Weight);
                BuffAppraisal appraisal;
                var without = s_AppraiseWithout;
                if (asAbsent) s_AppraiseWithout = useful.Select(r => HeldFact(ally, r.Buff)).FirstOrDefault(f => f != null);
                try
                {
                    appraisal = toggleCtx != null
                        ? AppraiseToggleBuffs(ctx, toggleCtx, key, useful.Select(r => r.Buff).Distinct().ToList(), ally, usefulRounds)
                        : new BuffAppraisal();
                }
                finally { s_AppraiseWithout = without; }
                // ★ v1.0.6 review2: "Do not buff allies": a song or an aura counts for what it gives its performer. What a
                // stance hands to the character's own animal companion (OnPet) is part of the stance.
                bool withheld = p.Area != null && !MayBuff(ctx.Settings, unit, ally);
                if (withheld && !(appraisal.Modelled && appraisal.Value < 0f)) continue;
                if (appraisal.Modelled)
                {
                    // ★ v0.3.70 P2 (author-approved): a summon AI Control drives declines an effect it loses by (its own
                    // acceptance toggle, TacticalEngine.AcceptSwitch.cs): its share is nothing rather than a loss.
                    // ★ v0.3.70 features review (author-approved): a companion AI Control decides for, too.
                    if (appraisal.Value < 0f && p.Area != null &&
                        DrivenAllyDeclines(ally, useful.Where(r => r.Grant != null).Select(r => r.Grant)))
                    {
                        if (details.Count < 6) details.Add($"{ally.CharacterName} declines it ({appraisal.Value * weight:0.#}: {appraisal.Detail})");
                        continue;
                    }
                    modelled += appraisal.Value * weight;
                    if (appraisal.Value > 0f) helped++;
                    // ★ v0.3.70 playtest: a recipient it costs is named too (its spells stopped), beyond the first three.
                    if (details.Count < 3 || appraisal.Value < 0f && details.Count < 6)
                        details.Add($"{ally.CharacterName} {appraisal.Value * weight:0.#} ({appraisal.Detail})");
                    continue;
                }
                float best = 0f;
                foreach (var r in useful)
                {
                    var analysis = BuffEffectAnalyzer.Analyze(r.Buff);
                    float q = analysis.Recognized ? analysis.CombatValue
                        : analysis.OnlyUnrecognized && !AbilityProfile.HasHarmfulFactActions(r.Buff) ? 0.3f : 0f;
                    best = Math.Max(best, q * r.Weight);
                }
                if (best <= 0f) continue;
                bool fighting = (ally.CombatState?.IsEngaged ?? false) || ally == unit;
                legacy += perRound * rounds * best * (fighting ? 1f : 0.6f) * (IsSummon(ally) ? ValueModel.SummonFactor : 1f) *
                          RoleWeight(ctx, ally == unit ? RoleCategory.SelfBuff : RoleCategory.AllyBuff);
                helped++;
                if (details.Count < 3) details.Add($"{ally.CharacterName}: effect not read (quality {best:0.##})");
            }
            // ★ v1.0.3: a toggle started without a command is switched for what was read, never for a guess.
            if (p.Instant != InstantKind.None) legacy = 0f;
            // The appraisal and recipient loop already carry SelfBuff/AllyBuff role weights; main actions keep 0.6x restraint.
            legacy *= (mainSlot ? 0.6f : 1f);
            float value = modelled + legacy;
            // A harmful area on enemies: what its buffs take of each (a dirge's Shaken), by the failed save where it gives one,
            // and the damage it deals; the same on an ally it does not spare is a loss.
            int hindered = 0;
            if (p.Area != null && (p.Hits.Count > 0 || p.Grants.Any(HarmfulGrant)))
            {
                var areaCtx = AreaContext(unit, p.Area, toggleCtx);
                foreach (var enemy in ToggleRecipients(ctx, p, enemies: true))
                {
                    float harm = AreaHarm(ctx, p, areaCtx, toggleCtx, enemy, rounds, u => Holds(enemy, u));
                    if (harm <= 0f) continue;
                    value += harm;
                    hindered++;
                }
                foreach (var ally in ToggleRecipients(ctx, p, enemies: false))
                    if (ally != unit) value -= AreaHarm(ctx, p, areaCtx, toggleCtx, ally, rounds, u => Holds(ally, u));
            }
            if (value <= 0f)
            {
                if (s_ToggleNet && details.Count > 0) note = ": " + string.Join("; ", details);
                return s_ToggleNet ? value : 0f;
            }
            helpfulOnly = helped > 0 && hindered == 0;
            // Preserve the daily-resource restraint for every new start/renewal spend, including non-round modes.
            // Already-paid time is not a new resource use. Unknown shapes retain the previous discount/fallback.
            if (priced ? spending.Spends : resource.HasValue) value *= Mathf.Clamp(0.55f + 0.45f * ctx.Difficulty, 0.55f, 1f);

            // What it forbids while on: casting (and items) - the best such option the unit has now, for those rounds.
            string forbidNote = "";
            if (p.ForbidsSpells && !(p.ForbidIgnore?.Feature != null && unit.Descriptor.HasFact(p.ForbidIgnore.Feature)))
            {
                float bestSpell = others.Where(c => c.Kind == CandidateKind.Ability && c.Ability != null &&
                                                    (c.Ability.Blueprint.IsSpell || (p.ForbidsItems && c.Ability.SourceItem != null)))
                                        .Select(c => c.Value).DefaultIfEmpty(0f).Max();
                float penalty = bestSpell * rounds * 0.5f;
                value -= penalty;
                if (penalty > 0f) forbidNote = $", forbids casting (-{penalty:F1})";
            }
            note = (lingerDue ? "its linger runs out, " : "") + (helped > 0 ? $"{helped} {(p.Area == null ? "self" : "in range")}" : "") +
                   (hindered > 0 ? $"{(helped > 0 ? ", " : "")}{hindered} enemies" : "") +
                   (priced ? (spendNote.Length > 0 ? ", " + spendNote : "")
                       : (resource.HasValue ? $", {resource.Value} units left" : "") + ", " + spendNote) + forbidNote;
            NoteToggleAppraisal(unit, key, $"{Math.Max(0f, value):0.#}: over {usefulRounds:0.#} rd" +
                                           (details.Count > 0 ? " - " + string.Join("; ", details) : "") + forbidNote);
            return Math.Max(0f, value);
        }

        /// <summary>The fact <paramref name="buff"/> gives its numbers through on <paramref name="holder"/>: a fact it adds, or itself.</summary>
        private static Kingmaker.EntitySystem.EntityFact HeldFact(UnitEntityData holder, BlueprintBuff buff)
        {
            foreach (var facts in buff.GetComponents<Kingmaker.UnitLogic.FactLogic.AddFacts>())
                foreach (var given in facts.Facts)
                    if (given != null && holder.Descriptor.GetFact(given) is Kingmaker.EntitySystem.EntityFact held) return held;
            return holder.Buffs.GetBuff(buff);
        }

        private static void AddToggleCandidates(TacticalContext ctx, List<Candidate> list, bool preview)
        {
            if (!(ModSettings.Instance?.AiManagesToggles ?? true)) return;
            var unit = ctx.Unit;
            var toggles = unit.ActivatableAbilities?.Enumerable?.Where(t => t?.Blueprint != null).ToList();
            if (toggles == null || toggles.Count == 0) return;
            var others = list.ToList();
            foreach (var toggle in toggles)
            {
                if (ToggleExclusion(unit, toggle) != null) continue;
                var p = ProfileOf(toggle.Blueprint);
                // ★ v0.9.0 M4.1: a song with Lingering Performance goes off right after it starts (it lingers two rounds for
                // free) - in the round it was started too, so not after the one-switch-a-round rule.
                if (!preview && toggle.IsOn && toggle.IsStarted)
                {
                    bool lingers = false;
                    try { lingers = LingerPulse(ctx, toggle, p); }
                    catch (Exception ex) { Main.Verbose($"[Toggle] {unit.CharacterName}: {toggle.Name} linger: {ex.Message}"); }
                    if (lingers) continue;
                }
                if (CombatMemory.ToggleSwitchedThisRound(unit, toggle)) continue;
                // ★ v0.3.19: switched by the player during this fight.
                if (CombatMemory.PlayerOwnsToggle(unit, toggle)) continue;
                // ★ v1.0.4: chosen with the attack, or with the ability that enchants the weapon.
                if (p.Instant == InstantKind.Weapon || p.Instant == InstantKind.Property) continue;
                // ★ v1.0.4: chosen with the bomb, or against the shield attack it adds.
                if (p.Instant == InstantKind.Bombs || p.Instant == InstantKind.ShieldBash) continue;
                if (toggle.IsOn || toggle.IsStarted)
                {
                    if (!preview && p.Instant == InstantKind.Element) AddElementOff(ctx, toggle, p, others, list);
                    else if (!preview && IsSacredWeapon(toggle.Blueprint.Buff)) AddSacredWeaponOff(ctx, toggle, list);
                    else if (!preview && IsTradeOff(toggle.Blueprint)) AddTradeOffOff(ctx, toggle, p, others, list);
                    else if (!preview) StopIfPointless(ctx, toggle, p);
                    continue;
                }
                // ★ user-ability-blacklist: never started by the AI (switching off above stays as it was).
                var blockedBy = UserAbilityPolicy.SourceOf(ctx.Blocks, toggle);
                if (blockedBy != BlockSource.None)
                {
                    if (!preview) UserAbilityPolicy.NoteSkipped(unit, toggle.Blueprint.AssetGuid, toggle.Name, blockedBy);
                    continue;
                }
                if (!toggle.IsAvailable) continue;
                if (p.Instant == InstantKind.Metakinesis || p.Instant != InstantKind.None && !ToggleItemAllowed(toggle)) continue;
                // ★ v0.5.0 audit (MOD-02): reject CodexLib manual-on-locked toggles and sum group weights in Int64 so
                // multiple sentinel weights (~7.88e8) cannot overflow Int32 negative and falsely pass.
                if (!ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup)) continue;
                // The game's group rule (ActivatableAbility.TryStart): the weights of the group's toggles that are on,
                // this one included, may not exceed the group's size. Otherwise it would not start, or replace another.
                if (toggle.Blueprint.Group != ActivatableAbilityGroup.None && !WeighsSiblings(p.Instant))
                {
                    long activeWeight = 0L;
                    foreach (var t in toggles)
                        if (t != toggle && t.Blueprint.Group == toggle.Blueprint.Group && (t.IsOn || t.IsStarted) &&
                            !(p.Instant == InstantKind.Effect && GivesWay(unit, t)))
                            activeWeight += t.Blueprint.WeightInGroup;
                    int size = unit.Descriptor.Get<Kingmaker.UnitLogic.Parts.UnitPartActivatableAbility>()?.GetGroupSize(toggle.Blueprint.Group) ?? 1;
                    if (!ToggleLockRules.FitsGroupWeight(activeWeight, toggle.Blueprint.WeightInGroup, size)) continue;
                }
                string note;
                bool helpfulOnly = false;
                ActivatableAbility replaces = null;
                float value = p.Instant == InstantKind.Metamagic || p.Instant == InstantKind.Element || WeighsSiblings(p.Instant)
                    ? InstantValue(ctx, toggle, p, others, toggles, out note, out replaces)
                    : ToggleValue(ctx, toggle, p, others, out note, out helpfulOnly);
                if (value <= 0f) continue;
                list.Add(new Candidate
                {
                    Kind = CandidateKind.Toggle,
                    Slot = ToggleSlot(toggle),
                    Toggle = toggle,
                    Replaces = replaces,
                    Value = value,
                    // ★ v0.3.19 (class audit B1): a toggle that only helps allies is a buff for the restraint rule (Decide).
                    PureBuff = helpfulOnly,
                    Label = $"Start {toggle.Name} ({note}{(replaces != null ? $", instead of {replaces.Name}" : "")})",
                    Key = $"tgl:{toggle.Blueprint.AssetGuid}"
                });
            }
        }

        /// <summary>
        /// A performance whose area covers no ally any more, nor an enemy it hinders: switched off (free), so its resource
        /// is not spent for nothing. Self buffs (Rage) are left alone. ★ v0.3.19: whoever started it, unless the player
        /// switched it during this fight.
        /// </summary>
        private static void StopIfPointless(TacticalContext ctx, ActivatableAbility toggle, ToggleProfile p)
        {
            var unit = ctx.Unit;
            // ★ v0.3.19: the player's own pre-fight choice too (the resource is spent for nothing either way); the caller
            // skips a toggle the player switched during this fight.
            if (p.Area == null) return;
            if (!ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup)) return;
            bool priced = TryToggleSpendWindow(ctx, toggle, out var spending, out string spendNote);
            int? resource = null;
            if (priced)
            {
                if (!spending.StopSavesResource) return;
            }
            else
            {
                try { resource = toggle.ResourceCount; } catch { }
                if (!resource.HasValue) return; // Preserve the previous fallback on an unrecognized cost shape.
            }
            // ★ v0.3.18 (review): the performer itself does not count - it is always in its own area, so the rule never
            // fired for a helpful performance and the bard spent its rounds on itself after every ally had left.
            // ★ v0.3.19 (class audit B1): an ally counts only when a helpful grant reaches it (its conditions: acceptance).
            Kingmaker.UnitLogic.Mechanics.MechanicsContext toggleCtx = null;
            try { toggleCtx = new Kingmaker.UnitLogic.Mechanics.MechanicsContext(unit, unit.Descriptor, toggle.Blueprint.Buff); }
            catch { }
            bool anyone = ToggleRecipients(ctx, p, enemies: false)
                              .Any(a => a != unit && p.Grants.Any(g => !HarmfulGrant(g) && GrantReaches(g, toggleCtx, a) > 0f)) ||
                          ToggleRecipients(ctx, p, enemies: true)
                              .Any(e => p.Grants.Any(g => HarmfulGrant(g) && GrantReaches(g, toggleCtx, e) > 0f) ||
                                        p.Hits.Any(h => Reaches(h.Guards, toggleCtx, e) > 0f));
            if (anyone) return;
            try
            {
                bool wasOn = toggle.IsOn;
                toggle.IsOn = false;
                CombatMemory.RecordToggle(unit, toggle, false, wasOn);
                Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} off - nobody left in its area (" +
                         (priced ? spendNote : $"{resource.Value} units left; {spendNote}") + ")");
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Toggle] {unit.CharacterName}: {toggle.Name} off failed: {ex.Message}");
            }
        }

        /// <summary>Switch the toggle on the way the action bar does; the game queues its activation command.</summary>
        private static bool ExecuteToggle(UnitEntityData unit, Candidate c, out UnitCommand command, out string failure)
        {
            command = null;
            failure = null;
            var toggle = c.Toggle;
            if (toggle == null) { failure = "no toggle"; return false; }
            // ★ v0.5.0 audit (MOD-02): re-check fresh summon/companion authority and CodexLib manual-lock sentinels right at issue.
            if (!GameInterface.SummonControl.AllowsIssue(unit, out string summonRefusal))
            { failure = summonRefusal ?? "unit is no longer driven by AI Control"; return false; }
            var magusKind = MagusMechanics.Kind(toggle.Blueprint);
            // ★ v0.3.19 (test6): an infusion switched off (TacticalEngine.Kinetic.cs) - at once, as the action bar does.
            if (c.ToggleOff)
            {
                if (toggle.Blueprint != null && !ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup))
                { failure = "toggle is locked against manual deactivation"; return false; }
                try
                {
                    bool wasOn = toggle.IsOn;
                    if (IsBlastModifier(toggle.Blueprint))
                    {
                        if (!GameInterface.CommandDispatcher.Run(unit, null, new[] { toggle }, c.Label, out command, out failure)) return false;
                        CombatMath.InfusionStateChanged();
                    }
                    else
                    {
                        toggle.IsOn = false;
                        if (IsMetakinesis(toggle.Blueprint, out _)) CombatMath.InfusionStateChanged();
                    }
                    if (toggle.IsOn) { failure = "the game did not switch it off"; return false; }
                    if (magusKind != MagusMechanics.Mode.None)
                    {
                        var magus = unit.Get<Kingmaker.UnitLogic.Parts.UnitPartMagus>();
                        var magusFeature = magus == null ? null : (magusKind == MagusMechanics.Mode.Combat ? magus.SpellCombat : magus.Spellstrike);
                        if (magusFeature != null && magusFeature.Active)
                        {
                            failure = "the game kept the Magus mode active";
                            return false;
                        }
                        MagusStateChanged();
                    }
                    CombatMemory.RecordToggle(unit, toggle, false, wasOn);
                    Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} off - {c.Label} = {c.Value:F1}");
                    return true;
                }
                catch (Exception ex)
                {
                    failure = ex.Message;
                    return false;
                }
            }
            if (toggle.Blueprint != null && !ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup))
            { failure = "toggle is locked against manual activation"; return false; }
            try
            {
                // ★ v1.0.3: the game may switch another toggle of the group off for it (OnDidTurnOn): kept for the fight's end.
                var group = toggle.Blueprint.Group == ActivatableAbilityGroup.None ? null
                    : unit.ActivatableAbilities.Enumerable.Where(t => t != toggle && t?.Blueprint?.Group == toggle.Blueprint.Group && t.IsOn).ToList();
                // ★ v1.0.4: the least useful of the group goes off by name; the game would drop the one switched on first.
                if (c.Replaces != null && (c.Replaces.IsOn || c.Replaces.IsStarted)) c.Replaces.IsOn = false;
                toggle.IsOn = true;
                if (group != null)
                    foreach (var other in group)
                        if (!other.IsOn) CombatMemory.RecordToggle(unit, other, false, true);
                if (!toggle.IsOn) { failure = "the game did not switch it on"; return false; }
                command = unit.Commands.Raw.FirstOrDefault(x => x is UnitActivateAbility a && a.Ability == toggle);
                CombatMemory.RecordToggle(unit, toggle, true, false);
                CastOutcome.Forget(unit);
                if (magusKind != MagusMechanics.Mode.None) MagusStateChanged();
                if (IsMetakinesis(toggle.Blueprint, out _)) CombatMath.InfusionStateChanged();
                Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} on - {c.Label} = {c.Value:F1}" +
                         (command == null ? " (started without a command)" : ""));
                return true;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                return false;
            }
        }
    }
}
