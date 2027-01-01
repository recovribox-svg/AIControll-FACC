using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Conditions;

// The two mods' conditions are known by full name: these stand in for them, so that the reading is checked without the mods' files.
namespace MythicSpells.Components
{
    internal sealed class ContextConditionMythicCast : ContextCondition
    {
        protected override string GetConditionCaption() => "";
        protected override bool CheckCondition() => throw new InvalidOperationException("a reader ran another mod's condition");
    }
}

namespace ProfileAudit
{
    /// <summary>v1.0.8 review2 (player report on v1.0.6): shadow spells, Mythic Spells, Buff It 2 The Limit and Dark Codex.</summary>
    internal static class V108Review2Check
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, IReadOnlyCollection<string> modAssemblies, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V108-SHADOW " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                object Call(Type type, string method, params object[] args) => type.GetMethods(Hidden).Single(m => m.Name == method).Invoke(null, args);
                bool IsOwn(BlueprintAbility parent, BlueprintAbility child) => (bool)Call(typeof(AbilityDiscovery), "IsOwnVariant", parent, child);
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var abilities = blueprints.OfType<BlueprintAbility>().ToList();

                // ---- shadow spells are offered ----
                // The game leaves out spells of expansions the player lacks as it first lists them; here there is no store to ask.
                var filtered = typeof(SpellLevelList).GetField("m_SpellsFiltered", Hidden);
                foreach (var list in blueprints.OfType<BlueprintSpellList>())
                    foreach (var level in list.SpellsByLevel ?? Array.Empty<SpellLevelList>())
                        filtered.SetValue(level, level.Spells.Where(s => s != null).ToList());
                int containers = 0, dropped = 0;
                foreach (var container in abilities.Where(a => a.AbilityShadowSpell != null).OrderBy(a => a.name, StringComparer.Ordinal))
                {
                    List<BlueprintAbility> copies;
                    try
                    {
                        copies = container.AbilityShadowSpell.GetAvailableSpells().Where(s => s != null)
                                          .SelectMany(s => s.AbilityVariants != null ? s.AbilityVariants.Variants.Where(v => v != null) : new[] { s }).Distinct().ToList();
                    }
                    catch (Exception ex) { Check(false, $"{container.name}: its copies are listed ({ex.GetType().Name}: {ex.Message})"); continue; }
                    if (copies.Count == 0) continue;
                    containers++;
                    dropped += copies.Count(c => container.HasVariant(c) && !IsOwn(container, c));
                    Check(copies.All(c => !IsOwn(container, c)), $"{container.name}: none of its {copies.Count} copies is taken for a variant of its own");
                    var weaker = (HashSet<BlueprintAbility>)Call(engine, "WeakerCopiesOf", container, copies);
                    var kept = copies.Where(c => !weaker.Contains(c)).ToList();
                    int summons = kept.Count(c => AbilityProfile.Get(c)?.Summons == true);
                    Check(kept.Count - summons <= 20 && kept.Count(c => AbilityProfile.Get(c)?.DealsDamage == true) >= 3,
                        $"{container.name}: prices {kept.Count} ({summons} summons): {string.Join(", ", kept.Where(c => AbilityProfile.Get(c)?.Summons != true).Select(c => c.name))}");
                }
                Check(containers >= 5 && dropped >= 50, $"{containers} shadow spells; the game's own variant test, used until now, hid {dropped} of their copies");
                Check(Uses(typeof(AbilityDiscovery), "Gather", "IsOwnVariant") && !Uses(typeof(AbilityDiscovery), "Gather", "HasVariant") &&
                      Uses(engine, "AddAbilityCandidates", "WeakerShadowCopies"), "discovery asks for real variants only, and the weaker copies are left out before any is priced");
                Check(Uses(engine, "EvaluatePureSummonTiers", "ShadowSummonShare") && Uses(engine, "ScoreAbility", "ShadowSummonShare") && Uses(engine, "ShadowSummonShare", "ShadowShare"),
                    "shadow creatures are worth what these enemies believe of them, by the caster's own save DC");
                Check(Uses(engine, "HasAvailableBookCopy", "get_ShadowSpellSettings") && Uses(typeof(SaveObserver), "OnEventDidTrigger", "get_IsShadow"),
                    "a shadow copy does not stand for the real spell, and its disbelief save is not learnt as the spell's");

                // ---- Mythic Spells ----
                var assume = typeof(AbilityProfile).GetMethods(Hidden).Single(m => m.Name == "TryAssume");
                bool Assume(ConditionsChecker checker, out bool? answer, out ConditionsChecker rest)
                {
                    var args = new object[] { checker, null, null, null };
                    bool known = (bool)assume.Invoke(null, args);
                    answer = (bool?)args[2];
                    rest = (ConditionsChecker)args[3];
                    return known;
                }
                Condition Mythic(bool not) => new MythicSpells.Components.ContextConditionMythicCast { Not = not };
                ConditionsChecker Test(Operation operation, params Condition[] conditions) => new ConditionsChecker { Operation = operation, Conditions = conditions };
                var alive = new ContextConditionAlive();
                Check(Assume(Test(Operation.And, Mythic(false)), out var yes, out _) && yes == false && Assume(Test(Operation.And, Mythic(true)), out var no, out _) && no == true,
                    "Mythic Spells: an ordinary cast takes the ordinary branch, without running the mod's condition");
                Check(Assume(Test(Operation.And, Mythic(true), alive), out var open, out var left) && open == null && left.Conditions.Single() == alive &&
                      Assume(Test(Operation.And, Mythic(false), alive), out var shut, out _) && shut == false && !Assume(Test(Operation.And, alive), out _, out _),
                    "Mythic Spells: the other conditions of a test still decide, and a test without the mod's is read as before");
                Check(Uses(typeof(AbilityProfile), "CheckFor", "TryAssume"), "the readers ask for known answers");

