// ★ v1.0.3 review3 (mod compatibility): what the AI's readers make of the content another mod adds. These mods build their
// blueprints in code at the game's start, so no export holds them. Here the mod's own configuration methods run once on the
// loaded blueprints (without its Harmony patches), and every ability and toggle they add is read as the audit reads the
// game's own. Offline only; the mod DLL stays outside the repository.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class ModContentCheck
    {
        private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal sealed class Result
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> StepErrors = new List<string>();
            public readonly List<SimpleBlueprint> Added = new List<SimpleBlueprint>();
            public int Steps;
        }

        /// <summary>Every static method without parameters or result that <paramref name="method"/> calls or passes on, in order.</summary>
        private static List<MethodInfo> StepsOf(MethodBase method)
        {
            var steps = new List<MethodInfo>();
            foreach (var target in Calls(method))
                if (target is MethodInfo m && m.IsStatic && m.ReturnType == typeof(void) && m.GetParameters().Length == 0 &&
                    m.DeclaringType?.Assembly == method.DeclaringType.Assembly && !m.IsGenericMethod)
                    steps.Add(m);
            return steps;
        }

        private static readonly Dictionary<short, OpCode> s_Ops = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => o.Value);

        private static IEnumerable<MethodBase> Calls(MethodBase method)
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) yield break;
            for (int i = 0; i < il.Length;)
            {
                short code = il[i++];
                if (code == 0xFE) code = (short)(0xFE00 | il[i++]);
                if (!s_Ops.TryGetValue(code, out var op)) yield break;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    MethodBase target = null;
                    try { target = method.Module.ResolveMethod(BitConverter.ToInt32(il, i), method.DeclaringType.GetGenericArguments(), null); } catch { }
                    if (target != null) yield return target;
                }
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: i += 1; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineI8: case OperandType.InlineR: i += 8; break;
                    case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                    default: i += 4; break;
                }
            }
        }

        /// <summary>The mod's postfixes on BlueprintsCache.Init, as Harmony would order them (highest priority first).</summary>
        private static List<MethodInfo> InitPostfixes(Assembly mod)
        {
            var found = new List<(int Priority, MethodInfo Method)>();
            foreach (var type in TypesOf(mod))
            {
                bool init = false;
                try
                {
                    init = type.GetCustomAttributesData().Any(a => a.AttributeType.Name == "HarmonyPatch" &&
                        a.ConstructorArguments.Any(x => (x.Value as Type)?.Name == "BlueprintsCache") &&
                        a.ConstructorArguments.Any(x => x.Value as string == "Init"));
                }
                catch { }
                if (!init) continue;
                foreach (var m in type.GetMethods(All))
                {
                    if (!m.IsStatic || m.GetParameters().Length > 0 ||
                        m.Name != "Postfix" && !m.GetCustomAttributesData().Any(a => a.AttributeType.Name == "HarmonyPostfix")) continue;
                    var p = m.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.Name == "HarmonyPriority");
                    found.Add((p?.ConstructorArguments.FirstOrDefault().Value as int? ?? 400, m));
                }
            }
            return found.OrderByDescending(f => f.Priority).Select(f => f.Method).ToList();
        }

        private static Kingmaker.Blueprints.Root.BlueprintRoot s_Root;
        private static readonly Kingmaker.Game s_Game =
            (Kingmaker.Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Kingmaker.Game));

        private static bool RootPrefix(ref Kingmaker.Blueprints.Root.BlueprintRoot __result) { __result = s_Root; return false; }
        private static bool GamePrefix(ref Kingmaker.Game __result) { __result = s_Game; return false; }
        private static bool AssetPrefix(Type type, ref UnityEngine.ScriptableObject __result)
        {
            __result = (UnityEngine.ScriptableObject)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            return false;
        }
        private static bool PathPrefix(ref string __result) { __result = Path.GetTempPath(); return false; }
        private static bool IconPrefix(ref UnityEngine.Sprite __result) { __result = null; return false; }

        private static Type[] TypesOf(Assembly mod)
        {
            try { return mod.GetTypes(); } catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null).ToArray(); }
        }

        internal static Result Build(string dll, bool stepwise, Action<Assembly, List<string>> prepare)
        {
            var result = new Result();
            var mod = Assembly.LoadFrom(Path.GetFullPath(dll));
            var cache = ResourcesLibrary.BlueprintsCache;
            var loadedField = typeof(Kingmaker.Blueprints.JsonSystem.BlueprintsCache).GetField("m_LoadedBlueprints", All);
            var entries = (System.Collections.IDictionary)loadedField.GetValue(cache);
            var before = new HashSet<string>(entries.Keys.Cast<object>().Select(k => k.ToString()));
            Kingmaker.Blueprints.Root.BlueprintRoot root = null;
            try { root = ResourcesLibrary.GetRoot(); } catch { }
            s_Root = root;
            // The setup code asks the game for its root blueprint and loads icons; neither needs the engine to run.
            var harmony = new HarmonyLib.Harmony("ProfileAudit.ModContent");
            harmony.Patch(typeof(Kingmaker.Blueprints.Root.BlueprintRoot).GetProperty("Instance").GetGetMethod(),
                new HarmonyLib.HarmonyMethod(typeof(ModContentCheck).GetMethod(nameof(RootPrefix), All)));
            harmony.Patch(typeof(Kingmaker.Game).GetProperty("Instance").GetGetMethod(),
                new HarmonyLib.HarmonyMethod(typeof(ModContentCheck).GetMethod(nameof(GamePrefix), All)));
            harmony.Patch(typeof(Kingmaker.Utility.ApplicationPaths).GetProperty("persistentDataPath", All).GetGetMethod(true),
                new HarmonyLib.HarmonyMethod(typeof(ModContentCheck).GetMethod(nameof(PathPrefix), All)));
            foreach (var getter in new[] { "GetSmallPortraitPath", "GetMediumPortraitPath", "GetBigPortraitPath" }
                .Select(n => (MethodBase)HarmonyLib.AccessTools.TypeByName("CustomPortraitsManager").GetMethod(n, All)).Where(m => m != null).Concat(new MethodBase[]
            {
                typeof(UnityEngine.Application).GetProperty("persistentDataPath").GetGetMethod(),
                typeof(UnityEngine.Application).GetProperty("dataPath").GetGetMethod(),
                HarmonyLib.AccessTools.PropertyGetter(HarmonyLib.AccessTools.TypeByName("CustomPortraitsManager"), "PortraitsRootFolderPath"),
            }))
                harmony.Patch(getter, new HarmonyLib.HarmonyMethod(typeof(ModContentCheck).GetMethod(nameof(PathPrefix), All)));
            harmony.Patch(typeof(UnityEngine.ScriptableObject).GetMethod("CreateInstance", new[] { typeof(Type) }),
                new HarmonyLib.HarmonyMethod(typeof(ModContentCheck).GetMethod(nameof(AssetPrefix), All)));
            // Its shared library (TabletopTweaks-Core) loads icons too.
            foreach (var type in TypesOf(mod).Concat(LibrariesOf(mod).SelectMany(TypesOf)))
                foreach (var m in type.GetMethods(All | BindingFlags.DeclaredOnly))
                {
                    if (!m.IsStatic || m.IsGenericMethodDefinition || m.ContainsGenericParameters) continue;
                    Type returned;
                    try { returned = m.ReturnType; } catch { continue; }
                    if (returned != typeof(UnityEngine.Sprite) || m.GetMethodBody() == null) continue;
                    harmony.Patch(m, new HarmonyLib.HarmonyMethod(typeof(ModContentCheck).GetMethod(nameof(IconPrefix), All)));
                }
            Kingmaker.Localization.LocalizationManager.CurrentPack = new Kingmaker.Localization.LocalizationPack
            {
                Locale = Kingmaker.Localization.Shared.Locale.enGB
            };
            try { prepare(mod, result.StepErrors); }
            catch (Exception ex) { result.StepErrors.Add($"prepare: {Root(ex)}"); }
            void Run(MethodInfo step, int depth)
            {
                result.Steps++;
                try { step.Invoke(null, null); }
                catch (Exception ex) { result.StepErrors.Add($"{step.DeclaringType.Name}.{step.Name}: {Root(ex)}"); }
            }
            // Dark Codex creates its blueprints one guarded step at a time, after the game's own are loaded, and hooks the loader itself.
            foreach (var step in CodexMain(mod) == null ? new List<MethodInfo>() : StepsOf(CodexMain(mod).GetMethod("OnBlueprintsLoaded", All))
                .Concat(StepsOf(CodexMain(mod).GetMethod("OnBlueprintsLoadedLast", All)))) Run(step, 1);
            foreach (var postfix in InitPostfixes(mod))
            {
                var steps = stepwise ? StepsOf(postfix) : new List<MethodInfo>();
                if (steps.Count < 3) Run(postfix, 0);
                else foreach (var step in steps) Run(step, 1);
            }
            result.StepErrors.AddRange(FailedFiles(mod));
            foreach (var key in entries.Keys.Cast<object>().ToList())
                if (!before.Contains(key.ToString()) && ResourcesLibrary.TryGetBlueprint((BlueprintGuid)key) is SimpleBlueprint bp) result.Added.Add(bp);
            return result;
        }

        private static string Root(Exception ex)
        {
            while (ex.InnerException != null && (ex is TargetInvocationException || ex is TypeInitializationException)) ex = ex.InnerException;
            var frames = (ex.StackTrace ?? "").Split('\n').Take(Environment.GetEnvironmentVariable("PA_TRACE") == "1" ? 12 : 4).Select(s => s.Trim());
            return $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]} [{string.Join(" < ", frames)}]";
        }

        /// <summary>What each mod's Load does before the blueprints are ready, without its patches.</summary>
        private static void Prepare(Assembly mod, List<string> errors)
        {
            // Unity Mod Manager is loaded beside the harness, not referenced by it.
            var umm = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "UnityModManager.dll"));
            var infoType = umm.GetType("UnityModManagerNet.UnityModManager+ModInfo", true);
            var entryType = umm.GetType("UnityModManagerNet.UnityModManager+ModEntry", true);
            var name = mod.GetName().Name;
            var info = Activator.CreateInstance(infoType);
            infoType.GetField("Id").SetValue(info, name);
            infoType.GetField("Version").SetValue(info, "1.0.0");
            infoType.GetField("DisplayName").SetValue(info, name);
            var folder = Path.Combine(Path.GetTempPath(), $"modcontent-{name}-{Environment.ProcessId}");
            Directory.CreateDirectory(folder);
            var entry = Activator.CreateInstance(entryType, info, folder + Path.DirectorySeparatorChar);
            var logger = entryType.GetField("Logger").GetValue(entry);
            foreach (var type in TypesOf(mod).Where(t => t.Name == "Main" || t.Name == "ModSettings"))
                foreach (var field in type.GetFields(All).Where(f => f.IsStatic && !f.IsLiteral))
                {
                    Type fieldType;
                    try { fieldType = field.FieldType; } catch (FileLoadException) { continue; }   // another library's type
                    if (fieldType.FullName == entryType.FullName) field.SetValue(null, entry);
                    else if (fieldType == logger.GetType()) field.SetValue(null, logger);
                }
            TypesOf(mod).FirstOrDefault(t => t.Name == "ModSettings")?.GetMethod("LoadAllSettings", All)?.Invoke(null, null);
            // A mod built on TabletopTweaks-Core keeps its settings and logger in a context object made from the mod entry; so
            // does the library itself.
            foreach (var library in LibrariesOf(mod))
            {
                var libraryInfo = Activator.CreateInstance(infoType);
                infoType.GetField("Id").SetValue(libraryInfo, library.GetName().Name);
                infoType.GetField("Version").SetValue(libraryInfo, "1.0.0");
                infoType.GetField("DisplayName").SetValue(libraryInfo, library.GetName().Name);
                var place = Path.Combine(folder, library.GetName().Name);
                Directory.CreateDirectory(place);
                MakeContext(library, Activator.CreateInstance(entryType, libraryInfo, place + Path.DirectorySeparatorChar), errors);
            }
            MakeContext(mod, entry, errors);
            PrepareContentFolder(mod, folder);
            PrepareCodex(mod, Path.GetDirectoryName(mod.Location), folder + Path.DirectorySeparatorChar, logger);
        }

        private static Type CodexMain(Assembly mod) => mod.GetName().Name == "DarkCodex" ? mod.GetType("Shared.Main") : null;

        /// <summary>Dark Codex works through a library (CodexLib) that asks the running mod's place, log and patcher of a scope, and
        /// finds the ids of its blueprints in files beside its DLL.</summary>
        private static void PrepareCodex(Assembly mod, string from, string folder, object logger)
        {
            if (CodexMain(mod) is not Type main) return;
            foreach (var file in Directory.GetFiles(from).Where(f => !f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
            var harmony = new HarmonyLib.Harmony("DarkCodex");
            main.GetField("ModPath", All).SetValue(null, folder);
            main.GetField("harmony", All).SetValue(null, harmony);
            var library = Assembly.Load(mod.GetReferencedAssemblies().First(a => a.Name == "CodexLib"));
            Activator.CreateInstance(library.GetType("CodexLib.Scope", true), folder, logger, harmony, false);   // stays open: the steps run in it
            library.GetType("CodexLib.BleedBuff", true).GetMethod("Create", All)?.Invoke(null, null);
        }

        /// <summary>Kitchen Sink reads its blueprints from files kept inside its DLL and needs its place and its weapon categories
        /// first; both are set where its own start does it, before the blueprints are ready.</summary>
        private static void PrepareContentFolder(Assembly mod, string folder)
        {
            if (mod.GetType("KitchenSink.ContentFiles") == null) return;
            HarmonyLib.AccessTools.PropertySetter(mod.GetType("KitchenSink.Main"), "ModPath").Invoke(null, new object[] { folder });
            mod.GetType("KitchenSink.Items.CustomWeaponCategories").GetMethod("Init", All).Invoke(null, null);
        }

        /// <summary>The files such a mod could not turn into blueprints, one line each.</summary>
        private static IEnumerable<string> FailedFiles(Assembly mod)
        {
            var report = mod.GetType("KitchenSink.ContentFiles")?.GetProperty("Report", All)?.GetValue(null);
            if (report == null) yield break;
            foreach (var pair in (System.Collections.IEnumerable)report.GetType().GetField("Failed").GetValue(report))
                yield return $"file {pair.GetType().GetField("Item1").GetValue(pair)}: {Root((Exception)pair.GetType().GetField("Item2").GetValue(pair))}";
        }

        private static IEnumerable<Assembly> LibrariesOf(Assembly mod) =>
            mod.GetReferencedAssemblies().Where(a => a.Name.StartsWith("TabletopTweaks", StringComparison.Ordinal)).Select(Assembly.Load);

        private static void MakeContext(Assembly mod, object entry, List<string> errors)
        {
            entry.GetType().GetField("mAssembly", All)?.SetValue(entry, mod);
            // An installed mod has its texts beside its DLL; here they come from the copy inside it.
            const string texts = ".Localization.";
            foreach (var resource in mod.GetManifestResourceNames().Where(n => n.Contains(texts) && n.EndsWith(".json", StringComparison.Ordinal)))
            {
                var folder = Path.Combine((string)entry.GetType().GetField("Path").GetValue(entry), "Localization");
                Directory.CreateDirectory(folder);
                using (var from = mod.GetManifestResourceStream(resource))
                using (var to = File.Create(Path.Combine(folder, resource.Substring(resource.LastIndexOf(texts, StringComparison.Ordinal) + texts.Length))))
                    from.CopyTo(to);
            }
            foreach (var field in (TypesOf(mod).FirstOrDefault(t => t.Name == "Main")?.GetFields(All) ?? new FieldInfo[0]).Where(f => f.IsStatic && !f.IsLiteral))
            {
                Type type;
                try { type = field.FieldType; } catch (FileLoadException) { continue; }
                bool context = false;
                for (var t = type; t != null; t = t.BaseType) context |= t.Name == "ModContextBase";
                var make = context ? type.GetConstructors(All).FirstOrDefault(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == entry.GetType()) : null;
                if (make == null || field.GetValue(null) != null) continue;
                try
                {
                    var made = make.Invoke(new[] { entry });
                    field.SetValue(null, made);
                    // Some mods read their settings and blueprint ids in the constructor, others in their Load right after it.
                    var ids = type.GetField("Blueprints", All)?.GetValue(made);
                    if (ids != null && ids.GetType().GetField("Context", All)?.GetValue(ids) == null) type.GetMethod("LoadAllSettings", All)?.Invoke(made, null);
                }
                catch (Exception ex) { errors.Add($"context {type.Name}: {Root(ex)}"); }
            }
        }

        /// <summary>The components, actions and conditions reached from <paramref name="root"/> (its buffs, areas and called
        /// abilities included, its granted features not) that the game itself does not define: what a reader made for the
        /// game's own types can miss without a word.</summary>
        private static SortedSet<string> OwnTypes(SimpleBlueprint root, Assembly game)
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            void Walk(object value, int depth)
            {
                if (value == null || depth > 14 || value is string || value is Delegate) return;
                if (value is BlueprintReferenceBase reference)
                {
                    var bp = reference.IsEmpty() ? null : ResourcesLibrary.TryGetBlueprint(reference.Guid);
                    if (bp is BlueprintAbility || bp is BlueprintBuff || bp is BlueprintAbilityAreaEffect) Walk(bp, depth + 1);
                    return;
                }
                var type = value.GetType();
                if (type.IsPrimitive || type.IsEnum || type.Namespace != null && (type.Namespace.StartsWith("UnityEngine") || type.Namespace.StartsWith("System.Reflection"))) return;
                if (!type.IsValueType && !seen.Add(value)) return;
                if (value is System.Collections.IEnumerable list) { foreach (var item in list) Walk(item, depth + 1); return; }
                bool element = value is BlueprintComponent || value is Kingmaker.ElementsSystem.Element;
                if (element && type.Assembly != game) found.Add(type.Name);
                if (!element && !(value is SimpleBlueprint) && type.Assembly != game) return;
                for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType) || f.Name.Contains("OwnerBlueprint")) continue;
                        object child; try { child = f.GetValue(value); } catch { continue; }
                        Walk(child, depth + 1);
                    }
            }
            Walk(root, 0);
            return found;
        }

        // ★ v1.0.3 review6: a mod may also change the game's own blueprints (Tabletop Tweaks - Base does little else). What the readers
        // make of every ability and toggle is read before and after the mod's setup, and the component types it swapped are listed.
        private sealed class Snapshot
        {
            public readonly Dictionary<SimpleBlueprint, string> Verdicts = new Dictionary<SimpleBlueprint, string>();
            public readonly Dictionary<SimpleBlueprint, List<string>> Components = new Dictionary<SimpleBlueprint, List<string>>();

            public static Snapshot Take(IEnumerable<SimpleBlueprint> blueprints)
            {
                var s = new Snapshot();
                foreach (var bp in blueprints)
                {
                    Audit.Row row = null;
                    if (bp is BlueprintAbility ability && !ability.HasVariants) row = Audit.VerdictOf(ability);
                    else if (bp is BlueprintActivatableAbility toggle) row = Audit.VerdictOf(toggle);
                    if (row != null) s.Verdicts[bp] = $"{row.Verdict} | {row.Detail}";
                    if (bp is BlueprintScriptableObject o)
                        s.Components[bp] = (o.ComponentsArray ?? new BlueprintComponent[0]).Where(c => c != null).Select(c => c.GetType().Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                }
                return s;
            }
        }

        /// <summary>What the readers remember of a blueprint was read before the mod changed it.</summary>
        private static void ForgetReadings()
        {
            foreach (var type in typeof(CompanionAI_Pathfinder.Tactics.AbilityProfile).Assembly.GetTypes().Where(t => !t.ContainsGenericParameters))
                foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    var args = field.FieldType.IsGenericType ? field.FieldType.GetGenericArguments() : new Type[0];
                    if (args.Length != 2 || !typeof(System.Collections.IDictionary).IsAssignableFrom(field.FieldType)) continue;
                    if (typeof(SimpleBlueprint).IsAssignableFrom(args[0]) || field.Name.IndexOf("cache", StringComparison.OrdinalIgnoreCase) >= 0)
                        (field.GetValue(null) as System.Collections.IDictionary)?.Clear();
                }
        }

        private static List<string> Changes(Snapshot before, Snapshot after)
        {
            var lines = new List<string>();
            var swaps = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var pair in before.Components)
            {
                if (!after.Components.TryGetValue(pair.Key, out var now) || pair.Value.SequenceEqual(now)) continue;
                var gone = new List<string>(pair.Value);
                var come = now.Where(n => !gone.Remove(n)).ToList();
                var key = $"-[{string.Join(",", gone.Distinct())}] +[{string.Join(",", come.Distinct())}]";
                if (!swaps.TryGetValue(key, out var names)) swaps[key] = names = new List<string>();
                names.Add(pair.Key.name);
            }
            foreach (var s in swaps.OrderByDescending(s => s.Value.Count))
                lines.Add($"components {s.Key}: {s.Value.Count} ({string.Join(", ", s.Value.Take(4))})");
            foreach (var pair in before.Verdicts.OrderBy(p => p.Key.name, StringComparer.Ordinal))
                if (after.Verdicts.TryGetValue(pair.Key, out var now) && now != pair.Value)
                    lines.Add($"reading {pair.Key.name}\n    was {pair.Value}\n    now {now}");
            return lines;
        }

        public static int Run(string dll, string output, IEnumerable<SimpleBlueprint> loaded = null)
        {
            var known = loaded?.Where(b => b != null).ToList();
            var before = known == null ? null : Snapshot.Take(known);
            var result = Build(dll, true, Prepare);
            ForgetReadings();
            var changes = known == null ? new List<string>() : Changes(before, Snapshot.Take(known));
            var rows = new List<Audit.Row>();
            foreach (var bp in result.Added)
            {
                Audit.Paths[bp] = Path.GetFileNameWithoutExtension(dll);
                if (bp is BlueprintAbility ability && !ability.HasVariants) rows.Add(Audit.VerdictOf(ability));
                else if (bp is BlueprintActivatableAbility toggle) rows.Add(Audit.VerdictOf(toggle));
            }
            foreach (var row in rows)
            {
                var owner = result.Added.FirstOrDefault(b => b.name == row.Name);
                var own = owner != null ? OwnTypes(owner, owner.GetType().Assembly) : null;
                if (own != null && own.Count > 0) row.Detail += " | other mods' types: " + string.Join(",", own.OrderBy(n => n, StringComparer.Ordinal));
            }
            using (var w = new StreamWriter(output))
            {
                w.WriteLine($"MOD-CONTENT {Path.GetFileName(dll)}: {result.Steps} steps, {result.StepErrors.Count} failed; {result.Added.Count} blueprints added: " +
                    string.Join(", ", result.Added.GroupBy(b => b.GetType().Name).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key} {g.Count()}")));
                foreach (var e in result.StepErrors) w.WriteLine("  step failed: " + e);
                foreach (var g in rows.GroupBy(r => r.Verdict.Split(':')[0]).OrderByDescending(g => g.Count())) w.WriteLine($"{g.Count(),6}  {g.Key}");
                w.WriteLine();
                foreach (var r in rows.OrderBy(r => r.Verdict).ThenBy(r => r.Name)) w.WriteLine($"{r.Verdict} | {r.Name} | {r.Detail}");
                w.WriteLine();
                w.WriteLine($"CHANGED {changes.Count(c => c.StartsWith("reading"))} reading(s) of existing abilities, {changes.Count(c => c.StartsWith("components"))} kind(s) of component swap");
                foreach (var c in changes) w.WriteLine(c);
            }
            Console.WriteLine(File.ReadLines(output).First());
            foreach (var g in rows.GroupBy(r => r.Verdict.Split(':')[0]).OrderByDescending(g => g.Count())) Console.WriteLine($"{g.Count(),6}  {g.Key}");
            return rows.Any(r => r.Verdict == "error" || r.Verdict == "toggle error") ? 1 : 0;
        }
    }
}
