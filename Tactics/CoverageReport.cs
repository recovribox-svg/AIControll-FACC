// ★ v0.3.17: what the AI can and cannot do with each character's abilities - diagnostics only (docs/ACTIVE_ABILITY_PLAN.md,
// step AA-0). Nothing here changes a decision.
//
// Once per character per game session, and again when the character's abilities change (level up, new items), at the
// character's first decision of a fight:
//   [Coverage] abilities: the action-bar abilities the engine considers, grouped by what it makes of them - understood
//              (with the effect kinds it reads), not available now (resources, restrictions), blacklisted, held back by
//              the item settings, or effect not understood (with the blueprint's component types, for the next step).
//   [Coverage] toggle: every activatable ability with what the game says about it - on/started, activation type and
//              the action it costs (UnitActivateAbility.GetCommandType, the game's own rule), group, combat-end and
//              default flags, resource spending and what is left, and the components of its buff. The AI switches only
//              command-activated toggles (AA-2, TacticalEngine.Toggles.cs); these lines answer, from the player's own game and mods, what the plan needs to know
//              (when Fighting Defensively's AC applies, the default of the Inspire Rage "accept" toggle, rage
//              restrictions). ★ v0.3.18 (AA-2): and whether the AI may start it itself (command-activated toggles).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Commands;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Settings;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class CoverageReport
    {
        /// <summary>Per character: the ability set last reported (its hash), so a changed set is reported again.</summary>
        private static readonly Dictionary<string, int> Reported = new Dictionary<string, int>();
        /// <summary>★ v0.3.25 (log review): the same for the character's toggles, reported apart.</summary>
        private static readonly Dictionary<string, int> ReportedToggles = new Dictionary<string, int>();
        /// <summary>Characters already checked in this fight (the check itself gathers the abilities once).</summary>
        private static readonly HashSet<string> CheckedThisFight = new HashSet<string>();

        /// <summary>The party's fight started: check each character again at its first decision.</summary>
        public static void NewFight() => CheckedThisFight.Clear();

        /// <summary>
        /// ★ v0.3.70 features review (log size): who a report is kept for. A summon AI Control drives is reported once per
        /// creature kind - each new Summoned Dog reprinted the same five toggle lines and two ability lines (15 times in six
        /// real-time fights); a character by its own id.
        /// </summary>
        private static string ReportKey(UnitEntityData unit) =>
            GameInterface.SummonControl.IsOrdinarySummon(unit) && unit.Blueprint != null
                ? "kind:" + unit.Blueprint.AssetGuid : unit.UniqueId;

        /// <summary>★ v0.3.70 features review: per report key, the toggle lines already printed this session (at most 64).</summary>
        private static readonly Dictionary<string, HashSet<string>> PrintedToggleLines = new Dictionary<string, HashSet<string>>();
        private const int MaxToggleLines = 64;

        /// <summary>Called at a character's decision; reports when its ability set is new or changed.</summary>
        public static void ReportIfChanged(UnitEntityData unit)
        {
            if (unit == null) return;
            string key = ReportKey(unit);
            if (!CheckedThisFight.Add(key)) return;
            try
            {
                var abilities = AbilityDiscovery.Gather(unit);
                var toggles = unit.ActivatableAbilities?.Enumerable?.Where(t => t?.Blueprint != null).ToList()
                              ?? new List<ActivatableAbility>();
                // ★ user-ability-blacklist: what the lists block for this character is part of its set, so an edit reports
                // that character again - not everyone (the revision alone re-reported the whole party after any edit).
                var scope = UserAbilityPolicy.ScopeFor(unit);
                int hash = 17;
                foreach (var a in abilities)
                    hash = hash * 31 + AbilityDiscovery.Key(a).GetHashCode() + (UserAbilityPolicy.SourceOf(scope, a) != BlockSource.None ? 1 : 0);
                int toggleHash = 17;
                foreach (var t in toggles)
                    toggleHash = toggleHash * 31 + t.Blueprint.AssetGuid.GetHashCode() + (UserAbilityPolicy.SourceOf(scope, t) != BlockSource.None ? 1 : 0);
                // ★ v0.3.25 (log review): abilities and toggles are reported apart. A spent slot or a used-up item changes the
                // ability set, and the whole block was printed again with every toggle line - 70 % of the [Coverage] bytes
                // (171 of 241 lines in the 0.3.25-test1 log) were toggle lines repeated without a change.
                if (!Reported.TryGetValue(key, out int last) || last != hash)
                {
                    Reported[key] = hash;
                    ReportAbilities(unit, abilities, key);
                    ReportKineticist(unit, abilities);
                }
                if (!ReportedToggles.TryGetValue(key, out int lastToggles) || lastToggles != toggleHash)
                {
                    ReportedToggles[key] = toggleHash;
                    // ★ v0.3.70 features review: only lines not printed before for this key. A new form's Fury toggles
                    // changed the set every fight and reprinted every unchanged line (Wenduag: 24 identical Fury lines).
                    if (!PrintedToggleLines.TryGetValue(key, out var printed))
                        PrintedToggleLines[key] = printed = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var t in toggles) ReportToggle(unit, t, printed);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Coverage] {unit.CharacterName}: {ex.Message}");
            }
        }

        /// <summary>
        /// ★ v0.3.19 (test5): a kineticist's state as the game holds it (UnitPartKineticist) and each blast's burn
        /// (AbilityKineticist.CalculateAbilityBurnCost, with Gather Power and infusions), so a log shows what the AI
        /// saw: archer blasts through the bow, the kinetic blade, the gather mode, Elemental Overflow's damage now.
        /// </summary>
        private static void ReportKineticist(UnitEntityData unit, List<AbilityData> abilities)
        {
            var part = unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            if (part == null) return;
            var blasts = new List<string>();
            foreach (var ability in abilities)
            {
                var cost = Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist.CalculateAbilityBurnCost(ability);
                if (!cost.HasValue) continue;
                int overflow = CombatMath.ElementalOverflowDamage(unit, ability.Blueprint);
                blasts.Add($"{ability.Name} burn {cost.Value.Total}" + (overflow > 0 ? $" overflow +{overflow}" : "") +
                           (ability.IsAvailable ? "" : " (not available now)"));
            }
            var weapon = unit.Body?.PrimaryHand?.MaybeWeapon;
            var bladeComponent = weapon == null ? null
                : Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Class.Kineticist.WeaponKineticBlade>(weapon.Blueprint);
            bool blade = bladeComponent != null;
            string activation = bladeComponent?.GetActivationAbility(unit.Descriptor)?.RuntimeActionType.ToString();
            string gather = part.GatherPowerAbility?.Data?.RuntimeActionType.ToString();
            Main.Log($"[Coverage] {unit.CharacterName} kineticist: level {part.ClassLevel}, burn {part.AcceptedBurn}/{part.MaxBurn} " +
                     $"(this round {part.LeftBurnThisRound} of {part.MaxBurnPerRound} left), archer blasts {part.CanUseArcherBlast()}, " +
                     $"weapon {(weapon?.Name ?? "none")}{(blade ? $" (kinetic blade, activation {activation ?? "?"}, activated {part.IsBladeActivated})" : "")}, " +
                     $"gather mode {part.GatherPowerMode} (gather action {gather ?? "none"}); " +
                     $"{blasts.Count} burn abilities: {string.Join("; ", blasts)}");
        }

        private static void ReportAbilities(UnitEntityData unit, List<AbilityData> abilities, string key)
        {
            var understood = new List<string>();
            var unavailable = new List<string>();
            var blacklisted = new List<string>();
            var itemPolicy = new List<string>();
            var unread = new List<string>();
            var listed = new List<string>();
            var scope = UserAbilityPolicy.ScopeFor(unit);
            foreach (var ability in abilities)
            {
                string name = AbilityDiscovery.LogName(ability.Blueprint) + AbilityDiscovery.MetamagicTag(ability);
                // ★ user-ability-blacklist
                var source = UserAbilityPolicy.SourceOf(scope, ability);
                if (source != BlockSource.None) { listed.Add($"{name} ({UserAbilityPolicy.Describe(source)})"); continue; }
                if (!ConsumablePolicy.IsAllowed(ability)) { itemPolicy.Add(name); continue; }
                if (AbilityClassifier.IsBlacklistedForCombat(ability, valuedByEffect: true)) { blacklisted.Add(name); continue; }
                var profile = AbilityProfile.Get(ability);
                // Charge and Coup de Grace have no effect components; the engine values them by the game's rules.
                if (profile != null && (profile.IsCharge || TacticalEngine.IsCoupDeGrace(ability)))
                {
                    if (ability.IsAvailable) understood.Add($"{name} ({(profile.IsCharge ? "charge" : "coup de grace")}, by the rules)");
                    else unavailable.Add(name);
                    continue;
                }
                // ★ v0.5.50 review: a teleport the engine reads (AbilityProfile.TeleportDelivery: Dimension Door and the like) has
                // no effect component either; it is offered to approach and to escape. It was listed as "effect not understood"
                // (Dimension Door, Single in the v0.5.50 log).
                if (profile?.TeleportDelivery != null)
                {
                    // ★ v0.5.80 review: non-point unit-targeted teleports (Greater Teleport, Liquid Leap) cannot escape to empty ground.
                    if (ability.IsAvailable)
                        understood.Add(ability.CanTargetPoint
                            ? $"{name} (teleport: approach and escape)"
                            : $"{name} (teleport: approach)");
                    else unavailable.Add(name);
                    continue;
                }
                if (profile == null || !profile.HasDetectableEffect)
                {
                    string components = string.Join(",", ability.Blueprint.ComponentsArray?
                        .Where(c => c != null).Select(c => c.GetType().Name).Distinct() ?? Enumerable.Empty<string>());
                    unread.Add($"{name} [{components}]");
                    continue;
                }
                if (!ability.IsAvailable) { unavailable.Add(name); continue; }
                understood.Add($"{name} ({Kinds(profile)})");
            }
            // ★ v0.3.28 test 11: after the first report, only what changed. A spent slot or a used-up scroll changes the
            // set, and every list was printed in full again (test 10: Camellia's 4-line block 6 times, Seelah's 5 times;
            // 44 KB of [Coverage] lines in a 611 KB log).
            var entries = new List<string>();
            void Add(string list, List<string> names) { foreach (var n in names) entries.Add(list + ": " + n); }
            Add("understood", understood); Add("not available now", unavailable); Add("blacklisted", blacklisted);
            Add("held back by the item settings", itemPolicy); Add("on a 'must not use' list", listed); Add("effect not understood", unread);
            bool first = !LastEntries.TryGetValue(key, out var before);
            LastEntries[key] = entries;
            if (!first)
            {
                var gone = MultisetMinus(before, entries);
                var added = MultisetMinus(entries, before);
                Main.Log($"[Coverage] {unit.CharacterName} abilities changed: {abilities.Count} on the action bar, understood {understood.Count}" +
                         (added.Count > 0 ? $"; now {string.Join("; ", added)}" : "") +
                         (gone.Count > 0 ? $"; no longer {string.Join("; ", gone)}" : ""));
                return;
            }
            Main.Log($"[Coverage] {unit.CharacterName} abilities: {abilities.Count} on the action bar; " +
                     $"understood {understood.Count}: {string.Join("; ", understood)}");
            if (unavailable.Count > 0) Main.Log($"[Coverage] {unit.CharacterName} not available now: {string.Join("; ", unavailable)}");
            if (blacklisted.Count > 0) Main.Log($"[Coverage] {unit.CharacterName} blacklisted: {string.Join("; ", blacklisted)}");
            if (itemPolicy.Count > 0) Main.Log($"[Coverage] {unit.CharacterName} held back by the item settings: {string.Join("; ", itemPolicy)}");
            if (listed.Count > 0)
                Main.Log($"[Coverage] {unit.CharacterName} on an 'Abilities AI must not use' list (not started by AI Control): {string.Join("; ", listed)}");
            if (unread.Count > 0)
                Main.Log($"[Coverage] {unit.CharacterName} effect not understood (not used: ★ v0.3.18 no 'utility' value any more): {string.Join("; ", unread)}");
        }

        /// <summary>★ v0.3.28 test 11: per character, the entries of its last ability report ("list: name").</summary>
        private static readonly Dictionary<string, List<string>> LastEntries = new Dictionary<string, List<string>>();

        /// <summary>The entries of <paramref name="a"/> not matched one for one in <paramref name="b"/> (duplicates count).</summary>
        internal static List<string> MultisetMinus(List<string> a, List<string> b)
        {
            var left = new Dictionary<string, int>();
            foreach (var x in b) left[x] = (left.TryGetValue(x, out int n) ? n : 0) + 1;
            var result = new List<string>();
            foreach (var x in a)
            {
                if (left.TryGetValue(x, out int n) && n > 0) left[x] = n - 1;
                else result.Add(x);
            }
            return result;
        }

        private static string Kinds(AbilityProfile p)
        {
            var kinds = new List<string>();
            if (p.ReleasesGrapple) return "lets go of a grapple when the hold no longer pays";   // ★ G2
            if (p.DealsDamage)
            {
                // ★ v0.3.28 test 13: ability damage and negative levels are valued as such (CombatMath.Drain.cs).
                var deals = p.Damage.OfType<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage>().Select(CombatMath.KindOf).ToList();
                if (deals.Count == 0 || deals.Any(k => k == CombatMath.DealKind.HitPoints)) kinds.Add("damage");
                if (deals.Contains(CombatMath.DealKind.AbilityDamage)) kinds.Add("ability damage");
                if (deals.Contains(CombatMath.DealKind.EnergyDrain)) kinds.Add("negative levels");
            }
            if (p.Heals.Count > 0 || p.CasterHeals.Count > 0) kinds.Add("heal");
            if (p.TargetBuffs.Count > 0) kinds.Add(p.HarmfulEffects ? "debuff" : "buff");
            if (p.Intimidation != null) kinds.Add("intimidate check");   // ★ v0.3.18 (AA-4)
            foreach (var m in p.Maneuvers) kinds.Add($"maneuver {m.Type}");
            if (p.CasterBuffs.Count > 0) kinds.Add("self buff");
            if (PolymorphFacts.GivesShifterForm(p))
                kinds.Add("form: core natural-attack/defence forecast; existing forms retained; no automatic OOC upkeep");
            if (p.Summons) kinds.Add("summon");
            if (p.Dispels) kinds.Add("dispel");
            if (p.RemovesBuffs) kinds.Add("removal");
            if (p.Enchants) kinds.Add("enchant");
            if (p.IsCharge) kinds.Add("charge");
            if (p.GriffonAttack != null) kinds.Add("native leap+queued weapon attack");
            if (p.IsAoE) kinds.Add("area");
            return string.Join("+", kinds);
        }

        /// <summary>★ v0.3.18 (AA-2): whether the engine may start this toggle by itself, and why not.</summary>
        private static string AiNote(UnitEntityData unit, ActivatableAbility toggle)
        {
            try
            {
                if (TacticalEngine.IsShifterFury(toggle))
                    return (Settings.ModSettings.Instance?.AiManagesToggles ?? true)
                        ? "bounded native natural-weapon Fury selection while off; existing selection/player ownership retained"
                        : "automatic switching off in settings; current native Fury selection retained";
                if (MagusMechanics.Kind(toggle?.Blueprint) != MagusMechanics.Mode.None)
                {
                    if (PureMagePolicy.IsActive(unit))
                        return "Pure Mage forbids physical Magus preparation and follow-ups; native current state retained";
                    return (Settings.ModSettings.Instance?.AiManagesToggles ?? true)
                        ? "native melee/ranged Magus preparation, paired cast and payload/follow-up plans; player ownership and lists apply"
                        : "automatic switching off in settings; current native Magus states still govern delivery";
                }
                string why = TacticalEngine.ToggleExclusion(unit, toggle);
                if (why == null) return "may start it when worth it" + TacticalEngine.ToggleReading(toggle);
                // ★ v0.3.18 (AA-3): attack modes and Mobility are decided with the attack or the move.
                string mode = TacticalEngine.ModeExclusion(toggle);
                if (mode == null)
                {
                    // ★ v0.3.19: what its buff removes when it ends (Fighting Defensively), to check it is harmless.
                    string removes = TacticalEngine.ModeRemovesOnEnd(toggle);
                    string values = TacticalEngine.ModeValuesNote(unit, toggle);
                    return "may switch it with attacks and moves" + (values != null ? $" ({values})" : "") +
                           (removes != null ? $" (when it ends, its buff removes: {removes})" : "");
                }
                // ★ v0.3.19 (test6): an infusion with a burn cost - switched off when its burn blocks every blast.
                if (TacticalEngine.IsBlastModifier(toggle.Blueprint) && toggle.Blueprint.Buff != null &&
                    Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.UnitLogic.Class.Kineticist.AddKineticistBurnModifier>(toggle.Blueprint.Buff).Any(m => m.Value > 0))
                    return (ModSettings.Instance?.AiManagesToggles ?? true)
                        ? (toggle.Blueprint.Group == Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityGroup.SubstanceInfusion
                            ? "compares supported substance effects/cost against reachable blasts; respects player ownership and round locks"
                            : "leaves it, except: switches it off when its burn blocks every blast (back on after the fight)")
                        : "leaves it (switched off in the settings)";
                return $"leaves it ({why}; as a combat mode: {mode})";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static void ReportToggle(UnitEntityData unit, ActivatableAbility toggle, HashSet<string> printed)
        {
            var bp = toggle.Blueprint;
            string command;
            try { command = bp.ActivateWithUnitCommand ? UnitActivateAbility.GetCommandType(toggle).ToString() : "none"; }
            catch { command = "?"; }
            string resource = "";
            try
            {
                var logic = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<ActivatableAbilityResourceLogic>(bp);
                if (logic != null)
                    resource = $", spends {logic.SpendType}" +
                               (logic.RequiredResource != null ? $" of {logic.RequiredResource.name} ({unit.Resources.GetResourceAmount(logic.RequiredResource)} left)" : "");
            }
            catch { }
            string buff = "";
            try
            {
                var b = bp.Buff;
                if (b != null)
                    buff = $", buff {b.name} [{string.Join(",", b.ComponentsArray?.Where(c => c != null).Select(c => c.GetType().Name).Distinct() ?? Enumerable.Empty<string>())}]";
            }
            catch { }
            string line = $"[Coverage] {unit.CharacterName} toggle: {toggle.Name} - on={toggle.IsOn} started={toggle.IsStarted} " +
                     $"available={toggle.IsAvailable}; activation {bp.ActivationType}, action {command}" +
                     (bp.Group != ActivatableAbilityGroup.None ? $", group {bp.Group}" : "") +
                     $", ends with combat={bp.DeactivateIfCombatEnded}, off at once={bp.DeactivateImmediately}, " +
                     $"on by default={bp.IsOnByDefault}{(bp.HiddenInUI ? ", hidden" : "")}{resource}{buff}; " +
                     $"AI: {AiNote(unit, toggle)}" +
                     (UserAbilityPolicy.Blocks(unit, toggle) ? " - on an 'Abilities AI must not use' list (never switched on by the AI)" : "");
            if (printed != null)
            {
                if (printed.Contains(line)) return;
                if (printed.Count < MaxToggleLines) printed.Add(line);
            }
            Main.Log(line);
        }
    }
}