                // ---- Buff It 2 The Limit ----
                string Rule(bool after, int rounds, bool start, int requested) => Call(typeof(ModInterop), "BuffItRuleFor", after, rounds, start, requested).ToString();
                Check(Rule(true, 0, true, 0) == "EndsAfterFight" && Rule(false, 3, false, 1) == "CountsRounds" && Rule(true, 3, false, 0) == "None" && Rule(false, 0, true, 1) == "None",
                    "Buff It 2 The Limit: only a toggle it really runs, with an end of its own, is left to it");
                Check(Uses(typeof(CombatMemory), "PlayerOwnsToggle", "BuffItCountsRounds") && Uses(typeof(CombatMemory), "SwitchOffAiToggles", "BuffItEndsAfterFight") &&
                      Uses(engine, "KeepsAfterFight", "BuffItEndsAfterFight"), "Buff It 2 The Limit: a toggle it ends is not switched on again, in or after the fight");
                Check(Uses(typeof(CommandTrace), "NoteCastOfOthers", "NoteOrderedCast") && Uses(engine, "NoteOrderedCast", "NotePendingCast"),
                    "a cast another mod or the player ordered is known to be on its way");

                // ---- Dark Codex ----
                Check(Uses(math, "DeliveryChance", "RollConditionChance") && Uses(engine, "ModAttackValue", "BladedDashValue") && Uses(engine, "BladedDashValue", "LandingCost", "EstimateWeaponAttack"),
                    "Dark Codex: effects behind an attack roll count by its chance, and Bladed Dash pays for where it lands");
                Check(Uses(engine, "AppraiseBuff", "MakesWeapon") && Uses(engine, "RestDiscount", "GetAvailableForCastSpellCount"),
                    "Dark Codex: a spell that replaces the weapon in hand is left to the player, and a spell at will spares no slot");

                var uses = ((IDictionary)typeof(AbilityProfile).GetField("ModUses", Hidden).GetValue(null)).Keys.Cast<string>().Where(k => k.StartsWith("CodexLib.")).ToList();
                bool buffIt = false, codex = false;
                foreach (var path in modAssemblies ?? Array.Empty<string>())
                {
                    string file = Path.GetFileNameWithoutExtension(path);
                    if (file != "BuffIt2TheLimit" && file != "CodexLib") continue;
                    Assembly assembly;
                    try { assembly = Assembly.LoadFrom(path); }
                    catch (Exception ex) { Check(false, $"mod assembly {file} loads ({ex.GetType().Name}: {ex.Message})"); continue; }
                    if (file == "BuffIt2TheLimit")
                    {
                        buffIt = true;
                        string missing = (string)Call(typeof(ModInterop), "BindBuffIt", assembly);
                        Check(missing == null, $"Buff It 2 The Limit {assembly.GetName().Version}: every member of its plan that AI Control reads is there" + (missing == null ? "" : "; missing " + missing));
                        continue;
                    }
                    codex = true;
                    bool Has(string type, params string[] fields)
                    {
                        var found = assembly.GetType("CodexLib." + type, false);
                        return found != null && fields.All(f => found.GetField(f, Hidden) != null);
                    }
                    Check(uses.Count == 1 && uses.All(k => assembly.GetType(k, false) != null) && Has("AbilityDeliverTeleportTrample", "TargetLimit") &&
                          Has("ContextConditionAttackRoll", "Weapon", "CanBeRanged") && Has("ContextActionAttack", "CanBeRanged", "OnSuccess") &&
                          Has("ContextActionCastSpellOnCaster") && Has("AddTemporaryWeapon") && Has("PropertyKineticistBurn"),
                        $"CodexLib {assembly.GetName().Version}: the components AI Control reads have the names and fields it asks for");
                    var d20 = assembly.GetType("CodexLib.ModifyD20Once", false);
                    var from = typeof(ModifyD20).GetFields(BindingFlags.Instance | BindingFlags.Public);
                    Check(d20 != null && d20.GetField("OncePerRound") != null && from.Count(f => d20.GetField(f.Name, Hidden) != null) >= from.Length - 3,
                        "CodexLib: the d20 rolled twice once a round carries the fields of the game's, except Tandem Trip's and the actions of a few stock feats");
                }
                Check(buffIt == codex, "Buff It 2 The Limit and CodexLib are supplied together or not at all");
                if (!buffIt) lines.Add("V108-SHADOW not checked: the mods' own DLLs (pass --mod-assembly with BuffIt2TheLimit.dll and CodexLib.dll)");
            }
            catch (Exception ex)
            {
                var root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Check(false, $"{root.GetType().Name}: {root.Message} {root.StackTrace?.Split('\n').FirstOrDefault()}");
            }
            failures = bad;
            lines.Insert(0, $"V108-SHADOW checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
