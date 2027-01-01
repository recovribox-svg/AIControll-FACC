// ★ v1.0.3 review6: the damage packets a target declines, estimates that spend nothing, and the replacements Tabletop Tweaks puts in
// the game's own blueprints: on the game's blueprints, on the supplied TabletopTweaks-Core.dll (when given) and on the compiled
// routes. Actor-free: no Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace ProfileAudit
{
    internal static class V103Review6Check
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V103-REVIEW6 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, IEnumerable<(string Name, bool Ok)> cases)
            {
                var all = cases.ToList();
                var wrong = all.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(all.Count > 0 && wrong.Count == 0, why + " (" + all.Count + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var suppression = math.Assembly.GetType("CompanionAI_Pathfinder.Tactics.BuffSuppression", true);
                bool Uses(Type type, string method, params string[] names)
                {
                    var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                    return names.All(n => body.Any(m => m.Name == n));
                }

                // Damage a target declines (Rigor Mortis on incorporeal undead), and estimates that spend nothing.
                Check(Uses(typeof(AddIncorporealDamageDivisor), "OnEventAboutToTrigger", "get_EnchantmentTotal") ||
                      typeof(AddIncorporealDamageDivisor).GetMethods(Hidden).Any(m => BuffSuppressCheck.BodyWithLambdas(typeof(AddIncorporealDamageDivisor), m.Name).Any(x => x.Name.Contains("Enchantment"))),
                    "game: an incorporeal creature asks whether physical damage is magical");
                Check(Uses(math, "AfterTargetReduction", "PacketFactor") && Uses(math, "PacketFactor", "Calculate", "PreparedPacket"),
                    "a spell's damage packet is what the target's own facts leave of it, by the game's damage rule");
                Check(Uses(math, "FakeWeaponDamage", "Calculate") && Uses(math, "PreviewDamage", "Begin") && Uses(typeof(DamagePreview), "Calculate", "Begin"),
                    "every damage estimate runs as a preview");
                Each("a preview spends no pool of the game's protections", DamagePreviewPatch.TargetMethods().Select(m => (m?.DeclaringType?.Name ?? "missing", m != null)));
                Check(Uses(engine, "ScoreAbility", "AllyFireCost") && Uses(engine, "AllyFireCost", "AllyCost"),
                    "friendly fire counts the chance that it takes the ally (or the caster) down");

                // The game's own bonus that asks for a fact.
                var asked = new BuffPartList[1];
                BlueprintGuid Fresh() => new BlueprintGuid(Guid.NewGuid());   // the reader remembers a buff by its id
                var fact = new BlueprintBuff { AssetGuid = Fresh(), name = "AuditFactBonus", ComponentsArray = new BlueprintComponent[] { new AddStatBonusIfHasFact { Stat = StatType.AC, Value = 2 } } };
                asked[0] = BuffPartsReader.Read(fact);
                Check(asked[0].Parts.Count == 1 && asked[0].Parts[0].Kind == BuffPartKind.ArmorClass && asked[0].Parts[0].Bearer != null && asked[0].Unread.Count == 0,
                    "a bonus that asks for a fact is read, and counted only for a bearer with it");

                // The readers go through the translation.
                Each("the readers take a replaced component as the game's own", new[]
                {
                    ("buffs", Uses(typeof(BuffPartsReader), "ReadInto", "Of")), ("enchantments", Uses(typeof(BuffPartsReader), "ReadEnchantment", "Of")),
                    ("relief", Uses(engine, "SuppressionRelief", "All")), ("burn", Uses(engine, "BurnBenefitOnly", "Of")),
                    ("marks", Uses(typeof(AbilityProfile), "TryReadOwnAttackMark", "Of"))
                });
                Check(Uses(typeof(HitChanceCalculator), "CalculateDamageReduction", "ReductionAgainst") && Uses(engine, "EnergyProtectionOf", "TryEstimate") &&
                      Uses(math, "DamagePropertyGain", "Has") && Uses(engine, "AlignmentBypass", "DamagePropertyGain") &&
                      Uses(suppression, "OnArrival", "PartOf") && Uses(suppression, "FilterOnArrival", "PartOf"),
                    "damage reduction, energy protection and suppression kept by Tabletop Tweaks' own parts are asked");
                Check(Uses(engine, "CleaveValue", "AddAdjacentChain", "get_CleaveStep") && Uses(engine, "CoupleMetamagicRods", "PiercingGain") &&
                      Uses(engine, "ArmorEnchantParts", "VestmentOf"),
                    "Cleave's next target, Piercing and Magical Vestment by Tabletop Tweaks' rules");
                var game = list.OfType<BlueprintScriptableObject>().Where(b => b.ComponentsArray != null).SelectMany(b => b.ComponentsArray).Where(c => c != null).Take(20000).ToList();
                Check(game.Count > 1000 && game.All(c => ReferenceEquals(StockComponents.Of(c), c)), "the game's own components are read as they are (" + game.Count + ")");
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) StockComponents.Of(game[i % game.Count]);
                long spent = GC.GetAllocatedBytesForCurrentThread() - before;
                Check(spent < 512, "asking costs no memory (" + spent + " bytes for 10,000)");

                var tweaks = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TabletopTweaks-Core");
                if (tweaks == null) lines.Add("V103-REVIEW6 note: no TabletopTweaks-Core.dll supplied; its replacements are not checked");
                else
                {
                    var known = (System.Collections.IDictionary)typeof(StockComponents).GetField("Known", Hidden).GetValue(null);
                    Type[] types;
                    try { types = tweaks.GetTypes(); }
                    catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                    var cases = new List<(string, bool)>();
                    foreach (string name in known.Keys)
                    {
                        if (name == "ModifyD20Once") continue;   // CodexLib's (V108Review2Check)
                        var type = types.FirstOrDefault(t => t.Name == name && !t.IsNested);
                        bool ok = false;
                        string why = name;
                        try
                        {
                            if (type == null) why += ": not in the mod";
                            else
                            {
                                var made = (BlueprintComponent)Activator.CreateInstance(type);
                                made.name = "$" + name;
                                foreach (var flag in new[] { "CheckCaster" })
                                    type.GetField(flag, Hidden)?.SetValue(made, true);
                                var read = StockComponents.Of(made);
                                ok = read != null && read.GetType().Assembly == typeof(BlueprintComponent).Assembly && read.name == made.name && ReferenceEquals(read, StockComponents.Of(made));
                                if (!ok) why += ": read as " + read?.GetType().Name;
                            }
                        }
                        catch (Exception ex) { why += ": " + (ex.InnerException ?? ex).Message; }
                        cases.Add((why, ok));
                    }
                    Each("each Tabletop Tweaks replacement is read as the game's component, once", cases);

                    BlueprintComponent Make(string name, params (string Field, object Value)[] set)
                    {
                        var type = types.First(t => t.Name == name && !t.IsNested);
                        var made = (BlueprintComponent)Activator.CreateInstance(type);
                        foreach (var (field, value) in set)
                        {
                            var info = type.GetField(field, Hidden) ?? type.BaseType.GetField(field, Hidden) ?? type.BaseType.BaseType.GetField(field, Hidden);
                            info.SetValue(made, value);
                        }
                        return made;
                    }
                    BuffPartList Read(params BlueprintComponent[] components) => BuffPartsReader.Read(new BlueprintBuff { AssetGuid = Fresh(), name = "AuditTweaks", ComponentsArray = components });
                    Check(StockComponents.Of(Make("AttackBonusAgainstTargetTTT", ("Value", (ContextValue)(-4)))).GetType().Name == "AttackBonusAgainstTargetTTT" &&
                          Read(Make("AttackBonusAgainstTargetTTT", ("Value", (ContextValue)(-4)))).Parts.Any(p => p.Kind == BuffPartKind.ArmorClass && p.Multiplier == -1),
                        "Cloak of Winds: a penalty on whoever attacks the bearer is armour class, not an attack bonus");
                    Check(StockComponents.Of(Make("AddAdditionalWeaponDamageOnHit", ("OnMiss", true))).GetType().Name == "AddAdditionalWeaponDamageOnHit",
                        "a setting the game's component cannot say leaves it untranslated");
                    Check(Read(Make("WeaponSizeChangeTTT", ("SizeChange", (ContextValue)1))).Parts.Any(p => p.Kind == BuffPartKind.WeaponDiceUp && p.Weapon != null),
                        "Lead Blades and Hurricane Bow: the weapon's dice one size up");
                    Check(StockComponents.ActionOf((Kingmaker.ElementsSystem.GameAction)Activator.CreateInstance(types.First(t => t.Name == "ContextActionApplyBuffRanks"))) is ContextActionApplyBuff,
                        "a buff put on with several ranks is the game's 'apply buff'");
                    Check(DamagePreviewPatch.SpendersOf(tweaks).Count() >= 2 &&
                          DamagePreviewPatch.OneTimeEffects.Where(e => e[0] == "TabletopTweaks-Core").All(e => tweaks.GetType(e[1])?.GetMethod("OnEventDidTrigger", Hidden) != null),
                        "a preview spends no pool of its protections either, and ends no charge bonus");
                    var part = tweaks.GetType("TabletopTweaks.Core.NewUnitParts.UnitPartBuffSupressTTT");
                    Check(part?.GetField("ContinuousSuppressionEntries", Hidden) != null && part.GetNestedType("ContinuousSuppressionPolymorphEntry", Hidden) != null &&
                          new[] { "Buffs", "Schools", "Descriptor" }.All(f => part.GetNestedType("ContinuousSuppressionEffectEntry", Hidden)?.GetField(f, Hidden) != null),
                        "the suppression part has the fields it is read by");
                }
            }
            catch (Exception ex)
            {
                Check(false, "the section ran: " + ex);
            }
            failures = bad;
            lines.Insert(0, $"V103-REVIEW6 checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
