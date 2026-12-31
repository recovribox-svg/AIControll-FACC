// ★ v0.9.0 M4.1: metamagic rods (MetamagicRodMechanics, rules in MetamagicRodRules).
//
// A rod in a quick slot is an activatable ability. While it is on, the game gives every spell the rod suits its metamagic
// (RuleCalculateAbilityParams) and spends one of the rod's daily charges on the cast (RuleCastSpell); switching it on or off
// is instant and free (ActivationType Immediately, DeactivateImmediately). The 46 rods of the base game were never used:
// the audit read every one as "toggle not managed".
//
// The AI now switches a rod on for one cast: the spell it improves most, when what the metamagic adds is worth one of the
// rod's charges (MetamagicRodRules.Worth/Pays). ★ v1.0.0: a charge is kept for hard fights and big spells
// (MetamagicRodRules.ChargeKeep: a boss or difficulty 1 spends at full value; below, later as charges run out and for spells
// below the rod's top level). The game's own rule decides
// which spells a rod suits (MetamagicRodMechanics.IsSuitableAbility: a spellbook spell up to the rod's level, the
// metamagic allowed for it, Quicken only while the swift action is free; never a held touch). The rod goes on just before
// the cast command is made (a quickened spell's action type is read then) and off again before anything else is issued, so
// a charge is never spent on a cast that was not priced with the rod. A rod that is on already - the game switches a rod on
// when it reaches the quick slot, and the player may leave it on - is the player's and is never touched; a rod is never
// switched on where the game would switch another rod off to make room (rods share a group of one).
//
// Valued: Empower, Maximize, Persistent, Extend (MetamagicFlagsGain, the next-spell boosts' own reading), Intensified
// (the damage dice a caster-level rank capped by its maximum gains, ContextRankConfig.ApplyMinMax: +5 to the cap), Piercing (the chance to pass spell resistance) and
// Quicken (the standard action it leaves for the best other action, QuickenFlagGain). Reach, Selective and Bolstered change
// what the cast is rather than a share of its value; they are scored on a copy of the spell cast as the game makes it with
// the rod on (TacticalEngine.RodProbes.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Parts;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private static readonly Dictionary<BlueprintActivatableAbility, MetamagicRodMechanics> s_RodMechanics =
            new Dictionary<BlueprintActivatableAbility, MetamagicRodMechanics>();
        /// <summary>Units with a rod the AI switched on (so housekeeping costs nothing for everyone else).</summary>
        private static readonly HashSet<string> s_UnitsWithAiRod = new HashSet<string>();

        /// <summary>The rod mechanics of an activatable ability's buff; null when it is not a metamagic rod.</summary>
        public static MetamagicRodMechanics RodMechanicsOf(BlueprintActivatableAbility blueprint)
        {
            if (blueprint == null) return null;
            if (!s_RodMechanics.TryGetValue(blueprint, out var mechanics))
            {
                try { mechanics = blueprint.Buff?.GetComponent<MetamagicRodMechanics>(); }
                catch { mechanics = null; }
                s_RodMechanics[blueprint] = mechanics;
            }
            return mechanics;
        }

        /// <summary>
        /// The game's rule for whether a rod's metamagic goes on <paramref name="spell"/> (MetamagicRodMechanics: the
        /// spell is suitable and not a held touch's delivery).
        /// </summary>
        public static bool RodSuits(MetamagicRodMechanics mechanics, AbilityData spell)
        {
            if (mechanics == null || spell == null) return false;
            try { return spell.StickyTouch == null && mechanics.IsSuitableAbility(spell); }
            catch { return false; }
        }

        /// <summary>The weight of the rod's group that is on or started, and the group's size (ActivatableAbility.TryStart).</summary>
        private static bool RodFitsGroup(UnitEntityData unit, ActivatableAbility rod)
        {
            var bp = rod.Blueprint;
            if (bp.Group == ActivatableAbilityGroup.None) return true;
            long weight = 0;
            foreach (var other in unit.ActivatableAbilities.RawFacts)
                if (other != rod && other?.Blueprint != null && other.Blueprint.Group == bp.Group && (other.IsStarted || other.IsOn))
                    weight += other.Blueprint.WeightInGroup;
            int size = unit.Get<UnitPartActivatableAbility>()?.GetGroupSize(bp.Group) ?? 1;
            return MetamagicRodRules.FitsGroup(weight, bp.WeightInGroup, size);
        }

        /// <summary>A rod the AI may switch on now: one that starts at once (no command), off, charged, not switched by the player
        /// this fight (whatever the "leave it alone" setting: the AI must be able to switch its own rod off again), not on a
        /// list, room in its group.</summary>
        private static bool RodSwitchable(UnitEntityData unit, ActivatableAbility rod) =>
            rod?.Blueprint != null && rod.Blueprint.ActivateImmediately && !rod.IsOn && !rod.IsStarted && rod.IsAvailable &&
            ToggleLockRules.CanSwitchOn(rod.Blueprint.WeightInGroup) &&
            !CombatMemory.PlayerTouchedToggle(unit, rod) && !UserAbilityPolicy.Blocks(unit, rod) && RodFitsGroup(unit, rod);

        /// <summary>
        /// ★ v1.0.0: a rod's charges left and the most it holds. A base-game rod spends its item's charges (three, restored on
        /// rest: BlueprintItemEquipment.Charges, ActivatableAbilityResourceLogic.SpendResource with no resource); a rod that
        /// names an ability resource spends that. <paramref name="max"/> is 0 when nothing limits the rod (an item that spends
        /// no charges); <paramref name="restores"/> is false for an item whose charges do not come back on rest. Rod items read
        /// in the game's data hold 1 to 20 charges (ProfileAudit V100-RC). Unread: one of one, limited.
        /// </summary>
        private static void RodCharges(UnitEntityData unit, ActivatableAbility rod, out int left, out int max, out bool restores)
        {
            left = 1;
            max = 1;
            restores = true;
            try
            {
                var resource = rod.Blueprint.GetComponent<ActivatableAbilityResourceLogic>()?.RequiredResource;
                if (resource != null)
                {
                    max = Math.Max(1, resource.GetMaxAmount(unit.Descriptor));
                    left = Math.Max(0, unit.Descriptor.Resources.GetResourceAmount(resource));
                    return;
                }
                var item = rod.SourceItem;
                if (!(item?.Blueprint is Kingmaker.Blueprints.Items.Equipment.BlueprintItemEquipment equipment)) return;
                if (!equipment.SpendCharges) { max = 0; return; }
                max = Math.Max(1, equipment.Charges);
                left = Math.Max(0, item.Charges);
                restores = equipment.RestoreChargesOnRest;
            }
            catch
            {
                left = 1;
                max = 1;
                restores = true;
            }
        }

        /// <summary>★ v1.0.0: a boss the game marks is among the enemies (ThreatAssessment.IsBoss).</summary>
        private static bool BossFight(TacticalContext ctx)
        {
            foreach (var enemy in ctx.Enemies)
                if (ThreatAssessment.IsBoss(enemy)) return true;
            return false;
        }

        /// <summary>
        /// ★ v1.0.0: the share of what <paramref name="rod"/> adds to <paramref name="spell"/> that a charge spent now keeps
        /// (MetamagicRodRules.ChargeKeep). A summoned creature's rod ends with it: nothing to keep it for.
        /// </summary>
        private static float RodChargeKeep(TacticalContext ctx, bool boss, ActivatableAbility rod, MetamagicRodMechanics mechanics,
                                           AbilityData spell)
        {
            if (ResourcesEndWithUnit(ctx.Unit)) return 1f;
            RodCharges(ctx.Unit, rod, out int left, out int max, out bool restores);
            int level;
            try { level = spell.SpellLevel; }
            catch { level = mechanics?.MaxSpellLevel ?? 9; }
            // ★ v1.0.2: the top level is the highest the caster can still cast this fight with the rod, not the rod's or the
            // book's maximum; the casts above this spell say whether bigger spells could take every charge left.
            var casts = RodCastLevels(ctx, mechanics);
            int top = level, bigger = 0;
            for (int l = 0; l < casts.Length; l++)
            {
                if (casts[l] <= 0) continue;
                if (l > top) top = l;
                if (l > level) bigger += casts[l];
            }
            return MetamagicRodRules.ChargeKeep(ctx.Difficulty, boss, left, max, level, top, restores, bigger, ctx.ExpectedRounds);
        }

        /// <summary>
        /// ★ v1.0.2: per spell level, the casts the unit still has of its own spellbook spells that <paramref name="mechanics"/>
        /// takes (the rod's metamagic allowed, up to its level), once per decision. A prepared book counts each memorized copy
        /// left; a spontaneous book its slots at that level once (Spellbook.GetAvailableForCastSpellCount). The swift-action
        /// condition of a Quicken rod is left out: it is about this turn, not the casts to come.
        /// </summary>
        private static int[] RodCastLevels(TacticalContext ctx, MetamagicRodMechanics mechanics)
        {
            var key = mechanics;
            if (key == null) return new int[0];
            if (ctx.RodCastLevels != null && ctx.RodCastLevels.TryGetValue(key, out var cached)) return cached;
            var casts = new int[10];
            var spells = ctx.AllowedAbilities ?? ctx.DiscoveredAbilities;
            if (spells != null)
            {
                Dictionary<(Spellbook, int), int> spontaneous = null;
                HashSet<(Spellbook, BlueprintAbility, int)> counted = null;   // ★ v1.0.6 (audit 16): a metamagic copy is prepared at its own level
                foreach (var a in spells)
                {
                    try
                    {
                        var book = a?.Spellbook;
                        if (book == null || a.SourceItem != null || a.MagicHackData != null || a.StickyTouch != null ||
                            a.Blueprint.Type != AbilityType.Spell || !a.IsAvailableForCast) continue;
                        int l = a.SpellLevel;
                        if (l < 0 || l >= casts.Length || l > mechanics.MaxSpellLevel ||
                            !a.Blueprint.AvailableMetamagic.HasMetamagic(mechanics.Metamagic)) continue;
                        int n = l == 0 ? 1 : book.GetAvailableForCastSpellCount(a);
                        if (n <= 0) continue;
                        if (book.Blueprint.Spontaneous)
                        {
                            spontaneous ??= new Dictionary<(Spellbook, int), int>();
                            spontaneous.TryGetValue((book, l), out int seen);
                            if (n > seen) { casts[l] += n - seen; spontaneous[(book, l)] = n; }
                        }
                        else if ((counted ??= new HashSet<(Spellbook, BlueprintAbility, int)>()).Add((book, a.Blueprint, l)))
                            casts[l] += n;
                    }
                    catch
                    {
                    }
                }
            }
            (ctx.RodCastLevels ??= new Dictionary<MetamagicRodMechanics, int[]>())[key] = casts;
            return casts;
        }

        private static List<KeyValuePair<ActivatableAbility, MetamagicRodMechanics>> SwitchableRods(UnitEntityData unit)
        {
            if (!(Settings.ModSettings.Instance?.AiManagesToggles ?? true) || unit?.ActivatableAbilities == null) return null;
            List<KeyValuePair<ActivatableAbility, MetamagicRodMechanics>> rods = null;
            foreach (var toggle in unit.ActivatableAbilities.Enumerable)
            {
                var mechanics = RodMechanicsOf(toggle?.Blueprint);
                if (mechanics == null || !RodSwitchable(unit, toggle)) continue;
                (rods ??= new List<KeyValuePair<ActivatableAbility, MetamagicRodMechanics>>())
                    .Add(new KeyValuePair<ActivatableAbility, MetamagicRodMechanics>(toggle, mechanics));
            }
            return rods;
        }

        /// <summary>A cast a rod can go with: the unit's own spellbook spell, cast where it stands, now.</summary>
        private static bool RodCarrier(Candidate c) =>
            c.Kind == CandidateKind.Ability && c.Ability != null && c.Rod == null && c.Ability.Spellbook != null &&
            c.Ability.SourceItem == null && c.Ability.MagicHackData == null && c.Ability.StickyTouch == null &&
            c.Ability.Blueprint.Type == AbilityType.Spell && c.InfusionSwitch == null && c.Value >= MinMainValue &&
            !WalksBeforeActing(c) && !TouchApproachFirst(c);

        /// <summary>
        /// The best spells of the decision each take the rod that adds most to them, when that is worth a charge
        /// (MetamagicRodRules). Every pair is priced against the values as they were decided, then applied.
        /// </summary>
        private static List<Candidate> CoupleMetamagicRods(TacticalContext ctx, List<Candidate> usable, bool explain)
        {
            if (usable == null || usable.Count == 0) return usable;
            var rods = SwitchableRods(ctx.Unit);
            if (rods == null) return usable;
            List<Candidate> seconds = null;
            SpellCostReader costs = null;
            List<(Candidate cast, ActivatableAbility rod, float worth, string note)> picks = null;
            bool boss = BossFight(ctx);
            int tried = 0;
            foreach (var c in usable)
            {
                if (tried >= MetamagicRodRules.MaxSpells) break;
                if (!RodCarrier(c)) continue;
                tried++;
                var profile = AbilityProfile.Get(c.Ability);
                if (profile == null) continue;
                var main = c;
                // Quicken: the best other standard action the swift cast leaves room for, both paid from what is left.
                Candidate Second()
                {
                    seconds ??= usable.Where(s => s.Slot == ActionSlot.Standard && s.Value > 0f && !WalksBeforeActing(s)).ToList();
                    costs ??= new SpellCostReader(ctx.Unit);
                    foreach (var s in seconds)
                        if (s != main && s.Ability != main.Ability && costs.CanPay(main, s)) return s;
                    return null;
                }
                ActivatableAbility best = null;
                float bestWorth = 0f;
                string bestNote = null;
                foreach (var pair in rods)
                {
                    if (!RodSuits(pair.Value, c.Ability)) continue;
                    var flags = pair.Value.Metamagic;
                    var parts = new List<string>();
                    float gain = c.Value * (MetamagicFlagsGain(ctx, flags, c, profile, parts) + IntensifiedGain(c, flags, profile, parts) + PiercingGain(ctx, c, flags, parts)) +
                                 QuickenFlagGain(ctx, flags, c, Second, parts);
                    if (!(gain > 0f)) continue;
                    float keep = RodChargeKeep(ctx, boss, pair.Key, pair.Value, c.Ability);
                    float worth = MetamagicRodRules.Worth(gain, keep);
                    if (worth <= bestWorth || !MetamagicRodRules.Pays(worth, c.Value)) continue;
                    if (keep < 1f) parts.Add((boss || ctx.Difficulty >= 1f ? "charge kept for bigger spells: " : "charge kept for harder fights: ") +
                                             $"{keep:P0} of +{gain:F1}");
                    best = pair.Key;
                    bestWorth = worth;
                    bestNote = string.Join(", ", parts);
                }
                if (best != null) (picks ??= new List<(Candidate, ActivatableAbility, float, string)>()).Add((c, best, bestWorth, bestNote));
            }
            if (picks == null) return usable;
            foreach (var (cast, rod, worth, note) in picks)
            {
                cast.Rod = rod;
                cast.RodGain = worth;
                // ★ m4c playtest: with a Quicken rod on, the game casts it as a swift action (AbilityData.RuntimeActionType).
                var rodFlags = RodMechanicsOf(rod.Blueprint)?.Metamagic ?? 0;
                cast.RodQuickens = (rodFlags & Kingmaker.UnitLogic.Abilities.Metamagic.Quicken) != 0 &&
                                   !cast.Ability.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Quicken);
                cast.Value += worth;
                cast.Label += $" [{rod.Name} +{worth:F1}]";
                if (explain)
                    ReportOnce($"rod|{ctx.Unit.UniqueId}|{CombatMemory.Round}|{cast.Key}|{rod.Blueprint.AssetGuid}",
                               $"[Rod] {ctx.Unit.CharacterName}: {rod.Name} with {cast.Ability.Name} = {worth:F1} ({note})");
            }
            return usable.OrderByDescending(c => c.Value).ToList();
        }

        private static readonly System.Reflection.FieldInfo RankIntensified =
            HarmonyLib.AccessTools.Field(typeof(ContextRankConfig), "m_AffectedByIntensifiedMetamagic");

        /// <summary>
        /// Intensified: a caster-level rank that counts Intensified raises its maximum by 5 (ContextRankConfig.ApplyMinMax),
        /// so a caster past the cap gets up to five more dice: the share of the damage dice that adds.
        /// </summary>
        private static float IntensifiedGain(Candidate main, Kingmaker.UnitLogic.Abilities.Metamagic flags, AbilityProfile profile,
                                             List<string> parts)
        {
            if ((flags & Kingmaker.UnitLogic.Abilities.Metamagic.Intensified) == 0 || !profile.DealsDamage ||
                main.Ability.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Intensified)) return 0f;
            int level = Math.Max(1, main.Ability.Spellbook?.CasterLevel ?? 1);
            float best = 0f;
            try
            {
                foreach (var config in main.Ability.Blueprint.GetComponents<ContextRankConfig>())
                {
                    if (RankBase?.GetValue(config)?.ToString() != "CasterLevel") continue;
                    if (!(RankIntensified?.GetValue(config) is bool counts && counts)) continue;
                    if (!(RankUseMax?.GetValue(config) is bool useMax && useMax) || !(RankMax?.GetValue(config) is int cap)) continue;
                    float now = Math.Min(level, cap), then = Math.Min(level, cap + 5);
                    if (then <= now || now <= 0f) continue;
                    float gain = (then - now) / now;
                    if (RankProgression?.GetValue(config)?.ToString() != "AsIs") gain *= 0.5f;
                    best = Math.Max(best, gain);
                }
            }
            catch
            {
            }
            if (best <= 0f) return 0f;
            parts.Add($"intensified: +{best:P0} damage dice");
            return 0.7f * best;   // the damage part of a damage spell's value
        }

        /// <summary>★ v1.0.3 review6: Piercing: the target's spell resistance counts 5 less.</summary>
        private static float PiercingGain(TacticalContext ctx, Candidate main, Metamagic flags, List<string> parts)
        {
            if (((int)flags & MetamagicRodRules.AnyPiercing) == 0 || main.Target == null || main.Target == ctx.Unit ||
                main.Ability.HasMetamagic(Metamagic.Piercing) || main.Ability.HasMetamagic((Metamagic)MetamagicRodRules.TweaksPiercing)) return 0f;
            var now = Analysis.HitChanceCalculator.CalculateSpellResistance(ctx.Unit, main.Target, main.Ability);
            if (now == null || !now.AllowsSR || now.IsImmune || now.TargetSR <= 0) return 0f;
            float pierced = ResistanceRule.PassChance(false, false, true, false, now.TargetSR - MetamagicRodRules.PiercingResistance, now.SpellPenetration);
            float gain = MetamagicRodRules.PiercingShare(now.PenetrationChance, pierced);
            if (gain > 0f) parts.Add($"piercing: resistance passed {now.PenetrationChance:P0} -> {pierced:P0}");
            return gain;
        }

        /// <summary>
        /// ★ m4c playtest: the decision takes a quick action that clears its bar first, since it leaves the main action free.
        /// A swift action does not leave a Quicken rod's cast free: that cast takes the swift action too. The best quickened
        /// cast is taken over <paramref name="swift"/> when its turn (the cast with the standard action it leaves, in its
        /// value) beats the swift action with the best main action left without it (MetamagicRodRules.QuickenedTurnWins);
        /// null otherwise. A free action never competes: the quickened cast still follows it.
        /// </summary>
        private static Candidate QuickenedOverSwift(TacticalContext ctx, List<Candidate> usable, Candidate swift, bool preview)
        {
            Candidate quickened = null;
            foreach (var c in usable)
                if (c.RodQuickens && c.Rod != null && c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift &&
                    c.Value >= MinMainValue && (quickened == null || c.Value > quickened.Value))
                    quickened = c;
            if (quickened == null) return null;
            // Without the swift action: the best other main action, a quickened cast counting as the same spell cast plain.
            float without = quickened.Value - quickened.RodGain;
            foreach (var c in usable)
            {
                if (c == quickened || c.Slot == ActionSlot.Free || c.Slot == ActionSlot.Swift) continue;
                float v = c.RodQuickens ? c.Value - c.RodGain : c.Value;
                if (v > without) without = v;
            }
            if (without < MinMainValue) without = 0f;
            if (!MetamagicRodRules.QuickenedTurnWins(quickened.Value, swift.Value, without)) return null;
            if (!preview)
                ReportOnce(Core.DiagnosticLogPolicy.RoundNoteKey("quickswift", CombatMemory.Fight, ctx.Unit.UniqueId, ctx.Round, quickened.Key),
                           () => $"[Rod] {ctx.Unit.CharacterName}: {quickened.Label} ({quickened.Value:0.#}, swift with the rod and the " +
                                 $"standard action it leaves) over {swift.Label} ({swift.Value:0.#}, swift) and {without:0.#} for the standard action");
            return quickened;
        }

        /// <summary>Switch <paramref name="c"/>'s rod on just before its cast; false when it cannot go on any more.</summary>
        private static bool SwitchRodOn(UnitEntityData unit, Candidate c)
        {
            var rod = c.Rod;
            if (rod == null) return false;
            try
            {
                if (!(Settings.ModSettings.Instance?.AiManagesToggles ?? true) || !RodSwitchable(unit, rod) ||
                    !RodSuits(RodMechanicsOf(rod.Blueprint), c.Ability))
                {
                    Main.Verbose($"[Rod] {unit.CharacterName}: {rod.Name} not switched on for {c.Ability?.Name} (no longer possible)");
                    return false;
                }
                rod.IsOn = true;
                if (!rod.IsStarted)
                {
                    rod.IsOn = false;
                    Main.Verbose($"[Rod] {unit.CharacterName}: {rod.Name} did not start");
                    return false;
                }
                CombatMemory.RecordToggle(unit, rod, true, false);
                s_UnitsWithAiRod.Add(unit.UniqueId);
                Main.Log($"[Rod] {unit.CharacterName}: {rod.Name} on for {c.Ability.Name} (+{c.RodGain:F1})");
                return true;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Rod] {unit.CharacterName}: {rod.Name}: {ex.Message}");
                return false;
            }
        }

        private static void SwitchRodOff(UnitEntityData unit, ActivatableAbility rod, string reason)
        {
            try
            {
                bool wasOn = rod.IsOn;
                rod.IsOn = false;
                if (rod.IsStarted) rod.Stop();
                CombatMemory.RecordToggle(unit, rod, false, wasOn);
                Main.Verbose($"[Rod] {unit.CharacterName}: {rod.Name} off ({reason})");
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Rod] {unit.CharacterName}: {rod.Name} off: {ex.Message}");
            }
        }

        /// <summary>
        /// Every rod the AI switched on goes off, except <paramref name="keep"/> (the rod of the cast about to be issued).
        /// Runs whatever the toggle setting: switching the AI's own rod off is always safe.
        /// </summary>
        private static void SettleRods(UnitEntityData unit, ActivatableAbility keep)
        {
            if (unit?.ActivatableAbilities == null || s_UnitsWithAiRod.Count == 0 || !s_UnitsWithAiRod.Contains(unit.UniqueId)) return;
            bool anyLeft = false;
            foreach (var toggle in unit.ActivatableAbilities.Enumerable)
            {
                if (RodMechanicsOf(toggle?.Blueprint) == null) continue;
                bool on = toggle.IsOn || toggle.IsStarted;
                bool ai = on && CombatMemory.AiSwitchedOn(unit, toggle);
                if (MetamagicRodRules.SwitchOff(ai, on, toggle == keep))
                    SwitchRodOff(unit, toggle, keep == null ? "before the next decision" : "another action");
                else if (ai) anyLeft = true;
            }
            if (!anyLeft) s_UnitsWithAiRod.Remove(unit.UniqueId);
        }
    }
}
