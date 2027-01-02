using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.JsonSystem;

namespace ProfileAudit
{
    internal static class Program
    {
        /// <summary>The game fills its type-by-guid table at startup; here: every TypeId type of the game's assemblies.</summary>
        private static void RegisterTypes()
        {
            var binder = (GuidClassBinder)Json.Serializer.Binder;
            int n = 0;
            foreach (var asm in new[] { typeof(SimpleBlueprint).Assembly })
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                foreach (var t in types)
                {
                    TypeIdAttribute id;
                    try { id = t.GetCustomAttributes(typeof(TypeIdAttribute), false).Cast<TypeIdAttribute>().SingleOrDefault(); }
                    catch { continue; }
                    if (id == null) continue;
                    binder.AddToCache(t, id.GuidString);
                    n++;
                }
            }
            Console.WriteLine($"types registered: {n}");
            // Display strings, Unity assets (icons, prefabs) and visual curves need the engine; the audit needs none of them.
            var converters = Json.Serializer.Converters;
            for (int i = converters.Count - 1; i >= 0; i--)
            {
                var name = converters[i].GetType().Name;
                if (name == "SharedStringConverter" || name == "UnityObjectConverter" || name == "AnimationCurveConverter" || name == "GradientConverter") converters[i] = new SkipConverter(converters[i]);
            }
        }

        /// <summary>Reads past the value the wrapped converter would turn into a Unity object; null instead.</summary>
        private sealed class SkipConverter : Newtonsoft.Json.JsonConverter
        {
            private readonly Newtonsoft.Json.JsonConverter m_Inner;
            public SkipConverter(Newtonsoft.Json.JsonConverter inner) { m_Inner = inner; }
            public override bool CanConvert(Type objectType) => m_Inner.CanConvert(objectType);
            public override bool CanWrite => false;
            public override object ReadJson(Newtonsoft.Json.JsonReader reader, Type objectType, object existingValue, Newtonsoft.Json.JsonSerializer serializer)
            {
                reader.Skip();
                return null;
            }
            public override void WriteJson(Newtonsoft.Json.JsonWriter writer, object value, Newtonsoft.Json.JsonSerializer serializer) { }
        }

