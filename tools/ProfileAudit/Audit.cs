// The AI's own readers (AbilityProfile, BuffPartsReader, BuffEffectAnalyzer) run on every ability blueprint, and the
// engine's choices that depend only on the blueprint are repeated here (TacticalEngine.EvaluateAbility's target sides,
// ScoreAbility's value paths, BuffQuality's fallback). What depends on a unit or the fight (immunity, range, HP) is not.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class Audit
    {
        /// <summary>Where each blueprint was read from (relative to its dump folder).</summary>
        public static readonly Dictionary<SimpleBlueprint, string> Paths = new Dictionary<SimpleBlueprint, string>();

        /// <summary>★ summon-kit inventory: blueprints read from a --supplement folder (not from a dump folder).</summary>
        public static readonly HashSet<SimpleBlueprint> Supplement = new HashSet<SimpleBlueprint>();

        /// <summary>
        /// ★ summon-kit inventory: one ability's verdict by the same reading as the report's rows (the readers' result on
        /// the blueprint alone; nothing a unit or a fight decides). Pass <paramref name="isItem"/> = true when evaluating
        /// an item's cast/use power (TacticalEngine.BuffQuality uses ability.SourceItem != null).
        /// </summary>
        private static readonly System.Reflection.MethodInfo s_SoulBondOf =
            typeof(TacticalEngine).GetMethod("SoulBondOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        /// <summary>★ M4 follow-up: the engine's soul-bond reading of <paramref name="bp"/> (null when it is not one).</summary>
        internal static object SoulBondOf(BlueprintAbility bp) => s_SoulBondOf?.Invoke(null, new object[] { bp });

        internal static object BondField(object bond, string name) =>
            bond?.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                                           System.Reflection.BindingFlags.Public)?.GetValue(bond);

        internal static Row VerdictOf(BlueprintAbility bp, bool isItem = false)
        {
            var row = new Row { Name = bp.name, Bp = bp, Path = Paths.TryGetValue(bp, out var path) ? path : "?" };
            try { Classify(bp, row, isItem); }
            catch (Exception ex) { row.Verdict = "error"; row.Detail = $"{ex.GetType().Name}: {ex.Message}"; }
            return row;
        }

        /// <summary>★ summon-kit inventory: one activatable ability's verdict, as in the report's rows.</summary>
        internal static Row VerdictOf(Kingmaker.UnitLogic.ActivatableAbilities.BlueprintActivatableAbility bp)
        {
            var engine = typeof(TacticalEngine);
            var modeOf = engine.GetMethod("ModeOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var profileOf = engine.GetMethod("ProfileOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var row = new Row { Name = bp.name, Path = Paths.TryGetValue(bp, out var path) ? path : "?" };
            try { ClassifyToggle(bp, row, modeOf, profileOf); }
            catch (Exception ex) { row.Verdict = "toggle error"; row.Detail = (ex.InnerException ?? ex).Message; }
            return row;
        }

        internal sealed class Row
        {
            public string Name, Path, Verdict, Detail;
            public BlueprintAbility Bp;
        }

        private static List<SimpleBlueprint> s_All;
        private static HashSet<BlueprintBuff> s_CasterSideMarkBuffs;

        private static Dictionary<BlueprintAbility, BlueprintAbility> s_ExpiryPayloads;

        /// <summary>★ v0.9.0 M4.3: blasts other abilities cast when their glow ends (AbilityProfile.DelayedControlBurst).</summary>
        private static Dictionary<BlueprintAbility, BlueprintAbility> GetExpiryPayloads()
        {
            if (s_ExpiryPayloads != null) return s_ExpiryPayloads;
            var map = new Dictionary<BlueprintAbility, BlueprintAbility>();
            if (s_All != null)
            {
                foreach (var a in s_All.OfType<BlueprintAbility>())
                {
                    if (a.Range != AbilityRange.Personal) continue;
                    try
                    {
                        if (SummonEffectsCheck.Property(AbilityProfile.Get(a), "DelayedControlBurst") is BlueprintAbility payload && !map.ContainsKey(payload))
                            map[payload] = a;
                    }
                    catch { }
                }
            }
            return s_ExpiryPayloads = map;
        }

        private static HashSet<BlueprintBuff> GetCasterSideMarkBuffs()
        {
            if (s_CasterSideMarkBuffs != null) return s_CasterSideMarkBuffs;
            var set = new HashSet<BlueprintBuff>();
            if (s_All != null)
            {
                foreach (var bp in s_All.OfType<BlueprintScriptableObject>())
                {
                    if (bp.ComponentsArray == null) continue;
                    foreach (var comp in bp.ComponentsArray)
                    {
                        if (comp is Kingmaker.Designers.Mechanics.Facts.ACBonusAgainstBuffOwner ac &&
                            ac.CheckedBuff != null && ac.Bonus > 0)
                            set.Add(ac.CheckedBuff);
                    }
                }
            }
            return s_CasterSideMarkBuffs = set;
        }

        public static void Run(List<SimpleBlueprint> all, string output)
        {
            s_All = all;
            s_CasterSideMarkBuffs = null;
            s_ExpiryPayloads = null;
            var rows = new List<Row>();
            int errors = 0;
            foreach (var bp in all.OfType<BlueprintAbility>())
            {
                if (bp.name != null && bp.name.Contains("Cutscene")) continue;
                if (bp.HasVariants) continue;   // its variants are counted (AbilityDiscovery.Gather)
                var row = new Row { Name = bp.name, Bp = bp, Path = Paths.TryGetValue(bp, out var path) ? path : "?" };
                try { Classify(bp, row, false); }
                catch (Exception ex)
                {
                    row.Verdict = "error"; row.Detail = $"{ex.GetType().Name}: {ex.Message}"; errors++;
                    if (errors <= 3) Console.WriteLine($"{bp.name}: {ex}");
                }
                rows.Add(row);
            }
            // Activatable abilities: an attack mode (TacticalEngine.ModeOf) or a toggle (TacticalEngine.ProfileOf), as the engine reads them.
            var engine = typeof(TacticalEngine);
            var modeOf = engine.GetMethod("ModeOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var profileOf = engine.GetMethod("ProfileOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            foreach (var bp in all.OfType<Kingmaker.UnitLogic.ActivatableAbilities.BlueprintActivatableAbility>())
            {
                var row = new Row { Name = bp.name, Path = Paths.TryGetValue(bp, out var path) ? path : "?" };
                try { ClassifyToggle(bp, row, modeOf, profileOf); }
                catch (Exception ex) { row.Verdict = "toggle error"; row.Detail = (ex.InnerException ?? ex).Message; errors++; }
                rows.Add(row);
            }
            // ★ v0.3.23 (Carnage task): features whose kill-fired Demoralize area the engine recognises
            // (TacticalEngine.ShapeOf, private: by reflection) - Dreadful Carnage's free Dazzling Display.
            var shapeOf = engine.GetMethod("ShapeOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (shapeOf == null) throw new MissingMethodException("TacticalEngine.ShapeOf");
            foreach (var bp in all.OfType<Kingmaker.Blueprints.Classes.BlueprintFeature>())
            {
                object shape;
                try { shape = shapeOf.Invoke(null, new object[] { bp }); }
                catch (Exception ex) { rows.Add(new Row { Name = bp.name, Path = Paths.TryGetValue(bp, out var p0) ? p0 : "?", Verdict = "kill trigger error", Detail = (ex.InnerException ?? ex).Message }); errors++; continue; }
                if (shape == null) continue;
                var t = shape.GetType();
                var spell = t.GetField("Spell")?.GetValue(shape) as BlueprintAbility;
                rows.Add(new Row
                {
                    Name = bp.name, Path = Paths.TryGetValue(bp, out var p1) ? p1 : "?", Verdict = "kill trigger: free demoralize area",
                    Detail = $"casts {spell?.name} within {t.GetField("Radius")?.GetValue(shape):0.##} m" +
                             ((bool)(t.GetField("CheckWeapon")?.GetValue(shape) ?? false) ? ", one weapon type only" : "")
                });
            }
            using (var w = new StreamWriter(output))
            {
                w.WriteLine($"abilities: {rows.Count}, errors: {errors}");
                foreach (var g in rows.GroupBy(r => r.Verdict.Split(':')[0]).OrderByDescending(g => g.Count()))
                    w.WriteLine($"{g.Count(),6}  {g.Key}");
                w.WriteLine();
                foreach (var g in rows.GroupBy(r => r.Verdict).OrderBy(g => g.Key))
                    w.WriteLine($"{g.Count(),6}  {g.Key}");
                w.WriteLine();
                foreach (var r in rows.OrderBy(r => r.Verdict).ThenBy(r => r.Name))
                    w.WriteLine($"{r.Verdict} | {r.Path} | {r.Name} | {r.Detail}");
            }
            Console.WriteLine($"abilities {rows.Count}, errors {errors} -> {output}");
        }

        private static object Field(object o, string name) => o?.GetType().GetField(name)?.GetValue(o);
        // ★ v0.3.22 (tooling repair): the scoped infusion selection's own blueprint reader
        // (TacticalEngine.DescribeInfusion, private: by reflection). Its Unsupported reason withholds a substance infusion.
        private static readonly System.Reflection.MethodInfo DescribeInfusion =
            typeof(TacticalEngine).GetMethod("DescribeInfusion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        /// <summary>What the reader leaves unread, a caster's own facts' marked (they count only for a caster that has them).</summary>
        private static IEnumerable<string> AllUnread(BuffPartList read) =>
            read.Unread.Concat(read.CasterUnread.Select(u => u.Value + " (caster's)"));

        private static void ClassifyToggle(Kingmaker.UnitLogic.ActivatableAbilities.BlueprintActivatableAbility bp, Row row,
                                           System.Reflection.MethodInfo modeOf, System.Reflection.MethodInfo profileOf)
        {
            if (bp.HiddenInUI) { row.Verdict = "toggle not managed: hidden"; return; }
            // ★ v0.3.22 (tooling repair): substance infusions are chosen per blast by TacticalEngine.AddInfusionChoice,
            // not as toggles; the engine withholds the ones its reader marks Unsupported.
            if (bp.Group == Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityGroup.SubstanceInfusion && bp.Buff != null)
            {
                if (DescribeInfusion == null) throw new MissingMethodException("TacticalEngine.DescribeInfusion");
                var description = DescribeInfusion.Invoke(null, new object[] { bp.Buff });
                if (description == null) throw new InvalidOperationException("DescribeInfusion returned no description");
                // The description's fields are internal: read them with non-public binding (Field reads public ones).
                object Internal(string name) => description.GetType().GetField(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(description) ?? (name == "Unsupported" || name == "Trigger" || name == "Pierce" || name == "PiercePhysical"
                        ? null : throw new MissingFieldException(description.GetType().FullName, name));
                if (description.GetType().GetField("Unsupported", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Public) == null)
                    throw new MissingFieldException(description.GetType().FullName, "Unsupported");
                var unsupported = Internal("Unsupported") as string;
                bool damage = Internal("DamageGraph") is bool graph && graph;
                row.Verdict = unsupported == null ? "infusion selection: supported" : "infusion selection: withheld (" + unsupported + ")";
                var trigger = Internal("Trigger") as Kingmaker.UnitLogic.Mechanics.Components.AddKineticistInfusionDamageTrigger;
                var triggerActions = trigger?.Actions?.Actions?.Where(a => a != null).Select(a => a.GetType().Name).ToArray();
                row.Detail = $"buff {bp.Buff.name}; damage graph={damage}; trigger actions=" +
                             (triggerActions == null || triggerActions.Length == 0 ? "none" : string.Join(",", triggerActions)) +
                             (Internal("Pierce") != null ? "; spell-resistance bypass" : "") +
                             (Internal("PiercePhysical") != null ? "; damage-reduction bypass" : "");
                // ★ v0.3.25: a delivery-only infusion (Chain Arrows): the blasts whose ricochet the reader follows.
                if (Internal("Ricochet") is bool ricochet && ricochet)
                {
                    var ricochetOf = typeof(TacticalEngine).GetMethod("RicochetOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                                     ?? throw new MissingMethodException("TacticalEngine.RicochetOf");
                    int blasts = s_All.OfType<BlueprintAbility>().Count(a => ricochetOf.Invoke(null, new object[] { a, bp.Buff }) != null);
                    row.Detail += $"; ricochet on {blasts} blasts";
                    if (blasts == 0) row.Verdict = "infusion selection: supported but no blast carries its ricochet";
                }
                return;
            }
            // ★ v0.9.0 M4.1: a metamagic rod is switched on for the one cast it improves (TacticalEngine.CoupleMetamagicRods).
            var rod = TacticalEngine.RodMechanicsOf(bp);
            if (rod != null)
            {
                var valued = Kingmaker.UnitLogic.Abilities.Metamagic.Empower | Kingmaker.UnitLogic.Abilities.Metamagic.Maximize |
                             Kingmaker.UnitLogic.Abilities.Metamagic.Persistent | Kingmaker.UnitLogic.Abilities.Metamagic.Extend |
                             Kingmaker.UnitLogic.Abilities.Metamagic.Intensified | Kingmaker.UnitLogic.Abilities.Metamagic.Quicken |
                             (Kingmaker.UnitLogic.Abilities.Metamagic)MetamagicRodRules.AnyPiercing;
                // ★ M4 follow-up: Selective, Reach and Bolstered by scoring the cast as the rod makes it (TacticalEngine.AddRodProbes).
                row.Verdict = (rod.Metamagic & valued) != 0 ? "metamagic rod: switched on for the cast it improves"
                    : (rod.Metamagic & TacticalEngine.ProbeMetamagic) != 0
                        ? "metamagic rod: switched on for the cast it improves (scored as cast with " + rod.Metamagic + ")"
                    : "metamagic rod: not valued (" + rod.Metamagic + " changes no number of a cast's value)";
                row.Detail = $"{rod.Metamagic}, spell level <= {rod.MaxSpellLevel}" +
                             (rod.AbilitiesWhiteList.Count() > 0 ? $", {rod.AbilitiesWhiteList.Count()} listed abilities" : "");
                return;
            }
            var mode = modeOf.Invoke(null, new object[] { bp });
            var modeExcluded = Field(mode, "Excluded") as string;
            if (modeExcluded == null) { row.Verdict = "toggle valued: attack/move mode " + Field(mode, "Kind"); return; }
            var toggle = profileOf.Invoke(null, new object[] { bp });
            var excluded = Field(toggle, "Excluded") as string;
            if (excluded != null)
            {
                row.Verdict = "toggle not managed: " + excluded;
                row.Detail = "as a mode: " + modeExcluded;
                // ★ v1.0.4: which part keeps it out of the AI's hands.
                if (bp.Buff != null)
                {
                    var own = AllUnread(BuffPartsReader.Read(bp.Buff)).Distinct().ToList();
                    row.Detail += own.Count > 0 ? " / not read: " + string.Join(", ", own.Take(6)) : " / read: " + BuffPartsReader.Read(bp.Buff).Parts.Count + " parts";
                }
                return;
            }
            // ★ v1.0.4 (author request): arrows, bond properties and weapon choices are priced on the attack they change.
            string instant = Field(toggle, "Instant")?.ToString();
            if (instant == "Weapon" || instant == "Property")
            {
                var property = bp.Buff.GetComponent<Kingmaker.UnitLogic.FactLogic.AddBondProperty>()?.Enchant;
                var source = (Kingmaker.Blueprints.BlueprintScriptableObject)property ?? bp.Buff;
                bool worn = property != null && (property is Kingmaker.Blueprints.Items.Ecnchantments.BlueprintArmorEnchantment);
                if (worn)
                {
                    var worth = BuffPartsReader.ReadArmorEnchantment(property);
                    row.Verdict = worth.Parts.Count > 0 ? "toggle valued: a property chosen before the bond is cast" : "toggle nothing: armour property not read";
                    row.Detail = $"{property.name} (cost {property.EnchantmentCost}), parts: " + string.Join("; ", worth.Parts.Select(x => x.ToString()).Take(6)) +
                                 (worth.Unread.Count > 0 ? " | unread: " + string.Join(",", worth.Unread.Distinct()) : "");
                    return;
                }
                string effect = CombatMath.DescribeWeaponEffect(source, out var effectUnread);
                row.Verdict = effect == null ? "toggle nothing: weapon effect not read"
                    : instant == "Property" ? "toggle valued: a property chosen before the bond is cast" : "toggle valued: on the attacks it improves";
                row.Detail = (property != null ? $"{property.name} (cost {property.EnchantmentCost}), " : "") + effect +
                             (effectUnread.Count > 0 ? " | unread: " + string.Join(",", effectUnread.Distinct()) : "");
                return;
            }
            // ★ v1.0.4 (author request): TacticalEngine.StandingToggles.cs.
            string standing = instant == "Element" ? "the element its caster's spells do most with"
                : instant == "Bombs" ? "with the bomb, by the bombs left and the fight"
                : instant == "ShieldBash" ? "by the attack routine with and without it"
                : instant == "Injury" ? "with the sneak attack that carries it, one of its group"
                : instant == "Standing" ? "free, on where it can work (what is read of it priced)" : null;
            if (standing != null) { row.Verdict = "toggle valued: " + standing; row.Detail = instant; return; }
            var buffs = new List<BlueprintBuff>();
            if (Field(toggle, "SelfBuff") is BlueprintBuff self) buffs.Add(self);
            if (Field(toggle, "AreaBuffs") is List<BlueprintBuff> area) buffs.AddRange(area);
            var parts = buffs.SelectMany(b => BuffPartsReader.Read(b).Parts).ToList();
            var unread = buffs.SelectMany(b => AllUnread(BuffPartsReader.Read(b))).Distinct().ToList();
            row.Detail = "parts: " + string.Join("; ", parts.Select(x => x.ToString()).Distinct().Take(8)) +
                         (unread.Count > 0 ? " | unread: " + string.Join(",", unread.Take(5)) : "");
            // ★ v1.0.3 (mods): read, and worth nothing in a fight (skill checks).
            if (parts.Count > 0 && parts.All(x => x.Kind == BuffPartKind.NoCombatValue)) row.Verdict = "toggle nothing: only helps outside a fight";
            else if (parts.Any(x => x.Kind != BuffPartKind.ForbidsSpells)) row.Verdict = "toggle valued: buff parts";
            else if (Field(toggle, "AreaEnemies") is bool onEnemies && onEnemies &&
                     (buffs.Any(b => (bool)IsHarmfulBuff.Invoke(null, new object[] { b })) ||
                      Field(toggle, "Hits") is System.Collections.ICollection hits && hits.Count > 0))
                row.Verdict = "toggle valued: harmful area";   // ★ v1.0.3 review5: TacticalEngine.HarmfulAreas.cs
            else
            {
                var best = buffs.Select(BuffEffectAnalyzer.Analyze).Where(a => a.Recognized).Select(a => a.CombatValue).DefaultIfEmpty(0f).Max();
                row.Verdict = best > 0f ? "toggle GUESSED: buff by old quality" : "toggle nothing: buff not read";
            }
        }

        private static void Classify(BlueprintAbility bp, Row row, bool isItem = false)
        {
            if (bp.GetComponent<AbilityKineticBlade>() != null) { row.Verdict = "not offered: kinetic blade internal"; return; }
            var p = AbilityProfile.Get(bp);
            if (p == null) { row.Verdict = "error"; row.Detail = "no profile"; return; }
            var parts = new List<string>();

            // ★ v1.0.6 review2 (Chronomancy): what the engine keeps apart from ordinary scoring, by the same questions it asks.
            var time = CompanionAI_Pathfinder.Analysis.TimeSpells.KindOf(bp);
            if (time != CompanionAI_Pathfinder.Analysis.TimeSpells.Kind.None) { row.Verdict = "valued: time spell (" + time + ")"; return; }
            if (p.SuspendsForGood) { row.Verdict = "nothing: left to the player (it leaves a creature nobody can hurt)"; return; }
            if (SummonEffectsCheck.Property(p, "TeleportDelivery") != null)
            {
                row.Verdict = "valued: native teleport approach";
                row.Detail = "existing weapon approach, checked traveller landings";
                return;
            }
            if (SummonEffectsCheck.Property(p, "DelayedControlBurst") is BlueprintAbility delayed)
            {
                // ★ v0.9.0 M4.3: TacticalEngine.EvaluateDelayedBurst - the blast's value now, only when every unit on the
                // caster's side it could reach is certainly beyond it when it goes off (DelayedBurstRules.ClearDistance).
                row.Verdict = "valued: delayed blast, only when every ally is certainly out of its reach";
                row.Detail = "expiration callback " + delayed.name + "; worth its blast now x the enemies that stay";
                return;
            }
            // ★ M4 follow-up: TacticalEngine.ScoreSoulBond - the bond's guard, save penalty and release heal on a failed save,
            // its timed control on a passed one (Kalavakus' Enslave Soul).
            if (SoulBondOf(bp) is object bond)
            {
                row.Verdict = "valued: soul bond (bound on a failed save, its timed control on a passed save)";
                row.Detail = "bond " + (BondField(bond, "Bond") as Kingmaker.Blueprints.SimpleBlueprint)?.name +
                             $", attack {BondField(bond, "AttackPenalty")}, saves {BondField(bond, "SavePenalty")} " +
                             $"against {(BondField(bond, "AgainstFact") as Kingmaker.Blueprints.SimpleBlueprint)?.name}; " +
                             $"release heal {BondField(bond, "ReleaseHeal")}";
                return;
            }
            if (bp.Range == AbilityRange.Personal && GetExpiryPayloads().TryGetValue(bp, out var owner))
            {
                // ★ v0.9.0 M4.3: TacticalEngine.IsExpiryPayload - the game casts it when the other ability's glow ends.
                row.Verdict = "not offered: expiry payload";
                row.Detail = "cast by the end of " + owner.name;
                return;
            }

            // --- EvaluateAbility: the sides it may be aimed at ---
            if (p.IsCharge) { row.Verdict = "valued: by the rules (charge)"; return; }
            if (p.IsResurrection)
            {
                if (p.ResurrectionKillsAfter)
                {
                    row.Verdict = "nothing: temporary reanimation kills target when buff expires (worth 0)";
                    row.Detail = "ResurrectionKillsAfter (Deactivated ContextActionKill)";
                }
                else
                {
                    row.Verdict = "valued: combat resurrection (setting-gated)";
                    row.Detail = p.ResurrectionFullRestore ? "full restore" : $"partial restore (ResultHealth={p.ResurrectionResultHealth:0.##})";
                }
                return;
            }
            // ★ v1.0.6 review3: another mod's own action, valued by the engine itself (TacticalEngine.ModActions.cs).
            if (p.ModUse != ModUse.None && !p.IsModAttack) { row.Verdict = $"valued: by the rules (another mod's {p.ModUse})"; return; }
            if (p.IsAreaDismiss) { row.Verdict = "valued: by the rules (area dismiss)"; return; }
            bool selfOnly = bp.Range == AbilityRange.Personal;
            bool helpfulOnly = p.HelpfulToAllies && !p.HarmfulEffects && !p.DealsDamage && !p.Dispels;
            bool harmfulOnly = (p.HarmfulEffects || p.DealsDamage || p.IsWeaponAttack || p.Maneuvers.Count > 0) && !p.HelpfulToAllies && p.Heals.Count == 0;
            bool enemies, allies, self;
            if (selfOnly)
            {
                self = !harmfulOnly || p.IsAoE || p.ModActsFromCaster;
                enemies = false;
                allies = self && p.IsAoE;
            }
            else
            {
                enemies = !helpfulOnly && (bp.CanTargetEnemies || (bp.CanTargetPoint && (p.HarmfulEffects || p.DealsDamage || p.Dispels)));
                allies = !harmfulOnly && (bp.CanTargetFriends || bp.CanTargetSelf);
                if (!allies && !harmfulOnly && bp.CanTargetPoint && !bp.CanTargetEnemies && p.IsAoE &&
                    (p.TargetBuffs.Count > 0 || p.Heals.Count > 0 || p.RemovesAnything))
                    allies = true;
                self = !harmfulOnly && bp.CanTargetSelf;
                if (p.Heals.Count > 0 && bp.CanTargetFriends) allies = true;
                if (harmfulOnly && p.IsAoE && bp.CanTargetSelf && !bp.CanTargetEnemies && !bp.CanTargetPoint) { self = true; selfOnly = true; }
            }
            if (!enemies && !allies && !self && p.Summons && bp.CanTargetPoint) self = true;   // SummonPoint
            if (selfOnly && self && p.IsAoE)
            {
                // an area around the caster reaches both sides it is meant for
                // ★ v0.9.0 M4.3: as ScoreAbility values its enemy recipients - control and randomized outcomes count even
                // without a harmful flag (the S1 inventory's personal-area labels disagreed with the runtime there).
                enemies = p.AoETargets != TargetType.Ally && (p.HarmfulEffects || p.DealsDamage || p.Maneuvers.Count > 0 || p.IsWeaponAttack ||
                                                              p.ControlStrength != ControlStrength.None || HasRandomizedOutcomes(p));
                allies = p.AoETargets != TargetType.Enemy;
            }
            if (self && p.ModActsFromCaster && p.IsModAttack) { enemies = true; self = false; }   // Whirlwind: made from where the unit stands
            if (!enemies && !allies && !self)
            {
                row.Verdict = "NEVER OFFERED: no side to aim at";
                row.Detail = $"flags: toEnemy={p.HarmfulToEnemies} harmfulBuffs={p.AppliesHarmfulBuffs} helpful={p.HelpfulToAllies} dmg={p.DealsDamage} aoe={p.IsAoE} " +
                             $"onEnemy={bp.EffectOnEnemy} onAlly={bp.EffectOnAlly} tbuffs=[{string.Join(",", p.TargetBuffs.Select(b => b.name + (b.Harmful ? "(H)" : "")).Take(3))}] " +
                             $"cbuffs=[{string.Join(",", p.CasterBuffs.Select(b => b.name).Take(2))}] harmfulOnly={harmfulOnly} helpfulOnly={helpfulOnly} enemies?{bp.CanTargetEnemies} friends?{bp.CanTargetFriends} self?{bp.CanTargetSelf} point?{bp.CanTargetPoint} range={bp.Range}";
                return;
            }

            // --- ScoreAbility: what each side values ---
            var modelled = new List<string>();
            var guessed = new List<string>();
            zeroBuff = null;
            if (enemies)
            {
                if (p.DealsDamage) modelled.Add("damage");
                if (p.Maneuvers.Count > 0) modelled.Add("maneuver");
                if (p.IsWeaponAttack) modelled.Add("weapon attack");
                if (p.GunShot != GunShotKind.None) modelled.Add($"gunslinger deed {p.GunShot}");
                if (p.MeleeAttack != null && !p.OnlyMeleeAttack) modelled.Add("melee attack");
                // ★ damage over time (docs/PERIODIC_DAMAGE.md): every target buff a priced damage carrier - no control to guess.
                bool carriersOnly = (bool)typeof(CompanionAI_Pathfinder.Tactics.TacticalEngine)
                    .GetMethod("CarriersOnly", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(null, new object[] { p });
                if (carriersOnly) modelled.Add("damage over time");
                else if (p.TargetBuffs.Count > 0 || p.Pit != null || HasRandomizedOutcomes(p))
                {
                    bool hasRandom = HasRandomizedOutcomes(p);
                    bool mark = !p.HarmfulEffects && p.ControlStrength == ControlStrength.None;
                    if (mark && p.IsAoE) { }
                    else if (p.ControlStrength != ControlStrength.None) modelled.Add($"control {p.ControlStrength}");
                    else if (SummonEffectsCheck.Property(p, "AttackMark") != null) modelled.Add("caster weapon mark");
                    else if (SummonEffectsCheck.Property(p, "WorstOfTwoAttacks") != null) modelled.Add("worse of two attack rolls");
                    else if (SummonEffectsCheck.Property(p, "RedirectCarrier") != null) modelled.Add("chance to redirect an attack");
                    else if (p.TargetBuffs.Any(GetCasterSideMarkBuffs().Contains)) modelled.Add("caster-side defensive mark");
                    else if (!mark)
                    {
                        bool poison = p.TargetBuffs.Any(CombatMath.HasPoisonStatDamage);
                        bool benefit = (p.TargetBuffs.Count > 0 || !hasRandom) && p.DealsDamage && p.TargetBuffs.All(SummonEffectsCheck.IsBenefitCarrier);
                        bool revealOnly = p.TargetBuffs.Count > 0 && p.TargetBuffs.All(b => OnlyRevealUtility != null && (bool)OnlyRevealUtility.Invoke(null, new object[] { b }));
                        bool activatedCtrl = p.TargetBuffs.Any(b => CarrierKindOf(b) == "ActivatedControl");
                        bool scheduledRound = p.TargetBuffs.Any(b => CarrierKindOf(b) == "ScheduledRound");
                        bool antiHeal = p.TargetBuffs.Any(b => CarrierKindOf(b) == "AntiHeal");
                        bool attackNearest = p.TargetBuffs.Any(b => BuffHasAttackNearestOnly != null && (bool)BuffHasAttackNearestOnly.Invoke(null, new object[] { b }));
                        bool favoredMark = bp.Type == AbilityType.Spell && !p.DealsDamage && p.Heals.Count == 0 &&
                                           p.TargetBuffs.Count > 0 && p.TargetBuffs.All(IsEmptyBuff);
                        var penalties = new[] { BuffPartKind.Attack, BuffPartKind.Damage, BuffPartKind.ArmorClass, BuffPartKind.Saves,
                                                BuffPartKind.ConditionalSaves, BuffPartKind.Strength, BuffPartKind.Dexterity,
                                                BuffPartKind.Constitution, BuffPartKind.MentalStat, BuffPartKind.OwnMissChance,
                                                BuffPartKind.WorseAttacks, BuffPartKind.ForbidsSpells, BuffPartKind.EnergyVulnerability,
                                                BuffPartKind.EnergyOpened, BuffPartKind.DamageTaken, BuffPartKind.CritConfirmArmor };
                        bool readable = p.TargetBuffs.SelectMany(b => BuffPartsReader.Read(b).Parts).Any(x => penalties.Contains(x.Kind));
                        if (hasRandom) modelled.Add("randomized enemy control");
                        if (poison) modelled.Add("stat damage (native interval)");
                        else if (benefit) modelled.Add("recipient temporary HP offsets damage");
                        else if (activatedCtrl) modelled.Add("activated/periodic control carrier");
                        else if (scheduledRound) modelled.Add("round-scheduled damage and control");
                        else if (antiHeal) modelled.Add("anti-healing spell resistance");
                        else if (revealOnly) modelled.Add("concealment removal (reveal)");
                        else if (readable && p.TargetBuffs.Any(b => BuffPartsReader.Read(b).Unread.Count > 0))
                            modelled.Add("debuff by its penalties (at least 0.25: some unread)");
                        else if (readable) modelled.Add("debuff by its penalties");
                        else if (attackNearest) modelled.Add("attack-nearest redirect");
                        else if (favoredMark) modelled.Add("favored-enemy mark (0 without matching feature)");
                        else if (!hasRandom) guessed.Add("debuff (0.25 of worth)");
                    }
                    else if (hasRandom) modelled.Add("randomized enemy control");
                    else guessed.Add("mark (0.15 of worth)");
                    if (p.ControlStrength == ControlStrength.None)
                        parts.Add("enemy-buff components: " + string.Join(",", p.TargetBuffs.SelectMany(b => b.ComponentsArray ?? new BlueprintComponent[0])
                                                                                .Where(c => c != null).Select(c => c.GetType().Name).Distinct()));
                }
            }
            {
                if ((allies || self) && p.Heals.Count > 0) modelled.Add("heal");
                // ScoreAbility: a buff on the caster counts whatever the target; the target's buffs only on a friend
                bool appliesHelpful = !p.HarmfulEffects || p.HelpfulToAllies
                    ? ((allies || self) && p.TargetBuffs.Count > 0) || p.CasterBuffs.Count > 0
                    : p.CasterBuffs.Count > 0;
                // TacticalEngine.Boosters.cs: a buff spent by the next spell is valued by what it adds to that spell.
                if (SpellBoostOf?.Invoke(null, new object[] { p, null, null }) != null)
                {
                    modelled.Add("next-spell boost");
                    appliesHelpful = false;
                }
                // TacticalEngine.Auras.cs: an aura the AI reads is valued by what it gives; its carrier alone is no buff.
                string aura = AuraReading?.Invoke(null, new object[] { p }) as string;
                if (aura != null) { modelled.Add("aura"); parts.Add("aura " + aura); }
                if (appliesHelpful && !p.DealsDamage && !p.IsCleanse && !p.HealsBurn)
                {
                    var buffs = (p.TargetBuffs.Count > 0 && (allies || self) ? p.TargetBuffs : p.CasterBuffs)
                        .Where(b => !(aura != null && p.Auras.Any(a => a.Carrier == b) && !BuffPartsReader.Read(b).Any))
                        .ToList();
                    if (buffs.Count > 0) BuffVerdict(bp, p, buffs, modelled, guessed, parts, isItem);
                }
                if ((allies || self) && p.RemovesAnything) modelled.Add("cleanse");
                if ((allies || self) && p.RestoresStatsOrLevels) modelled.Add("restore");
                if (p.Extensions.Count > 0) modelled.Add("extends");
            }
            if (p.Summons) modelled.Add("summon");
            if (p.Dispels || p.RemovesBuffs) modelled.Add(p.Dispels ? "dispel" : "removal");
            bool verifiable = p.DealsDamage || p.Heals.Count > 0;
            if (modelled.Count == 0 && guessed.Count == 0 && !verifiable && p.Enchants)
                guessed.Add(p.WeaponEnchants.Count > 0 ? "enchantment (read: see parts)" : "enchant (spell-level guess)");
            if (p.WeaponEnchants.Count > 0 && (allies || self))
            {
                var ep = EnchantmentParts(p);
                if (ep.Count > 0) { modelled.Add("weapon enchantment"); parts.AddRange(ep); guessed.Remove("enchantment (read: see parts)"); }
            }

            row.Detail = (parts.Count > 0 ? "parts: " + string.Join("; ", parts.Distinct().Take(8)) + " | " : "") +
                         $"sides: {(enemies ? "enemy " : "")}{(allies ? "ally " : "")}{(self ? "self" : "")}";
            if (p.ReleasesGrapple)   // ★ G2: valued in combat by the hold it ends (TacticalEngine.GrappleReleaseValue)
                row.Verdict = "valued: lets go of a grapple (by the hold it ends)";
            else if (modelled.Count == 0 && SummonEffectsCheck.Property(p, "RefundsActions") is true)   // ★ v1.0.3 (mods)
                row.Verdict = "valued: a new turn's actions";
            else if (modelled.Count == 0 && SummonEffectsCheck.Property(p, "PlainBurnHeal") is int healed && healed > 0)
                row.Verdict = "valued: heals burn";
            else if (modelled.Count > 0)
                row.Verdict = "valued: " + string.Join(", ", modelled.Distinct()) + (guessed.Count > 0 ? " (+ guessed " + string.Join(", ", guessed) + ")" : "");
            else if (guessed.Count > 0)
                row.Verdict = "GUESSED: " + string.Join(", ", guessed.Distinct());
            else if (zeroBuff != null)
                row.Verdict = "nothing: " + zeroBuff;
            else if (!p.HasDetectableEffect)
                row.Verdict = "nothing: effect not understood";
            else
                row.Verdict = "nothing: its effects are on a side it is not aimed at";
        }

        /// <summary>TacticalEngine: AppraiseBuff when any part is read (anything except ForbidsSpells alone) or when
        /// BuffEnchantArmor provides equipment parts, else BuffQuality (BuffEffectAnalyzer, enchant 0.8, unrecognised 0.5
        /// unless a limited use or an item, 0.05 a marker unless an item).</summary>
        [ThreadStatic] private static string zeroBuff;

        private static readonly System.Reflection.MethodInfo IsHarmfulBuff =
            typeof(CompanionAI_Pathfinder.Tactics.AbilityProfile).GetMethod("IsHarmfulBuff", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null, new[] { typeof(Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff) }, null);

        private static readonly System.Reflection.MethodInfo HasHarmfulFactActions =
            typeof(CompanionAI_Pathfinder.Tactics.AbilityProfile).GetMethod("HasHarmfulFactActions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null, new[] { typeof(Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff) }, null);

        private static readonly System.Reflection.MethodInfo SpellBoostOf =
            typeof(CompanionAI_Pathfinder.Tactics.TacticalEngine).GetMethod("SpellBoostOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        private static readonly System.Reflection.MethodInfo AuraReading =
            typeof(CompanionAI_Pathfinder.Tactics.TacticalEngine).GetMethod("AuraReading", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        private static readonly System.Reflection.MethodInfo OnlyRevealUtility =
            typeof(CompanionAI_Pathfinder.Tactics.TacticalEngine).GetMethod("OnlyRevealUtility", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        private static readonly System.Reflection.MethodInfo CarrierPlanOf =
            typeof(CompanionAI_Pathfinder.Tactics.CombatMath).GetMethod("CarrierPlanOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        private static readonly System.Reflection.FieldInfo CarrierPlanKindField =
            typeof(CompanionAI_Pathfinder.Tactics.CombatMath).GetNestedType("CarrierPlan", System.Reflection.BindingFlags.NonPublic)
                ?.GetField("Kind", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private static readonly System.Reflection.MethodInfo BuffHasAttackNearestOnly =
            typeof(CompanionAI_Pathfinder.Tactics.AbilityProfile).GetMethod("BuffHasAttackNearestOnly", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        private static readonly System.Reflection.FieldInfo RandomizedOutcomesField =
            typeof(CompanionAI_Pathfinder.Tactics.AbilityProfile).GetField("RandomizedOutcomes", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private static string CarrierKindOf(BlueprintBuff b)
        {
            if (b == null || CarrierPlanOf == null || CarrierPlanKindField == null) return null;
            var plan = CarrierPlanOf.Invoke(null, new object[] { b });
            return plan != null ? CarrierPlanKindField.GetValue(plan)?.ToString() : null;
        }

        private static bool HasRandomizedOutcomes(AbilityProfile p)
            => RandomizedOutcomesField?.GetValue(p) is System.Collections.ICollection c && c.Count > 0;

        private static bool IsEmptyBuff(BlueprintBuff b)
            => b != null && (b.ComponentsArray == null || b.ComponentsArray.All(c => c == null));

        private static void BuffVerdict(BlueprintAbility bp, AbilityProfile p, List<BlueprintBuff> buffs, List<string> modelled,
                                        List<string> guessed, List<string> parts, bool isItem = false)
        {
            var forms = buffs.Select(b => b?.GetComponent<Kingmaker.UnitLogic.Buffs.Polymorph>()).Where(f => f != null).ToList();
            if (forms.Count > 0)
            {
                // ★ v0.7.0 review: the engine picks the form branch per recipient (AppraiseShifterForm, KnownFormBranch);
                // a Shifter's level variants (8/15) are one ability with several form buffs, all of them projected.
                if (forms.All(CompanionAI_Pathfinder.Tactics.ShifterFormProjection.Supports))
                    modelled.Add("polymorph form projection");
                else
                    zeroBuff = "polymorph form outside supported natural-weapon projection";
                return;
            }
            var read = buffs.Select(BuffPartsReader.Read).ToList();
            var all = read.SelectMany(r => r.Parts).ToList();
            all.AddRange(EnchantmentPartObjects(p));
            bool hasParts = all.Any(x => x.Kind != BuffPartKind.ForbidsSpells);
            bool armorEnchant = buffs.Any(b => b.GetComponent<Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor>() != null || BuffPartsReader.VestmentOf(b) != null);
            if (!armorEnchant && all.Count > 0 && all.All(x => x.Kind == BuffPartKind.NoCombatValue))   // ★ v1.0.3 (mods)
            {
                zeroBuff = "only helps outside a fight (worth 0)";
                return;
            }
            if (hasParts || armorEnchant)
            {
                if (hasParts) modelled.Add("buff parts");
                if (armorEnchant) modelled.Add("armor enchantment");
                parts.AddRange(all.Select(x => x.ToString()));
                if (armorEnchant) parts.Add("BuffEnchantArmor");
                var unread = read.SelectMany(AllUnread).Distinct().ToList();
                if (unread.Count > 0) parts.Add("unread: " + string.Join(",", unread.Take(4)));
                return;
            }
            // ★ v0.3.28 (codex review): unconditional on-cast burn is limited even without an ability resource.
            // AbilityKineticist.CalculateCost needs a real owner (quiver, infusions, reductions), unavailable here.
            bool limited = bp.GetComponents<AbilityResourceLogic>().Any(l => l.IsSpendResource && l.RequiredResource != null) ||
                           bp.GetComponent<Kingmaker.UnitLogic.Class.Kineticist.AbilityAcceptBurnOnCast>() != null;
            bool unitBurn = bp.GetComponent<Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist>() != null && !limited;
            float best = 0f;
            string why = "";
            bool anyHarmful = false;
            foreach (var b in buffs)
            {
                var a = BuffEffectAnalyzer.Analyze(b);
                if (!a.Recognized && p.IsDayLong(b)) continue;
                bool harmfulActions = !a.Recognized && !p.Enchants &&
                                      HasHarmfulFactActions != null && (bool)HasHarmfulFactActions.Invoke(null, new object[] { b });
                if (harmfulActions) anyHarmful = true;
                float q = ValueModel.BuffFallbackQuality(a.Recognized, a.CombatValue, p.Enchants, a.OnlyUnrecognized, limited, isItem, harmfulActions);
                if (q > best)
                {
                    best = q;
                    why = a.Recognized ? $"analyzer {a.CombatValue:0.##}" : p.Enchants ? "enchant carrier 0.8"
                        : (a.OnlyUnrecognized ? "unread 0.5" : "marker 0.05") +
                          (unitBurn ? "; only if native burn cost is zero, otherwise 0 (requires a real owner)" : "");
                }
            }
            parts.Add("unread: " + string.Join(",", read.SelectMany(AllUnread).Distinct().Take(5)));
            parts.Add("components: " + string.Join(",", buffs.SelectMany(b => b.ComponentsArray ?? new BlueprintComponent[0])
                                                            .Where(c => c != null).Select(c => c.GetType().Name).Distinct()));
            if (best >= 0.5f || (best > 0.05f)) guessed.Add($"buff by old quality ({why})");
            else if (best > 0f) guessed.Add($"buff worth ~0 ({why})");
            else zeroBuff = isItem
                ? (anyHarmful ? "unreadable buff with harmful fact actions (worth 0)" : "unreadable or low-value buff on an item (worth 0)")
                : limited ? "unreadable buff on a limited-use ability (worth 0)"
                : anyHarmful ? "unreadable buff with harmful fact actions (worth 0)"
                : "buff worth 0";
        }

        private static List<string> EnchantmentParts(AbilityProfile p) => EnchantmentPartObjects(p).Select(x => x.ToString()).ToList();

        private static List<BuffPart> EnchantmentPartObjects(AbilityProfile p)
        {
            var list = new List<BuffPart>();
            foreach (var e in p.WeaponEnchants)
                foreach (var en in e.Enchantments)
                    list.AddRange(BuffPartsReader.ReadEnchantment(en).Parts);
            return list;
        }
    }
}