        private static int Main(string[] args)
        {
            // Unity Mod Manager's assembly version differs from the one the mod was built against: load what is there.
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
            {
                var file = Path.Combine(AppContext.BaseDirectory, new System.Reflection.AssemblyName(e.Name).Name + ".dll");
                return File.Exists(file) ? System.Reflection.Assembly.LoadFrom(file) : null;
            };
            AppDomain.CurrentDomain.UnhandledException += (o, e) => Console.WriteLine("UNHANDLED " + e.ExceptionObject);
            bool trace = Environment.GetEnvironmentVariable("PA_TRACE") == "1";
            if (trace)
                AppDomain.CurrentDomain.FirstChanceException += (o, e) =>
                {
                    if (e.Exception is System.Security.SecurityException) Console.WriteLine("FIRST CHANCE at\n" + Environment.StackTrace);
                };
            if (!AuditOptions.TryParse(args, out var options, out var optionError))
            {
                Console.Error.WriteLine(optionError);
                Console.Error.WriteLine("Usage: ProfileAudit [--allow-failures N] [--optional-provider TabletopTweaks-Core.dll] [--blocklist-checks] " +
                                        "[--fusion-coverage report.json] [--supplement <folder>]... [--summon-kit-report <file>] [--summon-unit-list <file>]... [--mod-assembly <dll>]... [--mod-content <dll>] <dump folders...> <report.txt>");
                return 2;
            }
            var output = options.Output;
            var roots = options.Roots;
            if (options.FusionCoverageOutput != null)
                File.WriteAllText(options.FusionCoverageOutput, "{\"status\":\"INCOMPLETE\",\"reason\":\"blueprint load/audit has not completed\"}");
            RegisterTypes();
            var providerLines = new List<string>();
            if (options.OptionalProvider != null)
            {
                try { providerLines = OptionalProviderCheck.Run(options.OptionalProvider); }
                catch (Exception ex)
                {
                    var failure = $"INCOMPLETE: optional provider check failed: {ex.GetType().Name}: {ex.Message}";
                    File.WriteAllText(output, failure + Environment.NewLine + ex);
                    Console.Error.WriteLine(failure);
                    return 1;
                }
                foreach (var line in providerLines) Console.WriteLine(line);
                if (roots.Count == 0)
                {
                    File.WriteAllLines(output, providerLines);
                    return 0;
                }
            }
            var loaded = new Dictionary<BlueprintGuid, SimpleBlueprint>();
            int failed = 0;
            var loadErrors = new List<string>();
            foreach (var root in roots)
                foreach (var file in Directory.EnumerateFiles(root, "*.jbp", SearchOption.AllDirectories))
                {
                    if (trace) { Console.WriteLine("load " + file); Console.Out.Flush(); }
                    try
                    {
                        var w = BlueprintJsonWrapper.Load(file);
                        if (w?.Data == null) throw new InvalidDataException("blueprint wrapper contains no data");
                        loaded[w.Data.AssetGuid] = w.Data;
                        Audit.Paths[w.Data] = Path.GetRelativePath(root, file);
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        loadErrors.Add($"{file}: {ex.GetType().Name}: {ex.Message}" + (trace ? " " + ex : ""));
                    }
                    if (loaded.Count == 200) Console.WriteLine("200 loaded...");
                }
            // ★ summon-kit inventory: supplementary fixtures fill gaps only; a dump folder's blueprint is never replaced.
            int supplementFiles = 0, supplementKept = 0;
            foreach (var root in options.Supplements)
                foreach (var file in Directory.EnumerateFiles(root, "*.jbp", SearchOption.AllDirectories))
                {
                    supplementFiles++;
                    try
                    {
                        var w = BlueprintJsonWrapper.Load(file);
                        if (w?.Data == null) throw new InvalidDataException("blueprint wrapper contains no data");
                        if (loaded.ContainsKey(w.Data.AssetGuid)) continue;
                        loaded[w.Data.AssetGuid] = w.Data;
                        Audit.Paths[w.Data] = "supplement:" + Path.GetRelativePath(root, file);
                        Audit.Supplement.Add(w.Data);
                        supplementKept++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        loadErrors.Add($"{file}: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            if (options.Supplements.Count > 0)
                Console.WriteLine($"supplement: {supplementKept} of {supplementFiles} files added (missing-only; dump folders keep every blueprint they supply)");
            Console.WriteLine($"loaded {loaded.Count}, failed {failed}");
            foreach (var e in loadErrors) Console.WriteLine("  " + e);
            // Explicit small allowances permit unrelated failures, but cannot turn an empty/mass-failed dump
            // into a successful zero-ability audit. Partial reports always retain the full failure inventory.
            if (!options.CanAudit(loaded.Count, failed))
            {
                var incomplete = $"INCOMPLETE: loaded {loaded.Count}, failed {failed}, allowed {options.AllowFailures}; no ability verdicts generated.";
                File.WriteAllText(output, incomplete + Environment.NewLine + string.Join(Environment.NewLine, loadErrors));
                Console.Error.WriteLine(incomplete);
                return 1;
            }
            foreach (var kv in loaded) ResourcesLibrary.BlueprintsCache.AddCachedBlueprint(kv.Key, kv.Value);
            foreach (var bp in loaded.Values)
                try { bp.OnEnable(); } catch { }
            if (options.ModContent != null) return ModContentCheck.Run(options.ModContent, output, loaded.Values);
            Audit.Run(loaded.Values.ToList(), output);
            // ★ user-ability-blacklist: the mod's matching on these blueprints, at the head of the report.
            int blocklistFailures = 0;
            if (options.BlocklistChecks)
            {
                var blocklistLines = BlocklistCheck.Run(loaded.Values, out blocklistFailures);
                foreach (var line in blocklistLines) Console.WriteLine(line);
                File.WriteAllText(output, string.Join(Environment.NewLine, blocklistLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            }
            var buffDefenceLines = BuffDefenceCheck.Run(out int buffDefenceFailures);
            foreach (var line in buffDefenceLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, buffDefenceLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += buffDefenceFailures;
            var uniqueReplacementLines = UniqueReplacementCheck.Run(loaded.Values, out int uniqueReplacementFailures);
            foreach (var line in uniqueReplacementLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, uniqueReplacementLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += uniqueReplacementFailures;
            // ★ v0.3.28: on-hit ability damage (a Shadow's Strength touch) on these blueprints.
            var onHitLines = OnHitCheck.Run(loaded.Values, out int onHitFailures);
            foreach (var line in onHitLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, onHitLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += onHitFailures;
            // ★ v0.3.28 (codex review): the actual layer reader and loaded plain-blast full/half branches.
            var layerLines = RicochetLayerCheck.Run(loaded.Values, out int layerFailures);
            foreach (var line in layerLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, layerLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += layerFailures;
            // ★ v0.3.28 test 6: the rank-increment reader (Enveloping Winds, Shroud of Water).
            var rankLines = RankTalentCheck.Run(loaded.Values, out int rankFailures);
            foreach (var line in rankLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, rankLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += rankFailures;
            // ★ v0.3.28 test 7: Create Quiver found by the quiver buff the kineticist part names.
            var quiverLines = QuiverBindingCheck.Run(loaded.Values, out int quiverFailures);
            foreach (var line in quiverLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, quiverLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += quiverFailures;
            // ★ v0.3.28 test 10: Soul Power's burn relief and Overflow rank wiring.
            var soulLines = SoulPowerCheck.Run(loaded.Values, out int soulFailures);
            foreach (var line in soulLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, soulLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += soulFailures;
            // ★ v0.3.28 test 11: which damage abilities share one execution context across targets.
            var contextLines = DamageContextCheck.Run(loaded.Values, out int contextFailures);
            foreach (var line in contextLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, contextLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += contextFailures;
            // ★ v0.3.28 test 13: ability damage and negative levels read as such.
            var drainLines = DrainCheck.Run(loaded.Values, out int drainFailures);
            foreach (var line in drainLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, drainLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += drainFailures;
            // ★ v0.3.28 test 14: weapon-hit and swarm-round afflictions.
            var afflictionLines = AfflictionCheck.Run(loaded.Values, out int afflictionFailures);
            foreach (var line in afflictionLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, afflictionLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += afflictionFailures;
            var offensiveAfflictionLines = OffensiveAfflictionCheck.Run(loaded.Values, out int offensiveAfflictionFailures);
            foreach (var line in offensiveAfflictionLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, offensiveAfflictionLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += offensiveAfflictionFailures;
            // ★ coverage7 follow-ups.
            var c7FollowLines = Coverage7FollowupCheck.Run(loaded.Values, out int c7FollowFailures);
            foreach (var line in c7FollowLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, c7FollowLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += c7FollowFailures;
            var coverage8ReviewLines = Coverage8ReviewCheck.Run(loaded.Values, out int coverage8ReviewFailures);
            foreach (var line in coverage8ReviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, coverage8ReviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += coverage8ReviewFailures;
            // ★ v0.3.28 test 15: swarm spaces.
            var swarmLines = SwarmAreaCheck.Run(loaded.Values, out int swarmFailures);
            foreach (var line in swarmLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, swarmLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += swarmFailures;
            var swarmCoverage = SwarmCoverageCheck.Run(loaded.Values, out int swarmCoverageFailures);
            foreach (var line in swarmCoverage) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, swarmCoverage) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += swarmCoverageFailures;
            var swarmProtection = SwarmProtectionCheck.Run(loaded.Values, out int swarmProtectionFailures);
            foreach (var line in swarmProtection) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, swarmProtection) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += swarmProtectionFailures;
            var swarmEscape = SwarmEscapeCheck.Run(loaded.Values, out int swarmEscapeFailures);
            foreach (var line in swarmEscape) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, swarmEscape) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += swarmEscapeFailures;
            var revealValueLines = RevealValueCheck.Run(loaded.Values, out int revealValueFailures);
            foreach (var line in revealValueLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, revealValueLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += revealValueFailures;
            var attachedLines = AttachedDamageCheck.Run(loaded.Values, out int attachedFailures);
            foreach (var line in attachedLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, attachedLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += attachedFailures;
            var resistanceMemoLines = ResistanceMemoCheck.Run(loaded.Values, out int resistanceMemoFailures);
            foreach (var line in resistanceMemoLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, resistanceMemoLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += resistanceMemoFailures;
            var casterPolicyLines = CasterPolicyCheck.Run(loaded.Values, out int casterPolicyFailures);
            foreach (var line in casterPolicyLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, casterPolicyLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += casterPolicyFailures;
            var fusionLines = FusionCheck.Run(loaded.Values, out int fusionFailures);
            foreach (var line in fusionLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionFailures;
            var fusionConeLines = FusionConeCheck.Run(loaded.Values, out int fusionConeFailures);
            foreach (var line in fusionConeLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionConeLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionConeFailures;
            var fusionValueLines = FusionValueCheck.Run(loaded.Values, out int fusionValueFailures);
            foreach (var line in fusionValueLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionValueLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionValueFailures;
            var fusionOutcomeLines = FusionOutcomeCheck.Run(loaded.Values, out int fusionOutcomeFailures);
            foreach (var line in fusionOutcomeLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionOutcomeLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionOutcomeFailures;
            var fusionPoolLines = FusionPoolCheck.Run(loaded.Values, out int fusionPoolFailures);
            foreach (var line in fusionPoolLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionPoolLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionPoolFailures;
            // ★ damage over time on ordinary spells (docs/PERIODIC_DAMAGE.md).
            var periodicLines = PeriodicCheck.Run(loaded.Values, out int periodicFailures);
            foreach (var line in periodicLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, periodicLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += periodicFailures;
            // ★ Fusion coverage C4: native line delivery (Lightning Bolt, Acidic Spray, Fire Snake and their fusions).
            var lineLines = LineCheck.Run(loaded.Values, out int lineFailures);
            foreach (var line in lineLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, lineLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += lineFailures;
            // ★ Fusion coverage C6: the carrier buffs a spell puts on its target.
            var carrierLines = CarrierCheck.Run(loaded.Values, out int carrierFailures);
            foreach (var line in carrierLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, carrierLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += carrierFailures;
            // ★ Fusion coverage C8: shared Hit Dice pools that kill or deal damage (Circle of Death), rolled and spreading.
            var hdPoolLines = HdPoolCheck.Run(loaded.Values, out int hdPoolFailures);
            foreach (var line in hdPoolLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, hdPoolLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += hdPoolFailures;
            // ★ Fusion coverage, the remaining groups: fused dispels, Vampiric Touch and the later slices.
            var fusionRestLines = FusionRestCheck.Run(loaded.Values, out int fusionRestFailures);
            foreach (var line in fusionRestLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionRestLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionRestFailures;
            // ★ coverage5: relief for hindered allies - dispels, removals and suppressions.
            var reliefLines = ReliefCheck.Run(loaded.Values, out int reliefFailures);
            foreach (var line in reliefLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, reliefLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += reliefFailures;
            // ★ coverage4: freeing an ally under an enemy's control with a dispel or a removal.
            var freeingLines = FreeingCheck.Run(loaded.Values, out int freeingFailures);
            foreach (var line in freeingLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, freeingLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += freeingFailures;
            // ★ coverage3 review / Fusion coverage C3: casts that could kill an ally for good; allies under an enemy's control.
            var permadeathLines = PermanentDeathCheck.Run(loaded.Values, out int permadeathFailures);
            foreach (var line in permadeathLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, permadeathLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += permadeathFailures;
            // ★ Fusion coverage C2: Hideous Laughter's Best Jokes recast on a random enemy.
            var fusionRecastLines = FusionRecastCheck.Run(loaded.Values, out int fusionRecastFailures);
            foreach (var line in fusionRecastLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionRecastLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionRecastFailures;
            // ★ Fusion coverage C1: Molten Orb's main target and the damage over time a fused cast leaves.
            var fusionDotLines = FusionDotCheck.Run(loaded.Values, out int fusionDotFailures);
            foreach (var line in fusionDotLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, fusionDotLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += fusionDotFailures;
            // ★ burst aim: delayed bursts aimed at the ground where their anchor will be (docs/BURST_AIM_AND_TACTICS_PLAN.md §3).
            var burstLines = BurstAimCheck.Run(loaded.Values, out int burstFailures);
            foreach (var line in burstLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, burstLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += burstFailures;
            // ★ evidence for the next playtest (docs/R_ITEMS_PLAN.md): what TimelineObserver reads, and that it only reads.
            var evidenceLines = EvidenceCheck.Run(loaded.Values, out int evidenceFailures);
            foreach (var line in evidenceLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, evidenceLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += evidenceFailures;
            var castOutcomeLines = CastOutcomeCheck.Run(out int castOutcomeFailures);
            foreach (var line in castOutcomeLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, castOutcomeLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += castOutcomeFailures;
            // ★ cast disruption: a hit before an enemy's cast goes off forces a concentration check (plan §4).
            var disruptLines = CastDisruptCheck.Run(loaded.Values, out int disruptFailures);
            foreach (var line in disruptLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, disruptLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += disruptFailures;
            // ★ suppressed buffs: a buff the bearer's form or another effect suppresses does nothing (plan §5).
            var suppressLines = BuffSuppressCheck.Run(loaded.Values, out int suppressFailures);
            foreach (var line in suppressLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, suppressLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += suppressFailures;
            // ★ sneak attack: fortification and the flanking a second engager creates (plan §6).
            var sneakLines = SneakCheck.Run(loaded.Values, out int sneakFailures);
            foreach (var line in sneakLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, sneakLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += sneakFailures;
            // ★ G1: a grapple a weapon hit starts - native contracts, the grab reader on real blueprints, compiled routes.
            var grappleLines = GrappleCheck.Run(loaded.Values, out int grappleFailures);
            foreach (var line in grappleLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, grappleLines) + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += grappleFailures;
            var projectileLines = ProjectileCheck.Run(loaded.Values, out int projectileFailures);
            foreach (var line in projectileLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, projectileLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += projectileFailures;
            var magusLines = MagusCheck.Run(loaded.Values, out int magusFailures);
            foreach (var line in magusLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, magusLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += magusFailures;
            var stepLines = StepApproachCheck.Run(out int stepFailures);
            foreach (var line in stepLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, stepLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += stepFailures;
            // ★ S2: turn-based free-side approaches - native path-end contracts and the change's compiled routes.
            var approachSpotLines = ApproachSpotCheck.Run(out int approachSpotFailures);
            foreach (var line in approachSpotLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, approachSpotLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += approachSpotFailures;
            var idleAdvanceLines = IdleAdvanceCheck.Run(out int idleAdvanceFailures);
            foreach (var line in idleAdvanceLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, idleAdvanceLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += idleAdvanceFailures;
            var exitLines = AreaExitCheck.Run(loaded.Values, out int exitFailures);
            foreach (var line in exitLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, exitLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += exitFailures;
            var staticDebuffLines = StaticDebuffCheck.Run(loaded.Values, out int staticDebuffFailures);
            foreach (var line in staticDebuffLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, staticDebuffLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += staticDebuffFailures;
            var boundsLines = AreaBoundsCheck.Run(out int boundsFailures);
            foreach (var line in boundsLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, boundsLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += boundsFailures;
            var treatmentLines = TreatmentCheck.Run(loaded.Values, out int treatmentFailures);
            foreach (var line in treatmentLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, treatmentLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += treatmentFailures;
            var archerLines = EldritchArcherCheck.Run(loaded.Values, out int archerFailures);
            foreach (var line in archerLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, archerLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += archerFailures;
            var shifterLines = ShifterCheck.Run(loaded.Values, out int shifterFailures);
            foreach (var line in shifterLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, shifterLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += shifterFailures;
            // ★ summon control: settings, compiled routes, native turn/summon contracts, spawn graphs.
            var summonLines = SummonControlCheck.Run(loaded.Values, out int summonFailures);
            foreach (var line in summonLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, summonLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += summonFailures;
            // ★ summon-kit inventory (S1): spawn sources, spawned units and their kits through the mod's own readers.
            var kitLines = SummonKitCheck.Run(loaded.Values, options.SummonKitReport, options.SummonUnitLists, out int kitFailures);
            foreach (var line in kitLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, kitLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += kitFailures;
            var formReferenceLines = ShifterReferenceCheck.Run(out int formReferenceFailures);
            foreach (var line in formReferenceLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, formReferenceLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += formReferenceFailures;
            var shotLines = FocusedShotCheck.Run(loaded.Values, out int shotFailures);
            foreach (var line in shotLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, shotLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += shotFailures;
            var jointCostLines = JointCostCheck.Run(loaded.Values, out int jointCostFailures);
            foreach (var line in jointCostLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, jointCostLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += jointCostFailures;
            var discoveryLines = AbilityDiscoveryCheck.Run(loaded.Values, out int discoveryFailures);
            foreach (var line in discoveryLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, discoveryLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += discoveryFailures;
            var campaignFlagLines = CampaignFlagCheck.Run(loaded.Values, out int campaignFlagFailures);
            foreach (var line in campaignFlagLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, campaignFlagLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += campaignFlagFailures;
            // ★ shifter-forms (§174)
            var shifterFormLines = ShifterFormCheck.Run(loaded.Values, out int shifterFormFailures);
            foreach (var line in shifterFormLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, shifterFormLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += shifterFormFailures;
            var valueSelectionLines = ValueSelectionCheck.Run(loaded.Values, out int valueSelectionFailures);
            foreach (var line in valueSelectionLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, valueSelectionLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += valueSelectionFailures;
            // ★ v0.3.30 test 2: facts whose bonus follows an ability score.
            var statLines = StatLinkCheck.Run(loaded.Values, out int statFailures);
            foreach (var line in statLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, statLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += statFailures;
            // ★ v0.3.30 (competence): preserve each modeled area-grant branch/save path.
            var areaPathLines = AreaGrantPathCheck.Run(out int areaPathFailures);
            foreach (var line in areaPathLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, areaPathLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += areaPathFailures;
            // ★ v0.3.30 (competence): the compiled production route shares the save math exercised by unit tests.
            var saveBoostLines = SaveBoostCheck.Run(out int saveBoostFailures);
            foreach (var line in saveBoostLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, saveBoostLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += saveBoostFailures;
            // ★ v0.3.30 competence: actual native burn-change feature graphs and their marginal consequences.
            var burnLines = BurnConsequenceCheck.Run(loaded.Values, out int burnFailures);
            foreach (var line in burnLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, burnLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += burnFailures;
            // ★ v0.3.30 competence3: buffs that end invisibility (Faerie Fire, Glitterdust).
            var viewLines = NativeViewCheck.Run(out int viewFailures);
            foreach (var line in viewLines) Console.WriteLine(line);
            File.AppendAllText(output, Environment.NewLine + string.Join(Environment.NewLine, viewLines));
            blocklistFailures += viewFailures;
            var revealLines = RevealCheck.Run(loaded.Values, out int revealFailures);
            foreach (var line in revealLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, revealLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += revealFailures;
            // ★ v0.3.30 competence3: cast-time damage bonuses (Throw Anything).
            var castBonusLines = CastBonusCheck.Run(loaded.Values, out int castBonusFailures);
            foreach (var line in castBonusLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, castBonusLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += castBonusFailures;
            var heldWeaponLines = HeldBuffWeaponCheck.Run(loaded.Values, out int heldWeaponFailures);
            foreach (var line in heldWeaponLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, heldWeaponLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += heldWeaponFailures;
            var buffContextLines = BuffContextCheck.Run(loaded.Values, out int buffContextFailures);
            foreach (var line in buffContextLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, buffContextLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += buffContextFailures;
            var griffonLines = GriffonAttackCheck.Run(loaded.Values, out int griffonFailures);
            foreach (var line in griffonLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, griffonLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += griffonFailures;
            var griffonModeLines = GriffonModesCheck.Run(loaded.Values, out int griffonModeFailures);
            foreach (var line in griffonModeLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, griffonModeLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += griffonModeFailures;
            var diagnosticLines = DiagnosticLogCheck.Run(out int diagnosticFailures);
            foreach (var line in diagnosticLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, diagnosticLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += diagnosticFailures;
            var coupLines = CoupReachCheck.Run(loaded.Values, options.OptionalProvider, out int coupFailures);
            foreach (var line in coupLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, coupLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += coupFailures;
            if (options.FusionCoverageOutput != null)
            {
                var coverageLines = FusionCoverage.Run(loaded.Values, options.FusionCoverageOutput, failed, out int coverageFailures);
                foreach (var line in coverageLines) Console.WriteLine(line);
                File.WriteAllText(output, string.Join(Environment.NewLine, coverageLines) + Environment.NewLine + File.ReadAllText(output));
                blocklistFailures += coverageFailures;
            }
            var summonEffectLines = SummonEffectsCheck.Run(loaded.Values, out int summonEffectFailures);
            foreach (var line in summonEffectLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, summonEffectLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += summonEffectFailures;

            var teleportLines = TeleportApproachCheck.Run(loaded.Values, out int teleportFailures);
            foreach (var line in teleportLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, teleportLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += teleportFailures;

            var reviewLines = V0370ReviewCheck.Run(loaded.Values, out int reviewFailures);
            foreach (var line in reviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, reviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += reviewFailures;

            var releaseReviewLines = V0370ReleaseReviewCheck.Run(loaded.Values, out int releaseReviewFailures);
            foreach (var line in releaseReviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, releaseReviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += releaseReviewFailures;

            var v0550Lines = V0550ReviewCheck.Run(loaded.Values, out int v0550Failures);
            foreach (var line in v0550Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v0550Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v0550Failures;

            var v0580Lines = V0580ReviewCheck.Run(loaded.Values, out int v0580Failures);
            foreach (var line in v0580Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v0580Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v0580Failures;

            var v0580r2Lines = V0580Review2Check.Run(loaded.Values, out int v0580r2Failures);
            foreach (var line in v0580r2Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v0580r2Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v0580r2Failures;
            var v060Lines = V060ReviewCheck.Run(loaded.Values, out int v060Failures);
            foreach (var line in v060Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v060Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v060Failures;
            var v060r2Lines = V060Review2Check.Run(loaded.Values, out int v060r2Failures);
            foreach (var line in v060r2Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v060r2Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v060r2Failures;
            var v060r3Lines = V060Review3Check.Run(loaded.Values, out int v060r3Failures);
            foreach (var line in v060r3Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v060r3Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v060r3Failures;
            var v060r4Lines = V060Review4Check.Run(loaded.Values, out int v060r4Failures);
            foreach (var line in v060r4Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v060r4Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v060r4Failures;
            var v060r5Lines = V060Review5Check.Run(loaded.Values, out int v060r5Failures);
            foreach (var line in v060r5Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v060r5Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v060r5Failures;
            var v060r6Lines = V060Review6Check.Run(loaded.Values, out int v060r6Failures);
            foreach (var line in v060r6Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v060r6Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v060r6Failures;
            var v0670Lines = V0670AfflictionCheck.Run(loaded.Values, out int v0670Failures);
            foreach (var line in v0670Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v0670Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v0670Failures;
            var v0670r1Lines = V0670Review1Check.Run(loaded.Values, out int v0670r1Failures);
            foreach (var line in v0670r1Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v0670r1Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v0670r1Failures;

            var v0580r3Lines = V0580Review3Check.Run(loaded.Values, out int v0580r3Failures);
            foreach (var line in v0580r3Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v0580r3Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v0580r3Failures;

            var danceLines = DanceFlashCheck.Run(loaded.Values, out int danceFailures);
            foreach (var line in danceLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, danceLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += danceFailures;

            var auditV050Lines = AuditV050Check.Run(loaded.Values, out int auditV050Failures);
            foreach (var line in auditV050Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, auditV050Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += auditV050Failures;

            var features6Lines = V0370Features6Check.Run(loaded.Values, out int features6Failures);
            foreach (var line in features6Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, features6Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += features6Failures;

            var features5Lines = V0370Features5Check.Run(loaded.Values, out int features5Failures);
            foreach (var line in features5Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, features5Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += features5Failures;

            var features3Lines = V0370Features3Check.Run(loaded.Values, out int features3Failures);
            foreach (var line in features3Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, features3Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += features3Failures;

            var featureReviewLines = V0370FeatureReviewCheck.Run(loaded.Values, out int featureReviewFailures);
            foreach (var line in featureReviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, featureReviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += featureReviewFailures;

            var featureLines = V0370FeaturesCheck.Run(loaded.Values, out int featureFailures);
            foreach (var line in featureLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, featureLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += featureFailures;

            var proposalLines = V0370ProposalsCheck.Run(loaded.Values, out int proposalFailures);
            foreach (var line in proposalLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, proposalLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += proposalFailures;

            var itemLines = ItemsCheck.Run(loaded.Values, out int itemFailures);
            foreach (var line in itemLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, itemLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += itemFailures;

            var itemReadingLines = ItemReadingCheck.Run(loaded.Values, out int itemReadingFailures);
            foreach (var line in itemReadingLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, itemReadingLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += itemReadingFailures;

            var rolesLines = V070RolesCheck.Run(loaded.Values, out int rolesFailures);
            foreach (var line in rolesLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, rolesLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += rolesFailures;

            var magicFusionLines = V070MagicFusionCheck.Run(loaded.Values, out int magicFusionFailures);
            foreach (var line in magicFusionLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, magicFusionLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += magicFusionFailures;

            var v070ReviewLines = V070ReviewCheck.Run(loaded.Values, out int v070ReviewFailures);
            foreach (var line in v070ReviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v070ReviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v070ReviewFailures;

            var v070PlaytestReviewLines = V070PlaytestReviewCheck.Run(loaded.Values, out int v070PlaytestReviewFailures);
            foreach (var line in v070PlaytestReviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v070PlaytestReviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v070PlaytestReviewFailures;
            var v080DismissLines = V080DismissAreaCheck.Run(loaded.Values, out int v080DismissFailures);
            foreach (var line in v080DismissLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v080DismissLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v080DismissFailures;

            var v080PerfLines = V080PerfMemoCheck.Run(loaded.Values, out int v080PerfFailures);
            foreach (var line in v080PerfLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v080PerfLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v080PerfFailures;

            var v080ReviewLines = V080ReviewCheck.Run(loaded.Values, out int v080ReviewFailures);
            foreach (var line in v080ReviewLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v080ReviewLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v080ReviewFailures;

            var v080Review2Lines = V080Review2Check.Run(loaded.Values, out int v080Review2Failures);
            foreach (var line in v080Review2Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v080Review2Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v080Review2Failures;

            var v090Lines = V090M4Check.Run(loaded.Values, out int v090Failures);
            foreach (var line in v090Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v090Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v090Failures;

            var v090bLines = V090M4FollowupCheck.Run(loaded.Values, out int v090bFailures);
            foreach (var line in v090bLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v090bLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v090bFailures;

            var v090cLines = V090M4cCheck.Run(loaded.Values, out int v090cFailures);
            foreach (var line in v090cLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v090cLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v090cFailures;

            var v100Lines = V100RcCheck.Run(loaded.Values, out int v100Failures);
            foreach (var line in v100Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v100Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v100Failures;

            var v101Lines = V101ReviewCheck.Run(loaded.Values, options.ModAssemblies, out int v101Failures);
            foreach (var line in v101Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v101Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v101Failures;

            var v103Lines = V103FeedbackCheck.Run(loaded.Values, out int v103Failures);
            foreach (var line in v103Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, v103Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += v103Failures;

            var modLines = V103ModsCheck.Run(loaded.Values, out int modFailures);
            foreach (var line in modLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, modLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += modFailures;

            var review4Lines = V103Review4Check.Run(loaded.Values, out int review4Failures);
            foreach (var line in review4Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review4Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review4Failures;

            var review5Lines = V103Review5Check.Run(loaded.Values, out int review5Failures);
            foreach (var line in review5Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review5Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review5Failures;

            var review6Lines = V103Review6Check.Run(loaded.Values, out int review6Failures);
            foreach (var line in review6Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review6Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review6Failures;

            var releaseLines = V103ReleaseCheck.Run(loaded.Values, out int releaseFailures);
            foreach (var line in releaseLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, releaseLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += releaseFailures;

            var choiceLines = V104ChoicesCheck.Run(loaded.Values, out int choiceFailures);
            foreach (var line in choiceLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, choiceLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += choiceFailures;

            var choice2Lines = V104Choices2Check.Run(loaded.Values, out int choice2Failures);
            foreach (var line in choice2Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, choice2Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += choice2Failures;

            var review105Lines = V105ReviewCheck.Run(out int review105Failures);
            foreach (var line in review105Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review105Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review105Failures;

            var review106Lines = V106ReviewCheck.Run(loaded.Values, out int review106Failures);
            foreach (var line in review106Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review106Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review106Failures;

            var review106bLines = V106Review2Check.Run(loaded.Values, out int review106bFailures);
            foreach (var line in review106bLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review106bLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review106bFailures;

            var review106cLines = V106Review3Check.Run(loaded.Values, options.ModAssemblies, out int review106cFailures);
            foreach (var line in review106cLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review106cLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review106cFailures;

            var release106Lines = V106ReleaseCheck.Run(loaded.Values, out int release106Failures);
            foreach (var line in release106Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, release106Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += release106Failures;

            var review107Lines = V107ReviewCheck.Run(out int review107Failures);
            foreach (var line in review107Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review107Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review107Failures;

            var review107bLines = V107Review2Check.Run(loaded.Values, out int review107bFailures);
            foreach (var line in review107bLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review107bLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review107bFailures;

            // ★ v1.0.7 review3: auras that take the actions of whoever enters, and allies that lose their rounds.
            var review107cLines = V107Review3Check.Run(loaded.Values, out int review107cFailures);
            foreach (var line in review107cLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review107cLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review107cFailures;

            // ★ v1.0.8: teleports before a burst lands.
            var review108Lines = V108ReviewCheck.Run(loaded.Values, out int review108Failures);
            foreach (var line in review108Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review108Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review108Failures;

            // ★ v1.0.8 review2: shadow spells; Mythic Spells, Buff It 2 The Limit and Dark Codex.
            var shadowLines = V108Review2Check.Run(loaded.Values, options.ModAssemblies, out int shadowFailures);
            foreach (var line in shadowLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, shadowLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += shadowFailures;

            // ★ v1.0.8 review3: immunities that hold, frightened units, a rider's hit points, shadow line-ups.
            var review108cLines = V108Review3Check.Run(out int review108cFailures);
            foreach (var line in review108cLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, review108cLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += review108cFailures;

            // ★ v1.0.8 release: cones read while they are cast, urgent heals first, the pace of decisions, the new defaults.
            var release108Lines = V108ReleaseCheck.Run(out int release108Failures);
            foreach (var line in release108Lines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, release108Lines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += release108Failures;

            var reasonLines = UnreadReasons.Run(File.ReadAllText(output), options.UnreadDocument, out int reasonFailures);
            foreach (var line in reasonLines) Console.WriteLine(line);
            File.WriteAllText(output, string.Join(Environment.NewLine, reasonLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            blocklistFailures += reasonFailures;

            // ★ v1.0.0 RC (Milestone 5.1): the release gate over the whole report. It needs the full audit (the Fusion
            // coverage matrix among it); the native harnesses run the audit without it and are not release gates.
            string gate = options.FusionCoverageOutput != null
                ? V100RcCheck.Gate(File.ReadAllText(output), blocklistFailures, failed, options.AllowFailures)
                : "RELEASE-GATE not run: it needs the full audit with --fusion-coverage";
            Console.WriteLine(gate);
            File.WriteAllText(output, gate + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            if (options.FusionCoverageOutput != null && !gate.StartsWith("RELEASE-GATE passed", StringComparison.Ordinal))
                blocklistFailures++;
            if (failed > 0)
            {
                string partial = $"PARTIAL: loaded {loaded.Count}, failed {failed}, allowed {options.AllowFailures}. Failed blueprints:";
                File.WriteAllText(output, partial + Environment.NewLine + string.Join(Environment.NewLine, loadErrors) +
                    Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
                Console.WriteLine(partial);
            }
            if (providerLines.Count > 0)
                File.WriteAllText(output, string.Join(Environment.NewLine, providerLines) + Environment.NewLine + Environment.NewLine + File.ReadAllText(output));
            return blocklistFailures > 0 ? 1 : 0;
        }
    }
}
